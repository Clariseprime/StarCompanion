using System.Windows.Markup;
using System.Windows.Media;

namespace StarCitizenFleetManager.Resources;

public static class InterfaceTypography
{
    private static readonly HashSet<string> InstalledFamilies = Fonts.SystemFontFamilies.Select(family => family.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
    // Segoe UI Variable Text maps WPF ExtraBold back to its Bold face on this system.
    // Prefer Segoe UI where ExtraBold resolves to the actual Black face so fleet labels
    // retain the requested heavy weight instead of only carrying an 800 property value.
    public static string LatinFamilyName { get; } = SelectFamily("Segoe UI", "Segoe UI Variable Text", "Segoe UI Variable");
    public static bool UseIndependentTextRasterizer { get; } = true;
    public enum ChineseFontProfile { System, AlibabaPuHuiTi3 }
    // Rollback to System to use the pre-trial Chinese font. See FONT_ROLLBACK.md.
    public const ChineseFontProfile ActiveChineseProfile = ChineseFontProfile.AlibabaPuHuiTi3;
    private static string BundledChineseFamily => new Uri(System.IO.Path.Combine(
        AppContext.BaseDirectory, "Resources", "Fonts", "Alibaba") + System.IO.Path.DirectorySeparatorChar)
        .AbsoluteUri + "#Alibaba PuHuiTi 3.0";
    public static string ChineseFamilyName { get; } = ActiveChineseProfile == ChineseFontProfile.System
        ? SelectFamily("Microsoft YaHei UI", "Microsoft YaHei") : BundledChineseFamily;
    // Native font metrics, not the old rounded font's hard-coded line heights.
    public static double ChineseLineSpacing { get; } = new FontFamily(ChineseFamilyName).LineSpacing;
    private static string ChineseFallbackFamilyName { get; } = SelectFamily("Microsoft YaHei UI", "Microsoft YaHei");
    // PuHuiTi's gasp flags (0x000A) request smoothing without grid fitting.
    // Do not retain the legacy GDI-compatible Display metrics for this profile.
    public static TextFormattingMode InterfaceFormattingMode => ActiveChineseProfile == ChineseFontProfile.AlibabaPuHuiTi3
        ? TextFormattingMode.Ideal : TextFormattingMode.Display;
    public static TextRenderingMode InterfaceRenderingMode => ActiveChineseProfile == ChineseFontProfile.AlibabaPuHuiTi3
        ? TextRenderingMode.Grayscale : TextRenderingMode.Auto;
    public static FontFamily NumericFamily { get; } = new(LatinFamilyName);
    public static FontFamily InterfaceFamily { get; } = CreateInterfaceFamily();

    private static string SelectFamily(params string[] candidates)
    {
        foreach (var candidate in candidates)
            if (InstalledFamilies.Contains(candidate) && new Typeface(new FontFamily(candidate), System.Windows.FontStyles.Normal,
                System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal).TryGetGlyphTypeface(out _)) return candidate;
        return candidates[^1];
    }
    private static FontFamily CreateInterfaceFamily()
    {
        var family = new FontFamily();
        family.FamilyNames.Add(XmlLanguage.GetLanguage("en-US"), "Star Companion Interface");
        family.FamilyMaps.Add(new FontFamilyMap
        {
            Unicode = "2E80-2FFF,3000-303F,3100-312F,31A0-31EF,3400-4DBF,4E00-9FFF,F900-FAFF,FF00-FFEF,20000-2FFFF,30000-3134F",
            Target = $"{ChineseFamilyName}, {ChineseFallbackFamilyName}"
        });
        family.FamilyMaps.Add(new FontFamilyMap { Target = $"{LatinFamilyName}, {ChineseFamilyName}, {ChineseFallbackFamilyName}, Segoe UI Symbol" });
        return family;
    }
}
