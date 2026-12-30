using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StarCitizenFleetManager.Services;

/// <summary>Release user files use AES-GCM; the development build keeps its working data readable.</summary>
internal static class UserDataProtection
{
    private static readonly byte[] Magic = "SCUD"u8.ToArray();
    private static readonly byte[] Entropy = "STARCOMPANION-USER-DATA-KEY-V1"u8.ToArray();
    private static readonly byte[] Aad = "STARCOMPANION-USER-FILE-V1"u8.ToArray();
    private static readonly SemaphoreSlim KeyGate = new(1, 1);
    private static byte[]? _key;

    public static bool IsEncrypted(ReadOnlySpan<byte> bytes) => bytes.Length >= Magic.Length + 1 && bytes[..Magic.Length].SequenceEqual(Magic);

    internal static bool IsEncryptedFile(string path)
    {
        Span<byte> header = stackalloc byte[Magic.Length + 1];
        using var stream = File.OpenRead(path);
        var read = stream.Read(header);
        return IsEncrypted(header[..read]);
    }

    public static byte[] ReadAllBytes(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return IsEncrypted(bytes) ? Decrypt(bytes) : bytes;
    }

    public static string ReadAllText(string path)
    {
        var text = Encoding.UTF8.GetString(ReadAllBytes(path));
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    public static void WriteAllText(string path, string text) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));

    public static void WriteAllBytes(string path, ReadOnlySpan<byte> plaintext)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
#if DEBUG && STARCOMPANION_DEV
        var storedBytes = plaintext.ToArray();
#else
        var storedBytes = Encrypt(plaintext);
#endif
        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, storedBytes);
            File.Move(temp, fullPath, overwrite: true);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    public static Stream OpenRead(string path) => new MemoryStream(ReadAllBytes(path), writable: false);

    public static void CopyIntoProtectedFile(string sourcePath, string destinationPath)
    {
        var bytes = File.ReadAllBytes(sourcePath);
        WriteAllBytes(destinationPath, IsEncrypted(bytes) ? Decrypt(bytes) : bytes);
    }

    public static void EncryptDirectoryFiles(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFileName(file), "data-location.json", StringComparison.OrdinalIgnoreCase)) continue;
            var raw = File.ReadAllBytes(file);
            if (IsEncrypted(raw))
            {
#if DEBUG && STARCOMPANION_DEV
                WriteAllBytes(file, Decrypt(raw));
#else
                _ = Decrypt(raw);
#endif
                continue;
            }
#if !DEBUG || !STARCOMPANION_DEV
            WriteAllBytes(file, raw);
            var check = ReadAllBytes(file);
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(raw), SHA256.HashData(check)))
                throw new CryptographicException($"数据文件加密校验失败：{Path.GetFileName(file)}");
#endif
        }
    }

    private static byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(GetKey(), tag.Length)) aes.Encrypt(nonce, plaintext, cipher, tag, Aad);
        var result = new byte[Magic.Length + 1 + nonce.Length + tag.Length + cipher.Length];
        Magic.CopyTo(result, 0);
        result[Magic.Length] = 1;
        nonce.CopyTo(result, Magic.Length + 1);
        tag.CopyTo(result, Magic.Length + 1 + nonce.Length);
        cipher.CopyTo(result, Magic.Length + 1 + nonce.Length + tag.Length);
        return result;
    }

    private static byte[] Decrypt(ReadOnlySpan<byte> envelope)
    {
        var headerLength = Magic.Length + 1 + 12 + 16;
        if (envelope.Length < headerLength || !envelope[..Magic.Length].SequenceEqual(Magic) || envelope[Magic.Length] != 1)
            throw new CryptographicException("星伴数据文件格式不受支持或已损坏。");
        var nonce = envelope.Slice(Magic.Length + 1, 12);
        var tag = envelope.Slice(Magic.Length + 13, 16);
        var cipher = envelope[headerLength..];
        var plaintext = new byte[cipher.Length];
        using (var aes = new AesGcm(GetKey(), tag.Length)) aes.Decrypt(nonce, cipher, tag, plaintext, Aad);
        return plaintext;
    }

    private static byte[] GetKey()
    {
        if (_key is not null) return _key;
        KeyGate.Wait();
        try
        {
            if (_key is not null) return _key;
            var keyPath = UserDataLocation.ProtectionKeyPath;
            Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
            if (File.Exists(keyPath))
            {
                try { _key = ProtectedData.Unprotect(File.ReadAllBytes(keyPath), Entropy, DataProtectionScope.CurrentUser); }
                catch (CryptographicException ex) { throw new CryptographicException("无法解锁星伴数据密钥。请使用原 Windows 账户或从加密备份恢复数据。", ex); }
                if (_key.Length != 32) throw new CryptographicException("星伴数据密钥长度不正确；原始数据未被改写。");
                return _key;
            }

            // Never mint a replacement key over data that is already encrypted.
            // Doing so would turn a recoverable missing-key case into permanent
            // data loss by making the existing ciphertext appear corrupt.
            var activeDirectory = UserDataLocation.GetSavedDirectoryOrDefault();
            if (Directory.Exists(activeDirectory) && Directory.EnumerateFiles(activeDirectory, "*", SearchOption.AllDirectories)
                    .Any(path => !string.Equals(Path.GetFileName(path), "data-location.json", StringComparison.OrdinalIgnoreCase)
                        && IsEncryptedFile(path)))
                throw new CryptographicException("找不到星伴数据密钥，但检测到已有加密数据。为避免覆盖或损坏数据，已停止创建新密钥。请用原 Windows 账户恢复密钥，或从加密备份恢复数据。");

            var key = RandomNumberGenerator.GetBytes(32);
            var protectedKey = ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser);
            var temp = keyPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, protectedKey);
                try { File.Move(temp, keyPath); }
                catch (IOException) when (File.Exists(keyPath)) { }
                _key = ProtectedData.Unprotect(File.ReadAllBytes(keyPath), Entropy, DataProtectionScope.CurrentUser);
                if (_key.Length != 32) throw new CryptographicException("星伴数据密钥长度不正确。");
                return _key;
            }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
        }
        finally { KeyGate.Release(); }
    }
}
