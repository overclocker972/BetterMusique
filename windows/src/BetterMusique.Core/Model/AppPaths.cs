namespace BetterMusique.Core.Model;

/// <summary>
/// Dossier des données : %APPDATA%\BetterMusique\ (playlists, réglages, cache, sauvegardes).
/// BM_SUPPORT_DIR remplace ce dossier (tests, démo). Un processus de test n'écrit jamais dans les vraies données.
/// </summary>
public static class AppPaths
{
    static string? overrideDir;
    static string? cached;

    /// <summary>Pour les tests : impose un dossier.</summary>
    public static void Override(string? directory) { overrideDir = directory; cached = null; }

    public static string SupportDirectory
    {
        get
        {
            if (cached != null) return cached;
            string dir;
            var env = Environment.GetEnvironmentVariable("BM_SUPPORT_DIR");
            if (!string.IsNullOrEmpty(overrideDir)) dir = overrideDir!;
            else if (!string.IsNullOrEmpty(env)) dir = env!;
            else if (!IsAppProcess) dir = Path.Combine(Path.GetTempPath(), $"BetterMusique-tests-{Environment.ProcessId}");
            else dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterMusique");
            Directory.CreateDirectory(dir);
            return cached = dir;
        }
    }

    /// <summary>Vrai seulement pour l'app (et l'économiseur) : un exécutable de test n'a pas ce nom.</summary>
    public static bool IsAppProcess
    {
        get
        {
            var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "");
            return name.Equals("BetterMusique", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("BetterMusique.Saver", StringComparison.OrdinalIgnoreCase)
                || name.Equals("BetterMusique.scr", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static string LibraryCache => Path.Combine(SupportDirectory, "library-cache.json");
    public static string Playlists => Path.Combine(SupportDirectory, "playlists.json");
    public static string PlaybackState => Path.Combine(SupportDirectory, "playback.json");
    public static string Recents => Path.Combine(SupportDirectory, "recents.json");
    public static string Settings => Path.Combine(SupportDirectory, "settings.json");
    public static string Folder => Path.Combine(SupportDirectory, "folder.json");
    public static string LoudnessCache => Path.Combine(SupportDirectory, "loudness-cache.json");
    /// <summary>Partagé avec l'économiseur d'écran (état « À l'écoute » + pochette).</summary>
    public static string ScreenSaverDirectory => Path.Combine(SupportDirectory, "ScreenSaver");
    public static string BackupsDirectory => Path.Combine(SupportDirectory, "Sauvegardes");

    /// <summary>Dossier lu par l'économiseur d'écran (toujours le vrai dossier de l'utilisateur, sauf BM_SAVER_DIR).</summary>
    public static string SaverDirectoryForSaver
    {
        get
        {
            var o = Environment.GetEnvironmentVariable("BM_SAVER_DIR");
            if (!string.IsNullOrEmpty(o)) return o!;
            var support = Environment.GetEnvironmentVariable("BM_SUPPORT_DIR");
            if (!string.IsNullOrEmpty(support)) return Path.Combine(support!, "ScreenSaver");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterMusique", "ScreenSaver");
        }
    }
}
