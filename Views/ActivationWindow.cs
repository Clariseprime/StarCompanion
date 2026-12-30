using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using System.Windows.Shell;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

internal sealed class ActivationWindow : Window
{
    private readonly CryptolensAuthorization _authorization;
    private readonly TextBox _keyInput;
    private readonly TextBlock _status;
    private readonly Button _activateButton;
    private readonly ActivationPalette _palette;
    private readonly Grid _bodyHost;
    private DispatcherTimer? _successTimer;
    private bool _successPending;
    private bool _allowCloseAfterSuccess;
    private bool _busy;
#if DEBUG && STARCOMPANION_DEV
    private bool _developmentActivationPending;
    private readonly Button _developmentQuickEnterButton;
    public event Action? DevelopmentAuthorizationSucceeded;
#endif

    public event Action<string>? AuthorizationSucceeded;
    public event Action? UserClosed;

    public ActivationWindow(CryptolensAuthorization authorization)
    {
        _authorization = authorization;
        _palette = ActivationPalette.Load();
        Title = "星伴 · 卡密授权";
        Width = 510;
        Height = 500;
        MinWidth = Width;
        MinHeight = Height;
        MaxWidth = Width;
        MaxHeight = Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        var root = new Border
        {
            Background = _palette.Background,
            BorderBrush = _palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Margin = new Thickness(12),
            Effect = new DropShadowEffect { Color = Color.FromArgb(65, 0, 0, 0), BlurRadius = 26, ShadowDepth = 8, Opacity = .45 }
        };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
        root.Child = layout;

        layout.Children.Add(BuildHeader());
        _bodyHost = new Grid();
        var content = new StackPanel { Margin = new Thickness(38, 21, 38, 20), VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new TextBlock
        {
            Text = "欢迎登舰，舰长",
            FontSize = 25,
            FontWeight = FontWeights.Bold,
            Foreground = _palette.Primary,
            Margin = new Thickness(0, 0, 0, 8)
        });
        content.Children.Add(new TextBlock
        {
            Text = "输入星伴授权卡密，完成本设备激活。",
            FontSize = 13,
            Foreground = _palette.Secondary,
            Margin = new Thickness(0, 0, 0, 26)
        });
        content.Children.Add(new TextBlock
        {
            Text = "授权卡密",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _palette.Primary,
            Margin = new Thickness(0, 0, 0, 8)
        });
        _keyInput = new TextBox
        {
            Height = 48,
            FontSize = 15,
            Padding = new Thickness(14, 10, 14, 10),
            VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = _palette.Primary,
            Background = _palette.Panel,
            BorderBrush = _palette.Line,
            BorderThickness = new Thickness(1),
            CaretBrush = _palette.Accent,
            SelectionBrush = _palette.Accent,
            ToolTip = "请输入授权卡密"
        };
        content.Children.Add(_keyInput);
        _activateButton = new Button
        {
            Content = "激活星伴",
            Height = 46,
            Margin = new Thickness(0, 18, 0, 0),
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = _palette.ButtonText,
            Background = _palette.Accent,
            BorderBrush = _palette.Accent,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
#if DEBUG && STARCOMPANION_DEV
            IsDefault = false
#else
            IsDefault = true
#endif
        };
        _activateButton.Click += ActivateClicked;
        content.Children.Add(_activateButton);
        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = _palette.Secondary,
            Margin = new Thickness(1, 14, 1, 0),
            MinHeight = 34
        };
        content.Children.Add(_status);
#if DEBUG && STARCOMPANION_DEV
        _developmentQuickEnterButton = new Button
        {
            Content = "开发版一键进入",
            Height = 34,
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = _palette.Primary,
            Background = _palette.Panel,
            BorderBrush = _palette.Line,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Focusable = false,
            IsDefault = false
        };
        _developmentQuickEnterButton.Click += DevelopmentQuickEnterClicked;
        content.Children.Add(_developmentQuickEnterButton);
#endif
        _bodyHost.Children.Add(content);
        Grid.SetRow(_bodyHost, 1);
        layout.Children.Add(_bodyHost);

        var footer = new Border
        {
            Background = _palette.Panel,
            CornerRadius = new CornerRadius(0, 0, 19, 19),
            Padding = new Thickness(22, 0, 22, 0),
            Child = new TextBlock
            {
                Text = "设备绑定后可离线使用 7 天；联网成功校验后重新计时。",
                FontSize = 11,
                Foreground = _palette.Secondary,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);

        Content = root;
        Loaded += (_, _) => _keyInput.Focus();
        Closing += (_, e) =>
        {
            if (_successPending && !_allowCloseAfterSuccess) { e.Cancel = true; return; }
            if (!_busy) UserClosed?.Invoke();
        };
#if DEBUG && STARCOMPANION_DEV
        SetStatus("开发版仅本地模拟授权；任意测试卡密可进入，不会连接平台或写入授权缓存。", isError: false);
#else
        if (!_authorization.HasAccessToken)
        {
            SetStatus("本机尚未配置授权服务，当前不能发送激活请求。请先运行开发资料中的“安全写入 Cryptolens Access Token”工具；密钥不会写入源码或发行目录。", isError: true);
        }
        else
        {
            SetStatus("首次激活需要联网。卡密将绑定到此 Windows 用户配置。", isError: false);
        }
#endif
    }

    public void SetStatus(string message, bool isError)
    {
        _status.Text = message;
        _status.Foreground = isError ? _palette.Error : _palette.Secondary;
    }

    public void SetBusy(bool busy)
    {
        _activateButton.IsEnabled = !busy && !_successPending;
        _keyInput.IsEnabled = !busy && !_successPending;
#if DEBUG && STARCOMPANION_DEV
        _developmentQuickEnterButton.IsEnabled = !busy && !_successPending;
#endif
    }

    public void BringToForeground()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private UIElement BuildHeader()
    {
        var header = new Grid { Margin = new Thickness(20, 10, 12, 0), Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mark = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            Background = _palette.IconBackground,
            BorderBrush = _palette.Line,
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = "✦", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = _palette.Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        header.Children.Add(mark);
        var brand = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        brand.Children.Add(new TextBlock { Text = "星伴", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = _palette.Primary });
        brand.Children.Add(new TextBlock { Text = "STAR CITIZEN COMPANION", FontSize = 8, Foreground = _palette.Secondary, Margin = new Thickness(0, 1, 0, 0) });
        Grid.SetColumn(brand, 1);
        header.Children.Add(brand);
        var close = new Button
        {
            Content = "×",
            Width = 30,
            Height = 30,
            FontSize = 20,
            Foreground = _palette.Secondary,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Focusable = false
        };
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 2);
        header.Children.Add(close);
        header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        return header;
    }

    private async void ActivateClicked(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
#if DEBUG && STARCOMPANION_DEV
        await CompleteDevelopmentActivationAsync();
#else
        _busy = true;
        SetBusy(true);
        SetStatus("激活中…正在连接授权平台并验证签名。", isError: false);
        try
        {
            var result = await _authorization.ActivateAsync(_keyInput.Text.Trim());
            if (result.IsAuthorized)
            {
                ShowSuccessPage(result.LicenseKey!);
                return;
            }
            SetStatus(result.Message, isError: true);
        }
        catch
        {
            SetStatus("激活未能完成，请检查网络与卡密后重试。", isError: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
#endif
    }

#if DEBUG && STARCOMPANION_DEV
    private async void DevelopmentQuickEnterClicked(object sender, RoutedEventArgs e) => await CompleteDevelopmentActivationAsync();

    private async Task CompleteDevelopmentActivationAsync()
    {
        if (_busy || _successPending) return;
        _busy = true;
        SetBusy(true);
        SetStatus("正在完成开发版模拟激活…", isError: false);
        try
        {
            await Task.Delay(360);
            _developmentActivationPending = true;
            ShowSuccessPage(string.Empty);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }
#endif

    private void ShowSuccessPage(string licenseKey)
    {
        _successPending = true;
        SetBusy(false);
        _bodyHost.Children.Clear();

        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(38, 20, 38, 20)
        };
        var mark = new Border
        {
            Width = 68,
            Height = 68,
            CornerRadius = new CornerRadius(34),
            Background = _palette.IconBackground,
            BorderBrush = _palette.Line,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "✓",
                FontSize = 38,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.Accent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        content.Children.Add(mark);
        content.Children.Add(new TextBlock
        {
            Text = "授权验证成功",
            FontSize = 23,
            FontWeight = FontWeights.Bold,
            Foreground = _palette.Primary,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 19, 0, 7)
        });
        content.Children.Add(new TextBlock
        {
            Text = "设备已激活，欢迎登舰，舰长。",
            FontSize = 13,
            Foreground = _palette.Secondary,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        var developmentSuccess = false;
#if DEBUG && STARCOMPANION_DEV
        developmentSuccess = _developmentActivationPending;
#endif
        var countdown = new TextBlock
        {
            Text = developmentSuccess ? "0.5 秒后进入星伴…" : "3 秒后进入星伴…",
            FontSize = 12,
            Foreground = _palette.Accent,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 22, 0, 0)
        };
        content.Children.Add(countdown);
        _bodyHost.Children.Add(content);

        var remaining = developmentSuccess ? 0 : 3;
        _successTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = developmentSuccess ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromSeconds(1)
        };
        _successTimer.Tick += (_, _) =>
        {
#if DEBUG && STARCOMPANION_DEV
            if (developmentSuccess)
            {
                _successTimer.Stop();
                _successTimer = null;
                _allowCloseAfterSuccess = true;
                DevelopmentAuthorizationSucceeded?.Invoke();
                return;
            }
#endif
            remaining--;
            if (remaining > 0)
            {
                countdown.Text = $"{remaining} 秒后进入星伴…";
                return;
            }

            _successTimer.Stop();
            _successTimer = null;
            _allowCloseAfterSuccess = true;
#if DEBUG && STARCOMPANION_DEV
            if (_developmentActivationPending)
            {
                DevelopmentAuthorizationSucceeded?.Invoke();
                return;
            }
#endif
            AuthorizationSucceeded?.Invoke(licenseKey);
        };
        _successTimer.Start();
    }

    private sealed record ActivationPalette(Brush Background, Brush Panel, Brush Line, Brush Accent,
        Brush Primary, Brush Secondary, Brush ButtonText, Brush Error, Brush IconBackground)
    {
        public static ActivationPalette Load()
        {
            var theme = ReadSavedTheme();
            var values = theme switch
            {
                "Pink" => ("#FAF5F8", "#FFFFFF", "#E9DDE5", "#D68EAD", "#302631", "#746674", "#302631", "#B53A52", "#F5ECF1"),
                "GoldBlue" => ("#EEF5F8", "#FFFDF7", "#D8E5E8", "#C49A3A", "#26343B", "#5E7078", "#26343B", "#B74747", "#DFECF0"),
                "BlackRed" => ("#090A0C", "#151619", "#303236", "#E5484D", "#F4F4F5", "#C4C5C8", "#FFFFFF", "#FF777B", "#101113"),
                "Command" => ("#081321", "#102033", "#294156", "#E6B84B", "#F2F5F6", "#AAB8C4", "#081321", "#FF8585", "#0B1928"),
                "FogPine" => ("#F7F8F5", "#FCFDFB", "#DEE3DE", "#315B4A", "#252B27", "#56625B", "#FFFFFF", "#B74747", "#F1F4EF"),
                "GlacierCyan" => ("#F5F9FA", "#FCFEFF", "#DDE7E9", "#347F8D", "#26363C", "#5B7077", "#FFFFFF", "#B74747", "#EDF4F6"),
                "Amethyst" => ("#F8F6FA", "#FFFDFE", "#E6E0EA", "#7557A3", "#2E2B34", "#6B6572", "#FFFFFF", "#B74747", "#F3EEF6"),
                _ => ("#FFFFFF", "#FCFCFD", "#E3E4E6", "#4B5056", "#202226", "#62666B", "#FFFFFF", "#B74747", "#F7F8FA")
            };
            return new ActivationPalette(B(values.Item1), B(values.Item2), B(values.Item3), B(values.Item4),
                B(values.Item5), B(values.Item6), B(values.Item7), B(values.Item8), B(values.Item9));
        }

        private static Brush B(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

        private static string ReadSavedTheme()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appData = Path.Combine(local, "StarCitizenFleetManager");
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                UserDataLocation.DefaultDirectory,
                UserDataLocation.LegacyDirectory
            };
            foreach (var locator in new[]
                     {
                         Path.Combine(UserDataLocation.DefaultDirectory, "data-location.json"),
                         Path.Combine(UserDataLocation.LegacyDirectory, "data-location.json"),
                         Path.Combine(appData, "data-location.json")
                     })
            {
                try
                {
                    if (!File.Exists(locator)) continue;
                    using var document = JsonDocument.Parse(UserDataProtection.ReadAllText(locator));
                    if (document.RootElement.TryGetProperty("Directory", out var directory) && directory.GetString() is { Length: > 0 } path)
                        roots.Add(path);
                }
                catch { }
            }
            foreach (var root in roots)
            {
                try
                {
                    var preferences = Path.Combine(root, "preferences.json");
                    if (!File.Exists(preferences)) continue;
                    var saved = UserDataProtection.ReadAllText(preferences).Trim();
                    if (saved is "Pink" or "GoldBlue" or "WhiteGray" or "BlackRed" or "FogPine" or "GlacierCyan" or "Amethyst" or "Command")
                        return saved;
                }
                catch { }
            }
            return "WhiteGray";
        }
    }
}
