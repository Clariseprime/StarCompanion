using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private static readonly DependencyProperty TextScaleAnimationVersionProperty =
        DependencyProperty.RegisterAttached("TextScaleAnimationVersion", typeof(int), typeof(MainWindow), new PropertyMetadata(0));

    // Keep the existing surface, hit target, padding, theme bindings and animations.
    // Only an opaque decoration is rasterized for its shadow; text stays live.
    private static Border SeparateOpaqueSurfaceShadow(Border surface)
    {
        if (surface.Child is not UIElement child || surface.Effect is null) return surface;
        var opaque = surface.Background switch
        {
            SolidColorBrush solid => solid.Opacity == 1 && solid.Color.A == 255,
            GradientBrush gradient => gradient.Opacity == 1 && gradient.GradientStops.Count > 0 &&
                gradient.GradientStops.All(stop => stop.Color.A == 255),
            _ => false
        };
        if (!opaque) return surface;
        var padding = surface.Padding;
        var line = surface.BorderThickness;
        var decoration = new Border
        {
            Effect = surface.Effect, IsHitTestVisible = false,
            Margin = new Thickness(-padding.Left - line.Left, -padding.Top - line.Top,
                -padding.Right - line.Right, -padding.Bottom - line.Bottom),
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        foreach (var property in new[] { Border.BackgroundProperty, Border.BorderBrushProperty,
            Border.BorderThicknessProperty, Border.CornerRadiusProperty })
            decoration.SetBinding(property, new Binding(property.Name) { Source = surface });
        surface.Child = null;
        surface.Effect = null;
        var layers = new Grid { UseLayoutRounding = true, SnapsToDevicePixels = true };
        layers.Children.Add(decoration);
        layers.Children.Add(child);
        RenderOptions.SetClearTypeHint(layers, ClearTypeHint.Enabled);
        surface.Child = layers;
        return surface;
    }

    private readonly Dictionary<(string Text, double Size, int Weight, double Dpi), double> _interfaceTextWidths = [];
    private double MeasureInterfaceTextWidth(string value, double size, FontWeight weight)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var key = (value, size, weight.ToOpenTypeWeight(), dpi);
        if (_interfaceTextWidths.TryGetValue(key, out var cached)) return cached;
        var text = new FormattedText(value, System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),
            FlowDirection.LeftToRight,
            new Typeface((FontFamily)FindResource("InterfaceFontFamily"), FontStyles.Normal, weight, FontStretches.Normal),
            size, Brushes.Black, null, StarCitizenFleetManager.Resources.InterfaceTypography.InterfaceFormattingMode, dpi);
        if (_interfaceTextWidths.Count >= 512) _interfaceTextWidths.Clear();
        return _interfaceTextWidths[key] = text.WidthIncludingTrailingWhitespace;
    }
    private static double AlignToDevicePixelY(Visual visual, double offset)
    {
        var dpi = VisualTreeHelper.GetDpi(visual).DpiScaleY;
        return Math.Round(offset * dpi) / dpi;
    }
}
