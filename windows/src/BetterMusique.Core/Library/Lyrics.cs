using System.Globalization;
using System.Text.RegularExpressions;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playlists;

namespace BetterMusique.Core.Library;

/// <summary>Paroles : .lrc à côté du fichier → paroles intégrées (synchronisées ou non) → rien.</summary>
public static partial class LyricsLoader
{
    public static Lyrics Load(Track track, string root)
    {
        var audio = track.FullPath(root);
        var dir = Path.GetDirectoryName(audio)!;
        var baseName = Path.GetFileNameWithoutExtension(audio);
        string? lrcPath = null;
        try
        {
            var direct = Path.Combine(dir, baseName + ".lrc");
            if (File.Exists(direct)) lrcPath = direct;
            else
                lrcPath = Directory.EnumerateFiles(dir, baseName + ".*")
                    .FirstOrDefault(f => Path.GetExtension(f).Equals(".lrc", StringComparison.OrdinalIgnoreCase)
                                         && Path.GetFileNameWithoutExtension(f) == baseName);
        }
        catch { }
        if (lrcPath != null)
        {
            try
            {
                if (M3UParser.DecodeText(File.ReadAllBytes(lrcPath)) is { } text)
                {
                    var parsed = Parse(text, LyricsSource.LrcFile);
                    if (parsed.Lines.Count > 0) return parsed;
                }
            }
            catch { }
        }
        try
        {
            if (MetadataReader.EmbeddedLyrics(audio) is { } embedded)
            {
                var parsed = Parse(embedded, LyricsSource.Embedded);
                if (parsed.Lines.Count > 0) return parsed;
            }
        }
        catch { }
        return Lyrics.Empty;
    }

    /// <summary>Balises d'en-tête LRC reconnues (les autres crochets sont du texte, ex. « [Refrain : Artiste] »).</summary>
    static readonly HashSet<string> MetadataKeys =
        ["ar", "ti", "al", "au", "by", "length", "re", "ve", "la", "tool", "#", "id", "lang", "author", "version"];

    public static Lyrics Parse(string text, LyricsSource source)
    {
        var timed = new List<(double Time, int Order, string Text)>();
        var plain = new List<string>();
        var offset = 0.0;
        var body = text.StartsWith('﻿') ? text[1..] : text;

        foreach (var rawLine in body.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            var line = rawLine.Trim();
            var times = new List<double>();
            var isMeta = false;
            while (line.StartsWith('[') && line.IndexOf(']') is var close and > 0)
            {
                var tag = line[1..close];
                if (ParseTime(tag) is { } t) times.Add(t);
                else if (tag.StartsWith("offset:", StringComparison.OrdinalIgnoreCase))
                {
                    double.TryParse(tag[7..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms);
                    offset = ms / 1000;
                    isMeta = true;
                }
                else if (times.Count == 0 && tag.IndexOf(':') is var colon and >= 0
                         && MetadataKeys.Contains(tag[..colon].Trim().ToLowerInvariant()))
                    isMeta = true;
                else break;
                line = line[(close + 1)..];
            }
            var content = StripWordTimestamps(line).Trim();
            if (times.Count > 0)
                foreach (var t in times) timed.Add((t, timed.Count, content));
            else if (!isMeta)
                plain.Add(content);
        }

        if (timed.Count > 0)
        {
            // Tri stable : deux lignes au même instant gardent l'ordre du fichier.
            var sorted = timed.OrderBy(x => x.Time).ThenBy(x => x.Order).ToList();
            var lines = new List<LyricLine>();
            foreach (var (t, _, s) in sorted)
            {
                if (s.Length == 0 && (lines.Count == 0 || lines[^1].Text.Length == 0)) continue;
                lines.Add(new LyricLine(lines.Count, Math.Max(0, t - offset), s));
            }
            while (lines.Count > 0 && lines[^1].Text.Length == 0) lines.RemoveAt(lines.Count - 1);
            return new Lyrics(lines, true, source);
        }

        var cleaned = new List<string>();
        foreach (var s in plain)
        {
            if (s.Length == 0 && (cleaned.Count == 0 || cleaned[^1].Length == 0)) continue;
            cleaned.Add(s);
        }
        while (cleaned.Count > 0 && cleaned[^1].Length == 0) cleaned.RemoveAt(cleaned.Count - 1);
        var plainLines = cleaned.Select((s, i) => new LyricLine(i, null, s)).ToList();
        return new Lyrics(plainLines, false, plainLines.Count == 0 ? LyricsSource.None : source);
    }

    /// <summary>« 01:02.34 », « 1:02 », « 01:02:34 » → secondes.</summary>
    public static double? ParseTime(string s)
    {
        var parts = s.Split(':');
        if (parts.Length is not (2 or 3)) return null;
        if (!int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes < 0) return null;
        var sec = parts[1].Trim();
        if (sec.Length == 0 || !char.IsDigit(sec[0])) return null;
        if (parts.Length == 3) sec += "." + parts[2].Trim();
        if (!double.TryParse(sec, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)) return null;
        return minutes * 60 + seconds;
    }

    [GeneratedRegex(@"<\d+:\d+(?:[.:]\d+)?>")]
    private static partial Regex WordTimestamp();

    /// <summary>Supprime les marqueurs mot à mot de l'« Enhanced LRC » : &lt;00:12.34&gt;</summary>
    static string StripWordTimestamps(string s) => s.Contains('<') ? WordTimestamp().Replace(s, "") : s;

    /// <summary>Index de la ligne active pour un temps donné (recherche dichotomique).</summary>
    public static int? ActiveIndex(IReadOnlyList<LyricLine> lines, double time)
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
}

/// <summary>
/// Clip vidéo à côté d'un morceau : Downtify l'enregistre sous « &lt;nom du fichier audio&gt;-video.mp4 ».
/// On accepte aussi .mov / .m4v, et le nom avec l'extension audio (« titre.mp3-video.mp4 »).
/// Ces fichiers ne sont jamais des morceaux (le scanner ne retient que les extensions audio).
/// </summary>
public static class ClipFinder
{
    public static readonly string[] VideoExtensions = ["mp4", "mov", "m4v"];

    public static List<string> Candidates(string audioFullPath)
    {
        var dir = Path.GetDirectoryName(audioFullPath)!;
        var baseName = Path.GetFileNameWithoutExtension(audioFullPath);
        var full = Path.GetFileName(audioFullPath);
        var output = new List<string>();
        foreach (var ext in VideoExtensions)
        {
            output.Add(Path.Combine(dir, $"{baseName}-video.{ext}"));
            output.Add(Path.Combine(dir, $"{full}-video.{ext}"));
            output.Add(Path.Combine(dir, $"{baseName}.{ext}"));
        }
        return output;
    }

    public static string? Clip(string audioFullPath) => Candidates(audioFullPath).FirstOrDefault(File.Exists);
}
