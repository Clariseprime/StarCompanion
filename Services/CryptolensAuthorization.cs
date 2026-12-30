using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SKM.V3;
using SKM.V3.Methods;
using SKM.V3.Models;

namespace StarCitizenFleetManager.Services;

internal enum AuthorizationState
{
    Authorized,
    NeedsActivation,
    MissingAccessToken,
    Rejected,
    NetworkUnavailable,
    InvalidCache
}

internal sealed record AuthorizationResult(AuthorizationState State, string Message, string? LicenseKey = null)
{
    public bool IsAuthorized => State == AuthorizationState.Authorized;
}

internal sealed record AuthorizationDetails(
    AuthorizationState State,
    string Message,
    string? LicenseKey,
    DateTime? LastSuccessfulOnlineCheckUtc,
    DateTime? ExpiresAt,
    TimeSpan? OfflineRemaining);

/// <summary>Cryptolens Web API 3 activation and DPAPI-protected local authorization state.</summary>
internal sealed class CryptolensAuthorization
{
    internal const int ProductId = 33488;
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromDays(7);
    private const string PublicKey = "<RSAKeyValue><Modulus>toC1pX4HSu1rfvcN+8RSgyqNP5xGqZ3AyNL2v/F6KqIWiTl5HcQPsAa+CW0if2WxQm91t+hzX843iYFh1pvosMJXmgID6vtyWgKWk1o/psZJHsWE7xOHVKLW2ZcM0RGqHWN1Nx/iRqPQKymOZn5A2uHCddY24pcX3QuO588JlYWkOyG92dxMYObOs7of/cHWTV8xlugqtAb7tt6tUG0wnTZ/6UaphY3PEfdX9Ktz4gWEWpr3EtOyzS22qYNbEDMhv0iCJAfPczNLMaxd5mvUWk3Avqdphq2iYE0gMRY6SqQQC81/n7N4OMePPSLZCHzAhVdwxVoZ4e3T9S5RT9Ai3Q==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
    private static readonly string StateDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarCitizenFleetManager");
    private static readonly string TokenPath = Path.Combine(StateDirectory, "cryptolens.access-token.dpapi");
    private const string PackagedTokenFileName = "cryptolens.activate-token";
    private static readonly string DevicePath = Path.Combine(StateDirectory, "cryptolens.device-id.dpapi");
    private static readonly string CachePath = Path.Combine(StateDirectory, "cryptolens.license-cache.dpapi");
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public async Task<AuthorizationResult> CheckAtStartupAsync(CancellationToken cancellationToken = default)
    {
        var cache = ReadCache();
        if (cache is null)
            return HasAccessToken
                ? new(AuthorizationState.NeedsActivation, "请输入卡密以开始激活。")
                : new(AuthorizationState.MissingAccessToken, "本机尚未配置授权服务，请先安全写入 Access Token 后再激活。");

        var deviceCode = GetDeviceCode();
        var validation = Validate(cache.SerializedLicense, cache.LicenseKey, deviceCode, out _, out var signedAge, permitExpiredSignatureForRefresh: true);
        if (validation is not null)
        {
            DeleteCache();
            return new(AuthorizationState.InvalidCache, validation);
        }

        if (signedAge < RefreshInterval)
            return new(AuthorizationState.Authorized, "授权有效。", cache.LicenseKey);

        var token = ReadAccessToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            if (signedAge < RefreshInterval)
                return new(AuthorizationState.Authorized, "授权有效，联网校验配置暂不可用。", cache.LicenseKey);
            return new(AuthorizationState.MissingAccessToken, "需要联网校验，但本机尚未配置授权服务。");
        }

        return await ActivateOnlineAsync(cache.LicenseKey, token, deviceCode, cache, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AuthorizationResult> ActivateAsync(string enteredKey, CancellationToken cancellationToken = default)
    {
        var token = ReadAccessToken();
        if (string.IsNullOrWhiteSpace(token))
            return new(AuthorizationState.MissingAccessToken, "本机尚未配置授权服务，当前无法发送激活请求。请先使用随开发资料提供的安全配置工具写入 Access Token。");

        var key = enteredKey.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (NormalizeKey(key).Length < 8)
            return new(AuthorizationState.Rejected, "请检查卡密格式后重试。");

        return await ActivateOnlineAsync(key, token, GetDeviceCode(), ReadCache(), cancellationToken).ConfigureAwait(false);
    }

    public TimeSpan? GetTimeUntilRefresh(string key)
    {
        var cache = ReadCache();
        if (cache is null || !string.Equals(cache.LicenseKey, key, StringComparison.OrdinalIgnoreCase)) return null;
        var validation = Validate(cache.SerializedLicense, cache.LicenseKey, GetDeviceCode(), out _, out var age);
        return validation is null ? RefreshInterval - age : TimeSpan.Zero;
    }

    public AuthorizationDetails GetAuthorizationDetails(string? expectedKey)
    {
        var cache = ReadCache();
        if (cache is null)
            return new(HasAccessToken ? AuthorizationState.NeedsActivation : AuthorizationState.MissingAccessToken,
                HasAccessToken ? "尚无有效的本机许可缓存。" : "本机授权服务配置不可用。", null, null, null, null);

        if (!string.IsNullOrWhiteSpace(expectedKey) &&
            !string.Equals(NormalizeKey(cache.LicenseKey), NormalizeKey(expectedKey), StringComparison.OrdinalIgnoreCase))
            return new(AuthorizationState.InvalidCache, "本机许可与当前授权不匹配。", null, null, null, null);

        var validation = Validate(cache.SerializedLicense, cache.LicenseKey, GetDeviceCode(), out var license,
            out var signedAge, permitExpiredSignatureForRefresh: true);
        if (validation is not null || license is null)
            return new(AuthorizationState.InvalidCache, validation ?? "本机签名许可无法读取。", null, null, null, null);

        var signedUtc = license.SignDate.Kind == DateTimeKind.Utc
            ? license.SignDate
            : DateTime.SpecifyKind(license.SignDate, DateTimeKind.Utc);
        DateTime? expiresAt = license.Expires == default
            ? null
            : DateTime.SpecifyKind(license.Expires, DateTimeKind.Unspecified);
        var offlineRemaining = signedAge < RefreshInterval
            ? RefreshInterval - signedAge
            : TimeSpan.Zero;
        var state = signedAge < RefreshInterval ? AuthorizationState.Authorized : AuthorizationState.NetworkUnavailable;
        var message = state == AuthorizationState.Authorized
            ? "本机签名许可、设备绑定及有效期校验正常。"
            : "本次签名许可已达到 7 天联网校验时间。";

        return new(state, message, cache.LicenseKey, signedUtc, expiresAt, offlineRemaining);
    }

    internal bool IsAuthorizedForMainWindow(string? expectedKey)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(expectedKey)) return false;
            var cache = ReadCache();
            return cache is not null && cache.ProductId == ProductId &&
                string.Equals(NormalizeKey(cache.LicenseKey), NormalizeKey(expectedKey), StringComparison.OrdinalIgnoreCase) &&
                Validate(cache.SerializedLicense, cache.LicenseKey, GetDeviceCode(), out _, out _) is null;
        }
        catch { return false; }
    }

    public Task<AuthorizationResult> RevalidateAsync(string key, CancellationToken cancellationToken = default)
    {
        var token = ReadAccessToken();
        var apiKey = key.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        var deviceCode = GetDeviceCode();
        var cache = ReadCache();
        if (string.IsNullOrWhiteSpace(token))
            return Task.FromResult(cache is null
                ? new AuthorizationResult(AuthorizationState.MissingAccessToken, "本机尚未配置授权服务。")
                : UsePreviousCacheAfterNetworkFailure(cache, deviceCode));
        return ActivateOnlineAsync(apiKey, token, deviceCode, cache, cancellationToken);
    }

    public bool HasAccessToken => !string.IsNullOrWhiteSpace(ReadAccessToken());

    private async Task<AuthorizationResult> ActivateOnlineAsync(string key, string token, string deviceCode,
        CacheEnvelope? previousCache, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await Task.Run(() => Key.Activate(token, new ActivateModel
            {
                ProductId = ProductId,
                Key = key,
                MachineCode = deviceCode,
                Sign = true,
            }), cancellationToken).ConfigureAwait(false);

            if (response is null || response.Result == ResultType.Error)
            {
                var detail = response?.Message;
                if (IsConfirmedNetworkFailure(detail))
                    return UsePreviousCacheAfterNetworkFailure(previousCache, deviceCode);

                DeleteCache();
                return new(AuthorizationState.Rejected, DescribeActivationFailure(detail, key, token));
            }

            if (response.Result != ResultType.Success || response.LicenseKey is null)
            {
                DeleteCache();
                return new(AuthorizationState.Rejected, "授权平台未返回可验证的签名许可，请检查卡密或联系支持。");
            }

            var signed = response.LicenseKey;
            var signedText = signed.SaveAsString();
            var invalid = Validate(signedText, key, deviceCode, out _, out _);
            if (invalid is not null)
            {
                DeleteCache();
                return new(AuthorizationState.Rejected, invalid);
            }

            WriteCache(new CacheEnvelope(ProductId, key, signedText));
            return new(AuthorizationState.Authorized, "激活成功，欢迎登舰，舰长。", key);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(AuthorizationState.NetworkUnavailable, "激活已取消。");
        }
        catch (Exception ex) when (IsConfirmedNetworkException(ex))
        {
            return UsePreviousCacheAfterNetworkFailure(previousCache, deviceCode);
        }
        catch
        {
            DeleteCache();
            return new(AuthorizationState.Rejected, "授权校验未能完成，许可缓存已停用。请检查卡密后重试；若仍失败，请联系支持。");
        }
    }

    private AuthorizationResult UsePreviousCacheAfterNetworkFailure(CacheEnvelope? cache, string deviceCode)
    {
        if (cache is null) return new(AuthorizationState.NetworkUnavailable, "无法连接授权平台。首次激活必须联网，请检查网络后重试。");
        var invalid = Validate(cache.SerializedLicense, cache.LicenseKey, deviceCode, out _, out var age);
        if (invalid is null && age < RefreshInterval)
            return new(AuthorizationState.Authorized, "暂时无法连接授权平台，使用仍在 7 天有效期内的签名授权。", cache.LicenseKey);

        DeleteCache();
        return new(AuthorizationState.NetworkUnavailable, "无法连接授权平台，且离线授权已超过 7 天。请联网后重新校验。");
    }

    private static string? Validate(string serializedLicense, string expectedKey, string deviceCode,
        out LicenseKey? license, out TimeSpan signedAge, bool permitExpiredSignatureForRefresh = false)
    {
        license = null;
        signedAge = TimeSpan.MaxValue;
        try
        {
            license = new LicenseKey().LoadFromString(PublicKey, serializedLicense);
            if (license is null || !license.IsValid(PublicKey)) return "本地签名许可无效，已停止使用。请重新激活。";
            if (license.ProductId != ProductId) return "此许可不属于星伴产品，已停止使用。";
            if (!string.Equals(NormalizeKey(license.Key), NormalizeKey(expectedKey), StringComparison.OrdinalIgnoreCase))
                return "本地许可与当前卡密不匹配，已停止使用。";
            if (license.SignDate == default) return "许可缺少平台签名时间，已停止使用。";
            var signedUtc = license.SignDate.Kind == DateTimeKind.Utc
                ? license.SignDate : DateTime.SpecifyKind(license.SignDate, DateTimeKind.Utc);
            signedAge = DateTime.UtcNow - signedUtc;
            if (signedAge < TimeSpan.FromMinutes(-5)) return "系统时间早于许可签名时间，请校准系统时间后重试。";
            if (signedAge >= RefreshInterval && !permitExpiredSignatureForRefresh) return "离线授权已超过 7 天，请联网重新校验。";
            var signatureIsValid = permitExpiredSignatureForRefresh
                ? license.HasValidSignature(PublicKey) is not null
                : license.HasValidSignature(PublicKey, (int)RefreshInterval.TotalDays) is not null;
            if (!signatureIsValid)
                return "许可签名已过期或无法验证，请联网重新校验。";
            if (license.IsNotBlocked() is null) return "此卡密已被停用，授权已失效。";
            if (license.HasNotExpired(checkWithInternetTime: false, allowUsagOnExpirationDate: false) is null)
                return "此卡密已过期，授权已失效。";
            if (license.IsOnRightMachine(deviceCode, isFloatingLicense: false, allowOverdraft: false) is null)
                return "此许可未绑定到当前设备，授权已失效。";
            return null;
        }
        catch
        {
            license = null;
            return "本地签名许可无法读取或校验，已停止使用。请重新激活。";
        }
    }

    private static CacheEnvelope? ReadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            var clear = Dpapi.Unprotect(File.ReadAllBytes(CachePath));
            try
            {
                var cache = JsonSerializer.Deserialize<CacheEnvelope>(clear, JsonOptions);
                return cache?.ProductId == ProductId && !string.IsNullOrWhiteSpace(cache.LicenseKey) &&
                       !string.IsNullOrWhiteSpace(cache.SerializedLicense) ? cache : null;
            }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch { return null; }
    }

    private static void WriteCache(CacheEnvelope cache)
    {
        Directory.CreateDirectory(StateDirectory);
        var clear = JsonSerializer.SerializeToUtf8Bytes(cache);
        try { WriteProtectedFile(CachePath, clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static string? ReadAccessToken()
    {
        try
        {
            if (File.Exists(TokenPath))
            {
                var clear = Dpapi.Unprotect(File.ReadAllBytes(TokenPath));
                try
                {
                    var localToken = Encoding.UTF8.GetString(clear).Trim();
                    if (IsAccessTokenFormat(localToken)) return localToken;
                }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
        }
        catch { /* Fall back to the packaged Activate-only token in Release. */ }

#if !STARCOMPANION_DEV
        return ReadPackagedAccessToken(AppContext.BaseDirectory);
#else
        return null;
#endif
    }

#if !STARCOMPANION_DEV
    private static string? ReadPackagedAccessToken(string applicationDirectory)
    {
        // Release builds carry the product-scoped, Activate-only token beside the app.
        // It is injected into the release output by the local publishing script, never into source.
        try
        {
            var packagedPath = Path.Combine(applicationDirectory, PackagedTokenFileName);
            if (!File.Exists(packagedPath)) return null;
            var packagedToken = File.ReadAllText(packagedPath, Encoding.UTF8).Trim();
            return IsAccessTokenFormat(packagedToken) ? packagedToken : null;
        }
        catch { return null; }
    }
#endif

    private static bool IsAccessTokenFormat(string token) =>
        Regex.IsMatch(token, @"\AWy[A-Za-z0-9+/]+={0,2}\z", RegexOptions.CultureInvariant);

    private static string GetDeviceCode()
    {
        try
        {
            if (File.Exists(DevicePath))
            {
                var clear = Dpapi.Unprotect(File.ReadAllBytes(DevicePath));
                try
                {
                    var stored = Encoding.ASCII.GetString(clear);
                    if (Guid.TryParseExact(stored, "N", out _)) return stored;
                }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
        }
        catch { }

        var deviceCode = Guid.NewGuid().ToString("N");
        var bytes = Encoding.ASCII.GetBytes(deviceCode);
        try { WriteProtectedFile(DevicePath, bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        return deviceCode;
    }

    private static void WriteProtectedFile(string path, byte[] clear)
    {
        Directory.CreateDirectory(StateDirectory);
        var protectedBytes = Dpapi.Protect(clear);
        var temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, protectedBytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedBytes);
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static void DeleteCache()
    {
        try { if (File.Exists(CachePath)) File.Delete(CachePath); } catch { }
    }

    private static string NormalizeKey(string? key) => new((key ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static bool IsConfirmedNetworkFailure(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        var text = message.ToLowerInvariant();
        return text.Contains("timed out") || text.Contains("timeout") || text.Contains("task was canceled") ||
               text.Contains("unable to connect") || text.Contains("no such host") || text.Contains("name resolution") ||
               text.Contains("network is unreachable") || text.Contains("actively refused") ||
               text.Contains("ssl connection could not be established") || text.Contains("secure channel") ||
               text.Contains("目标计算机积极拒绝") || text.Contains("无法连接") ||
               text.Contains("connection was closed") || text.Contains("connection reset") ||
               text.Contains("could not establish a connection") || text.Contains("temporary failure in name resolution");
    }

    private static bool IsConfirmedNetworkException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            if (current is HttpRequestException or SocketException or TimeoutException or TaskCanceledException or IOException)
                return true;
        }
        return IsConfirmedNetworkFailure(exception.Message);
    }

    private static string DescribeActivationFailure(string? message, string attemptedKey, string accessToken)
    {
        var text = message?.ToLowerInvariant() ?? string.Empty;
        var summary =
            text.Contains("blocked") || text.Contains("block") ? "此卡密已被停用或撤销，授权已失效。" :
            text.Contains("expired") || text.Contains("expiration") ? "此卡密已过期，授权已失效。" :
            text.Contains("machine") || text.Contains("device") || text.Contains("activation limit") ? "此卡密不可用于当前设备，或设备激活数量已达上限。" :
            text.Contains("key") || text.Contains("license") || text.Contains("invalid") ? "卡密无效或已被撤销，请检查卡密后重试。" :
            "授权平台拒绝了此次激活，许可缓存已停用。";

        if (string.IsNullOrWhiteSpace(message)) return summary + "请检查卡密或联系支持。";

        var detail = string.Join(' ', message.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
        foreach (var secret in new[] { attemptedKey, accessToken })
        {
            if (!string.IsNullOrEmpty(secret))
                detail = detail.Replace(secret, "[已隐藏]", StringComparison.OrdinalIgnoreCase);
        }
        if (detail.Length > 180) detail = detail[..180] + "…";
        return $"{summary}\nCryptolens 返回：{detail}";
    }

    private sealed record CacheEnvelope(int ProductId, string LicenseKey, string SerializedLicense);

    private static class Dpapi
    {
        private const uint UiForbidden = 0x1;

        public static byte[] Protect(byte[] clear) => Transform(clear, protect: true);
        public static byte[] Unprotect(byte[] protectedBytes) => Transform(protectedBytes, protect: false);

        private static byte[] Transform(byte[] inputBytes, bool protect)
        {
            var inputPointer = Marshal.AllocHGlobal(inputBytes.Length);
            try
            {
                Marshal.Copy(inputBytes, 0, inputPointer, inputBytes.Length);
                var input = new DataBlob { Size = inputBytes.Length, Data = inputPointer };
                DataBlob output;
                var ok = protect
                    ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
                if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
                try
                {
                    var result = new byte[output.Size];
                    Marshal.Copy(output.Data, result, 0, output.Size);
                    return result;
                }
                finally { _ = LocalFree(output.Data); }
            }
            finally { Marshal.FreeHGlobal(inputPointer); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr optionalEntropy,
            IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

        [DllImport("crypt32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr optionalEntropy,
            IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);
    }
}
