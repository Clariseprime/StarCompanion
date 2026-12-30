using System.IO;
using System.Text.Json;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

public sealed class FlightJournalStore(string directory)
{
    private readonly string _path = Path.Combine(directory, "flight-journal.json");
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private FlightJournalDocument _document = new();
    private Dictionary<Guid, Ship> _previous = [];
    public IReadOnlyList<FlightJournalEntry> Records => _document.Records;
    public string? LoadError { get; private set; }
    public bool IsLoaded { get; private set; }

    public async Task LoadAsync(IEnumerable<Ship> ships)
    {
        try
        {
            if (File.Exists(_path))
            {
                await using var stream = UserDataProtection.OpenRead(_path);
                _document = await JsonSerializer.DeserializeAsync<FlightJournalDocument>(stream, Options)
                    ?? throw new InvalidDataException("飞行日志文件为空。");
                if (_document.SchemaVersion != 1 || _document.Records is null ||
                    _document.Records.Any(record => record is null || record.Events is null || record.Events.Any(e => e is null || e.Status is null) ||
                        !double.IsFinite(record.DurationSeconds) || record.DurationSeconds < 0) ||
                    _document.Records.Select(record => record.Id).Distinct().Count() != _document.Records.Count)
                    throw new InvalidDataException("飞行日志格式不受支持。");
            }
            _previous = ships.ToDictionary(ship => ship.Id, ship => ship.Copy());
            var activeShipIds = _previous.Values.Where(ship => ship.IsDriving).Select(ship => ship.Id).ToHashSet();
            IsLoaded = true;
            var changed = false;
            foreach (var record in _document.Records.Where(record => record.EndedAt is null))
            {
                // Let startup resolve an active saved session first. It may be
                // suppressed as a short no-op or finalized as an interruption.
                if (activeShipIds.Contains(record.ShipId)) continue;
                // There is no telemetry for time while the app was not recording.
                record.EndedAt = record.LastObservedAt < record.StartedAt ? record.StartedAt : record.LastObservedAt;
                record.Interrupted = true; record.EndConfirmed = false;
                record.EndReason = "记录中断";
                var last = record.Events.LastOrDefault();
                if (last is not null) record.Events.Add(new FlightJournalEvent
                {
                    At = record.EndedAt.Value, Kind = "记录中断", Location = last.Location, Status = last.Status.Copy()
                });
                changed = true;
            }
            if (changed) await SaveAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
        {
            IsLoaded = false;
            LoadError = "飞行日志未能读取，原文件已保留，舰队其他功能可继续使用。\n" + ex.Message;
        }
    }

    public void Observe(IReadOnlyList<Ship> ships, DateTimeOffset now)
    {
        if (!IsLoaded) return;
        foreach (var ship in ships)
        {
            _previous.TryGetValue(ship.Id, out var previous);
            var record = _document.Records.LastOrDefault(record => record.ShipId == ship.Id && record.EndedAt is null);
            if (record is not null && !ship.IsDriving && ship.LastDrivingSessionSuppressed)
            {
                _document.Records.Remove(record);
                _previous[ship.Id] = ship.Copy();
                continue;
            }
            if (record is null && ship.IsDriving)
            {
                // A ship already driving when logging was enabled starts at now;
                // pre-existing cumulative duration is never fabricated as a flight.
                var continuing = previous?.IsDriving == true;
                var start = continuing ? now : ship.DrivingBeganAtUtc ?? ship.DrivingStartedAtUtc ?? now;
                if (start > now) start = now;
                record = new FlightJournalEntry
                {
                    ShipId = ship.Id, ShipNumber = ship.Number, ShipName = ship.Name,
                    ModelName = string.IsNullOrWhiteSpace(ship.ModelNameEnglish) ? ship.Model : ship.ModelNameEnglish,
                    StartedAt = start, LastObservedAt = now, StartLocation = ship.Location,
                    BaseDrivingSeconds = continuing ? ship.GetDrivingDuration(now).TotalSeconds : ship.DrivingDurationSeconds
                };
                record.Events.Add(Event(ship, start, "开始驾驶"));
                _document.Records.Add(record);
            }
            if (record is not null)
            {
                record.DurationSeconds = Math.Max(0, ship.GetDrivingDuration(now).TotalSeconds - record.BaseDrivingSeconds);
                var end = record.StartedAt.AddSeconds(record.DurationSeconds);
                if (end > now) end = now;
                var at = ship.IsDriving ? now : end;
                if (previous is not null)
                {
                    var location = !SameLocation(previous.Location, ship.Location);
                    var status = !SameStatus(previous.Status, ship.Status);
                    if (location || status) record.Events.Add(Event(ship, at,
                        location ? status ? "地点与状态更新" : "地点更新" : StatusEventName(previous.Status, ship.Status)));
                }
                record.LastObservedAt = at;
                if (!ship.IsDriving)
                {
                    record.EndedAt = at;
                    record.EndLocation = ship.Location;
                    record.EndConfirmed = !ship.StatusNeedsUpdate;
                    record.RecoveryOpen = ShipStatusRules.IsUnavailable(ship.Status);
                    record.Interrupted = ship.DrivingSessionInterrupted;
                    record.EndReason = ship.DrivingSessionInterrupted ? "记录中断" : record.RecoveryOpen ? "舰船损毁 / 待索赔"
                        : ships.Any(other => other.IsDriving) ? "切换舰船" : "结束驾驶";
                    record.Events.Add(Event(ship, at, record.EndReason));
                }
            }
            else if (previous is not null)
            {
                var latest = _document.Records.LastOrDefault(record => record.ShipId == ship.Id);
                if (latest is not null && latest.RecoveryOpen && !SameStatus(previous.Status, ship.Status))
                {
                    latest.Events.Add(Event(ship, now, StatusEventName(previous.Status, ship.Status), false));
                    latest.RecoveryOpen = ShipStatusRules.IsUnavailable(ship.Status);
                }
                if (latest is not null && !latest.EndConfirmed &&
                    !ship.StatusNeedsUpdate && previous.StatusNeedsUpdate)
                {
                    latest.EndConfirmed = true; latest.EndLocation = ship.Location;
                    latest.Events.Add(Event(ship, now, "结束后状态更新", false));
                }
            }
            _previous[ship.Id] = ship.Copy();
        }
        var ids = ships.Select(ship => ship.Id).ToHashSet();
        foreach (var record in _document.Records.Where(record => record.EndedAt is null && !ids.Contains(record.ShipId)))
        {
            record.EndedAt = record.LastObservedAt; record.EndReason = "舰船档案移除";
            record.Interrupted = true;
        }
    }

    private static bool SameLocation(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    private static bool SameStatus(ShipStatus a, ShipStatus b) => a.Availability == b.Availability && a.Hull == b.Hull &&
        a.Missiles == b.Missiles && a.Ammunition == b.Ammunition && a.NeedsResupply == b.NeedsResupply && a.DamagePercent == b.DamagePercent;
    private static string StatusEventName(ShipStatus before, ShipStatus after) =>
        before.Availability == Availability.ClaimPending && after.Availability == Availability.Available && after.Hull == HullCondition.Intact ? "索赔完成"
        : after.Availability == Availability.ClaimPending && before.Availability != Availability.ClaimPending ? "进入待索赔"
        : after.Availability == Availability.Destroyed && before.Availability != Availability.Destroyed ? "舰船损毁" : "状态更新";
    private static FlightJournalEvent Event(Ship ship, DateTimeOffset at, string kind, bool duringFlight = true) =>
        new() { At = at, Kind = kind, Location = ship.Location, Status = ship.Status.Copy(), DuringFlight = duringFlight };

    public Task UpdateNoteAsync(Guid id, string note)
    {
        var record = _document.Records.FirstOrDefault(record => record.Id == id)
            ?? throw new InvalidOperationException("这条飞行记录不存在。");
        record.Note = note.Trim();
        return SaveAsync();
    }
    public Task DeleteAsync(Guid id)
    {
        var record = _document.Records.FirstOrDefault(record => record.Id == id)
            ?? throw new InvalidOperationException("这条飞行记录不存在。");
        if (record.EndedAt is null || record.RecoveryOpen) throw new InvalidOperationException("请等待本次驾驶及索赔记录结束后再删除。");
        _document.Records.Remove(record);
        return SaveAsync();
    }
    // Corrections are limited to recorded place names; timestamps, status snapshots
    // and accumulated driving time remain observations, not editable form fields.
    public Task CorrectLocationAsync(Guid id, int eventIndex, string location, string reason)
    {
        var record = _document.Records.FirstOrDefault(record => record.Id == id)
            ?? throw new InvalidOperationException("这条飞行记录不存在。");
        if (record.EndedAt is null || record.RecoveryOpen) throw new InvalidOperationException("请等待本次驾驶及索赔记录结束后再勘误。");
        if (eventIndex < 0 || eventIndex >= record.Events.Count) throw new ArgumentOutOfRangeException(nameof(eventIndex));
        if (string.IsNullOrWhiteSpace(location) || string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("请填写正确地点与勘误原因。");
        var e = record.Events[eventIndex]; var corrected = location.Trim();
        if (e.Location == corrected) throw new InvalidOperationException("地点没有变化。");
        record.Corrections ??= [];
        record.Corrections.Add(new() { CorrectedAt = DateTimeOffset.UtcNow, EventIndex = eventIndex,
            OriginalLocation = e.Location, CorrectedLocation = corrected, Reason = reason.Trim() });
        e.Location = corrected;
        var flight = record.Events.Where(item => item.DuringFlight).ToList();
        if (flight.FirstOrDefault() == e) record.StartLocation = corrected;
        if (flight.LastOrDefault() == e && record.EndConfirmed) record.EndLocation = corrected;
        return SaveAsync();
    }
    public Task CheckpointAsync(IReadOnlyList<Ship> ships, DateTimeOffset now)
    {
        if (!IsLoaded || !ships.Any(ship => ship.IsDriving)) return Task.CompletedTask;
        Observe(ships, now);
        return SaveAsync();
    }
    public async Task SaveAsync()
    {
        if (!IsLoaded) return;
        var snapshot = JsonSerializer.Serialize(_document, Options);
        await _saveLock.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            UserDataProtection.WriteAllText(_path, snapshot);
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
