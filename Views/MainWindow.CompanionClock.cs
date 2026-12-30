using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;
using ShapePath = System.Windows.Shapes.Path;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private FrameworkElement? _companionDial;
    private TranslateTransform? _companionPosition;
    private TextBlock? _clockDigitalSecondsText;
    private bool _companionRendering;
    private TimeSpan? _companionLastFrame;
    private double _companionAngle = -42 * Math.PI / 180;
    private double _companionSpeed = .35;
    private double _companionTargetSpeed = .5;
    private double _companionRetargetSeconds = 2;

    private Grid BuildCompanionClockDial()
    {
        const double scale = 290d / 384;
        var dial = new Grid { Width = 290, Height = 290, IsHitTestVisible = false };
        var face = new Canvas { Width = 290, Height = 290 };
        dial.Children.Add(face);
        var handColor = Brush(ThemeColor("#BCCBD8", "#6F6473", "#4C94AD", "#4E5359", "#E7E7E9"));
        void Ring(double radius, double thickness)
        {
            var ring = new Ellipse { Width = radius * 2 * scale, Height = radius * 2 * scale, Stroke = Line, StrokeThickness = thickness };
            Canvas.SetLeft(ring, 145 - radius * scale); Canvas.SetTop(ring, 145 - radius * scale);
            face.Children.Add(ring);
        }
        void Arc(double radius, double start, double end, double thickness)
        {
            Point OnCircle(double angle) => new(145 + Math.Cos(angle * Math.PI / 180) * radius * scale, 145 + Math.Sin(angle * Math.PI / 180) * radius * scale);
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(OnCircle(start), false, false);
                context.ArcTo(OnCircle(end), new Size(radius * scale, radius * scale), 0, false, SweepDirection.Clockwise, true, false);
            }
            geometry.Freeze();
            face.Children.Add(new ShapePath { Data = geometry, Stroke = Accent, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
        TextBlock Caption(string value, double x, double y, double width, double size, Brush color, bool bold = false)
        {
            var text = new CrispTextBlock
            {
                Text = value, Width = width, FontSize = size, Foreground = color,
                FontFamily = (FontFamily)FindResource("NumericFontFamily"),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.NoWrap
            };
            Canvas.SetLeft(text, x - width / 2); Canvas.SetTop(text, y); face.Children.Add(text);
            return text;
        }
        Ring(171, .8); Ring(184, 1);
        Arc(184, 192, 246, 1.5); Arc(171, 18, 52, 1);
        var ticks = new StreamGeometry();
        using (var context = ticks.Open())
        {
            for (var hour = 0; hour < 12; hour++)
            {
                var angle = (hour * 30 - 90) * Math.PI / 180;
                context.BeginFigure(new Point(145 + Math.Cos(angle) * 153 * scale, 145 + Math.Sin(angle) * 153 * scale), false, false);
                context.LineTo(new Point(145 + Math.Cos(angle) * 161 * scale, 145 + Math.Sin(angle) * 161 * scale), true, false);
            }
        }
        ticks.Freeze();
        face.Children.Add(new ShapePath { Data = ticks, Stroke = Accent, StrokeThickness = 1.8 * scale, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        for (var hour = 1; hour <= 12; hour++)
        {
            var angle = (hour * 30 - 90) * Math.PI / 180;
            var cardinal = hour % 3 == 0;
            var size = (cardinal ? 20 : 14) * scale;
            Caption(hour.ToString(), 145 + Math.Cos(angle) * 130 * scale, 145 + Math.Sin(angle) * 130 * scale - size * .65, 28, size, cardinal ? Primary : Muted, cardinal);
        }
        var brand = Caption("星 伴", 145, 145 - 80 * scale, 80, 11 * scale, Muted);
        brand.FontFamily = (FontFamily)FindResource("InterfaceFontFamily");
        // The readout is added before the hands, so all three needles pass above it.
        _clockDigitalText = Caption("", 145 - 10 * scale, 145 + 36 * scale, 110, 37 * scale, Primary, true);
        _clockDigitalSecondsText = Caption("", 145 + 59 * scale, 145 + 48 * scale, 28, 16 * scale, Accent, true);
        var beijing = Caption("北京时间", 145, 145 + 90 * scale, 90, 10 * scale, Muted);
        beijing.FontFamily = brand.FontFamily; beijing.FontStyle = FontStyles.Italic; beijing.Opacity = .5;

        _hourHandTransform = new RotateTransform(); _minuteHandTransform = new RotateTransform(); _secondHandTransform = new RotateTransform();
        _hourHand = CreateClockHand(72 * scale, 0, 5 * scale, Accent, _hourHandTransform);
        _minuteHand = CreateClockHand(99 * scale, 0, 3 * scale, handColor, _minuteHandTransform);
        _secondHand = CreateClockHand(110 * scale, 18 * scale, 1.4 * scale, Accent, _secondHandTransform);
        dial.Children.Add(_hourHand); dial.Children.Add(_minuteHand); dial.Children.Add(_secondHand);
        SetClockHandVisibility();
        dial.Children.Add(new Ellipse { Width = 14 * scale, Height = 14 * scale, Fill = Accent, Stroke = Bg, StrokeThickness = 2 * scale, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        dial.Children.Add(new Ellipse { Width = 4 * scale, Height = 4 * scale, Fill = Bg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });

        _companionPosition = new TranslateTransform();
        var orb = new Grid { Width = 18 * scale, Height = 18 * scale, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransform = _companionPosition };
        orb.Children.Add(new Ellipse { Fill = Bg, Stroke = Line, StrokeThickness = 1 });
        orb.Children.Add(new Ellipse { Width = 10 * scale, Height = 10 * scale, Fill = Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        orb.Children.Add(new Ellipse { Width = 2 * scale, Height = 2 * scale, Fill = Bg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2 * scale, 2 * scale) });
        dial.Children.Add(orb);
        _companionDial = dial;
        PositionCompanion();
        dial.Loaded += (_, _) => RefreshCompanionAnimation();
        dial.Unloaded += (_, _) => { if (ReferenceEquals(_companionDial, dial)) StopCompanionAnimation(); };
        dial.IsVisibleChanged += (_, _) => RefreshCompanionAnimation();
        // Keep the existing page-transition time source without adding invisible UI.
        _clockTimeText = new TextBlock(); _clockSecondsText = new TextBlock();
        return dial;
    }

    private void RefreshCompanionAnimation()
    {
        var visible = _companionDial?.IsLoaded == true && _companionDial.IsVisible && IsVisible && WindowState != WindowState.Minimized
            && _page == "首页" && !_settingsOverlayOpen && !_navigationInProgress && !_returningHomeClock;
        if (!visible) { StopCompanionAnimation(); return; }
        if (_companionRendering) return;
        _companionLastFrame = null;
        CompositionTarget.Rendering += RenderCompanion;
        _companionRendering = true;
    }
    private void StopCompanionAnimation()
    {
        if (_companionRendering) CompositionTarget.Rendering -= RenderCompanion;
        _companionRendering = false; _companionLastFrame = null;
    }
    private void RenderCompanion(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs frame || _companionPosition is null) return;
        if (_companionLastFrame == frame.RenderingTime) return;
        var dt = _companionLastFrame is { } last ? Math.Clamp((frame.RenderingTime - last).TotalSeconds, 0, .05) : 0;
        _companionLastFrame = frame.RenderingTime;
        _companionRetargetSeconds -= dt;
        if (_companionRetargetSeconds <= 0)
        {
            _companionTargetSpeed = .14 + Random.Shared.NextDouble() * .61;
            _companionRetargetSeconds = 1.2 + Random.Shared.NextDouble() * 2.3;
        }
        _companionSpeed += (_companionTargetSpeed - _companionSpeed) * (1 - Math.Exp(-dt * 1.4));
        _companionAngle = (_companionAngle + _companionSpeed * dt) % (2 * Math.PI);
        PositionCompanion();
    }
    private void PositionCompanion()
    {
        if (_companionPosition is null) return;
        const double radius = 184 * 290d / 384;
        _companionPosition.X = Math.Cos(_companionAngle) * radius;
        _companionPosition.Y = Math.Sin(_companionAngle) * radius;
    }
}
