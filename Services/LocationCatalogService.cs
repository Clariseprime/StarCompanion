using System.IO;
using System.Reflection;
using System.Text.Json;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

public static class LocationCatalogService
{
    private const string ResourceName = "StarCitizenFleetManager.Data.location-catalog.json";
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static async Task<IReadOnlyList<LocationCatalogEntry>> LoadEmbeddedAsync()
    {
        await using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("程序内置地点目录缺失。");
        var entries = await JsonSerializer.DeserializeAsync<List<LocationCatalogEntry>>(stream, Options)
            ?? throw new InvalidDataException("程序内置地点目录为空。");
        if (entries.Any(entry => string.IsNullOrWhiteSpace(entry.NameChinese) ||
                                 string.IsNullOrWhiteSpace(entry.NameEnglish) ||
                                 string.IsNullOrWhiteSpace(entry.System) ||
                                 string.IsNullOrWhiteSpace(entry.Type)))
            throw new InvalidDataException("程序内置地点目录包含缺少名称或分类的记录。");
        return entries;
    }
}
