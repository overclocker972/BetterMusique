namespace BetterMusique.Core.Model;

// Partagé entre l'app et l'économiseur d'écran BetterMusique.scr.

public readonly record struct RGBColor(double R, double G, double B);

public sealed record SharedLyricLine(double? Time, string Text);

/// <summary>État « À l'écoute » écrit par l'app et lu par l'économiseur (même format que sur Mac).</summary>
public sealed record SharedNowPlaying
{
    public const int CurrentVersion = 1;
    public int Version { get; init; } = CurrentVersion;
    public bool IsPlaying { get; init; }
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public double Duration { get; init; }
    /// <summary>Position au moment <see cref="UpdatedAt"/> ; l'économiseur extrapole si <see cref="IsPlaying"/>.</summary>
    public double Position { get; init; }
    public DateTime UpdatedAt { get; init; } = DateTime.UtcNow;
    public ScreenSaverMode Mode { get; init; }
    public List<SharedLyricLine> Lyrics { get; init; } = new();
    public bool LyricsSynced { get; init; }
    public List<RGBColor> Palette { get; init; } = new();
    /// <summary>Nom du fichier de pochette (dans le même dossier), null = pas de pochette.</summary>
    public string? ArtworkFile { get; init; }

    public double LivePosition(DateTime? at = null)
    {
        if (!IsPlaying) return Position;
        var elapsed = Math.Max(0, ((at ?? DateTime.UtcNow) - UpdatedAt).TotalSeconds);
        return Math.Min(Duration > 0 ? Duration : double.PositiveInfinity, Position + elapsed);
    }

    /// <summary>« En lecture » mais le morceau aurait dû finir depuis longtemps (app fermée brutalement…).</summary>
    public bool IsStale(DateTime? at = null)
    {
        if (!IsPlaying) return false;
        var elapsed = ((at ?? DateTime.UtcNow) - UpdatedAt).TotalSeconds;
        return Duration > 0 ? Position + elapsed > Duration + 15 : elapsed > 15 * 60;
    }

    public bool SameContent(SharedNowPlaying o) =>
        IsPlaying == o.IsPlaying && Title == o.Title && Artist == o.Artist && Album == o.Album
        && Duration == o.Duration && Mode == o.Mode && LyricsSynced == o.LyricsSynced && ArtworkFile == o.ArtworkFile
        && Lyrics.SequenceEqual(o.Lyrics) && Palette.SequenceEqual(o.Palette);

    public static int? ActiveLine(IReadOnlyList<SharedLyricLine> lines, double time)
    {
        int lo = 0, hi = lines.Count - 1;
        int? result = null;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].Time is { } t && t <= time) { result = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return result;
    }

    public const string StateFile = "now-playing.json";
}

/// <summary>Extrait les couleurs dominantes d'une pochette (pixels RGBA) pour les fonds animés.</summary>
public static class ColorExtractor
{
    public static readonly IReadOnlyList<RGBColor> Fallback =
    [
        new(0.93, 0.24, 0.42), new(0.55, 0.20, 0.78), new(0.98, 0.45, 0.36), new(0.28, 0.22, 0.62), new(0.78, 0.18, 0.55),
    ];

    sealed class Bucket { public double R, G, B, W, N; }

    /// <summary><paramref name="rgba"/> : pixels 8 bits RGBA (idéalement une vignette de 40×40).</summary>
    public static List<RGBColor> Palette(ReadOnlySpan<byte> rgba, int count = 5)
    {
        if (rgba.Length < 4) return Fallback.ToList();
        var buckets = new Dictionary<int, Bucket>();
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            var a = rgba[i + 3] / 255.0;
            if (a < 0.1) continue;
            double r = rgba[i] / 255.0, g = rgba[i + 1] / 255.0, b = rgba[i + 2] / 255.0;
            var (h, s, v) = Hsb(r, g, b);
            var key = s < 0.16 || v < 0.1 ? 1000 + (int)(v * 3.99) : (int)(h * 17.99) * 2 + (v < 0.5 ? 0 : 1);
            var weight = (0.35 + s * 1.65) * (v < 0.08 ? 0.15 : 1);
            if (!buckets.TryGetValue(key, out var bucket)) buckets[key] = bucket = new Bucket();
            bucket.R += r * weight; bucket.G += g * weight; bucket.B += b * weight; bucket.W += weight; bucket.N++;
        }
        var ranked = buckets.Values.Where(b => b.W > 0).OrderByDescending(b => b.W)
            .Select(b => new RGBColor(b.R / b.W, b.G / b.W, b.B / b.W)).ToList();
        var chosen = new List<RGBColor>();
        foreach (var c in ranked)
        {
            if (chosen.Count >= count) break;
            if (chosen.All(x => Distance(x, c) > 0.16)) chosen.Add(c);
        }
        if (chosen.Count == 0) return Fallback.ToList();
        var k = 0;
        while (chosen.Count < count)
        {
            var baseColor = chosen[k % chosen.Count];
            var (h, s, v) = Hsb(baseColor.R, baseColor.G, baseColor.B);
            chosen.Add(Rgb(h, s, k % 2 == 0 ? v * 0.62 : Math.Min(1, v * 1.3)));
            k++;
        }
        // Ajustement pour un fond lisible sous du texte blanc
        return chosen.Select(c =>
        {
            var (h, s, v) = Hsb(c.R, c.G, c.B);
            return Rgb(h, Math.Min(1, s * 1.12), Math.Min(0.72, Math.Max(0.2, v)));
        }).ToList();
    }

    static double Distance(RGBColor a, RGBColor b)
    {
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    public static (double H, double S, double V) Hsb(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        var h = 0.0;
        if (delta > 0)
        {
            if (max == r) h = ((g - b) / delta) % 6;
            else if (max == g) h = (b - r) / delta + 2;
            else h = (r - g) / delta + 4;
            h /= 6;
            if (h < 0) h += 1;
        }
        return (h, max == 0 ? 0 : delta / max, max);
    }

    public static RGBColor Rgb(double h, double s, double v)
    {
        var i = (int)(h * 6) % 6;
        var f = h * 6 - (int)(h * 6);
        double p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
        return i switch
        {
            0 => new(v, t, p),
            1 => new(q, v, p),
            2 => new(p, v, t),
            3 => new(p, q, v),
            4 => new(t, p, v),
            _ => new(v, p, q),
        };
    }
}
