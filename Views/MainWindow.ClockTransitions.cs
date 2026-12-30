using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;
public partial class MainWindow
{
    private const int PageFadeInDurationMs = 160;
    private static readonly BitmapSource ClockBurstAtlas = LoadClockBurstAtlas();
    private static readonly ImageBrush[] ClockBurstFrames = CreateClockBurstFrames();
    private ClockTransitionSurface? _clockTransitionSurface;
    private bool _navigationInProgress, _pageFadeInProgress, _deferPageAppearance;
    private string? _navigationTarget, _queuedPage;
    private bool _openSettingsAfterNavigation;
    private Canvas? _outgoingPageLayer;
    private ContentControl? _outgoingPageHost;
    private bool _outgoingPageFadeFinished;
    private EventHandler? _navigationTextPreparationHandler;
    private List<StarCitizenFleetManager.Resources.CrispTextBlock> _navigationTextBlocks = [];
    private int _navigationRasterPreparationVersion;

    private void Navigate(string page)
    {
        if (_settingsOverlayOpen || !_pages.Contains(page)) return;
        if (_isLoading) { _queuedPage = page; return; }
        if (page == "舰队")
        {
            if (_fleetWarmupHandler is not null) CancelFleetPageWarmup();
        }
        else CancelFleetPageWarmup();
        if (_navigationInProgress)
        {
            if (_returningHomeClock && _page == "首页" && page != _navigationTarget && _content.IsHitTestVisible)
            {
                CancelHomeClockTransition(); ClearOutgoingPage();
                if (_homeClockPanel is not null) _homeClockPanel.Opacity = 1;
                _returningHomeClock = false; _navigationInProgress = false;
                _navigationTarget = null; _queuedPage = null; _pageFadeInProgress = false;
                _content.BeginAnimation(OpacityProperty, null); _content.Opacity = 1; Navigate(page);
            }
            else _queuedPage = page == _navigationTarget ? null : page;
            return;
        }
        if (_page == page) return;
        if (page != "星枢") _showStarHubMinesweeper = false;
        var fromHome = _page == "首页";
        var outgoingClock = _homeClockPanel;
        var start = ClockCenter(fromHome ? _homeClockDial : _headerClockPanel)
            ?? (fromHome ? GetHomeClockFallbackCenter() : GetHeaderClockFallbackCenter());
        var headerDestination = ClockCenter(_headerClockPanel) ?? GetHeaderClockFallbackCenter();
        CancelHomeClockTransition(); StopCompanionAnimation(); PauseAmbientAnimation();
        _navigationInProgress = true; _navigationTarget = page; _content.IsHitTestVisible = false;
        var version = ++_navigationTransitionVersion; ++_pageTransitionVersion; _pageFadeInProgress = true;
        foreach (var hand in new[] { _hourHandTransform, _minuteHandTransform, _secondHandTransform })
        {
            if (hand is null) continue;
            var angle = hand.Angle; hand.BeginAnimation(RotateTransform.AngleProperty, null); hand.Angle = angle;
        }
        if (!IsLoaded || !IsVisible || WindowState == WindowState.Minimized)
        {
            _page = page; _returningHomeClock = false; _pageFadeInProgress = false; Render(); return;
        }
        // Retain the actual old page at its screen bounds while the new live page
        // completes its first layout/render below it. Nothing is rebuilt at impact.
        RetainOutgoingPage();
        _returningHomeClock = page == "首页"; _page = page;
        var preparation = Stopwatch.StartNew();
        _deferPageAppearance = true;
        try { Render(); } finally { _deferPageAppearance = false; }
        // Returning home collapses the module bar and creates a fresh dial in
        // the same pass. Force that final arrange before reading its center;
        // otherwise TransformToAncestor can return the pre-layout position and
        // place the burst visibly above/aside the dial.
        if (page == "首页") Root.UpdateLayout();
        if (_headerClockPanel is not null) _headerClockPanel.Opacity = .001;
        ApplicationRuntime.LogStartup($"navigation-build page={page} ms={preparation.Elapsed.TotalMilliseconds:F1}");
        // Start motion immediately. The previous page remains underneath while
        // the actual WPF target tree is laid out and its text is prepared in slices.
        StartPreparedNavigation(fromHome, start, headerDestination, outgoingClock, version);
        PrepareNavigationTextInSlices(page, fromHome, version, preparation);
    }

    private void RetainOutgoingPage()
    {
        ClearOutgoingPage();
        if (_content.Content is not UIElement outgoing || _content.ActualWidth <= 0 || _content.ActualHeight <= 0) return;
        var origin = _content.TransformToAncestor(Root).Transform(new Point());
        var host = new ContentControl
        {
            Width = _content.ActualWidth, Height = _content.ActualHeight,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            Background = Bg, IsHitTestVisible = false, Opacity = .999
        };
        _content.Content = null; host.Content = outgoing;
        var layer = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        Canvas.SetLeft(host, origin.X); Canvas.SetTop(host, origin.Y);
        layer.Children.Add(host); System.Windows.Controls.Panel.SetZIndex(layer, 50); Root.Children.Add(layer);
        _outgoingPageLayer = layer; _outgoingPageHost = host;
    }

    private void StartPreparedNavigation(bool fromHome, Point start, Point headerDestination,
        FrameworkElement? outgoingClock, int version)
    {
        if (_page != "首页" && fromHome) ExpandModuleBarFromCenter();
        else SetModuleBarVisibility(_page != "首页", immediate: true);
        if (_page == "首页")
        {
            if (_homeModuleEntranceTiles.Count > 0) BeginHomeModuleEntrance(_homeModuleEntranceTiles.ToArray());
            if (_homeGameStatsEntrancePanel is { } stats) BeginHomeGameStatsEntrance(stats);
            BeginClockSurface(true, start, ClockCenter(_homeClockDial) ?? GetHomeClockFallbackCenter(), null, version);
        }
        else if (fromHome) BeginClockSurface(false, start, headerDestination, outgoingClock, version);
        else if (_headerClockPanel is not null) _headerClockPanel.Opacity = 1;
    }

    private void RevealPreparedNavigationPage(bool fromHome, int version)
    {
        if (version != _navigationTransitionVersion || !_navigationInProgress) return;
        _content.Visibility = Visibility.Visible;
        _content.Opacity = .001;
        if (_outgoingPageHost is { } host)
        {
            // Cross-fade both page trees on the same clock. Previously the old
            // page faded out in 170 ms while the new one took 300 ms (and Home
            // delayed its fade by 100 ms), briefly exposing the shell background.
            var delayMs = fromHome ? 35 : 0;
            var fade = new DoubleAnimation(.999, 0, TimeSpan.FromMilliseconds(PageFadeInDurationMs))
            {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            fade.Completed += (_, _) =>
            {
                if (version != _navigationTransitionVersion) return;
                // Releasing a large Fleet tree raises hundreds of Unloaded events.
                // Keep it transparent until all motion has finished, then release it.
                host.Opacity = 0; host.BeginAnimation(OpacityProperty, null);
                _outgoingPageFadeFinished = true; TryCompleteNavigation();
            };
            host.BeginAnimation(OpacityProperty, fade);
        }
        AnimatePage(fromHome ? 100 : 20, prepared: true);
    }

    private void PrepareNavigationTextInSlices(string page, bool fromHome, int version, Stopwatch preparation)
    {
        var pending = new Stack<DependencyObject>();
        var textBlocks = new List<StarCitizenFleetManager.Resources.CrispTextBlock>();
        var visited = new HashSet<DependencyObject>();
        void Collect(DependencyObject root)
        {
            pending.Push(root);
            while (pending.Count > 0)
            {
                var element = pending.Pop();
                if (!visited.Add(element)) continue;
                if (element is StarCitizenFleetManager.Resources.CrispTextBlock text)
                {
                    text.DeferUnpreparedRasterization = true;
                    textBlocks.Add(text);
                    continue;
                }
                foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>()) pending.Push(child);
                if (element is Visual || element is System.Windows.Media.Media3D.Visual3D)
                    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++) pending.Push(VisualTreeHelper.GetChild(element, i));
            }
        }
        if (_content.Content is DependencyObject pageRoot) Collect(pageRoot);
        if (_headerPageText is not null) Collect(_headerPageText);
        if (_headerClockPanel is not null) Collect(_headerClockPanel);

        _navigationTextBlocks = textBlocks;
        var preparationVersion = ++_navigationRasterPreparationVersion;
        var next = 0;
        var prepared = 0;
        var largestBatchMs = 0d;
        void PrepareBatch(object? sender, EventArgs args)
        {
            if (preparationVersion != _navigationRasterPreparationVersion ||
                version != _navigationTransitionVersion || !_navigationInProgress) return;
            var batch = Stopwatch.StartNew();
            var attempted = 0;
            while (next < textBlocks.Count && attempted < 16)
            {
                var text = textBlocks[next++];
                if (text.RenderSize.Width <= 0 || text.RenderSize.Height <= 0 || !text.IsVisible) continue;
                attempted++;
                if (text.PrepareRaster()) prepared++;
            }
            largestBatchMs = Math.Max(largestBatchMs, batch.Elapsed.TotalMilliseconds);
            if (next < textBlocks.Count)
                return;
            if (_navigationTextPreparationHandler is { } handler) CompositionTarget.Rendering -= handler;
            _navigationTextPreparationHandler = null;
            foreach (var text in textBlocks)
            {
                text.DeferUnpreparedRasterization = false;
                text.InvalidateVisual();
            }
            _navigationTextBlocks = [];
            ApplicationRuntime.LogStartup($"navigation-text-prepared page={page} count={prepared}/{textBlocks.Count} ms={preparation.Elapsed.TotalMilliseconds:F1} max-batch-ms={largestBatchMs:F1}");
            ApplicationRuntime.LogStartup($"navigation-reveal-start page={page} ms={preparation.Elapsed.TotalMilliseconds:F1}");
            RevealPreparedNavigationPage(fromHome, version);
        }

        if (textBlocks.Count == 0)
        {
            RevealPreparedNavigationPage(fromHome, version);
            return;
        }
        _navigationTextPreparationHandler = PrepareBatch;
        CompositionTarget.Rendering += _navigationTextPreparationHandler;
    }

    private void CancelNavigationTextPreparation()
    {
        ++_navigationRasterPreparationVersion;
        if (_navigationTextPreparationHandler is { } handler) CompositionTarget.Rendering -= handler;
        _navigationTextPreparationHandler = null;
        foreach (var text in _navigationTextBlocks)
        {
            text.DeferUnpreparedRasterization = false;
            text.InvalidateVisual();
        }
        _navigationTextBlocks = [];
    }

    private void ClearOutgoingPage()
    {
        if (_outgoingPageHost is { } host) { host.BeginAnimation(OpacityProperty, null); host.Content = null; }
        if (_outgoingPageLayer is { } layer) Root.Children.Remove(layer);
        _outgoingPageHost = null; _outgoingPageLayer = null;
        _outgoingPageFadeFinished = false;
    }

    private void TryCompleteNavigation()
    {
        if (_pageFadeInProgress || _homeClockTransitionLayer is not null || _returningHomeClock) return;
        if (_outgoingPageLayer is not null)
        {
            if (!_outgoingPageFadeFinished) return;
            ClearOutgoingPage();
        }
        _navigationInProgress = false; _navigationTarget = null;
        _content.IsHitTestVisible = true; _content.CacheMode = null; UpdateClock();
        var next = _queuedPage; _queuedPage = null;
        if (_openSettingsAfterNavigation) { _openSettingsAfterNavigation = false; ToggleSettingsOverlay(); }
        else if (next is not null && next != _page) Navigate(next);
        if (_page == "首页") ScheduleFleetPageWarmup();
        StartAmbientAnimation(); RefreshCompanionAnimation();
    }

    private void BeginClockSurface(bool returning, Point start, Point destination,
        FrameworkElement? outgoingClock, int navigationVersion)
    {
        var layer = new Canvas { IsHitTestVisible = false, ClipToBounds = false, UseLayoutRounding = false, SnapsToDevicePixels = false };
        var clock = returning ? _homeClockPanel : _headerClockPanel;
        if (clock is not null) { clock.BeginAnimation(OpacityProperty, null); clock.Opacity = 0; }
        ScaleTransform? collapse = null;
        if (!returning && outgoingClock is not null)
        {
            outgoingClock.RenderTransformOrigin = new Point(.5, .5);
            outgoingClock.RenderTransform = collapse = new ScaleTransform(1, 1);
        }
        var transitionVersion = ++_homeClockTransitionVersion;
        var surface = new ClockTransitionSurface(returning, start, destination, Accent.Color, ClockBurstFrames, progress =>
        {
            var ms = progress * (returning ? ClockTransitionSurface.ReturnDurationMs : ClockTransitionSurface.LeaveDurationMs);
            if (collapse is not null)
            {
                var t = Math.Clamp(ms / 60, 0, 1);
                collapse.ScaleX = collapse.ScaleY = 1 - .975 * (1 - Math.Pow(1 - t, 3));
            }
            if (clock is not null)
            {
                var reveal = returning ? (ms - (255 + 52 * 1000d / 120 - 120)) / 220 : (ms - 290) / 110;
                var t = Math.Clamp(reveal, 0, 1); clock.Opacity = t * t * (3 - 2 * t);
            }
        }, ApplicationRuntime.LogStartup) { Width = Root.ActualWidth, Height = Root.ActualHeight };
        layer.Children.Add(surface); System.Windows.Controls.Panel.SetZIndex(layer, 100); Root.Children.Add(layer);
        _homeClockTransitionLayer = layer; _clockTransitionSurface = surface;
        ApplicationRuntime.LogStartup($"clock-surface-start {(returning ? "return" : "leave")} from=({start.X:F1},{start.Y:F1}) to=({destination.X:F1},{destination.Y:F1})");
        surface.Start(() =>
        {
            if (navigationVersion != _navigationTransitionVersion || transitionVersion != _homeClockTransitionVersion ||
                !ReferenceEquals(_homeClockTransitionLayer, layer)) return;
            Root.Children.Remove(layer); _homeClockTransitionLayer = null; _clockTransitionSurface = null;
            if (clock is not null) clock.Opacity = 1;
            _returningHomeClock = false; TryCompleteNavigation();
        });
    }

    private Point? ClockCenter(FrameworkElement? element)
    {
        if (element is null || element.ActualWidth <= 0 || !IsLoaded) return null;
        try { return element.TransformToAncestor(Root).Transform(new Point(element.ActualWidth / 2, element.ActualHeight / 2)); }
        catch (InvalidOperationException) { return null; }
    }

    private void CancelHomeClockTransition()
    {
        CancelNavigationTextPreparation();
        ++_homeClockTransitionVersion;
        _clockTransitionSurface?.Stop(); _clockTransitionSurface = null;
        if (_homeClockTransitionLayer is { } layer) Root.Children.Remove(layer);
        _homeClockTransitionLayer = null;
    }

    private void CompleteNavigationImmediately()
    {
        if (!_navigationInProgress) return;
        CancelNavigationTextPreparation();
        ++_navigationTransitionVersion; ++_pageTransitionVersion;
        CancelHomeClockTransition(); ClearOutgoingPage(); CancelHomeModuleEntrance();
        _content.BeginAnimation(OpacityProperty, null); _content.Opacity = 1;
        _content.Visibility = Visibility.Visible;
        if (_homeClockPanel is not null) _homeClockPanel.Opacity = 1;
        if (_headerClockPanel is not null) _headerClockPanel.Opacity = _page == "首页" ? 0 : 1;
        SetModuleBarVisibility(_page != "首页", immediate: true);
        _returningHomeClock = false; _pageFadeInProgress = false;
        TryCompleteNavigation();
    }

    private static BitmapSource LoadClockBurstAtlas()
    {
        var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri("pack://application:,,,/Resources/ClockBurst120.png", UriKind.Absolute);
        bitmap.EndInit(); bitmap.Freeze(); return bitmap;
    }
    private static ImageBrush[] CreateClockBurstFrames()
    {
        var frames = new ImageBrush[52];
        for (var frame = 0; frame < frames.Length; frame++)
        {
            var brush = new ImageBrush(ClockBurstAtlas)
            {
                Viewbox = new Rect(frame % 8 * 544, frame / 8 * 192, 544, 192), ViewboxUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, 1, 1), ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
                Stretch = Stretch.Fill, TileMode = TileMode.None
            };
            brush.Freeze(); frames[frame] = brush;
        }
        return frames;
    }
    private Point GetHeaderClockFallbackCenter() => new(Math.Max(18, Root.ActualWidth - 54), Math.Max(18, 30));
    private Point GetHomeClockFallbackCenter() => Root.ActualWidth <= 0 || Root.ActualHeight <= 0
        ? new Point(180, 300) : new Point(Root.ActualWidth * (1.25 / 4.95 / 2), Root.ActualHeight / 2);
}

