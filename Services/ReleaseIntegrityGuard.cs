using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StarCitizenFleetManager.Services;

internal static class ReleaseIntegrityGuard
{
    private static readonly byte[] Magic = "SCIM1"u8.ToArray();
    private const string PublicKey = """
-----BEGIN PUBLIC KEY-----
MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEA8Elb0UXIiUROsAPRrScQ
0mj+7R+PCE7b6zyk46GQctjp+59RAeG6G/kdyTN3X4YBVz9nKor5lpVgrH3GvJBu
Edm2Y2VUWu2I1ehgkIDIpH3HEE+RnkEAcZj5EmTZ62fNTi0Lynfy34zUTLi2aM3H
U67qT+fOw0trpp8azpUA6eec+zBP9A4lFQCkia83lXzU4cJLGYc8JHHhpph4v5fI
1cLGX4JIyXpIn3UmO8MaYkarTHphCFv8pec4rDuf6pUb0siIvCPWsKBl7AS+sLqv
d6+qh40fGfTnU9p9qTt2KuCUpwEnbPVZxV1kTnfLx1x8bQAKj8ObtjSExQjZcnx1
SaTD+VHG1ud8sE+LbwnrRJrMkUnpm43V9HDcV37xF00cxaCfkThuQXGVZCV8wzpw
mRo75E4K1/shUbYy+Nu4HUIe0Rh4Qg/fw5C5LmI9YBjcCgxvuxQUi+3lQBgLK81x
WL4yAd8MJ1epyh3eVUnZ3ZSwOmt4jCFiNErpowmGHT9tAgMBAAE=
-----END PUBLIC KEY-----
""";
    private static readonly string[] RequiredFiles =
    [
        "星伴.exe",
        "StarCitizenFleetManager.dll",
        "StarCitizenFleetManager.deps.json",
        "StarCitizenFleetManager.runtimeconfig.json",
        "Cryptolens.Licensing.dll",
        "SkiaSharp.dll",
        "libSkiaSharp.dll",
        "cryptolens.activate-token",
        "Resources/Fonts/Alibaba/AlibabaPuHuiTi3-Regular.ttf",
        "Resources/Fonts/Alibaba/AlibabaPuHuiTi3-Medium.ttf",
        "Resources/Fonts/Alibaba/AlibabaPuHuiTi3-Bold.ttf",
        "Resources/Notices/Cryptolens.Licensing-LICENSE.txt",
        "Resources/Notices/SkiaSharp-LICENSE.txt",
        "Resources/Notices/SkiaSharp-THIRD-PARTY-NOTICES.txt"
    ];

    public static bool Verify(out string reason)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "starcompanion.integrity");
            var envelope = File.ReadAllBytes(path);
            var headerLength = Magic.Length + sizeof(int);
            if (envelope.Length < headerLength + sizeof(ushort) || !envelope.AsSpan(0, Magic.Length).SequenceEqual(Magic))
                throw new InvalidDataException("发行完整性清单缺失或格式不受支持。");

            var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(envelope.AsSpan(Magic.Length, sizeof(int)));
            if (payloadLength <= 0 || payloadLength > 64 * 1024 || envelope.Length < headerLength + payloadLength + sizeof(ushort))
                throw new InvalidDataException("发行完整性清单长度无效。");
            var payload = envelope.AsSpan(headerLength, payloadLength);
            var signatureLengthOffset = headerLength + payloadLength;
            var signatureLength = BinaryPrimitives.ReadUInt16LittleEndian(envelope.AsSpan(signatureLengthOffset, sizeof(ushort)));
            if (signatureLength == 0 || envelope.Length != signatureLengthOffset + sizeof(ushort) + signatureLength)
                throw new InvalidDataException("发行完整性签名长度无效。");

            using var rsa = RSA.Create();
            rsa.ImportFromPem(PublicKey);
            var signature = envelope.AsSpan(signatureLengthOffset + sizeof(ushort), signatureLength);
            if (!rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                throw new CryptographicException("发行完整性签名无效。");

            var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            using (var content = new MemoryStream(payload.ToArray(), writable: false))
            using (var reader = new BinaryReader(content, new UTF8Encoding(false, true)))
            {
                if (reader.ReadInt32() != 1 || reader.ReadInt32() != RequiredFiles.Length)
                    throw new InvalidDataException("发行完整性清单版本或文件数量不匹配。");
                for (var index = 0; index < RequiredFiles.Length; index++)
                {
                    var nameLength = reader.ReadUInt16();
                    if (nameLength == 0 || nameLength > 512) throw new InvalidDataException("发行完整性文件名长度无效。");
                    var nameBytes = reader.ReadBytes(nameLength);
                    var hash = reader.ReadBytes(32);
                    if (nameBytes.Length != nameLength || hash.Length != 32) throw new InvalidDataException("发行完整性清单已截断。");
                    var name = new UTF8Encoding(false, true).GetString(nameBytes);
                    if (!entries.TryAdd(name, hash)) throw new InvalidDataException("发行完整性清单包含重复文件。");
                }
                if (content.Position != content.Length) throw new InvalidDataException("发行完整性清单包含多余数据。");
            }

            foreach (var relative in RequiredFiles)
            {
                if (!entries.TryGetValue(relative, out var expectedHash)) throw new InvalidDataException("必要的程序文件未纳入完整性检查。");
                var local = relative.Replace('/', Path.DirectorySeparatorChar);
                var file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, local));
                var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)) + Path.DirectorySeparatorChar;
                if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("完整性清单包含不安全的文件路径。");
                using var stream = File.OpenRead(file);
                var actualHash = SHA256.HashData(stream);
                if (expectedHash.Length != actualHash.Length || !CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
                    throw new CryptographicException("程序文件完整性校验失败。");
            }

            reason = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException or ArgumentException or FormatException)
        {
            reason = ex.Message;
            return false;
        }
    }

}
