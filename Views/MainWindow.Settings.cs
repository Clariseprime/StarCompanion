using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using StarCitizenFleetManager.Services;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private static readonly string CurrentVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "未知";
    private static readonly string[] CurrentReleaseHighlights =
    [
        "累计包含完整4.3.0更新：扫雷本机统计与成就、小恐龙跳一跳动画与音效、通知可靠性及授权门禁加固。",
        "4.4修复比较区滚动、小恐龙下蹲显示与S键下蹲、飞鸟碰撞和小游戏按钮样式。",
        "支持从4.2.0完整安装版或既有4.3差异更新版升级。"
    ];
    private static readonly string CurrentReleaseSummary = string.Join(" ", CurrentReleaseHighlights);
    private DispatcherTimer? _authorizationSettingsRefreshTimer;
    private TextBlock? _authorizationCdkValue;
    private Button? _authorizationCdkVisibilityButton;
    private TextBlock? _authorizationStateValue;
    private TextBlock? _authorizationStateDetail;
    private TextBlock? _authorizationNetworkValue;
    private TextBlock? _authorizationLastCheckValue;
    private TextBlock? _authorizationExpiryValue;
    private TextBlock? _authorizationOfflineValue;
    private Button? _authorizationRefreshButton;
    private bool _showAuthorizationCdk;
    private bool _authorizationCheckInProgress;

    private void ToggleSettingsOverlay()
    {
        if (_navigationInProgress)
        {
            _openSettingsAfterNavigation = !_openSettingsAfterNavigation;
            return;
        }
        if (_settingsTransitioning) return;
        if (_settingsOverlayOpen)
        {
            if (_settingsOverlayLayer is null || _settingsReveal is null) return;
            _settingsTransitioning = true;
            _settingsOverlayLayer.Background = Brushes.Transparent;
            var transform = (ScaleTransform)_settingsReveal.RenderTransform;
            var close = new DoubleAnimation(transform.ScaleX, .001, TimeSpan.FromMilliseconds(500))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            close.Completed += (_, _) =>
            {
                if (_settingsOverlayLayer is not null) Root.Children.Remove(_settingsOverlayLayer);
                _settingsOverlayLayer = null;
                _settingsReveal = null;
                _settingsOverlayContent = null;
                _settingsOverlayLayout = null;
                _settingsBackLabel = null;
                _settingsBackIcon = null;
                _settingsChromeIcons.Clear();
                _overlayClockText = null;
                _overlayDateText = null;
                _settingsOverlayOpen = false;
                StopAuthorizationSettingsRefresh();
                RefreshCompanionAnimation();
                Background = Bg;
                _settingsTransitioning = false;
                SetModuleBarVisibility(_page != "首页");
            };
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, close);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(transform.ScaleY, .001, TimeSpan.FromMilliseconds(500))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });
            if (_settingsOverlayContent is not null)
                _settingsOverlayContent.BeginAnimation(OpacityProperty, new DoubleAnimation(_settingsOverlayContent.Opacity, 0, TimeSpan.FromMilliseconds(300)));
            return;
        }

        _settingsTransitioning = true;
        _settingsOverlayOpen = true;
        StopCompanionAnimation();
        Background = SettingsBackdropBrush();
        SetModuleBarVisibility(false);
        var overlay = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        // Canvas does not let the oversized reveal circle affect the overlay's measured size.
        var revealCanvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        _settingsReveal = new Ellipse
        {
            Width = 1,
            Height = 1,
            Fill = SettingsBackdropBrush(),
            Opacity = 1,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new ScaleTransform(.001, .001),
            IsHitTestVisible = false
        };
        var reveal = _settingsReveal;
        overlay.SizeChanged += (_, e) =>
        {
            var origin = ClockCenter(_settingsButton) ?? new Point(e.NewSize.Width - 250, 42);
            var farX = Math.Max(origin.X, e.NewSize.Width - origin.X);
            var farY = Math.Max(origin.Y, e.NewSize.Height - origin.Y);
            var radius = Math.Sqrt(farX * farX + farY * farY) + 8;
            reveal.Width = reveal.Height = radius * 2;
            Canvas.SetLeft(reveal, origin.X - radius);
            Canvas.SetTop(reveal, origin.Y - radius);
        };
        revealCanvas.Children.Add(reveal);
        overlay.Children.Add(revealCanvas);

        var layout = new Grid();
        _settingsOverlayLayout = layout;
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(62) });
        layout.RowDefinitions.Add(new RowDefinition());
        var top = new Grid { Margin = new Thickness(16, 6, 16, 2) };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var backBorder = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 0, 14, 0),
            Height = 42,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        var backContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Height = 30 };
        var backIcon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 14,3 L 6,9 L 14,15 M 6,9 L 19,9"),
            Stroke = Primary,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 20,
            Height = 20,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        _settingsBackIcon = backIcon;
        backContent.Children.Add(backIcon);
        var backLabel = Text("返回", 16, Primary, true);
        _settingsBackLabel = backLabel;
        backLabel.VerticalAlignment = VerticalAlignment.Center;
        backLabel.Margin = new Thickness(0, 0, 0, 1);
        backContent.Children.Add(backLabel);
        backBorder.Child = backContent;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(backBorder, true);
        backBorder.MouseEnter += (_, _) =>
        {
            backBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(125, Accent.Color.R, Accent.Color.G, Accent.Color.B));
            backBorder.Background = new SolidColorBrush(Color.FromArgb(26, Accent.Color.R, Accent.Color.G, Accent.Color.B));
        };
        backBorder.MouseLeave += (_, _) => { backBorder.BorderBrush = Brushes.Transparent; backBorder.Background = Brushes.Transparent; };
        backBorder.MouseLeftButtonUp += (_, e) => { e.Handled = true; ToggleSettingsOverlay(); };
        top.Children.Add(backBorder);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var clock = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Right };
        _overlayClockText = Text(DateTime.Now.ToString("HH:mm:ss"), 16, Primary, true); _overlayClockText.HorizontalAlignment = HorizontalAlignment.Right; clock.Children.Add(_overlayClockText);
        _overlayDateText = Text(DateTime.Now.ToString("yyyy年M月d日"), 9, Secondary); _overlayDateText.HorizontalAlignment = HorizontalAlignment.Right; clock.Children.Add(_overlayDateText);
        controls.Children.Add(clock);
        var gearIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 6,1 L 8,1 L 8.5,3 A 4,4 0 0 1 10,4 L 12,3.3 L 13,5 L 11.5,6.5 L 11.5,8.5 L 13,10 L 12,11.7 L 10,11 A 4,4 0 0 1 8.5,12 L 8,14 L 6,14 L 5.5,12 A 4,4 0 0 1 4,11 L 2,11.7 L 1,10 L 2.5,8.5 L 2.5,6.5 L 1,5 L 2,3.3 L 4,4 A 4,4 0 0 1 5.5,3 Z M 7,5.2 A 2,2 0 1 0 7,9.2 A 2,2 0 1 0 7,5.2"), Stroke = Primary, StrokeThickness = 1.05, Width = 15, Height = 15, Stretch = Stretch.Uniform };
        controls.Children.Add(ChromeButton(gearIcon, ToggleSettingsOverlay));
        var minimizeIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 1,6 L 11,6"), Stroke = Primary, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 12, Height = 12, Stretch = Stretch.Uniform };
        var maximizeIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2,2 L 10,2 L 10,10 L 2,10 Z"), Stroke = Primary, StrokeThickness = 1.35, StrokeLineJoin = PenLineJoin.Round, Width = 12, Height = 12, Stretch = Stretch.Uniform };
        var closeIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2,2 L 10,10 M 10,2 L 2,10"), Stroke = Primary, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 12, Height = 12, Stretch = Stretch.Uniform };
        _settingsChromeIcons.Clear();
        _settingsChromeIcons.AddRange([gearIcon, minimizeIcon, maximizeIcon, closeIcon]);
        controls.Children.Add(new Border { Width = 24, IsHitTestVisible = false });
        controls.Children.Add(ChromeButton(minimizeIcon, () => WindowState = WindowState.Minimized, 34, 30, 2));
        controls.Children.Add(ChromeButton(maximizeIcon, () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, 34, 30, 2));
        var closeButton = ChromeButton(closeIcon, Close, 34, 30, 2);
        closeButton.MouseEnter += (_, _) => { closeButton.Background = Brush("#B84646"); closeIcon.Stroke = Brushes.White; };
        closeButton.MouseLeave += (_, _) => { closeButton.Background = Brushes.Transparent; closeIcon.Stroke = Primary; };
        controls.Children.Add(closeButton);
        Grid.SetColumn(controls, 1); top.Children.Add(controls);
        layout.Children.Add(top);

        var settingsContent = (FrameworkElement)Settings();
        settingsContent.Margin = new Thickness(38, 2, 38, 28);
        Grid.SetRow(settingsContent, 1); layout.Children.Add(settingsContent);
        _settingsOverlayContent = layout;
        layout.Opacity = 0;
        overlay.Children.Add(layout);
        _settingsOverlayLayer = new Border { Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Child = overlay, ClipToBounds = true };
        Root.Children.Add(_settingsOverlayLayer);
        var expand = new DoubleAnimation(.001, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        expand.Completed += (_, _) =>
        {
            _settingsTransitioning = false;
            // An opaque surface covers every edge, including after a resize or DPI change.
            if (_settingsOverlayLayer is not null) _settingsOverlayLayer.Background = SettingsBackdropBrush();
        };
        var transformOpen = (ScaleTransform)_settingsReveal.RenderTransform;
        transformOpen.BeginAnimation(ScaleTransform.ScaleXProperty, expand);
        transformOpen.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.001, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        layout.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { BeginTime = TimeSpan.FromMilliseconds(140) });
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_settingsOverlayOpen) StartAuthorizationSettingsRefresh();
        }));
    }
    private void RefreshSettingsOverlayTheme()
    {
        if (_settingsOverlayLayout is not { } layout) return;
        var existing = layout.Children.OfType<FrameworkElement>().FirstOrDefault(element => Grid.GetRow(element) == 1);
        if (existing is null) return;
        var margin = existing.Margin;
        layout.Children.Remove(existing);
        var refreshed = (FrameworkElement)Settings();
        refreshed.Margin = margin;
        Grid.SetRow(refreshed, 1);
        layout.Children.Add(refreshed);
        UpdateAuthorizationSettings();

        if (_settingsBackLabel is not null) _settingsBackLabel.Foreground = Primary;
        if (_settingsBackIcon is not null) _settingsBackIcon.Stroke = Primary;
        if (_overlayClockText is not null) _overlayClockText.Foreground = Primary;
        if (_overlayDateText is not null) _overlayDateText.Foreground = Secondary;
        foreach (var icon in _settingsChromeIcons) icon.Stroke = Primary;
    }
    private SolidColorBrush SettingsBackdropBrush()
    {
        var accentShare = _style == "BlackRed" ? .06 : _style is "FogPine" or "GlacierCyan" or "Amethyst" ? .14 : .28;
        var baseShare = 1 - accentShare;
        var mix = Color.FromRgb((byte)(Bg.Color.R * baseShare + Accent.Color.R * accentShare), (byte)(Bg.Color.G * baseShare + Accent.Color.G * accentShare), (byte)(Bg.Color.B * baseShare + Accent.Color.B * accentShare));
        return new SolidColorBrush(mix);
    }
    private UIElement Settings()
    {
        var page = new DockPanel(); var header = PageHeader("设置", $"当前版本 {CurrentVersion} · 更新日志自 2.0 起维护"); DockPanel.SetDock(header, Dock.Top); page.Children.Add(header); var list = new StackPanel();
        list.Children.Add(Card(BuildStyleSwitcher()));
        list.Children.Add(Card(DataFolderSection(), new Thickness(0, 12, 0, 12)));
        list.Children.Add(Card(DataProtectionSection(), new Thickness(0, 0, 0, 12)));
        list.Children.Add(Card(AuthorizationSettings(), new Thickness(0, 0, 0, 12)));
        list.Children.Add(Card(CloseChoiceSettings(), new Thickness(0, 0, 0, 12)));
        list.Children.Add(Card(NotificationInboxSettings(), new Thickness(0, 0, 0, 12)));
        var clockOptions = new StackPanel();
        clockOptions.Children.Add(Text("钟面指针", 15, Primary, true));
        clockOptions.Children.Add(Text("独立控制首页表盘上的各个指针。", 11, Secondary));
        var hands = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        CheckBox HandOption(string label, string key, bool enabled)
        {
            var option = new CheckBox { Content = label, IsChecked = enabled, Foreground = Primary, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
            option.Checked += (_, _) => SetClockHandVisible(key, true);
            option.Unchecked += (_, _) => SetClockHandVisible(key, false);
            return option;
        }
        hands.Children.Add(HandOption("时针", "hour", _showHourHand));
        hands.Children.Add(HandOption("分针", "minute", _showMinuteHand));
        hands.Children.Add(HandOption("秒针", "second", _showSecondHand));
        clockOptions.Children.Add(hands);
        list.Children.Add(Card(clockOptions, new Thickness(0, 0, 0, 12)));
        list.Children.Add(Card(SavedImagesSection(), new Thickness(0, 0, 0, 12)));
        list.Children.Add(Card(ReleaseNotes(), new Thickness(0, 0, 0, 12)));
        list.Children.Add(Card(Row("关于", "星伴 · STAR CITIZEN COMPANION", Text($"版本 {CurrentVersion}", 12, Accent)))); page.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); return page;
    }

    private UIElement AuthorizationSettings()
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("授权信息", 15, Primary, true));
        panel.Children.Add(Text("此处显示当前设备的激活与离线授权状态。", 11, Secondary));

        Grid Row(string label, UIElement value, UIElement? action = null)
        {
            var row = new Grid { Margin = new Thickness(0, 11, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            if (action is not null) row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Text(label, 12, Secondary, true));
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            if (action is not null) { Grid.SetColumn(action, 2); row.Children.Add(action); }
            return row;
        }

        _authorizationCdkValue = Text("•••••-•••••-•••••-•••••", 12, Primary, true);
        _authorizationCdkValue.TextWrapping = TextWrapping.NoWrap;
        _authorizationCdkVisibilityButton = Action("显示", () =>
        {
            _showAuthorizationCdk = !_showAuthorizationCdk;
            UpdateAuthorizationSettings();
        });
        _authorizationCdkVisibilityButton.Margin = new Thickness(8, 0, 0, 0);
        panel.Children.Add(Row("当前激活的 CDK", _authorizationCdkValue, _authorizationCdkVisibilityButton));

        var stateContent = new StackPanel();
        _authorizationStateValue = Text("检查中…", 12, Accent, true);
        _authorizationStateDetail = Text("", 11, Secondary);
        _authorizationStateDetail.Margin = new Thickness(0, 3, 0, 0);
        stateContent.Children.Add(_authorizationStateValue);
        stateContent.Children.Add(_authorizationStateDetail);
        panel.Children.Add(Row("激活状态", stateContent));

        var networkContent = new StackPanel();
        _authorizationNetworkValue = Text("检查中…", 12, Primary, true);
        _authorizationLastCheckValue = Text("最近成功联网校验：暂无记录", 11, Secondary);
        _authorizationLastCheckValue.Margin = new Thickness(0, 3, 0, 0);
        networkContent.Children.Add(_authorizationNetworkValue);
        networkContent.Children.Add(_authorizationLastCheckValue);
        panel.Children.Add(Row("当前网络", networkContent));

        _authorizationExpiryValue = Text("读取中…", 12, Primary);
        panel.Children.Add(Row("授权到期时间", _authorizationExpiryValue));

        _authorizationOfflineValue = Text("读取中…", 11, Secondary);
        panel.Children.Add(Row("离线缓存", _authorizationOfflineValue));

        _authorizationRefreshButton = new Button
        {
            Content = "立即检测并刷新",
            Style = (Style)FindResource("FlatButtonStyle"),
            Padding = new Thickness(13, 8, 13, 8),
            Margin = new Thickness(0, 0, 8, 0),
            Background = Panel,
            Foreground = Accent,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            IsEnabled = true
        };
        _authorizationRefreshButton.Click += async (_, _) => await RefreshAuthorizationAsync();
        AddButtonMotion(_authorizationRefreshButton);
        var refreshHint = Text("联网成功后从本次校验重新计算 7 天离线时限。", 11, Secondary);
        refreshHint.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(Row("授权校验", refreshHint, _authorizationRefreshButton));
        return panel;
    }

    private async Task RefreshAuthorizationAsync()
    {
        if (_authorizationCheckInProgress) return;
        var authorization = _authorizationService;
        var licenseKey = _authorizedLicenseKey;
        if (authorization is null || string.IsNullOrWhiteSpace(licenseKey))
        {
            UpdateAuthorizationSettings();
            return;
        }

        _authorizationCheckInProgress = true;
        if (_authorizationRefreshButton is { } button)
        {
            button.IsEnabled = false;
            button.Content = "正在检测…";
        }
        AuthorizationRefreshStarted?.Invoke();
        try
        {
            var result = await authorization.RevalidateAsync(licenseKey);
            if (result.IsAuthorized)
            {
                AuthorizationRefreshSucceeded?.Invoke();
                UpdateAuthorizationSettings();
                if (_authorizationStateDetail is not null) _authorizationStateDetail.Text = result.Message;
                return;
            }

            UpdateAuthorizationSettings();
            if (_authorizationStateValue is not null)
            {
                _authorizationStateValue.Text = "授权异常";
                _authorizationStateValue.Foreground = Brush(ThemeColor("#B74747", "#B74747", "#B74747", "#FF777B", "#B74747"));
            }
            if (_authorizationStateDetail is not null) _authorizationStateDetail.Text = result.Message;
            AuthorizationInvalidated?.Invoke(result.Message);
        }
        catch
        {
            if (_authorizationStateDetail is not null)
                _authorizationStateDetail.Text = "校验未能完成，请检查网络后重试。";
            AuthorizationRefreshSucceeded?.Invoke();
        }
        finally
        {
            _authorizationCheckInProgress = false;
            if (_authorizationRefreshButton is { } currentButton)
            {
                currentButton.IsEnabled = true;
                currentButton.Content = "立即检测并刷新";
            }
        }
    }

    private void StartAuthorizationSettingsRefresh()
    {
        if (_authorizationSettingsRefreshTimer is null)
        {
            _authorizationSettingsRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(15)
            };
            _authorizationSettingsRefreshTimer.Tick += (_, _) => UpdateAuthorizationSettings();
        }
        if (!_authorizationSettingsRefreshTimer.IsEnabled) _authorizationSettingsRefreshTimer.Start();
        UpdateAuthorizationSettings();
    }

    private void StopAuthorizationSettingsRefresh() => _authorizationSettingsRefreshTimer?.Stop();

    private void UpdateAuthorizationSettings()
    {
        if (_authorizationCdkValue is null) return;
#if DEBUG && STARCOMPANION_DEV
        if (_developmentAuthorizationSimulation)
        {
            if (_authorizationRefreshButton is not null) _authorizationRefreshButton.Visibility = Visibility.Collapsed;
            _authorizationCdkValue.Text = "本地模拟（非真实 CDK）";
            if (_authorizationCdkVisibilityButton is not null) _authorizationCdkVisibilityButton.Visibility = Visibility.Collapsed;
            _authorizationStateValue!.Text = "开发版模拟激活";
            _authorizationStateValue.Foreground = Accent;
            _authorizationStateDetail!.Text = "本次进入未验证或保存真实授权。";
            var developmentNetworkAvailable = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
            _authorizationNetworkValue!.Text = developmentNetworkAvailable ? "已连接" : "未连接";
            _authorizationNetworkValue.Foreground = developmentNetworkAvailable ? Brush(ThemeColor("#2BA77A", "#278D68", "#258765", "#35C98A", "#55A78B")) : Secondary;
            _authorizationLastCheckValue!.Text = "开发版模拟模式不执行联网校验";
            _authorizationExpiryValue!.Text = "仅本地模拟，无平台到期时间";
            _authorizationOfflineValue!.Text = "不读取或写入真实授权缓存。";
            return;
        }
#endif
        var details = _authorizationService?.GetAuthorizationDetails(_authorizedLicenseKey);
        if (_authorizationRefreshButton is not null)
            _authorizationRefreshButton.Visibility = details is null ? Visibility.Collapsed : Visibility.Visible;
        var cdk = details?.LicenseKey ?? _authorizedLicenseKey;
        _authorizationCdkValue.Text = string.IsNullOrWhiteSpace(cdk)
            ? "未激活"
            : _showAuthorizationCdk ? cdk : "•••••-•••••-•••••-•••••";
        if (_authorizationCdkVisibilityButton is not null)
            _authorizationCdkVisibilityButton.Content = _showAuthorizationCdk ? "隐藏" : "显示";

        if (details is null)
        {
            _authorizationStateValue!.Text = "未激活";
            _authorizationStateValue.Foreground = Secondary;
            _authorizationStateDetail!.Text = "当前为本地开发模式，授权服务未注入。";
            _authorizationNetworkValue!.Text = "网络" + (System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable() ? "已连接" : "未连接");
            _authorizationLastCheckValue!.Text = "最近成功联网校验：暂无记录";
            _authorizationExpiryValue!.Text = "暂无授权信息";
            _authorizationOfflineValue!.Text = "没有可用的授权缓存。";
            return;
        }

        var isAuthorized = details.State == AuthorizationState.Authorized;
        var needsActivation = details.State is AuthorizationState.NeedsActivation or AuthorizationState.MissingAccessToken;
        _authorizationStateValue!.Text = isAuthorized ? "已激活" : needsActivation ? "未激活" : "授权异常";
        _authorizationStateValue.Foreground = isAuthorized
            ? Brush(ThemeColor("#2BA77A", "#278D68", "#258765", "#35C98A", "#55A78B"))
            : needsActivation ? Secondary : Brush(ThemeColor("#B74747", "#B74747", "#B74747", "#FF777B", "#B74747"));
        _authorizationStateDetail!.Text = details.Message;
        var networkAvailable = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
        _authorizationNetworkValue!.Text = networkAvailable ? "已连接" : "未连接";
        _authorizationNetworkValue.Foreground = networkAvailable
            ? Brush(ThemeColor("#2BA77A", "#278D68", "#258765", "#35C98A", "#55A78B"))
            : Brush(ThemeColor("#B74747", "#B74747", "#B74747", "#FF777B", "#B74747"));
        _authorizationLastCheckValue!.Text = details.LastSuccessfulOnlineCheckUtc is { } checkedAt
            ? $"最近成功联网校验：{DateTime.SpecifyKind(checkedAt, DateTimeKind.Utc).ToLocalTime():yyyy年M月d日 HH:mm}"
            : "最近成功联网校验：暂无记录";
        _authorizationExpiryValue!.Text = details.ExpiresAt is { } expiry
            ? expiry.ToString("yyyy年M月d日")
            : isAuthorized ? "永久" : "暂无授权信息";

        if (!isAuthorized)
        {
            _authorizationOfflineValue!.Text = "当前没有有效的离线授权缓存。";
        }
        else if (details.OfflineRemaining is not { } remaining || remaining <= TimeSpan.Zero)
        {
            _authorizationOfflineValue!.Text = "离线缓存已到期，需要联网校验。";
        }
        else
        {
            var remainingText = remaining.TotalDays >= 1
                ? $"{(int)remaining.TotalDays} 天 {remaining.Hours} 小时"
                : $"{Math.Max(0, (int)remaining.TotalHours)} 小时 {remaining.Minutes} 分钟";
            _authorizationOfflineValue!.Text = networkAvailable
                ? $"签名缓存有效；当前可离线使用 {remainingText}。"
                : $"离线中 · 正在使用本机签名缓存，剩余可离线时间 {remainingText}。";
        }
    }
    private UIElement DataFolderSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("数据文件夹", 15, Primary, true));
        panel.Children.Add(Text("舰队、图片、偏好和日志保存在独立用户目录，并由星伴自动加密。转移时请选择空文件夹；原目录会保留。", 11, Secondary));
        var row = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var path = Text(_userDataDirectory, 11, Muted);
        path.TextTrimming = TextTrimming.CharacterEllipsis;
        path.VerticalAlignment = VerticalAlignment.Center;
        path.ToolTip = _userDataDirectory;
        row.Children.Add(path);
        var openFolder = Action("打开文件夹", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = _userDataDirectory,
            UseShellExecute = true
        }));
        openFolder.ToolTip = "在文件资源管理器中打开当前数据文件夹";
        Grid.SetColumn(openFolder, 1);
        row.Children.Add(openFolder);
        var choose = Action("更改并转移", () => TransferDataFolder());
        Grid.SetColumn(choose, 2);
        row.Children.Add(choose);
        panel.Children.Add(row);
        return panel;
    }

    private UIElement DataProtectionSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("数据加密与备份", 15, Primary, true));
        panel.Children.Add(Text("本机数据使用 AES-GCM 加密，密钥由当前 Windows 账户保护。换机或重装 Windows 前，请创建加密备份并记住备份密码；备份密码不会上传或写入日志。", 11, Secondary));
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var export = Action("创建加密备份", async () => await ExportEncryptedUserDataAsync());
        var restore = Action("恢复加密备份", async () => await RestoreEncryptedUserDataAsync());
        actions.Children.Add(export); actions.Children.Add(restore);
        panel.Children.Add(actions);
        return panel;
    }

    private async Task ExportEncryptedUserDataAsync()
    {
        var dialog = new SaveFileDialog { Title = "保存星伴加密备份", Filter = "星伴加密备份 (*.scbackup)|*.scbackup", DefaultExt = ".scbackup", AddExtension = true, FileName = $"星伴数据备份_{DateTime.Now:yyyyMMdd}.scbackup" };
        if (dialog.ShowDialog(this) != true) return;
        if (!PromptDataBackupPassphrase("创建加密备份", confirm: true, out var password)) return;
        try
        {
            await Task.Run(() => UserDataBackup.Export(_userDataDirectory, dialog.FileName, password));
            MessageBox.Show(this, "加密备份已创建。请妥善保存备份文件和密码；没有密码无法恢复其中的数据。", "备份完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, "备份未完成；当前数据没有被改动。\n\n" + ex.Message, "创建备份失败", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { password = string.Empty; }
    }

    private async Task RestoreEncryptedUserDataAsync()
    {
        var dialog = new OpenFileDialog { Title = "选择星伴加密备份", Filter = "星伴加密备份 (*.scbackup)|*.scbackup", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, "恢复会把备份内容放入新的数据目录，并切换星伴使用该目录。当前数据和授权设备信息均会保留；应用随后重启。继续吗？", "恢复数据", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!PromptDataBackupPassphrase("恢复加密备份", confirm: false, out var password)) return;
        var target = UserDataLocation.CreateRestoreDirectory();
        try
        {
            await Task.Run(() => UserDataBackup.RestoreToNewDirectory(dialog.FileName, target, password));
            UserDataLocation.ActivateRestoredDirectory(target);
            RestartAfterDataChange();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "备份未能恢复。原数据未被覆盖；如已生成部分恢复目录，该目录会保留供诊断。\n\n" + ex.Message, "恢复失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { password = string.Empty; }
    }

    private bool PromptDataBackupPassphrase(string title, bool confirm, out string password)
    {
        password = string.Empty;
        var resultPassword = string.Empty;
        var dialog = new Window
        {
            Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 430, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow, Background = Bg, Foreground = Primary,
            ShowInTaskbar = false
        };
        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(Text(confirm ? "设置备份密码（至少 12 个字符）" : "输入创建备份时设置的密码", 14, Primary, true));
        content.Children.Add(Text("密码仅用于本地加密/解密备份。忘记密码后无法恢复备份。", 11, Secondary));
        var first = new PasswordBox { Margin = new Thickness(0, 12, 0, 8), Padding = new Thickness(10), FontSize = 13, Background = Panel, Foreground = Primary, BorderBrush = Line };
        content.Children.Add(first);
        PasswordBox? second = null;
        if (confirm)
        {
            second = new PasswordBox { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(10), FontSize = 13, Background = Panel, Foreground = Primary, BorderBrush = Line };
            second.ToolTip = "再次输入备份密码";
            content.Children.Add(second);
        }
        var status = Text("", 11, Accent);
        content.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var cancel = Action("取消", () => dialog.DialogResult = false);
        var submit = Action(confirm ? "创建" : "继续", () =>
        {
            if (first.Password.Length < 12) { status.Text = "密码至少需要 12 个字符。"; return; }
            if (second is not null && first.Password != second.Password) { status.Text = "两次输入的密码不一致。"; return; }
            resultPassword = first.Password;
            first.Clear(); second?.Clear();
            dialog.DialogResult = true;
        });
        buttons.Children.Add(cancel); buttons.Children.Add(submit); content.Children.Add(buttons);
        dialog.Content = content;
        first.Focus();
        if (dialog.ShowDialog() == true) { password = resultPassword; return true; }
        return false;
    }

    private void RestartAfterDataChange()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) throw new InvalidOperationException("无法确定程序路径，请手动重新启动星伴。");
        var startInfo = new System.Diagnostics.ProcessStartInfo(exePath) { UseShellExecute = true };
        startInfo.ArgumentList.Add($"--wait-for-process={Environment.ProcessId}");
        System.Diagnostics.Process.Start(startInfo);
        _restartingForDataTransfer = true;
        _allowClose = true;
        _trayIcon?.Dispose();
        Application.Current.Shutdown();
    }
    private void TransferDataFolder()
    {
        var picker = new OpenFolderDialog { Title = "选择新的数据文件夹（目标必须为空）", Multiselect = false, ValidateNames = true };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            UserDataLocation.Transfer(_userDataDirectory, picker.FolderName);
            RestartAfterDataChange();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法转移数据文件夹。当前数据仍保留在原位置。\n\n" + ex.Message, "转移失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private UIElement SavedImagesSection()
    {
        var section = new StackPanel();
        section.Children.Add(Text("已保存图片", 15, Primary, true));
        FileInfo[] images;
        try
        {
            Directory.CreateDirectory(_vm.ImagesPath);
            var supported = new HashSet<string>([".png", ".jpg", ".jpeg", ".bmp", ".webp"], StringComparer.OrdinalIgnoreCase);
            images = Directory.EnumerateFiles(_vm.ImagesPath)
                .Where(path => supported.Contains(Path.GetExtension(path)))
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.CreationTime)
                .ToArray();
        }
        catch { images = []; }
        var totalBytes = images.Sum(file => file.Exists ? file.Length : 0);
        section.Children.Add(Text($"{images.Length} 张图片  ·  总大小 {FormatFileSize(totalBytes)}", 11, Secondary));
        if (images.Length == 0)
        {
            section.Children.Add(Text("添加舰船图片后，会显示在这里。", 11, Muted));
            return section;
        }
        var gallery = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var file in images)
        {
            var tile = new StackPanel { Width = 176, Margin = new Thickness(0, 0, 10, 10) };
            var bitmap = LoadImage(file.FullName, 320, 200);
            if (bitmap is not null)
                tile.Children.Add(new Border { Height = 104, CornerRadius = new CornerRadius(9), ClipToBounds = true, Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill } });
            else
                tile.Children.Add(new Border { Height = 104, CornerRadius = new CornerRadius(9), Background = Panel, Child = Text("图片无法读取", 10, Muted) });
            var addedDate = Text($"加入于 {file.CreationTime:yyyy年M月d日}", 10, Secondary);
            addedDate.Margin = new Thickness(0, 5, 0, 0);
            tile.Children.Add(addedDate);
            tile.Children.Add(Text(FormatFileSize(file.Length), 10, Muted));
            gallery.Children.Add(tile);
        }
        section.Children.Add(gallery);
        return section;
    }
    private static string FormatFileSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = Math.Max(0, bytes);
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.#} {units[unit]}";
    }
    private UIElement ReleaseNotes()
    {
        var notes = new StackPanel();
        notes.Children.Add(Text("更新日志 / Release Notes", 16, Primary, true));
        var entries = new StackPanel();
        entries.Children.Add(ReleaseEntry($"{CurrentVersion} · 当前版本", CurrentReleaseSummary));
        entries.Children.Add(ReleaseEntry("4.3.0", "小恐龙跳一跳修复整页焦点框并提示双击重开；扫雷新增本机胜负统计、各难度最快纪录和10项成就。设置页减少重复授权读取；通知批量提醒合并保存，不同舰船的同文案通知独立保留，重复通知重新标为未读。更新包加入打包前、解包后校验及已是最新版本提示。"));
        entries.Children.Add(ReleaseEntry("4.2", "页面切换修复短暂闪屏；设置新增立即检测授权并刷新 7 天离线倒计时，平台明确拒绝时立即结束授权会话。"));
        entries.Children.Add(ReleaseEntry("4.1", "舰队卡片的更新状态、驾驶和飞行日志按钮固定显示在状态胶囊下方；启动时恢复1180×760默认窗口大小，移除窗口尺寸记忆；移除首页临时通知气泡测试入口，实际通知气泡保留。"));
        entries.Children.Add(ReleaseEntry("4.0", "地点停放船舶条目收紧间距并左对齐，点击可跳转舰队、滚动定位并短暂高亮对应舰船；修复船体受损颜色判断、胶囊空白及按钮DPI对齐，保留既有主题、动画与业务。"));
        entries.Children.Add(ReleaseEntry("3.9", "驾驶往返动画同步优化：上升收缩渐隐、返回下落展开，并按所在行界限裁切。复用船卡、减少重复布局，提升切换流畅性。行吸附改为沿滚动方向轻微收尾；驾驶栏柔光和呼吸增强，流光切屏及菜单切换后延续进度。地点胶囊自适应宽度，展示墙保留空页面；移除欢迎返航确认流程。"));
        entries.Children.Add(ReleaseEntry("3.8", "舰队卡片与列表新增轻微行吸附，采用近距离触发与短促收尾，滚动停靠更利落。正在驾驶状态栏采用绿色指示灯与文字光晕、主题边框循环流光；舰船上移时按行边界裁切并渐隐，避免遮挡相邻条目。"));
        entries.Children.Add(ReleaseEntry("3.7", "新增单船飞行日志：自动记录驾驶与状态事件，支持时间、地点及经历筛选。驾驶时长采用统一胶囊，主操作按钮悬停反馈更清晰；雪影灰阶设为新用户默认主题。"));
        entries.Children.Add(ReleaseEntry("3.6", "舰队新增每艘舰船的累计驾驶时长，驾驶中实时显示，结束驾驶后保存；卡片、列表及顶部驾驶栏同步展示，兼容旧舰队档案。现有八套界面主题均支持即时切换。"));
        entries.Children.Add(ReleaseEntry("3.5", "首页浮岛布局采用软雕塑圆弧形态；优化舰队入口悬停胶囊，修复下排模块文字遮挡。舰队、地点数据格式与页面动画保持兼容。"));
        entries.Children.Add(ReleaseEntry("3.4", "版本迭代至 3.4，沿用现有舰队与地点数据格式及正式发布入口。"));
        entries.Children.Add(ReleaseEntry("3.3", "舰队管理精修：紧凑列表、统一状态胶囊与等距图标操作，厂牌独立斜体。添加舰船改为双栏选择，支持联动筛选、精准名称匹配和像素平滑滚动，编号上限统一为050。编辑档案重新分区，按需更换型号并预览图片。新增损毁、普通修复、索赔完成与补给联动：索赔完成后实弹满载、导弹未知；先预览再保存，保留旧档案兼容。修复搜索光标位置、空白点击失焦、首页提示延迟及回程交互问题。"));
        entries.Children.Add(ReleaseEntry("3.2", "精修首页时钟转场：离页时整块时钟快速浓缩成单独光球，飞行途中不显示时间数字；回程爆发按实测撞击点定位，完整播放结束后才淡入时钟。舰队操作、数据格式与现有页面逻辑保持兼容。"));
        entries.Children.Add(ReleaseEntry("3.1", "舰船添加改为内置舰船目录两级选择：支持中英文搜索、制造商和类型筛选，确认页展示只读型号资料并选择来源与三位编号。自动推荐最小可用编号，保存时再次校验；已占用编号不能选，删除或修改编号会释放旧编号，同型号可重复添加。目录包含 182 条记录并嵌入程序，保留旧舰队记录迁移与用户档案。归档提供可运行的 Windows x64 自包含文件夹版，不是单文件 EXE。"));
        entries.Children.Add(ReleaseEntry("3.0", "舰队管理扩展：自动/自定义三位编号、入库船标签、档案与状态分离、独立补给及船体状态、正在驾驶与手动置顶、72小时状态回访和可关闭的主动提醒。驾驶记录与游戏会话统计可联动；游戏结束后的驾驶状态由星伴自动收尾。真正退出时保存完成后直接关闭（旧版告别动画已移除）。当前采用文件夹开发运行。采用“伴星”圆形表盘：双层细圆环、十二数字与整点刻度，移除分钟小点，数码时间置于三根指针下层。外圈伴星独立于时钟平滑随机变速，页面离开、打开设置、最小化或收起托盘时暂停。统一首页、舰队、地点、对比和展厅的现代线性图标，适配三种主题。首页悬停边框固定高度和圆角，仅向右延长；菜单小字固定字宽与位置，按边界依次显示和收回，避免挤压、卡片抖动和邻格干扰。优化地点切换排序：复用卡片并立即调整顺序，减少舰队同步及重复保存开销。"));
        entries.Children.Add(ReleaseEntry("2.9", "重新设计常用地点页面，按可用宽度展开信息与操作；添加和排序控件分区摆放。未固定、未置顶地点在任意排序模式下可拖动，卡片跟随鼠标并显示插入位置，放下后切换为手动排序。固定和置顶地点保持状态，切换排序不会改变固定位置或置顶优先级。修复拖动目标坐标计算异常。"));
        entries.Children.Add(ReleaseEntry("2.8", "新增地点中英文名称与英文拼写检查、备注、拖动排序、固定位置、置顶和编辑删除；地点改名同步舰船，按次数、首字母和近30天频率排序。更新日志默认仅显示最近三个版本，其余可滚动查看。正式名称确定为“星伴”，英文副标题为 STAR CITIZEN COMPANION。修复跨桌面启动造成窗口不可见的问题；单实例改用直接通信，移除重复启动的五秒轮询；修复数据加载后再次隐藏窗口及重复迁移旧资料的问题，关闭单文件压缩以缩短启动等待。新增关闭行为选择：首次关闭时可选择退出或收起到系统托盘，之后可在设置中更改；启动程序同时显示主窗口和托盘图标；选择托盘只影响关闭窗口时的行为，双击程序或托盘图标均可恢复窗口，托盘菜单中的“退出程序”会彻底关闭。修复残留后台进程阻止程序重新打开的问题；数据文件夹名称统一为“用户名's manger Data”，并自动承接旧版资料。"));
        entries.Children.Add(ReleaseEntry("2.7", "修复界面风格切换后选中按钮没有同步使用当前主题色的问题；舰队数据、图片与设置迁移到程序旁的本地数据文件夹，并新增自定义数据文件夹转移入口。"));
        entries.Children.Add(ReleaseEntry("2.6", "优化时间小球转场：修复动画目标引用问题，恢复可见的往返飞行与放大；小球采用匀速运动并延长返程，爆炸扩大并延长至 650 毫秒；设置页背景覆盖完整窗口；首页表盘增加 1–12 时刻数字及中央数码时间；刷新桌面快捷方式图标。"));
        entries.Children.Add(ReleaseEntry("2.5", "舰队数据与设置离线自动保存；记忆窗口尺寸；新增保存图片缩略图库及数量、加入日期和容量统计；首页提供可分别开关时针、分针、秒针的北京时间表盘。优化舰队导航动画与资源清理。"));
        entries.Children.Add(ReleaseEntry("2.4", "增加菜单页面转场；返回首页时延后显示时间；缩短小球行程并提升动画帧率目标；转场时暂停背景动画。"));
        entries.Children.Add(ReleaseEntry("2.3", "首页时间往返转场提速 20%，返回时沿原路径飞回并绽放主题粒子；优化动画渲染并设定 60 FPS 目标；修复设置页全窗口覆盖及窗口控制交互。"));
        entries.Children.Add(ReleaseEntry("2.2", "新增本地时间与日期；新增 Star Citizen 启动次数、游戏时长、平均/最长时长及最近启动/退出统计。统计仅在管理器运行时监测。"));
        entries.Children.Add(ReleaseEntry("2.1", "统一窗口控制按钮尺寸；优化导航栏、主题化筛选菜单和悬停反馈；修复快速导航回首页时的崩溃。"));
        entries.Children.Add(ReleaseEntry("2.0", "建立正式版本更新记录；完善单文件发布、三套界面风格、舰队浏览与本地管理体验。"));
        var history = new ScrollViewer { Content = entries, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void FitLatestThree()
        {
            var width = Math.Max(200, history.ActualWidth - SystemParameters.VerticalScrollBarWidth);
            var latest = entries.Children.Cast<FrameworkElement>().Take(3).ToArray();
            foreach (var entry in latest) entry.Measure(new Size(width, double.PositiveInfinity));
            history.Height = latest.Sum(entry => entry.DesiredSize.Height);
        }
        history.Loaded += (_, _) => FitLatestThree();
        history.SizeChanged += (_, e) => { if (e.WidthChanged) FitLatestThree(); };
        notes.Children.Add(history);
        return notes;
    }
    private UIElement ReleaseEntry(string version, string description)
    {
        var entry = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        entry.Children.Add(Text(version, 12, Accent, true));
        entry.Children.Add(Text(description, 11, Secondary));
        return entry;
    }
    private UIElement Row(string name, string value, UIElement action) { var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.Children.Add(Text(name, 13, Primary, true)); var val = Text(value, 11, Secondary); val.Margin = new Thickness(12, 0, 12, 0); Grid.SetColumn(val, 1); g.Children.Add(val); Grid.SetColumn(action, 2); g.Children.Add(action); return g; }
    private UIElement BuildStyleSwitcher()
    {
        (string Key, string Name, string Detail)[] choices =
        [
            ("WhiteGray", "雪影灰阶", "白色主调 · 黑白灰"),
            ("Command", "深海蓝金", "指挥中心"),
            ("Pink", "白粉柔光", "清浅配色"),
            ("GoldBlue", "鎏金浅蓝", "晨曦配色"),
            ("BlackRed", "赤曜黑白", "黑底白字 · 红色点缀"),
            ("FogPine", "雾松绿", "暖白 · 松针绿"),
            ("GlacierCyan", "冰川青", "瓷白 · 冰川青"),
            ("Amethyst", "紫晶暮色", "柔白 · 紫晶色")
        ];
        _styleButtons.Clear();
        var heading = new StackPanel { Margin = new Thickness(2, 0, 2, 10) };
        heading.Children.Add(Text("界面风格", 15, Primary, true));
        heading.Children.Add(Text("选择一种操作布局与视觉风格", 11, Secondary));
        var segments = new UniformGrid { Columns = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var item in choices)
        {
            var selected = item.Key == _style;
            var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameText = Text(item.Name, 11.5, selected ? SelectedStyleText() : Primary, true);
            var detailText = Text(item.Detail, 9.5, selected ? SelectedStyleText() : Secondary);
            copy.Children.Add(nameText);
            copy.Children.Add(detailText);
            var preview = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            foreach (var color in ThemePreviewColors(item.Key))
                preview.Children.Add(new Border { Width = 7, Height = 19, Margin = new Thickness(1), CornerRadius = new CornerRadius(2), Background = Brush(color) });
            var content = new Grid { VerticalAlignment = VerticalAlignment.Center };
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(copy);
            Grid.SetColumn(preview, 1);
            content.Children.Add(preview);
            var button = new Button
            {
                Content = content,
                Style = (Style)FindResource("FlatButtonStyle"),
                Background = selected ? Accent : Panel,
                Foreground = selected ? SelectedStyleText() : Primary,
                BorderBrush = selected ? Accent : Line,
                BorderThickness = new Thickness(1),
                Height = 56,
                Margin = new Thickness(3),
                Padding = new Thickness(9, 5, 7, 5),
                ToolTip = item.Detail,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            _styleButtons.Add((item.Key, button, nameText, detailText));
            button.Click += (_, _) => { if (_style != item.Key) SetStyle(item.Key); };
            segments.Children.Add(button);
        }
        var selectorFrame = new Border
        {
            Background = Panel,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(5),
            Child = segments
        };
        selectorFrame.SizeChanged += (_, e) => segments.Columns = e.NewSize.Width >= 920 ? 4 : e.NewSize.Width >= 660 ? 3 : e.NewSize.Width >= 410 ? 2 : 1;
        var switcherPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        switcherPanel.Children.Add(heading);
        switcherPanel.Children.Add(selectorFrame);
        return switcherPanel;
    }

    private static string[] ThemePreviewColors(string key) => key switch
    {
        "Command" => ["#081321", "#102033", "#E6B84B", "#F2F5F6"],
        "Pink" => ["#FAF5F8", "#FFFFFF", "#D68EAD", "#302631"],
        "GoldBlue" => ["#EEF5F8", "#FFFDF7", "#C49A3A", "#4C94AD"],
        "WhiteGray" => ["#FFFFFF", "#FCFCFD", "#D3D5D8", "#24272A"],
        "BlackRed" => ["#090A0C", "#151619", "#F4F4F5", "#E5484D"],
        "FogPine" => ["#F7F8F5", "#FCFDFB", "#315B4A", "#DEE3DE"],
        "GlacierCyan" => ["#F5F9FA", "#FCFEFF", "#347F8D", "#DDE7E9"],
        "Amethyst" => ["#F8F6FA", "#FFFDFE", "#7557A3", "#E6E0EA"],
        _ => ["#081321", "#102033", "#E6B84B", "#F2F5F6"]
    };
    private void UpdateStyleSwitcherSelection()
    {
        foreach (var item in _styleButtons)
        {
            var selected = item.Key == _style;
            item.Button.Background = selected ? Accent : Panel;
            item.Button.Foreground = selected ? SelectedStyleText() : Primary;
            item.Button.BorderBrush = selected ? Accent : Line;
            item.Name.Foreground = selected ? SelectedStyleText() : Primary;
            item.Detail.Foreground = selected ? SelectedStyleText() : Secondary;
        }
    }
    private Brush SelectedStyleText() => _style switch
    {
        "Pink" => Brush("#3A2632"),
        "GoldBlue" => Brush("#26343B"),
        "WhiteGray" => Brush("#F8F9FA"),
        "BlackRed" => Brushes.White,
        "FogPine" => Brushes.White,
        "GlacierCyan" => Brushes.White,
        "Amethyst" => Brushes.White,
        _ => Brush("#18232B")
    };
}
