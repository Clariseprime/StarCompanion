using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private StackPanel BuildNavigationContent(string page)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(BuildModuleSymbol(page, 19, navigation: true));
        content.Children.Add(new Border { Width = 7, Background = Brushes.Transparent });
        var label = Text(page, 18, Primary, true);
        label.FontWeight = FontWeights.Bold;
        label.FontSize = 18;
        label.TextWrapping = TextWrapping.NoWrap;
        label.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(label);
        return content;
    }

    private sealed record HomeHoverIcon(Grid Host, Border Frame, RectangleGeometry LabelReveal, FrameworkElement BaseIcon, FrameworkElement AccentIcon, double ExpandedWidth, double LabelWidth, int ExpandDurationMs, int CollapseDurationMs);

    private HomeHoverIcon BuildHomeHoverIcon(string page, string label)
    {
        var isFleet = page == "舰队";
        var isStarHub = page == "星枢";
        var expandedWidth = isFleet ? 124d : 106d;
        var labelWidth = isFleet ? 78d : 60d;
        var hostWidth = isFleet ? 126d : 108d;
        var expandDurationMs = isFleet ? 270 : 220;
        var collapseDurationMs = isFleet ? 210 : 180;
        var frameColor = Brush(ThemeColor("#385265", "#EAD9E2", "#D3E4E8", "#D5D7DA", "#37393D"));
        var frameBackground = Brush(ThemeColor("#13283A", "#F9EDF2", "#F5F9FA", "#F0F1F2", "#1B1C1F"));
        var baseIcon = BuildModuleSymbol(page, 26);
        var accentIcon = BuildModuleSymbol(page, 26, accentOnly: true);
        accentIcon.Opacity = 0;
        var iconLayer = new Grid { Width = 28, Height = 28, Margin = new Thickness(8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        iconLayer.Children.Add(baseIcon);
        iconLayer.Children.Add(accentIcon);
        var text = Text(label, isFleet ? 14 : isStarHub ? 13 : 12, Secondary, true);
        text.Opacity = .64;
        text.Width = labelWidth;
        text.TextAlignment = TextAlignment.Center;
        text.TextWrapping = TextWrapping.NoWrap;
        text.LineHeight = Math.Ceiling(StarCitizenFleetManager.Resources.InterfaceTypography.ChineseLineSpacing * text.FontSize);
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.Margin = new Thickness(0);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.IsHitTestVisible = false;
        var frame = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(_style == "Pink" ? 15 : _style is "GoldBlue" or "WhiteGray" ? 11 : 13),
            Background = frameBackground,
            BorderBrush = frameColor,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        // Lay out the complete label once. Only its clip changes, so glyphs keep
        // their positions and spacing while being revealed from left to right.
        var labelReveal = new RectangleGeometry(new Rect(0, 0, 0, 46));
        var labelViewport = new Grid
        {
            Width = labelWidth, Height = 46, Margin = new Thickness(isStarHub ? 36 : 40, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Clip = labelReveal,
            IsHitTestVisible = false, Children = { text }
        };
        // Canvas children do not contribute to the host's desired size. Animating
        // the frame width here preserves its height, radius, and stroke thickness
        // without moving the icon or resizing the surrounding card grid.
        var frameLayer = new Canvas { Width = hostWidth, Height = 46, IsHitTestVisible = false };
        frameLayer.Children.Add(frame);
        var host = new Grid
        {
            Width = hostWidth,
            Height = 46,
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false
        };
        host.Children.Add(frameLayer);
        host.Children.Add(iconLayer);
        host.Children.Add(labelViewport);
        return new HomeHoverIcon(host, frame, labelReveal, baseIcon, accentIcon, expandedWidth, labelWidth, expandDurationMs, collapseDurationMs);
    }

    private FrameworkElement BuildModuleSymbol(string page, double size, bool accentOnly = false, bool navigation = false)
    {
        var line = Brush(accentOnly
            ? ThemeColor("#FFD879", "#B94B7F", "#247F9D", "#3C4248", "#FF5A60")
            : ThemeColor("#F4B72C", "#D77BA2", "#419DBB", "#666C72", "#F4F4F5"));
        var canvas = new Canvas { Width = 64, Height = 64, IsHitTestVisible = false };
        void Draw(string data, double units = 64, double thickness = 2.3)
        {
            var geometry = Geometry.Parse(data);
            geometry.Freeze();
            var path = new Path
            {
                Data = geometry,
                Stroke = line,
                StrokeThickness = Math.Max(thickness, 1.25 * units / size),
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                // Preserve the approved vector viewport, including its margins and
                // relative coordinates. Stretching individual paths distorts icons.
                Stretch = Stretch.None,
                RenderTransform = new ScaleTransform(64 / units, 64 / units),
                IsHitTestVisible = false
            };
            canvas.Children.Add(path);
        }

        switch (page)
        {
            case "首页":
                Draw("M3 10 L12 3 L21 10 M5 9 V20 H10 V14 H14 V20 H19 V9", 24, 1.65);
                break;
            case "概览":
                Draw("M32 10 A22 22 0 1 1 31.9 10 M32 14 L36 28 L50 32 L36 36 L32 50 L28 36 L14 32 L28 28 Z", thickness: 2);
                Draw("M32 21 L36 29 L44 32 L36 35 L32 43 L28 35 L20 32 L28 29 Z", thickness: 1.6);
                break;
            case "舰队":
                Draw("M12 3 L16.5 17 L12 14.5 L7.5 17 Z M4 9 L6.5 17 L4 15.5 L1.5 17 Z M20 9 L22.5 17 L20 15.5 L17.5 17 Z", 24, 1.65);
                break;
            case "地点":
                Draw("M32 57 C32 57 14 38 14 27 A18 18 0 1 1 50 27 C50 38 32 57 32 57 Z M38 27 A6 6 0 1 1 26 27 A6 6 0 1 1 38 27 Z");
                break;
            case "对比":
                Draw("M8 13 H20 Q23 13 23 16 V46 Q23 49 20 49 H8 Q5 49 5 46 V16 Q5 13 8 13 Z M44 13 H56 Q59 13 59 16 V46 Q59 49 56 49 H44 Q41 49 41 46 V16 Q41 13 44 13 Z M10 22 H18 M10 28 H18 M46 22 H54 M46 28 H54 M21 36 H43 M39 32 L43 36 L39 40 M43 47 H21 M25 43 L21 47 L25 51");
                break;
            case "星枢":
                Draw("M25 12 C13 17 10 35 17 46 M39 52 C51 46 54 28 47 17 M26 25 C18 31 19 43 27 47 C35 51 43 43 43 34 C43 27 38 23 34 23 M37 11 A5 5 0 1 1 27 11 A5 5 0 1 1 37 11 Z M26 51 A5 5 0 1 1 16 51 A5 5 0 1 1 26 51 Z M36 33 A5 5 0 1 1 26 33 A5 5 0 1 1 36 33 Z", thickness: 2.7);
                break;
            default:
                Draw("M12 20 L52 20 L57 25 L57 55 L7 55 L7 25 Z", thickness: 2);
                Draw("M32 5 L36 14 L46 18 L36 22 L32 31 L28 22 L18 18 L28 14 Z", thickness: 1.6);
                break;
        }

        // Navigation normalizes the visible vector bounds, rather than stretching
        // individual paths. The original home icon viewport remains unchanged.
        if (navigation)
        {
            var bounds = Rect.Empty;
            foreach (var path in canvas.Children.OfType<Path>())
            {
                var ink = path.Data.Bounds;
                ink.Inflate(path.StrokeThickness / 2, path.StrokeThickness / 2);
                bounds.Union(path.RenderTransform.TransformBounds(ink));
            }
            if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
            {
                var scale = 58 / Math.Max(bounds.Width, bounds.Height);
                var transform = new TransformGroup();
                transform.Children.Add(new TranslateTransform(-bounds.X - bounds.Width / 2, -bounds.Y - bounds.Height / 2));
                transform.Children.Add(new ScaleTransform(scale, scale));
                transform.Children.Add(new TranslateTransform(32, 32));
                canvas.RenderTransform = transform;
            }
        }
        var viewbox = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, Child = canvas, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        return viewbox;
    }

    private bool _shellIconLoaded;
    private void UpdateBrandIcon()
    {
        if (_brandLogoImage is null) return;
        _brandLogoImage.Source = BuildHeaderBrandMark();
        if (_shellIconLoaded) return;
        _shellIconLoaded = true;
        // Windows-facing icons remain the original fixed mark across all UI themes.
        try
        {
            var resourceUri = new Uri("pack://application:,,,/StarCitizenFleetManager;component/Resources/FleetManagerIcon-v2.ico", UriKind.Absolute);
            var resource = Application.GetResourceStream(resourceUri);
            if (resource is null) return;
            using var stream = resource.Stream;
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames.OrderByDescending(candidate => candidate.PixelWidth).FirstOrDefault();
            if (frame is null) return;
            frame.Freeze();
            Icon = frame;
        }
        catch
        {
            // The in-window brand mark is drawn in WPF and remains available. A bad
            // optional shell icon must never prevent the main window from opening.
            Icon = null;
        }
    }

    private DrawingImage BuildHeaderBrandMark()
    {
        // Retain the star-and-orbit emblem with no baked-in white surround,
        // square backing plate, or corner brackets in the window header.
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(Brushes.Transparent, null, new Rect(30, 28, 198, 198));
            var orbit = new EllipseGeometry(new Point(128, 128), 94, 43)
            {
                Transform = new RotateTransform(-40, 128, 128)
            };
            orbit.Freeze();
            var stroke = new Pen(Accent.CloneCurrentValue(), 6) { LineJoin = PenLineJoin.Round };
            var star = Geometry.Parse("M128 50 L144 94 L190 103 L156 131 L164 175 L128 154 L94 175 L101 131 L65 103 L112 94 Z");
            star.Freeze();
            var fill = Brush(ThemeColor("#A7C4D3", "#F1D9E5", "#BBD8E3", "#C5C7CA", "#BFC0C3"));
            context.DrawGeometry(null, stroke, orbit);
            context.DrawGeometry(fill, stroke, star);
            context.DrawEllipse(stroke.Brush, null, new Point(211, 62), 7, 7);
        }
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
