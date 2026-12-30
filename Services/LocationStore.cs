using System.IO;
using System.Text.Json;
using StarCitizenFleetManager.Models;
namespace StarCitizenFleetManager.Services;

public sealed class LocationStore(string directory)
{
    private readonly string _path = Path.Combine(directory, "locations.json");
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public async Task<LocationDocument> LoadAsync()
    {
        if (!File.Exists(_path)) return new();
        await using var stream = UserDataProtection.OpenRead(_path);
        return await JsonSerializer.DeserializeAsync<LocationDocument>(stream, Options)
            ?? throw new InvalidDataException("地点数据为空，请检查 locations.json。");
    }
    public async Task SaveAsync(LocationDocument document)
    {
        var snapshot = JsonSerializer.Serialize(document, Options);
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
