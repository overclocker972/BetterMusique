using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BetterMusique.Core.Model;
using BetterMusique.Core.Util;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterMusique.Core.Playlists;

/// <summary>Une sauvegarde de playlists.json disponible pour restauration.</summary>
public sealed record PlaylistBackup(string Path, DateTime Date, int PlaylistCount, int TrackCount)
{
    public string Kind
    {
        get
        {
            var name = System.IO.Path.GetFileName(Path);
            if (name.StartsWith("avant-restauration", StringComparison.Ordinal)) return "Avant restauration";
            if (name.StartsWith("illisible", StringComparison.Ordinal)) return "Fichier illisible mis de côté";
            if (name.StartsWith("v1", StringComparison.Ordinal)) return "Ancien format";
            return "Automatique";
        }
    }
}

/// <summary>
/// Playlists BetterMusique, persistées en JSON dans %APPDATA%\BetterMusique.
///
/// Sécurité des données :
/// - schéma versionné (schemaVersion), migration de l'ancien format (tableau simple) ;
/// - si le fichier est illisible ou plus récent que l'app : lecture seule, rien n'est jamais réécrit ;
/// - après chaque sauvegarde réussie : rotation de 3 sauvegardes horodatées (Sauvegardes\auto-*.json) ;
/// - restauration d'une sauvegarde depuis l'interface (le fichier actuel est d'abord mis de côté).
/// </summary>
public sealed partial class PlaylistStore : ObservableObject
{
    List<Playlist> playlists = new();
    public IReadOnlyList<Playlist> Playlists => playlists;
    /// <summary>chemin de morceau → playlists qui le contiennent.</summary>
    public IReadOnlyDictionary<string, List<Guid>> Membership { get; private set; } = new Dictionary<string, List<Guid>>();
    /// <summary>fichier .m3u (nom) → lien vers une playlist.</summary>
    public IReadOnlyDictionary<string, DowntifyLink> Downtify => downtify;
    Dictionary<string, DowntifyLink> downtify = new();

    /// <summary>Incrémenté à chaque modification (clé des caches de l'interface).</summary>
    [ObservableProperty] private int revision;
    /// <summary>Non nul = le fichier n'a pas pu être chargé → lecture seule.</summary>
    [ObservableProperty] private string? loadProblem;
    [ObservableProperty] private IReadOnlyList<PlaylistBackup> backups = Array.Empty<PlaylistBackup>();

    public bool IsReadOnly => LoadProblem != null;

    /// <summary>Après chaque modification.</summary>
    public event Action? Changed;
    /// <summary>Fournit titre/artiste/durée d'un morceau présent, pour les mémoriser dans la playlist.</summary>
    public Func<string, TrackSnapshot?>? SnapshotProvider { get; set; }

    public string FilePath { get; }
    public string BackupsDirectory { get; }
    Task lastSave = Task.CompletedTask;
    bool backedUpThisSession;

    public const int BackupsToKeep = 3;
    public static readonly TimeSpan BackupMinimumInterval = TimeSpan.FromMinutes(10);

    public PlaylistStore(string? filePath = null, string? backupsDirectory = null)
    {
        FilePath = filePath ?? AppPaths.Playlists;
        BackupsDirectory = backupsDirectory ?? AppPaths.BackupsDirectory;
        Load();
    }

    // MARK: Lecture

    public Playlist? Get(Guid id) => playlists.FirstOrDefault(p => p.Id == id);
    public bool Contains(string path, Guid id) => Membership.TryGetValue(path, out var l) && l.Contains(id);
    public IReadOnlyList<string> Names(string path) =>
        Membership.TryGetValue(path, out var l) ? l.Select(id => Get(id)?.Name).OfType<string>().ToList() : Array.Empty<string>();

    /// <summary>Nom du .m3u Downtify lié à cette playlist, s'il y en a un.</summary>
    public string? DowntifyFile(Guid id) => downtify.FirstOrDefault(kv => kv.Value.PlaylistId == id).Key;

    public string UniqueName(string baseName)
    {
        var trimmed = baseName.Trim();
        var root = trimmed.Length == 0 ? "Nouvelle playlist" : trimmed;
        var existing = playlists.Select(p => p.Name.ToLowerInvariant()).ToHashSet();
        if (!existing.Contains(root.ToLowerInvariant())) return root;
        var n = 2;
        while (existing.Contains($"{root} {n}".ToLowerInvariant())) n++;
        return $"{root} {n}";
    }

    // MARK: Modifications (toutes refusées en lecture seule)

    public Playlist? Create(string name, IEnumerable<string>? paths = null)
    {
        if (IsReadOnly) return null;
        var seen = new HashSet<string>();
        var unique = (paths ?? Enumerable.Empty<string>()).Where(seen.Add).ToList();
        var p = new Playlist(UniqueName(name), unique);
        foreach (var path in unique)
            if (SnapshotProvider?.Invoke(path) is { } s) p.Snapshots[path] = s;
        playlists.Add(p);
        DidChange();
        return p;
    }

    public void Restore(Playlist playlist, int index)
    {
        if (IsReadOnly || Get(playlist.Id) != null) return;
        playlists.Insert(Math.Clamp(index, 0, playlists.Count), playlist);
        DidChange();
    }

    public void Rename(Guid id, string name)
    {
        var trimmed = name.Trim();
        if (IsReadOnly || trimmed.Length == 0 || Index(id) is not { } i) return;
        playlists[i].Name = trimmed;
        playlists[i].Modified = DateTime.UtcNow;
        DidChange();
    }

    /// <summary>Supprime la playlist (jamais les fichiers). Renvoie la playlist et son index pour l'annulation.</summary>
    public (Playlist Playlist, int Index)? Delete(Guid id)
    {
        if (IsReadOnly || Index(id) is not { } i) return null;
        var removed = playlists[i];
        playlists.RemoveAt(i);
        DidChange();
        return (removed, i);
    }

    /// <summary>Ajoute les morceaux absents à la fin ; renvoie ceux réellement ajoutés.</summary>
    public List<string> Add(IEnumerable<string> paths, Guid id)
    {
        if (IsReadOnly || Index(id) is not { } i) return new();
        var existing = playlists[i].TrackPaths.ToHashSet();
        var added = paths.Where(existing.Add).ToList();
        if (added.Count == 0) return added;
        playlists[i].TrackPaths.AddRange(added);
        foreach (var p in added)
            if (SnapshotProvider?.Invoke(p) is { } s) playlists[i].Snapshots[p] = s;
        playlists[i].Modified = DateTime.UtcNow;
        DidChange();
        return added;
    }

    /// <summary>Retire des morceaux ; renvoie (chemin, index) pour pouvoir annuler.</summary>
    public List<(string Path, int Index)> Remove(IReadOnlySet<string> paths, Guid id)
    {
        if (IsReadOnly || Index(id) is not { } i) return new();
        var removed = playlists[i].TrackPaths.Select((p, idx) => (p, idx)).Where(x => paths.Contains(x.p)).ToList();
        if (removed.Count == 0) return removed;
        playlists[i].TrackPaths.RemoveAll(paths.Contains);
        playlists[i].Modified = DateTime.UtcNow;
        DidChange();
        return removed;
    }

    public void Reinsert(IEnumerable<(string Path, int Index)> entries, Guid id)
    {
        if (IsReadOnly || Index(id) is not { } i) return;
        foreach (var (path, idx) in entries.OrderBy(e => e.Index))
            if (!playlists[i].TrackPaths.Contains(path))
                playlists[i].TrackPaths.Insert(Math.Min(idx, playlists[i].TrackPaths.Count), path);
        playlists[i].Modified = DateTime.UtcNow;
        DidChange();
    }

    /// <summary>Déplace des morceaux (indices dans la playlist) avant l'index <paramref name="destination"/> (sémantique SwiftUI onMove).</summary>
    public void Move(Guid id, IReadOnlyCollection<int> source, int destination)
    {
        if (IsReadOnly || Index(id) is not { } i) return;
        var list = playlists[i].TrackPaths;
        var set = source.Where(s => s >= 0 && s < list.Count).ToHashSet();
        if (set.Count == 0) return;
        var moving = set.OrderBy(x => x).Select(x => list[x]).ToList();
        var before = set.Count(x => x < destination);
        var rest = list.Where((_, idx) => !set.Contains(idx)).ToList();
        var insertAt = Math.Clamp(destination - before, 0, rest.Count);
        rest.InsertRange(insertAt, moving);
        if (rest.SequenceEqual(list)) return;
        playlists[i].TrackPaths = rest;
        playlists[i].Modified = DateTime.UtcNow;
        DidChange();
    }

    public void SetOrder(IEnumerable<string> paths, Guid id)
    {
        if (IsReadOnly || Index(id) is not { } i) return;
        playlists[i].TrackPaths = paths.ToList();
        playlists[i].Modified = DateTime.UtcNow;
        DidChange();
    }

    /// <summary>Remplace un fichier introuvable par un autre (même morceau déplacé/renommé) dans toutes les playlists.</summary>
    public List<(Guid Id, List<string> Paths)> Relink(string old, string @new)
    {
        var before = new List<(Guid, List<string>)>();
        if (IsReadOnly || old == @new) return before;
        foreach (var p in playlists.Where(p => p.TrackPaths.Contains(old)))
        {
            before.Add((p.Id, new List<string>(p.TrackPaths)));
            if (p.TrackPaths.Contains(@new)) p.TrackPaths.RemoveAll(x => x == old);
            else p.TrackPaths = p.TrackPaths.Select(x => x == old ? @new : x).ToList();
            if (SnapshotProvider?.Invoke(@new) is { } s) p.Snapshots[@new] = s;
            p.Modified = DateTime.UtcNow;
        }
        if (before.Count > 0) DidChange();
        return before;
    }

    public void RestoreOrders(IEnumerable<(Guid Id, List<string> Paths)> orders)
    {
        if (IsReadOnly) return;
        foreach (var (id, paths) in orders)
            if (Index(id) is { } i) playlists[i].TrackPaths = new List<string>(paths);
        DidChange();
    }

    /// <summary>Met à jour les infos mémorisées des morceaux présents (sans rien retirer).</summary>
    public void RefreshSnapshots(IReadOnlyDictionary<string, Track> lookup)
    {
        if (IsReadOnly) return;
        var changed = false;
        foreach (var p in playlists)
            foreach (var path in p.TrackPaths)
            {
                if (!lookup.TryGetValue(path, out var t)) continue;
                var snap = TrackSnapshot.From(t);
                if (!p.Snapshots.TryGetValue(path, out var old) || old != snap) { p.Snapshots[path] = snap; changed = true; }
            }
        if (changed) Save();
    }

    // MARK: Downtify

    public void SetDowntifyLink(string file, DowntifyLink link)
    {
        if (IsReadOnly) return;
        if (downtify.TryGetValue(file, out var old) && old.PlaylistId == link.PlaylistId && old.KnownPaths.SequenceEqual(link.KnownPaths)) return;
        downtify[file] = link;
        DidChange();
    }

    // MARK: Persistance

    int? Index(Guid id)
    {
        var i = playlists.FindIndex(p => p.Id == id);
        return i < 0 ? null : i;
    }

    void DidChange()
    {
        RebuildMembership();
        Revision++;
        OnPropertyChanged(nameof(Playlists));
        Save();
        Changed?.Invoke();
    }

    void RebuildMembership()
    {
        var m = new Dictionary<string, List<Guid>>();
        foreach (var p in playlists)
            foreach (var path in p.TrackPaths)
            {
                if (!m.TryGetValue(path, out var l)) m[path] = l = new();
                if (!l.Contains(p.Id)) l.Add(p.Id);
            }
        Membership = m;
    }

    public abstract record Decoded
    {
        public sealed record Current(PlaylistFile File) : Decoded;
        public sealed record Legacy(List<Playlist> Playlists) : Decoded;
        public sealed record TooNew(int Version) : Decoded;
    }

    /// <summary>Décode le contenu de playlists.json (nouveau format, ancien format, ou version inconnue).</summary>
    public static Decoded Decode(byte[] data)
    {
        var node = JsonNode.Parse(data, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true })
            ?? throw new JsonException("vide");
        if (node is JsonObject o && o["schemaVersion"] is { } v)
        {
            var version = v.GetValue<int>();
            if (version > PlaylistFile.CurrentVersion) return new Decoded.TooNew(version);
            var file = o.Deserialize<PlaylistFile>(Json.Pretty) ?? throw new JsonException("illisible");
            if (file.Playlists == null) throw new JsonException("playlists manquantes");
            file.Downtify ??= new();
            foreach (var p in file.Playlists) Sanitize(p);
            return new Decoded.Current(file);
        }
        if (node is JsonArray)
        {
            var list = node.Deserialize<List<Playlist>>(Json.Pretty) ?? throw new JsonException("illisible");
            foreach (var p in list) Sanitize(p);
            return new Decoded.Legacy(list);
        }
        throw new JsonException("format inconnu");
    }

    static void Sanitize(Playlist p)
    {
        if (p.Name == null || p.TrackPaths == null) throw new JsonException("playlist incomplète");
        p.Snapshots ??= new();
    }

    void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) { LoadProblem = null; return; }
            byte[] data;
            try { data = File.ReadAllBytes(FilePath); }
            catch (Exception e) { LoadProblem = $"Le fichier des playlists n'a pas pu être lu ({e.Message})."; return; }
            try
            {
                switch (Decode(data))
                {
                    case Decoded.Current c:
                        playlists = c.File.Playlists;
                        downtify = c.File.Downtify;
                        LoadProblem = null;
                        break;
                    case Decoded.Legacy l:
                        playlists = l.Playlists;
                        downtify = new();
                        LoadProblem = null;
                        // Migration : on garde une copie de l'ancien format, puis on réécrit en v2.
                        CopyToBackups("v1");
                        Save();
                        break;
                    case Decoded.TooNew t:
                        LoadProblem = $"Le fichier des playlists vient d'une version plus récente de BetterMusique (schéma {t.Version}).";
                        break;
                }
            }
            catch
            {
                LoadProblem = "Le fichier des playlists est illisible ou abîmé.";
            }
        }
        finally
        {
            RebuildMembership();
            Revision++;
            RefreshBackups();
        }
    }

    /// <summary>Recharge depuis le disque (bouton « Réessayer » de la bannière).</summary>
    public void Reload()
    {
        playlists = new();
        downtify = new();
        Load();
        OnPropertyChanged(nameof(Playlists));
        Changed?.Invoke();
    }

    void Save()
    {
        if (IsReadOnly) return;
        var file = new PlaylistFile { Playlists = playlists, Downtify = downtify };
        byte[] data;
        try { data = Json.Serialize(file); }
        catch (Exception e) { Log.Write("encodage des playlists impossible : " + e.Message); return; }
        var seq = JsonWriter.NextSequence();
        var path = FilePath;
        var dir = BackupsDirectory;
        var force = !backedUpThisSession;
        backedUpThisSession = true;
        var previous = lastSave;
        lastSave = Task.Run(async () =>
        {
            await previous;
            var written = await JsonWriter.Shared.WriteAsync(data, path, seq, w => RotateBackups(w, dir, force));
            if (written) Ui.Post(RefreshBackups);
        });
    }

    /// <summary>Attend la fin des sauvegardes en cours (tests, fermeture).</summary>
    public async Task FlushAsync()
    {
        while (true)
        {
            var t = lastSave;
            await t;
            if (t == lastSave) break;
        }
    }

    /// <summary>
    /// Copie le fichier fraîchement écrit dans Sauvegardes\auto-&lt;date&gt;.json et ne garde que les 3 plus récentes.
    /// Une nouvelle copie au plus toutes les 10 minutes (et toujours à la première sauvegarde d'une session).
    /// </summary>
    public static void RotateBackups(string file, string dir, bool force, DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        try
        {
            Directory.CreateDirectory(dir);
            var autos = Directory.GetFiles(dir, "auto-*.json").Select(Path.GetFileName).OfType<string>()
                .OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (!force && autos.Count > 0)
            {
                var newest = File.GetLastWriteTime(Path.Combine(dir, autos[^1]));
                if (at - newest < BackupMinimumInterval) return;
            }
            var name = $"auto-{Stamp(at)}.json";
            var n = 2;
            while (File.Exists(Path.Combine(dir, name))) name = $"auto-{Stamp(at)}-{n++}.json";
            File.Copy(file, Path.Combine(dir, name));
            File.SetLastWriteTime(Path.Combine(dir, name), at);
            var all = autos.Append(name).OrderBy(x => x, StringComparer.Ordinal).ToList();
            foreach (var old in all.Take(Math.Max(0, all.Count - BackupsToKeep)))
                try { File.Delete(Path.Combine(dir, old)); } catch { }
        }
        catch (Exception e) { Log.Write("sauvegarde des playlists impossible : " + e.Message); }
    }

    public static string Stamp(DateTime date) => date.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);

    void CopyToBackups(string prefix)
    {
        try
        {
            Directory.CreateDirectory(BackupsDirectory);
            if (!File.Exists(FilePath)) return;
            var dest = Path.Combine(BackupsDirectory, $"{prefix}-{Stamp(DateTime.Now)}.json");
            File.Copy(FilePath, dest, overwrite: true);
        }
        catch { }
    }

    public void RefreshBackups()
    {
        var list = new List<PlaylistBackup>();
        try
        {
            if (Directory.Exists(BackupsDirectory))
                foreach (var path in Directory.GetFiles(BackupsDirectory, "*.json"))
                {
                    try
                    {
                        var date = File.GetLastWriteTime(path);
                        List<Playlist> lists;
                        switch (Decode(File.ReadAllBytes(path)))
                        {
                            case Decoded.Current c: lists = c.File.Playlists; break;
                            case Decoded.Legacy l: lists = l.Playlists; break;
                            default: continue;
                        }
                        list.Add(new PlaylistBackup(path, date, lists.Count, lists.Sum(p => p.TrackPaths.Count)));
                    }
                    catch { }
                }
        }
        catch { }
        Backups = list.OrderByDescending(b => b.Date).ToList();
    }

    /// <summary>Restaure une sauvegarde. Le fichier actuel est d'abord mis de côté (jamais supprimé).</summary>
    public void RestoreBackup(PlaylistBackup backup)
    {
        var data = File.ReadAllBytes(backup.Path);
        PlaylistFile restored = Decode(data) switch
        {
            Decoded.Current c => c.File,
            Decoded.Legacy l => new PlaylistFile { Playlists = l.Playlists },
            _ => throw new InvalidDataException("sauvegarde trop récente"),
        };
        CopyToBackups(IsReadOnly ? "illisible" : "avant-restauration");
        playlists = restored.Playlists;
        downtify = restored.Downtify ?? new();
        LoadProblem = null;
        DidChange();
    }
}
