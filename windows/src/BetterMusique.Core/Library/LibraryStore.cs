using BetterMusique.Core.Model;
using BetterMusique.Core.Util;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterMusique.Core.Library;

/// <summary>État du dossier musique.</summary>
public enum FolderStatus
{
    Unknown,
    Available,
    /// <summary>Dossier renommé, supprimé, ou disque débranché.</summary>
    Missing,
    /// <summary>Le dossier existe mais Windows refuse l'accès.</summary>
    Denied,
}

/// <summary>
/// Bibliothèque : cache disque, scan incrémental et mise à jour en temps réel.
/// Toutes les propriétés sont modifiées sur le fil de l'interface.
/// </summary>
public sealed partial class LibraryStore : ObservableObject
{
    sealed class LibraryCache
    {
        public int Version { get; set; }
        public string RootPath { get; set; } = "";
        public List<Track> Tracks { get; set; } = new();
        public List<string> Unseen { get; set; } = new();
    }

    public IReadOnlyDictionary<string, Track> TracksByPath => tracksByPath;
    Dictionary<string, Track> tracksByPath = new();

    [ObservableProperty] private IReadOnlyList<Track> allTracks = Array.Empty<Track>();
    [ObservableProperty] private IReadOnlyList<Album> albums = Array.Empty<Album>();
    [ObservableProperty] private IReadOnlyList<Artist> artists = Array.Empty<Artist>();
    public IReadOnlyDictionary<string, Album> AlbumsById { get; private set; } = new Dictionary<string, Album>();
    public IReadOnlyDictionary<string, Artist> ArtistsById { get; private set; } = new Dictionary<string, Artist>();
    /// <summary>titre en minuscules → morceaux (pour relier un fichier introuvable).</summary>
    public IReadOnlyDictionary<string, List<Track>> TracksByTitle { get; private set; } = new Dictionary<string, List<Track>>();
    public IReadOnlySet<string> Unseen => unseen;
    HashSet<string> unseen = new();
    [ObservableProperty] private bool isScanning;
    [ObservableProperty] private int scanTotal;
    [ObservableProperty] private int scanDone;
    [ObservableProperty] private bool hasLoaded;
    [ObservableProperty] private string? root;
    [ObservableProperty] private FolderStatus status = FolderStatus.Unknown;
    /// <summary>Incrémenté à chaque reconstruction des index (clé des caches de l'interface).</summary>
    [ObservableProperty] private int revision;
    /// <summary>Incrémenté quand l'ensemble des morceaux « nouveaux » change.</summary>
    [ObservableProperty] private int unseenRevision;

    public event Action<IReadOnlyList<string>>? TracksRemoved;
    /// <summary>Chemins complets touchés (pour .lrc, pochettes, clips, .m3u).</summary>
    public event Action<IReadOnlyList<string>>? FolderEvent;
    public event Action? Loaded;
    public event Action? Rebuilt;
    public event Action<FolderStatus>? StatusChanged;

    FolderWatcher? watcher;
    readonly Dictionary<string, long> pendingSizes = new();
    Task? reconciling;
    bool reconcileAgain;
    CancellationTokenSource? scheduled, saveTask, recoveryTask;
    bool isFirstEverScan;
    int generation;
    bool loadedNotified;
    DateTime lastRebuild = DateTime.MinValue;
    bool rebuildDirty;
    readonly string cacheUrl;

    const int CacheVersion = 3;
    static readonly TimeSpan RebuildInterval = TimeSpan.FromSeconds(0.5);
    static readonly HashSet<string> IgnoredEventExtensions = new(StringComparer.OrdinalIgnoreCase)
        { "lrc", "jpg", "jpeg", "png", "webp", "json", "m3u", "m3u8", "txt", "mp4", "mov", "m4v", "tmp", "part", "ini", "db" };

    /// <summary>Âge minimal (s) et délai de stabilité : un fichier en cours d'écriture n'est pas lu.</summary>
    public static double StableAge { get; set; } = 2;

    public LibraryStore(string? cacheUrl = null)
    {
        this.cacheUrl = cacheUrl ?? AppPaths.LibraryCache;
    }

    // MARK: Ouverture

    public async Task OpenAsync(string newRoot)
    {
        StopWatcher();
        recoveryTask?.Cancel();
        generation++;
        var gen = generation;
        Root = newRoot;
        tracksByPath = new();
        unseen = new();
        pendingSizes.Clear();
        loadedNotified = false;
        HasLoaded = false;
        SetStatus(FolderStatus.Unknown);
        Rebuild();

        var rootPath = Path.GetFullPath(newRoot);
        var cachePath = cacheUrl;
        var cache = await Task.Run(() => Json.TryRead<LibraryCache>(cachePath));
        if (gen != generation) return;

        if (cache != null && string.Equals(cache.RootPath, rootPath, StringComparison.OrdinalIgnoreCase) && cache.Version == CacheVersion)
        {
            tracksByPath = cache.Tracks.GroupBy(t => t.Path).ToDictionary(g => g.Key, g => g.First());
            unseen = cache.Unseen.Where(tracksByPath.ContainsKey).ToHashSet();
            isFirstEverScan = false;
            Rebuild();
            NotifyLoaded(); // lancement instantané depuis le cache
        }
        else
        {
            isFirstEverScan = true;
        }

        await ReconcileAsync();
        if (gen != generation) return;
        if (Status == FolderStatus.Available) StartWatcher(newRoot);
        NotifyLoaded();
    }

    void NotifyLoaded()
    {
        if (loadedNotified || Root == null) return;
        if (tracksByPath.Count == 0 && IsScanning) return;
        loadedNotified = true;
        HasLoaded = true;
        Loaded?.Invoke();
    }

    void SetStatus(FolderStatus s)
    {
        if (Status == s) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    // MARK: Surveillance

    void StartWatcher(string url)
    {
        StopWatcher();
        var gen = generation;
        FolderWatcher? w = null;
        w = new FolderWatcher(url, events => Ui.Post(() => { if (watcher == w && gen == generation) HandleEvents(events); }));
        watcher = w;
        // L'ouverture de la surveillance peut attendre (disque lent) : hors du fil de l'interface.
        _ = Task.Run(() =>
        {
            var ok = w.Start();
            Ui.Post(() =>
            {
                if (watcher != w) return;
                if (ok) ScheduleReconcile(0.1); // rattrape ce qui est arrivé entre le scan et la surveillance
                else watcher = null;
            });
        });
    }

    void StopWatcher()
    {
        watcher?.Dispose();
        watcher = null;
    }

    public void HandleEvents(IReadOnlyList<FolderEvent> events)
    {
        if (Root is not { } root) return;
        if (events.Any(e => e.RootChanged))
        {
            if (LibraryScanner.Check(root) is { } problem)
            {
                BecameUnavailable(problem is ScanResult.Denied ? FolderStatus.Denied : FolderStatus.Missing);
                return;
            }
            StartWatcher(root);
            ScheduleReconcile(0.3);
            return;
        }
        if (events.Any(e => e.MustRescan))
        {
            ScheduleReconcile(0.5);
            return;
        }
        var paths = events.Select(e => e.Path).ToList();
        FolderEvent?.Invoke(paths);
        var relevant = paths.Any(p =>
        {
            var name = Path.GetFileName(p);
            if (name.StartsWith('.') || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return false;
            var ext = Path.GetExtension(p).TrimStart('.');
            return !IgnoredEventExtensions.Contains(ext);
        });
        if (relevant) ScheduleReconcile(0.5);
    }

    void BecameUnavailable(FolderStatus s)
    {
        StopWatcher();
        scheduled?.Cancel();
        SetStatus(s);
        HasLoaded = true;
        StartRecoveryPolling();
    }

    /// <summary>Tant que le dossier est absent, on vérifie toutes les 3 s s'il est revenu.</summary>
    void StartRecoveryPolling()
    {
        recoveryTask?.Cancel();
        var cts = recoveryTask = new CancellationTokenSource();
        var gen = generation;
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try { await Task.Delay(3000, cts.Token); } catch { return; }
                var root = Root;
                if (root == null || gen != generation) return;
                if (LibraryScanner.Check(root) == null)
                {
                    Ui.Post(() => { if (gen == generation && !cts.IsCancellationRequested) _ = RetryAsync(); });
                    return;
                }
            }
        });
    }

    /// <summary>Bouton « Réessayer » (et retour automatique du dossier).</summary>
    public async Task RetryAsync()
    {
        if (Root is not { } root) return;
        recoveryTask?.Cancel();
        recoveryTask = null;
        await ReconcileAsync();
        if (Status == FolderStatus.Available && watcher == null) StartWatcher(root);
    }

    public void ScheduleReconcile(double seconds)
    {
        scheduled?.Cancel();
        scheduled = Ui.After(TimeSpan.FromSeconds(seconds), () => _ = ReconcileAsync());
    }

    public void Rescan() => _ = RetryAsync();

    // MARK: Réconciliation

    /// <summary>
    /// Relit le dossier. Si une lecture est déjà en cours, on la relancera à la fin (avec le dossier
    /// d'alors, même s'il a changé entre-temps) et l'appelant attend la fin de l'ensemble.
    /// </summary>
    public Task ReconcileAsync()
    {
        if (Root == null) return Task.CompletedTask;
        if (reconciling != null) { reconcileAgain = true; return reconciling; }
        var task = ReconcileLoop();
        if (!task.IsCompleted) reconciling = task;
        return task;
    }

    async Task ReconcileLoop()
    {
        try
        {
            do
            {
                reconcileAgain = false;
                if (Root is not { } root) break;
                await ReconcilePass(root, generation);
            } while (reconcileAgain);
        }
        finally { reconciling = null; }
    }

    async Task ReconcilePass(string root, int gen)
    {
        var result = await Task.Run(() => LibraryScanner.Enumerate(root));
        if (gen != generation) return;

        Dictionary<string, FileStamp> stamps;
        bool complete;
        switch (result)
        {
            case ScanResult.Missing: BecameUnavailable(FolderStatus.Missing); return;
            case ScanResult.Denied: BecameUnavailable(FolderStatus.Denied); return;
            case ScanResult.Success s: stamps = s.Stamps; complete = s.Complete; break;
            default: return;
        }
        if (Status != FolderStatus.Available)
        {
            SetStatus(FolderStatus.Available);
            recoveryTask?.Cancel();
        }

        // Si l'énumération est incomplète (sous-dossier illisible), on ne retire rien.
        var removed = complete ? tracksByPath.Keys.Where(k => !stamps.ContainsKey(k)).ToList() : new List<string>();
        var toRead = new List<FileStamp>();
        var waiting = false;
        var now = DateTime.UtcNow;

        foreach (var (path, stamp) in stamps)
        {
            if (tracksByPath.TryGetValue(path, out var t) && t.FileSize == stamp.Size
                && Math.Abs((t.Modified - stamp.Modified).TotalSeconds) < 0.5) continue;
            // Le fichier est-il fini d'écrire ? (taille stable depuis ≥ 2 s, et plus ouvert en écriture)
            var age = (now - stamp.Modified).TotalSeconds;
            bool stable;
            if (age < StableAge) stable = false;
            else if (isFirstEverScan || age >= StableAge * 3) stable = true;
            else stable = pendingSizes.TryGetValue(path, out var size) && size == stamp.Size;
            if (stable && age < 30 && LibraryScanner.IsLocked(PathUtil.ToFull(root, path))) stable = false;
            if (!stable)
            {
                pendingSizes[path] = stamp.Size;
                waiting = true;
                continue;
            }
            pendingSizes.Remove(path);
            toRead.Add(stamp);
        }

        var changed = false;
        if (removed.Count > 0)
        {
            foreach (var p in removed)
            {
                tracksByPath.Remove(p);
                unseen.Remove(p);
                pendingSizes.Remove(p);
            }
            changed = true;
            rebuildDirty = true;
        }

        if (toRead.Count > 0)
        {
            IsScanning = true;
            ScanTotal = toRead.Count;
            ScanDone = 0;
            var firstEver = isFirstEverScan;
            var sorted = toRead.OrderBy(s => s.Path, StringComparer.Ordinal).ToList();
            for (var start = 0; start < sorted.Count; start += 48)
            {
                var batch = sorted.Skip(start).Take(48).ToList();
                var dates = new Dictionary<string, DateTime>();
                foreach (var s in batch)
                    dates[s.Path] = tracksByPath.TryGetValue(s.Path, out var old) ? old.DateAdded
                        : firstEver ? (s.Created < s.Modified ? s.Created : s.Modified) : DateTime.UtcNow;
                var results = await Task.Run(() => ReadBatch(batch, root, dates));
                if (gen != generation) { IsScanning = false; return; }
                foreach (var t in results)
                {
                    var isNew = !tracksByPath.ContainsKey(t.Path);
                    tracksByPath[t.Path] = t;
                    if (isNew && !firstEver) unseen.Add(t.Path);
                }
                ScanDone += batch.Count;
                rebuildDirty = true;
                // Pendant un long scan : au plus 2 reconstructions par seconde.
                if (DateTime.UtcNow - lastRebuild >= RebuildInterval)
                {
                    Rebuild();
                    NotifyLoaded();
                }
            }
            IsScanning = false;
            changed = true;
        }

        if (rebuildDirty) Rebuild();
        if (isFirstEverScan) { isFirstEverScan = false; changed = true; }
        if (changed) ScheduleSave();
        if (removed.Count > 0) TracksRemoved?.Invoke(removed);
        NotifyLoaded();
        if (waiting) ScheduleReconcile(StableAge);
    }

    static List<Track> ReadBatch(List<FileStamp> stamps, string root, Dictionary<string, DateTime> dates)
    {
        var output = new Track[stamps.Count];
        Parallel.For(0, stamps.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, i =>
        {
            var s = stamps[i];
            output[i] = MetadataReader.Read(s, root, dates.TryGetValue(s.Path, out var d) ? d : DateTime.UtcNow);
        });
        return output.ToList();
    }

    // MARK: « Nouveau »

    public void MarkSeen(IEnumerable<string> paths)
    {
        var changed = false;
        foreach (var p in paths) changed |= unseen.Remove(p);
        if (changed) { UnseenRevision++; ScheduleSave(); }
    }

    public void MarkAllSeen()
    {
        if (unseen.Count == 0) return;
        unseen = new();
        UnseenRevision++;
        ScheduleSave();
    }

    // MARK: Index dérivés

    void Rebuild()
    {
        rebuildDirty = false;
        lastRebuild = DateTime.UtcNow;
        var tracks = tracksByPath.Values.ToList();
        tracks.Sort(LibraryOrder);

        var groups = new Dictionary<string, List<Track>>();
        var byTitle = new Dictionary<string, List<Track>>();
        foreach (var t in tracks)
        {
            if (!groups.TryGetValue(t.AlbumKey, out var g)) groups[t.AlbumKey] = g = new();
            g.Add(t);
            var key = t.Title.ToLowerInvariant();
            if (!byTitle.TryGetValue(key, out var b)) byTitle[key] = b = new();
            b.Add(t);
        }
        TracksByTitle = byTitle;
        var builtAlbums = groups.Select(kv =>
        {
            var sorted = kv.Value.ToList();
            sorted.Sort(AlbumOrder);
            return new Album(kv.Key, sorted[0].Album, sorted[0].AlbumArtist,
                kv.Value.Select(t => t.Year).Where(y => y != null).Max(), sorted, kv.Value.Max(t => t.DateAdded));
        }).ToList();
        builtAlbums.Sort((a, b) => Text.Compare(a.Title, b.Title));
        AlbumsById = builtAlbums.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());

        var byArtist = new Dictionary<string, List<Album>>();
        foreach (var a in builtAlbums)
        {
            var k = a.Artist.ToLowerInvariant();
            if (!byArtist.TryGetValue(k, out var l)) byArtist[k] = l = new();
            l.Add(a);
        }
        var builtArtists = byArtist.Select(kv =>
        {
            var sortedAlbums = kv.Value.OrderByDescending(a => a.Year ?? 0).ThenByDescending(a => a.Title, Text.Natural).ToList();
            return new Artist(kv.Key, kv.Value[0].Artist, sortedAlbums, sortedAlbums.SelectMany(a => a.Tracks).ToList());
        }).ToList();
        builtArtists.Sort((a, b) => Text.Compare(a.Name, b.Name));
        ArtistsById = builtArtists.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());

        AllTracks = tracks;
        Albums = builtAlbums;
        Artists = builtArtists;
        Revision++;
        Rebuilt?.Invoke();
    }

    public static int AlbumOrder(Track a, Track b)
    {
        var da = a.DiscNumber ?? 1; var db = b.DiscNumber ?? 1;
        if (da != db) return da.CompareTo(db);
        var ta = a.TrackNumber ?? 999; var tb = b.TrackNumber ?? 999;
        if (ta != tb) return ta.CompareTo(tb);
        return Text.Compare(a.Title, b.Title);
    }

    public static int LibraryOrder(Track a, Track b)
    {
        var c = Text.Compare(a.AlbumArtist, b.AlbumArtist);
        if (c != 0) return c;
        c = Text.Compare(a.Album, b.Album);
        if (c != 0) return c;
        c = AlbumOrder(a, b);
        if (c != 0) return c;
        return string.CompareOrdinal(a.Path, b.Path);
    }

    // MARK: Cache

    void ScheduleSave()
    {
        saveTask?.Cancel();
        saveTask = Ui.After(TimeSpan.FromSeconds(1), SaveNow);
    }

    public void SaveNow()
    {
        if (Root is not { } root) return;
        var cache = new LibraryCache
        {
            Version = CacheVersion,
            RootPath = Path.GetFullPath(root),
            Tracks = tracksByPath.Values.ToList(),
            Unseen = unseen.ToList(),
        };
        var path = cacheUrl;
        var seq = JsonWriter.NextSequence();
        _ = Task.Run(() => JsonWriter.Shared.WriteAsync(Json.Serialize(cache, false), path, seq));
    }

    /// <summary>Arrêt propre (changement de dossier, tests).</summary>
    public void Close()
    {
        generation++;
        StopWatcher();
        recoveryTask?.Cancel();
        scheduled?.Cancel();
    }
}
