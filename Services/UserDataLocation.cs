using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

/// <summary>Resolves and migrates the user's writable data directory.</summary>
public static class UserDataLocation
{
    private static string LocalLocatorPath => Path.Combine(ScopeDirectory, "user-data-location.json");
    private static string DefaultLocatorPath => LocalLocatorPath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string DefaultDirectory => Path.Combine(ScopeDirectory, "Data");
    public static string ScopeDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarCompanion", IsDevelopmentBuild ? "Development" : "Beta");
    public static string ProtectionKeyPath => Path.Combine(ScopeDirectory, "user-data-key.dpapi");
    internal static string GetSavedDirectoryOrDefault() => TryReadLocation(LocalLocatorPath, out var saved) && saved is not null ? saved : DefaultDirectory;
    private static string OldDefaultDirectory => Path.Combine(AppContext.BaseDirectory, $"{Environment.UserName}'s manger Data");
    private static bool IsDevelopmentBuild
    {
#if DEBUG && STARCOMPANION_DEV
        get => true;
#else
        get => false;
#endif
    }
    private static string PreviousDirectory => Path.Combine(AppContext.BaseDirectory, $"{Environment.UserName} smanger data");
    public static string LegacyDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarCitizenFleetManager");

    public static string Initialize()
    {
        Directory.CreateDirectory(ScopeDirectory);
        var hasSavedLocation = TryReadLocation(LocalLocatorPath, out var savedDirectory);
        var directory = hasSavedLocation ? savedDirectory! : DefaultDirectory;

        if (!hasSavedLocation)
        {
            var legacy = FindLegacyDataDirectory();
            if (legacy is not null && !SamePath(legacy, directory))
            {
                directory = FindFreshDirectory(DefaultDirectory);
                var staging = directory + ".migration-" + Guid.NewGuid().ToString("N");
                Migrate(legacy, staging, requireEmptyDestination: true, publishedDirectory: directory);
                VerifyDataDirectory(staging);
                Directory.Move(staging, directory); // source remains intact as a rollback copy
            }
        }

#if DEBUG && STARCOMPANION_DEV
        UserDataProtection.EncryptDirectoryFiles(directory); // In the development build this converts older encrypted files to plaintext.
#endif

        if (Directory.Exists(directory) && ContainsPlaintextData(directory))
        {
            var protectedDirectory = FindFreshDirectory(DefaultDirectory + "-Encrypted");
            var staging = protectedDirectory + ".migration-" + Guid.NewGuid().ToString("N");
            Migrate(directory, staging, requireEmptyDestination: true, publishedDirectory: protectedDirectory);
            VerifyDataDirectory(staging);
            Directory.Move(staging, protectedDirectory); // keep the original plaintext folder untouched
            directory = protectedDirectory;
        }

        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory, "Images"));
        SaveLocation(directory);
        return directory;
    }

    public static void Transfer(string sourceDirectory, string destinationDirectory)
    {
        var source = Path.GetFullPath(sourceDirectory);
        var destination = Path.GetFullPath(destinationDirectory);
        if (SamePath(source, destination)) throw new InvalidOperationException("所选文件夹已经是当前数据文件夹。");
        var sourcePrefix = Path.TrimEndingDirectorySeparator(source) + Path.DirectorySeparatorChar;
        if (destination.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("目标文件夹不能位于当前数据文件夹内部。请选择其他位置。");
        string? emptyDestinationBackup = null;
        if (Directory.Exists(destination))
        {
            if (Directory.EnumerateFileSystemEntries(destination).Any())
                throw new InvalidOperationException("目标文件夹并非空文件夹。请选择其他文件夹，以免覆盖其中的文件。");
            emptyDestinationBackup = destination + ".empty-before-transfer-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.Move(destination, emptyDestinationBackup);
        }
        var staging = destination + ".transfer-" + Guid.NewGuid().ToString("N");
        try
        {
            Migrate(source, staging, requireEmptyDestination: true, publishedDirectory: destination);
            VerifyDataDirectory(staging);
            Directory.Move(staging, destination);
            SaveLocation(destination);
        }
        catch
        {
            // Leave the staging copy available for recovery and diagnostics.
            if (emptyDestinationBackup is not null && !Directory.Exists(destination))
                Directory.Move(emptyDestinationBackup, destination);
            throw;
        }
    }

    private static string FindFreshDirectory(string preferred)
    {
        if (!Directory.Exists(preferred)) return preferred;
        for (var index = 2; index < 1000; index++)
        {
            var candidate = preferred + "-" + index;
            if (!Directory.Exists(candidate)) return candidate;
        }
        throw new IOException("无法为加密数据创建一个新的安全目录；现有目录均已保留。 ");
    }

    private static bool TryReadLocation(string locatorPath, out string? directory)
    {
        directory = null;
        try
        {
            if (!File.Exists(locatorPath)) return false;
            var saved = JsonSerializer.Deserialize<LocationSettings>(File.ReadAllText(locatorPath));
            if (string.IsNullOrWhiteSpace(saved?.Directory)) return false;
            directory = Path.GetFullPath(saved.Directory);
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or NotSupportedException) { return false; }
    }

    private static string? FindLegacyDataDirectory()
    {
        var locatorCandidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "data-location.json"),
            Path.Combine(OldDefaultDirectory, "data-location.json"),
            Path.Combine(PreviousDirectory, "data-location.json"),
            Path.Combine(LegacyDirectory, "data-location.json")
        };

        foreach (var shortcut in FindLegacyShortcuts())
        {
            var executableDirectory = Path.GetDirectoryName(shortcut);
            if (string.IsNullOrWhiteSpace(executableDirectory)) continue;
            locatorCandidates.Add(Path.Combine(executableDirectory, $"{Environment.UserName}'s manger Data", "data-location.json"));
            locatorCandidates.Add(Path.Combine(executableDirectory, "data-location.json"));
        }

        foreach (var locator in locatorCandidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!TryReadLocation(locator, out var saved) || saved is null) continue;
            if (HasUserData(saved)) return saved;
        }

        foreach (var fallback in new[] { OldDefaultDirectory, PreviousDirectory, LegacyDirectory })
            if (HasUserData(fallback)) return fallback;
        return null;
    }

    private static IEnumerable<string> FindLegacyShortcuts()
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) yield break;
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "星伴")
        };
        foreach (var folder in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] shortcuts;
            try { shortcuts = Directory.EnumerateFiles(folder, "*.lnk", SearchOption.TopDirectoryOnly).Where(path => Path.GetFileName(path).Contains("星伴", StringComparison.OrdinalIgnoreCase)).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var shortcut in shortcuts)
            {
                object? shell = null;
                object? link = null;
                string? target = null;
                try
                {
                    shell = Activator.CreateInstance(shellType);
                    link = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, [shortcut]);
                    target = (string?)link?.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, link, null);
                }
                catch { }
                finally
                {
                    if (link is not null && System.Runtime.InteropServices.Marshal.IsComObject(link)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
                    if (shell is not null && System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
                }
                if (!string.IsNullOrWhiteSpace(target) && Path.GetFileName(target).Equals("星伴.exe", StringComparison.OrdinalIgnoreCase)) yield return target;
            }
        }
    }

    private static bool HasUserData(string directory)
    {
        if (!Directory.Exists(directory)) return false;
        try { return EnumerateUserFiles(directory).Any(); }
        catch (IOException) { return false; }
    }

    private static IEnumerable<string> EnumerateUserFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
            if (!Path.GetFileName(file).Equals("data-location.json", StringComparison.OrdinalIgnoreCase)) yield return file;
        var images = Path.Combine(directory, "Images");
        if (Directory.Exists(images))
            foreach (var image in Directory.EnumerateFiles(images, "*", SearchOption.AllDirectories)) yield return image;
    }

    private static bool ContainsPlaintextData(string directory)
    {
#if DEBUG && STARCOMPANION_DEV
        return false;
#else
        foreach (var file in EnumerateUserFiles(directory))
            if (!UserDataProtection.IsEncryptedFile(file)) return true;
        return false;
#endif
    }

    private static void VerifyDataDirectory(string directory)
    {
        UserDataProtection.EncryptDirectoryFiles(directory);
        foreach (var file in EnumerateUserFiles(directory))
        {
            var bytes = File.ReadAllBytes(file);
#if DEBUG && STARCOMPANION_DEV
            if (UserDataProtection.IsEncrypted(bytes)) throw new CryptographicException($"开发版文件未能转换为明文：{Path.GetFileName(file)}");
#else
            if (!UserDataProtection.IsEncrypted(bytes)) throw new CryptographicException($"文件尚未完成加密：{Path.GetFileName(file)}");
#endif
            _ = UserDataProtection.ReadAllBytes(file);
        }
    }

    public static void VerifyRestoredDirectory(string directory) => VerifyDataDirectory(directory);
    public static string CreateRestoreDirectory() => FindFreshDirectory(DefaultDirectory + "-Restored");
    public static void ActivateRestoredDirectory(string directory) => SaveLocation(Path.GetFullPath(directory));

    private static void Migrate(string source, string destination, bool requireEmptyDestination, string? publishedDirectory = null)
    {
        if (!Directory.Exists(source))
        {
            Directory.CreateDirectory(destination);
            return;
        }

        if (requireEmptyDestination && Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
            throw new InvalidOperationException("暂存文件夹并非空文件夹；没有覆盖其中的内容。");

        Directory.CreateDirectory(destination);
        var sourceImages = Path.Combine(source, "Images");
        var targetImages = Path.Combine(destination, "Images");
        Directory.CreateDirectory(targetImages);
        var imageMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(sourceImages))
        {
            foreach (var file in Directory.EnumerateFiles(sourceImages, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(sourceImages, file);
                var target = Path.Combine(targetImages, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target)) target = Path.Combine(targetImages, Guid.NewGuid().ToString("N") + Path.GetExtension(file));
                UserDataProtection.CopyIntoProtectedFile(file, target);
                // The staging directory is renamed after transfer. Persist final paths.
                imageMap[Path.GetFullPath(file)] = publishedDirectory is null ? target
                    : Path.Combine(publishedDirectory, Path.GetRelativePath(destination, target));
            }
        }

        foreach (var file in Directory.EnumerateFiles(source, "*.json", SearchOption.TopDirectoryOnly))
        {
            if (string.Equals(Path.GetFileName(file), "data-location.json", StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(destination, Path.GetFileName(file));
            if (!File.Exists(target)) UserDataProtection.CopyIntoProtectedFile(file, target);
        }

        var sourceFleet = Path.Combine(source, "fleet.json");
        var destinationFleet = Path.Combine(destination, "fleet.json");
        if (File.Exists(sourceFleet))
        {
            var sourceShips = ReadShips(sourceFleet);
            var targetShips = File.Exists(destinationFleet) ? ReadShips(destinationFleet) : [];
            var knownIds = targetShips.Select(ship => ship.Id).ToHashSet();
            targetShips.AddRange(sourceShips.Where(ship => knownIds.Add(ship.Id)));
            // The destination may already contain the copied source fleet. Rewrite
            // the final merged list, including records deduplicated by stable ID.
            foreach (var ship in targetShips)
            {
                if (!string.IsNullOrWhiteSpace(ship.ImagePath) &&
                    imageMap.TryGetValue(Path.GetFullPath(ship.ImagePath), out var newImage))
                    ship.ImagePath = newImage;
            }
            UserDataProtection.WriteAllText(destinationFleet, JsonSerializer.Serialize(targetShips, JsonOptions));
        }
    }

    private static List<Ship> ReadShips(string path)
    {
        try { return JsonSerializer.Deserialize<List<Ship>>(UserDataProtection.ReadAllText(path), JsonOptions) ?? []; }
        catch (JsonException ex) { throw new InvalidDataException($"舰队数据无法读取：{Path.GetFileName(path)}。原文件已保留。", ex); }
    }

    private static void SaveLocation(string directory)
    {
        var locator = DefaultLocatorPath;
        try { Directory.CreateDirectory(DefaultDirectory); }
        catch (UnauthorizedAccessException) { locator = LocalLocatorPath; }
        try
        {
            var parent = Path.GetDirectoryName(locator)!;
            Directory.CreateDirectory(parent);
            var temporary = locator + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new LocationSettings(directory), JsonOptions));
            File.Move(temporary, locator, true);
            try { SaveUninstallerLocation(directory); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (UnauthorizedAccessException) when (!string.Equals(locator, LocalLocatorPath, StringComparison.OrdinalIgnoreCase))
        {
            var fallback = LocalLocatorPath;
            Directory.CreateDirectory(Path.GetDirectoryName(fallback)!);
            var temporary = fallback + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new LocationSettings(directory), JsonOptions));
            File.Move(temporary, fallback, true);
            try { SaveUninstallerLocation(directory); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void SaveUninstallerLocation(string directory)
    {
        var path = Path.Combine(ScopeDirectory, "user-data-location.ini");
        var temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(ScopeDirectory);
            File.WriteAllText(temporary, $"[Location]{Environment.NewLine}Directory={directory}{Environment.NewLine}", new UnicodeEncoding(false, true));
            File.Move(temporary, path, true);
        }
        finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
    }

    private static bool SamePath(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
        StringComparison.OrdinalIgnoreCase);

    private sealed record LocationSettings(string Directory);
}

