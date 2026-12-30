using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private sealed record PreparedFleetPage(UIElement Page, ContentControl Host, Action RestoreState, string DataSignature);
    private PreparedFleetPage? _preparedFleetPage;
    private ContentControl? _fleetWarmupHost;
    private EventHandler? _fleetWarmupHandler;
    private DispatcherTimer? _fleetWarmupTimer;
    private int _fleetWarmupVersion;

    private void ScheduleFleetPageWarmup()
    {
        if (_preparedFleetPage is not null || _fleetWarmupTimer is not null) return;
        _fleetWarmupTimer = new DispatcherTimer(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(1400) };
        _fleetWarmupTimer.Tick += (_, _) =>
        {
            _fleetWarmupTimer?.Stop(); _fleetWarmupTimer = null;
            if (_page == "首页" && !_navigationInProgress && !_settingsOverlayOpen && !_isLoading &&
                IsLoaded && IsVisible && WindowState != WindowState.Minimized)
                BeginFleetPageWarmup();
        };
        _fleetWarmupTimer.Start();
    }

    private void BeginFleetPageWarmup()
    {
        if (_preparedFleetPage is not null || _fleetWarmupHost is not null || _page != "首页" || _navigationInProgress) return;
        var started = Stopwatch.StartNew();
        var page = Fleet();
        var rows = _fleetRowsPanel;
        var scroll = _fleetRowsScrollViewer;
        var viewport = _fleetRowsViewportHost;
        var switcher = _fleetViewSwitcherHost;
        var driving = _fleetDrivingBarHost;
        var tools = _fleetToolsPanel;
        var warning = _fleetWarningPanel;
        var reorder = _reorderLocationsView;
        var drivingId = _fleetDisplayedDrivingShipId;
        var confidence = _fleetConfidenceLabels.ToArray();
        var durations = _fleetDrivingDurationLabels.ToArray();
        Action restore = () =>
        {
            _fleetRowsPanel = rows; _fleetRowsScrollViewer = scroll; _fleetRowsViewportHost = viewport;
            _fleetViewSwitcherHost = switcher; _fleetDrivingBarHost = driving; _fleetToolsPanel = tools;
            _fleetWarningPanel = warning; _reorderLocationsView = reorder; _fleetDisplayedDrivingShipId = drivingId;
            _fleetConfidenceLabels.Clear(); _fleetConfidenceLabels.AddRange(confidence);
            _fleetDrivingDurationLabels.Clear(); _fleetDrivingDurationLabels.AddRange(durations);
        };

        var origin = _content.TransformToAncestor(Root).Transform(new Point());
        var host = new ContentControl
        {
            Width = _content.ActualWidth,
            Height = Math.Max(1, _content.ActualHeight - 88),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false,
            Opacity = .001,
            Content = page
        };
        var layer = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        Canvas.SetLeft(host, origin.X); Canvas.SetTop(host, origin.Y + 88);
        layer.Children.Add(host); System.Windows.Controls.Panel.SetZIndex(layer, 5); Root.Children.Add(layer);
        _fleetWarmupHost = host;

        var pending = new Stack<DependencyObject>();
        var visited = new HashSet<DependencyObject>();
        var texts = new List<StarCitizenFleetManager.Resources.CrispTextBlock>();
        pending.Push(page);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (!visited.Add(element)) continue;
            if (element is StarCitizenFleetManager.Resources.CrispTextBlock text)
            {
                text.DeferUnpreparedRasterization = true; texts.Add(text); continue;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>()) pending.Push(child);
            if (element is Visual || element is System.Windows.Media.Media3D.Visual3D)
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++) pending.Push(VisualTreeHelper.GetChild(element, i));
        }
        if (texts.Count == 0)
        {
            FinishFleetWarmup(page, host, restore, texts, started, 0, 0);
            return;
        }

        var version = ++_fleetWarmupVersion;
        var index = 0; var ready = 0; var largestBatch = 0d;
        _fleetWarmupHandler = (_, _) =>
        {
            if (version != _fleetWarmupVersion || !ReferenceEquals(_fleetWarmupHost, host)) return;
            var batch = Stopwatch.StartNew(); var attempted = 0;
            while (index < texts.Count && attempted < 16)
            {
                var text = texts[index++];
                if (text.RenderSize.Width <= 0 || text.RenderSize.Height <= 0 || !text.IsVisible) continue;
                attempted++;
                if (text.PrepareRaster()) ready++;
            }
            largestBatch = Math.Max(largestBatch, batch.Elapsed.TotalMilliseconds);
            if (index < texts.Count) return;
            if (_fleetWarmupHandler is { } handler) CompositionTarget.Rendering -= handler;
            _fleetWarmupHandler = null;
            FinishFleetWarmup(page, host, restore, texts, started, ready, largestBatch);
        };
        CompositionTarget.Rendering += _fleetWarmupHandler;
    }

    private void FinishFleetWarmup(UIElement page, ContentControl host, Action restore,
        IReadOnlyList<StarCitizenFleetManager.Resources.CrispTextBlock> texts, Stopwatch started, int ready, double largestBatch)
    {
        foreach (var text in texts)
        {
            text.DeferUnpreparedRasterization = false;
            text.InvalidateVisual();
        }
        _preparedFleetPage = new PreparedFleetPage(page, host, restore, FleetPageDataSignature());
        ApplicationRuntime.LogStartup($"fleet-page-prepared text={ready}/{texts.Count} ms={started.Elapsed.TotalMilliseconds:F1} max-batch-ms={largestBatch:F1}");
    }

    private UIElement? TakePreparedFleetPage()
    {
        if (_preparedFleetPage is not { } prepared) return null;
        if (!string.Equals(prepared.DataSignature, FleetPageDataSignature(), StringComparison.Ordinal))
        { CancelFleetPageWarmup(); return null; }
        _preparedFleetPage = null;
        prepared.Host.Content = null;
        if (prepared.Host.Parent is Panel panel) panel.Children.Remove(prepared.Host);
        _fleetWarmupHost = null;
        prepared.RestoreState();
        return prepared.Page;
    }

    private string FleetPageDataSignature() => string.Join('\u001f', _vm.Ships
        .OrderBy(ship => ship.Id)
        .Select(ship => string.Join('\u001e', ship.Id, ship.Number, ship.ModelId, ship.Name, ship.Model, ship.Manufacturer,
            ship.Location, ship.Notes, ship.ImagePath, ship.IsStored, ship.IsPinned, ship.IsDriving,
            ship.DrivingDurationSeconds, ship.ModifiedAt.Ticks, ship.Status.Availability, ship.Status.Missiles,
            ship.Status.Ammunition, ship.Status.Hull, ship.Status.DamagePercent, ship.Status.NeedsResupply,
            ship.StatusNeedsUpdate)));

    private void CancelFleetPageWarmup()
    {
        if (_fleetWarmupTimer is null && _fleetWarmupHandler is null && _preparedFleetPage is null && _fleetWarmupHost is null) return;
        _fleetWarmupTimer?.Stop(); _fleetWarmupTimer = null;
        ++_fleetWarmupVersion;
        if (_fleetWarmupHandler is { } handler) CompositionTarget.Rendering -= handler;
        _fleetWarmupHandler = null;
        _preparedFleetPage = null;
        if (_fleetWarmupHost?.Parent is Panel panel)
        {
            var host = _fleetWarmupHost;
            if (host.Content is DependencyObject root)
            {
                var pending = new Stack<DependencyObject>(); var visited = new HashSet<DependencyObject>(); pending.Push(root);
                while (pending.Count > 0)
                {
                    var element = pending.Pop(); if (!visited.Add(element)) continue;
                    if (element is StarCitizenFleetManager.Resources.CrispTextBlock text)
                    { text.DeferUnpreparedRasterization = false; text.InvalidateVisual(); continue; }
                    foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>()) pending.Push(child);
                    if (element is Visual || element is System.Windows.Media.Media3D.Visual3D)
                        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++) pending.Push(VisualTreeHelper.GetChild(element, i));
                }
            }
            host.Content = null; panel.Children.Remove(host);
        }
        _fleetWarmupHost = null;
        _fleetConfidenceLabels.Clear(); _fleetDrivingDurationLabels.Clear();
        _fleetRowsPanel = null; _fleetRowsScrollViewer = null; _fleetRowsViewportHost = null;
        _fleetViewSwitcherHost = null; _fleetDrivingBarHost = null; _fleetToolsPanel = null; _fleetWarningPanel = null;
    }
}
