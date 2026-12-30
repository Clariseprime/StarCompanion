namespace StarCitizenFleetManager.Models;

/// <summary>Read-only model data mapped from the GPT Home flight-ready catalog.</summary>
public sealed record ShipCatalogEntry
{
    public required string Id { get; init; }
    public required string NameEnglish { get; init; }
    public required string NameChinese { get; init; }
    public required string Manufacturer { get; init; }
    public string Role { get; init; } = "";
    public string Size { get; init; } = "";
    public string Dimensions { get; init; } = "";
    public string SearchText => $"{NameChinese} {NameEnglish} {Manufacturer} {Role} {Size}";
}
