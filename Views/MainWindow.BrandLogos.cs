using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Media;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private static readonly Dictionary<string, BitmapSource> BrandLogoCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, string> BrandLogoKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["埃斯佩里亚"] = "esperia", ["奥波亚"] = "aopoa", ["巴努"] = "banu",
        ["德雷克星际"] = "drake", ["德雷克行星际"] = "drake", ["盖塔克制造"] = "gatac",
        ["灰市"] = "greysmarket", ["克鲁格星际"] = "kruger", ["联合外域"] = "consolidatedoutland",
        ["罗伯茨航天工业"] = "rsi", ["南船座宇航"] = "argo", ["起源跃动"] = "origin",
        ["圣盾动力"] = "aegis", ["十字军工业"] = "crusader", ["铁砧航天"] = "anvil",
        ["未来"] = "mirai", ["武藏株式会社"] = "misc"
    };

    private static string? BrandLogoKey(string? manufacturer) =>
        !string.IsNullOrWhiteSpace(manufacturer) && BrandLogoKeys.TryGetValue(manufacturer.Trim(), out var key) ? key : null;

    private static BitmapSource? BrandLogoSource(string? manufacturer, string variant)
    {
        var key = BrandLogoKey(manufacturer);
        if (key is null) return null;
        var cacheKey = $"{key}-{variant}";
        lock (BrandLogoCache)
        {
            if (BrandLogoCache.TryGetValue(cacheKey, out var cached)) return cached;
            try
            {
                var uri = new Uri($"pack://application:,,,/StarCitizenFleetManager;component/resources/brandlogos/{cacheKey}.png", UriKind.Absolute);
                var resource = Application.GetResourceStream(uri);
                if (resource is null) return null;
                using var stream = resource.Stream;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                BrandLogoCache.Add(cacheKey, image);
                return image;
            }
            catch (IOException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
    }

    private Image? BrandLogo(string? manufacturer, string variant, double width, double height, double opacity = 1)
    {
        var source = BrandLogoSource(manufacturer, variant);
        if (source is null) return null;
        var image = new Image
        {
            Source = source, Width = width, Height = height, Stretch = Stretch.Uniform,
            Opacity = opacity, IsHitTestVisible = false, SnapsToDevicePixels = true,
            UseLayoutRounding = true, VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private string ThemedMonoLogoVariant => IsDarkTheme ? "white" : "ink";

    private sealed class ManufacturerLogoConverter(string variant) : IValueConverter
    {
        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            BrandLogoSource(value as string, variant);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
