using System.Text.Json;
using System.IO;

namespace StarCitizenFleetManager.Services;

public enum InboxCategory { Operations, Status, Flight, Reminder, Error }

public sealed class InboxEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public InboxCategory Category { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public bool IsRead { get; set; }
    public int RepeatCount { get; set; } = 1;
    public Guid? ShipId { get; set; }
}

public sealed class NotificationInbox
{
    public sealed class Data
    {
        public List<InboxEntry> Entries { get; set; } = [];
        public Dictionary<InboxCategory, bool> Enabled { get; set; } = Enum.GetValues<InboxCategory>().ToDictionary(x => x, _ => true);
        public HashSet<string> ReminderCycles { get; set; } = [];
    }
    private readonly string _path;
    private bool _canWrite = true;
    private Data _data = new();
    public NotificationInbox(string path) { _path = path; Load(); }
    public IReadOnlyList<InboxEntry> Entries => _data.Entries;
    public int UnreadCount => _data.Entries.Count(x => !x.IsRead);
    public bool IsEnabled(InboxCategory category) => !_data.Enabled.TryGetValue(category, out var enabled) || enabled;
    public void SetEnabled(InboxCategory category, bool enabled) { if (IsEnabled(category) == enabled) return; _data.Enabled[category] = enabled; Save(); }
    public bool IsReminderCycleRecorded(string key) => _data.ReminderCycles.Contains(key);
    public void RecordReminderCycles(IEnumerable<string> keys)
    {
        var changed = false;
        foreach (var key in keys) changed |= _data.ReminderCycles.Add(key);
        if (changed) Save();
    }
    public InboxEntry? Add(InboxCategory category, string title, string message, Guid? shipId, DateTimeOffset now)
    {
        if (!IsEnabled(category)) return null;
        _data.Entries.RemoveAll(x => x.ExpiresAt <= now);
        var previous = _data.Entries.LastOrDefault(x => x.Category == category && x.Title == title && x.Message == message &&
            x.ShipId == shipId && now >= x.CreatedAt && now - x.CreatedAt <= TimeSpan.FromSeconds(5));
        if (previous is not null) { previous.RepeatCount++; previous.IsRead = false; previous.CreatedAt = now; previous.ExpiresAt = now + Retention(category); Save(); return previous; }
        var entry = new InboxEntry { Category = category, Title = title, Message = message, ShipId = shipId, CreatedAt = now, ExpiresAt = now + Retention(category) };
        _data.Entries.Add(entry);
        if (_data.Entries.Count > 500) _data.Entries.RemoveRange(0, _data.Entries.Count - 500);
        Save(); return entry;
    }
    public void MarkRead(InboxEntry entry) { if (entry.IsRead || !_data.Entries.Contains(entry)) return; entry.IsRead = true; Save(); }
    public void Delete(InboxEntry entry) { if (_data.Entries.RemoveAll(x => x.Id == entry.Id) > 0) Save(); }
    public void MarkAllRead() { if (UnreadCount == 0) return; foreach (var item in _data.Entries) item.IsRead = true; Save(); }
    public void DeleteAll() { if (_data.Entries.Count == 0) return; _data.Entries.Clear(); Save(); }
    public void Prune() { var count = _data.Entries.RemoveAll(x => x.ExpiresAt <= DateTimeOffset.UtcNow); if (count > 0) Save(); }
    private static TimeSpan Retention(InboxCategory category) => category switch
    { InboxCategory.Operations => TimeSpan.FromDays(7), InboxCategory.Error => TimeSpan.FromDays(30), _ => TimeSpan.FromDays(14) };
    private void Load()
    {
        try { if (File.Exists(_path)) _data = JsonSerializer.Deserialize<Data>(UserDataProtection.ReadAllText(_path)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _data = new(); _canWrite = false; }
        _data.Entries ??= []; _data.Enabled ??= new(); _data.ReminderCycles ??= [];
        foreach (var category in Enum.GetValues<InboxCategory>()) _data.Enabled.TryAdd(category, true);
        var expired = _data.Entries.RemoveAll(x => x.ExpiresAt <= DateTimeOffset.UtcNow);
        if (expired > 0) Save();
    }
    private void Save()
    {
        if (!_canWrite) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(_path)!); UserDataProtection.WriteAllText(_path, JsonSerializer.Serialize(_data)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
