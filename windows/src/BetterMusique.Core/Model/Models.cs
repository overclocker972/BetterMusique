using System.Globalization;
using System.Text.Json.Serialization;
using BetterMusique.Core.Util;

namespace BetterMusique.Core.Model;

/// <summary>
/// Un morceau de la bibliothèque, identifié par son chemin relatif au dossier musique.
/// Les chemins relatifs utilisent toujours « / » (comme sur Mac) : playlists.json reste compatible.
/// </summary>
public sealed record Track(
    string Path,
    string Title,
    string Artist,
    string Album,
    string AlbumArtist,
    int? Year,
    int? TrackNumber,
    int? DiscNumber,
    string? Genre,
    double Duration,
    bool HasEmbeddedArtwork,
    long FileSize,
    DateTime Modified,
    DateTime DateAdded)
{
    [JsonIgnore] public string Id => Path;
    [JsonIgnore] public string AlbumKey => MakeAlbumKey(Album, AlbumArtist);

    /// <summary>Dossier du morceau (relatif, avec « / »), vide à la racine.</summary>
    [JsonIgnore] public string Directory
    {
        get { var i = Path.LastIndexOf('/'); return i < 0 ? "" : Path[..i]; }
    }

    public static string MakeAlbumKey(string album, string artist) =>
        album.ToLowerInvariant() + "\u001F" + artist.ToLowerInvariant();

    public string FullPath(string root) => PathUtil.ToFull(root, Path);
}

public sealed record Album(string Id, string Title, string Artist, int? Year, IReadOnlyList<Track> Tracks, DateTime DateAdded)
{
    public Track Cover => Tracks[0];
    public double Duration => Tracks.Sum(t => t.Duration);
}

public sealed record Artist(string Id, string Name, IReadOnlyList<Album> Albums, IReadOnlyList<Track> Tracks);

/// <summary>Ce qu'on retient d'un morceau dans une playlist, pour l'afficher même si le fichier a disparu.</summary>
public sealed record TrackSnapshot(string Title, string Artist, string Album, double Duration)
{
    public static TrackSnapshot From(Track t) => new(t.Title, t.Artist, t.Album, t.Duration);
}

/// <summary>Playlist BetterMusique (sauvegardée dans playlists.json).</summary>
public sealed class Playlist
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<string> TrackPaths { get; set; } = new();
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Modified { get; set; } = DateTime.UtcNow;
    /// <summary>chemin → infos du morceau au moment où il était présent.</summary>
    public Dictionary<string, TrackSnapshot> Snapshots { get; set; } = new();

    public Playlist() { }

    public Playlist(string name, IEnumerable<string>? paths = null)
    {
        Name = name;
        TrackPaths = paths?.ToList() ?? new();
    }

    public Playlist Clone() => new()
    {
        Id = Id, Name = Name, TrackPaths = new(TrackPaths), Created = Created, Modified = Modified,
        Snapshots = new(Snapshots)
    };
}

/// <summary>Lien entre un fichier .m3u de Downtify et une playlist BetterMusique.</summary>
public sealed record DowntifyLink(Guid PlaylistId, List<string> KnownPaths)
{
    [JsonPropertyName("playlistID")] public Guid PlaylistId { get; init; } = PlaylistId;
}

/// <summary>Contenu de playlists.json (schéma versionné, identique à la version Mac).</summary>
public sealed class PlaylistFile
{
    public const int CurrentVersion = 2;
    public int SchemaVersion { get; set; } = CurrentVersion;
    public List<Playlist> Playlists { get; set; } = new();
    public Dictionary<string, DowntifyLink> Downtify { get; set; } = new();
}

/// <summary>Playlist .m3u lue dans le dossier Playlists de Downtify.</summary>
public sealed record M3UPlaylist(string Id, string Name, IReadOnlyList<string> TrackPaths, string? CoverPath)
{
    public bool SameAs(M3UPlaylist o) =>
        Id == o.Id && Name == o.Name && CoverPath == o.CoverPath && TrackPaths.SequenceEqual(o.TrackPaths);
}

public sealed record LyricLine(int Id, double? Time, string Text);

public enum LyricsSource { LrcFile, Embedded, None }

public sealed record Lyrics(IReadOnlyList<LyricLine> Lines, bool IsSynced, LyricsSource Source)
{
    public static readonly Lyrics Empty = new(Array.Empty<LyricLine>(), false, LyricsSource.None);
}

public enum RouteKind { Home, General, Library, Online, Playlist }

/// <summary>Page affichée.</summary>
public readonly record struct Route(RouteKind Kind, Guid PlaylistId = default)
{
    public static readonly Route Home = new(RouteKind.Home);
    public static readonly Route General = new(RouteKind.General);
    public static readonly Route Library = new(RouteKind.Library);
    public static readonly Route Online = new(RouteKind.Online);
    public static Route Playlist(Guid id) => new(RouteKind.Playlist, id);
}

/// <summary>Élément « Écoutés récemment » de l'Accueil.</summary>
public sealed record RecentItem(string Kind, string Key)
{
    public static RecentItem Playlist(Guid id) => new("playlist", id.ToString("D").ToUpperInvariant());
    public static RecentItem Album(string key) => new("album", key);
    [JsonIgnore] public bool IsPlaylist => Kind == "playlist";
    [JsonIgnore] public Guid PlaylistId => Guid.TryParse(Key, out var g) ? g : Guid.Empty;
}

public enum NavKind { Album, Artist }

public sealed record NavItem(NavKind Kind, string Id);

public enum LibraryTab { Songs, Albums, Artists }

public static class Format
{
    public static string Time(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "0:00";
        var s = (int)Math.Floor(seconds);
        if (s >= 3600) return $"{s / 3600}:{(s % 3600) / 60:00}:{s % 60:00}";
        return $"{s / 60}:{s % 60:00}";
    }

    public static string TotalDuration(double seconds)
    {
        var minutes = (int)Math.Round(seconds / 60);
        return minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{minutes} min";
    }

    public static string Count(int n, string singular, string? plural = null) =>
        $"{n} " + (n > 1 ? plural ?? singular + "s" : singular);

    static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>« 4 déc. 2026 »</summary>
    public static string Date(DateTime d) =>
        d <= new DateTime(1971, 1, 1) ? "–" : d.ToLocalTime().ToString("d MMM yyyy", Fr);

    /// <summary>« 4 déc. 2026 à 15:45 »</summary>
    public static string DateTimeShort(DateTime d) => d.ToLocalTime().ToString("d MMM yyyy 'à' HH:mm", Fr);
}

/// <summary>Chemins relatifs « a/b/c.mp3 » ↔ chemins Windows complets.</summary>
public static class PathUtil
{
    public static string ToFull(string root, string relative) =>
        System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>Chemin relatif (avec « / », NFC) de <paramref name="full"/> sous <paramref name="root"/>, ou null.</summary>
    public static string? ToRelative(string root, string full)
    {
        var r = Normalize(root).TrimEnd('/') + "/";
        var f = Normalize(full);
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!f.StartsWith(r, cmp)) return null;
        return Text.Nfc(f[r.Length..]);
    }

    /// <summary>Forme comparable d'un chemin complet : « / », NFC, sans « /private » de macOS.</summary>
    public static string Normalize(string path)
    {
        var p = Text.Nfc(System.IO.Path.GetFullPath(path)).Replace('\\', '/');
        if (p.StartsWith("/private/var/", StringComparison.Ordinal)) p = p["/private".Length..];
        return p;
    }

    /// <summary>Clé de comparaison (insensible à la casse comme Windows et macOS).</summary>
    public static string Comparable(string path) => Normalize(path).ToLowerInvariant();

    public static string FileNameWithoutExtension(string relative)
    {
        var name = relative[(relative.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }
}
