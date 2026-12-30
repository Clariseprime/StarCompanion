using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private Border? _drivingIndicator;
    private Brush FleetConfidenceBrush(Ship ship) => ship.StatusNeedsUpdate || FleetManagement.IsOverdue(ship, DateTimeOffset.UtcNow)
        ? Brush(ThemeColor("#C3AB77", "#876736", "#876736", "#62666B", "#F36A70")) : Secondary;
    private static Color Mix(Color from, Color to, double amount) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));
    private static Brush OverlayTint(Brush brush, byte alpha)
    {
        var color = brush is SolidColorBrush solid ? solid.Color : Colors.Transparent;
        return new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
    }
    private Border FleetShipSurface(UIElement content, bool driving, Thickness margin, Thickness? padding = null,
        string? manufacturer = null, double watermarkWidth = 0, double watermarkHeight = 0, double watermarkOpacity = .06)
    {
        var normal = driving ? Mix(Line.Color, ColorOf(ThemeColor("#6FA995", "#518A77", "#518A77", "#656A70", "#F36A70")), .52) : Line.Color;
        var fill = new LinearGradientBrush(Mix(Panel.Color, Colors.White, .012), Panel.Color, 90);
        var outline = new SolidColorBrush(normal);
        var backing = new Border
        {
            Background = fill,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            IsHitTestVisible = false
        };
        if (watermarkWidth > 0 && watermarkHeight > 0 && BrandLogo(manufacturer, "color", watermarkWidth, watermarkHeight, watermarkOpacity) is { } watermark)
        {
            var markLayer = new Grid { ClipToBounds = true, IsHitTestVisible = false };
            watermark.HorizontalAlignment = HorizontalAlignment.Center;
            watermark.VerticalAlignment = VerticalAlignment.Center;
            watermark.RenderTransformOrigin = new Point(.5, .5);
            watermark.RenderTransform = new TransformGroup
            {
                Children = { new ScaleTransform(1.30, 1.30), new RotateTransform(1) }
            };
            var listMode = watermarkWidth >= 195;
            var markSlot = new Border
            {
                Width = listMode ? 220 : 180, Height = 82,
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, listMode ? 210 : 72, 0),
                Child = watermark, IsHitTestVisible = false
            };
            markLayer.Children.Add(markSlot);
            backing.Child = markLayer;
        }
        var glow = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = Accent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Opacity = 0,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = Accent.Color,
                BlurRadius = 21,
                ShadowDepth = 0,
                Opacity = .68,
                RenderingBias = RenderingBias.Quality
            }
        };
        // Keep text and controls outside the animated transform: WPF's fractional bitmap scaling
        // of the full card made capsule glyphs, labels and buttons look soft on hover.
        var foreground = new Border
        {
            Child = content,
            Padding = padding ?? new Thickness(20),
            Background = Brushes.Transparent,
            BorderBrush = outline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            UseLayoutRounding = true,
            SnapsToDevicePixels = true
        };
        var layers = new Grid { ClipToBounds = false };
        layers.Children.Add(backing);
        layers.Children.Add(glow);
        layers.Children.Add(foreground);
        var surface = new Border
        {
            Child = layers, Margin = margin, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(12),
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        RenderOptions.SetClearTypeHint(surface, ClearTypeHint.Enabled);
        RenderOptions.SetClearTypeHint(foreground, ClearTypeHint.Enabled);
        void ChangeOutline(Color target)
        {
            var current = outline.Color;
            outline.BeginAnimation(SolidColorBrush.ColorProperty, null);
            outline.Color = target;
            outline.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(current, target, TimeSpan.FromMilliseconds(130))
            { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        surface.MouseEnter += (_, _) => ChangeOutline(Mix(normal, Accent.Color, .42));
        surface.MouseEnter += (_, _) => glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        surface.MouseLeave += (_, _) =>
        {
            ChangeOutline(normal);
            glow.BeginAnimation(OpacityProperty, new DoubleAnimation(glow.Opacity, 0, TimeSpan.FromMilliseconds(220))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        surface.Unloaded += (_, _) =>
        {
            outline.BeginAnimation(SolidColorBrush.ColorProperty, null); outline.Color = normal;
        };
        return surface;
    }
    private void StopDrivingIndicator()
    {
        _drivingPulse?.Remove(this); _drivingPulse = null;
        if (_drivingFlowRenderingHandler is { } renderingHandler)
        {
            CompositionTarget.Rendering -= renderingHandler;
            _drivingFlowRenderingHandler = null;
        }
        if (_drivingIndicator is not null)
        {
            _drivingIndicator.BeginAnimation(OpacityProperty, null);
            _drivingIndicator.Opacity = 1;
            _drivingIndicator = null;
        }
    }
    private double DrivingFlowProgress(Guid shipId, DateTime utcNow)
    {
        static double NextFlowDuration()
        {
            var roll = Random.Shared.Next(10);
            return roll switch { 0 => 1.875, <= 3 => 2.55, _ => 3.3 };
        }
        if (_drivingFlowShipId != shipId || _drivingFlowCycleStartedUtc == default)
        {
            _drivingFlowShipId = shipId;
            _drivingFlowCycleStartedUtc = utcNow;
            _drivingFlowCycleDurationSeconds = NextFlowDuration();
        }
        var elapsed = (utcNow - _drivingFlowCycleStartedUtc).TotalSeconds;
        while (elapsed >= _drivingFlowCycleDurationSeconds)
        {
            _drivingFlowCycleStartedUtc = _drivingFlowCycleStartedUtc.AddSeconds(_drivingFlowCycleDurationSeconds);
            _drivingFlowCycleDurationSeconds = NextFlowDuration();
            elapsed = (utcNow - _drivingFlowCycleStartedUtc).TotalSeconds;
        }
        return Math.Clamp(elapsed / _drivingFlowCycleDurationSeconds, 0, 1);
    }
    private UIElement BuildDrivingStatusBar()
    {
        StopDrivingIndicator();
        _fleetConfidenceLabels.RemoveAll(item => Equals(item.Label.Tag, "driving-status"));
        var ship = _vm.DrivingShip;
        if (ship is null) return new Border { Height = 0 };
        var stateColor = Brush(ThemeColor("#89BFAE", "#387460", "#387460", "#3F454B", "#FF666C"));
        var drivingGreen = ColorOf("#12C982");
        var ledGlow = new DropShadowEffect
        {
            Color = drivingGreen, BlurRadius = 7, ShadowDepth = 0, Opacity = .72,
            RenderingBias = RenderingBias.Performance
        };
        var dot = new Border
        {
            Width = 6.6, Height = 6.6, CornerRadius = new CornerRadius(3.3),
            Background = new SolidColorBrush(drivingGreen), Effect = ledGlow,
            Margin = new Thickness(0, 0, 7.7, 0), VerticalAlignment = VerticalAlignment.Center
        };
        _drivingIndicator = dot;
        var heading = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(dot);
        var labelGlow = new DropShadowEffect
        {
            Color = drivingGreen, BlurRadius = 7, ShadowDepth = 0, Opacity = .78,
            RenderingBias = RenderingBias.Performance
        };
        var label = Text("正在驾驶", 13.2, Brush("#12C982"), true);
        label.Effect = labelGlow; label.Margin = new Thickness(0, 2.2, 12, 0); heading.Children.Add(label);
        var names = FleetShipNames(ship);
        var title = Text("", 18, Primary, true);
        title.Inlines.Add(new Run($"#{ship.Number}  "));
        if (names.Maker.Length > 0) title.Inlines.Add(new Run(names.Maker + " ") { FontStyle = FontStyles.Italic });
        title.Inlines.Add(new Run(names.Title)); title.Margin = new Thickness(0, 0, 10, 0); heading.Children.Add(title);
        if (names.English.Length > 0)
        {
            var english = Text(names.English, 12, Secondary); english.Margin = new Thickness(0, 4, 0, 0); heading.Children.Add(english);
        }
        var details = new StackPanel(); details.Children.Add(heading);
        var metrics = FleetMetricsLine(ship, compact: false);
        metrics.Margin = new Thickness(0, 8, 0, 0); details.Children.Add(metrics);
        var confidence = Text(FleetManagement.Confidence(ship, DateTimeOffset.UtcNow), 12, FleetConfidenceBrush(ship));
        confidence.Tag = "driving-status"; confidence.Margin = new Thickness(0, 4, 0, 0);
        _fleetConfidenceLabels.Add((ship, confidence)); details.Children.Add(confidence);
        var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var update = FleetOperationButton("更新状态", Brush("#B9F1E2"), Brush("#18332F"), Brush("#A8E5D5"), Brush("#A8EAD9"), Brush("#91D9C5"), 108, prominent: true, hoverScale: 1.018);
        update.MinWidth = 108; update.MinHeight = 42; update.Padding = new Thickness(13, 8, 15, 8); update.Margin = new Thickness(0, 2, 8, 2); update.FontSize = 13;
        update.VerticalAlignment = VerticalAlignment.Center;
        SetFleetButtonIconLabel(update, "M13.2,4.2 A5.3,5.3 0 0 0 3.5,6 L2,8 M2,4 L2,8 L6,8 M2.8,11.8 A5.3,5.3 0 0 0 12.5,10 L14,8 M14,12 L14,8 L10,8", iconForeground: Brush("#20A77D"));
        update.Click += (_, _) => UpdateShipStatus(ship); controls.Children.Add(update);
        var end = FleetOperationButton("结束驾驶", Brush("#DCE8FF"), Brush("#20283B"), Brush("#C7D8F5"), Brush("#CEDDFA"), Brush("#BBCDF0"), 104, hoverScale: 1.018);
        end.MinWidth = 104; end.MinHeight = 42; end.Padding = new Thickness(12, 8, 13, 8); end.FontSize = 13;
        end.VerticalAlignment = VerticalAlignment.Center;
        SetFleetButtonIconLabel(end, "M9.7,11.5 L11.2,6.3 M11.2,6.3 L12.8,2.2 M11.4,2 L15.3,2 L14.5,5 L11.7,5.1 M4.1,11.4 L12.7,11.4 Q14.2,11.4 14.2,12.8 L14.2,13.8 Q14.2,15 12.7,15 L3.1,15 Q1.7,15 1.7,13.8 L1.7,12.8 Q1.7,11.4 3.1,11.4 Z", iconForeground: Brush("#7854D8"));
        end.Click += async (_, _) => await RunFleetOperationAsync(async () =>
        {
            var wasDriving = ship.IsDriving;
            var drivingStartedAt = ship.DrivingBeganAtUtc ?? ship.DrivingStartedAtUtc;
            ship.IsDriving = false;
            if (await PersistFleetAsync())
            {
                RefreshFleetDrivingState();
                if (wasDriving) NotifyDrivingEnded(ship, drivingStartedAt);
            }
        });
        controls.Children.Add(end);
        var journal = FlightJournalButton(ship);
        journal.MinHeight = 42; journal.MinWidth = 108;
        controls.Children.Add(journal);
        controls.Width = 384; controls.ItemWidth = 128; controls.ItemHeight = 48;
        foreach (var action in controls.Children.OfType<Button>()) ConfigureFleetActionSize(action, false);
        var layout = new Grid(); layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(controls, 1); controls.Margin = new Thickness(22, 0, 0, 0);
        layout.Children.Add(details); layout.Children.Add(controls);
        layout.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 840;
            Grid.SetColumnSpan(details, narrow ? 2 : 1);
            Grid.SetRow(controls, narrow ? 1 : 0); Grid.SetColumn(controls, narrow ? 0 : 1);
            Grid.SetColumnSpan(controls, narrow ? 2 : 1);
            controls.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(22, 0, 0, 0);
        };
        var flowColor = Accent.Color;
        var frameLine = Mix(flowColor, Colors.White, .18);
        const double stripThickness = 2.8;
        const double auraThickness = 5.2;
        var flowCanvas = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        PathGeometry FlowPath(double width, double height, bool left)
        {
            var inset = 1.4;
            var corner = Math.Min(10, Math.Max(inset + 1, height / 2));
            var radius = corner - inset;
            var figure = new PathFigure { StartPoint = new Point(width / 2, height - inset), IsClosed = false, IsFilled = false };
            if (left)
            {
                figure.Segments.Add(new LineSegment(new Point(corner, height - inset), true));
                figure.Segments.Add(new ArcSegment(new Point(inset, height - corner), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true));
                figure.Segments.Add(new LineSegment(new Point(inset, corner), true));
                figure.Segments.Add(new ArcSegment(new Point(corner, inset), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true));
                figure.Segments.Add(new LineSegment(new Point(width / 2, inset), true));
            }
            else
            {
                figure.Segments.Add(new LineSegment(new Point(width - corner, height - inset), true));
                figure.Segments.Add(new ArcSegment(new Point(width - inset, height - corner), new Size(radius, radius), 0, false, SweepDirection.Counterclockwise, true));
                figure.Segments.Add(new LineSegment(new Point(width - inset, corner), true));
                figure.Segments.Add(new ArcSegment(new Point(width - corner, inset), new Size(radius, radius), 0, false, SweepDirection.Counterclockwise, true));
                figure.Segments.Add(new LineSegment(new Point(width / 2, inset), true));
            }
            var geometry = new PathGeometry(); geometry.Figures.Add(figure); return geometry;
        }
        double FlowPathLength(double width, double height)
        {
            var inset = 1.4;
            var corner = Math.Min(10, Math.Max(inset + 1, height / 2));
            var radius = corner - inset;
            return width + height - 4 * corner + Math.PI * radius;
        }
        var flowPaths = new List<(System.Windows.Shapes.Path Path, double StrokeWidth, double Blur, bool Tail, bool Left)>();
        void AddFlowStroke(bool left, double strokeWidth, double blur, Brush brush, bool tail)
        {
            var path = new System.Windows.Shapes.Path
            {
                // Fixed intensity: only the offset moves, so the light does
                // not pulse like a separate object on top of the frame.
                Opacity = tail ? .24 : .62, Stroke = brush, StrokeThickness = strokeWidth,
                StrokeDashCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false,
                Effect = new DropShadowEffect { Color = flowColor, BlurRadius = blur, ShadowDepth = 0, Opacity = 1, RenderingBias = RenderingBias.Performance }
            };
            flowCanvas.Children.Add(path);
            flowPaths.Add((path, strokeWidth, blur, tail, left));
        }
        foreach (var left in new[] { true, false })
        {
            AddFlowStroke(left, auraThickness, 22, new SolidColorBrush(Color.FromArgb(120, frameLine.R, frameLine.G, frameLine.B)), tail: true);
            AddFlowStroke(left, stripThickness, 8, new SolidColorBrush(Color.FromArgb(185, frameLine.R, frameLine.G, frameLine.B)), tail: false);
        }
        var barGlow = new DropShadowEffect
        {
            Color = flowColor, BlurRadius = 72, ShadowDepth = 0, Opacity = 1,
            RenderingBias = RenderingBias.Performance
        };
        var frame = new Border
        {
            Child = layout, Padding = new Thickness(18, 16, 18, 16),
            Background = new SolidColorBrush(Mix(Panel.Color, stateColor.Color, IsDarkTheme ? .045 : .025)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(205, frameLine.R, frameLine.G, frameLine.B)), BorderThickness = new Thickness(2.8),
            CornerRadius = new CornerRadius(10), UseLayoutRounding = true, SnapsToDevicePixels = true,
            Effect = null
        };
        var glowBaseColor = Color.FromArgb(240, frameLine.R, frameLine.G, frameLine.B);
        var deeperGlowColor = Mix(frameLine, flowColor, .30);
        var glowPeakColor = Color.FromArgb(240, deeperGlowColor.R, deeperGlowColor.G, deeperGlowColor.B);
        var glowBrush = new SolidColorBrush(glowBaseColor);
        var glowFrame = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = glowBrush,
            BorderThickness = new Thickness(2.8), CornerRadius = new CornerRadius(10),
            Effect = new BlurEffect { Radius = 58, KernelType = KernelType.Gaussian }, Opacity = .96, IsHitTestVisible = false,
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        var ambientGlowFrame = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = new SolidColorBrush(Color.FromArgb(220, frameLine.R, frameLine.G, frameLine.B)),
            BorderThickness = new Thickness(2.8), CornerRadius = new CornerRadius(10),
            Effect = barGlow, Opacity = .9, IsHitTestVisible = false,
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        var sideGlowClip = new RectangleGeometry();
        var bar = new Grid { Margin = new Thickness(0, 0, 0, 16), Tag = ship.Id, Clip = sideGlowClip };
        void UpdateSideGlowClip()
        {
            var width = bar.ActualWidth;
            var height = bar.ActualHeight;
            if (width <= 0 || height <= 0) return;
            // Keep the soft halo visible above and below the driving panel, but
            // prevent blur effects from bleeding into neighboring columns.
            const double verticalGlowAllowance = 1;
            sideGlowClip.Rect = new Rect(0, -verticalGlowAllowance, width, height + verticalGlowAllowance * 2);
        }
        bar.SizeChanged += (_, _) => UpdateSideGlowClip();
        bar.Loaded += (_, _) => UpdateSideGlowClip();
        bar.Children.Add(frame); bar.Children.Add(ambientGlowFrame); bar.Children.Add(glowFrame); bar.Children.Add(flowCanvas);
        System.Windows.Controls.Panel.SetZIndex(ambientGlowFrame, 1);
        System.Windows.Controls.Panel.SetZIndex(glowFrame, 2);
        System.Windows.Controls.Panel.SetZIndex(flowCanvas, 3);
        RenderOptions.SetClearTypeHint(frame, ClearTypeHint.Enabled);
        RenderOptions.SetClearTypeHint(bar, ClearTypeHint.Enabled);
        var pulse = new DoubleAnimation(.48, 1, TimeSpan.FromSeconds(.62))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(pulse, 45); Storyboard.SetTarget(pulse, dot); Storyboard.SetTargetProperty(pulse, new PropertyPath(OpacityProperty));
        var labelBreath = new DoubleAnimation(.72, 1, TimeSpan.FromSeconds(.72))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(labelBreath, 45); Storyboard.SetTarget(labelBreath, label); Storyboard.SetTargetProperty(labelBreath, new PropertyPath(OpacityProperty));
        var frameBreath = new DoubleAnimation(.064, 1, TimeSpan.FromSeconds(.76))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(frameBreath, 45); Storyboard.SetTarget(frameBreath, glowFrame); Storyboard.SetTargetProperty(frameBreath, new PropertyPath(OpacityProperty));
        var glowColorBreath = new ColorAnimation
        {
            From = glowBaseColor, To = glowPeakColor, Duration = TimeSpan.FromSeconds(.76),
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Timeline.SetDesiredFrameRate(glowColorBreath, 45);
        Storyboard.SetTarget(glowColorBreath, glowBrush);
        Storyboard.SetTargetProperty(glowColorBreath, new PropertyPath(SolidColorBrush.ColorProperty));
        var ambientFrameBreath = new DoubleAnimation(.016, 1, TimeSpan.FromSeconds(.9))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(ambientFrameBreath, 45); Storyboard.SetTarget(ambientFrameBreath, ambientGlowFrame); Storyboard.SetTargetProperty(ambientFrameBreath, new PropertyPath(OpacityProperty));
        var storyboard = new Storyboard();
        storyboard.Children.Add(pulse); storyboard.Children.Add(labelBreath); storyboard.Children.Add(frameBreath); storyboard.Children.Add(glowColorBreath); storyboard.Children.Add(ambientFrameBreath);
        _drivingPulse = storyboard;
        var flowConfigured = false;
        var renderAttached = false;
        var pulseRunning = false;
        EventHandler? localRenderingHandler = null;
        var flowPeriods = new double[flowPaths.Count];
        void ConfigureFlow()
        {
            var width = Math.Max(2, flowCanvas.ActualWidth);
            var height = Math.Max(2, flowCanvas.ActualHeight);
            if (width <= 2 || height <= 2) return;
            var segmentLength = Math.Clamp(width * .25, 84, 260);
            for (var index = 0; index < flowPaths.Count; index++)
            {
                var (path, strokeWidth, _, tail, left) = flowPaths[index];
                var pathLength = FlowPathLength(width, height);
                var dashLength = tail ? Math.Min(pathLength * .72, segmentLength * 1.18) : Math.Min(pathLength * .72, segmentLength);
                var dashUnits = dashLength / strokeWidth;
                var gapUnits = Math.Max(1, pathLength / strokeWidth - dashUnits);
                flowPeriods[index] = dashUnits + gapUnits;
                path.Data = FlowPath(width, height, left);
                path.StrokeDashArray = new DoubleCollection { dashUnits, gapUnits };
            }
            flowConfigured = true;
        }
        void OnRendering(object? sender, EventArgs e)
        {
            if (_fleetDriveTransitionInProgress) return;
            if (!flowConfigured) ConfigureFlow();
            if (!flowConfigured) return;
            var progress = DrivingFlowProgress(ship.Id, DateTime.UtcNow);
            for (var index = 0; index < flowPaths.Count; index++)
            {
                var path = flowPaths[index].Path;
                var phase = flowPaths[index].Tail ? (progress - .025 + 1) % 1 : progress;
                path.StrokeDashOffset = -flowPeriods[index] * phase;
            }
        }
        void StartVisuals()
        {
            if (!bar.IsLoaded || !bar.IsVisible || !IsVisible || WindowState == WindowState.Minimized) return;
            ConfigureFlow();
            if (!renderAttached)
            {
                localRenderingHandler = OnRendering;
                _drivingFlowRenderingHandler = localRenderingHandler;
                CompositionTarget.Rendering += localRenderingHandler;
                renderAttached = true;
            }
            if (!pulseRunning)
            {
                storyboard.Begin(this, true);
                pulseRunning = true;
                if (_fleetDriveTransitionInProgress) storyboard.Pause(this);
            }
        }
        void StopVisuals(bool resetVisuals)
        {
            if (renderAttached)
            {
                if (localRenderingHandler is { } handler)
                {
                    CompositionTarget.Rendering -= handler;
                    if (_drivingFlowRenderingHandler == handler) _drivingFlowRenderingHandler = null;
                    localRenderingHandler = null;
                }
                renderAttached = false;
            }
            if (pulseRunning)
            {
                storyboard.Remove(this);
                pulseRunning = false;
            }
            if (resetVisuals)
            {
                dot.BeginAnimation(OpacityProperty, null); label.BeginAnimation(OpacityProperty, null);
                glowFrame.BeginAnimation(OpacityProperty, null); ambientGlowFrame.BeginAnimation(OpacityProperty, null);
                dot.Opacity = 1; label.Opacity = 1; glowFrame.Opacity = .96; ambientGlowFrame.Opacity = .9;
            }
        }
        flowCanvas.SizeChanged += (_, _) => { flowConfigured = false; ConfigureFlow(); };
        bar.Loaded += (_, _) => StartVisuals();
        bar.IsVisibleChanged += (_, _) => { if (bar.IsVisible) StartVisuals(); else StopVisuals(resetVisuals: true); };
        bar.Unloaded += (_, _) =>
        {
            StopVisuals(resetVisuals: true);
            if (ReferenceEquals(_drivingPulse, storyboard)) { _drivingPulse = null; _drivingIndicator = null; }
        };
        bar.Loaded += (_, _) => ConfigureFlow();
        return bar;
    }
}
