using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;
namespace StarCitizenFleetManager.ViewModels;

public sealed class LocationsViewModel(string directory, IEnumerable<Ship> ships) : ViewModelBase
{
    private readonly LocationStore _store = new(directory);
    private LocationDocument _data = new();
    private bool _loaded;
    public static readonly string[] SortModes = ["手动排序", "使用次数", "首字母", "最近使用频率", "最近使用"];
    public IReadOnlyList<LocationEntry> Entries => _data.Locations;
    public string SortMode => _data.SortMode;
    public async Task LoadAsync() { _data = await _store.LoadAsync(); _loaded = true; }
    public Task SaveAsync() => _loaded ? _store.SaveAsync(_data) : throw new InvalidOperationException("地点数据尚未成功读取，已阻止覆盖保存。");
    public int ShipCount(LocationEntry entry) => ships.Count(s => entry.Matches(s.Location));
    public int RecentCount(LocationEntry entry) => entry.UsageHistory.Count(t => t >= DateTime.Now.AddDays(-30));
    public DateTime? LastUsed(LocationEntry entry) => entry.UsageHistory.Count == 0 ? null : entry.UsageHistory.Max();
    public void SynchronizeShips()
    {
        foreach (var ship in ships)
        {
            if (string.IsNullOrWhiteSpace(ship.Location)) { _data.ShipLocations[ship.Id] = Guid.Empty; continue; }
            var entry = _data.Locations.FirstOrDefault(l => l.Matches(ship.Location));
            if (entry is null)
            {
                var name = ship.Location.Trim();
                entry = new LocationEntry { ManualOrder = _data.Locations.Count };
                if (name.Any(c => c > 127)) entry.ChineseName = name; else entry.EnglishName = name;
                _data.Locations.Add(entry);
            }
            if (!_data.ShipLocations.TryGetValue(ship.Id, out var previous) || previous != entry.Id)
                entry.UsageHistory.Add(DateTime.Now);
            _data.ShipLocations[ship.Id] = entry.Id;
        }
        var ids = ships.Select(s => s.Id).ToHashSet();
        foreach (var id in _data.ShipLocations.Keys.Where(id => !ids.Contains(id)).ToArray()) _data.ShipLocations.Remove(id);
    }
    public void SetSort(string mode) { if (SortModes.Contains(mode)) _data.SortMode = mode; }
    public List<LocationEntry> Ordered()
    {
        var manual = _data.Locations.OrderBy(l => l.ManualOrder).ToList();
        IEnumerable<LocationEntry> free = manual.Where(l => !l.IsFixed);
        free = _data.SortMode switch
        {
            "使用次数" => free.OrderByDescending(l => l.UsageHistory.Count).ThenBy(l => l.ManualOrder),
            "首字母" => free.OrderBy(l => l.StorageName, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.ManualOrder),
            "最近使用频率" => free.OrderByDescending(RecentCount).ThenByDescending(LastUsed).ThenBy(l => l.ManualOrder),
            "最近使用" => free.OrderByDescending(LastUsed).ThenBy(l => l.ManualOrder),
            _ => free.OrderBy(l => l.ManualOrder)
        };
        // Fixed slots have priority; top status orders the remaining movable slots.
        free = free.OrderByDescending(l => l.IsTop);
        var result = new LocationEntry?[manual.Count];
        foreach (var entry in manual.Where(l => l.IsFixed))
        {
            var index = Math.Clamp(entry.FixedIndex, 0, result.Length - 1);
            while (result[index] is not null) index = (index + 1) % result.Length;
            result[index] = entry;
        }
        using var enumerator = free.GetEnumerator();
        for (var i = 0; i < result.Length; i++) if (result[i] is null && enumerator.MoveNext()) result[i] = enumerator.Current;
        return result.Select(l => l!).ToList();
    }
    public void ToggleFixed(LocationEntry entry)
    {
        if (entry.IsFixed) { entry.IsFixed = false; entry.FixedIndex = -1; }
        else { entry.FixedIndex = Ordered().IndexOf(entry); entry.IsFixed = true; }
    }
    public void ToggleTop(LocationEntry entry) { if (!entry.IsFixed) entry.IsTop = !entry.IsTop; }
    public bool Move(Guid fromId, Guid targetId, bool after)
    {
        var ordered = Ordered(); var source = ordered.FirstOrDefault(l => l.Id == fromId); var target = ordered.FirstOrDefault(l => l.Id == targetId);
        if (source is null || target is null || source == target || source.IsFixed || target.IsFixed || source.IsTop || target.IsTop) return false;
        var group = ordered.Where(l => l.IsTop == source.IsTop).ToList();
        var free = group.Where(l => !l.IsFixed).ToList(); free.Remove(source); free.Insert(free.IndexOf(target) + (after ? 1 : 0), source);
        var cursor = 0;
        for (var i = 0; i < group.Count; i++) if (!group[i].IsFixed) group[i] = free[cursor++];
        var combined = source.IsTop ? group.Concat(ordered.Where(l => !l.IsTop)) : ordered.Where(l => l.IsTop).Concat(group);
        var order = 0; foreach (var item in combined) item.ManualOrder = order++;
        _data.SortMode = "手动排序"; return true;
    }
    public bool AddFromCatalog(LocationCatalogEntry catalogEntry)
    {
        if (_data.Locations.Any(location => location.Matches(catalogEntry.NameChinese) || location.Matches(catalogEntry.NameEnglish))) return false;
        _data.Locations.Add(new LocationEntry
        {
            ChineseName = catalogEntry.NameChinese,
            EnglishName = catalogEntry.NameEnglish,
            ManualOrder = _data.Locations.Count
        });
        return true;
    }
    public void UpdateNotes(LocationEntry entry, string notes)
    {
        if (!_data.Locations.Contains(entry)) throw new InvalidOperationException("该地点已不在常用清单中。");
        entry.Notes = notes.Trim();
    }
    public void Delete(LocationEntry entry)
    {
        foreach (var ship in ships.Where(s => entry.Matches(s.Location))) { ship.Location = ""; ship.ModifiedAt = DateTime.Now; _data.ShipLocations[ship.Id] = Guid.Empty; }
        _data.Locations.Remove(entry);
    }
}

