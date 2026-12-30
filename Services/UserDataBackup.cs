using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

internal static class UserDataBackup
{
    private static readonly byte[] Magic = "SCB1"u8.ToArray();
    private const int Iterations = 600_000;
    private const long MaximumBackupBytes = 1_500_000_000;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static void Export(string sourceDirectory, string destinationFile, string passphrase)
    {
        ValidatePassphrase(passphrase);
        using var archiveBytes = new MemoryStream();
        long sourceBytes = 0;
        using (var archive = new ZipArchive(archiveBytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in EnumerateFiles(sourceDirectory))
            {
                var relative = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
                if (relative.Equals("data-location.json", StringComparison.OrdinalIgnoreCase)) continue;
                var entry = archive.CreateEntry(relative, CompressionLevel.Optimal);
                using var output = entry.Open();
                var bytes = UserDataProtection.ReadAllBytes(file);
                try
                {
                    sourceBytes += bytes.LongLength;
                    if (sourceBytes > MaximumBackupBytes) throw new InvalidDataException("用户数据超过加密备份的安全容量上限。");
                    output.Write(bytes);
                }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
        }
        if (archiveBytes.Length > MaximumBackupBytes) throw new InvalidDataException("加密备份超过安全容量上限。");

        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = archiveBytes.ToArray();
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            using (var aes = new AesGcm(key, tag.Length)) aes.Encrypt(nonce, plain, cipher, tag, Magic);
            var envelope = new byte[Magic.Length + salt.Length + nonce.Length + tag.Length + cipher.Length];
            Magic.CopyTo(envelope, 0); salt.CopyTo(envelope, Magic.Length);
            nonce.CopyTo(envelope, Magic.Length + salt.Length); tag.CopyTo(envelope, Magic.Length + salt.Length + nonce.Length);
            cipher.CopyTo(envelope, Magic.Length + salt.Length + nonce.Length + tag.Length);
            if (envelope.LongLength > MaximumBackupBytes) throw new InvalidDataException("加密备份超过安全容量上限。");
            WriteAtomic(destinationFile, envelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(cipher);
        }
    }

    public static void RestoreToNewDirectory(string backupFile, string destinationDirectory, string passphrase)
    {
        ValidatePassphrase(passphrase);
        var envelope = File.ReadAllBytes(backupFile);
        var header = Magic.Length + 16 + 12 + 16;
        if (envelope.Length < header || envelope.Length > MaximumBackupBytes || !envelope.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("这不是受支持的星伴加密备份，或备份文件已损坏。");
        var salt = envelope.AsSpan(Magic.Length, 16);
        var nonce = envelope.AsSpan(Magic.Length + 16, 12);
        var tag = envelope.AsSpan(Magic.Length + 28, 16);
        var cipher = envelope.AsSpan(header);
        var plain = new byte[cipher.Length];
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Iterations, HashAlgorithmName.SHA256, 32);
        try { using var aes = new AesGcm(key, tag.Length); aes.Decrypt(nonce, cipher, tag, plain, Magic); }
        catch (CryptographicException ex) { throw new CryptographicException("备份密码不正确，或备份数据已损坏。现有数据未受影响。", ex); }
        finally { CryptographicOperations.ZeroMemory(key); }

        if (Directory.Exists(destinationDirectory)) throw new IOException("恢复目标已存在；没有覆盖任何文件。");
        Directory.CreateDirectory(destinationDirectory);
        try
        {
            using var input = new MemoryStream(plain, writable: false);
            using var archive = new ZipArchive(input, ZipArchiveMode.Read);
            long expanded = 0;
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                expanded += entry.Length;
                if (expanded > MaximumBackupBytes) throw new InvalidDataException("备份展开后的大小超过安全上限。");
                var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Any(part => part is ".." or "."))
                    throw new InvalidDataException("备份中包含不安全的文件路径。");
                if (relative.Equals("data-location.json", StringComparison.OrdinalIgnoreCase)) continue;
                if (!relative.StartsWith("Images" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    (relative.Contains(Path.DirectorySeparatorChar) || !relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("备份包含星伴用户数据目录之外的文件。");
                var target = Path.GetFullPath(Path.Combine(destinationDirectory, relative));
                var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationDirectory)) + Path.DirectorySeparatorChar;
                if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("备份文件路径越界。");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var entryStream = entry.Open();
                using var fileBytes = new MemoryStream();
                entryStream.CopyTo(fileBytes);
                UserDataProtection.WriteAllBytes(target, fileBytes.ToArray());
            }
        }
        catch
        {
            // Keep the partial encrypted directory for manual recovery; never remove
            // the existing data or silently discard what was restored.
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }

        RepairImagePaths(destinationDirectory);
        UserDataLocation.VerifyRestoredDirectory(destinationDirectory);
    }

    private static void RepairImagePaths(string directory)
    {
        var fleet = Path.Combine(directory, "fleet.json");
        if (!File.Exists(fleet)) return;
        var ships = JsonSerializer.Deserialize<List<Ship>>(UserDataProtection.ReadAllText(fleet), JsonOptions) ?? [];
        var images = Path.Combine(directory, "Images");
        foreach (var ship in ships)
        {
            if (string.IsNullOrWhiteSpace(ship.ImagePath)) continue;
            var candidate = Path.Combine(images, Path.GetFileName(ship.ImagePath));
            if (File.Exists(candidate)) ship.ImagePath = candidate;
        }
        UserDataProtection.WriteAllText(fleet, JsonSerializer.Serialize(ships, JsonOptions));
    }

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly)) yield return file;
        var images = Path.Combine(root, "Images");
        if (Directory.Exists(images))
            foreach (var image in Directory.EnumerateFiles(images, "*", SearchOption.AllDirectories)) yield return image;
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, full, overwrite: true); }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    private static void ValidatePassphrase(string passphrase)
    {
        if (passphrase.Length < 12) throw new ArgumentException("为保护换机备份，请设置至少 12 个字符的备份密码。");
    }
}
