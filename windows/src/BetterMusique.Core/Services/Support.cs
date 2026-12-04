using BetterMusique.Core.Library;
using BetterMusique.Core.Model;
using BetterMusique.Core.Online;
using BetterMusique.Core.Util;

namespace BetterMusique.Core.Services;

/// <summary>Où trouver la pochette d'un morceau : intégrée → cover.jpg/folder.jpg/… → première image du dossier.</summary>
public static class ArtworkSource
{
    static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };
    static readonly Dictionary<string, (string? Path, DateTime At)> folderLookups = new();
    static readonly object gate = new();

    public static void ClearFolderCache() { lock (gate) folderLookups.Clear(); }

    /// <summary>Octets de la pochette intégrée, ou chemin d'une image du dossier, ou rien.</summary>
    public static (byte[]? Data, string? Path) Find(Track track, string root)
    {
        if (track.HasEmbeddedArtwork)
        {
            try
            {
                if (MetadataReader.EmbeddedArtwork(track.FullPath(root)) is { } data) return (data, null);
            }
            catch { }
        }
        return (null, FolderImage(track.Directory, root));
    }

    public static string? FolderImage(string directory, string root)
    {
        lock (gate)
            if (folderLookups.TryGetValue(directory, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromSeconds(30)) return hit.Path;
        var dir = directory.Length == 0 ? root : PathUtil.ToFull(root, directory);
        string? found = null;
        try
        {
            foreach (var name in OnlineDownloader.FolderArtworkNames)
            {
                var p = Path.Combine(dir, name);
                if (File.Exists(p)) { found = p; break; }
            }
            if (found == null && directory.Length > 0 && Directory.Exists(dir))
                found = Directory.EnumerateFiles(dir)
                    .Where(f => !Path.GetFileName(f).StartsWith('.') && ImageExtensions.Contains(Path.GetExtension(f)))
                    .OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
        }
        catch { }
        lock (gate) folderLookups[directory] = (found, DateTime.UtcNow);
        return found;
    }

    /// <summary>Image d'artiste fournie par Downtify (.metadata/ArtistImage/&lt;nom&gt;.jpg).</summary>
    public static string? ArtistImage(string name, string root)
    {
        var dir = Path.Combine(root, ".metadata", "ArtistImage");
        foreach (var ext in new[] { "jpg", "jpeg", "png" })
        {
            var p = Path.Combine(dir, $"{name}.{ext}");
            if (File.Exists(p)) return p;
        }
        return null;
    }
}

/// <summary>Dossier musique choisi (folder.json). BM_MUSIC_DIR le remplace sans rien enregistrer (tests, captures).</summary>
public sealed class FolderAccess(string? file = null)
{
    readonly string file = file ?? AppPaths.Folder;
    sealed record Stored(string Path);

    public static string? EnvironmentOverride => Environment.GetEnvironmentVariable("BM_MUSIC_DIR") is { Length: > 0 } p ? p : null;

    /// <summary>Dossier « Musique » de l'utilisateur (%USERPROFILE%\Music).</summary>
    public static string DefaultMusicFolder
    {
        get
        {
            var music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrEmpty(music)) music = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music");
            return music;
        }
    }

    public string? Restore()
    {
        if (EnvironmentOverride is { } o) return Path.GetFullPath(o);
        return Json.TryRead<Stored>(file)?.Path is { Length: > 0 } p ? p : null;
    }

    public void Save(string path)
    {
        if (EnvironmentOverride != null) return;
        JsonWriter.Shared.WriteBlocking(Json.Serialize(new Stored(Path.GetFullPath(path))), file, JsonWriter.NextSequence());
    }
}

/// <summary>
/// Lien avec l'économiseur d'écran BetterMusique.scr : écrit l'état « À l'écoute » (titre, position, paroles, couleurs)
/// + la pochette dans %APPDATA%\BetterMusique\ScreenSaver.
/// </summary>
public sealed class ScreenSaverBridge(string? directory = null)
{
    public string Directory { get; } = directory ?? AppPaths.ScreenSaverDirectory;
    SharedNowPlaying? lastState;
    DateTime lastWrite = DateTime.MinValue;
    string? artworkName, artworkKey;

    public void Publish(Track? track, bool isPlaying, double position, double duration, ScreenSaverMode mode,
        List<SharedLyricLine> lyrics, bool synced, List<RGBColor> palette, byte[]? artwork, string? artworkOwner,
        bool force, bool synchronously = false)
    {
        // Seule une pochette appartenant au morceau en cours est écrite ; quand rien ne joue, la dernière reste.
        var owned = track == null || artworkOwner == track.Path;
        if (owned && artwork != null && artworkOwner != null && artworkKey != artworkOwner)
        {
            artworkKey = artworkOwner;
            var ext = artwork.Length > 4 && artwork[0] == 0x89 && artwork[1] == 0x50 ? "png" : "jpg";
            var name = $"artwork-{Guid.NewGuid().ToString("N")[..8]}.{ext}";
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                JsonWriter.WriteAtomic(Path.Combine(Directory, name), artwork);
                var old = artworkName;
                artworkName = name;
                if (old != null) try { File.Delete(Path.Combine(Directory, old)); } catch { }
            }
            catch { }
        }
        var state = new SharedNowPlaying
        {
            IsPlaying = isPlaying && track != null,
            Title = track?.Title ?? lastState?.Title ?? "",
            Artist = track?.Artist ?? lastState?.Artist ?? "",
            Album = track?.Album ?? lastState?.Album ?? "",
            Duration = duration,
            Position = position,
            UpdatedAt = DateTime.UtcNow,
            Mode = mode,
            Lyrics = track == null ? new() : lyrics,
            LyricsSynced = synced,
            Palette = palette,
            ArtworkFile = owned ? artworkName : null,
        };
        if (!force && lastState is { } last)
        {
            var drift = Math.Abs(last.LivePosition(state.UpdatedAt) - state.Position);
            if (last.SameContent(state) && drift < 1.5 && DateTime.UtcNow - lastWrite < TimeSpan.FromSeconds(30)) return;
        }
        lastState = state;
        lastWrite = DateTime.UtcNow;
        var url = Path.Combine(Directory, SharedNowPlaying.StateFile);
        var data = Json.Serialize(state, false);
        var seq = JsonWriter.NextSequence();
        if (synchronously) JsonWriter.Shared.WriteBlocking(data, url, seq);
        else _ = Task.Run(() => JsonWriter.Shared.WriteAsync(data, url, seq));
    }

    public void Clear()
    {
        if (lastState == null) return;
        lastState = null;
        try { File.Delete(Path.Combine(Directory, SharedNowPlaying.StateFile)); } catch { }
    }
}
