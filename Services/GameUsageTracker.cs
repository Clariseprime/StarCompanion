using System.Diagnostics;
using System.IO;
using System.Text.Json;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

public sealed class GameUsageTracker
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;
    private DateTime _lastCheckpoint = DateTime.MinValue;
    private readonly Func<DateTime?> _gameProbe;
    private readonly Func<Task> _exitDelay;
    private bool _exitCheckPending;
    private bool _stopped;
    internal Task PendingExitConfirmation { get; private set; } = Task.CompletedTask;

    public List<GameSession> Sessions { get; private set; } = [];
    public GameUsageTracker(string dataDirectory, Func<DateTime?>? gameProbe = null, Func<Task>? exitDelay = null)
    {
        _path = Path.Combine(dataDirectory, "game-usage.json");
        _gameProbe = gameProbe ?? FindGameStartTime;
        _exitDelay = exitDelay ?? (() => Task.Delay(1000));
    }
    public event Action? Changed;
    public event Action<GameSession>? SessionStarted;
    public event Action<GameSession>? SessionEnded;
    public bool IsGameRunning => _gameProbe().HasValue;
    public GameSession? ActiveSession => Sessions.LastOrDefault(session => session.EndedAt is null);
    public int LaunchCount => Sessions.Count;
    public DateTime? LastLaunchAt => Sessions.Count == 0 ? null : Sessions.Max(session => session.StartedAt);
    public DateTime? LastExitAt => Sessions.Max(session => session.EndedAt);

    public void Initialize()
    {
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<List<GameSession>>(UserDataProtection.ReadAllText(_path), JsonOptions);
                if (loaded is not null) Sessions = loaded;
            }
        }
        catch (JsonException)
        {
            try { File.Move(_path, _path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); }
            catch { }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var now = DateTime.Now;
        var active = ActiveSession;
        var processStart = _gameProbe();
        if (active is not null)
        {
            if (!processStart.HasValue || Math.Abs((processStart.Value - active.StartedAt).TotalSeconds) > 30)
            {
                active.EndedAt = active.LastObservedAt;
                active.ExitEstimated = true;
                active = null;
            }
        }
        if (active is null && processStart.HasValue)
        {
            active = new GameSession { StartedAt = processStart.Value, LastObservedAt = now };
            Sessions.Add(active);
        }
        else if (active is not null)
        {
            active.LastObservedAt = now;
        }

        _lastCheckpoint = now;
        Save();
        Changed?.Invoke();
    }

    public void Poll()
    {
        var now = DateTime.Now;
        if (_stopped) return;
        var processStart = _gameProbe();
        var active = ActiveSession;
        if (processStart.HasValue)
        {
            if (active is null)
            {
                active = new GameSession { StartedAt = processStart.Value, LastObservedAt = now };
                Sessions.Add(active);
                Save();
                SessionStarted?.Invoke(active);
            }
            else
            {
                active.LastObservedAt = now;
                if (now - _lastCheckpoint >= TimeSpan.FromMinutes(1))
                {
                    Save();
                    _lastCheckpoint = now;
                }
            }
            Changed?.Invoke();
            return;
        }

        if (active is not null && !_exitCheckPending)
        {
            _exitCheckPending = true;
            PendingExitConfirmation = ConfirmExitAsync(active);
        }
    }

    private async Task ConfirmExitAsync(GameSession session)
    {
        try
        {
            await _exitDelay();
            if (_stopped || IsGameRunning || !ReferenceEquals(ActiveSession, session)) return;
            var now = DateTime.Now;
            session.EndedAt = now; session.LastObservedAt = now;
            Save(); _lastCheckpoint = now;
            Changed?.Invoke(); SessionEnded?.Invoke(session);
        }
        finally { _exitCheckPending = false; }
    }

    public void Stop()
    {
        _stopped = true;
        var active = ActiveSession;
        if (active is null) return;
        active.LastObservedAt = DateTime.Now;
        Save();
    }

    public TimeSpan TotalPlayTime(DateTime now)
    {
        var active = ActiveSession;
        return TimeSpan.FromSeconds(Sessions.Sum(session =>
        {
            var end = session.EndedAt ?? (ReferenceEquals(session, active) ? now : session.LastObservedAt);
            return Math.Max(0, (end - session.StartedAt).TotalSeconds);
        }));
    }

    public TimeSpan AverageSessionTime()
    {
        var complete = Sessions.Where(session => session.EndedAt.HasValue).ToList();
        return complete.Count == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(complete.Average(session => Math.Max(0, (session.EndedAt!.Value - session.StartedAt).TotalSeconds)));
    }

    public TimeSpan LongestSessionTime(DateTime now)
    {
        if (Sessions.Count == 0) return TimeSpan.Zero;
        var active = ActiveSession;
        return Sessions.Max(session =>
        {
            var end = session.EndedAt ?? (ReferenceEquals(session, active) ? now : session.LastObservedAt);
            return TimeSpan.FromSeconds(Math.Max(0, (end - session.StartedAt).TotalSeconds));
        });
    }

    public TimeSpan LastSessionTime(DateTime now)
    {
        var latest = Sessions.MaxBy(session => session.StartedAt);
        if (latest is null) return TimeSpan.Zero;
        var end = latest.EndedAt ?? (ReferenceEquals(latest, ActiveSession) ? now : latest.LastObservedAt);
        return TimeSpan.FromSeconds(Math.Max(0, (end - latest.StartedAt).TotalSeconds));
    }

    private DateTime? FindGameStartTime()
    {
        Process[] processes = [];
        try
        {
            processes = Process.GetProcessesByName("StarCitizen");
            foreach (var process in processes)
            {
                try { return process.StartTime; }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { return ActiveSession?.StartedAt ?? DateTime.Now; }
            }
        }
        catch (System.ComponentModel.Win32Exception) { return ActiveSession?.StartedAt; }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
        return null;
    }

    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(directory);
            var temp = _path + ".tmp";
            UserDataProtection.WriteAllText(_path, JsonSerializer.Serialize(Sessions, JsonOptions));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
