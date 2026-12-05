using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using BetterMusique.Core.Model;

namespace BetterMusique.Ui;

/// <summary>Thème clair/sombre (suit Windows par défaut) et intensité du « verre ».</summary>
public static class ThemeManager
{
    public static void Apply(SettingsData s, SettingsData? old)
    {
        if (Application.Current is not { } app) return;
        if (old == null || old.Appearance != s.Appearance) app.RequestedThemeVariant = App.VariantFor(s.Appearance);
        if (old == null || old.GlassIntensity != s.GlassIntensity) ApplyGlass(s.GlassIntensity);
    }

    /// <summary>
    /// Opacité des surfaces en verre : 0 = très transparent, 0,5 = standard Windows 11, 1 = presque opaque.
    /// Courbe continue, avec un plancher qui garde le texte lisible.
    /// </summary>
    public static double GlassAlpha(double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (t < 0.5) return 0.14 + t / 0.5 * 0.40;
        var x = (t - 0.5) / 0.5;
        return 0.54 + 0.43 * x * x * (3 - 2 * x);
    }

    public static double SidebarVeil(double t) => Math.Max(0, (t - 0.5) / 0.5) * 0.8;

    static void ApplyGlass(double t)
    {
        if (Application.Current is not { } app) return;
        var a = GlassAlpha(t);
        var v = SidebarVeil(t);
        Set(app, ThemeVariant.Light, "BM.Glass", Color.FromArgb(A(a), 255, 255, 255));
        Set(app, ThemeVariant.Light, "BM.GlassHover", Color.FromArgb(A(Math.Min(1, a + 0.18)), 255, 255, 255));
        Set(app, ThemeVariant.Light, "BM.SidebarVeil", Color.FromArgb(A(v), 243, 243, 243));
        Set(app, ThemeVariant.Dark, "BM.Glass", Color.FromArgb(A(a), 44, 44, 44));
        Set(app, ThemeVariant.Dark, "BM.GlassHover", Color.FromArgb(A(Math.Min(1, a + 0.18)), 58, 58, 58));
        Set(app, ThemeVariant.Dark, "BM.SidebarVeil", Color.FromArgb(A(v), 32, 32, 32));
    }

    static byte A(double a) => (byte)Math.Clamp(Math.Round(a * 255), 0, 255);

    static void Set(Application app, ThemeVariant variant, string key, Color c)
    {
        if (app.Resources.ThemeDictionaries.TryGetValue(variant, out var p) && p is ResourceDictionary d)
            d[key] = new SolidColorBrush(c);
    }
}
