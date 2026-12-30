using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace StarCitizenFleetManager.Services;

/// <summary>Separates interactive instances from isolated developer/test desktops.</summary>
internal static class ApplicationRuntime
{
    internal static readonly bool IsRestricted = ReadRestrictedToken();
    internal static readonly string Desktop = ReadDesktop();
    internal static readonly string InstanceKey = CreateInstanceKey();
    private static readonly object LogLock = new();

    private static string CreateInstanceKey()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var scope = $"{Desktop}|restricted={IsRestricted}";
        var suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)))[..16];
        return $"StarCitizenFleetManager.Activation2.{identity.User!.Value}.{suffix}";
    }

    private static bool ReadRestrictedToken()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return IsTokenRestricted(identity.AccessToken.DangerousGetHandle());
    }

    private static string ReadDesktop()
    {
        static string Name(IntPtr handle)
        {
            var name = new StringBuilder(256);
            return GetUserObjectInformation(handle, 2, name, name.Capacity * sizeof(char), out _) ? name.ToString() : "unknown";
        }
        return Name(GetProcessWindowStation()) + "\\" + Name(GetThreadDesktop(GetCurrentThreadId()));
    }

    internal static void LogStartup(string stage)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarCitizenFleetManager");
            lock (LogLock)
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "startup.log");
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Move(path, path + ".previous", true);
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] pid={Environment.ProcessId} {stage}; restricted={IsRestricted}; desktop={Desktop}; exe={Environment.ProcessPath}\n");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [DllImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsTokenRestricted(IntPtr token);
    [DllImport("user32.dll")] private static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint threadId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder information, int length, out int needed);
}
