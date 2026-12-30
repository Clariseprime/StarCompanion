using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private Border? _fleetOverlay;
    private Action? _fleetDialogClosedCallback;
    private Popup? _fleetQuickPopup;
    private bool _fleetSaving;
    private Storyboard? _drivingPulse;
    private EventHandler? _drivingFlowRenderingHandler;
    private Guid? _drivingFlowShipId;
    private DateTime _drivingFlowCycleStartedUtc;
    private double _drivingFlowCycleDurationSeconds = 3.3;
    private readonly List<(Ship Ship, TextBlock Label)> _fleetConfidenceLabels = [];
    private readonly List<(Ship Ship, TextBlock Label, bool Compact, bool Current)> _fleetDrivingDurationLabels = [];
    private Panel? _fleetRowsPanel;
    private ScrollViewer? _fleetRowsScrollViewer;
    private Grid? _fleetRowsViewportHost;
    private ContentControl? _fleetViewSwitcherHost;
    private ContentControl? _fleetDrivingBarHost;
    private FrameworkElement? _fleetToolsPanel;
    private FrameworkElement? _fleetWarningPanel;
    private Guid? _fleetDisplayedDrivingShipId;
    private bool _fleetDriveTransitionInProgress;
    private Guid? _fleetReturningShipId;
    private DispatcherTimer? _fleetRowSnapTimer;
    private DateTime _fleetRowSnapDeadlineUtc;
    private DateTime _fleetRowSnapStartedUtc;
    private double _fleetRowSnapStartOffset;
    private double _fleetRowSnapTargetOffset;
    private double _fleetRowSnapDurationMs;
    private double _fleetRowSnapExpectedOffset = double.NaN;
    private int _fleetRowSnapDirection;
    private bool _fleetRowSnapAnimating;
    private bool _fleetApplyingSnapOffset;
    private sealed record FleetShipTransferSnapshot(Panel Host, Canvas Layer, Image Visual, FrameworkElement Source,
        Rect Bounds, Rect ClipBounds, double SourceOpacity, bool SourceHitTestVisible);

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            if (FindVisualChild<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private bool LinkLegacyShipModels()
    {
        var changed = false;
        foreach (var ship in _vm.Ships.Where(s => s.ModelId.Length == 0 && !string.IsNullOrWhiteSpace(s.Model)))
        {
            var matches = _shipCatalog.Where(entry =>
                entry.NameEnglish.Equals(ship.Model, StringComparison.OrdinalIgnoreCase) ||
                entry.NameChinese.Equals(ship.Model, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (matches.Length != 1) continue;
            ship.ModelId = matches[0].Id;
            ship.ModelNameChinese = matches[0].NameChinese;
            ship.ModelNameEnglish = matches[0].NameEnglish;
            changed = true;
        }
        return changed;
    }

    private DataTemplate ShipCatalogTemplate()
    {
        var root = new FrameworkElementFactory(typeof(DockPanel));
        var details = new FrameworkElementFactory(typeof(StackPanel));
        var chinese = new FrameworkElementFactory(typeof(CrispTextBlock));
        chinese.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShipCatalogEntry.NameChinese)));
        chinese.SetValue(TextBlock.FontWeightProperty, FontWeights.ExtraBold);
        chinese.SetValue(TextBlock.FontSizeProperty, 14d);
        details.AppendChild(chinese);
        var english = new FrameworkElementFactory(typeof(CrispTextBlock));
        english.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShipCatalogEntry.NameEnglish)));
        english.SetValue(TextBlock.FontSizeProperty, 10d);
        english.SetValue(TextBlock.FontWeightProperty, FontWeights.ExtraBold);
        english.SetValue(TextBlock.OpacityProperty, .7d);
        details.AppendChild(english);
        var role = new FrameworkElementFactory(typeof(CrispTextBlock));
        role.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShipCatalogEntry.Role)));
        role.SetValue(TextBlock.FontSizeProperty, 10d);
        role.SetValue(TextBlock.ForegroundProperty, Muted);
        role.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        details.AppendChild(role);
        var logo = new FrameworkElementFactory(typeof(Image));
        logo.SetBinding(Image.SourceProperty, new Binding(nameof(ShipCatalogEntry.Manufacturer)) { Converter = new ManufacturerLogoConverter(ThemedMonoLogoVariant) });
        logo.SetValue(FrameworkElement.WidthProperty, 50d); logo.SetValue(FrameworkElement.HeightProperty, 50d);
        logo.SetValue(Image.StretchProperty, Stretch.Uniform); logo.SetValue(UIElement.OpacityProperty, .22d);
        logo.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        logo.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        logo.SetValue(UIElement.IsHitTestVisibleProperty, false);
        logo.SetValue(DockPanel.DockProperty, Dock.Right);
        logo.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 0, 0));
        root.AppendChild(logo);
        root.AppendChild(details);
        var template = new DataTemplate(typeof(ShipCatalogEntry)) { VisualTree = root };
        return template;
    }

    private async Task<bool> PersistFleetAsync()
    {
        try
        {
            _locations.SynchronizeShips();
            await _vm.SaveAsync(); await _locations.SaveAsync();
            _vm.NotifyChanged();
            _flightJournalRefresh?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            if (!Dispatcher.HasShutdownStarted)
            {
                MessageBox.Show(this, "本地数据未能保存，程序会保持打开。\n" + ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                ShowNotificationBubble($"本地数据保存失败 · {ex.Message}", NotificationTone.Error);
            }
            return false;
        }
    }
    private Button FleetButton(string label, Func<Task> action)
    {
        var button = Action(label, async () => await RunFleetOperationAsync(action));
        button.Margin = new Thickness(0, 3, 6, 3);
        button.Padding = new Thickness(10, 7, 10, 7);
        AddFleetHoverScale(button, 1.035);
        return button;
    }
    private Button FleetOperationButton(string label, Brush background, Brush foreground, Brush border,
        Brush hoverBackground, Brush pressedBackground, double minWidth, bool prominent = false, double hoverScale = 1.03)
    {
        var button = new Button
        {
            Content = label, Style = (Style)FindResource("FleetOperationButtonStyle"),
            MinWidth = minWidth, MinHeight = prominent ? 40 : 36,
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 2, 8, 2),
            Background = background is SolidColorBrush solid && solid.Color.A == 255
                ? new LinearGradientBrush(Mix(solid.Color, Colors.White, .035), solid.Color, 90) : background,
            Foreground = foreground, BorderBrush = border,
            BorderThickness = new Thickness(1), FontSize = 12,
            FontWeight = FontWeights.ExtraBold, Cursor = System.Windows.Input.Cursors.Hand,
            FocusVisualStyle = null
        };
        var actionHover = label switch
        {
            "更新状态" => Brush("#35B88E"),
            "开始驾驶" or "结束驾驶" => Brush("#8177DF"),
            "飞行日志" => Brush("#719CCC"),
            _ => hoverBackground
        };
        var actionEdge = label switch
        {
            "更新状态" => Brush("#168363"),
            "开始驾驶" or "结束驾驶" => Brush("#6258BD"),
            "飞行日志" => Brush("#416C9E"),
            _ => hoverBackground
        };
        button.Resources["FleetHoverBrush"] = OverlayTint(actionHover, 118);
        button.Resources["FleetPressedBrush"] = OverlayTint(pressedBackground, 125);
        button.Resources["FleetHoverBorder"] = actionEdge;
        button.Resources["FleetHoverEffect"] = new DropShadowEffect
        {
            Color = actionEdge is SolidColorBrush edge ? edge.Color : ColorOf("#7195B0"),
            BlurRadius = label is "更新状态" or "开始驾驶" or "结束驾驶" ? 12 : 7,
            ShadowDepth = 0, Opacity = label is "更新状态" or "开始驾驶" or "结束驾驶" ? .62 : .32,
            RenderingBias = RenderingBias.Performance
        };
        button.Resources["FleetFocusBrush"] = Brush(ThemeColor("#7EB8AF", "#478C83", "#478C83", "#555A60", "#F36A70"));
        button.Resources["FleetDisabledForeground"] = Brush(ThemeSurface("#768896", "#8A8C90"));
        button.Resources["FleetDisabledBackground"] = Brush(ThemeSurface("#182937", "#EFF0F1"));
        button.Resources["FleetDisabledBorder"] = Brush(ThemeSurface("#2C414F", "#DEE2E4"));
        button.SnapsToDevicePixels = true;
        if (hoverScale > 1.001) AddFleetHoverScale(button, hoverScale);
        void AnimateLayer(string name, double opacity, int duration)
        {
            button.ApplyTemplate();
            if (button.Template?.FindName(name, button) is UIElement layer)
                layer.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(duration))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }, HandoffBehavior.SnapshotAndReplace);
        }
        button.MouseEnter += (_, _) => { if (button.IsEnabled) { AnimateLayer("Hover", .74, 115); AnimateLayer("HoverEdge", 1, 115); } };
        button.MouseLeave += (_, _) => { AnimateLayer("Hover", 0, 120); AnimateLayer("HoverEdge", 0, 120); AnimateLayer("Press", 0, 80); };
        button.PreviewMouseLeftButtonDown += (_, _) => { if (button.IsEnabled) AnimateLayer("Press", .72, 55); };
        button.PreviewMouseLeftButtonUp += (_, _) => AnimateLayer("Press", 0, 90);
        button.IsEnabledChanged += (_, _) => { if (!button.IsEnabled) { AnimateLayer("Hover", 0, 90); AnimateLayer("HoverEdge", 0, 90); AnimateLayer("Press", 0, 90); } };
        return button;
    }
    private static void AddFleetHoverScale(FrameworkElement element, double hoverScale, double pressedScale = .988)
    {
        AnimateElementScale(element, 1, 1);
        element.MouseEnter += (_, _) => { if (element.IsEnabled) AnimateElementScale(element, hoverScale, 125); };
        element.MouseLeave += (_, _) => AnimateElementScale(element, 1, 150);
        element.PreviewMouseLeftButtonDown += (_, _) => { if (element.IsEnabled) AnimateElementScale(element, pressedScale, 65); };
        element.PreviewMouseLeftButtonUp += (_, _) => AnimateElementScale(element, element.IsMouseOver ? hoverScale : 1, 90);
        element.IsEnabledChanged += (_, _) => { if (!element.IsEnabled) AnimateElementScale(element, 1, 100); };
    }
    private Button FleetAction(string label, Action action)
    {
        var button = Action(label, action);
        AddFleetHoverScale(button, 1.035);
        return button;
    }
    private Panel CreateFleetRowsPanel()
    {
        Panel rows = _fleetViewMode == "列表" ? new StackPanel() : new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        rows.SizeChanged += (_, _) => ArrangeFleetCards(rows, _fleetRowsScrollViewer?.ViewportWidth);
        return rows;
    }
    private UIElement Fleet()
    {
        _fleetRowsPanel = null; _fleetRowsScrollViewer = null; _fleetRowsViewportHost = null; _fleetViewSwitcherHost = null; _fleetDrivingBarHost = null;
        _fleetToolsPanel = null; _fleetWarningPanel = null;
        _fleetDisplayedDrivingShipId = _vm.DrivingShip?.Id;
        var page = new DockPanel { Background = Brushes.Transparent, Focusable = false };
        var header = PageHeader("我的舰队", $"{_vm.Ships.Count} 艘舰船 · 档案与日常状态分开管理");
        DockPanel.SetDock(header, Dock.Top); page.Children.Add(header);
        var driving = new ContentControl { Content = DrivingShipBar(), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0) };
        _fleetDrivingBarHost = driving; DockPanel.SetDock(driving, Dock.Top); page.Children.Add(driving);
        var rows = CreateFleetRowsPanel();
        void RenderCurrentRows()
        {
            if (_fleetRowsPanel is { } currentRows) RenderShipRows(currentRows);
        }
        // Transfer snapshots are clipped by the fleet viewport; keep the toolbar transparent.
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        _fleetToolsPanel = tools;
        var search = FleetInput("搜索舰队", _vm.Search); search.Width = 240; search.Height = 40;
        // The shared template applies Padding as both host margin and text inset.
        search.Margin = new Thickness(0); search.Padding = new Thickness(17, 2, 5, 2);
        search.VerticalContentAlignment = VerticalAlignment.Center;
        search.ToolTip = "搜索编号、名称、型号、制造商、地点、备注";
        var searchHost = new Grid { Width = 240, Height = 40, Margin = new Thickness(0, 0, 8, 8) };
        searchHost.Children.Add(search);
        var searchIcon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M6.5,2.5 A4,4 0 1 0 6.5,10.5 A4,4 0 1 0 6.5,2.5 M9.5,9.5 L14,14"),
            Stroke = Secondary, StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 15, Height = 15, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(11, 0, 0, 0),
            IsHitTestVisible = false, SnapsToDevicePixels = true
        };
        searchHost.Children.Add(searchIcon);
        var searchHint = new CrispTextBlock { Text = "搜索舰船、编号或地点", FontSize = 12, Foreground = Brush("#879198"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(35, 0, 8, 0), IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis };
        searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        searchHost.Children.Add(searchHint);
        search.TextChanged += (_, _) => { searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _vm.Search = search.Text; RenderCurrentRows(); };
        System.Windows.Input.MouseButtonEventHandler releaseSearchFocus = (_, _) =>
        {
            if (_fleetOverlay is null && search.IsKeyboardFocusWithin && !searchHost.IsMouseOver)
                System.Windows.Input.Keyboard.ClearFocus();
        };
        page.Loaded += (_, _) => Root.PreviewMouseDown += releaseSearchFocus;
        page.Unloaded += (_, _) => Root.PreviewMouseDown -= releaseSearchFocus;
        tools.Children.Add(searchHost);
        void Picker(string value, IEnumerable<string> values, Action<string> changed, double width)
        {
            var host = new Border { Child = ThemePicker(value, values, changed, width, fleetOptionFeedback: true), Margin = new Thickness(0, 0, 8, 8) };
            tools.Children.Add(host);
        }
        Picker(_vm.ManufacturerFilter, new[] { "全部制造商" }.Concat(_vm.Manufacturers), value => { _vm.ManufacturerFilter = value; RenderCurrentRows(); }, 150);
        var fleetLocationChoices = _locations.Entries.Select(entry => entry.StorageName)
            .Concat(_vm.Locations.Where(location => !_locations.Entries.Any(entry => entry.Matches(location))))
            .Where(location => !string.IsNullOrWhiteSpace(location))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(location => location, StringComparer.CurrentCultureIgnoreCase);
        Picker(_vm.LocationFilter, new[] { "全部地点" }.Concat(fleetLocationChoices), value => { _vm.LocationFilter = value; RenderCurrentRows(); }, 150);
        Picker(_vm.SortMode, ["编号升序", "编号降序", "名称", "最近修改"], value => { _vm.SortMode = value; _vm.Filter(); RenderCurrentRows(); }, 130);
        var switcherHost = new ContentControl { Content = BuildFleetViewSwitcher(), VerticalAlignment = VerticalAlignment.Center };
        _fleetViewSwitcherHost = switcherHost; tools.Children.Add(switcherHost);
        Button? addShip = null;
        addShip = Action("＋ 添加舰船", () => EditShip(null, addShip)); AddFleetHoverScale(addShip, 1.03); tools.Children.Add(addShip);
        DockPanel.SetDock(tools, Dock.Top); page.Children.Add(tools);
        if (_shipCatalogError is not null)
        {
            var warning = Text(_shipCatalogError, 11, Accent); warning.Margin = new Thickness(0, 0, 0, 8);
            _fleetWarningPanel = warning;
            DockPanel.SetDock(warning, Dock.Top); page.Children.Add(warning);
        }
        RenderShipRows(rows, applyTypography: false);
        var scroll = new ScrollViewer
        {
            Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, FocusVisualStyle = null
        };
        scroll.PreviewMouseWheel += (_, e) =>
        {
            _fleetRowSnapDirection = -Math.Sign(e.Delta);
            ScheduleFleetRowSnap();
        };
        scroll.ScrollChanged += (_, e) =>
        {
            if (Math.Abs(e.VerticalChange) > .1 && !_fleetApplyingSnapOffset &&
                (!double.IsFinite(_fleetRowSnapExpectedOffset) || Math.Abs(scroll.VerticalOffset - _fleetRowSnapExpectedOffset) > .75))
            {
                _fleetRowSnapDirection = Math.Sign(e.VerticalChange);
                ScheduleFleetRowSnap();
            }
        };
        scroll.Unloaded += (_, _) => _fleetRowSnapTimer?.Stop();
        void FitFleetCardsToViewport()
        {
            if (_fleetRowsPanel is not WrapPanel currentRows || scroll.ViewportWidth <= 0) return;
            currentRows.Width = scroll.ViewportWidth;
            ArrangeFleetCards(currentRows, scroll.ViewportWidth);
        }
        scroll.SizeChanged += (_, _) => FitFleetCardsToViewport();
        scroll.ScrollChanged += (_, e) => { if (Math.Abs(e.ViewportWidthChange) > .5) FitFleetCardsToViewport(); };
        scroll.Loaded += (_, _) => FitFleetCardsToViewport();
        var rowsViewport = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        rowsViewport.Children.Add(scroll);
        _fleetRowsPanel = rows; _fleetRowsScrollViewer = scroll; _fleetRowsViewportHost = rowsViewport;
        page.Children.Add(rowsViewport);
        EnsureFleetRowSnapTimer();
        ApplyFleetTypography(page);
        page.Loaded += async (_, _) => await RevealLocationShipAsync(page);
        return page;
    }

    private void EnsureFleetRowSnapTimer()
    {
        if (_fleetRowSnapTimer is not null) return;
        _fleetRowSnapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _fleetRowSnapTimer.Tick += (_, _) => FleetRowSnapTick();
    }

    private void ScheduleFleetRowSnap()
    {
        if (_page != "舰队" || _fleetRowsScrollViewer is null || _fleetDriveTransitionInProgress) return;
        EnsureFleetRowSnapTimer();
        _fleetRowSnapAnimating = false;
        _fleetRowSnapExpectedOffset = double.NaN;
        _fleetRowSnapDeadlineUtc = DateTime.UtcNow.AddMilliseconds(110);
        _fleetRowSnapTimer!.Start();
    }

    private void FleetRowSnapTick()
    {
        if (_page != "舰队" || _fleetRowsScrollViewer is not { IsLoaded: true } scroll || _fleetDriveTransitionInProgress)
        {
            _fleetRowSnapTimer?.Stop();
            _fleetRowSnapAnimating = false;
            return;
        }

        var now = DateTime.UtcNow;
        if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed ||
            scroll.IsMouseCaptureWithin || scroll.IsStylusCaptureWithin)
        {
            _fleetRowSnapAnimating = false;
            _fleetRowSnapDeadlineUtc = now.AddMilliseconds(110);
            return;
        }
        if (!_fleetRowSnapAnimating)
        {
            if (now < _fleetRowSnapDeadlineUtc) return;
            var nearest = double.NaN;
            var nearestDistance = double.PositiveInfinity;
            foreach (var row in _fleetRowsPanel?.Children.OfType<FrameworkElement>() ?? [])
            {
                try
                {
                    var y = row.TransformToAncestor(scroll).Transform(new Point(0, 0)).Y;
                    var candidate = Math.Clamp(scroll.VerticalOffset + y, 0, scroll.ScrollableHeight);
                    // Never undo the user's last scroll by pulling back to the
                    // edge they just left; settle only farther in that direction.
                    if (_fleetRowSnapDirection != 0 && Math.Sign(candidate - scroll.VerticalOffset) != _fleetRowSnapDirection)
                        continue;
                    var distance = Math.Abs(candidate - scroll.VerticalOffset);
                    if (distance < nearestDistance) { nearestDistance = distance; nearest = candidate; }
                }
                catch (InvalidOperationException) { }
            }
            // A small forward-only finish after input stops, rather than a
            // strong attraction that can consume an entire wheel increment.
            if (!double.IsFinite(nearest) || nearestDistance < 2 || nearestDistance > 28)
            {
                _fleetRowSnapTimer?.Stop();
                return;
            }

            _fleetRowSnapAnimating = true;
            _fleetRowSnapStartedUtc = now;
            _fleetRowSnapStartOffset = scroll.VerticalOffset;
            _fleetRowSnapTargetOffset = nearest;
            _fleetRowSnapDurationMs = Math.Clamp(100 + nearestDistance * 1.15, 110, 160);
            return;
        }

        var progress = Math.Clamp((now - _fleetRowSnapStartedUtc).TotalMilliseconds / _fleetRowSnapDurationMs, 0, 1);
        // Zero velocity/acceleration at both ends avoids the large first-frame
        // step of the previous 74ms ease-out and still finishes decisively.
        var eased = progress * progress * progress * (10 + progress * (-15 + 6 * progress));
        var offset = _fleetRowSnapStartOffset + (_fleetRowSnapTargetOffset - _fleetRowSnapStartOffset) * eased;
        _fleetRowSnapExpectedOffset = progress >= 1 ? _fleetRowSnapTargetOffset : offset;
        _fleetApplyingSnapOffset = true;
        try { scroll.ScrollToVerticalOffset(_fleetRowSnapExpectedOffset); }
        finally { _fleetApplyingSnapOffset = false; }
        if (progress >= 1)
        {
            _fleetRowSnapAnimating = false;
            _fleetRowSnapTimer?.Stop();
        }
    }

    private static readonly FontFamily FleetChineseFont = StarCitizenFleetManager.Resources.InterfaceTypography.InterfaceFamily;
    private static bool ContainsChinese(string? value) => value?.Any(c => c is >= '\u3400' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF') == true;

    private static void ApplyFleetTypography(DependencyObject root)
    {
        var pending = new Stack<DependencyObject>();
        var visited = new HashSet<DependencyObject>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current)) continue;
            if (current is TextBlock text)
            {
                text.FontWeight = FontWeights.Bold;
                // Route Chinese through the same bundled interface font, without old
                // per-page system-font overrides. Preserve Latin runs.
                foreach (var inline in text.Inlines)
                {
                    inline.FontWeight = inline is Run nativeRun && ContainsChinese(nativeRun.Text) ? FontWeights.Bold : FontWeights.ExtraBold;
                    if (inline is Run run && ContainsChinese(run.Text)) run.FontFamily = FleetChineseFont;
                }
            }
            else if (current is TextElement textElement)
            {
                textElement.FontWeight = textElement is Run run && ContainsChinese(run.Text) ? FontWeights.Bold : FontWeights.ExtraBold;
            }
            else if (current is Control control)
            {
                control.FontWeight = FontWeights.Bold;
                if (control is ContentControl { Content: string caption } && ContainsChinese(caption))
                    control.FontFamily = FleetChineseFont;
                else if (control is TextBox) control.FontFamily = FleetChineseFont;
            }
            if (current is Visual || current is Visual3D)
            {
                var count = VisualTreeHelper.GetChildrenCount(current);
                for (var i = 0; i < count; i++) pending.Push(VisualTreeHelper.GetChild(current, i));
            }
            foreach (var child in LogicalTreeHelper.GetChildren(current).OfType<DependencyObject>()) pending.Push(child);
        }
    }

    private static int LevenshteinDistance(string left, string right)
    {
        if (Math.Abs(left.Length - right.Length) > 2) return 3;
        var previous = Enumerable.Range(0, right.Length + 1).ToArray();
        var current = new int[right.Length + 1];
        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[right.Length];
    }
    private Border BuildFleetViewSwitcher()
    {
        const double segmentWidth = 36;
        var selectedIndex = _fleetViewMode == "列表" ? 1 : 0;
        var fromIndex = (_fleetViewTransitionFrom ?? _fleetViewMode) == "列表" ? 1 : 0;
        var indicatorTransform = new TranslateTransform(fromIndex * segmentWidth, 0);
        var indicator = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(2, 0, 0, 0),
            Background = NavigationHoverBrush(), BorderBrush = Line,
            BorderThickness = new Thickness(.7),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = indicatorTransform, IsHitTestVisible = false
        };
        var segments = new Grid { Width = segmentWidth * 2, Height = 36, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(segmentWidth) });
        segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(segmentWidth) });
        segments.Children.Add(indicator);
        foreach (var (mode, glyph, tip, index) in new[]
        {
            ("卡片", "M1,1 L7,1 L7,7 L1,7 Z M10,1 L16,1 L16,7 L10,7 Z M1,10 L7,10 L7,16 L1,16 Z M10,10 L16,10 L16,16 L10,16 Z", "卡片展示", 0),
            ("列表", "M1,3 L3,3 M6,3 L16,3 M1,8.5 L3,8.5 M6,8.5 L16,8.5 M1,14 L3,14 M6,14 L16,14", "列表展示", 1)
        })
        {
            var isSelected = selectedIndex == index;
            var button = new Button
            {
                ToolTip = tip, Style = (Style)FindResource("FleetViewModeButtonStyle"),
                Width = segmentWidth, Height = 36, Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = 16, FontWeight = FontWeights.ExtraBold,
                Foreground = isSelected ? Accent : Secondary,
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand, Focusable = false, IsTabStop = false
            };
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(glyph), Width = 16, Height = 16, Stretch = Stretch.Uniform,
                StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { Source = button });
            button.Content = icon;
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            AddFleetHoverScale(button, 1.025, .99);
            button.MouseEnter += (_, _) => button.Foreground = Accent;
            button.MouseLeave += (_, _) => button.Foreground = isSelected ? Accent : Secondary;
            button.Click += (_, _) => SetFleetViewMode(mode);
            Grid.SetColumn(button, index);
            segments.Children.Add(button);
        }
        var switcher = new Border
        {
            Width = 82, Height = 42, Padding = new Thickness(3), Margin = new Thickness(0, 0, 8, 8),
            VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(21),
            Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = segments, ToolTip = "切换舰队展示方式"
        };
        if (fromIndex != selectedIndex)
        {
            switcher.Loaded += (_, _) =>
            {
                var slide = new DoubleAnimation(fromIndex * segmentWidth, selectedIndex * segmentWidth, TimeSpan.FromMilliseconds(230))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                Timeline.SetDesiredFrameRate(slide, 60);
                indicatorTransform.BeginAnimation(TranslateTransform.XProperty, slide, HandoffBehavior.SnapshotAndReplace);
            };
        }
        return switcher;
    }
    private UIElement DrivingShipBar()
        => BuildDrivingStatusBar();
    private static string LocationDescription(Ship ship) => (ship.StatusNeedsUpdate ? "上次记录：" : "") + (string.IsNullOrWhiteSpace(ship.Location) ? "未停靠 / 位置未知" : ship.Location);
    private (string Maker, string Title, string English) FleetShipNames(Ship ship)
    {
        var catalog = _shipCatalog.FirstOrDefault(entry => entry.Id == ship.ModelId)
            ?? _shipCatalog.FirstOrDefault(entry =>
                (!string.IsNullOrWhiteSpace(ship.ModelNameEnglish) && entry.NameEnglish.Equals(ship.ModelNameEnglish, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(ship.Model) && (entry.NameEnglish.Equals(ship.Model, StringComparison.OrdinalIgnoreCase) || entry.NameChinese.Equals(ship.Model, StringComparison.OrdinalIgnoreCase))));
        static string Clean(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim() == "未提供中文名" ? "" : value.Trim();
        var chinese = Clean(catalog?.NameChinese); var english = Clean(catalog?.NameEnglish);
        if (chinese.Length == 0) chinese = Clean(ship.ModelNameChinese);
        if (english.Length == 0) english = Clean(ship.ModelNameEnglish);
        var title = new[] { chinese, english, Clean(ship.Model), Clean(ship.Name) }.FirstOrDefault(value => value.Length > 0) ?? "未命名舰船";
        var subtitle = english.Equals(title, StringComparison.OrdinalIgnoreCase) ? "" : english;
        var manufacturer = Clean(catalog?.Manufacturer);
        if (manufacturer.Length == 0) manufacturer = Clean(ship.Manufacturer);
        var maker = FleetManufacturerShortName(manufacturer);
        if (maker.Length == 0 && subtitle.Length > 0) maker = subtitle.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (chinese.Length == 0 || chinese.Equals(english, StringComparison.OrdinalIgnoreCase)) maker = "";
        return (maker, title, subtitle);
    }
    private static string FleetManufacturerShortName(string manufacturer) => manufacturer switch
    {
        "埃斯佩里亚" => "ESPERIA", "奥波亚" => "APOA", "巴努" => "BANU", "德雷克行星际" => "DRAKE",
        "盖塔克制造" => "GATAC", "灰市" => "GREYCAT", "克鲁格星际" => "KRUGER", "联合外域" => "CO",
        "罗伯茨航天工业" => "RSI", "南船座宇航" => "ARGO", "起源跃动" => "ORIGIN", "圣盾动力" => "AEGIS",
        "十字军工业" => "CRUSADER", "铁砧航天" => "ANVIL", "瓦杜尔部族" => "VANDUUL", "未来" => "MIRAI",
        "武藏株式会社" => "MISC", _ => ""
    };
    private TextBlock FleetNameLine(Ship ship, double titleSize)
    {
        var names = FleetShipNames(ship);
        var line = new CrispTextBlock { FontSize = titleSize, FontWeight = FontWeights.ExtraBold, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (names.Maker.Length > 0)
        {
            // Make the manufacturer read as the model's visual signature while preserving
            // the established single-line manufacturer + localized model layout.
            line.Inlines.Add(new Run(names.Maker + " ") { FontSize = Math.Max(20, titleSize + 1), FontStyle = FontStyles.Italic, FontWeight = FontWeights.ExtraBold, Foreground = Brush(ThemeColor("#D0B778", "#B77C96", "#91B4C9", "#555A60", "#FF747A")) });
        }
        line.Inlines.Add(new Run(names.Title) { FontSize = titleSize, FontWeight = FontWeights.ExtraBold, Foreground = Primary });
        return line;
    }
    private string FleetCompactStatusText(Ship ship)
    {
        if (ship.StatusNeedsUpdate || ship.Status.ConfirmedAt is null) return "待更新";
        if (FleetManagement.IsOverdue(ship, DateTimeOffset.UtcNow)) return "需复核";
        return ship.Status.Availability switch
        {
            Availability.Available => "可用", Availability.ClaimPending => "待索赔",
            Availability.Destroyed => "损毁", _ => "状态未知"
        };
    }
    private string FleetCompactStatusColor(Ship ship)
    {
        if (ship.StatusNeedsUpdate || ship.Status.ConfirmedAt is null || FleetManagement.IsOverdue(ship, DateTimeOffset.UtcNow)) return "#C18425";
        return ship.Status.Availability switch
        {
            Availability.Available => "#38D987", Availability.ClaimPending => "#B17A25",
            Availability.Destroyed => "#B5535B", _ => "#778494"
        };
    }
    private static string FleetAvailabilityText(Availability availability) => availability switch
    {
        Availability.Available => "可用", Availability.ClaimPending => "待索赔",
        Availability.Destroyed => "损毁", _ => "状态未知"
    };
    private static string FleetAvailabilityColor(Availability availability) => availability switch
    {
        Availability.Available => "#38D987", Availability.ClaimPending => "#B17A25",
        Availability.Destroyed => "#B5535B", _ => "#778494"
    };
    private (Brush Background, Brush Foreground, Brush Border) FleetSemanticColors(string color)
    {
        if (string.Equals(color, "#38D987", StringComparison.OrdinalIgnoreCase))
        {
            return IsDarkTheme
                ? (Brush("#183B2E"), Brush("#8BFFC0"), Brush("#3EDC91"))
                : (Brush("#D8FBE5"), Brush("#12683D"), Brush("#8BDDA9"));
        }
        var signal = ColorOf(color);
        if (IsDarkTheme)
        {
            return (new SolidColorBrush(Mix(Panel.Color, signal, .34)),
                new SolidColorBrush(Mix(signal, Colors.White, .42)),
                new SolidColorBrush(Mix(Panel.Color, signal, .58)));
        }
        return (new SolidColorBrush(Mix(signal, Colors.White, .84)),
            new SolidColorBrush(Mix(signal, Color.FromRgb(28, 37, 48), .14)),
            new SolidColorBrush(Mix(signal, Colors.White, .66)));
    }
    private Border FleetStatusBadge(string text, string color, out TextBlock label, string? toolTip = null, DateTimeOffset? destroyedAt = null)
    {
        var colors = FleetSemanticColors(color);
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 7, Height = 7, Fill = Brush(color),
            Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            Tag = text, SnapsToDevicePixels = true
        };
        label = Text(text, 13, colors.Foreground, true);
        label.FontWeight = FontWeights.ExtraBold;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextWrapping = TextWrapping.NoWrap;
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(dot); content.Children.Add(label);
        var badge = new Border
        {
            Child = content, Background = colors.Background, BorderBrush = colors.Border,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(9, 4, 10, 4), Margin = new Thickness(0, 2, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = toolTip ?? text,
            SnapsToDevicePixels = true
        };
        ApplyAvailabilityBadgeEffect(badge, text, color);
        StartAvailabilityPulse(dot, text, destroyedAt);
        return badge;
    }
    private void ApplyAvailabilityBadgeEffect(Border badge, string status, string color)
    {
        var (glow, opacity) = status switch
        {
            "可用" => ("#43F39A", .48),
            "待索赔" => ("#FFC45C", .68),
            "损毁" => ("#FF6671", .78),
            _ => ("#000000", 0d)
        };
        badge.Effect = opacity <= 0 ? null : new DropShadowEffect
        {
            Color = ColorOf(glow), BlurRadius = status == "可用" ? 11 : 13,
            ShadowDepth = 0, Opacity = opacity, RenderingBias = RenderingBias.Performance
        };
    }
    private static void StartAvailabilityPulse(System.Windows.Shapes.Ellipse dot, string status, DateTimeOffset? destroyedAt)
    {
        dot.BeginAnimation(UIElement.OpacityProperty, null);
        if (status == "待索赔")
        {
            dot.Opacity = 1;
            dot.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.4, 1, TimeSpan.FromSeconds(1.45))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            return;
        }
        if (status != "损毁") { dot.Opacity = 1; return; }

        var pulse = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMinutes(1), FillBehavior = FillBehavior.HoldEnd };
        var intervals = new[] { 5.2, 4.8, 4.4, 4.0, 3.6, 3.2, 2.9, 2.6, 2.3, 2.0, 1.8, 1.6, 1.4, 1.2, 1.0, .9, .8, .7 };
        var time = 0d;
        pulse.KeyFrames.Add(new LinearDoubleKeyFrame(.36, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        var i = 0;
        while (time < 59.8)
        {
            var interval = intervals[Math.Min(i / 2, intervals.Length - 1)];
            time = Math.Min(60, time + interval * .5);
            pulse.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time))));
            if (time < 60)
            {
                time = Math.Min(60, time + interval * .5);
                pulse.KeyFrames.Add(new LinearDoubleKeyFrame(.36, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time))));
            }
            i++;
        }
        dot.Opacity = .36;
        var clock = (AnimationClock)pulse.CreateClock(true);
        dot.ApplyAnimationClock(UIElement.OpacityProperty, clock);
        clock.Controller?.Begin();
        var elapsed = destroyedAt is { } started ? Math.Clamp((DateTimeOffset.UtcNow - started).TotalSeconds, 0, 59.99) : 0;
        if (elapsed > 0) clock.Controller?.Seek(TimeSpan.FromSeconds(elapsed), TimeSeekOrigin.BeginTime);
    }
    private void RefreshFleetConfidenceLabel(Ship ship, TextBlock label)
    {
        var fullText = FleetManagement.Confidence(ship, DateTimeOffset.UtcNow);
        if (Equals(label.Tag, "fleet-availability"))
        {
            var availabilityColor = FleetAvailabilityColor(ship.Status.Availability);
            var availabilityColors = FleetSemanticColors(availabilityColor);
            label.Text = FleetAvailabilityText(ship.Status.Availability);
            label.Foreground = availabilityColors.Foreground;
            if (label.Parent is StackPanel availabilityContent && availabilityContent.Parent is Border availabilityBadge)
            {
                availabilityBadge.Background = availabilityColors.Background;
                availabilityBadge.BorderBrush = availabilityColors.Border;
                availabilityBadge.ToolTip = $"{label.Text} · {fullText} · 点击快速修改";
                if (availabilityContent.Children.OfType<System.Windows.Shapes.Ellipse>().FirstOrDefault() is { } dot) dot.Fill = Brush(availabilityColor);
                ApplyAvailabilityBadgeEffect(availabilityBadge, label.Text, availabilityColor);
                if (availabilityContent.Children.OfType<System.Windows.Shapes.Ellipse>().FirstOrDefault() is { } availabilityDot &&
                    !string.Equals(availabilityDot.Tag as string, label.Text, StringComparison.Ordinal))
                {
                    availabilityDot.Tag = label.Text;
                    StartAvailabilityPulse(availabilityDot, label.Text, ship.Status.DestroyedAt);
                }
            }
            return;
        }
        if (!Equals(label.Tag, "fleet-card"))
        {
            label.Text = fullText;
            label.Foreground = FleetConfidenceBrush(ship);
            return;
        }
        var color = FleetCompactStatusColor(ship);
        var colors = FleetSemanticColors(color);
        label.Text = FleetCompactStatusText(ship);
        label.Foreground = colors.Foreground;
        label.ToolTip = fullText;
        if (label.Parent is StackPanel content && content.Parent is Border badge)
        {
            badge.Background = colors.Background;
            badge.BorderBrush = colors.Border;
            ApplyAvailabilityBadgeEffect(badge, label.Text, color);
            badge.ToolTip = fullText;
            if (content.Children.OfType<System.Windows.Shapes.Ellipse>().FirstOrDefault() is { } dot)
            {
                dot.Fill = Brush(color);
                if (!string.Equals(dot.Tag as string, label.Text, StringComparison.Ordinal))
                {
                    dot.Tag = label.Text;
                    StartAvailabilityPulse(dot, label.Text, ship.Status.DestroyedAt);
                }
            }
        }
    }
    private WrapPanel FleetStateLine(Ship ship)
    {
        var line = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var availabilityColor = FleetAvailabilityColor(ship.Status.Availability);
        var availability = FleetStatusBadge(FleetAvailabilityText(ship.Status.Availability), availabilityColor, out var availabilityLabel,
            $"{FleetAvailabilityText(ship.Status.Availability)} · 点击快速修改", ship.Status.DestroyedAt);
        availabilityLabel.Tag = "fleet-availability";
        _fleetConfidenceLabels.Add((ship, availabilityLabel));
        var availabilityButton = FleetCapsuleButton(availability,
            $"点击快速调整可用状态 · 当前：{FleetAvailabilityText(ship.Status.Availability)}", Brush(availabilityColor));
        availabilityButton.Click += (_, _) => ShowQuickAvailabilityPopup(ship, availabilityButton);
        line.Children.Add(availabilityButton);
        var freshness = FleetCompactStatusText(ship);
        if (freshness is "待更新" or "需复核")
        {
            var confidence = FleetStatusBadge(freshness, FleetCompactStatusColor(ship), out var confidenceLabel,
                FleetManagement.Confidence(ship, DateTimeOffset.UtcNow));
            confidenceLabel.Tag = "fleet-card";
            _fleetConfidenceLabels.Add((ship, confidenceLabel));
            line.Children.Add(confidence);
        }
        if (ship.IsDriving) line.Children.Add(FleetStatusBadge("驾驶中", "#43896E", out _));
        return line;
    }
    private Button FleetCapsuleButton(Border capsule, string tooltip, Brush hoverBrush)
    {
        // The hit target owns the outside spacing; hover/pressed layers then match
        // the capsule edge exactly instead of being offset by the Border's margin.
        var outsideMargin = capsule.Margin;
        var capsuleRadius = capsule.CornerRadius;
        capsule.Margin = new Thickness(0);
        var root = new FrameworkElementFactory(typeof(Grid));
        // The soft edge belongs to a separate silhouette. Applying an Effect to
        // the populated capsule rasterizes the text together with its shadow.
        if (capsule.Effect is DropShadowEffect shadow && shadow.BlurRadius <= 4.5)
        {
            var glow = new FrameworkElementFactory(typeof(Border));
            glow.SetValue(Border.CornerRadiusProperty, capsuleRadius);
            glow.SetValue(Border.BackgroundProperty, capsule.Background);
            glow.SetValue(Border.BorderBrushProperty, capsule.BorderBrush);
            glow.SetValue(Border.BorderThicknessProperty, capsule.BorderThickness);
            glow.SetValue(UIElement.EffectProperty, shadow.CloneCurrentValue());
            glow.SetValue(UIElement.IsHitTestVisibleProperty, false);
            root.AppendChild(glow);
            capsule.Effect = null;
        }
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(RenderOptions.ClearTypeHintProperty, ClearTypeHint.Enabled);
        content.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        content.SetValue(ContentPresenter.SnapsToDevicePixelsProperty, true);
        root.AppendChild(content);
        var pressed = new FrameworkElementFactory(typeof(Border));
        pressed.Name = "PressedTint";
        pressed.SetValue(Border.CornerRadiusProperty, capsuleRadius);
        pressed.SetValue(Border.BackgroundProperty, OverlayTint(hoverBrush, 42));
        pressed.SetValue(UIElement.OpacityProperty, 0d);
        pressed.SetValue(UIElement.IsHitTestVisibleProperty, false);
        root.AppendChild(pressed);
        var edge = new FrameworkElementFactory(typeof(Border));
        edge.Name = "HoverEdge";
        edge.SetValue(Border.CornerRadiusProperty, capsuleRadius);
        edge.SetValue(Border.BorderBrushProperty, OverlayTint(hoverBrush, 220));
        edge.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        edge.SetValue(UIElement.OpacityProperty, 0d);
        edge.SetValue(UIElement.IsHitTestVisibleProperty, false);
        root.AppendChild(edge);
        var button = new Button
        {
            Content = capsule, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(0), Margin = outsideMargin, ToolTip = tooltip,
            Cursor = System.Windows.Input.Cursors.Hand, FocusVisualStyle = null,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = root },
            SnapsToDevicePixels = true, UseLayoutRounding = true
        };
        System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
        void AnimateNamed(string name, double value, int milliseconds)
        {
            if (button.Template.FindName(name, button) is UIElement layer)
                layer.BeginAnimation(OpacityProperty, new DoubleAnimation(value, TimeSpan.FromMilliseconds(milliseconds))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        button.MouseEnter += (_, _) => AnimateNamed("HoverEdge", .94, 115);
        button.MouseLeave += (_, _) => { AnimateNamed("HoverEdge", 0, 135); AnimateNamed("PressedTint", 0, 90); };
        button.PreviewMouseLeftButtonDown += (_, _) => AnimateNamed("PressedTint", .72, 55);
        button.PreviewMouseLeftButtonUp += (_, _) => AnimateNamed("PressedTint", 0, 95);
        return button;
    }
    private void ShowQuickLocationPopup(Ship ship, Button target)
    {
        var choices = _locations.Entries
            .OrderByDescending(location => location.UsageHistory.Count)
            .ThenByDescending(location => location.UsageHistory.Count == 0 ? DateTime.MinValue : location.UsageHistory.Max())
            .ThenBy(location => location.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(location => (location.DisplayName, location.StorageName))
            .Where(location => !string.IsNullOrWhiteSpace(location.StorageName))
            .DistinctBy(location => location.StorageName, StringComparer.OrdinalIgnoreCase)
            .Take(3).ToList();
        var body = new StackPanel();
        body.Children.Add(Text("选择常用地点", 13, Primary, true));
        body.Children.Add(Text($"当前：{(string.IsNullOrWhiteSpace(ship.Location) ? "未知 / 未停靠" : ship.Location)}", 11, Muted));
        var options = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-2, 5, -2, 0) };
        void AddChoice(string label, string value)
        {
            var active = string.Equals(ship.Location?.Trim(), value, StringComparison.OrdinalIgnoreCase);
            var option = FleetOperationButton(label, active ? Brush(ThemeSurface("#29485D", "#E6F3FA")) : Panel,
                Primary, active ? Brush(ThemeColor("#4783E1", "#77A6CA", "#6FA9B8", "#73787E", "#E5484D")) : Line,
                Brush(ThemeSurface("#29485D", "#E8F2FC")), Brush(ThemeSurface("#1C3B50", "#DCEAF7")), 180);
            option.HorizontalAlignment = HorizontalAlignment.Stretch;
            option.HorizontalContentAlignment = HorizontalAlignment.Left;
            option.MinWidth = 0; option.Height = 34; option.Padding = new Thickness(8, 4, 7, 4);
            option.Margin = new Thickness(2); option.FontSize = 12;
            if (!string.IsNullOrWhiteSpace(value)) option.ToolTip = value;
            option.Click += async (_, _) =>
            {
                if (_fleetQuickPopup is { } open) open.IsOpen = false;
                await RunFleetOperationAsync(async () =>
                {
                    ship.Location = value;
                    ship.LocationConfirmedAt = string.IsNullOrWhiteSpace(value) ? null : DateTimeOffset.UtcNow;
                    ship.ModifiedAt = DateTime.Now;
                    if (await PersistFleetAsync())
                    {
                        RefreshFleetDrivingState();
                        ShowNotificationBubble(string.IsNullOrWhiteSpace(value)
                            ? $"{ship.Name} · 已清除停放地点"
                            : $"{ship.Name} · 地点已确认，停放计时已重置", NotificationTone.Success);
                    }
                });
            };
            options.Children.Add(option);
        }
        foreach (var choice in choices) AddChoice(choice.DisplayName, choice.StorageName);
        AddChoice("未知 / 未停靠", "");
        if (choices.Count == 0) body.Children.Add(Text("常用地点中还没有可选地点。", 11, Muted));
        body.Children.Add(options);
        OpenFleetQuickPopup(target, body, 252);
    }
    private void ShowQuickAvailabilityPopup(Ship ship, Button target)
    {
        var body = new StackPanel();
        body.Children.Add(Text("快速修改可用状态", 13, Primary, true));
        body.Children.Add(Text("损毁与待索赔会同步联动船体和弹量。", 11, Muted));
        var options = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-3, 5, -3, -3) };
        var values = new[] { Availability.Available, Availability.ClaimPending, Availability.Destroyed, Availability.Unknown };
        foreach (var value in values)
        {
            if (value == Availability.Unknown && ShipStatusRules.IsUnavailable(ship.Status)) continue;
            var active = value == ship.Status.Availability;
            var semanticColor = value switch
            {
                Availability.Available => "#258B65", Availability.ClaimPending => "#B17A25",
                Availability.Destroyed => "#B5535B", _ => "#778494"
            };
            var caption = value switch
            {
                Availability.Available => "可用",
                Availability.ClaimPending => "待索赔",
                Availability.Destroyed => "损毁",
                _ => "未知"
            };
            var option = FleetOperationButton(caption, active ? Brush(ThemeSurface("#29485D", "#E6F3FA")) : Panel,
                Brush(semanticColor), active ? Brush(semanticColor) : Line,
                Brush(ThemeSurface("#29485D", "#E8F2FC")), Brush(ThemeSurface("#1C3B50", "#DCEAF7")), 180);
            option.HorizontalAlignment = HorizontalAlignment.Stretch;
            option.HorizontalContentAlignment = HorizontalAlignment.Center;
            option.MinWidth = 0; option.Height = 36; option.Padding = new Thickness(4);
            option.Margin = new Thickness(3); option.FontSize = 12;
            option.ToolTip = value == Availability.Available && ship.Status.Availability == Availability.ClaimPending
                ? "确认索赔完成并设为可用" : value == Availability.Available && ShipStatusRules.IsUnavailable(ship.Status)
                    ? "普通修复后设为可用" : caption;
            option.Click += async (_, _) =>
            {
                if (_fleetQuickPopup is { } open) open.IsOpen = false;
                await RunFleetOperationAsync(async () =>
                {
                    var previousStatus = ship.Status.Copy();
                    var wasDriving = ship.IsDriving;
                    var drivingStartedAt = ship.DrivingBeganAtUtc ?? ship.DrivingStartedAtUtc;
                    var previousNeedsUpdate = ship.StatusNeedsUpdate;
                    var previousPendingSince = ship.StatusNeedsUpdateSince;
                    var previousModifiedAt = ship.ModifiedAt;
                    var needsFreshnessConfirmation = previousNeedsUpdate || previousStatus.ConfirmedAt is null || FleetManagement.IsOverdue(ship, DateTimeOffset.UtcNow);
                    var next = ship.Status.Copy();
                    ShipStatusRules.SetAvailability(next, value);
                    ship.Status = next;
                    if (ShipStatusRules.IsUnavailable(next)) ship.IsDriving = false;
                    FleetManagement.ConfirmQuickStatusEdit(ship, DateTimeOffset.UtcNow);
                    if (await PersistFleetAsync())
                    {
                        RefreshFleetDrivingState();
                        if (!SameNotificationStatus(previousStatus, ship.Status))
                            ShowNotificationBubble($"{ship.Name} · {FleetManagement.AvailabilityText(ship.Status.Availability)}", NotificationTone.StateChange);
                        else if (needsFreshnessConfirmation)
                            ShowNotificationBubble($"{ship.Name} · 状态已确认", NotificationTone.Success);
                        if (wasDriving && !ship.IsDriving) NotifyDrivingEnded(ship, drivingStartedAt);
                    }
                    else
                    {
                        ship.Status.ConfirmedAt = previousStatus.ConfirmedAt;
                        ship.StatusNeedsUpdate = previousNeedsUpdate;
                        ship.StatusNeedsUpdateSince = previousPendingSince;
                        ship.ModifiedAt = previousModifiedAt;
                    }
                });
            };
            options.Children.Add(option);
        }
        body.Children.Add(options);
        OpenFleetQuickPopup(target, body, 258);
    }
    private Button FleetQuickStateOption(Ship ship, string caption, bool active, string semanticColor, Func<ShipStatus, string> apply)
    {
        var option = FleetOperationButton(caption, active ? Brush(ThemeSurface("#29485D", "#E6F3FA")) : Panel,
            Brush(semanticColor), active ? Brush(semanticColor) : Line,
            Brush(ThemeSurface("#29485D", "#E8F2FC")), Brush(ThemeSurface("#1C3B50", "#DCEAF7")), 180, hoverScale: 1);
        option.HorizontalAlignment = HorizontalAlignment.Stretch;
        option.HorizontalContentAlignment = HorizontalAlignment.Center;
        option.MinWidth = 0; option.Height = 36; option.Padding = new Thickness(4);
        option.Margin = new Thickness(3); option.FontSize = 12;
        option.Click += async (_, _) =>
        {
            if (_fleetQuickPopup is { } open) open.IsOpen = false;
            await RunFleetOperationAsync(async () =>
            {
                var previousStatus = ship.Status.Copy();
                var wasDriving = ship.IsDriving;
                var drivingStartedAt = ship.DrivingBeganAtUtc ?? ship.DrivingStartedAtUtc;
                var previousNeedsUpdate = ship.StatusNeedsUpdate;
                var previousPendingSince = ship.StatusNeedsUpdateSince;
                var previousModifiedAt = ship.ModifiedAt;
                var needsFreshnessConfirmation = previousNeedsUpdate || previousStatus.ConfirmedAt is null || FleetManagement.IsOverdue(ship, DateTimeOffset.UtcNow);
                var next = ship.Status.Copy();
                var message = apply(next);
                ship.Status = next;
                if (ShipStatusRules.IsUnavailable(next)) ship.IsDriving = false;
                FleetManagement.ConfirmQuickStatusEdit(ship, DateTimeOffset.UtcNow);
                if (await PersistFleetAsync())
                {
                    RefreshFleetDrivingState();
                    if (!SameNotificationStatus(previousStatus, ship.Status))
                        ShowNotificationBubble($"{ship.Name} · {message}", NotificationTone.StateChange);
                    else if (needsFreshnessConfirmation)
                        ShowNotificationBubble($"{ship.Name} · 状态已确认", NotificationTone.Success);
                    if (wasDriving && !ship.IsDriving) NotifyDrivingEnded(ship, drivingStartedAt);
                }
                else
                {
                    ship.Status.ConfirmedAt = previousStatus.ConfirmedAt;
                    ship.StatusNeedsUpdate = previousNeedsUpdate;
                    ship.StatusNeedsUpdateSince = previousPendingSince;
                    ship.ModifiedAt = previousModifiedAt;
                }
            });
        };
        return option;
    }
    private void ShowQuickSupplyPopup(Ship ship, bool missiles, Button target)
    {
        var label = missiles ? "导弹" : "实弹";
        var current = missiles ? ship.Status.Missiles : ship.Status.Ammunition;
        var body = new StackPanel();
        body.Children.Add(Text($"快速修改{label}状态", 13, Primary, true));
        body.Children.Add(Text($"当前：{FleetManagement.SupplyText(current)}", 11, Muted));
        if (ShipStatusRules.IsUnavailable(ship.Status))
        {
            var lockedNote = Text("舰船损毁或待索赔时，弹量由状态规则锁定为耗尽。", 11, Muted);
            lockedNote.Margin = new Thickness(0, 7, 0, 0); lockedNote.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(lockedNote);
        }
        else
        {
            var options = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-3, 5, -3, -3) };
            foreach (var value in new[] { SupplyLevel.Unknown, SupplyLevel.Full, SupplyLevel.Partial, SupplyLevel.Empty })
            {
                var caption = FleetManagement.SupplyText(value);
                var color = value switch { SupplyLevel.Full => "#258B65", SupplyLevel.Partial => "#B17A25", SupplyLevel.Empty => "#B5535B", _ => "#778494" };
                options.Children.Add(FleetQuickStateOption(ship, caption, current == value, color,
                    state => ShipStatusRules.SetSupply(state, value, missiles)));
            }
            body.Children.Add(options);
        }
        OpenFleetQuickPopup(target, body, 250);
    }
    private void ShowQuickHullPopup(Ship ship, Button target)
    {
        var current = ship.Status.Hull;
        var body = new StackPanel();
        body.Children.Add(Text("快速修改船体状态", 13, Primary, true));
        body.Children.Add(Text($"当前：{FleetManagement.HullText(ship.Status)}", 11, Muted));
        var options = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-3, 5, -3, -3) };
        if (ShipStatusRules.IsUnavailable(ship.Status))
        {
            var lockedNote = Text("损毁或待索赔期间不能单独恢复船体。", 11, Muted);
            lockedNote.Margin = new Thickness(0, 0, 0, 5); lockedNote.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(lockedNote);
            options.Children.Add(FleetQuickStateOption(ship, "损毁", current == HullCondition.Destroyed, "#B5535B",
                state => ShipStatusRules.SetHull(state, HullCondition.Destroyed)));
        }
        else
        {
            foreach (var value in new[] { HullCondition.Unknown, HullCondition.Intact, HullCondition.Damaged, HullCondition.Destroyed })
            {
                var caption = value switch { HullCondition.Intact => "完好", HullCondition.Damaged => "受损", HullCondition.Destroyed => "损毁", _ => "未知" };
                var color = value switch { HullCondition.Intact => "#258B65", HullCondition.Damaged => "#B17A25", HullCondition.Destroyed => "#B5535B", _ => "#778494" };
                options.Children.Add(FleetQuickStateOption(ship, caption, current == value, color,
                    state => ShipStatusRules.SetHull(state, value)));
            }
        }
        body.Children.Add(options);
        OpenFleetQuickPopup(target, body, 250);
    }
    private void OpenFleetQuickPopup(Button target, UIElement content, double width)
    {
        if (_fleetQuickPopup is { } previous) previous.IsOpen = false;
        var surface = new Border
        {
            Width = width, Padding = new Thickness(12), Background = Panel, BorderBrush = Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = content,
            SnapsToDevicePixels = true, UseLayoutRounding = true
        };
        ApplyFleetTypography(surface);
        var popup = new Popup
        {
            PlacementTarget = target, Placement = PlacementMode.Bottom,
            HorizontalOffset = -8, VerticalOffset = 5,
            Child = surface, AllowsTransparency = true, StaysOpen = false,
            PopupAnimation = PopupAnimation.None, Focusable = false
        };
        surface.Opacity = 0;
        surface.RenderTransformOrigin = new Point(.5, 0);
        var popupScale = new ScaleTransform(.94, .94);
        surface.RenderTransform = popupScale;
        popup.Opened += (_, _) =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            surface.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(135)) { EasingFunction = ease });
            popupScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(.94, 1, TimeSpan.FromMilliseconds(175)) { EasingFunction = ease });
            popupScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.94, 1, TimeSpan.FromMilliseconds(175)) { EasingFunction = ease });
        };
        popup.Closed += (_, _) => { if (ReferenceEquals(_fleetQuickPopup, popup)) _fleetQuickPopup = null; };
        _fleetQuickPopup = popup;
        popup.IsOpen = true;
    }
    private WrapPanel FleetMetricsLine(Ship ship, bool compact)
    {
        var location = string.IsNullOrWhiteSpace(ship.Location) ? "未知" : ship.StatusNeedsUpdate ? "上次记录：" + ship.Location.Trim() : ship.Location.Trim();
        var pills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        pills.Children.Add(FleetMetricPill("位置", location, FleetMetricValueColor("位置", location), compact, ship));
        var missiles = FleetManagement.SupplyText(ship.Status.Missiles);
        pills.Children.Add(FleetMetricPill("导弹", missiles, FleetMetricValueColor("导弹", missiles), compact, ship));
        var ammunition = FleetManagement.SupplyText(ship.Status.Ammunition);
        pills.Children.Add(FleetMetricPill("实弹", ammunition, FleetMetricValueColor("实弹", ammunition), compact, ship));
        var hull = FleetManagement.HullText(ship.Status);
        pills.Children.Add(FleetMetricPill("船体", hull, FleetMetricValueColor("船体", hull), compact, ship));
        pills.Children.Add(FleetDrivingDurationPill(ship, compact));
        if (ship.IsDriving) pills.Children.Add(FleetDrivingDurationPill(ship, compact, current: true));
        return pills;
    }
    private static TimeSpan CurrentDrivingDuration(Ship ship, DateTimeOffset now) =>
        ship.IsDriving && ship.DrivingStartedAtUtc is { } started && now > started ? now - started : TimeSpan.Zero;

    private FrameworkElement FleetDrivingDurationPill(Ship ship, bool compact, bool current = false, bool readOnly = false, string? titleOverride = null, string? valueOverride = null)
    {
        var now = DateTimeOffset.UtcNow;
        var title = titleOverride ?? (current ? "当前驾驶时长" : "总驾驶时长");
        var value = Text(valueOverride ?? FormatDrivingDuration(current ? CurrentDrivingDuration(ship, now) : ship.GetDrivingDuration(now), compact), 12, Brush("#21549B"), true);
        value.VerticalAlignment = VerticalAlignment.Center; value.TextWrapping = TextWrapping.NoWrap;
        value.Tag = "fleet-driving-duration";
        if (!readOnly) _fleetDrivingDurationLabels.Add((ship, value, compact, current));
        var text = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var label = Text(title + "：", 12, Brush("#24374E"), true);
        label.TextWrapping = TextWrapping.NoWrap;
        label.VerticalAlignment = VerticalAlignment.Center;
        text.Children.Add(label); text.Children.Add(value);

        // Keep every clock layer in one fixed drawing space. Fractional badge/face
        // dimensions previously rounded independently in the compact list.
        var face = new Canvas { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = true, SnapsToDevicePixels = true };
        var dial = new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Fill = Brush("#FAFCFF") };
        Canvas.SetLeft(dial, 1); Canvas.SetTop(dial, 1); face.Children.Add(dial);
        face.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M8,2.9 L8,3.8 M13.1,8 L12.2,8 M8,13.1 L8,12.2 M2.9,8 L3.8,8"),
            Width = 16, Height = 16, Stretch = Stretch.None,
            Stroke = Brush("#8AA9CE"), StrokeThickness = 1, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        });
        face.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M8,5 L8,8 L10.6,9.6"), Width = 16, Height = 16, Stretch = Stretch.None, Stroke = Brush("#24528A"), StrokeThickness = 1.35,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        });
        const double medalSize = 20;
        var medal = new Border
        {
            Width = medalSize, Height = medalSize, CornerRadius = new CornerRadius(medalSize / 2),
            Background = new RadialGradientBrush
            {
                Center = new Point(.32, .23), GradientOrigin = new Point(.29, .19), RadiusX = .92, RadiusY = .92,
                GradientStops = new GradientStopCollection { new GradientStop(ColorOf("#9EB9D9"), 0), new GradientStop(ColorOf("#6E95C2"), .66), new GradientStop(ColorOf("#426DA5"), 1) }
            },
            BorderBrush = Brush("#A4BEDF"), BorderThickness = new Thickness(1), Child = face, UseLayoutRounding = true, SnapsToDevicePixels = true,
            Margin = new Thickness(0, 0, compact ? 4 : 5, 0), VerticalAlignment = VerticalAlignment.Center
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(medal);
        row.Children.Add(new Border
        {
            Width = 1, Height = compact ? 13 : 14, Background = Brush("#8CACD4"), Opacity = .88,
            Margin = new Thickness(0, 0, compact ? 5 : 6, 0), VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(text);
        var pill = new Border
        {
            Child = row, MinWidth = compact ? 138 : 148, Height = compact ? 27 : 28,
            Background = new LinearGradientBrush(ColorOf("#FAFCFF"), ColorOf("#E5EEFC"), 90),
            BorderBrush = new LinearGradientBrush(ColorOf("#DAE7F8"), ColorOf("#A5C1E8"), 90),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(5, 0, 9, 0),
            Margin = new Thickness(0, 0, 4, compact ? 3 : 4), SnapsToDevicePixels = true, UseLayoutRounding = true,
            Effect = new DropShadowEffect { Color = ColorOf("#A9C4E9"), BlurRadius = compact ? 4 : 4.5, ShadowDepth = 0, Opacity = .2, RenderingBias = RenderingBias.Performance }
        };
        RenderOptions.SetClearTypeHint(pill, ClearTypeHint.Enabled);
        if (readOnly) { pill.ToolTip = null; pill.IsHitTestVisible = false; return pill; }
        var display = FleetCapsuleButton(pill, title + (current ? " · 本次开始驾驶至今 · 仅展示" : " · 所有驾驶记录累计 · 仅展示"), Brush("#6A8FC3"));
        display.Focusable = false; display.IsTabStop = false; display.Cursor = System.Windows.Input.Cursors.Arrow;
        return display;
    }
    private static string FormatDrivingDuration(TimeSpan duration, bool compact)
    {
        var totalMinutes = Math.Max(0, (long)Math.Floor(duration.TotalMinutes));
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (compact) return hours > 0 ? $"{hours}小时{minutes:00}分" : $"{minutes}分钟";
        return hours > 0 ? $"{hours}小时 {minutes:00}分" : $"{minutes}分钟";
    }
    private static string FleetMetricValueColor(string label, string value)
    {
        if (label == "位置") return value is "未知" or "位置未知" ? "#748198" : "#214D9A";
        if (value.Contains("损毁", StringComparison.Ordinal) || value is "耗尽" or "待索赔") return "#C94755";
        if (value.Contains("受损", StringComparison.Ordinal) || value is "部分消耗" or "部分") return "#B57A1C";
        if (value == "满载") return "#149A79";
        if (value == "完好") return "#149A79";
        if (value == "可用") return "#159875";
        if (value.Contains("未知", StringComparison.Ordinal)) return "#7544D7";
        return "#748198";
    }
    private static Brush FleetMetricValueBrush(string label, string value, string color)
    {
        var brush = new SolidColorBrush(ColorOf(color));
        var criticalSupply = (label is "导弹" or "实弹") && value == "耗尽";
        var destroyedHull = label == "船体" && value.Contains("损毁", StringComparison.Ordinal);
        if (criticalSupply || destroyedHull)
        {
            // Keep the pulse on the status value only; use a wider luminance range so exhaustion
            // and destruction read clearly without flashing the pill or its label.
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
            {
                From = ColorOf("#861126"), To = ColorOf("#FF425D"),
                Duration = TimeSpan.FromSeconds(.78), AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }
        return brush;
    }
    private static readonly Lazy<BitmapImage> FleetMissileReference = new(() => LoadFleetMetricReference("FleetMissileReference.png"));
    private static readonly Lazy<BitmapImage> FleetHullReference = new(() => LoadFleetMetricReference("FleetHullReference.png"));

    private static BitmapImage LoadFleetMetricReference(string fileName)
    {
        // Keep the exact silhouettes and highlights from the approved artwork.
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri($"pack://application:,,,/StarCitizenFleetManager;component/Resources/{fileName}");
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private UIElement FleetMetricGlyph(string label, Color medallionColor, string iconAccent)
    {
        if (label is "导弹" or "船体")
        {
            // Transparent circular reference badges fill the existing medallion.
            // Do not nest another smaller circle or independently position fragments.
            var reference = new Image
            {
                Source = label == "导弹" ? FleetMissileReference.Value : FleetHullReference.Value,
                Stretch = Stretch.Uniform, SnapsToDevicePixels = true, UseLayoutRounding = true,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(reference, BitmapScalingMode.HighQuality);
            return reference;
        }
        var glyph = new Canvas
        {
            Width = 18, Height = 18, ClipToBounds = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var white = Brush("#FFFFFF");
        System.Windows.Shapes.Path Silhouette(string data, Brush fill) => new()
        {
            Data = Geometry.Parse(data), Fill = fill, Stretch = Stretch.None,
            SnapsToDevicePixels = true, IsHitTestVisible = false
        };
        if (label == "位置")
        {
            var orbit = new System.Windows.Shapes.Ellipse
            {
                Width = 15, Height = 5, Fill = Brushes.Transparent, Stroke = Brush(iconAccent), StrokeThickness = 1,
                RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(-17)
            };
            Canvas.SetLeft(orbit, 1.5); Canvas.SetTop(orbit, 9.4); glyph.Children.Add(orbit);
            glyph.Children.Add(Silhouette("M9,2 C6.1,2 4.2,4.1 4.2,6.8 C4.2,10 9,14.8 9,14.8 C9,14.8 13.8,10 13.8,6.8 C13.8,4.1 11.9,2 9,2 Z", white));
            var center = new System.Windows.Shapes.Ellipse { Width = 3.2, Height = 3.2, Fill = new SolidColorBrush(medallionColor) };
            Canvas.SetLeft(center, 7.4); Canvas.SetTop(center, 4.1); glyph.Children.Add(center);
            var satellite = new System.Windows.Shapes.Ellipse { Width = 2.2, Height = 2.2, Fill = Brush(iconAccent) };
            Canvas.SetLeft(satellite, 13.6); Canvas.SetTop(satellite, 7.9); glyph.Children.Add(satellite);
        }
        else if (label == "实弹")
        {
            for (var i = 0; i < 3; i++)
            {
                var x = 2.25 + i * 5.15;
                glyph.Children.Add(Silhouette($"M{x + 1.6},3.1 C{x + .55},4.3 {x},5.5 {x},6.8 L{x},13.5 Q{x},14.3 {x + .8},14.3 L{x + 2.4},14.3 Q{x + 3.2},14.3 {x + 3.2},13.5 L{x + 3.2},6.8 C{x + 3.2},5.5 {x + 2.65},4.3 {x + 1.6},3.1 Z", white));
                var band = new System.Windows.Shapes.Rectangle
                {
                    Width = 3.2, Height = 1.1, RadiusX = .35, RadiusY = .35,
                    Fill = Brush(iconAccent), SnapsToDevicePixels = true
                };
                Canvas.SetLeft(band, x); Canvas.SetTop(band, 10.8); glyph.Children.Add(band);
            }
        }
        return glyph;
    }
    private FrameworkElement FleetMetricPill(string label, string value, string color, bool compact = false, Ship? ship = null, bool animateValue = true)
    {
        var fullText = label == "位置" ? value : $"{label}：{value}";
        var palette = label switch
        {
            "位置" => (Top: "#F5FAFF", Bottom: "#DFEDFF", BorderLight: "#D7E9FF", Border: "#91BCFF", MedalTop: "#5D9CF0", MedalBase: "#3B80E5", MedalDeep: "#2864C1", Divider: "#4783E1", Glow: "#77A9F5", Text: "#214B91", IconAccent: "#B8F2FF", Width: 76d),
            "导弹" => (Top: "#FBF9FF", Bottom: "#EFE8FF", BorderLight: "#E6D8FF", Border: "#C7A8FB", MedalTop: "#9469EB", MedalBase: "#7748D6", MedalDeep: "#5C34BB", Divider: "#8456DD", Glow: "#B997F5", Text: "#28233D", IconAccent: "#DFCFFF", Width: 94d),
            "实弹" => (Top: "#F8FFFC", Bottom: "#E2F8F1", BorderLight: "#C8F3E6", Border: "#90E1CB", MedalTop: "#50D0B2", MedalBase: "#28B99A", MedalDeep: "#15997E", Divider: "#35B99A", Glow: "#81E3CB", Text: "#183D38", IconAccent: "#B7F5E5", Width: 98d),
            _ => (Top: "#FFFCF5", Bottom: "#FFF2DA", BorderLight: "#FFEDC6", Border: "#F4CF87", MedalTop: "#DCA64F", MedalBase: "#C7892C", MedalDeep: "#A96B17", Divider: "#C8892A", Glow: "#F0C36D", Text: "#4C351C", IconAccent: "#FFE6AF", Width: 98d)
        };
        var compactValue = label == "船体" && value.StartsWith("受损", StringComparison.Ordinal) ? "受损"
            : value == "部分消耗" ? "部分" : value;
        color = FleetMetricValueColor(label, compactValue);
        var row = new Grid { VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var medallionColor = ColorOf(palette.MedalDeep);
        var medallionBrush = new RadialGradientBrush
        {
            Center = new Point(.32, .23), GradientOrigin = new Point(.29, .19), RadiusX = .92, RadiusY = .92
        };
        medallionBrush.GradientStops.Add(new GradientStop(ColorOf(palette.MedalTop), 0));
        medallionBrush.GradientStops.Add(new GradientStop(ColorOf(palette.MedalBase), .66));
        medallionBrush.GradientStops.Add(new GradientStop(medallionColor, 1));
        var medallionSize = 20d;
        var medallion = new Border
        {
            Width = medallionSize, Height = medallionSize, CornerRadius = new CornerRadius(medallionSize / 2),
            Background = medallionBrush, BorderBrush = Brush(palette.Border), BorderThickness = new Thickness(.45),
            Child = FleetMetricGlyph(label, medallionColor, palette.IconAccent),
            Margin = new Thickness(0, 0, compact ? 4 : 5, 0), VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true
        };
        row.Children.Add(medallion);

        var divider = new Border
        {
            Width = 1, Height = compact ? 13 : 14, Background = Brush(palette.Divider),
            Margin = new Thickness(0, 0, compact ? 5 : 6, 0), VerticalAlignment = VerticalAlignment.Center,
            Opacity = .88, SnapsToDevicePixels = true
        };
        Grid.SetColumn(divider, 1); row.Children.Add(divider);

        var text = new CrispTextBlock
        {
            FontSize = 12, FontFamily = (FontFamily)FindResource("InterfaceFontFamily"),
            FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brush(palette.Text), SnapsToDevicePixels = true
        };
        if (label == "位置") text.Inlines.Add(new Run(compactValue) { Foreground = animateValue ? FleetMetricValueBrush(label, compactValue, color) : Brush(color) });
        else
        {
            text.Inlines.Add(new Run(label + "：") { Foreground = Brush(palette.Text) });
            text.Inlines.Add(new Run(compactValue) { Foreground = animateValue ? FleetMetricValueBrush(label, compactValue, color) : Brush(color) });
        }
        Grid.SetColumn(text, 2); row.Children.Add(text);
        // Alibaba's native Bold at 12 DIP is measured with this window's DPI.
        // Size the capsule from its actual text, rather than carrying forward the
        // rounded font's +8 DIP correction or shrinking dense Chinese glyphs.
        var chromeWidth = medallionSize + (compact ? 4 : 5) + 1 + (compact ? 5 : 6) + 13;
        var displayText = label == "位置" ? compactValue : $"{label}：{compactValue}";
        var textWidth = MeasureInterfaceTextWidth(displayText, 12, FontWeights.Bold);
        var capsuleWidth = Math.Ceiling(Math.Max(compact ? palette.Width : palette.Width * 1.16,
            chromeWidth + textWidth + 2));
        capsuleWidth = Math.Min(capsuleWidth, label == "位置" ? (compact ? 184 : 224) : (compact ? 148 : 168));
        var pill = new Border
        {
            // Card pills mirror the approved wide capsule proportions and keep common values
            // readable; the compact list retains its original density.
            Child = row, Width = capsuleWidth, Height = compact ? 27 : 28, ToolTip = fullText,
            Background = new LinearGradientBrush(ColorOf(palette.Top), ColorOf(palette.Bottom), 90),
            BorderBrush = new LinearGradientBrush(ColorOf(palette.BorderLight), ColorOf(palette.Border), 90),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(5, 0, 6, 0), Margin = new Thickness(0, 0, 4, compact ? 3 : 4),
            SnapsToDevicePixels = true, UseLayoutRounding = true,
            Effect = new DropShadowEffect
            {
                Color = ColorOf(palette.Glow), BlurRadius = compact ? 4 : 4.5, ShadowDepth = 0,
                Opacity = .2, RenderingBias = RenderingBias.Performance
            }
        };
        RenderOptions.SetClearTypeHint(pill, ClearTypeHint.Enabled);
        if (ship is null) return pill;
        var actionColor = label switch { "导弹" => "#8456DD", "实弹" => "#35B99A", "船体" => "#C8892A", _ => "#4783E1" };
        var button = FleetCapsuleButton(pill, $"{fullText} · 点击快速修改", Brush(actionColor));
        button.Click += (_, _) =>
        {
            if (label == "位置") ShowQuickLocationPopup(ship, button);
            else if (label == "导弹") ShowQuickSupplyPopup(ship, true, button);
            else if (label == "实弹") ShowQuickSupplyPopup(ship, false, button);
            else ShowQuickHullPopup(ship, button);
        };
        return button;
    }
    private void RenderShipRows(Panel rows, bool reuseExisting = false, bool applyTypography = true)
    {
        var compact = _fleetViewMode == "列表";
        // The active ship is represented by the dedicated driving bar above the fleet rows.
        // Keep VisibleShips untouched so the normal filter/sort order is restored when it is parked.
        var filteredShips = _vm.VisibleShips.ToList();
        var ships = filteredShips.Where(ship => !ship.IsDriving).ToList();
        var existing = reuseExisting
            ? rows.Children.OfType<FrameworkElement>().Where(card => card.Tag is Guid)
                .ToDictionary(card => (Guid)card.Tag!, card => card)
            : new Dictionary<Guid, FrameworkElement>();
        if (reuseExisting)
        {
            var visibleIds = ships.Select(ship => ship.Id).ToHashSet();
            _fleetConfidenceLabels.RemoveAll(item => Equals(item.Label.Tag, "fleet-card") && !visibleIds.Contains(item.Ship.Id));
            _fleetDrivingDurationLabels.RemoveAll(item => !visibleIds.Contains(item.Ship.Id) || !IsFleetVisualWithin(item.Label, rows));
        }
        else
        {
            _fleetConfidenceLabels.RemoveAll(item => Equals(item.Label.Tag, "fleet-card"));
            _fleetDrivingDurationLabels.Clear();
            rows.Children.Clear();
        }
        var desiredCards = new List<UIElement>();
        foreach (var ship in ships)
        {
            if (existing.TryGetValue(ship.Id, out var retained))
            {
                desiredCards.Add(retained);
                continue;
            }
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new Grid(); header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var identity = new StackPanel { MinWidth = 0 };
            identity.Children.Add(FleetNameLine(ship, compact ? 18 : 23));
            var names = FleetShipNames(ship);
            if (names.English.Length > 0)
            {
                var english = Text(names.English, compact ? 12 : 13, Secondary); english.Margin = new Thickness(0, 2, 0, 0); english.TextTrimming = TextTrimming.CharacterEllipsis; english.TextWrapping = TextWrapping.NoWrap; identity.Children.Add(english);
            }
            header.Children.Add(identity);
            var meta = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 0, 0, 0) };
            if (compact) { meta.Orientation = Orientation.Horizontal; meta.VerticalAlignment = VerticalAlignment.Center; }
            var number = Text("#" + ship.Number, compact ? 12 : 13, Secondary, true); number.FontFamily = (FontFamily)FindResource("NumericFontFamily"); number.TextWrapping = TextWrapping.NoWrap; number.TextAlignment = TextAlignment.Right; number.HorizontalAlignment = HorizontalAlignment.Right; meta.Children.Add(number);
            if (compact) { number.VerticalAlignment = VerticalAlignment.Center; number.Margin = new Thickness(0, 0, 8, 0); }
            var state = FleetStateLine(ship); state.Margin = new Thickness(0, 3, 0, 0); meta.Children.Add(state);
            Grid.SetColumn(meta, 1); header.Children.Add(meta); content.Children.Add(header);
            var metrics = FleetMetricsLine(ship, compact);
            var actions = ShipActions(ship, compact);
            if (compact)
            {
                var footer = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                footer.ColumnDefinitions.Add(new ColumnDefinition()); footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                footer.Children.Add(metrics); footer.Children.Add(actions); Grid.SetRow(footer, 1); content.Children.Add(footer);
                Grid.SetColumnSpan(metrics, 2);
                Grid.SetRow(actions, 1); Grid.SetColumnSpan(actions, 2);
                actions.Width = double.NaN; actions.Margin = new Thickness(0, 5, 0, 0);
            }
            else
            {
                metrics.Margin = new Thickness(0, 9, 0, 0); Grid.SetRow(metrics, 1); content.Children.Add(metrics);
                Grid.SetRow(actions, 2); content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                actions.Margin = new Thickness(0, 10, 0, 0); content.Children.Add(actions);
            }
            var card = FleetShipSurface(content, ship.IsDriving,
                compact ? new Thickness(5, 4, 5, 6) : new Thickness(4, 4, 12, 12),
                compact ? new Thickness(12, 8, 12, 8) : new Thickness(16),
                FleetManufacturerForShip(ship), compact ? 200 : 180, compact ? 72 : 82, .32);
            card.Tag = ship.Id;
            // A returning ship must not flash in its new list slot before the
            // return animation has had a chance to capture and play.
            if (_fleetReturningShipId == ship.Id) card.Opacity = 0;
            if (!compact) card.Width = 420;
            if (reuseExisting) ApplyFleetTypography(card);
            desiredCards.Add(card);
        }
        if (desiredCards.Count == 0)
        {
            var message = filteredShips.Count > 0 && filteredShips.All(ship => ship.IsDriving)
                ? "正在驾驶的舰船已显示在上方；下方没有其他舰船。"
                : "没有匹配的舰船。点击“＋ 添加舰船”建立档案。";
            desiredCards.Add(Card(Text(message, 13, Secondary)));
        }
        var desiredSet = desiredCards.ToHashSet();
        for (var index = rows.Children.Count - 1; index >= 0; index--)
            if (!desiredSet.Contains(rows.Children[index])) rows.Children.RemoveAt(index);
        for (var index = 0; index < desiredCards.Count; index++)
        {
            var card = desiredCards[index];
            if (index < rows.Children.Count && ReferenceEquals(rows.Children[index], card)) continue;
            if (rows.Children.Contains(card)) rows.Children.Remove(card);
            rows.Children.Insert(index, card);
        }
        if (!compact) ArrangeFleetCards(rows, _fleetRowsScrollViewer?.ViewportWidth);
        if (!reuseExisting && applyTypography) ApplyFleetTypography(rows);
    }

    private string FleetManufacturerForShip(Ship ship)
    {
        var catalog = _shipCatalog.FirstOrDefault(entry => entry.Id == ship.ModelId)
            ?? _shipCatalog.FirstOrDefault(entry =>
                (!string.IsNullOrWhiteSpace(ship.ModelNameEnglish) && entry.NameEnglish.Equals(ship.ModelNameEnglish, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(ship.Model) && (entry.NameEnglish.Equals(ship.Model, StringComparison.OrdinalIgnoreCase) || entry.NameChinese.Equals(ship.Model, StringComparison.OrdinalIgnoreCase))));
        return string.IsNullOrWhiteSpace(catalog?.Manufacturer) ? ship.Manufacturer : catalog.Manufacturer;
    }
    private static void ArrangeFleetCards(Panel rows, double? viewportWidth = null)
    {
        if (rows is not WrapPanel wrapPanel) return;
        var availableWidth = viewportWidth.GetValueOrDefault(rows.ActualWidth);
        if (!double.IsFinite(availableWidth) || availableWidth <= 0) return;
        wrapPanel.Orientation = Orientation.Horizontal;
        if (double.IsNaN(wrapPanel.Width) || Math.Abs(wrapPanel.Width - availableWidth) > .5) wrapPanel.Width = availableWidth;
        var columns = Math.Max(1, (int)(availableWidth / 434));
        var width = Math.Max(260, availableWidth / columns - 16);
        foreach (var card in rows.Children.OfType<Border>())
            if (double.IsNaN(card.Width) || Math.Abs(card.Width - width) > .25) card.Width = width;
        // Width changes already invalidate layout. An unconditional extra pass
        // here repeats measure/arrange when only the driving bar height changed.
    }
    private Button FleetIconButton(string label, string geometry, bool active, Brush? activeColor = null)
    {
        var color = active ? activeColor ?? Brush(ThemeColor("#89BFAE", "#417C68", "#417C68", "#4A5056", "#FF646A")) : Secondary;
        var button = FleetOperationButton("", Brushes.Transparent, color, Brushes.Transparent,
            Brush(ThemeColor("#213649", "#F6EAF0", "#E6EFF1", "#E4E5E7", "#27282B")), Panel, 28, hoverScale: 1);
        button.Width = 34; button.Height = 34; button.MinHeight = 34; button.Padding = new Thickness(0); button.Margin = new Thickness(3, 0, 3, 0); button.ToolTip = label;
        button.HorizontalAlignment = HorizontalAlignment.Center; button.VerticalAlignment = VerticalAlignment.Center;
        button.HorizontalContentAlignment = HorizontalAlignment.Center; button.VerticalContentAlignment = VerticalAlignment.Center;
        var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Stroke = color, StrokeThickness = 1.45, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stretch = Stretch.Uniform, Width = 16, Height = 16, Fill = Brushes.Transparent, SnapsToDevicePixels = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        button.Content = icon;
        button.IsEnabledChanged += (_, _) => icon.Stroke = button.IsEnabled ? color : (Brush)button.Resources["FleetDisabledForeground"];
        System.Windows.Automation.AutomationProperties.SetName(button, label); return button;
    }
    private void RefreshFleetDrivingState()
    {
        if (_page != "舰队" || _fleetRowsPanel is null || _fleetDrivingBarHost is null)
        {
            Render();
            return;
        }
        if (_fleetDriveTransitionInProgress) return;
        var previousDrivingId = _fleetDisplayedDrivingShipId;
        var currentDrivingId = _vm.DrivingShip?.Id;
        var movingIntoDrivingBar = currentDrivingId is not null && previousDrivingId != currentDrivingId;
        var movingBackToFleet = currentDrivingId is null && previousDrivingId is not null;
        if (movingIntoDrivingBar && currentDrivingId is { } enteringId)
        {
            var source = FindTaggedFleetElement(_fleetRowsPanel, enteringId);
            var transfer = CaptureFleetShipTransfer(source);
            if (transfer is not null)
            {
                _fleetDisplayedDrivingShipId = currentDrivingId;
                _fleetDriveTransitionInProgress = true;
                _ = PlayFleetShipEnterAsync(transfer, enteringId);
                return;
            }
        }
        else if (movingBackToFleet && previousDrivingId is { } returningId &&
                 FindTaggedFleetElement(_fleetDrivingBarHost, returningId) is FrameworkElement drivingBar)
        {
            _fleetDisplayedDrivingShipId = currentDrivingId;
            _fleetDriveTransitionInProgress = true;
            _ = PlayFleetShipReturnAsync(drivingBar, returningId);
            return;
        }

        RenderFleetDrivingContent(_fleetRowsScrollViewer?.VerticalOffset ?? 0);
        _fleetDisplayedDrivingShipId = currentDrivingId;
    }

    private void RenderFleetDrivingContent(double offset, bool reuseExistingRows = false)
    {
        _vm.Filter();
        if (_fleetRowsPanel is not null) RenderShipRows(_fleetRowsPanel, reuseExistingRows);
        if (_fleetDrivingBarHost is not null) _fleetDrivingBarHost.Content = DrivingShipBar();
        _fleetRowsScrollViewer?.ScrollToVerticalOffset(offset);
    }

    private FleetShipTransferSnapshot? CaptureFleetShipTransfer(FrameworkElement? source)
    {
        // A freshly inserted return target is already arranged and connected
        // after UpdateLayout, but its Loaded event runs on a later dispatcher
        // turn. Requiring IsLoaded here silently skipped the return animation.
        if (source is null || source.ActualWidth <= 1 || source.ActualHeight <= 1) return null;
        if (_fleetRowsViewportHost is not { IsLoaded: true } host ||
            _fleetRowsPanel is not { } fleetRows || !IsFleetVisualWithin(source, fleetRows)) return null;
        try
        {
            var bounds = source.TransformToAncestor(host).TransformBounds(new Rect(new Point(0, 0), source.RenderSize));
            // Both the snapshot and its fixed clipping edge belong to the list
            // viewport. They therefore follow the same layout/reflow transform
            // when the driving bar opens, instead of leaving the clip behind
            // in window coordinates and exposing the card above the filters.
            var clipBounds = new Rect(new Point(), new Size(host.ActualWidth, host.ActualHeight));
            if (_fleetRowsPanel is { } rows && IsFleetVisualWithin(source, rows) && _fleetRowsScrollViewer is { } scroll)
            {
                var viewport = scroll.TransformToAncestor(host).TransformBounds(new Rect(new Point(0, 0), new Size(scroll.ViewportWidth, scroll.ViewportHeight)));
                if (!viewport.IntersectsWith(bounds)) return null;
                var rowBounds = rows.Children.OfType<FrameworkElement>()
                    .Select(row => (Row: row, Bounds: row.TransformToAncestor(host).TransformBounds(new Rect(new Point(), row.RenderSize))))
                    .Where(item => item.Bounds.Height > 1)
                    .ToArray();
                var previousRowTop = rowBounds.Where(item => item.Bounds.Top < bounds.Top - 1)
                    .Select(item => (double?)item.Bounds.Top).Max();
                var boundary = viewport.Top;
                if (previousRowTop is { } previousTop)
                {
                    var previousBottom = rowBounds.Where(item => Math.Abs(item.Bounds.Top - previousTop) < 1)
                        .Max(item => item.Bounds.Bottom);
                    boundary = (previousBottom + bounds.Top) / 2;
                }
                boundary = Math.Clamp(boundary, viewport.Top, viewport.Bottom);
                clipBounds = new Rect(viewport.Left, boundary, viewport.Width, Math.Max(0, viewport.Bottom - boundary));
                clipBounds.Intersect(new Rect(new Point(), new Size(host.ActualWidth, host.ActualHeight)));
                if (clipBounds.IsEmpty || clipBounds.Height <= 0) return null;
            }
            var layer = new Canvas
            {
                Width = clipBounds.Width,
                Height = clipBounds.Height,
                Margin = new Thickness(clipBounds.Left, clipBounds.Top, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                ClipToBounds = true,
            };
            // The snapshot rides above the live list while leaving its original
            // slot; its clip ends at the row boundary calculated above.
            System.Windows.Controls.Panel.SetZIndex(layer, 1);
            var dpi = VisualTreeHelper.GetDpi(source);
            var pixelWidth = Math.Max(1, (int)Math.Ceiling(source.RenderSize.Width * dpi.DpiScaleX));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(source.RenderSize.Height * dpi.DpiScaleY));
            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var sourceOpacity = source.Opacity;
            try
            {
                // The return target is deliberately hidden in the live list
                // until its snapshot finishes descending.
                source.Opacity = 1;
                // Render a local-coordinate drawing, not the layout visual
                // itself: Render(source) includes its parent-relative offset,
                // which clips later rows/columns out of the bitmap entirely.
                var drawing = new DrawingVisual();
                using (var context = drawing.RenderOpen())
                {
                    var localBounds = new Rect(new Point(), source.RenderSize);
                    var brush = new VisualBrush(source)
                    {
                        ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                        Viewbox = new Rect(0, 0, 1, 1),
                        Stretch = Stretch.Fill
                    };
                    context.DrawRectangle(brush, null, localBounds);
                }
                bitmap.Render(drawing);
            }
            finally { source.Opacity = sourceOpacity; }
            bitmap.Freeze();
            var visual = new Image
            {
                Width = bounds.Width,
                Height = bounds.Height,
                Source = bitmap,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false,
                SnapsToDevicePixels = true
            };
            // Fast filtering while this bitmap scales; the settled surface is
            // the original vector card, so its final text stays sharp.
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.LowQuality);
            Canvas.SetLeft(visual, bounds.Left - clipBounds.Left);
            Canvas.SetTop(visual, bounds.Top - clipBounds.Top);
            layer.Children.Add(visual);
            host.Children.Add(layer);
            return new FleetShipTransferSnapshot(host, layer, visual, source, bounds, clipBounds, source.Opacity, source.IsHitTestVisible);
        }
        catch (InvalidOperationException) { return null; }
    }

    private static bool IsFleetVisualWithin(DependencyObject? visual, DependencyObject ancestor)
    {
        for (var current = visual; current is not null; current = VisualTreeHelper.GetParent(current))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    private async Task PlayFleetShipEnterAsync(FleetShipTransferSnapshot transfer, Guid shipId)
    {
        var offset = _fleetRowsScrollViewer?.VerticalOffset ?? 0;
        FrameworkElement? drivingBar = null;
        var drivingBarTransform = Transform.Identity;
        var drivingBarOrigin = new Point(.5, .5);
        var drivingBarOpacity = 1d;
        var drivingBarClip = false;
        Task drivingBarExpansion = Task.CompletedTask;
        var contentReflow = new List<Task>();
        try
        {
            transfer.Source.IsHitTestVisible = false;
            transfer.Source.Opacity = 0;

            // Keep the destination's real layout height. Compensate the page
            // content visually, then let it slide to its new position exactly
            // as the destination unfolds; this avoids clipping the bar itself.
            RenderFleetDrivingContent(offset, reuseExistingRows: true);
            _fleetDisplayedDrivingShipId = _vm.DrivingShip?.Id;
            Root.UpdateLayout();
            if (_fleetDrivingBarHost is { Content: not null } host &&
                FindTaggedFleetElement(host, shipId) is FrameworkElement bar)
            {
                drivingBar = bar;
                drivingBarTransform = bar.RenderTransform;
                drivingBarOrigin = bar.RenderTransformOrigin;
                drivingBarOpacity = bar.Opacity;
                drivingBarClip = bar.ClipToBounds;
                const int overlapDelay = 0;
                const int overlapDuration = 560;
                var hostHeight = host.ActualHeight;
                drivingBarExpansion = AnimateFleetElementFromCenterAsync(bar, .025, .92, 0,
                    overlapDuration, overlapDelay, clipToBounds: false);
                foreach (var target in new FrameworkElement?[] { _fleetToolsPanel, _fleetWarningPanel, _fleetRowsViewportHost })
                    if (target is { IsLoaded: true } element)
                        contentReflow.Add(AnimateFleetElementVerticallyAsync(element, -hostHeight, overlapDuration, overlapDelay));
            }

            // The card travels fully through its row edge while the destination
            // unfolds and the list reflows on the same continuous timeline.
            PlayFleetDriveStartAudio();
            var transform = new TransformGroup();
            var scale = new ScaleTransform(1, 1);
            var translation = new TranslateTransform();
            transform.Children.Add(scale);
            transform.Children.Add(translation);
            transfer.Visual.RenderTransformOrigin = new Point(.5, .5);
            transfer.Visual.RenderTransform = transform;
            var moveDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var vanishDistance = -(transfer.Bounds.Bottom - transfer.ClipBounds.Top + 2);
            var moveDuration = TimeSpan.FromMilliseconds(560);
            var vanish = new DoubleAnimation(0, vanishDistance, moveDuration)
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            vanish.Completed += (_, _) => moveDone.TrySetResult();
            translation.BeginAnimation(TranslateTransform.YProperty, vanish, HandoffBehavior.SnapshotAndReplace);
            var contract = new DoubleAnimation(1, .72, moveDuration)
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, contract, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, contract.Clone(), HandoffBehavior.SnapshotAndReplace);
            transfer.Visual.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(1, 0, moveDuration)
                { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } },
                HandoffBehavior.SnapshotAndReplace);
            // Fade accompanies the lift; the fixed clip still hides every pixel
            // that crosses the row edge, independently of its opacity.
            await Task.WhenAll(contentReflow.Append(drivingBarExpansion).Append(moveDone.Task));
        }
        catch (InvalidOperationException) { }
        finally
        {
            transfer.Source.Opacity = transfer.SourceOpacity;
            transfer.Source.IsHitTestVisible = transfer.SourceHitTestVisible;
            transfer.Host.Children.Remove(transfer.Layer);
            if (drivingBar is not null)
            {
                drivingBar.BeginAnimation(UIElement.OpacityProperty, null);
                if (drivingBar.RenderTransform is ScaleTransform scale)
                {
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                }
                drivingBar.RenderTransform = drivingBarTransform;
                drivingBar.RenderTransformOrigin = drivingBarOrigin;
                drivingBar.Opacity = drivingBarOpacity;
                drivingBar.ClipToBounds = drivingBarClip;
            }
            else RenderFleetDrivingContent(offset);
            _fleetDisplayedDrivingShipId = _vm.DrivingShip?.Id;
            Root.UpdateLayout();
            _fleetDriveTransitionInProgress = false;
            _drivingPulse?.Resume(this);
        }
    }

    private static void PlayFleetDriveStartAudio()
    {
        // Reserved timing hook; intentionally silent until a sound asset is selected.
    }

    private async Task PlayFleetShipReturnAsync(FrameworkElement drivingBar, Guid shipId)
    {
        var offset = _fleetRowsScrollViewer?.VerticalOffset ?? 0;
        var departingHeight = _fleetDrivingBarHost?.ActualHeight ?? 0;
        var originalTransform = drivingBar.RenderTransform;
        var originalOrigin = drivingBar.RenderTransformOrigin;
        var originalOpacity = drivingBar.Opacity;
        var originalClip = drivingBar.ClipToBounds;
        var originalCache = drivingBar.CacheMode;
        try
        {
            _fleetReturningShipId = shipId;
            _drivingPulse?.Pause(this);
            drivingBar.IsHitTestVisible = false;
            drivingBar.ClipToBounds = true;
            drivingBar.CacheMode = new BitmapCache { EnableClearType = false, SnapsToDevicePixels = true };
            drivingBar.RenderTransformOrigin = new Point(.5, .5);
            var scale = new ScaleTransform(1, 1);
            drivingBar.RenderTransform = scale;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var collapseX = new DoubleAnimation(1, .025, TimeSpan.FromMilliseconds(370))
            { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            collapseX.Completed += (_, _) => done.TrySetResult();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, collapseX, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(1, .92, TimeSpan.FromMilliseconds(370)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } },
                HandoffBehavior.SnapshotAndReplace);
            drivingBar.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(originalOpacity, .72, TimeSpan.FromMilliseconds(370)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }, HandoffBehavior.SnapshotAndReplace);
            await done.Task;
        }
        catch (InvalidOperationException) { }
        finally
        {
            drivingBar.BeginAnimation(UIElement.OpacityProperty, null);
            drivingBar.RenderTransform = originalTransform;
            drivingBar.RenderTransformOrigin = originalOrigin;
            drivingBar.Opacity = originalOpacity;
            drivingBar.ClipToBounds = originalClip;
            drivingBar.CacheMode = originalCache;
            drivingBar.IsHitTestVisible = true;
            try
            {
                RenderFleetDrivingContent(offset, reuseExistingRows: true);
                _fleetDisplayedDrivingShipId = _vm.DrivingShip?.Id;
                // Finish target layout and bitmap preparation before starting
                // any clocks; yielding here exposed a frame at the new position.
                Root.UpdateLayout();
                var card = FindTaggedFleetElement(_fleetRowsPanel, shipId);
                var snapshot = CaptureFleetShipTransfer(card);
                var returnReflow = new List<Task>();
                foreach (var target in new FrameworkElement?[] { _fleetToolsPanel, _fleetWarningPanel, _fleetRowsViewportHost })
                    if (target is { IsLoaded: true } element)
                        returnReflow.Add(AnimateFleetElementVerticallyAsync(element, departingHeight, 560, 0));
                if (snapshot is not null)
                    returnReflow.Add(AnimateFleetCardDescendingAsync(snapshot));
                await Task.WhenAll(returnReflow);
            }
            finally
            {
                _fleetReturningShipId = null;
                // Reveal the existing target in the same frame as the
                // snapshot is removed; rebuilding every row here causes
                // unnecessary layout and resets unrelated hover states.
                if (FindTaggedFleetElement(_fleetRowsPanel, shipId) is FrameworkElement card)
                    card.Opacity = 1;
                _fleetDriveTransitionInProgress = false;
                _drivingPulse?.Resume(this);
            }
        }
    }

    private async Task AnimateFleetCardDescendingAsync(FleetShipTransferSnapshot snapshot)
    {
        try
        {
            snapshot.Source.Opacity = 0;
            snapshot.Source.IsHitTestVisible = false;
            var distance = snapshot.Bounds.Bottom - snapshot.ClipBounds.Top + 2;
            var scale = new ScaleTransform(.72, .72);
            var translation = new TranslateTransform(0, -distance);
            var transform = new TransformGroup();
            transform.Children.Add(scale);
            transform.Children.Add(translation);
            snapshot.Visual.RenderTransformOrigin = new Point(.5, .5);
            snapshot.Visual.RenderTransform = transform;
            snapshot.Visual.Opacity = 1;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var duration = TimeSpan.FromMilliseconds(560);
            var easing = new SineEase { EasingMode = EasingMode.EaseInOut };
            var descend = new DoubleAnimation(-distance, 0, duration) { EasingFunction = easing };
            descend.Completed += (_, _) => done.TrySetResult();
            translation.BeginAnimation(TranslateTransform.YProperty, descend, HandoffBehavior.SnapshotAndReplace);
            var expand = new DoubleAnimation(.72, 1, duration)
            { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, expand, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, expand.Clone(), HandoffBehavior.SnapshotAndReplace);
            await done.Task;
        }
        catch (InvalidOperationException) { }
        finally
        {
            snapshot.Source.Opacity = snapshot.SourceOpacity;
            snapshot.Source.IsHitTestVisible = snapshot.SourceHitTestVisible;
            snapshot.Host.Children.Remove(snapshot.Layer);
        }
    }

    private static async Task AnimateFleetElementFromCenterAsync(FrameworkElement element, double fromScaleX,
        double fromScaleY, double fromOpacity, int durationMs, int beginTimeMs = 0, bool clipToBounds = true)
    {
        var originalTransform = element.RenderTransform;
        var originalOrigin = element.RenderTransformOrigin;
        var originalOpacity = element.Opacity;
        var originalClip = element.ClipToBounds;
        var originalCache = element.CacheMode;
        var originalHitTest = element.IsHitTestVisible;
        try
        {
            element.CacheMode = new BitmapCache { EnableClearType = false, SnapsToDevicePixels = true };
            element.IsHitTestVisible = false;
            element.ClipToBounds = clipToBounds;
            element.RenderTransformOrigin = new Point(.5, .5);
            element.Opacity = fromOpacity;
            var scale = new ScaleTransform(fromScaleX, fromScaleY);
            element.RenderTransform = scale;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var x = new DoubleAnimation(fromScaleX, 1, TimeSpan.FromMilliseconds(durationMs))
            { BeginTime = TimeSpan.FromMilliseconds(beginTimeMs), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            x.Completed += (_, _) => done.TrySetResult();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, x, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(fromScaleY, 1, TimeSpan.FromMilliseconds(durationMs))
                { BeginTime = TimeSpan.FromMilliseconds(beginTimeMs), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }, HandoffBehavior.SnapshotAndReplace);
            element.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(fromOpacity, 1, TimeSpan.FromMilliseconds(durationMs))
                { BeginTime = TimeSpan.FromMilliseconds(beginTimeMs), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } },
                HandoffBehavior.SnapshotAndReplace);
            await done.Task;
        }
        catch (InvalidOperationException) { }
        finally
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            if (element.RenderTransform is ScaleTransform scale)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
            element.RenderTransform = originalTransform;
            element.RenderTransformOrigin = originalOrigin;
            element.Opacity = originalOpacity;
            element.ClipToBounds = originalClip;
            element.CacheMode = originalCache;
            element.IsHitTestVisible = originalHitTest;
        }
    }

    private static async Task AnimateFleetElementVerticallyAsync(FrameworkElement element, double fromOffset,
        int durationMs, int beginTimeMs)
    {
        var originalTransform = element.RenderTransform;
        var originalOrigin = element.RenderTransformOrigin;
        TranslateTransform? translation = null;
        try
        {
            translation = new TranslateTransform(0, fromOffset);
            var composed = new TransformGroup();
            if (!ReferenceEquals(originalTransform, Transform.Identity)) composed.Children.Add(originalTransform);
            composed.Children.Add(translation);
            element.RenderTransform = composed;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var animation = new DoubleAnimation(fromOffset, 0, TimeSpan.FromMilliseconds(durationMs))
            {
                BeginTime = TimeSpan.FromMilliseconds(beginTimeMs),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            animation.Completed += (_, _) => done.TrySetResult();
            translation.BeginAnimation(TranslateTransform.YProperty, animation, HandoffBehavior.SnapshotAndReplace);
            await done.Task;
        }
        catch (InvalidOperationException) { }
        finally
        {
            translation?.BeginAnimation(TranslateTransform.YProperty, null);
            element.RenderTransform = originalTransform;
            element.RenderTransformOrigin = originalOrigin;
        }
    }

    private static FrameworkElement? FindTaggedFleetElement(DependencyObject? root, Guid shipId)
    {
        if (root is null) return null;
        if (root is FrameworkElement element && element.Tag is Guid id && id == shipId) return element;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (FindTaggedFleetElement(VisualTreeHelper.GetChild(root, index), shipId) is { } match) return match;
        return null;
    }
    private FrameworkElement ShipActions(Ship ship, bool compact = false)
    {
        var bar = new Grid { MinWidth = 0 };
        bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition()); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var actions = new WrapPanel { Width = compact ? 360 : 384, ItemWidth = compact ? 120 : 128, ItemHeight = compact ? 40 : 48, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        // Mature fleet-action palette: fixed semantic mint and periwinkle across all themes.
        var update = FleetOperationButton("更新状态", Brush("#B9F1E2"), Brush("#18332F"), Brush("#A8E5D5"), Brush("#A8EAD9"), Brush("#91D9C5"), 144, prominent: true, hoverScale: 1);
        update.MinWidth = 128; update.MinHeight = 44; update.Padding = new Thickness(12, 8, 13, 8); update.Margin = new Thickness(0, 1, 8, 1); update.FontSize = 13; update.VerticalAlignment = VerticalAlignment.Center;
        if (compact) { update.MinWidth = 110; update.MinHeight = 38; update.Padding = new Thickness(8, 6, 9, 6); update.FontSize = 12; }
        SetFleetButtonIconLabel(update, "M13.2,4.2 A5.3,5.3 0 0 0 3.5,6 L2,8 M2,4 L2,8 L6,8 M2.8,11.8 A5.3,5.3 0 0 0 12.5,10 L14,8 M14,12 L14,8 L10,8", iconForeground: Brush("#20A77D"));
        update.Click += (_, _) => UpdateShipStatus(ship, update); actions.Children.Add(update);
        var drive = FleetOperationButton(ship.IsDriving ? "结束驾驶" : "开始驾驶", Brush("#DCE8FF"), Brush("#20283B"), Brush("#C7D8F5"),
            Brush("#CEDDFA"), Brush("#BBCDF0"), 132, prominent: false, hoverScale: 1);
        drive.MinWidth = 118; drive.MinHeight = 44; drive.Padding = new Thickness(11, 8, 12, 8); drive.Margin = new Thickness(0, 1, 0, 1); drive.FontSize = 13; drive.VerticalAlignment = VerticalAlignment.Center;
        if (compact) { drive.MinWidth = 106; drive.MinHeight = 38; drive.Padding = new Thickness(8, 6, 9, 6); drive.FontSize = 12; }
        drive.IsEnabled = ship.IsDriving || !ShipStatusRules.IsUnavailable(ship.Status);
        if (!drive.IsEnabled) { drive.ToolTip = "舰船损毁或待索赔，请先更新状态确认恢复"; ToolTipService.SetShowOnDisabled(drive, true); }
        SetFleetButtonIconLabel(drive, "M9.7,11.5 L11.2,6.3 M11.2,6.3 L12.8,2.2 M11.4,2 L15.3,2 L14.5,5 L11.7,5.1 M4.1,11.4 L12.7,11.4 Q14.2,11.4 14.2,12.8 L14.2,13.8 Q14.2,15 12.7,15 L3.1,15 Q1.7,15 1.7,13.8 L1.7,12.8 Q1.7,11.4 3.1,11.4 Z", iconForeground: Brush("#7854D8"));
        drive.Click += async (_, _) => await RunFleetOperationAsync(async () => {
            var previouslyDriving = _vm.DrivingShip;
            var previousDriveStartedAt = previouslyDriving?.DrivingBeganAtUtc ?? previouslyDriving?.DrivingStartedAtUtc;
            FleetManagement.Drive(_vm.Ships, ship.IsDriving ? null : ship, _gameUsage.ActiveSession?.StartedAt);
            var nowDriving = _vm.DrivingShip;
            if (await PersistFleetAsync())
            {
                RefreshFleetDrivingState();
                if (previouslyDriving is not null && previouslyDriving.Id != nowDriving?.Id)
                    NotifyDrivingEnded(previouslyDriving, previousDriveStartedAt);
                if (nowDriving is not null && previouslyDriving?.Id != nowDriving.Id)
                {
                    var preflight = FleetPreflightWarning(nowDriving);
                    if (preflight is not null) ShowNotificationBubble(preflight, NotificationTone.Warning, nowDriving.Id);
                    else ShowNotificationBubble($"已开始驾驶 · {nowDriving.Name}", NotificationTone.Driving);
                }
            }
        }); actions.Children.Add(drive); actions.Children.Add(FlightJournalButton(ship, compact));
        foreach (var action in actions.Children.OfType<Button>()) ConfigureFleetActionSize(action, compact);
        Grid.SetColumnSpan(actions, 2); bar.Children.Add(actions);
        var utilities = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Rows = 1, Width = 120, Height = 36, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var pin = FleetIconButton(ship.IsPinned ? "取消置顶" : "置顶", "M3,2 L13,2 M8,14 L8,5 M4,9 L8,5 L12,9", ship.IsPinned);
        if (ship.IsPinned) { pin.Background = NavigationHoverBrush(); pin.BorderBrush = Line; }
        pin.Click += async (_, _) => await RunFleetOperationAsync(async () => { ship.IsPinned = !ship.IsPinned; if (await PersistFleetAsync()) RefreshFleetDrivingState(); }); utilities.Children.Add(pin);
        var detail = FleetIconButton("查看详情", "M8,1 A7,7 0 1 1 7.99,1 M8,7 L8,12 M8,4 L8,4.2", false); detail.Click += (_, _) => ShowDetails(ship, detail); utilities.Children.Add(detail);
        var edit = FleetIconButton("编辑档案", "M2,11 L1,15 L5,14 L14,5 L11,2 Z M9,4 L12,7", false); edit.Click += (_, _) => EditShip(ship, edit); utilities.Children.Add(edit);
        Grid.SetRow(utilities, 1); Grid.SetColumnSpan(utilities, 2); bar.Children.Add(utilities);
        bar.SizeChanged += (_, e) =>
        {
            var singleRow = e.NewSize.Width >= (compact ? 490 : 510);
            Grid.SetRow(utilities, singleRow ? 0 : 1);
            Grid.SetColumnSpan(actions, singleRow ? 1 : 2);
            actions.HorizontalAlignment = HorizontalAlignment.Left;
            utilities.HorizontalAlignment = HorizontalAlignment.Right;
            utilities.Margin = singleRow ? new Thickness(8, 0, 0, 0) : new Thickness(0, 4, 0, 0);
        };
        return bar;
    }
    private static void ConfigureFleetActionSize(Button button, bool compact)
    {
        button.Width = button.MinWidth = compact ? 110 : 118;
        button.Height = button.MinHeight = compact ? 38 : 44;
        button.Padding = new Thickness(compact ? 8 : 12, 6, compact ? 8 : 12, 6);
        button.Margin = new Thickness(0, 1, 8, 1);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.VerticalAlignment = VerticalAlignment.Center;
    }
    private void SetFleetButtonIconLabel(Button button, string geometry, bool filledIcon = false, Brush? iconForeground = null)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(geometry), Stroke = iconForeground ?? button.Foreground,
            StrokeThickness = filledIcon ? 0 : 1.55, Fill = filledIcon ? iconForeground ?? button.Foreground : Brushes.Transparent,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, Stretch = Stretch.Uniform,
            Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0), SnapsToDevicePixels = true
        };
        var label = new CrispTextBlock
        {
            Text = button.Content?.ToString(), FontFamily = (FontFamily)FindResource("InterfaceFontFamily"),
            FontSize = button.FontSize + 1, FontWeight = FontWeights.Bold,
            Foreground = button.Foreground, VerticalAlignment = VerticalAlignment.Center
        };
        button.IsEnabledChanged += (_, _) =>
        {
            var effectiveColor = button.IsEnabled ? iconForeground ?? button.Foreground : (Brush)button.Resources["FleetDisabledForeground"];
            icon.Stroke = effectiveColor;
            if (filledIcon) icon.Fill = effectiveColor;
            label.Foreground = button.IsEnabled ? button.Foreground : effectiveColor;
        };
        button.Content = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { icon, label } };
    }
    private async Task RunFleetOperationAsync(Func<Task> action)
    {
        if (_fleetSaving || _realExitInProgress || _fleetDriveTransitionInProgress) return;
        _fleetSaving = true;
        try { await action(); }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "舰队操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
            ShowFleetToast(ex.Message, NotificationTone.Error);
        }
        finally { _fleetSaving = false; }
    }

    private TextBox FleetInput(string label, string value, bool multiline = false, double hoverScale = 1.012, double pressedScale = .995)
    {
        var input = new TextBox { Text = value, Height = multiline ? 80 : 38, Style = (Style)FindResource("RoundedTextBoxStyle"), Foreground = Primary, FontWeight = FontWeights.ExtraBold, Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, Margin = new Thickness(0, 5, 0, 12), FocusVisualStyle = null };
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        AddFleetHoverScale(input, hoverScale, pressedScale);
        return input;
    }
    private void CloseFleetDialog()
    {
        if (_fleetSaving || _realExitInProgress) return;
        if (_fleetOverlay is not null) Root.Children.Remove(_fleetOverlay);
        _fleetOverlay = null;
        var onClosed = _fleetDialogClosedCallback;
        _fleetDialogClosedCallback = null;
        onClosed?.Invoke();
    }
    private void DismissSavedFleetDialog()
    {
        if (_fleetOverlay is not null) Root.Children.Remove(_fleetOverlay);
        _fleetOverlay = null;
        var onClosed = _fleetDialogClosedCallback;
        _fleetDialogClosedCallback = null;
        onClosed?.Invoke();
    }
    private Point? CaptureFleetOverlayOrigin(FrameworkElement? origin)
    {
        if (origin is null || !origin.IsLoaded) return null;
        try { return origin.TranslatePoint(new Point(origin.ActualWidth / 2, origin.ActualHeight / 2), Root); }
        catch (InvalidOperationException) { return null; }
    }

    private void PresentFleetOverlay(Border overlay, FrameworkElement surface, FrameworkElement? origin = null, Point? originInRoot = null)
    {
        var capturedOrigin = originInRoot ?? CaptureFleetOverlayOrigin(origin);
        var scale = new ScaleTransform(.94, .94);
        surface.RenderTransformOrigin = new Point(.5, .5);
        surface.RenderTransform = scale;
        overlay.Opacity = 0;
        System.Windows.Controls.Panel.SetZIndex(overlay, 2000);
        _fleetOverlay = overlay;
        Root.Children.Add(overlay);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(overlay, true);
        ApplyFleetTypography(overlay);
        overlay.Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_fleetOverlay, overlay)) return;
            if (capturedOrigin is { } point && surface.ActualWidth > 0 && surface.ActualHeight > 0)
            {
                try
                {
                    var local = Root.TranslatePoint(point, surface);
                    surface.RenderTransformOrigin = new Point(Math.Clamp(local.X / surface.ActualWidth, -.4, 1.4), Math.Clamp(local.Y / surface.ActualHeight, -.4, 1.4));
                }
                catch (InvalidOperationException) { surface.RenderTransformOrigin = new Point(.5, .5); }
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(145)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(.94, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.94, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OpenFleetDialog(string title, string description, UIElement content, WrapPanel buttons, bool closable = true, double? preferredWidth = null, bool animate = true, string? footerNote = null, string closeLabel = "关闭", string? titleOverline = null, FrameworkElement? origin = null, Point? originInRoot = null, Action? onClosed = null)
    {
        if (_fleetOverlay is not null || _realExitInProgress) return;
        var form = new StackPanel();
        var titleRow = new DockPanel { Margin = new Thickness(4, 4, 4, 4) };
        if (closable)
        {
            Button close;
            if (closeLabel == "×")
            {
                close = FleetOperationButton("×", Panel, Primary, Line, Brush(ThemeSurface("#243747", "#F4F0F0")), Panel, 40, hoverScale: 1.025);
                close.Width = 40; close.Height = 38; close.MinHeight = 38; close.Padding = new Thickness(4, 0, 4, 1); close.FontSize = 23;
                close.Content = FleetCloseGlyph(); close.Padding = new Thickness(0);
                close.HorizontalContentAlignment = HorizontalAlignment.Center; close.VerticalContentAlignment = VerticalAlignment.Center;
                close.Margin = new Thickness(0); close.ToolTip = "关闭";
                System.Windows.Automation.AutomationProperties.SetName(close, "关闭");
                close.Click += (_, _) => CloseFleetDialog();
            }
            else close = FleetAction(closeLabel, CloseFleetDialog);
            DockPanel.SetDock(close, Dock.Right); titleRow.Children.Add(close);
        }
        if (titleOverline is null) titleRow.Children.Add(Text(title, 24, Primary, true));
        else
        {
            var heading = new StackPanel();
            heading.Children.Add(Text(titleOverline, 11, Accent, true));
            heading.Children.Add(Text(title, 24, Primary, true));
            titleRow.Children.Add(heading);
        }
        form.Children.Add(titleRow);
        form.Children.Add(Text(description, 12, Secondary));
        form.Children.Add(new Border { Height = titleOverline is null ? 16 : 8 }); form.Children.Add(content);
        ApplyFleetTypography(form);
        buttons.Margin = new Thickness(0, 18, 0, 0);
        buttons.UseLayoutRounding = true;
        buttons.SnapsToDevicePixels = true;
        foreach (var footerButton in buttons.Children.OfType<Button>())
        {
            footerButton.UseLayoutRounding = true;
            footerButton.SnapsToDevicePixels = true;
            footerButton.VerticalAlignment = VerticalAlignment.Center;
        }
        if (footerNote is null) form.Children.Add(buttons);
        else
        {
            var footer = new Grid { Margin = new Thickness(0, 18, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            footer.ColumnDefinitions.Add(new ColumnDefinition());
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var note = Text(footerNote, 12, Muted);
            note.Margin = new Thickness(0, 0, 16, 0); note.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(note, 0); footer.Children.Add(note);
            buttons.Margin = new Thickness(0); buttons.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(buttons, 1); footer.Children.Add(buttons);
            form.Children.Add(footer);
        }
        // Keep the final button outline inside the ScrollViewer's measured content
        // at fractional DPI scales instead of letting its bottom edge be clipped.
        form.Children.Add(new Border { Height = 3, SnapsToDevicePixels = true });
        ApplyFleetTypography(form);
        var availableWidth = Math.Max(320, ActualWidth - 44);
        var width = Math.Min(preferredWidth ?? Math.Min(710, Math.Max(380, ActualWidth - 70)), availableWidth);
        var scrollViewer = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (titleOverline is not null)
            scrollViewer.Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(scrollViewer.ScrollToTop), System.Windows.Threading.DispatcherPriority.ContextIdle);
        var body = new Border
        {
            Width = width, MaxHeight = Math.Max(320, ActualHeight - (titleOverline is null ? 60 : 24)),
            Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), Padding = new Thickness(26),
            Child = scrollViewer,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = Transform.Identity,
            SnapsToDevicePixels = true, UseLayoutRounding = true
        };
        var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(195, 3, 9, 16)), Children = { body } };
        var overlay = new Border { Child = shade };
        _fleetDialogClosedCallback = onClosed;
        if (animate) PresentFleetOverlay(overlay, body, origin, originInRoot);
        else { _fleetOverlay = overlay; System.Windows.Controls.Panel.SetZIndex(overlay, 2000); Root.Children.Add(overlay); ApplyFleetTypography(overlay); System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(overlay, true); }
    }
    private void TransitionFleetDialog(Action showNext)
    {
        var previous = _fleetOverlay;
        if (previous is null) { showNext(); return; }
        var fade = new DoubleAnimation(previous.Opacity, 0, TimeSpan.FromMilliseconds(110)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_fleetOverlay, previous)) return;
            Root.Children.Remove(previous);
            _fleetOverlay = null;
            showNext();
        };
        previous.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }
    private void ShowFleetToast(string message, NotificationTone tone = NotificationTone.Information) => ShowNotificationBubble(message, tone);
    private ComboBox FleetNumberPicker(Guid? exceptShipId, string preferredNumber, double hoverScale = 1.018)
    {
        var available = FleetManagement.AvailableNumbers(_vm.Ships, exceptShipId).ToList();
        if (exceptShipId is not null && _vm.Ships.Any(ship => ship.Id == exceptShipId && ship.Number == preferredNumber) && !available.Contains(preferredNumber))
            available.Insert(0, preferredNumber);
        var picker = new ComboBox
        {
            ItemsSource = available,
            SelectedItem = available.FirstOrDefault(number => number == preferredNumber) ?? available.FirstOrDefault(),
            IsEditable = false, IsTextSearchEnabled = true, Height = 40, MinWidth = 132,
            Padding = new Thickness(10, 4, 8, 4), Margin = new Thickness(0, 5, 0, 12),
            Foreground = Primary, Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1),
            FontFamily = (System.Windows.Media.FontFamily)FindResource("InterfaceFontFamily"), FontSize = 14, FontWeight = FontWeights.ExtraBold
        };
        AddFleetHoverScale(picker, hoverScale);
        return picker;
    }

    private void EditShip(Ship? existing, FrameworkElement? origin = null, Point? originInRoot = null)
    {
        if (_isLoading || _fleetOverlay is not null) return;
        if (existing is null) { ShowShipCatalogPicker(origin: origin); return; }
        ShowShipProfileEditor(existing, origin, originInRoot);
    }
    private async Task DeleteShipFromEditorAsync(Ship ship)
    {
        if (_fleetOverlay is null || !_vm.Ships.Contains(ship)) return;
        var modelChinese = string.IsNullOrWhiteSpace(ship.ModelNameChinese) ? ship.Model : ship.ModelNameChinese;
        var modelEnglish = string.IsNullOrWhiteSpace(ship.ModelNameEnglish) ? ship.Model : ship.ModelNameEnglish;
        var modelName = modelChinese.Equals(modelEnglish, StringComparison.OrdinalIgnoreCase) ? modelChinese : $"{modelChinese} / {modelEnglish}";
        var prompt = $"确定删除这艘舰船吗？此操作无法撤销。\n\n编号：#{ship.Number}\n档案名称：{ship.Name}\n舰船型号：{modelName}";
        if (MessageBox.Show(this, prompt, "确认删除舰船", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        var originalIndex = _vm.Ships.IndexOf(ship);
        var wasCompared = _vm.SelectedForCompare.Contains(ship);
        _vm.Ships.Remove(ship);
        _vm.SelectedForCompare.Remove(ship);
        if (await PersistFleetAsync())
        {
            DismissSavedFleetDialog();
            Render();
            ShowFleetToast($"舰船已删除 · {ship.Name} · #{ship.Number}", NotificationTone.Success);
            return;
        }
        _vm.Ships.Insert(Math.Clamp(originalIndex, 0, _vm.Ships.Count), ship);
        if (wasCompared) _vm.SelectedForCompare.Add(ship);
        _vm.NotifyChanged();
    }
}
