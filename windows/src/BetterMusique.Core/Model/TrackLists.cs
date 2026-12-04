using BetterMusique.Core.Library;
using BetterMusique.Core.Util;

namespace BetterMusique.Core.Model;

public enum TrackListKind { General, Library, Search, Album, Artist, Playlist }

/// <summary>D'où vient une liste de morceaux (colonnes, tri par défaut, « Écoutés récemment »).</summary>
public readonly record struct TrackListContext(TrackListKind Kind, string Id = "")
{
    public static readonly TrackListContext General = new(TrackListKind.General);
    public static readonly TrackListContext Library = new(TrackListKind.Library);
    public static readonly TrackListContext Search = new(TrackListKind.Search);
    public static TrackListContext Album(string id) => new(TrackListKind.Album, id);
    public static TrackListContext Artist(string id) => new(TrackListKind.Artist, id);
    public static TrackListContext Playlist(Guid id) => new(TrackListKind.Playlist, id.ToString("D").ToUpperInvariant());

    public bool IsOrdered => Kind is TrackListKind.Playlist or TrackListKind.Album;
    public Guid? PlaylistId => Kind == TrackListKind.Playlist && Guid.TryParse(Id, out var g) ? g : null;

    public RecentItem? Source => Kind switch
    {
        TrackListKind.Playlist => new RecentItem("playlist", Id),
        TrackListKind.Album => RecentItem.Album(Id),
        _ => null,
    };

    public string CacheId => Kind switch
    {
        TrackListKind.General => "general",
        TrackListKind.Library => "library",
        TrackListKind.Search => "search",
        TrackListKind.Album => "album:" + Id,
        TrackListKind.Artist => "artist:" + Id,
        _ => "playlist:" + Id,
    };
}

/// <summary>Colonnes affichées selon la liste.</summary>
public sealed record TrackColumns(bool ShowArtwork, bool ShowIndex, bool ShowAlbum, bool ShowPlaylists, bool ShowDateAdded)
{
    public static TrackColumns For(TrackListContext c) => c.Kind switch
    {
        TrackListKind.General => new(true, false, true, false, true),
        TrackListKind.Library or TrackListKind.Search or TrackListKind.Artist => new(true, false, true, true, true),
        TrackListKind.Album => new(false, true, false, true, false),
        _ => new(true, true, true, false, false),
    };
}

public enum SortKey { Title, Artist, Album, Duration, DateAdded }

public readonly record struct TrackSort(SortKey Key, bool Ascending)
{
    public static TrackSort Initial(TrackListContext c) => c.Kind switch
    {
        TrackListKind.General => new(SortKey.DateAdded, false),
        TrackListKind.Artist => new(SortKey.Album, true),
        _ => new(SortKey.Title, true),
    };

    /// <summary>Clic sur un en-tête : même colonne → sens inversé ; autre colonne → ordre naturel (date : récents d'abord).</summary>
    public TrackSort Toggled(SortKey key) => key == Key ? this with { Ascending = !Ascending } : new(key, key != SortKey.DateAdded);

    public List<Track> Apply(IEnumerable<Track> tracks)
    {
        var key = Key;
        var asc = Ascending;
        var list = tracks.ToList();
        list.Sort((a, b) =>
        {
            var r = key switch
            {
                SortKey.Title => Text.Compare(a.Title, b.Title),
                SortKey.Artist => Text.Compare(a.Artist, b.Artist),
                SortKey.Album => Text.Compare(a.Album, b.Album) is var c and not 0 ? c : LibraryStore.AlbumOrder(a, b),
                SortKey.Duration => a.Duration.CompareTo(b.Duration),
                _ => a.DateAdded == b.DateAdded ? Text.Compare(a.Title, b.Title) : a.DateAdded.CompareTo(b.DateAdded),
            };
            if (r == 0) return string.CompareOrdinal(a.Path, b.Path);
            return asc ? r : -r;
        });
        return list;
    }
}

/// <summary>Liste affichée (triée) et mémorisée.</summary>
public sealed record DisplayList(IReadOnlyList<Track> Tracks, IReadOnlyDictionary<string, int> IndexByPath, int Token);

/// <summary>Résultats de recherche (calculés hors du fil de l'interface).</summary>
public sealed record SearchResults(string Query, IReadOnlyList<Track> Tracks, IReadOnlyList<Album> Albums,
    IReadOnlyList<Artist> Artists, IReadOnlyList<Playlist> Playlists, int Revision)
{
    public bool IsEmpty => Tracks.Count == 0 && Albums.Count == 0 && Artists.Count == 0 && Playlists.Count == 0;

    public static SearchResults Compute(string q, IReadOnlyList<Track> tracks, IReadOnlyList<Album> albums,
        IReadOnlyList<Artist> artists, IReadOnlyList<Playlist> playlists, int revision)
    {
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(params string[] fields) => words.All(w => fields.Any(f => Text.Contains(f, w)));
        return new SearchResults(q,
            tracks.Where(t => Matches(t.Title, t.Artist, t.Album)).ToList(),
            albums.Where(a => Matches(a.Title, a.Artist)).ToList(),
            artists.Where(a => Matches(a.Name)).ToList(),
            playlists.Where(p => Matches(p.Name)).ToList(),
            revision);
    }
}

/// <summary>Petite notification en bas de la fenêtre.</summary>
public sealed record Toast(Guid Id, string Message, string Icon, string? ActionLabel, bool IsError);

/// <summary>Icônes des notifications (traduites en glyphes par l'interface).</summary>
public static class ToastIcon
{
    public const string Check = "check", Info = "info", List = "list", Minus = "minus", Trash = "trash", Undo = "undo",
        Link = "link", Download = "download", Warning = "warning", Lock = "lock", Clock = "clock", SpeakerOff = "speaker-off",
        Hourglass = "hourglass";
}
