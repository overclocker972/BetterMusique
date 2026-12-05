using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace BetterMusique.ScreenSaver;

/// <summary>
/// Économiseur d'écran BetterMusique (BetterMusique.scr). Arguments Windows :
/// /s plein écran · /p &lt;hwnd&gt; aperçu miniature (ignoré) · /c ou rien = réglages (ouvre BetterMusique ▸ Écran verrouillé).
/// « --snapshot &lt;dossier&gt; » : captures des scènes sans écran (vérification).
/// </summary>
static class Program
{
    public static string? SnapshotDirectory { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        var mode = args.Length == 0 ? "/c" : args[0].Trim().ToLowerInvariant();
        var snap = Array.IndexOf(args, "--snapshot");
        if (snap >= 0 && snap + 1 < args.Length)
        {
            SnapshotDirectory = Path.GetFullPath(args[snap + 1]);
            return AppBuilder.Configure<SaverApp>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        }
        if (mode.StartsWith("/p")) return 0;
        if (mode.StartsWith("/c") || !mode.StartsWith("/s"))
        {
            OpenAppSettings();
            return 0;
        }
        return AppBuilder.Configure<SaverApp>()
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Les réglages de l'économiseur sont dans l'app (Réglages ▸ Écran verrouillé).</summary>
    static void OpenAppSettings()
    {
        var app = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "BetterMusique.exe" : "BetterMusique");
        try
        {
            if (File.Exists(app)) Process.Start(new ProcessStartInfo(app, "--settings") { UseShellExecute = false });
        }
        catch { }
    }
}

public sealed class SaverApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Program.SnapshotDirectory is { } dir)
            {
                _ = SaverSnapshot.Run(dir, () => desktop.Shutdown());
            }
            else
            {
                // Une fenêtre plein écran par écran ; le premier mouvement de souris ou la première touche ferme tout.
                var windows = new List<SaverWindow>();
                var probe = new Window();
                var screens = probe.Screens.All.Count > 0 ? probe.Screens.All.ToList() : [];
                probe.Close();
                if (screens.Count == 0) windows.Add(new SaverWindow(null));
                foreach (var s in screens) windows.Add(new SaverWindow(s));
                foreach (var w in windows)
                {
                    w.Dismissed += () =>
                    {
                        foreach (var x in windows) x.Close();
                        desktop.Shutdown();
                    };
                    w.Show();
                }
                desktop.MainWindow = windows[0];
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
