using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterMusique.Core.Util;

namespace BetterMusique.Core.Online;

// Recherche en ligne : logique pure (lecture du JSON de yt-dlp, classement des résultats,
// devinette artiste/titre, chemin de destination). Aucun accès réseau ici → entièrement testable.

public enum OnlineSource { Youtube, Soundcloud }

public static class OnlineSourceInfo
{
    public static string Label(this OnlineSource s) => s == OnlineSource.Youtube ? "YouTube" : "SoundCloud";
    public static string SearchPrefix(this OnlineSource s) => s == OnlineSource.Youtube ? "ytsearch" : "scsearch";
    public static string Raw(this OnlineSource s) => s == OnlineSource.Youtube ? "youtube" : "soundcloud";
}

/// <summary>Un résultat de recherche (YouTube ou SoundCloud), tel que renvoyé par <c>yt-dlp --flat-playlist -J</c>.</summary>
public sealed record OnlineResult(
    string Id, OnlineSource Source, string Url, string Title, string Uploader,
    double? Duration, long? ViewCount, string? Thumbnail, bool IsLive, int Rank,
    string? SiteArtist, string? SiteTrack)
{
    public TrackGuess Guess => TrackGuess.From(this);
}

/// <summary>Artiste + titre déduits d'un résultat.</summary>
public sealed record TrackGuess(string Artist, string Title)
{
    static readonly Regex Featuring = new(@"\s+(?:ft\.?|feat\.?|featuring|avec)\s+(.+)$", RegexOptions.IgnoreCase);

    /// <summary>« Rico Varón ft. Blue Rabbit » → « Rico Varón » / « Titre (feat. Blue Rabbit) ».</summary>
    public TrackGuess MovingFeaturingToTitle()
    {
        var m = Featuring.Match(Artist);
        if (!m.Success) return this;
        var main = Artist[..m.Index].Trim();
        var guests = m.Groups[1].Value.Trim();
        if (main.Length == 0 || guests.Length == 0) return this;
        var lower = Title.ToLowerInvariant();
        var hasFeat = new[] { "feat", "ft.", "featuring", "avec " }.Any(lower.Contains);
        return new TrackGuess(main, hasFeat ? Title : $"{Title} (feat. {guests})");
    }

    public static TrackGuess From(OnlineResult r)
    {
        var channel = OnlineText.CleanChannel(r.Uploader);
        if (r.SiteTrack?.Trim() is { Length: > 0 } track && r.SiteArtist?.Trim() is { Length: > 0 } artist && r.Source == OnlineSource.Youtube)
            return new TrackGuess(artist, OnlineText.CleanTitle(track));
        var cleaned = OnlineText.CleanTitle(r.Title);
        if (OnlineText.SplitArtistTitle(cleaned) is { } split)
            return new TrackGuess(split.Artist, split.Title).MovingFeaturingToTitle();
        var a = r.SiteArtist?.Trim().NonEmpty() ?? channel;
        return new TrackGuess(a.Length == 0 ? "Artiste inconnu" : a, cleaned.Length == 0 ? r.Title : cleaned);
    }
}

public static class OnlineSearchParser
{
    static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static double? Num(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static List<string>? StrList(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : null;

    /// <summary>Sortie de <c>yt-dlp --flat-playlist -J "ytsearch10:…"</c>. Les avertissements avant le JSON sont ignorés.</summary>
    public static List<OnlineResult> Parse(string output, OnlineSource source)
    {
        var start = output.IndexOf('{');
        if (start < 0) return new();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(output[start..]); } catch { return new(); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("entries", out var entries)
                || entries.ValueKind != JsonValueKind.Array) return new();
            var seen = new HashSet<string>();
            var results = new List<OnlineResult>();
            var i = -1;
            foreach (var e in entries.EnumerateArray())
            {
                i++;
                if (e.ValueKind != JsonValueKind.Object) continue;
                string? rawId = Str(e, "id") ?? (Num(e, "id") is { } n ? ((long)n).ToString(CultureInfo.InvariantCulture) : null);
                if (rawId == null) continue;
                var id = $"{source.Raw()}:{rawId}";
                if (!seen.Add(id)) continue;
                string url = source == OnlineSource.Youtube
                    ? (Str(e, "url") is { } u && u.StartsWith("http") ? u : $"https://www.youtube.com/watch?v={rawId}")
                    : Str(e, "webpage_url") ?? Str(e, "url") ?? "";
                var title = Str(e, "title");
                if (url.Length == 0 || string.IsNullOrEmpty(title)) continue;
                var uploader = Str(e, "channel") ?? Str(e, "uploader") ?? "";
                var live = Str(e, "live_status") is { } ls && ls is "is_live" or "was_live" or "is_upcoming";
                var artists = StrList(e, "artists") is { } al ? string.Join(", ", al) : null;
                results.Add(new OnlineResult(id, source, url, title, uploader, Num(e, "duration"),
                    Num(e, "view_count") is { } v ? (long)v : null, BestThumbnail(e), live, i,
                    Str(e, "artist") ?? artists, Str(e, "track")));
            }
            return results;
        }
    }

    /// <summary>La plus grande miniature (au plus ~800 px de large).</summary>
    public static string? BestThumbnail(JsonElement e)
    {
        var thumbs = new List<(string Url, int Width)>();
        if (e.TryGetProperty("thumbnails", out var t) && t.ValueKind == JsonValueKind.Array)
            foreach (var x in t.EnumerateArray())
                if (x.ValueKind == JsonValueKind.Object && Str(x, "url") is { } u)
                    thumbs.Add((u, (int)(Num(x, "width") ?? 0)));
        var small = thumbs.Where(x => x.Width <= 800).ToList();
        if (small.Count > 0) return small.MaxBy(x => x.Width).Url;
        if (thumbs.Count > 0) return thumbs[^1].Url;
        return Str(e, "thumbnail");
    }
}

/// <summary>Infos complètes renvoyées par yt-dlp au moment du téléchargement (<c>-j --no-simulate</c>).</summary>
public sealed record DownloadedInfo(
    string? Title = null, string? Artist = null, string? Track = null, string? Album = null, int? Year = null,
    string? Uploader = null, double? Duration = null, List<string>? Artists = null)
{
    public static DownloadedInfo? Parse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var e = doc.RootElement;
            if (e.ValueKind != JsonValueKind.Object) return null;
            string? S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            double? N(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            int? year = N("release_year") is { } ry ? (int)ry : null;
            if (year == null && S("upload_date") is { Length: >= 4 } d && int.TryParse(d[..4], out var y)) year = y;
            List<string>? artists = e.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                : null;
            return new DownloadedInfo(S("title"), S("artist") ?? (artists != null ? string.Join(", ", artists) : null),
                S("track"), S("album"), year, S("channel") ?? S("uploader"), N("duration"), artists);
        }
        catch { return null; }
    }

    public bool ContentEquals(DownloadedInfo? o) =>
        o != null && Title == o.Title && Artist == o.Artist && Track == o.Track && Album == o.Album && Year == o.Year
        && Uploader == o.Uploader && Duration == o.Duration
        && ((Artists == null && o.Artists == null) || (Artists != null && o.Artists != null && Artists.SequenceEqual(o.Artists)));
}

/// <summary>
/// Note chaque résultat : on cherche la version originale (studio) du morceau demandé,
/// pas un live, un remix, un documentaire ou une vidéo de 10 heures.
/// </summary>
public static class OnlineRanker
{
    public static readonly string[] BadWords =
    [
        "live", "remix", "cover", "reprise", "karaoke", "instrumental", "sped up", "speed up", "slowed", "reverb",
        "nightcore", "8d", "bass boosted", "extended", "acapella", "a cappella", "mashup", "parody", "parodie",
        "reaction", "react", "documentary", "documentaire", "biopic", "interview", "tutorial", "tuto", "lesson",
        "full album", "album complet", "megamix", "dj set", "trailer", "teaser", "bande annonce", "concert",
        "partie", "episode", "making of", "behind the scenes", "snippet", "preview", "extrait", "ringtone",
        "fortnite", "minecraft", "version longue",
    ];

    static readonly Regex Hours = new(@" \d+ ?(h|hr|hrs|hour|hours|heure|heures) ");

    public static double Score(OnlineResult r, string query, bool sourceBonus = true)
    {
        var q = OnlineText.Normalize(query);
        var qTokens = OnlineText.Tokens(q);
        var hay = OnlineText.Normalize(r.Title + " " + r.Uploader + " " + (r.SiteArtist ?? ""));
        var hTokens = OnlineText.Tokens(hay).ToHashSet();
        var s = 0.0;

        if (qTokens.Count > 0)
        {
            var found = qTokens.Count(hTokens.Contains);
            s += 45.0 * found / qTokens.Count;
            if (found == qTokens.Count) s += 10;
            if (OnlineText.Normalize(r.Title).Contains(q)) s += 8;
        }

        if (r.Duration is { } d)
        {
            s += d switch
            {
                < 45 => -60,
                < 90 => -10,
                < 480 => 15,
                < 720 => -12,
                _ => -55,
            };
            if (r.Source == OnlineSource.Soundcloud && Math.Abs(d - 30) < 0.6) s -= 80;
        }
        else s -= 5;
        if (r.IsLive) s -= 40;

        var titleNorm = " " + OnlineText.Normalize(r.Title) + " ";
        var penalty = 0.0;
        foreach (var w in BadWords)
        {
            var nw = OnlineText.Normalize(w);
            if (!(" " + q + " ").Contains($" {nw} ") && titleNorm.Contains($" {nw} ")) penalty += 25;
        }
        if (Hours.IsMatch(titleNorm)) penalty += 25;
        s -= Math.Min(penalty, 60);

        var channel = r.Uploader.ToLowerInvariant();
        if (channel.EndsWith(" - topic")) s += 20;
        if (channel.Contains("vevo")) s += 8;
        if (titleNorm.Contains(" official audio ") || titleNorm.Contains(" audio officiel ")) s += 10;
        else if (titleNorm.Contains(" official video ") || titleNorm.Contains(" official music video ")
                 || titleNorm.Contains(" clip officiel ")) s += 5;
        if (titleNorm.Contains(" lyrics ") || titleNorm.Contains(" paroles ")) s -= 3;

        if (r.ViewCount is { } v && v > 0) s += Math.Min(20, Math.Log10(v) * 2.2);
        s += Math.Max(0, 10 - r.Rank);
        if (sourceBonus && r.Source == OnlineSource.Youtube) s += 10;
        return s;
    }

    public static List<OnlineResult> Rank(IEnumerable<OnlineResult> results, string query) =>
        results.Select(r => (r, s: Score(r, query)))
            .OrderByDescending(x => x.s).ThenBy(x => x.r.Rank)
            .Select(x => x.r).ToList();

    /// <summary>Résultats plausibles (à moins de 25 points du premier).</summary>
    public static List<OnlineResult> Plausible(IReadOnlyList<OnlineResult> ranked, string query, int limit = 6)
    {
        if (ranked.Count == 0) return new();
        var top = Score(ranked[0], query, false);
        return ranked.Take(limit).Where(r => Score(r, query, false) > top - 25).ToList();
    }

    /// <summary>Le meilleur résultat est-il clairement devant ?</summary>
    public static bool IsAmbiguous(IReadOnlyList<OnlineResult> ranked, string query)
    {
        if (ranked.Count < 2) return false;
        var scores = ranked.Take(6).Select(r => Score(r, query, false)).OrderByDescending(x => x).ToList();
        return scores[0] - scores[1] < 25;
    }
}

public static class OnlineText
{
    /// <summary>Minuscules, sans accents ni ponctuation, espaces simples.</summary>
    public static string Normalize(string s)
    {
        var folded = Text.RemoveDiacritics(s.Normalize(NormalizationForm.FormKC)).ToLowerInvariant();
        var sb = new StringBuilder(folded.Length);
        var lastSpace = true;
        foreach (var ch in folded)
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); lastSpace = false; }
            else if (!lastSpace) { sb.Append(' '); lastSpace = true; }
        }
        return sb.ToString().Trim();
    }

    public static List<string> Tokens(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    static readonly string[] Noise =
    [
        "official music video", "official video", "official audio", "official lyric video", "official lyrics video",
        "official visualizer", "official clip", "clip officiel", "audio officiel", "video officielle", "vidéo officielle",
        "lyric video", "lyrics video", "lyrics", "lyric", "paroles", "audio", "visualizer", "visualiser", "music video",
        "videoclip", "video clip", "clip", "hd", "hq", "4k", "explicit", "clean", "official", "officiel", "officielle",
        "video", "vidéo",
    ];

    static readonly Regex Brackets = new(@"\s*[\(\[【]([^\)\]】]*)[\)\]】]");
    static readonly Regex Spaces = new(@"\s{2,}");

    public static string CleanTitle(string title)
    {
        var t = title;
        var matches = Brackets.Matches(t).Cast<Match>().ToList();
        for (var k = matches.Count - 1; k >= 0; k--)
        {
            var m = matches[k];
            var inner = Normalize(m.Groups[1].Value);
            if (inner.Length > 0 && RemoveNoise(inner).Length == 0) t = t.Remove(m.Index, m.Length);
        }
        foreach (var sep in new[] { " | ", " // ", " ｜ " })
        {
            var i = t.IndexOf(sep, StringComparison.Ordinal);
            if (i >= 0) t = t[..i];
        }
        t = Spaces.Replace(t, " ");
        return t.Trim().Trim('-', '–', '—', ' ', '\t').Trim();
    }

    static string RemoveNoise(string normalized)
    {
        var s = " " + normalized + " ";
        foreach (var n in Noise.OrderByDescending(x => x.Length))
            s = s.Replace($" {Normalize(n)} ", " ");
        return s.Trim();
    }

    /// <summary>« Artiste - Titre » → (Artiste, Titre). Accepte -, –, — entourés d'espaces.</summary>
    public static (string Artist, string Title)? SplitArtistTitle(string s)
    {
        foreach (var sep in new[] { " - ", " – ", " — ", " ‒ " })
        {
            var i = s.IndexOf(sep, StringComparison.Ordinal);
            if (i < 0) continue;
            var a = s[..i].Trim();
            var t = s[(i + sep.Length)..].Trim();
            if (a.Length > 0 && t.Length > 0) return (a, t);
        }
        return null;
    }

    public static string CleanChannel(string s)
    {
        var c = s.Trim();
        foreach (var suffix in new[] { " - Topic", " – Topic", "VEVO", " Official", " Officiel", " (Official)", " TV" })
            if (c.EndsWith(suffix, StringComparison.Ordinal)) c = c[..^suffix.Length].Trim();
        return c;
    }

    static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Nom de fichier / dossier sûr pour Windows (et lisible par Downtify / les clés USB FAT).</summary>
    public static string SafeFileName(string s, string fallback = "Inconnu")
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append("/\\:*?\"<>|".Contains(ch) || char.IsControl(ch) ? '_' : ch);
        var o = Spaces.Replace(sb.ToString(), " ").Trim();
        o = o.TrimStart('.').TrimEnd('.').Trim();
        if (o.Length > 120) o = new StringInfo(o).SubstringByTextElements(0, Math.Min(120, new StringInfo(o).LengthInTextElements)).Trim();
        if (o.Length > 0 && ReservedNames.Contains(o)) o = "_" + o;
        return o.Length == 0 ? fallback : o;
    }
}

/// <summary>Métadonnées finales écrites dans le fichier.</summary>
public sealed record DownloadMetadata(string Title, string Artist, string Album, int? Year)
{
    public static DownloadMetadata Resolve(TrackGuess guess, DownloadedInfo? info, OnlineSource source = OnlineSource.Youtube)
    {
        var g = guess;
        if (source == OnlineSource.Youtube && info?.Track?.Trim().NonEmpty() is { } track && info.Artist?.Trim().NonEmpty() is { } a)
        {
            g = new TrackGuess(a, OnlineText.CleanTitle(track));
            var list = info.Artists?.Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            if (list is { Count: > 1 })
                g = new TrackGuess(list[0] + " feat. " + string.Join(", ", list.Skip(1)), g.Title);
            g = g.MovingFeaturingToTitle();
        }
        var album = (source == OnlineSource.Youtube ? info?.Album?.Trim().NonEmpty() : null) ?? g.Title;
        return new DownloadMetadata(g.Title, g.Artist, album, info?.Year);
    }

    /// <summary>Rangement Downtify : « Artiste/Album/Artiste - Titre.ext » (relatif au dossier musique).</summary>
    public string RelativePath(string ext)
    {
        var a = OnlineText.SafeFileName(Artist, "Artiste inconnu");
        var al = OnlineText.SafeFileName(Album, "Singles");
        var file = OnlineText.SafeFileName($"{Artist} - {Title}", "Morceau");
        return $"{a}/{al}/{file}.{ext}";
    }
}

/// <summary>Lit une ligne de progression (« BMPROG  42.3% ») → 0…1.</summary>
public static class DownloadProgressParser
{
    public const string Marker = "BMPROG";

    public static double? Progress(string line)
    {
        var i = line.IndexOf(Marker, StringComparison.Ordinal);
        if (i < 0) return null;
        var rest = line[(i + Marker.Length)..].TrimStart();
        var number = new string(rest.TakeWhile(c => char.IsDigit(c) || c == '.' || c == ',').ToArray()).Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return Math.Clamp(v / 100, 0, 1);
    }
}
