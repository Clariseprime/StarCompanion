using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using StarCitizenFleetManager.Services;
namespace StarCitizenFleetManager;
public partial class App : Application
{
    internal const int HoverTipDelayMilliseconds = 1200;
    static App()
    {
        foreach (var owner in new[] { typeof(FrameworkElement), typeof(FrameworkContentElement) })
        {
            System.Windows.Controls.ToolTipService.InitialShowDelayProperty.OverrideMetadata(owner,
                new FrameworkPropertyMetadata(HoverTipDelayMilliseconds));
            System.Windows.Controls.ToolTipService.BetweenShowDelayProperty.OverrideMetadata(owner,
                new FrameworkPropertyMetadata(0));
        }
    }
    private static readonly string InstanceKey = ApplicationRuntime.InstanceKey;
    internal const int RestoreExistingWindowMessage = 0x8047;
    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private readonly CancellationTokenSource _instanceCancellation = new();
    private CryptolensAuthorization? _authorization;
    private DispatcherTimer? _authorizationTimer;
    private string? _authorizedLicenseKey;
    private static readonly string CrashLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarCitizenFleetManager", "crash.log");
    public App()
    {
        // DPI awareness is declared in app.manifest before WPF creates any window.
        DispatcherUnhandledException += (_, e) => { LogException("Dispatcher", e.Exception); MessageBox.Show("程序遇到未处理错误。诊断日志：\n" + CrashLogPath, "星伴", MessageBoxButton.OK, MessageBoxImage.Error); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) LogException("AppDomain", ex); };
        TaskScheduler.UnobservedTaskException += (_, e) => { LogException("Task", e.Exception); e.SetObserved(); };
    }
    internal static void LogException(string source, Exception exception)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!); File.AppendAllText(CrashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}\n{exception}\n\n"); }
        catch { }
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        ApplicationRuntime.LogStartup("launch");
        var waitArgument = e.Args.FirstOrDefault(a => a.StartsWith("--wait-for-process=", StringComparison.Ordinal));
        if (waitArgument is not null && int.TryParse(waitArgument["--wait-for-process=".Length..], out var previousId))
        { try { using var previous = Process.GetProcessById(previousId); previous.WaitForExit(15000); } catch (ArgumentException) { } }
        _instanceMutex = new Mutex(false, "Local\\" + InstanceKey);
        try { _ownsMutex = _instanceMutex.WaitOne(0); } catch (AbandonedMutexException) { _ownsMutex = true; }
        if (!_ownsMutex)
        {
            var activated = false;
            Exception? pipeError = null;
            try
            {
                using var client = new NamedPipeClientStream(".", InstanceKey, PipeDirection.InOut);
                client.Connect(1500);
                using var writer = new StreamWriter(client, System.Text.Encoding.UTF8, 1024, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(client, System.Text.Encoding.UTF8, false, 1024, leaveOpen: true);
                writer.WriteLine("SHOW");
                using var responseTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
                activated = reader.ReadLineAsync(responseTimeout.Token).AsTask().GetAwaiter().GetResult() == "OK";
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
            {
                pipeError = ex;
            }

            if (!activated)
            {
                var existingWindow = FindWindowForProcess();
                if (existingWindow != IntPtr.Zero)
                    activated = SendMessageTimeout(existingWindow, RestoreExistingWindowMessage, IntPtr.Zero, IntPtr.Zero,
                        SendMessageTimeoutAbortIfHung, 1500, out var response) != IntPtr.Zero && response.ToUInt64() == 1;
            }
            if (activated)
            {
                ApplicationRuntime.LogStartup("existing-window-acknowledged");
                Environment.Exit(0);
                return;
            }

            if (pipeError is not null) LogException("ActivateInstancePipe", pipeError);
            if (!TryRecoverUnresponsiveInstance())
            {
                LogException("ActivateInstanceFallback", new InvalidOperationException("Existing instance did not become visible and could not be recovered."));
                MessageBox.Show("已有星伴实例无响应，无法自动恢复。请在任务管理器中结束旧的“星伴”进程后重试。", "星伴启动失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                Environment.Exit(1);
                return;
            }

            try { _ownsMutex = _instanceMutex.WaitOne(2000); }
            catch (AbandonedMutexException) { _ownsMutex = true; }
            if (!_ownsMutex)
            {
                LogException("RecoverInstance", new InvalidOperationException("Recovered instance exited, but its mutex could not be acquired."));
                MessageBox.Show("旧的星伴进程已结束，但启动锁仍未释放。请稍后重试。", "星伴启动失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                Environment.Exit(1);
                return;
            }
        }
#if !DEBUG
        if (!ReleaseIntegrityGuard.Verify(out _))
        {
            MessageBox.Show("星伴程序文件校验失败，可能安装不完整或程序文件已被修改。请重新下载安装包。", "星伴完整性检查", MessageBoxButton.OK, MessageBoxImage.Error);
            Environment.Exit(23);
            return;
        }
#endif
        base.OnStartup(e);
        try
        {
            _authorization = new CryptolensAuthorization();
            var activation = new Views.ActivationWindow(_authorization);
            MainWindow = activation;
            activation.AuthorizationSucceeded += key => OpenAuthorizedMainWindow(activation, key);
#if DEBUG && STARCOMPANION_DEV
            activation.DevelopmentAuthorizationSucceeded += () => StartDevelopmentMainWindow(activation);
#endif
            activation.Show();
            activation.BringToForeground();
            ApplicationRuntime.LogStartup("authorization-window-shown");
            _ = ListenForActivationAsync(_instanceCancellation.Token);
#if DEBUG && STARCOMPANION_DEV
            activation.SetBusy(false);
#else
            _ = CheckStartupAuthorizationAsync(activation);
#endif
        }
        catch (Exception ex) { LogException("Startup", ex); MessageBox.Show("授权窗口启动失败：\n" + ex.Message, "星伴", MessageBoxButton.OK, MessageBoxImage.Error); Shutdown(-1); }
    }

    private async Task CheckStartupAuthorizationAsync(Views.ActivationWindow activation)
    {
        try
        {
            if (_authorization is null) return;
            activation.SetBusy(true);
            if (_authorization.HasAccessToken)
                activation.SetStatus("正在检查此设备上的签名授权…", isError: false);
            var result = await _authorization.CheckAtStartupAsync(_instanceCancellation.Token);
            if (!activation.IsVisible) return;
            if (result.IsAuthorized)
            {
                OpenAuthorizedMainWindow(activation, result.LicenseKey!);
                return;
            }
            activation.SetStatus(result.Message, isError: true);
        }
        catch (OperationCanceledException) when (_instanceCancellation.IsCancellationRequested) { }
        catch
        {
            if (activation.IsVisible) activation.SetStatus("授权检查未能完成。请检查本地配置与网络后重试。", isError: true);
        }
        finally
        {
            if (activation.IsVisible) activation.SetBusy(false);
        }
    }

    private void OpenAuthorizedMainWindow(Views.ActivationWindow activation, string licenseKey)
    {
        try
        {
            var authorization = _authorization ?? throw new InvalidOperationException("授权服务未初始化。");
            var window = new Views.MainWindow(authorization, licenseKey);
            window.AuthorizationRefreshStarted = () => _authorizationTimer?.Stop();
            window.AuthorizationRefreshSucceeded = ScheduleAuthorizationRefresh;
            window.AuthorizationInvalidated = message =>
            {
                MessageBox.Show(message + "\n星伴将关闭，完成联网校验后可重新启动。", "星伴授权已失效", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(-2);
            };
            MainWindow = window;
            _authorizedLicenseKey = licenseKey;
            window.Show();
            window.BringToForeground();
            if (activation.IsVisible) activation.Close();
            ApplicationRuntime.LogStartup("main-window-shown-after-authorization");
            ScheduleAuthorizationRefresh();
        }
        catch (Exception ex)
        {
            LogException("AuthorizedMainWindow", ex);
            MessageBox.Show("授权已通过，但主窗口启动失败：\n" + ex.Message, "星伴", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

#if DEBUG && STARCOMPANION_DEV
    private void StartDevelopmentMainWindow(Views.ActivationWindow activation)
    {
        try
        {
            var window = new Views.MainWindow();
            MainWindow = window;
            window.Show();
            window.BringToForeground();
            if (activation.IsVisible) activation.Close();
            ApplicationRuntime.LogStartup("main-window-shown-development-simulation");
        }
        catch (Exception ex) { LogException("DevelopmentStartup", ex); Shutdown(-1); }
    }
#endif

    private void ScheduleAuthorizationRefresh()
    {
        _authorizationTimer?.Stop();
        if (_authorization is null || string.IsNullOrWhiteSpace(_authorizedLicenseKey)) return;
        var remaining = _authorization.GetTimeUntilRefresh(_authorizedLicenseKey) ?? CryptolensAuthorization.RefreshInterval;
        if (remaining < TimeSpan.FromSeconds(1)) remaining = TimeSpan.FromSeconds(1);
        _authorizationTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = remaining };
        _authorizationTimer.Tick += async (_, _) =>
        {
            _authorizationTimer?.Stop();
            var result = await _authorization.RevalidateAsync(_authorizedLicenseKey, _instanceCancellation.Token);
            if (result.IsAuthorized)
            {
                ScheduleAuthorizationRefresh();
                return;
            }

            MessageBox.Show(result.Message + "\n星伴将关闭，完成联网校验后可重新启动。", "星伴授权已失效", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(-2);
        };
        _authorizationTimer.Start();
    }
    private const uint SendMessageTimeoutAbortIfHung = 0x0002;
    private static NamedPipeServerStream CreateInstanceServer() => new(InstanceKey, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    private static IntPtr FindWindowForProcess()
    {
        var processes = Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName);
        try
        {
            var currentProcessId = Environment.ProcessId;
            var processIds = processes.Where(p => p.Id != currentProcessId).Select(p => p.Id).ToHashSet();
            var preferred = IntPtr.Zero;
            var fallback = IntPtr.Zero;
            EnumWindows((window, lParam) =>
            {
                if (GetWindowThreadProcessId(window, out var processId) == 0) return true;
                if (processIds.Contains(unchecked((int)processId)))
                {
                    var title = new System.Text.StringBuilder(128);
                    if (GetWindowText(window, title, title.Capacity) > 0 && title.ToString() == "星伴")
                    {
                        preferred = window;
                        return false;
                    }
                    if (fallback == IntPtr.Zero) fallback = window;
                }
                return true;
            }, IntPtr.Zero);
            return preferred != IntPtr.Zero ? preferred : fallback;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }
    private static bool TryRecoverUnresponsiveInstance()
    {
        using var current = Process.GetCurrentProcess();
        var killedAny = false;
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                if (process.Id == current.Id) continue;
                try
                {
                    if (process.SessionId != current.SessionId) continue;
                    var imagePath = process.MainModule?.FileName;
                    var currentImagePath = Environment.ProcessPath;
                    if (string.IsNullOrWhiteSpace(imagePath) || string.IsNullOrWhiteSpace(currentImagePath) ||
                        !string.Equals(Path.GetFullPath(imagePath), Path.GetFullPath(currentImagePath), StringComparison.OrdinalIgnoreCase)) continue;

                    LogException("RecoverInstance", new InvalidOperationException($"Reclaiming unresponsive instance PID {process.Id}; activation pipe and window restore both failed."));
                    process.Kill();
                    if (process.WaitForExit(3000)) killedAny = true;
                }
                catch (Exception ex)
                {
                    LogException("RecoverInstance", ex);
                }
            }
        }
        return killedAny;
    }
    private async Task ListenForActivationAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                using (var server = CreateInstanceServer())
                {
                    await server.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                    using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    requestTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                    using var reader = new StreamReader(server, System.Text.Encoding.UTF8, false, 1024, leaveOpen: true);
                    if (await reader.ReadLineAsync(requestTimeout.Token).ConfigureAwait(false) == "SHOW")
                    {
                        var visible = await Dispatcher.InvokeAsync(() =>
                        {
                            if (MainWindow is not Window window) return false;
                            if (window is Views.MainWindow fleetWindow) fleetWindow.BringToForeground();
                            else if (window is Views.ActivationWindow activationWindow) activationWindow.BringToForeground();
                            else
                            {
                                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                                if (!window.IsVisible) window.Show();
                                window.Activate();
                            }
                            return window.IsVisible;
                        }).Task.ConfigureAwait(false);
                        using var writer = new StreamWriter(server, System.Text.Encoding.UTF8, 1024, leaveOpen: true) { AutoFlush = true };
                        await writer.WriteLineAsync(visible ? "OK" : "NOT_READY").ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { break; }
            catch (OperationCanceledException) { /* A client connected without sending a complete request. */ }
            catch (Exception ex)
            {
                LogException("InstanceServer", ex);
                try { await Task.Delay(250, cancellation).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _authorizationTimer?.Stop();
        StarCitizenFleetManager.Resources.GlyphRasterizer.DisposeFonts();
        _instanceCancellation.Cancel(); if (_ownsMutex) _instanceMutex?.ReleaseMutex(); _instanceMutex?.Dispose(); base.OnExit(e);
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        (MainWindow as Views.MainWindow)?.PrepareSystemExit();
        base.OnSessionEnding(e);
    }
    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int maxCount);
}


