using Avalonia;
using Avalonia.Headless;

namespace BetterMusique;

static class Program
{
    /// <summary>« --snapshot &lt;dossier&gt; » : captures d'écran (README) sans fenêtre, avec la bibliothèque de démo.</summary>
    public static string? SnapshotDirectory { get; private set; }
    public static bool StartHidden { get; private set; }
    public static bool OpenScreenSaverSettings { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // BM_LOG=<fichier> : journal de diagnostic (tests sur machine Windows, aide au dépannage).
        if (Environment.GetEnvironmentVariable("BM_LOG") is { Length: > 0 } logFile)
        {
            var logGate = new object();
            Core.Util.Log.Sink = m => { lock (logGate) File.AppendAllText(logFile, $"{DateTime.Now:HH:mm:ss.fff} {m}{Environment.NewLine}"); };
        }
        var t = Array.IndexOf(args, "--selftest");
        if (t >= 0 && t + 2 < args.Length) return SelfTest.Run(args[t + 1], args[t + 2]);
        // « --audiotest <dossier> <rapport> » : enregistre et analyse le son réellement joué (machine avec carte son).
        var a = Array.IndexOf(args, "--audiotest");
        if (a >= 0 && a + 2 < args.Length) return AudioTest.Run(args[a + 1], args[a + 2]);
        var i = Array.IndexOf(args, "--snapshot");
        if (i >= 0 && i + 1 < args.Length)
        {
            SnapshotDirectory = Path.GetFullPath(args[i + 1]);
            Environment.SetEnvironmentVariable("BM_MUTE", "1");
            return AppBuilder.Configure<App>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
        }
        StartHidden = args.Contains("--background");
        // « --settings » : bouton « Paramètres… » de l'économiseur d'écran (Réglages ▸ Écran verrouillé).
        OpenScreenSaverSettings = args.Contains("--settings");
        // Une seule instance : la seconde réveille la première puis s'arrête.
        if (!Platform.SingleInstance.TryAcquire())
        {
            Platform.SingleInstance.ActivateExisting(OpenScreenSaverSettings ? Platform.SingleInstance.ShowScreenSaverSettings : Platform.SingleInstance.Show);
            return 0;
        }
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
        }
        finally
        {
            Platform.SingleInstance.Release();
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .LogToTrace();
}
