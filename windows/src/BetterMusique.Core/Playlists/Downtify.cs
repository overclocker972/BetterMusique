using System.Text;
using BetterMusique.Core.Model;
using BetterMusique.Core.Util;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterMusique.Core.Playlists;

/// <summary>Lecture des .m3u du dossier « Playlists » de Downtify (jamais d'écriture dans ces fichiers).</summary>
public static class M3UParser
{
    static M3UParser() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Trouve le dossier Playlists (insensible à la casse) et lit tous ses .m3u / .m3u8.</summary>
    public static List<M3UPlaylist> Scan(string root)
    {
        try
        {
            var dir = Directory.EnumerateDirectories(root)
                .FirstOrDefault(d => Path.GetFileName(d).Equals("playlists", StringComparison.OrdinalIgnoreCase));
            if (dir == null) return new();
            var files = Directory.EnumerateFiles(dir)
                .Select(Path.GetFileName).OfType<string>()
                .Where(f => !f.StartsWith('.') && (f.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)
                                                   || f.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(f => f, Text.Natural)
                .ToList();
            var result = new List<M3UPlaylist>();
            foreach (var file in files)
            {
                try
                {
                    var full = Path.Combine(dir, file);
                    var data = File.ReadAllBytes(full);
                    var utf8Only = file.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
                    if (DecodeText(data, utf8Only) is not { } text) continue;
                    var paths = Parse(text, dir, root);
                    var baseName = Path.GetFileNameWithoutExtension(file);
                    string? cover = null;
                    foreach (var ext in new[] { "jpg", "jpeg", "png", "webp" })
                    {
                        var p = Path.Combine(dir, $"{baseName}.{ext}");
                        if (File.Exists(p)) { cover = p; break; }
                    }
                    result.Add(new M3UPlaylist(Text.Nfc(file), Text.Nfc(baseName), paths, cover));
                }
                catch { }
            }
            return result;
        }
        catch { return new(); }
    }

    /// <summary>UTF-8 (avec ou sans BOM), UTF-16 avec BOM, puis Windows-1252 pour les vieux .m3u.</summary>
    public static string? DecodeText(byte[] data, bool utf8Only = false)
    {
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        try
        {
            var s = new UTF8Encoding(false, true).GetString(data);
            return s.StartsWith('\uFEFF') ? s[1..] : s;
        }
        catch (DecoderFallbackException)
        {
            if (utf8Only) return null;
            return Encoding.GetEncoding(1252).GetString(data);
        }
    }

    /// <summary>
    /// Chemins relatifs au dossier musique, dans l'ordre du fichier, sans doublon.
    /// Gère : commentaires #…, chemins relatifs (« \ » Windows ou « / »), absolus (C:\…, /…), URL file:// (encodées en %),
    /// fins de ligne CRLF, et racine passant par un lien symbolique.
    /// </summary>
    public static List<string> Parse(string text, string m3uDirectory, string root)
    {
        var seen = new HashSet<string>();
        var paths = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var candidates = new List<string>();
            if (line.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(line, UriKind.Absolute, out var u) && u.IsFile) candidates.Add(u.LocalPath);
                else
                {
                    var decoded = Uri.UnescapeDataString(line);
                    if (Uri.TryCreate(decoded, UriKind.Absolute, out var u2) && u2.IsFile) candidates.Add(u2.LocalPath);
                }
            }
            else if (line.Contains("://"))
            {
                continue; // flux web : ignoré
            }
            else
            {
                var variants = new List<string> { line };
                if (line.Contains('%')) { try { variants.Add(Uri.UnescapeDataString(line)); } catch { } }
                foreach (var v in variants)
                {
                    var normalized = v.Replace('\\', '/');
                    string full;
                    if (IsAbsolute(normalized)) full = normalized;
                    else full = Path.Combine(m3uDirectory, normalized.Replace('/', Path.DirectorySeparatorChar));
                    try { candidates.Add(Path.GetFullPath(full)); } catch { }
                }
            }
            // Premier candidat qui existe ; sinon le premier (fichier pas encore téléchargé).
            var chosen = candidates.FirstOrDefault(File.Exists) ?? candidates.FirstOrDefault();
            if (chosen == null) continue;
            var rel = Relative(root, chosen);
            if (rel != null && seen.Add(rel)) paths.Add(rel);
        }
        return paths;
    }

    static bool IsAbsolute(string p) =>
        p.StartsWith('/') || (p.Length >= 3 && char.IsLetter(p[0]) && p[1] == ':' && p[2] == '/');

    static string? Relative(string root, string full)
    {
        var forms = new List<string> { root };
        try
        {
            var resolved = new DirectoryInfo(root).ResolveLinkTarget(true)?.FullName;
            if (resolved != null) forms.Add(resolved);
        }
        catch { }
        foreach (var r in forms)
            if (PathUtil.ToRelative(r, full) is { } rel) return rel;
        return null;
    }
}

/// <summary>
/// Importe automatiquement chaque .m3u de Downtify comme une vraie playlist BetterMusique.
/// - une seule fois par .m3u (le lien est mémorisé dans playlists.json) ;
/// - les morceaux ajoutés plus tard au .m3u sont ajoutés à la fin de la playlist ;
/// - ce que l'utilisateur a modifié (titres retirés, ordre, nom) n'est jamais réécrit.
/// </summary>
public sealed partial class DowntifyImporter : ObservableObject
{
    public abstract record Event
    {
        public sealed record Imported(string Name, int Count) : Event;
        public sealed record Linked(string Name) : Event;
        public sealed record Appended(string Name, int Count) : Event;
    }

    public IReadOnlyList<M3UPlaylist> M3us { get; private set; } = Array.Empty<M3UPlaylist>();
    /// <summary>Pochette fournie par Downtify à côté du .m3u, par playlist liée.</summary>
    [ObservableProperty] private IReadOnlyDictionary<Guid, string> covers = new Dictionary<Guid, string>();
    public bool HasScanned { get; private set; }

    int generation;
    CancellationTokenSource? pending;

    /// <summary>Relit les .m3u après un court délai ; seule la lecture la plus récente compte.</summary>
    public void ScheduleScan(string root, double delay = 0.4, Action? then = null)
    {
        generation++;
        var gen = generation;
        pending?.Cancel();
        var cts = pending = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            if (delay > 0) { try { await Task.Delay(TimeSpan.FromSeconds(delay), cts.Token); } catch { return; } }
            if (cts.IsCancellationRequested) return;
            var loaded = M3UParser.Scan(root);
            Ui.Post(() =>
            {
                if (gen != generation || cts.IsCancellationRequested) return;
                if (loaded.Count != M3us.Count || loaded.Zip(M3us).Any(p => !p.First.SameAs(p.Second))) M3us = loaded;
                HasScanned = true;
                then?.Invoke();
            });
        });
    }

    /// <summary>Pour les tests.</summary>
    public void SetM3us(IReadOnlyList<M3UPlaylist> list) { M3us = list; HasScanned = true; }

    public void Reset()
    {
        generation++;
        pending?.Cancel();
        M3us = Array.Empty<M3UPlaylist>();
        Covers = new Dictionary<Guid, string>();
        HasScanned = false;
    }

    /// <summary>Applique les .m3u connus aux playlists. Renvoie ce qui a changé (pour un petit message).</summary>
    public List<Event> Sync(PlaylistStore store, Func<string, bool> present)
    {
        var events = new List<Event>();
        if (store.IsReadOnly) return events;
        var newCovers = new Dictionary<Guid, string>();

        foreach (var m3u in M3us)
        {
            var available = m3u.TrackPaths.Where(present).ToList();
            if (store.Downtify.TryGetValue(m3u.Id, out var link))
            {
                var known = link.KnownPaths.ToHashSet();
                var fresh = available.Where(p => !known.Contains(p)).ToList();
                if (fresh.Count > 0)
                {
                    if (store.Get(link.PlaylistId) is { } p)
                    {
                        var added = store.Add(fresh, p.Id);
                        if (added.Count > 0) events.Add(new Event.Appended(p.Name, added.Count));
                    }
                    store.SetDowntifyLink(m3u.Id, link with { KnownPaths = link.KnownPaths.Concat(fresh).ToList() });
                }
                if (m3u.CoverPath != null) newCovers[link.PlaylistId] = m3u.CoverPath;
                continue;
            }

            if (available.Count == 0) continue; // rien de téléchargé pour l'instant
            var linkedIds = store.Downtify.Values.Select(l => l.PlaylistId).ToHashSet();
            var existing = store.Playlists.FirstOrDefault(p => Text.EqualsLoose(p.Name, m3u.Name) && !linkedIds.Contains(p.Id));
            if (existing != null)
            {
                // Playlist déjà convertie à la main : on la relie, sans rien ajouter ni dupliquer.
                store.SetDowntifyLink(m3u.Id, new DowntifyLink(existing.Id, available));
                events.Add(new Event.Linked(existing.Name));
                if (m3u.CoverPath != null) newCovers[existing.Id] = m3u.CoverPath;
            }
            else if (store.Create(m3u.Name, available) is { } created)
            {
                store.SetDowntifyLink(m3u.Id, new DowntifyLink(created.Id, available));
                events.Add(new Event.Imported(created.Name, available.Count));
                if (m3u.CoverPath != null) newCovers[created.Id] = m3u.CoverPath;
            }
        }
        if (newCovers.Count != Covers.Count || newCovers.Any(kv => !Covers.TryGetValue(kv.Key, out var v) || v != kv.Value))
            Covers = newCovers;
        return events;
    }
}
