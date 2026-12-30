using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StarCitizenFleetManager.Services;

/// <summary>Small Windows notification-area icon using the .NET Windows desktop runtime.</summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public bool IsAdded => !_disposed && _notifyIcon.Visible && FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;

    public TrayIconService()
    {
        var exePath = Environment.ProcessPath;
        Icon? extractedIcon = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(exePath)) extractedIcon = Icon.ExtractAssociatedIcon(exePath);
        }
        catch { }

        var icon = (Icon)(extractedIcon ?? SystemIcons.Application).Clone();
        extractedIcon?.Dispose();

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开星伴", null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出程序", null, (_, _) => ExitRequested?.Invoke());
        _notifyIcon = new NotifyIcon
        {
            Icon = icon,
            Text = "星伴 · 双击打开",
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public void Show()
    {
        if (_disposed) return;
        if (FindWindow("Shell_TrayWnd", null) == IntPtr.Zero)
        {
            _notifyIcon.Visible = false;
            return;
        }
        _notifyIcon.Visible = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var icon = _notifyIcon.Icon;
        var menu = _notifyIcon.ContextMenuStrip;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        menu?.Dispose();
        icon?.Dispose();
        GC.SuppressFinalize(this);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);
}

