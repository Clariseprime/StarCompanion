using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.IO;
using System.Text.Json;
using System.ComponentModel;
using Microsoft.Win32;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;
using StarCitizenFleetManager.ViewModels;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow : Window
{
    private enum CloseChoice { Unselected, Exit, Tray }
    private readonly string _userDataDirectory;
    private readonly FleetViewModel _vm;
    private readonly LocationsViewModel _locations;
    private IReadOnlyList<LocationCatalogEntry> _locationCatalog = [];
    private IReadOnlyList<ShipCatalogEntry> _shipCatalog = [];
    private string? _shipCatalogError;
    private readonly List<string> _compareModelIds = [];
    private int _compareCount = 2;
    private readonly ContentControl _content = new();
    private readonly string[] _pages = ["首页", "概览", "舰队", "地点", "对比", "星枢"];
    private string _page = "首页";
    private bool _showStarHubMinesweeper;
    private string? _fleetViewTransitionFrom;
    private readonly Dictionary<string, Button> _navButtons = [];
    private Image? _brandLogoImage;
    private Border? _titleBar;
    private Border? _moduleBar;
    private Border? _windowFrame;
    private Ellipse? _ambientGlow;
    private Ellipse? _ambientGlowSecondary;
    private Storyboard? _ambientStoryboard;
    private bool _ambientStarted;
    private bool _moduleMenuVisible;
    private int _moduleTransitionVersion;
    private bool _isLoading;
    private bool _initialDataLoaded;
    private readonly GameUsageTracker _gameUsage;
    private CryptolensAuthorization? _authorizationService;
    private string? _authorizedLicenseKey;
#if DEBUG && STARCOMPANION_DEV
    private bool _developmentAuthorizationSimulation;
#endif
    private DispatcherTimer? _gamePollTimer;
    private DispatcherTimer? _fleetDestroyedTimer;
    private DispatcherTimer? _clockTimer;
    private DispatcherTimer? _themeTipTimer;
    private TextBlock? _clockTimeText;
    private TextBlock? _clockSecondsText;
    private TextBlock? _clockDateText;
    private TextBlock? _clockDigitalText;
    private FrameworkElement? _settingsButton;
    private NotificationInbox _notificationInbox;
    private Button? _notificationBellButton;
    private Popup? _notificationInboxPopup;
    private TextBlock? _notificationBadge;
    private FrameworkElement? _homeClockPanel;
    private FrameworkElement? _homeClockDial;
    private FrameworkElement? _hourHand;
    private FrameworkElement? _minuteHand;
    private FrameworkElement? _secondHand;
    private RotateTransform? _hourHandTransform;
    private RotateTransform? _minuteHandTransform;
    private RotateTransform? _secondHandTransform;
    private bool _showHourHand = true;
    private bool _showMinuteHand = true;
    private bool _showSecondHand = true;
    private bool _clockHandsInitialized;
    private TextBlock? _headerClockText;
    private FrameworkElement? _headerClockPanel;
    private TextBlock? _headerPageText;
    private TextBlock? _overlayClockText;
    private TextBlock? _overlayDateText;
    private bool _settingsOverlayOpen;
    private bool _settingsTransitioning;
    private Border? _settingsOverlayLayer;
    private Canvas? _homeClockTransitionLayer;
    private int _homeClockTransitionVersion;
    private int _pageTransitionVersion;
    private int _navigationTransitionVersion;
    private bool _returningHomeClock;
    private Ellipse? _settingsReveal;
    private FrameworkElement? _settingsOverlayContent;
    private Grid? _settingsOverlayLayout;
    private TextBlock? _settingsBackLabel;
    private System.Windows.Shapes.Path? _settingsBackIcon;
    private readonly List<System.Windows.Shapes.Path> _settingsChromeIcons = [];
    private readonly Dictionary<string, TextBlock> _gameUsageValues = [];
    private TextBlock? _gameUsageStatus;
    private const string DefaultTheme = "WhiteGray";
    private static string _style = DefaultTheme;
    private string PreferencesPath => Path.Combine(_userDataDirectory, "preferences.json");
    private string ClockHandsPath => Path.Combine(_userDataDirectory, "clock-hands.json");
    private readonly List<(string Key, Button Button, TextBlock Name, TextBlock Detail)> _styleButtons = [];
    private static bool IsDarkTheme => _style is "Command" or "BlackRed";
    private readonly List<(CloseChoice Choice, Button Button)> _closeChoiceButtons = [];
    private TrayIconService? _trayIcon;
    private Border? _closeChoiceOverlay;
    private TextBlock? _closeChoiceDescription;
    private CloseChoice _closeChoice;
    private bool _closeHandling;
    private bool _allowClose;
    private bool _exitFromTray;
    private bool _restartingForDataTransfer;
    private Popup? _activeThemePickerPopup;
    private Button? _activeThemePickerTrigger;
    private string CloseChoicePath => Path.Combine(_userDataDirectory, "close-choice.json");
    private static SolidColorBrush Sidebar = Brush("#07111D");
    internal MainWindow(CryptolensAuthorization authorization, string licenseKey,
        string? dataDirectory = null, GameUsageTracker? gameUsage = null)
        : this(authorization, licenseKey, false, dataDirectory, gameUsage) { }

#if DEBUG && STARCOMPANION_DEV
    internal MainWindow(string? dataDirectory = null, GameUsageTracker? gameUsage = null)
        : this(null, null, true, dataDirectory, gameUsage) { }
#endif

    private MainWindow(CryptolensAuthorization? authorization, string? licenseKey, bool developmentSimulation,
        string? dataDirectory, GameUsageTracker? gameUsage)
    {
        if (developmentSimulation)
        {
#if DEBUG && STARCOMPANION_DEV
            _developmentAuthorizationSimulation = true;
#else
            throw new InvalidOperationException("开发版授权模拟不能用于内测版。");
#endif
        }
        else if (authorization is null || !authorization.IsAuthorizedForMainWindow(licenseKey))
        {
            throw new InvalidOperationException("创建主窗口前必须通过本机签名授权校验。");
        }

        _authorizationService = authorization;
        _authorizedLicenseKey = licenseKey;
        InitializeComponent();
        _userDataDirectory = dataDirectory is null ? UserDataLocation.Initialize() : Path.GetFullPath(dataDirectory);
        _notificationInbox = new NotificationInbox(Path.Combine(_userDataDirectory, "notifications.json"));
        _vm = new FleetViewModel(_userDataDirectory);
        _locations = new LocationsViewModel(_userDataDirectory, _vm.Ships);
        _vm.SetLocationMatcher((shipLocation, selectedLocation) =>
        {
            var selectedEntry = _locations.Entries.FirstOrDefault(entry => entry.Matches(selectedLocation));
            return selectedEntry?.Matches(shipLocation) ?? string.Equals(shipLocation, selectedLocation, StringComparison.OrdinalIgnoreCase);
        });
        _gameUsage = gameUsage ?? new GameUsageTracker(_userDataDirectory);
        LoadThemePreference();
        LoadClockHandPreferences();
        LoadCloseChoice();
        ApplyPalette();
        Background = Bg;
        BuildShell();
        SizeChanged += (_, _) => { CancelFleetPageWarmup(); CompleteNavigationImmediately(); };
        SourceInitialized += (_, _) =>
        {
            ApplyNativeRoundedCorners();
            InitializeTrayIcon();
        };
        Closing += HandleClosing;
        Closed += (_, _) => _isWindowClosed = true;
        Closed += (_, _) => _authorizationSettingsRefreshTimer?.Stop();
        PreviewMouseDown += HandleThemePickerOutsideMouseDown;
        Deactivated += (_, _) => CloseThemePicker();
        IsVisibleChanged += (_, _) => { if (!IsVisible) CompleteNavigationImmediately(); RefreshCompanionAnimation(); };
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) CompleteNavigationImmediately(); RefreshCompanionAnimation(); };
        Closed += (_, _) =>
        {
            CancelFleetPageWarmup();
            ClearNotifications();
            FinishLocationDrag();
            StopCompanionAnimation();
            _gameUsage.Changed -= RefreshGameUsage;
            _gameUsage.SessionEnded -= GameSessionEnded;
            _gameUsage.SessionStarted -= GameSessionStarted;
            StopDrivingIndicator();
            ++_navigationTransitionVersion;
            ++_pageTransitionVersion;
            CancelHomeClockTransition();
            ClearOutgoingPage();
            _ambientStoryboard?.Remove(this);
            _clockTimer?.Stop();
            _gamePollTimer?.Stop();
            _fleetDestroyedTimer?.Stop();
            _themeTipTimer?.Stop();
            _trayIcon?.Dispose();
            _trayIcon = null;
            _gameUsage.Stop();
        };
        Loaded += async (_, _) =>
        {
            StartAmbientAnimation();
            if (_isLoading || _initialDataLoaded) return;
            _initialDataLoaded = true;
            _isLoading = true;
            try
            {
                _gameUsage.Initialize();
                _gameUsage.Changed += RefreshGameUsage;
                _gamePollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _gamePollTimer.Tick += (_, _) => { if (!_navigationInProgress && !_realExitInProgress) _gameUsage.Poll(); FleetWorkflowTick(); };
                _gamePollTimer.Start();
                await _vm.LoadAsync();
                await _locations.LoadAsync();
                _locationCatalog = await LocationCatalogService.LoadEmbeddedAsync();
                var catalog = await ShipCatalogService.LoadEmbeddedAsync();
                _shipCatalog = catalog.Ships;
                _shipCatalogError = catalog.Error;
                if (LinkLegacyShipModels()) await _vm.SaveAsync();
                _locations.SynchronizeShips();
                await _locations.SaveAsync();
                await InitializeFleetWorkflowAsync();
                _fleetDestroyedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _fleetDestroyedTimer.Tick += async (_, _) => await AdvanceDestroyedShipClaimsAsync();
                _fleetDestroyedTimer.Start();
                Render();
                ScheduleThemeTip();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "本地数据读取失败，程序仍可继续使用。\n\n" + ex.Message, "读取数据失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _isLoading = false;
                if (_queuedPage is { } pendingPage && !_navigationInProgress)
                {
                    _queuedPage = null;
                    _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Navigate(pendingPage)));
                }
                else ScheduleFleetPageWarmup();
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(ShowPendingUpdateNotice));
            }

        };
        IsVisibleChanged += (_, _) => UpdateAmbientAnimation();
        StateChanged += (_, _) => UpdateAmbientAnimation();
        Closed += (_, _) => { _minesweeperView?.Dispose(); _dinoJumpView?.Dispose(); };
    }

    internal Action? AuthorizationRefreshStarted { get; set; }
    internal Action? AuthorizationRefreshSucceeded { get; set; }
    internal Action<string>? AuthorizationInvalidated { get; set; }

    private static SolidColorBrush Bg = Brush("#07111D"), Panel = Brush("#101F30"), Line = Brush("#294156"), Accent = Brush("#E6B84B"), Primary = Brush("#F2F5F6"), Secondary = Brush("#AAB8C4"), Muted = Brush("#728596");
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color)!);
    private void LoadCloseChoice()
    {
        try
        {
            if (File.Exists(CloseChoicePath) && Enum.TryParse<CloseChoice>(JsonSerializer.Deserialize<string>(UserDataProtection.ReadAllText(CloseChoicePath)), out var saved))
                _closeChoice = saved;
        }
        catch { _closeChoice = CloseChoice.Unselected; }
    }
    private void SaveCloseChoice()
    {
        try
        {
            Directory.CreateDirectory(_userDataDirectory);
            UserDataProtection.WriteAllText(CloseChoicePath, JsonSerializer.Serialize(_closeChoice.ToString()));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "关闭方式未能保存。请检查数据文件夹权限。\n\n" + ex.Message, "保存设置失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private void InitializeTrayIcon()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        if (source is null) return;
        source.AddHook((IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (message == App.RestoreExistingWindowMessage)
            {
                handled = true;
                RestoreFromTray();
                return new IntPtr(1);
            }
            return IntPtr.Zero;
        });
        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += () => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
        _trayIcon.ExitRequested += () => Dispatcher.BeginInvoke(() => { _exitFromTray = true; Close(); });
        _trayIcon.Show();
    }
    private void RestoreFromTray()
    {
        BringToForeground();
        _ = SaveSafelyAsync();
    }
    internal void BringToForeground()
    {
        if (_isWindowClosed || _realExitInProgress || _allowClose || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Visibility = Visibility.Visible;
        Show();
        Topmost = false;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            ShowWindow(handle, SwRestore);
            SetWindowPos(handle, HwndTop, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
        }
        Activate();
        Focus();
    }
    private void HandleClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || _restartingForDataTransfer) return;
        e.Cancel = true;
        if (_closeHandling || _realExitInProgress || _isLoading) return;
        _closeHandling = true;
        // Closing remains active until this synchronous handler returns. Even a
        // completed save task must not re-enter Close within that event frame.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _ = CompleteCloseRequestAsync()));
    }
    private async Task CompleteCloseRequestAsync()
    {
        try
        {
            if (Dispatcher.HasShutdownStarted) return;
            if (_closeChoice == CloseChoice.Unselected && !_exitFromTray) { ShowCloseChoiceOverlay(); return; }
            if (_closeChoice == CloseChoice.Tray && !_exitFromTray)
            {
                if (!await PersistFleetAsync()) return;
                _trayIcon?.Show();
                if (_trayIcon?.IsAdded != true) { MessageBox.Show(this, "无法创建系统托盘图标，程序将保持打开。", "托盘不可用"); return; }
                ShowInTaskbar = false; Hide();
            }
            else await RequestRealExitAsync();
        }
        catch (Exception ex)
        {
            App.LogException("CloseRequest", ex);
            if (!_isWindowClosed && !Dispatcher.HasShutdownStarted && IsLoaded)
                MessageBox.Show(this, "关闭操作未能完成，窗口已保留，请稍后重试。", "星伴", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _closeHandling = false; }
    }
    private void ShowCloseChoiceOverlay()
    {
        if (_closeChoiceOverlay is not null) return;
        var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(188, 3, 9, 16)), Opacity = 0, Focusable = true };
        var panel = new StackPanel();
        panel.Children.Add(Text("关闭应用时怎么处理？", 24, Primary, true));
        panel.Children.Add(Text("此选择会保存在本机设置中，你之后可以在设置里更改。", 13, Secondary));
        var buttons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 24, 0, 0) };
        buttons.Children.Add(CloseChoiceButton(CloseChoice.Exit, "退出程序", "关闭并结束后台进程"));
        buttons.Children.Add(CloseChoiceButton(CloseChoice.Tray, "收起到托盘", "继续在后台运行"));
        panel.Children.Add(buttons);
        var card = new Border
        {
            Width = 520,
            Padding = new Thickness(30),
            CornerRadius = new CornerRadius(22),
            Background = Panel,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Effect = SoftShadow(32, 12, .42),
            Child = panel,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        shade.Children.Add(SeparateOpaqueSurfaceShadow(card));
        System.Windows.Controls.Panel.SetZIndex(shade, 1000);
        _closeChoiceOverlay = new Border { Background = Brushes.Transparent, Child = shade };
        Root.Children.Add(_closeChoiceOverlay);
        shade.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        shade.Focus();
    }
    private Button CloseChoiceButton(CloseChoice choice, string title, string detail)
    {
        var content = new StackPanel();
        content.Children.Add(Text(title, 15, Primary, true));
        content.Children.Add(Text(detail, 11, Secondary));
        var button = new Button
        {
            Content = content,
            Style = (Style)FindResource("FlatButtonStyle"),
            Height = 78,
            Margin = new Thickness(4),
            Padding = new Thickness(14),
            Background = Panel,
            Foreground = Primary,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        button.Click += async (_, _) =>
        {
            if (_closeHandling) return;
            _closeChoice = choice;
            SaveCloseChoice();
            UpdateCloseChoiceButtons();
            if (_closeChoiceOverlay is not null) Root.Children.Remove(_closeChoiceOverlay);
            _closeChoiceOverlay = null;
            _closeHandling = true;
            try
            {
                if (!await PersistFleetAsync()) return;
                if (choice == CloseChoice.Tray)
                {
                    _trayIcon?.Show();
                    if (_trayIcon?.IsAdded != true)
                    {
                        MessageBox.Show(this, "无法创建系统托盘图标，程序将保持打开。你可以在设置里改选直接退出。", "托盘不可用", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    ShowInTaskbar = false;
                    Hide();
                }
                else
                {
                    await RequestRealExitAsync();
                }
            }
            finally { _closeHandling = false; }
        };
        return button;
    }
    private void SetCloseChoice(CloseChoice choice)
    {
        _closeChoice = choice;
        SaveCloseChoice();
        UpdateCloseChoiceButtons();
    }
    private void UpdateCloseChoiceButtons()
    {
        foreach (var (choice, button) in _closeChoiceButtons)
        {
            var selected = choice == _closeChoice;
            button.Background = selected ? Accent : Panel;
            button.BorderBrush = selected ? Accent : Line;
            button.Foreground = selected ? SelectedStyleText() : Primary;
        }
        if (_closeChoiceDescription is not null)
            _closeChoiceDescription.Text = _closeChoice switch
            {
                CloseChoice.Unselected => "首次关闭时会询问并保存你的选择。",
                CloseChoice.Tray => "关闭窗口后收起到托盘；双击程序或托盘图标可打开窗口，托盘菜单中的“退出程序”会彻底关闭。",
                _ => "窗口关闭时退出程序；此选择会保存，可随时在这里更改。"
            };
    }
    private UIElement CloseChoiceSettings()
    {
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        _closeChoiceButtons.Clear();
        foreach (var (choice, label) in new[] { (CloseChoice.Exit, "直接退出"), (CloseChoice.Tray, "收起到托盘") })
        {
            var button = new Button
            {
                Content = label,
                Style = (Style)FindResource("FlatButtonStyle"),
                Background = choice == _closeChoice ? Accent : Panel,
                Foreground = choice == _closeChoice ? SelectedStyleText() : Primary,
                BorderBrush = choice == _closeChoice ? Accent : Line,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            _closeChoiceButtons.Add((choice, button));
            button.Click += (_, _) => SetCloseChoice(choice);
            options.Children.Add(button);
        }
        UpdateCloseChoiceButtons();
        var content = new StackPanel();
        content.Children.Add(Text("点击窗口关闭按钮时：", 13, Primary, true));
        content.Children.Add(options);
        _closeChoiceDescription = Text(_closeChoice switch
        {
            CloseChoice.Unselected => "首次关闭时会询问并保存你的选择。",
            CloseChoice.Tray => "关闭窗口后收起到托盘；双击程序或托盘图标可打开窗口，托盘菜单中的“退出程序”会彻底关闭。",
            _ => "窗口关闭时退出程序；此选择会保存，可随时在这里更改。"
        }, 11, Secondary);
        content.Children.Add(_closeChoiceDescription);
        return content;
    }
    private void LoadThemePreference()
    {
        _style = DefaultTheme;
        try
        {
            if (!File.Exists(PreferencesPath)) return;
            var saved = UserDataProtection.ReadAllText(PreferencesPath).Trim();
            _style = saved.ToLowerInvariant() switch
            {
                "pink" or "database" => "Pink",
                "goldblue" or "minimal" or "light" => "GoldBlue",
                "whitegray" or "monochrome" or "snow" => "WhiteGray",
                "blackred" or "redblack" or "obsidianred" => "BlackRed",
                "fogpine" or "mistpine" => "FogPine",
                "glaciercyan" or "glacier" => "GlacierCyan",
                "amethyst" or "amethystdusk" => "Amethyst",
                "command" or "showcase" => "Command",
                _ => DefaultTheme
            };
        }
        catch { _style = DefaultTheme; }
    }

    private static string Neutralize(string hex)
    {
        var color = ColorOf(hex);
        var level = (byte)Math.Clamp(Math.Round(color.R * .2126 + color.G * .7152 + color.B * .0722), 0, 255);
        return $"#{level:X2}{level:X2}{level:X2}";
    }

    private static string ThemeColor(string command, string pink, string goldBlue, string whiteGray, string blackRed) => _style switch
    {
        "Command" => command,
        "Pink" => pink,
        "GoldBlue" => goldBlue,
        "WhiteGray" => whiteGray,
        "BlackRed" => blackRed,
        "FogPine" => RetoneThemeColor(goldBlue, 151),
        "GlacierCyan" => RetoneThemeColor(goldBlue, 192),
        "Amethyst" => RetoneThemeColor(goldBlue, 270),
        _ => command
    };

    private static string RetoneThemeColor(string source, double hue, double saturationScale = .72, double maxSaturation = .54)
    {
        var color = ColorOf(source);
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        var lightness = (max + min) / 2;
        if (delta < .035 || lightness < .10 || lightness > .97) return source;

        var saturation = Math.Clamp(delta / (1 - Math.Abs(2 * lightness - 1)) * saturationScale, .06, maxSaturation);
        var chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var hueSegment = hue / 60;
        var secondary = chroma * (1 - Math.Abs(hueSegment % 2 - 1));
        var match = lightness - chroma / 2;
        (double R, double G, double B) rgb = hueSegment switch
        {
            < 1 => (chroma, secondary, 0),
            < 2 => (secondary, chroma, 0),
            < 3 => (0, chroma, secondary),
            < 4 => (0, secondary, chroma),
            < 5 => (secondary, 0, chroma),
            _ => (chroma, 0, secondary)
        };
        static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
        return $"#{Channel(rgb.R + match):X2}{Channel(rgb.G + match):X2}{Channel(rgb.B + match):X2}";
    }

    private string ThemeSurface(string dark, string light) => _style switch
    {
        "Command" => dark,
        "BlackRed" => Neutralize(dark),
        "WhiteGray" => Neutralize(light),
        "FogPine" => RetoneThemeColor(light, 151, .22, .09),
        "GlacierCyan" => RetoneThemeColor(light, 192, .22, .09),
        "Amethyst" => RetoneThemeColor(light, 270, .22, .09),
        _ => light
    };
    private void ApplyPalette()
    {
        var palette = _style switch
        {
            "Pink" => ("#FAF5F8", "#FFFFFF", "#E9DDE5", "#D68EAD", "#302631", "#746674", "#9B8D9A", "#F5ECF1"),
            "GoldBlue" => ("#EEF5F8", "#FFFDF7", "#D8E5E8", "#C49A3A", "#26343B", "#5E7078", "#8B9BA0", "#DFECF0"),
            "WhiteGray" => ("#FFFFFF", "#FCFCFD", "#E3E4E6", "#4B5056", "#202226", "#62666B", "#898D92", "#F7F8FA"),
            "BlackRed" => ("#090A0C", "#151619", "#303236", "#E5484D", "#F4F4F5", "#C4C5C8", "#898B90", "#101113"),
            "FogPine" => ("#F7F8F5", "#FCFDFB", "#DEE3DE", "#315B4A", "#252B27", "#56625B", "#87918A", "#F1F4EF"),
            "GlacierCyan" => ("#F5F9FA", "#FCFEFF", "#DDE7E9", "#347F8D", "#26363C", "#5B7077", "#8A9A9E", "#EDF4F6"),
            "Amethyst" => ("#F8F6FA", "#FFFDFE", "#E6E0EA", "#7557A3", "#2E2B34", "#6B6572", "#928A9A", "#F3EEF6"),
            _ => ("#081321", "#102033", "#294156", "#E6B84B", "#F2F5F6", "#AAB8C4", "#728596", "#0B1928")
        };
        // WPF can freeze shared Freezable brushes; replace palette instances instead of mutating Color.
        Bg = Brush(palette.Item1); Panel = Brush(palette.Item2); Line = Brush(palette.Item3); Accent = Brush(palette.Item4);
        Primary = Brush(palette.Item5); Secondary = Brush(palette.Item6); Muted = Brush(palette.Item7); Sidebar = Brush(palette.Item8);
        Resources["ChromeHoverBorderBrush"] = new SolidColorBrush(Color.FromArgb(210, Accent.Color.R, Accent.Color.G, Accent.Color.B));
        Resources["ChromeHoverBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(38, Accent.Color.R, Accent.Color.G, Accent.Color.B));
        Resources["ChromePressedBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(70, Accent.Color.R, Accent.Color.G, Accent.Color.B));
        Resources["ScrollBarThumbBrush"] = new SolidColorBrush(Color.FromArgb(96, Accent.Color.R, Accent.Color.G, Accent.Color.B));
        Resources["ScrollBarThumbHoverBrush"] = new SolidColorBrush(Color.FromArgb(180, Accent.Color.R, Accent.Color.G, Accent.Color.B));
        Resources["ScrollBarThumbActiveBrush"] = new SolidColorBrush(Color.FromArgb(235, Accent.Color.R, Accent.Color.G, Accent.Color.B));
        if (_ambientGlow is not null) _ambientGlow.Fill = AmbientBrush(Accent.Color, 38);
        if (_ambientGlowSecondary is not null) _ambientGlowSecondary.Fill = AmbientBrush(ColorOf(ThemeColor("#62B8D5", "#D68EAD", "#62B8D5", "#888D93", "#B8B8BA")), 30);
        if (_titleBar is not null) _titleBar.Background = HeaderBackground();
        UpdateBrandIcon();
        if (_moduleBar is not null) { _moduleBar.Background = Panel; _moduleBar.BorderBrush = Line; }
        if (_settingsReveal is not null) _settingsReveal.Fill = SettingsBackdropBrush();
        if (_settingsOverlayLayer is not null)
        {
            _settingsOverlayLayer.Background = _settingsTransitioning ? Brushes.Transparent : SettingsBackdropBrush();
        }
        Background = _settingsOverlayOpen ? SettingsBackdropBrush() : Bg;
        if (_windowFrame is not null) { _windowFrame.Background = Bg; _windowFrame.BorderBrush = Line; }
        if (_titleBar?.Parent is Grid shell)
        {
            shell.Children.Remove(_titleBar);
            _titleBar = BuildTitleBar();
            Grid.SetRow(_titleBar, 0);
            shell.Children.Add(_titleBar);
        }
        if (_settingsOverlayOpen) RefreshSettingsOverlayTheme();
        _minesweeperView?.ApplyPalette(Bg, Panel, Line, Accent, Primary, Secondary, Muted);
    }
    private static Color ColorOf(string color) => (Color)ColorConverter.ConvertFromString(color)!;
    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute", ExactSpelling = true, PreserveSig = true)]
    private static extern int DwmSetWindowAttributeNative(IntPtr hwnd, int attribute, ref int value, int valueSize);
    private void ApplyNativeRoundedCorners()
    {
        try
        {
            var cornerPreference = 2; // DWMWCP_ROUND
            _ = DwmSetWindowAttributeNative(new WindowInteropHelper(this).Handle, 33, ref cornerPreference, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
    private void SetStyle(string style)
    {
        style = style is "Pink" or "GoldBlue" or "Command" or "WhiteGray" or "BlackRed" or "FogPine" or "GlacierCyan" or "Amethyst" ? style : DefaultTheme;
        CancelFleetPageWarmup();
        _style = style; ApplyPalette(); RefreshNotificationTheme();
        try { Directory.CreateDirectory(Path.GetDirectoryName(PreferencesPath)!); UserDataProtection.WriteAllText(PreferencesPath, style); } catch { }
        UpdateStyleSwitcherSelection();
        UpdateCloseChoiceButtons();
        Render();
        if (_page == "首页") ScheduleFleetPageWarmup();
    }
    private void BuildShell()
    {
        var shell = new Grid();
        shell.Background = Brushes.Transparent;
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(76) });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition());
        _titleBar = BuildTitleBar(); Grid.SetRow(_titleBar, 0); shell.Children.Add(_titleBar);
        _moduleBar = BuildModuleBar(); Grid.SetRow(_moduleBar, 1); shell.Children.Add(_moduleBar);
        var main = new Grid { Margin = new Thickness(34, 10, 34, 18), MaxWidth = 1740, HorizontalAlignment = HorizontalAlignment.Stretch };
        _content.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _content.VerticalContentAlignment = VerticalAlignment.Stretch; main.Children.Add(_content); Grid.SetRow(main, 2); shell.Children.Add(main);
        _ambientGlow = AmbientOrb(680, 680, new Thickness(0, -220, -160, 0), HorizontalAlignment.Right, VerticalAlignment.Top, Accent.Color, 38);
        _ambientGlowSecondary = AmbientOrb(520, 520, new Thickness(0, 0, 360, -260), HorizontalAlignment.Left, VerticalAlignment.Bottom, ColorOf("#62B8D5"), 30);
        var surface = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        surface.Children.Add(_ambientGlowSecondary);
        surface.Children.Add(_ambientGlow);
        surface.Children.Add(shell);
        _windowFrame = new Border { Background = Bg, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), ClipToBounds = true, Child = surface };
        Root.Children.Add(_windowFrame);
        BuildAmbientAnimation();
        UpdateNavigationButtons(); SetModuleBarVisibility(false);
    }
    private static RadialGradientBrush AmbientBrush(Color color, byte alpha) => new()
    {
        GradientOrigin = new Point(.5, .5),
        Center = new Point(.5, .5),
        RadiusX = .5,
        RadiusY = .5,
        GradientStops = new GradientStopCollection
        {
            new(Color.FromArgb(alpha, color.R, color.G, color.B), 0),
            new(Color.FromArgb((byte)(alpha / 2), color.R, color.G, color.B), .42),
            new(Color.FromArgb(0, color.R, color.G, color.B), 1)
        }
    };
    private static Ellipse AmbientOrb(double width, double height, Thickness margin, HorizontalAlignment horizontal, VerticalAlignment vertical, Color color, byte alpha) => new()
    {
        Width = width,
        Height = height,
        Margin = margin,
        HorizontalAlignment = horizontal,
        VerticalAlignment = vertical,
        IsHitTestVisible = false,
        Opacity = .85,
        Fill = AmbientBrush(color, alpha),
        RenderTransform = new TranslateTransform(),
        CacheMode = new BitmapCache()
    };
    private void BuildAmbientAnimation()
    {
        var storyboard = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        AddAmbientTrack(storyboard, (TranslateTransform)_ambientGlow!.RenderTransform, TranslateTransform.XProperty, 72, 31);
        AddAmbientTrack(storyboard, (TranslateTransform)_ambientGlow.RenderTransform, TranslateTransform.YProperty, -52, 37);
        AddAmbientTrack(storyboard, (TranslateTransform)_ambientGlowSecondary!.RenderTransform, TranslateTransform.XProperty, -58, 43);
        AddAmbientTrack(storyboard, (TranslateTransform)_ambientGlowSecondary.RenderTransform, TranslateTransform.YProperty, 44, 35);
        Timeline.SetDesiredFrameRate(storyboard, 60);
        _ambientStoryboard = storyboard;
    }
    private static void AddAmbientTrack(Storyboard storyboard, TranslateTransform target, DependencyProperty property, double to, int seconds)
    {
        var animation = new DoubleAnimation(0, to, TimeSpan.FromSeconds(seconds)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        storyboard.Children.Add(animation);
    }
    private void StartAmbientAnimation()
    {
        if (!IsVisible || WindowState == WindowState.Minimized || _ambientStoryboard is null ||
            _navigationInProgress || _homeClockTransitionLayer is not null || _returningHomeClock) return;
        if (!_ambientStarted)
        {
            _ambientStoryboard.Begin(this, true);
            _ambientStarted = true;
        }
        else _ambientStoryboard.Resume(this);
    }
    private void PauseAmbientAnimation()
    {
        if (_ambientStarted) _ambientStoryboard?.Pause(this);
    }
    private void UpdateAmbientAnimation()
    {
        if (_ambientStoryboard is null) return;
        if (!IsVisible || WindowState == WindowState.Minimized) PauseAmbientAnimation();
        else StartAmbientAnimation();
    }
    private Border BuildTitleBar()
    {
        var grid = new Grid { Margin = new Thickness(18, 6, 16, 5) };
        // Keep the settings/window-control group at its natural width on compact
        // windows; let the title area absorb the remaining horizontal space.
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _brandLogoImage = new Image { Width = 40, Height = 40, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
        var logo = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(_style == "Pink" ? 12 : 9), Background = Brushes.Transparent, Child = _brandLogoImage, VerticalAlignment = VerticalAlignment.Center };
        UpdateBrandIcon();
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        brand.Children.Add(logo);
        var brandText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        brandText.Children.Add(Text("星伴", 18, Primary, true));
        brandText.Children.Add(Text("STAR CITIZEN COMPANION", 8, Secondary));
        brand.Children.Add(brandText);
        grid.Children.Add(brand);
        var titleArea = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _headerPageText = Text(_page, 18, Primary, true);
        titleArea.Children.Add(_headerPageText);
        var pageCaption = Text("本地舰队系统", 13, Muted);
        pageCaption.Margin = new Thickness(0, 1, 0, 0);
        titleArea.Children.Add(pageCaption);
        Grid.SetColumn(titleArea, 1); grid.Children.Add(titleArea);
        var drag = new Grid { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Arrow };
        Grid.SetColumn(drag, 1);
        System.Windows.Controls.Panel.SetZIndex(titleArea, 1); System.Windows.Controls.Panel.SetZIndex(drag, 0); grid.Children.Add(drag);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        var clock = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0), HorizontalAlignment = HorizontalAlignment.Right };
        _headerClockPanel = clock;
        clock.Opacity = 0;
        _headerClockText = Text(DateTime.Now.ToString("HH:mm:ss"), 16, Primary, true);
        _headerClockText.HorizontalAlignment = HorizontalAlignment.Right;
        clock.Children.Add(_headerClockText);
        var dateText = Text(DateTime.Now.ToString("yyyy年M月d日"), 9, Secondary);
        dateText.HorizontalAlignment = HorizontalAlignment.Right;
        clock.Children.Add(dateText);
        controls.Children.Add(clock);
        var settingsIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 6,1 L 8,1 L 8.5,3 A 4,4 0 0 1 10,4 L 12,3.3 L 13,5 L 11.5,6.5 L 11.5,8.5 L 13,10 L 12,11.7 L 10,11 A 4,4 0 0 1 8.5,12 L 8,14 L 6,14 L 5.5,12 A 4,4 0 0 1 4,11 L 2,11.7 L 1,10 L 2.5,8.5 L 2.5,6.5 L 1,5 L 2,3.3 L 4,4 A 4,4 0 0 1 5.5,3 Z M 7,5.2 A 2,2 0 1 0 7,9.2 A 2,2 0 1 0 7,5.2"), Stroke = Primary, StrokeThickness = 1.05, Width = 15, Height = 15, Stretch = Stretch.Uniform };
        var bellGrid = new Grid { Width = 20, Height = 20 };
        bellGrid.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M10 2 C7.8 2 6.2 3.8 6.2 6.3 V10 L4.5 12.5 H15.5 L13.8 10 V6.3 C13.8 3.8 12.2 2 10 2 M8.5 14 C8.7 15.2 9.3 15.8 10 15.8 C10.7 15.8 11.3 15.2 11.5 14"), Stroke = Primary, StrokeThickness = 1.35, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 15, Height = 15, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        _notificationBadge = Text("", 8, Brushes.White, true);
        _notificationBadge.HorizontalAlignment = HorizontalAlignment.Center; _notificationBadge.VerticalAlignment = VerticalAlignment.Center;
        var badge = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(8), Background = Brush("#D95660"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, Child = _notificationBadge };
        bellGrid.Children.Add(badge);
        var notificationActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            // Keep the group width unchanged while shifting the bell and settings left slightly.
            Margin = new Thickness(-8, 0, 8, 0)
        };
        var bell = ChromeButton(bellGrid, ToggleNotificationInbox, 34, 30, 4);
        _notificationBellButton = bell;
        _notificationInboxPopup = new Popup { PlacementTarget = bell, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade };
        _notificationInboxPopup.Closed += (_, _) => { };
        bell.Tag = badge;
        notificationActions.Children.Add(bell);
        UpdateNotificationBadge();
        _settingsButton = ChromeButton(settingsIcon, ToggleSettingsOverlay, 34, 30, 4);
        _settingsButton.HorizontalAlignment = HorizontalAlignment.Center;
        _settingsButton.VerticalAlignment = VerticalAlignment.Center;
        notificationActions.Children.Add(_settingsButton);
        controls.Children.Add(notificationActions);
        var rightControls = new Grid();
        rightControls.ColumnDefinitions.Add(new ColumnDefinition());
        rightControls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightControls.Children.Add(controls);
        var windowControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var minimizeIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 1,6 L 11,6"), Stroke = Primary, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 12, Height = 12, Stretch = Stretch.Uniform };
        var maximizeIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2,2 L 10,2 L 10,10 L 2,10 Z"), Stroke = Primary, StrokeThickness = 1.35, StrokeLineJoin = PenLineJoin.Round, Width = 12, Height = 12, Stretch = Stretch.Uniform };
        var closeIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2,2 L 10,10 M 10,2 L 2,10"), Stroke = Primary, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 12, Height = 12, Stretch = Stretch.Uniform };
        windowControls.Children.Add(ChromeButton(minimizeIcon, () => WindowState = WindowState.Minimized, 34, 30, 2));
        windowControls.Children.Add(ChromeButton(maximizeIcon, () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, 34, 30, 2));
        var close = ChromeButton(closeIcon, Close, 34, 30, 2); close.MouseEnter += (_, _) => { close.Background = Brush("#B84646"); closeIcon.Stroke = Brushes.White; }; close.MouseLeave += (_, _) => { close.Background = Brushes.Transparent; closeIcon.Stroke = Primary; }; windowControls.Children.Add(close);
        Grid.SetColumn(windowControls, 1); rightControls.Children.Add(windowControls);
        Grid.SetColumn(rightControls, 2); grid.Children.Add(rightControls);
        var light = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(38, 0, 38, 0), Background = HeaderLight(), IsHitTestVisible = false };
        var face = new Grid();
        // The header is translucent. Draw its original background/shadow once,
        // behind the live text, rather than applying an Effect to the whole header.
        var titleShadow = new Border
        {
            Background = HeaderBackground(), CornerRadius = new CornerRadius(16, 16, 9, 9),
            Effect = SoftShadow(24, 4, .16), IsHitTestVisible = false,
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        face.Children.Add(titleShadow);
        face.Children.Add(grid);
        face.Children.Add(light);
        var header = new Border { Margin = new Thickness(14, 8, 14, 2), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(16, 16, 9, 9), ClipToBounds = true, Child = face };
        return header;
    }
    private LinearGradientBrush HeaderBackground() => new(Color.FromArgb(IsDarkTheme ? (byte)185 : (byte)225, Panel.Color.R, Panel.Color.G, Panel.Color.B), Color.FromArgb(105, Bg.Color.R, Bg.Color.G, Bg.Color.B), 90);
    private LinearGradientBrush HeaderLight() => new(new GradientStopCollection { new(Color.FromArgb(0, Accent.Color.R, Accent.Color.G, Accent.Color.B), 0), new(Color.FromArgb(145, Accent.Color.R, Accent.Color.G, Accent.Color.B), .5), new(Color.FromArgb(0, Accent.Color.R, Accent.Color.G, Accent.Color.B), 1) }, 0);
    private Button ChromeButton(UIElement icon, Action action, double size = 42, double height = 34, double margin = 2)
    {
        var scale = new ScaleTransform(1, 1);
        var b = new Button { Content = icon, Style = (Style)FindResource("ChromeIconButtonStyle"), Width = size, Height = height, MinWidth = size, MinHeight = height, Padding = new Thickness(0), Margin = new Thickness(margin, 0, margin, 0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Foreground = Primary, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, RenderTransformOrigin = new Point(.5, .5), RenderTransform = scale, Focusable = false, IsTabStop = false, FocusVisualStyle = null };
        b.MouseEnter += (_, _) =>
        {
            var zoom = new DoubleAnimation(1.055, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        };
        b.MouseLeave += (_, _) =>
        {
            var reset = new DoubleAnimation(1, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, reset);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, reset);
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        b.Click += (_, _) => action();
        AddButtonMotion(b);
        return b;
    }
    private Border BuildModuleBar()
    {
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var page in _pages)
        {
            var button = new Button { Content = BuildNavigationContent(page), Style = (Style)FindResource("FlatButtonStyle"), Height = 44, MinWidth = 96, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(3, 4, 3, 4), Background = Brushes.Transparent, Foreground = Primary, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1), FontSize = 18, FontWeight = FontWeights.Bold, Cursor = System.Windows.Input.Cursors.Hand, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(1, 1) };
            button.MouseEnter += (_, _) =>
            {
                if (_page != page) button.Background = NavigationHoverBrush();
                AnimateElementScale(button, 1.045, 125);
            };
            button.MouseLeave += (_, _) =>
            {
                if (_page != page) button.Background = Brushes.Transparent;
                AnimateElementScale(button, 1, 145);
            };
            button.PreviewMouseLeftButtonDown += (_, _) => AnimateElementScale(button, .985, 65);
            button.PreviewMouseLeftButtonUp += (_, _) => AnimateElementScale(button, button.IsMouseOver ? 1.045 : 1, 85);
            _navButtons[page] = button; button.Click += (_, _) => Navigate(page); AddButtonMotion(button); tabs.Children.Add(button);
        }
        return SeparateOpaqueSurfaceShadow(new Border { Height = 68, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 10, 16, 10), Padding = new Thickness(10, 6, 10, 6), Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(34), Effect = SoftShadow(18, 5, .2), Child = tabs, Visibility = Visibility.Collapsed, Opacity = 0, RenderTransformOrigin = new Point(.09, .5), RenderTransform = new ScaleTransform(1, 1) });
    }
    private void UpdateNavigationButtons()
    {
        foreach (var (page, button) in _navButtons)
        {
            var active = _page == page;
            button.Background = active ? Brush(ThemeColor("#203144", "#F6E7EE", "#E6F0F2", "#E2E3E5", "#2A2B2E")) : Brushes.Transparent;
            button.Foreground = active ? Accent : Primary;
            button.Content = BuildNavigationContent(page);
            button.BorderBrush = active ? Accent : Brushes.Transparent;
            button.BorderThickness = new Thickness(1);
            button.FontSize = 18;
            button.FontWeight = FontWeights.Bold;
        }
    }
    private SolidColorBrush NavigationHoverBrush()
    {
        var baseColor = ColorOf(ThemeColor("#5A9BB0", "#D68EAD", "#8FBAC8", "#74787D", "#E5484D"));
        return new SolidColorBrush(Color.FromArgb(105, baseColor.R, baseColor.G, baseColor.B));
    }
    private void Render()
    {
        if (_page != "首页") CancelHomeModuleEntrance();
        FinishLocationDrag();
        _locationDragLayer = null;
        _locationDragCards.Clear();
        StopDrivingIndicator();
        _fleetRowsPanel = null; _fleetRowsScrollViewer = null; _fleetRowsViewportHost = null; _fleetViewSwitcherHost = null; _fleetDrivingBarHost = null; _reorderLocationsView = null;
        _fleetConfidenceLabels.Clear();
        StopCompanionAnimation();
        _companionDial = null;
        _companionPosition = null;
        if (_page != "首页")
        {
            _clockDigitalText = null;
            _clockDigitalSecondsText = null;
            _homeClockPanel = null;
            _homeClockDial = null;
            _clockSecondsText = null;
            _hourHandTransform = null;
            _minuteHandTransform = null;
            _secondHandTransform = null;
            _hourHand = null;
            _minuteHand = null;
            _secondHand = null;
            _clockHandsInitialized = false;
        }
        if (_page != "概览" && _page != "首页")
        {
            _clockTimeText = null;
            _clockSecondsText = null;
            _clockDateText = null;
            _hourHandTransform = null;
            _minuteHandTransform = null;
            _secondHandTransform = null;
            _clockHandsInitialized = false;
            _homeClockPanel = null;
            _homeClockDial = null;
            _hourHand = null;
            _minuteHand = null;
            _secondHand = null;
            _gameUsageStatus = null;
            _gameUsageValues.Clear();
        }
        if (_headerPageText is not null) _headerPageText.Text = _page;
        if (_headerClockPanel is not null) _headerClockPanel.Opacity = _page == "首页" || _homeClockTransitionLayer is not null ? 0 : 1;
        UpdateNavigationButtons();
        var showModuleBar = !_settingsOverlayOpen && _page != "首页";
        if (_deferPageAppearance)
        {
            SetModuleBarVisibility(showModuleBar, immediate: true);
            if (showModuleBar && _moduleBar is not null) _moduleBar.Opacity = 0;
        }
        else if (showModuleBar && _navigationInProgress && !_moduleMenuVisible) ExpandModuleBarFromCenter();
        else SetModuleBarVisibility(showModuleBar, immediate: _navigationInProgress);
        var page = _page == "首页" ? Home() : _page switch { "概览" => Dashboard(), "舰队" => TakePreparedFleetPage() ?? Fleet(), "地点" => Locations(), "对比" => Compare(), _ => Showcase() };
        _content.Content = page;
        if (_deferPageAppearance)
        {
            _content.BeginAnimation(OpacityProperty, null);
            // Keep the real target arranged below the retained outgoing page.
            // Unprepared glyphs are rasterized a few at a time between frames.
            _content.Visibility = Visibility.Visible;
            _content.Opacity = .001;
        }
        else { _content.Visibility = Visibility.Visible; AnimatePage(); }
        UpdateNotificationPosition();
        if (_page == "舰队") Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(CheckUnknownStatusReminders));
        UpdateClock();
        StartLiveClock();
    }
    private void SetModuleBarVisibility(bool show, bool immediate = false)
    {
        if (_moduleBar is null) return;
        if (immediate)
        {
            ++_moduleTransitionVersion;
            _moduleMenuVisible = show;
            _moduleBar.BeginAnimation(OpacityProperty, null);
            _moduleBar.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _moduleBar.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            if (_moduleBar.RenderTransform is ScaleTransform scale) { scale.ScaleX = 1; scale.ScaleY = 1; }
            foreach (var button in _navButtons.Values)
            {
                button.BeginAnimation(OpacityProperty, null);
                button.Opacity = 1;
            }
            _moduleBar.Opacity = show ? 1 : 0;
            _moduleBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        if (_moduleMenuVisible == show) return;
        _moduleMenuVisible = show;
        var transitionVersion = ++_moduleTransitionVersion;
        var from = _moduleBar.Opacity;
        _moduleBar.BeginAnimation(OpacityProperty, null);
        if (show) { _moduleBar.Visibility = Visibility.Visible; _moduleBar.Opacity = 0; }
        var opacity = new DoubleAnimation(show ? 0 : from, show ? 1 : 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        opacity.Completed += (_, _) =>
        {
            if (transitionVersion != _moduleTransitionVersion) return;
            _moduleBar.BeginAnimation(OpacityProperty, null);
            _moduleBar.Opacity = show ? 1 : 0;
            if (!show && !_moduleMenuVisible) _moduleBar.Visibility = Visibility.Collapsed;
        };
        _moduleBar.BeginAnimation(OpacityProperty, opacity);
    }
    private void ExpandModuleBarFromCenter()
    {
        if (_moduleBar is null) return;
        var version = ++_moduleTransitionVersion;
        _moduleMenuVisible = true;
        _moduleBar.Visibility = Visibility.Visible;
        _moduleBar.BeginAnimation(OpacityProperty, null);
        _moduleBar.RenderTransformOrigin = new Point(.5, .5);
        var transform = _moduleBar.RenderTransform as ScaleTransform;
        if (transform is null) _moduleBar.RenderTransform = transform = new ScaleTransform(1, 1);
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        transform.ScaleX = .025;
        transform.ScaleY = .92;
        _moduleBar.Opacity = .72;

        // Reveal items in sequence as the bar expands. The page below starts its own fade.
        var index = 0;
        foreach (var button in _navButtons.Values)
        {
            button.BeginAnimation(OpacityProperty, null);
            button.Opacity = 0;
            var itemFade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(175))
            {
                BeginTime = TimeSpan.FromMilliseconds(45 + index * 38),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            itemFade.Completed += (_, _) =>
            {
                if (version != _moduleTransitionVersion) return;
                button.BeginAnimation(OpacityProperty, null);
                button.Opacity = 1;
            };
            button.BeginAnimation(OpacityProperty, itemFade, HandoffBehavior.SnapshotAndReplace);
            index++;
        }

        var expandX = new DoubleAnimation(.025, 1, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        expandX.Completed += (_, _) =>
        {
            if (version != _moduleTransitionVersion) return;
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _moduleBar.BeginAnimation(OpacityProperty, null);
            transform.ScaleX = transform.ScaleY = 1;
            _moduleBar.Opacity = 1;
        };
        Timeline.SetDesiredFrameRate(expandX, 60);
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, expandX, HandoffBehavior.SnapshotAndReplace);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.92, 1, TimeSpan.FromMilliseconds(250))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
        _moduleBar.BeginAnimation(OpacityProperty, new DoubleAnimation(.72, 1, TimeSpan.FromMilliseconds(230))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }
    private void AnimatePage(int delayMs = 35, bool prepared = false)
    {
        _content.BeginAnimation(OpacityProperty, null);
        if (!IsLoaded || !IsVisible || WindowState == WindowState.Minimized)
        {
            ++_pageTransitionVersion;
            _content.Opacity = 1;
            _content.BeginAnimation(OpacityProperty, null);
            _pageFadeInProgress = false;
            TryCompleteNavigation();
            return;
        }
        var version = ++_pageTransitionVersion;
        _pageFadeInProgress = true;
        _content.Opacity = prepared ? .001 : 0;
        // A page-wide scale shifts the clock's destination and rerasterizes all page text.
        // Use opacity for page transitions; only the small orb and burst are transformed.
        _content.RenderTransform = Transform.Identity;
        var fade = new DoubleAnimation(prepared ? .001 : 0, 1, TimeSpan.FromMilliseconds(PageFadeInDurationMs))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Timeline.SetDesiredFrameRate(fade, 120);
        fade.Completed += (_, _) =>
        {
            if (version != _pageTransitionVersion) return;
            _content.Opacity = 1;
            _content.BeginAnimation(OpacityProperty, null);
            _pageFadeInProgress = false;
            // The Home page is fully visible now; the clock orb/burst may continue,
            // but it must not hold the whole page's hit testing hostage.
            if (_navigationInProgress && _returningHomeClock && _page == "首页")
                _content.IsHitTestVisible = true;
            TryCompleteNavigation();
        };
        _content.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }
    private UIElement Home()
    {
        var homeRoot = new Grid();
        var outer = new Grid { MaxWidth = 1740, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.45, GridUnitType.Star) });
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        _gameUsageValues.Clear();

        var clockPanel = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(12, 0, 6, 0), MinHeight = 450 };
        _homeClockPanel = clockPanel;
        _clockHandsInitialized = false;
        if (_returningHomeClock) clockPanel.Opacity = _deferPageAppearance ? .001 : 0;
        clockPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        clockPanel.RowDefinitions.Add(new RowDefinition());
        clockPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var dial = BuildCompanionClockDial();
        _homeClockDial = dial;
        // Scale the dial into its actual column instead of letting a fixed 290px
        // visual overflow beneath the center cards at smaller window widths.
        var dialViewport = new Viewbox
        {
            Child = dial, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetRow(dialViewport, 1);
        clockPanel.Children.Add(dialViewport);

        var clockFooter = new StackPanel { Margin = new Thickness(8, 0, 8, 4) };
        clockFooter.Children.Add(new Border { Width = 38, Height = 1, Background = Line, Margin = new Thickness(0, 0, 0, 14), HorizontalAlignment = HorizontalAlignment.Center });
        _clockDateText = Text("", 13, Secondary, true);
        _clockDateText.TextAlignment = TextAlignment.Center;
        clockFooter.Children.Add(_clockDateText);
        Grid.SetRow(clockFooter, 2);
        clockPanel.Children.Add(clockFooter);
        outer.Children.Add(clockPanel);

        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
        var intro = new StackPanel { Margin = new Thickness(4, 0, 4, 18) };
        intro.Children.Add(Text("个人舰队 · 本地工作区", 11, Accent, true));
        intro.Children.Add(Text("欢迎回来，飞行员", 34, Primary, true));
        intro.Children.Add(Text("选择一个模块，继续管理或浏览你的舰队。", 14, Secondary));
        center.Children.Add(intro);
        var tiles = new Grid();
        for (var column = 0; column < 12; column++)
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(174) });
        tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(164) });
        tiles.SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < 470;
            tiles.RowDefinitions[0].Height = new GridLength(compact ? 160 : 174);
            tiles.RowDefinitions[1].Height = new GridLength(compact ? 160 : 164);
        };
        void FocusTile(Button? hovered)
        {
            if (_navigationInProgress) return;
            foreach (var button in tiles.Children.OfType<Button>())
            {
                var active = ReferenceEquals(button, hovered);
                var scale = GetHomeTileScale(button);
                if (scale is null) continue;
                var duration = TimeSpan.FromMilliseconds(160);
                var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(active ? 1.06 : 1, duration) { EasingFunction = easing });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(active ? 1.06 : 1, duration) { EasingFunction = easing });
                System.Windows.Controls.Panel.SetZIndex(button, active ? 1 : 0);
            }
        }
        var entries = new (string Page, string Icon, string Title, string Description)[]
        {
            ("概览", "◫", "舰队概览", "舰队规模与近期动态"),
            ("舰队", "◇", "我的舰队", "搜索、筛选并管理舰船记录"),
            ("地点", "⌖", "常用地点", "查看停放地点与舰队分布"),
            ("对比", "⇄", "舰船对比", "并列查看舰船基础信息"),
            ("星枢", "▧", "星枢", "小游戏与实用趣味功能合集")
        };
        var homeModuleTiles = new List<Button>(entries.Length);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var isPrimaryTile = entry.Page == "舰队";
            var content = new Grid(); content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); content.RowDefinitions.Add(new RowDefinition());
            var homeIcon = BuildHomeHoverIcon(entry.Page, entry.Title);
            content.Children.Add(homeIcon.Host);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, isPrimaryTile ? 6 : 8, 0, 0) };
            var title = Text(entry.Title, isPrimaryTile ? 25 : 20, Primary, true);
            title.Height = isPrimaryTile ? 44 : 36; title.VerticalAlignment = VerticalAlignment.Center; title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
            var description = Text(isPrimaryTile ? "搜索 · 筛选 · 舰船状态" : entry.Description, 12, Secondary);
            description.Height = isPrimaryTile ? 26 : 30; description.VerticalAlignment = VerticalAlignment.Top; description.TextWrapping = TextWrapping.Wrap;
            info.Children.Add(title); info.Children.Add(description);
            Grid.SetRow(info, 1); content.Children.Add(info);
            var tileBackground = new SolidColorBrush(ColorOf(ThemeColor("#102033", "#FFFCFD", "#FFFEFA", "#FFFFFF", "#151619")));
            var tile = new Button
            {
                Content = content,
                Style = CreateHomeTileStyle(entry.Page switch
                {
                    "舰队" => new CornerRadius(32),
                    "概览" => new CornerRadius(24, 30, 24, 30),
                    "地点" => new CornerRadius(28, 22, 28, 22),
                    "对比" => new CornerRadius(22, 28, 22, 28),
                    _ => new CornerRadius(28, 24, 28, 24)
                }),
                Background = tileBackground,
                Foreground = Primary,
                BorderBrush = Brush(ThemeColor("#294156", "#E9DDE5", "#D8E5E8", "#D9DADD", "#303236")),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(isPrimaryTile ? 18 : 14),
            // Keep the primary Fleet island centered between Compare and Showcase.
            Margin = new Thickness(6),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = entry.Description
            };
            // WPF normally skips InitialShowDelay when switching between tooltips
            // inside BetweenShowDelay. Home tiles should each honor the normal delay.
            ToolTipService.SetBetweenShowDelay(tile, 0);
            AddHomeTileMotion(tile, tileBackground, homeIcon);
            tile.RenderTransformOrigin = new Point(.5, .5);
            var scale = new ScaleTransform(_returningHomeClock ? .96 : 1, _returningHomeClock ? .96 : 1);
            var translation = new TranslateTransform(0, _returningHomeClock ? 12 : 0);
            tile.RenderTransform = new TransformGroup { Children = { scale, translation } };
            if (_returningHomeClock) tile.Opacity = _deferPageAppearance ? .001 : 0;
            tile.MouseEnter += (_, _) => FocusTile(tile);
            tile.MouseLeave += (_, _) => FocusTile(null);
            tile.Click += (_, _) => Navigate(entry.Page); AddButtonMotion(tile);
            tile.Tag = entry.Page;
            if (entry.Page is "概览" or "舰队")
            {
                Grid.SetRow(tile, 0);
                Grid.SetColumn(tile, entry.Page == "概览" ? 0 : 4);
                Grid.SetColumnSpan(tile, entry.Page == "概览" ? 4 : 8);
            }
            else
            {
                Grid.SetRow(tile, 1);
                Grid.SetColumn(tile, entry.Page switch { "地点" => 0, "对比" => 4, _ => 8 });
                Grid.SetColumnSpan(tile, 4);
            }
            tiles.Children.Add(tile);
            homeModuleTiles.Add(tile);
        }
        if (_returningHomeClock) BeginHomeModuleEntrance(homeModuleTiles);
        center.Children.Add(tiles);
        Grid.SetColumn(center, 1); outer.Children.Add(center);

        var gamePanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(30, 0, 0, 0) };
        gamePanel.Children.Add(Text("STAR CITIZEN", 12, Accent, true));
        gamePanel.Children.Add(Text("游戏统计", 17, Accent, true));
        _gameUsageStatus = Text("统计仅覆盖舰队管理器运行期间检测到的游戏进程", 12, Muted);
        _gameUsageStatus.Margin = new Thickness(0, 3, 0, 10);
        gamePanel.Children.Add(_gameUsageStatus);
        gamePanel.Children.Add(GameUsageCell("启动次数", "launches", 19, Accent));
        gamePanel.Children.Add(GameUsageCell("累计时长", "total", 19, Accent));
        gamePanel.Children.Add(GameUsageCell("单次时长", "last", 19, Accent));
        gamePanel.Children.Add(GameUsageCell("平均时长", "average", 19, Accent));
        gamePanel.Children.Add(GameUsageCell("最长时长", "longest", 19, Accent));
        gamePanel.Children.Add(GameUsageCell("最近启动 / 退出", "recent", 14, Accent));
        Grid.SetColumn(gamePanel, 2); outer.Children.Add(gamePanel);
        BeginHomeGameStatsEntrance(gamePanel);
        UpdateClock();
        RefreshGameUsage();
        StartLiveClock();
        homeRoot.Children.Add(outer);
        var versionText = Text($"v{CurrentVersion}", 10, Muted);
        versionText.Opacity = .72;
        versionText.HorizontalAlignment = HorizontalAlignment.Right;
        versionText.VerticalAlignment = VerticalAlignment.Bottom;
        versionText.Margin = new Thickness(0, 0, 16, 10);
        versionText.IsHitTestVisible = false;
        homeRoot.Children.Add(versionText);
        // On short windows the centered home composition can exceed the content
        // viewport and clip the intro at its top edge. Keep its normal centered
        // presentation when it fits, while allowing the whole composition to
        // scroll from the top when the window is shorter than its content.
        var homeViewport = new ScrollViewer
        {
            Content = outer,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            CanContentScroll = false,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = false
        };
        homeRoot.Children.Remove(outer);
        System.Windows.Controls.Panel.SetZIndex(homeViewport, -1);
        homeRoot.Children.Add(homeViewport);
        return homeRoot;
    }
    private void AddHomeTileMotion(Button tile, SolidColorBrush background, HomeHoverIcon icon)
    {
        var restingColor = background.Color;
        var hoverColor = ColorOf(ThemeColor("#19354A", "#F8EAF0", "#DFECF0", "#E8E9EB", "#242528"));
        tile.MouseEnter += (_, _) =>
        {
            background.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(hoverColor, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            icon.Frame.BorderBrush = Accent;
            icon.AccentIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(95)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            icon.BaseIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(95)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            icon.Frame.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(icon.ExpandedWidth, TimeSpan.FromMilliseconds(icon.ExpandDurationMs))
            {
                BeginTime = TimeSpan.FromMilliseconds(65),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            icon.LabelReveal.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(new Rect(0, 0, icon.LabelWidth, 46), TimeSpan.FromMilliseconds(icon.ExpandDurationMs))
            {
                BeginTime = TimeSpan.FromMilliseconds(65),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        };
        tile.MouseLeave += (_, _) =>
        {
            background.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(restingColor, TimeSpan.FromMilliseconds(210)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            icon.Frame.BorderBrush = Brush(ThemeColor("#385265", "#EAD9E2", "#D3E4E8", "#D5D7DA", "#37393D"));
            icon.AccentIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(100)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            icon.BaseIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(100)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            icon.Frame.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(46, TimeSpan.FromMilliseconds(icon.CollapseDurationMs)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            icon.LabelReveal.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(new Rect(0, 0, 0, 46), TimeSpan.FromMilliseconds(icon.CollapseDurationMs)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
    }
    private Style CreateHomeTileStyle(CornerRadius radius)
    {
        var template = new ControlTemplate(typeof(Button));
        var surface = new FrameworkElementFactory(typeof(Border), "Surface");
        surface.SetValue(Border.CornerRadiusProperty, radius);
        surface.SetValue(Border.SnapsToDevicePixelsProperty, true);
        surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        surface.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        surface.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        surface.AppendChild(presenter);
        template.VisualTree = surface;

        var hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Surface"));
        template.Triggers.Add(hover);
        var focused = new Trigger { Property = Button.IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Surface"));
        template.Triggers.Add(focused);
        var pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Surface"));
        template.Triggers.Add(pressed);
        var disabled = new Trigger { Property = Button.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45));
        template.Triggers.Add(disabled);

        var style = new Style(typeof(Button)) { BasedOn = (Style)FindResource("FlatButtonStyle") };
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        return style;
    }
    private static void AddButtonMotion(Button button) => button.SnapsToDevicePixels = true;
    private static void AnimateElementScale(FrameworkElement element, double target, int durationMs)
    {
        if (element.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(1, 1);
            element.RenderTransform = scale;
        }
        element.RenderTransformOrigin = new Point(.5, .5);
        var version = (int)scale.GetValue(TextScaleAnimationVersionProperty) + 1;
        scale.SetValue(TextScaleAnimationVersionProperty, version);
        var fromX = scale.ScaleX;
        var fromY = scale.ScaleY;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = target; scale.ScaleY = target;
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var x = new DoubleAnimation(fromX, target, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = easing, FillBehavior = FillBehavior.Stop };
        var y = new DoubleAnimation(fromY, target, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = easing, FillBehavior = FillBehavior.Stop };
        // A settled control must return to its exact base transform. Do not retain
        // a completed animation clock that leaves the text in an animated subtree.
        y.Completed += (_, _) =>
        {
            if ((int)scale.GetValue(TextScaleAnimationVersionProperty) != version) return;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, x, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, y, HandoffBehavior.SnapshotAndReplace);
    }
    private StackPanel PageHeader(string title, string subtitle)
    {
        var fleetPage = _page == "舰队";
        var fleetWeight = fleetPage ? FontWeights.ExtraBold : FontWeights.SemiBold;
        var h = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
        h.Children.Add(new CrispTextBlock { Text = "舰队管理  /  本地数据", Foreground = Accent, FontSize = 11, FontWeight = fleetWeight });
        h.Children.Add(new CrispTextBlock { Text = title, FontSize = 30, FontWeight = fleetWeight, Foreground = Primary, Margin = new Thickness(0, 7, 0, 0) });
        h.Children.Add(new CrispTextBlock { Text = subtitle, FontSize = 13, FontWeight = fleetPage ? FontWeights.ExtraBold : FontWeights.Normal, Foreground = Secondary, Margin = new Thickness(0, 5, 0, 0) }); return h;
    }
    private DropShadowEffect SoftShadow(double blur = 16, double depth = 4, double opacity = .16) => new() { Color = Colors.Black, BlurRadius = blur, ShadowDepth = depth, Opacity = opacity, RenderingBias = RenderingBias.Performance };
    private Border Card(UIElement child, Thickness? margin = null, bool elevated = true)
    {
        var shadow = elevated ? SoftShadow() : null;
        var face = new Border { Child = child, Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15), Padding = new Thickness(17) };
        var layers = new Grid();
        if (shadow is not null) layers.Children.Add(new Border { Background = Panel, CornerRadius = new CornerRadius(15), Effect = shadow, IsHitTestVisible = false });
        layers.Children.Add(face);
        var card = new Border { Child = layers, Background = Brushes.Transparent, Margin = margin ?? new Thickness(0, 0, 12, 12) };
        card.MouseEnter += (_, _) =>
        {
            face.BorderBrush = Accent;
            if (shadow is not null) shadow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(.24, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        card.MouseLeave += (_, _) =>
        {
            face.BorderBrush = Line;
            if (shadow is not null) shadow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(.16, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        return card;
    }
    private TextBlock Text(string value, double size = 13, Brush? color = null, bool bold = false) => new CrispTextBlock() { Text = value, FontSize = Math.Max(_page == "舰队" ? 12 : 11, size), Foreground = color ?? Primary, FontFamily = (FontFamily)FindResource("InterfaceFontFamily"), FontWeight = _page == "舰队" ? FontWeights.Bold : bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
    private Button Action(string label, Action action)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("FlatButtonStyle"), Padding = new Thickness(13, 8, 13, 8), Margin = new Thickness(0, 0, 8, 0), Background = Panel, Foreground = Accent, BorderBrush = Line, BorderThickness = new Thickness(1), FontWeight = _page == "舰队" ? FontWeights.ExtraBold : FontWeights.Normal, Cursor = System.Windows.Input.Cursors.Hand };
        var busy = false;
        b.Click += (_, _) =>
        {
            if (busy) return;
            busy = true;
            try { action(); }
            catch (Exception ex) { MessageBox.Show(this, "操作未能完成。\n\n" + ex.Message, "操作失败", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { busy = false; }
        };
        AddButtonMotion(b);
        return b;
    }
    private UIElement ThemePicker(string selected, IEnumerable<string> choices, Action<string> changed, double width, bool fleetOptionFeedback = false, bool compactFleetFeedback = false)
    {
        var options = choices.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Keep the active filter visible at the top when the menu is reopened.
        // The old buttons retained their initial selected styling, so the default
        // "全部…" item could stay highlighted after another choice was made.
        options.RemoveAll(option => string.Equals(option, selected, StringComparison.OrdinalIgnoreCase));
        options.Insert(0, selected);
        var label = Text(selected, _page == "舰队" ? 14 : 12, Primary, true);
        label.TextWrapping = TextWrapping.NoWrap;
        bool IsManufacturer(string value) => (options.Contains("全部制造商") && value != "全部制造商") || _shipCatalog.Any(entry => entry.Manufacturer.Equals(value, StringComparison.OrdinalIgnoreCase));
        label.FontStyle = IsManufacturer(selected) ? FontStyles.Italic : FontStyles.Normal;
        var triggerContent = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var selectedLogo = new Image { Width = 17, Height = 17, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 5, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        selectedLogo.Source = IsManufacturer(selected) ? BrandLogoSource(selected, ThemedMonoLogoVariant) : null;
        if (selectedLogo.Source is not null) triggerContent.Children.Add(selectedLogo);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextAlignment = TextAlignment.Center;
        triggerContent.Children.Add(label);
        var chevron = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M1,1 L5,5 L9,1"), Stroke = Accent, StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = 9, Height = 5, Stretch = Stretch.Fill, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 1, 0, 0), SnapsToDevicePixels = true
        };
        triggerContent.Children.Add(chevron);

        var popup = new Popup { Placement = PlacementMode.Bottom, StaysOpen = true, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade };
        var list = new StackPanel();
        list.Children.Add(Text("选择项目", 10, Muted, true));
        var optionButtons = new List<Button>();
        void SelectOption(Button selectedButton, string value)
        {
            foreach (var item in optionButtons)
            {
                var active = ReferenceEquals(item, selectedButton);
                item.Background = active ? Brush(ThemeColor("#203144", "#F6E7EE", "#E6F0F2", "#E2E3E5", "#2A2B2E")) : Brushes.Transparent;
                item.Foreground = active ? Accent : Primary;
                item.BorderBrush = active ? Line : Brushes.Transparent;
            }
            list.Children.Remove(selectedButton);
            var allButton = optionButtons.FirstOrDefault(item =>
                (item.Tag as string)?.StartsWith("全部", StringComparison.Ordinal) == true);
            if (allButton is not null) list.Children.Remove(allButton);
            list.Children.Insert(1, selectedButton);
            if (allButton is not null && !ReferenceEquals(allButton, selectedButton))
                list.Children.Insert(2, allButton);
            label.Text = value;
            label.FontStyle = IsManufacturer(value) ? FontStyles.Italic : FontStyles.Normal;
            selectedLogo.Source = IsManufacturer(value) ? BrandLogoSource(value, ThemedMonoLogoVariant) : null;
            if (selectedLogo.Source is null) triggerContent.Children.Remove(selectedLogo);
            else if (!triggerContent.Children.Contains(selectedLogo)) triggerContent.Children.Insert(0, selectedLogo);
        }
        foreach (var option in options)
        {
            var isSelected = string.Equals(option, selected, StringComparison.OrdinalIgnoreCase);
            var optionButton = new Button
            {
                Content = option,
                Tag = option,
                Style = (Style)FindResource("FlatButtonStyle"),
                Height = 38,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(compactFleetFeedback ? 3 : 0, 2, compactFleetFeedback ? 3 : 0, 2),
                Background = isSelected ? Brush(ThemeColor("#203144", "#F6E7EE", "#E6F0F2", "#E2E3E5", "#2A2B2E")) : Brushes.Transparent,
                Foreground = isSelected ? Accent : Primary,
                BorderBrush = isSelected ? Line : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                FontSize = 13,
                FontStyle = IsManufacturer(option) ? FontStyles.Italic : FontStyles.Normal,
                FontWeight = fleetOptionFeedback || _page == "舰队" ? FontWeights.ExtraBold : FontWeights.SemiBold,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            if (IsManufacturer(option))
            {
                var optionContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var logo = new Image { Width = 20, Height = 20, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 8, 0),
                    Source = BrandLogoSource(option, ThemedMonoLogoVariant), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
                if (logo.Source is not null) optionContent.Children.Add(logo);
                var name = Text(option, 13, isSelected ? Accent : Primary, true); name.FontStyle = FontStyles.Italic; name.VerticalAlignment = VerticalAlignment.Center;
                optionContent.Children.Add(name);
                optionButton.Content = optionContent;
            }
            optionButtons.Add(optionButton);
            if (fleetOptionFeedback)
            {
                var selectedBackground = Brush(ThemeColor("#203144", "#F6E7EE", "#E6F0F2", "#E2E3E5", "#2A2B2E"));
                var hoverBackground = Brush(ThemeColor("#293F50", "#F1E0E9", "#DCE9ED", "#E9EAEC", "#292A2D"));
                optionButton.RenderTransformOrigin = new Point(.5, .5);
                optionButton.RenderTransform = new ScaleTransform(1, 1);
                optionButton.MouseEnter += (_, _) =>
                {
                    var active = string.Equals(label.Text, optionButton.Tag as string, StringComparison.OrdinalIgnoreCase);
                    optionButton.Background = hoverBackground;
                    optionButton.BorderBrush = active ? Accent : Line;
                    AnimateElementScale(optionButton, compactFleetFeedback ? 1.003 : 1.006, 115);
                };
                optionButton.MouseLeave += (_, _) =>
                {
                    var active = string.Equals(label.Text, optionButton.Tag as string, StringComparison.OrdinalIgnoreCase);
                    optionButton.Background = active ? selectedBackground : Brushes.Transparent;
                    optionButton.Foreground = active ? Accent : Primary;
                    optionButton.BorderBrush = active ? Line : Brushes.Transparent;
                    AnimateElementScale(optionButton, 1, 130);
                };
                optionButton.PreviewMouseLeftButtonDown += (_, _) => AnimateElementScale(optionButton, .997, 60);
                optionButton.PreviewMouseLeftButtonUp += (_, _) => AnimateElementScale(optionButton, optionButton.IsMouseOver ? (compactFleetFeedback ? 1.003 : 1.006) : 1, 80);
            }
            optionButton.Click += (_, _) =>
            {
                SelectOption(optionButton, option);
                CloseThemePicker(popup);
                changed(option);
            };
            list.Children.Add(optionButton);
        }
        popup.Child = SeparateOpaqueSurfaceShadow(new Border
        {
            Width = width,
            MaxHeight = 320,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(8),
            Background = Panel,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Effect = SoftShadow(20, 7, .24),
            Child = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        });
        var trigger = new Button
        {
            Content = triggerContent,
            Style = (Style)FindResource("ThemePickerButtonStyle"),
            Width = width,
            Height = 40,
            Padding = new Thickness(12, 0, 12, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Panel,
            Foreground = Primary,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        popup.PlacementTarget = trigger;
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeThemePickerPopup, popup))
            {
                _activeThemePickerPopup = null;
                _activeThemePickerTrigger = null;
            }
        };
        trigger.Click += (_, _) =>
        {
            if (popup.IsOpen) CloseThemePicker(popup);
            else
            {
                CloseThemePicker();
                _activeThemePickerPopup = popup;
                _activeThemePickerTrigger = trigger;
                trigger.BorderBrush = Line;
                trigger.BorderThickness = new Thickness(1);
                popup.IsOpen = true;
            }
        };
        trigger.MouseLeave += (_, _) =>
        {
            if (!popup.IsOpen)
            {
                trigger.BorderBrush = Line;
                trigger.BorderThickness = new Thickness(1);
            }
        };
        trigger.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // A native double-click would otherwise toggle twice and reopen the picker after it closes.
            if (e.ClickCount < 2 || !popup.IsOpen) return;
            CloseThemePicker(popup);
            e.Handled = true;
        };
        AddButtonMotion(trigger);
        return trigger;
    }
    private void HandleThemePickerOutsideMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_activeThemePickerPopup is not { IsOpen: true } popup) return;
        var source = e.OriginalSource as DependencyObject;
        if (IsWithinElement(source, popup.Child) || IsWithinElement(source, _activeThemePickerTrigger)) return;
        CloseThemePicker(popup);
    }
    private static bool IsWithinElement(DependencyObject? source, DependencyObject? target)
    {
        if (target is null) return false;
        for (var current = source; current is not null; current = current is FrameworkContentElement content
                 ? content.Parent
                 : LogicalTreeHelper.GetParent(current) ?? (current is Visual ? VisualTreeHelper.GetParent(current) : null))
            if (ReferenceEquals(current, target)) return true;
        return false;
    }
    private void CloseThemePicker(Popup? popup = null)
    {
        var active = popup ?? _activeThemePickerPopup;
        if (active is null) return;
        var activeTrigger = ReferenceEquals(_activeThemePickerPopup, active) ? _activeThemePickerTrigger : null;
        var focused = Keyboard.FocusedElement as DependencyObject;
        var pickerHadKeyboardFocus = IsWithinElement(focused, active.Child) || IsWithinElement(focused, activeTrigger);
        active.IsOpen = false;
        if (activeTrigger?.IsMouseOver == true)
        {
            activeTrigger.BorderBrush = Brushes.Transparent;
            activeTrigger.BorderThickness = new Thickness(0);
        }
        if (pickerHadKeyboardFocus) Keyboard.ClearFocus();
        if (ReferenceEquals(_activeThemePickerPopup, active))
        {
            _activeThemePickerPopup = null;
            _activeThemePickerTrigger = null;
        }
    }
    private UIElement GameUsageCell(string label, string key, double valueSize = 12, Brush? valueBrush = null)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 18, 8) };
        cell.Children.Add(Text(label, 12, Secondary));
        var value = Text("—", valueSize, valueBrush ?? Primary, true);
        value.FontFamily = (FontFamily)FindResource("NumericFontFamily");
        value.FontWeight = FontWeights.SemiBold;
        _gameUsageValues[key] = value;
        cell.Children.Add(value);
        return cell;
    }
    private BitmapImage? LoadImage(string? path, int width, int height)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var image = new BitmapImage();
            using var stream = UserDataProtection.OpenRead(path);
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = width; image.DecodePixelHeight = height; image.StreamSource = stream; image.EndInit(); image.Freeze();
            return image;
        }
        catch { return null; }
    }
    private UIElement Compare()
    {
        var maximum = Math.Clamp((int)((ActualWidth - 360) / 220), 2, 5);
        if (_shipCatalog.Count > 0)
        {
            if (_compareModelIds.Count == 0) _compareModelIds.AddRange(_shipCatalog.Take(2).Select(s => s.Id));
            _compareCount = Math.Clamp(_compareCount, 2, maximum);
            ResizeCompareSelection(_compareCount);
        }
        var page = new DockPanel(); var header = PageHeader("舰船对比", "从 GPT Home 舰船目录选择型号，参数只显示数据源中实际提供的字段。"); DockPanel.SetDock(header, Dock.Top); page.Children.Add(header);
        var body = new StackPanel();
        var pageScroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false,
            Background = Brushes.Transparent
        };
        pageScroll.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 || pageScroll.ScrollableHeight <= 0) return;
            pageScroll.ScrollToVerticalOffset(pageScroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        if (_shipCatalogError is not null)
        {
            body.Children.Add(Card(Text(_shipCatalogError + " 对比目录暂不可用，现有舰队档案仍保留。", 13, Accent)));
        }
        else if (_shipCatalog.Count == 0) body.Children.Add(Card(Text("舰船目录暂时没有可用型号。请检查程序目录中的 Data 文件。", 13, Secondary)));
        else
        {
            var selectorRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 12) };
            var counts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            for (var count = 2; count <= maximum; count++)
            {
                var selectedCount = count;
                var selected = _compareModelIds.Count == selectedCount;
                var button = Action($"{selectedCount} 艘", () => { ResizeCompareSelection(selectedCount); Render(); });
                button.Margin = new Thickness(0, 0, 7, 0); button.Padding = new Thickness(15, 8, 15, 8);
                button.MinWidth = 68; button.FontWeight = FontWeights.Bold;
                button.Background = selected ? Accent : Panel;
                button.Foreground = selected ? Brushes.White : Primary;
                button.BorderBrush = selected ? Accent : Line;
                button.BorderThickness = new Thickness(1);
                counts.Children.Add(button);
            }
            DockPanel.SetDock(counts, Dock.Right); selectorRow.Children.Add(counts);
            var selectors = new WrapPanel();
            for (var index = 0; index < _compareModelIds.Count; index++)
            {
                var slot = index;
                var model = _shipCatalog.FirstOrDefault(s => s.Id == _compareModelIds[slot]);
                var details = new StackPanel();
                details.Children.Add(Text($"对比舰船 {slot + 1}", 11, Muted, true));
                var maker = Text(model?.NameEnglish.Split(' ').FirstOrDefault() ?? "选择型号", 16, Accent, true);
                maker.FontStyle = FontStyles.Italic; maker.Margin = new Thickness(0, 7, 0, 1); details.Children.Add(maker);
                var name = Text(model?.NameChinese ?? "请选择舰船型号", 21, Primary, true); name.TextWrapping = TextWrapping.Wrap; details.Children.Add(name);
                var english = Text(model?.NameEnglish ?? "", 11, Secondary); english.Opacity = .72; english.Margin = new Thickness(0, 2, 0, 9); details.Children.Add(english);
                Button? choose = null;
                choose = Action(model is null ? "选择舰船型号" : "更换舰船型号", () => ShowShipCatalogPicker(origin: choose, onSelected: chosen =>
                {
                    if (slot >= _compareModelIds.Count) return;
                    _compareModelIds[slot] = chosen.Id;
                    Render();
                }));
                choose.HorizontalAlignment = HorizontalAlignment.Left; choose.Margin = new Thickness(0, 0, 0, 2);
                var heading = new Grid(); heading.ColumnDefinitions.Add(new ColumnDefinition()); heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(details, 0); heading.Children.Add(details);
                var logo = BrandLogo(model?.Manufacturer, "color", 48, 48, .96);
                if (logo is not null) { logo.Margin = new Thickness(4, 2, 0, 0); Grid.SetColumn(logo, 1); heading.Children.Add(logo); }
                var card = Card(heading, new Thickness(0, 0, 10, 10), elevated: false);
                card.Width = 230; card.MinHeight = 136; card.Padding = new Thickness(14, 12, 14, 10);
                var slotPanel = new StackPanel { Width = 230 };
                slotPanel.Children.Add(card); slotPanel.Children.Add(choose);
                selectors.Children.Add(slotPanel);
            }
            selectorRow.Children.Add(selectors); body.Children.Add(selectorRow);
            var selectedModels = _compareModelIds.Select(id => _shipCatalog.FirstOrDefault(s => s.Id == id)).Where(s => s is not null).Cast<ShipCatalogEntry>().ToArray();
            if (selectedModels.Length >= 2)
            {
                var table = new Grid();
                table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(155) });
                foreach (var _ in selectedModels) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(245) });
                var rows = new (string Label, Func<ShipCatalogEntry, string> Value)[]
                {
                    ("中文名称", s => Empty(s.NameChinese)),
                    ("English Name", s => s.NameEnglish),
                    ("制造商", s => Empty(s.Manufacturer)),
                    ("舰船定位", s => Empty(s.Role)),
                    ("舰船尺寸", s => Empty(s.Size)),
                    ("长 × 宽 × 高", s => Empty(s.Dimensions))
                };
                for (var row = 0; row < rows.Length; row++)
                {
                    table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    AddCell(table, rows[row].Label, 0, row, true);
                    var values = selectedModels.Select(rows[row].Value).ToArray();
                    var differs = values.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
                    for (var col = 0; col < values.Length; col++) AddCell(table, values[col], col + 1, row, false, differs, rows[row].Label == "制造商");
                }
                var tableScroll = new ScrollViewer
                {
                    Content = Card(table), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false,
                    HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent
                };
                tableScroll.PreviewMouseWheel += (_, e) =>
                {
                    if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || tableScroll.ScrollableWidth <= 0) return;
                    tableScroll.ScrollToHorizontalOffset(tableScroll.HorizontalOffset - e.Delta);
                    e.Handled = true;
                };
                body.Children.Add(tableScroll);
            }
        }
            page.Children.Add(pageScroll); return page;
    }
    private static string Empty(string? value) => string.IsNullOrWhiteSpace(value) ? "暂无数据" : value;
    private void ResizeCompareSelection(int count)
    {
        _compareCount = count;
        while (_compareModelIds.Count > count) _compareModelIds.RemoveAt(_compareModelIds.Count - 1);
        foreach (var ship in _shipCatalog.Where(s => !_compareModelIds.Contains(s.Id)).Take(count - _compareModelIds.Count)) _compareModelIds.Add(ship.Id);
    }
    private void AddCell(Grid grid, string value, int col, int row, bool heading = false, bool differs = false, bool manufacturer = false) { var diffColor = ThemeColor("#203144", "#F6E7EE", "#E6F0F2", "#E5E6E8", "#292A2D"); var text = Text(value, 12, heading ? Accent : differs ? Accent : Primary, heading || differs); if (manufacturer) text.FontStyle = FontStyles.Italic; var cell = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(10), Background = differs ? Brush(diffColor) : Brushes.Transparent, Child = text }; Grid.SetColumn(cell, col); Grid.SetRow(cell, row); grid.Children.Add(cell); }
    private UIElement Showcase()
    {
        if (_showStarHubMinesweeper)
            return CreateMinesweeperPage(() => { _showStarHubMinesweeper = false; Render(); });
        if (_showStarHubDinoJump)
            return CreateDinoJumpPage(() => { _showStarHubDinoJump = false; Render(); });

        var page = new DockPanel();
        var header = PageHeader("星枢", "小游戏与实用趣味功能，在这里汇集。");
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header);
        var body = new StackPanel { Margin = new Thickness(24, 12, 24, 24) };
        body.Children.Add(Card(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Text("✦", 24, Accent, true),
                new StackPanel
                {
                    Margin = new Thickness(14, 0, 24, 0),
                    Children = { Text("扫雷", 18, Primary, true), Text("经典扫雷 · 教学推算 · 任务挑战", 12, Secondary), Text("后续更新中，未完待续……", 10, Muted) }
                },
                Action("进入游戏", () => { _showStarHubMinesweeper = true; Render(); })
            }
        }));
        body.Children.Add(Card(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Text("✧", 24, Accent, true),
                new StackPanel
                {
                    Margin = new Thickness(14, 0, 24, 0),
                    Children = { Text("小恐龙跳一跳", 18, Primary, true), Text("轻触或按空格跃过障碍，挑战更远距离", 12, Secondary), Text("V0.1 · 单人离线 · 保存最佳纪录", 10, Muted) }
                },
                Action("开始游戏", () => { _showStarHubDinoJump = true; Render(); })
            }
        }));
        page.Children.Add(body);
        return page;
    }
    private async Task SaveSafelyAsync()
    {
        try { await _vm.SaveAsync(); _locations.SynchronizeShips(); await _locations.SaveAsync(); }
        catch (Exception ex)
        {
            if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                MessageBox.Show(this, "本地数据未能保存。请检查磁盘空间和文件权限。\n\n" + ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private const int SwRestore = 9;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTop = IntPtr.Zero;
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr window);
}










