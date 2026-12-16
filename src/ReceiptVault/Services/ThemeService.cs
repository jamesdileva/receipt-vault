using System.Windows;
using System.Windows.Media;

namespace ReceiptVault.Services;

/// <summary>
/// Dark/light theme switching (Sprint 8): replaces the brushes declared in App.xaml
/// (XAML brushes are frozen, so we swap in new instances); every DynamicResource
/// binding updates live, no restart needed.
/// </summary>
public static class ThemeService
{
    private static readonly Dictionary<string, (Color Light, Color Dark)> Palette = new()
    {
        ["AppBackgroundBrush"] = (Color.FromRgb(0xF5, 0xF5, 0xF5), Color.FromRgb(0x1E, 0x1E, 0x1E)),
        ["PanelBackgroundBrush"] = (Colors.White, Color.FromRgb(0x2B, 0x2B, 0x2B)),
        ["InputBackgroundBrush"] = (Colors.White, Color.FromRgb(0x3A, 0x3A, 0x3A)),
        ["ButtonBackgroundBrush"] = (Color.FromRgb(0xED, 0xED, 0xED), Color.FromRgb(0x3F, 0x3F, 0x3F)),
        ["TextPrimaryBrush"] = (Color.FromRgb(0x1A, 0x1A, 0x1A), Color.FromRgb(0xF2, 0xF2, 0xF2)),
        ["TextSecondaryBrush"] = (Color.FromRgb(0x59, 0x59, 0x59), Color.FromRgb(0xB5, 0xB5, 0xB5)),
        ["BorderSubtleBrush"] = (Color.FromRgb(0xBF, 0xBF, 0xBF), Color.FromRgb(0x5A, 0x5A, 0x5A)),
    };

    public static void Apply(bool dark)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;

        foreach (var (key, (light, darkColor)) in Palette)
            resources[key] = new SolidColorBrush(dark ? darkColor : light);
    }
}
