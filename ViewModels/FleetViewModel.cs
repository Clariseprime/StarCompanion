using System.Collections.ObjectModel;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.ViewModels;

public sealed class FleetViewModel : ViewModelBase
{
    private readonly FleetStore _store;
    public FlightJournalStore FlightJournal { get; }
    private string _search = "";
    private string _manufacturerFilter = "全部制造商";
    private string _locationFilter = "全部地点";
    private Func<string, string, bool> _locationMatches = (shipLocation, selectedLocation) =>
        string.Equals(shipLocation, selectedLocation, StringComparison.OrdinalIgnoreCase);
    private bool _loaded;
    public string SortMode { get; set; } = "编号升序";
    public Ship? DrivingShip => Ships.FirstOrDefault(s => s.IsDriving);
    public ObservableCollection<Ship> Ships { get; } = [];
    public ObservableCollection<Ship> VisibleShips { get; } = [];
    public ObservableCollection<Ship> SelectedForCompare { get; } = [];
    public string Search { get => _search; set { _search = value; OnPropertyChanged(); Filter(); } }
    public string ManufacturerFilter { get => _manufacturerFilter; set { _manufacturerFilter = value; OnPropertyChanged(); Filter(); } }
    public string LocationFilter { get => _locationFilter; set { _locationFilter = value; OnPropertyChanged(); Filter(); } }
    public IEnumerable<string> Manufacturers => Ships.Select(s => s.Manufacturer).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s);
    public IEnumerable<string> Locations => Ships.Select(s => s.Location).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s);
    public string DataPath => _store.DataPath;
    public string ImagesPath => _store.ImagesDirectory;
    public int ManufacturerCount => Ships.Select(s => s.Manufacturer).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    public string PopularLocation => Ships.Where(s => !string.IsNullOrWhiteSpace(s.Location)).GroupBy(s => s.Location).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "—";
    public event Action? Changed;
    public FleetViewModel(string dataDirectory)
    {
        _store = new FleetStore(dataDirectory);
        FlightJournal = new FlightJournalStore(dataDirectory);
    }
    public void SetLocationMatcher(Func<string, string, bool> matcher)
    {
        _locationMatches = matcher ?? throw new ArgumentNullException(nameof(matcher));
        Filter();
    }
    public async Task LoadAsync()
    {
        var ships = await _store.LoadAsync();
        var migrated = FleetManagement.Migrate(ships);
        Ships.Clear();
        foreach (var ship in ships) Ships.Add(ship);
        await FlightJournal.LoadAsync(Ships);
        _loaded = true;
        if (migrated) await SaveAsync();
        Filter(); Changed?.Invoke();
    }
    public Task SaveAsync()
    {
        if (!_loaded) throw new InvalidOperationException("舰队数据尚未成功读取，已阻止覆盖保存。");
        var snapshot = Ships.Select(ship => ship.Copy()).ToList();
        FlightJournal.Observe(snapshot, DateTimeOffset.UtcNow);
        return Task.WhenAll(_store.SaveAsync(snapshot), FlightJournal.SaveAsync());
    }
    public void Filter()
    {
        var term = Search.Trim();
        var list = Ships.Where(ship =>
            (ManufacturerFilter == "全部制造商" || ship.Manufacturer == ManufacturerFilter) &&
            (LocationFilter == "全部地点" || _locationMatches(ship.Location, LocationFilter)) &&
            (term.Length == 0 || MatchesSearch(ship, term))).ToList();
        VisibleShips.Clear();
        var sorted = SortMode switch
        {
            "编号降序" => list.OrderByDescending(s => s.Number),
            "名称" => list.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase),
            "最近修改" => list.OrderByDescending(s => s.ModifiedAt),
            _ => list.OrderBy(s => s.Number)
        };
        foreach (var ship in sorted.OrderByDescending(s => s.IsPinned)) VisibleShips.Add(ship);
    }
    private static bool MatchesSearch(Ship ship, string term) =>
        ship.Number.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        ship.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        ship.Model.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        ship.ModelNameChinese.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        ship.ModelNameEnglish.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        ship.Manufacturer.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        ship.Location.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        ship.Notes.Contains(term, StringComparison.OrdinalIgnoreCase);
    public string? CopyImage(string? path) => string.IsNullOrWhiteSpace(path) ? null : _store.CopyImage(path);
    public void NotifyChanged() { Filter(); OnPropertyChanged(nameof(Manufacturers)); OnPropertyChanged(nameof(PopularLocation)); Changed?.Invoke(); }
}
