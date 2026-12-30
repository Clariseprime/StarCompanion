using System.IO;
using System.Text.Json;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

public sealed class FleetStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    public string DataDirectory { get; }
    public string DataPath => Path.Combine(DataDirectory, "fleet.json");
    public string ImagesDirectory => Path.Combine(DataDirectory, "Images");
    public FleetStore(string dataDirectory) => DataDirectory = Path.GetFullPath(dataDirectory);
    public async Task<List<Ship>> LoadAsync()
    {
        Directory.CreateDirectory(DataDirectory); Directory.CreateDirectory(ImagesDirectory);
        if (!File.Exists(DataPath)) return [];
        try { await using var stream = UserDataProtection.OpenRead(DataPath); return await JsonSerializer.DeserializeAsync<List<Ship>>(stream, Options) ?? []; }
        catch (JsonException) { File.Move(DataPath, DataPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); return []; }
    }
    public async Task SaveAsync(IEnumerable<Ship> ships)
    {
        // Snapshot UI-owned mutable objects before the first await. Rapid clicks
        // can otherwise mutate the collection while serialization is in progress.
        var snapshot = ships.Select(ship => ship.Copy()).ToList();
        await _saveLock.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(DataDirectory); Directory.CreateDirectory(ImagesDirectory);
            var temp = DataPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var stream = new MemoryStream())
                {
                    await JsonSerializer.SerializeAsync(stream, snapshot, Options).ConfigureAwait(false);
                    UserDataProtection.WriteAllBytes(DataPath, stream.ToArray());
                }
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
        finally { _saveLock.Release(); }
    }
    public string CopyImage(string source)
    {
        Directory.CreateDirectory(ImagesDirectory); var target = Path.Combine(ImagesDirectory, Guid.NewGuid().ToString("N") + Path.GetExtension(source)); UserDataProtection.CopyIntoProtectedFile(source, target); return target;
    }
}
