using System.Text.Json.Serialization;
namespace StarCitizenFleetManager.Models;

public sealed class LocationEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ChineseName { get; set; } = "";
    public string EnglishName { get; set; } = "";
    public string Notes { get; set; } = "";
    public int ManualOrder { get; set; }
    public bool IsFixed { get; set; }
    public int FixedIndex { get; set; } = -1;
    public bool IsTop { get; set; }
    public List<DateTime> UsageHistory { get; set; } = [];
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(ChineseName) ? EnglishName : ChineseName;
    [JsonIgnore] public string StorageName => string.IsNullOrWhiteSpace(EnglishName) ? ChineseName : EnglishName;
    public bool Matches(string value) => !string.IsNullOrWhiteSpace(value) &&
        (string.Equals(value.Trim(), ChineseName, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(value.Trim(), EnglishName, StringComparison.OrdinalIgnoreCase));
}

public sealed class LocationDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string SortMode { get; set; } = "手动排序";
    public List<LocationEntry> Locations { get; set; } = [];
    public Dictionary<Guid, Guid> ShipLocations { get; set; } = [];
}

