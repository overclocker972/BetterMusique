using BetterMusique.Core.Library;
using BetterMusique.Core.Model;
using BetterMusique.Core.Online;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Playlists;
using BetterMusique.Core.Util;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterMusique.Core.Services;

/// <summary>Pochette du morceau en cours, préparée par l'interface (décodage d'image).</summary>
public sealed record NowPlayingArt(byte[]? Data, List<RGBColor> Palette);

/// <summary>Services propres à la plateforme, fournis par l'app Windows (ou des faux dans les tests).</summary>
public interface IPlatform
{
    /// <summary>Ouvre l'Explorateur sur ces fichiers.</summary>
    void Reveal(IReadOnlyList<string> fullPaths);
    /// <summary>Lit la pochette d'un morceau et en extrait les couleurs (hors du fil de l'interface).</summary>
    Task<NowPlayingArt> LoadArtworkAsync(Track track, string root);
    /// <summary>La pochette d'un dossier a changé : vider les caches d'images.</summary>
    void ArtworkChanged();
}

sealed class NullPlatform : IPlatform
{
    public void Reveal(IReadOnlyList<string> fullPaths) { }
    public Task<NowPlayingArt> LoadArtworkAsync(Track track, string root) =>
        Task.FromResult(new NowPlayingArt(null, ColorExtractor.Fallback.ToList()));
    public void ArtworkChanged() { }
}

/// <summary>Point central de l'app : relie bibliothèque, playlists, lecteur et état d'interface.</summary>
public sealed partial class AppModel : ObservableObject
{
    sealed record UndoEntry(string Label, Action Action);
    sealed record RecentEntry(RecentItem Item, DateTime Date);

    public LibraryStore Library { get; }
    public PlaylistStore Playlists { get; }
    public DowntifyImporter Downtify { get; } = new();
    public PlayerService Player { get; }
    public FolderAccess Access { get; }
    public AppSettings Settings { get; }
    public LoudnessStore Loudness { get; }
    public ScreenSaverBridge Saver { get; }
    public OnlineMusicStore Online { get; }
    public IPlatform Platform { get; set; } = new NullPlatform();

    [ObservableProperty] private Route route = Route.Home;
    [ObservableProperty] private IReadOnlyList<NavItem> navPath = Array.Empty<NavItem>();
    [ObservableProperty] private IReadOnlySet<string> selection = new HashSet<string>();
    /// <summary>Ordre d'affichage de la liste visible (pour ordonner une sélection multiple).</summary>
    public IReadOnlyList<string> VisibleOrder { get; set; } = Array.Empty<string>();
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private SearchResults? search;
    [ObservableProperty] private LibraryTab libraryTab = LibraryTab.Songs;
    [ObservableProperty] private bool showFullPlayer;
    [ObservableProperty] private Toast? toast;
    [ObservableProperty] private bool showPlaylistPicker;
    public IReadOnlyList<string> PickerTargets { get; private set; } = Array.Empty<string>();
    [ObservableProperty] private IReadOnlyList<string>? newPlaylistTargets;
    [ObservableProperty] private Playlist? renamingPlaylist;
    [ObservableProperty] private Playlist? deletingPlaylist;
    [ObservableProperty] private Lyrics? lyrics;
    [ObservableProperty] private IReadOnlyList<RGBColor> palette = ColorExtractor.Fallback;
    [ObservableProperty] private int artworkRevision;
    /// <summary>Clip vidéo à côté du morceau en cours (Downtify : « &lt;fichier&gt;-video.mp4 »).</summary>
    [ObservableProperty] private string? currentClip;
    /// <summary>Grande pochette du morceau en cours (octets de l'image).</summary>
    [ObservableProperty] private byte[]? nowPlayingArtwork;
    public string? NowPlayingArtworkPath { get; private set; }
    [ObservableProperty] private bool showQuickEqualizer;
    [ObservableProperty] private bool isWindowVisible = true;
    [ObservableProperty] private IReadOnlyList<RecentItem> recents = Array.Empty<RecentItem>();
    [ObservableProperty] private bool showBackups;
    /// <summary>Ctrl+F : incrémenté pour donner le focus au champ de recherche.</summary>
    [ObservableProperty] private int searchFocusRequest;

    /// <summary>Ouvre la fenêtre Réglages (fourni par l'interface), éventuellement sur un onglet.</summary>
    public Action<string?>? OpenSettingsAction { get; set; }
    public void OpenSettings(string? tab = null) => OpenSettingsAction?.Invoke(tab);

    readonly List<UndoEntry> undoStack = new();
    CancellationTokenSource? toastTask, searchTask, syncTask;
    Action? toastAction;
    bool bootstrapped;
    int searchRevision;
    List<RecentEntry> recentEntries = new();
    (int, int, List<Track>)? generalMemo;
    (int, int, int, int)? unseenMemo;
    readonly Dictionary<string, (int[] Key, DisplayList List)> displayMemo = new();
    readonly string recentsUrl;
    int extrasGeneration;

    public bool CanUndo => undoStack.Count > 0;

    public AppModel(IAudioEngine? engine = null, ILoudnessAnalyzer? analyzer = null)
    {
        Library = new LibraryStore();
        Playlists = new PlaylistStore();
        Player = new PlayerService(engine ?? new SilentEngine());
        Access = new FolderAccess();
        Settings = new AppSettings();
        Loudness = new LoudnessStore(analyzer);
        Saver = new ScreenSaverBridge();
        Online = new OnlineMusicStore();
        recentsUrl = AppPaths.Recents;
    }

    partial void OnRouteChanged(Route oldValue, Route newValue)
    {
        if (oldValue == newValue) return;
        Selection = new HashSet<string>();
        NavPath = Array.Empty<NavItem>();
        if (SearchText.Length > 0) SearchText = "";
    }

    partial void OnSearchTextChanged(string value) => ScheduleSearch();

    partial void OnShowFullPlayerChanged(bool value)
    {
        UpdateMetering();
        if (!value) ShowQuickEqualizer = false;
    }

    partial void OnIsWindowVisibleChanged(bool value) => UpdateMetering();

    public void FocusSearch()
    {
        if (ShowFullPlayer) ToggleFullPlayer();
        SearchFocusRequest++;
    }

    public void Navigate(Route r) => Route = r;

    public void Push(NavItem item) => NavPath = NavPath.Append(item).ToList();

    public void PopNav()
    {
        if (NavPath.Count > 0) NavPath = NavPath.Take(NavPath.Count - 1).ToList();
    }

    // MARK: Collections dérivées (mémorisées)

    public int DataToken => unchecked(Library.Revision * 1_000_003 + Playlists.Revision);

    /// <summary>« Général » : tout ce qui n'est dans aucune playlist BetterMusique.</summary>
    public IReadOnlyList<Track> GeneralTracks
    {
        get
        {
            if (generalMemo is { } m && m.Item1 == Library.Revision && m.Item2 == Playlists.Revision) return m.Item3;
            var membership = Playlists.Membership;
            var tracks = Library.AllTracks.Where(t => !membership.ContainsKey(t.Path)).ToList();
            generalMemo = (Library.Revision, Playlists.Revision, tracks);
            return tracks;
        }
    }

    public int GeneralUnseenCount
    {
        get
        {
            var unseen = Library.Unseen;
            var key = (Library.Revision, Playlists.Revision, unseen.Count, Library.UnseenRevision);
            if (unseenMemo is { } m && m.Item1 == key.Item1 && m.Item2 == key.Item2 && m.Item3 == key.Item3 && m.Item4 == key.Item4)
                return cachedUnseen;
            var membership = Playlists.Membership;
            cachedUnseen = unseen.Count(p => !membership.ContainsKey(p) && Library.TracksByPath.ContainsKey(p));
            unseenMemo = key;
            return cachedUnseen;
        }
    }
    int cachedUnseen;

    /// <summary>Liste triée mémorisée : le tri n'est refait que si les données ou le tri changent.</summary>
    public DisplayList GetDisplayList(string id, IReadOnlyList<Track> tracks, TrackSort? sort, int extraToken = 0)
    {
        int[] key = [DataToken, extraToken, sort?.GetHashCode() ?? 0, tracks.Count, Library.UnseenRevision];
        if (displayMemo.TryGetValue(id, out var memo) && memo.Key.SequenceEqual(key)) return memo.List;
        var sorted = sort is { } s ? s.Apply(tracks) : tracks.ToList();
        var index = new Dictionary<string, int>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++) index.TryAdd(sorted[i].Path, i);
        var list = new DisplayList(sorted, index, HashCode.Combine(id, key[0], key[1], key[2], key[3], key[4]));
        if (displayMemo.Count > 40) displayMemo.Clear();
        displayMemo[id] = (key, list);
        return list;
    }

    // MARK: Morceaux introuvables

    public bool IsMissing(string path) => !Library.TracksByPath.ContainsKey(path);

    /// <summary>Morceaux d'une playlist, y compris ceux dont le fichier est introuvable (affichés grisés).</summary>
    public List<Track> TracksFor(Playlist playlist) =>
        playlist.TrackPaths.Select(p => Library.TracksByPath.TryGetValue(p, out var t) ? t
            : Placeholder(p, playlist.Snapshots.TryGetValue(p, out var s) ? s : null)).ToList();

    public List<Track> PlayableTracks(Playlist playlist) =>
        playlist.TrackPaths.Select(p => Library.TracksByPath.TryGetValue(p, out var t) ? t : null).OfType<Track>().ToList();

    public List<Track> Playable(IEnumerable<Track> tracks) => tracks.Where(t => Library.TracksByPath.ContainsKey(t.Path)).ToList();

    public static Track Placeholder(string path, TrackSnapshot? snapshot) => new(
        path, snapshot?.Title ?? PathUtil.FileNameWithoutExtension(path), snapshot?.Artist ?? "", snapshot?.Album ?? "",
        snapshot?.Artist ?? "", null, null, null, null, snapshot?.Duration ?? 0, false, 0, DateTime.MinValue, DateTime.MinValue);

    /// <summary>Un fichier introuvable a-t-il réapparu ailleurs (même titre, artiste, durée) ?</summary>
    public Track? RelinkCandidate(string path, Guid playlistId)
    {
        if (!IsMissing(path) || Playlists.Get(playlistId) is not { } playlist
            || !playlist.Snapshots.TryGetValue(path, out var snap)) return null;
        if (!Library.TracksByTitle.TryGetValue(snap.Title.ToLowerInvariant(), out var candidates)) return null;
        var matches = candidates.Where(t => t.Path != path && Text.EqualsLoose(t.Artist, snap.Artist)
            && (snap.Duration <= 0 || Math.Abs(t.Duration - snap.Duration) <= 2)
            && !playlist.TrackPaths.Contains(t.Path)).ToList();
        return matches.FirstOrDefault(t => !Playlists.Membership.ContainsKey(t.Path)) ?? matches.FirstOrDefault();
    }

    public void Relink(string old, Track @new)
    {
        if (!EnsureWritable()) return;
        var before = Playlists.Relink(old, @new.Path);
        if (before.Count == 0) return;
        Library.MarkSeen([@new.Path]);
        var message = $"Relié à « {@new.Title} »";
        PushUndo(message, () => Playlists.RestoreOrders(before));
        ShowToast(message, ToastIcon.Link, undoable: true);
    }

    // MARK: Recherche (différée de 150 ms, calculée hors du fil de l'interface)

    void ScheduleSearch()
    {
        searchTask?.Cancel();
        var query = SearchText.Trim();
        if (query.Length == 0) { Search = null; return; }
        searchRevision++;
        var rev = searchRevision;
        var tracks = Library.AllTracks;
        var albums = Library.Albums;
        var artists = Library.Artists;
        var lists = Playlists.Playlists.ToList();
        var cts = searchTask = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(150, cts.Token); } catch { return; }
            var results = SearchResults.Compute(query, tracks, albums, artists, lists, rev);
            Ui.Post(() => { if (!cts.IsCancellationRequested && rev == searchRevision) Search = results; });
        });
    }

    // MARK: Démarrage

    public void Bootstrap()
    {
        if (bootstrapped) return;
        bootstrapped = true;
        LoadRecents();
        ApplySettings(Settings.Data, null);
        Settings.Changed += (old, @new) => ApplySettings(@new, old);
        Player.NowPlayingChanged += () => PublishNowPlaying();
        Player.CurrentChanged += () => _ = RefreshNowPlayingExtras();
        Playlists.SnapshotProvider = p => Library.TracksByPath.TryGetValue(p, out var t) ? TrackSnapshot.From(t) : null;
        Library.TracksRemoved += HandleRemoved;
        Library.FolderEvent += HandleFolderEvent;
        Library.Loaded += () =>
        {
            Player.Restore(Library.TracksByPath, Settings.Data.RestoreQueueOnLaunch);
            ScheduleSync();
        };
        Library.Rebuilt += () =>
        {
            ScheduleSync();
            OnPropertyChanged(nameof(GeneralTracks));
            OnPropertyChanged(nameof(GeneralUnseenCount));
            if (SearchText.Length > 0) ScheduleSearch();
        };
        Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryStore.UnseenRevision)) OnPropertyChanged(nameof(GeneralUnseenCount));
        };
        Playlists.Changed += () =>
        {
            OnPropertyChanged(nameof(GeneralTracks));
            OnPropertyChanged(nameof(GeneralUnseenCount));
            if (SearchText.Length > 0) ScheduleSearch();
        };
        Player.TrackStarted += t => Library.MarkSeen([t.Path]);
        Player.PlaybackError += PlaybackFailed;
        Player.OutputUnavailable += () => ShowToast(
            "Sortie audio indisponible : réessayez (ou vérifiez le son dans les Paramètres Windows)",
            ToastIcon.SpeakerOff, null, isError: true);
        SetUpOnline();
        if (Access.Restore() is { } root && Directory.Exists(root)) OpenLibrary(root);
        else if (Access.Restore() is { } missing) OpenLibrary(missing); // affichera « Dossier introuvable »
    }

    public bool HasFolder => Library.Root != null;

    public void ChooseFolder(string path)
    {
        Access.Save(path);
        OpenLibrary(path);
    }

    /// <summary>Bouton « Réessayer » de l'écran « Dossier introuvable ».</summary>
    public void RetryFolder()
    {
        if (Access.Restore() is { } p && !string.Equals(Path.GetFullPath(p), Library.Root is { } r ? Path.GetFullPath(r) : null, StringComparison.OrdinalIgnoreCase))
            OpenLibrary(p);
        else
            _ = Library.RetryAsync();
    }

    void OpenLibrary(string root)
    {
        Player.SetRoot(root);
        Selection = new HashSet<string>();
        NavPath = Array.Empty<NavItem>();
        ArtworkSource.ClearFolderCache();
        Platform.ArtworkChanged();
        ArtworkRevision++;
        Downtify.Reset();
        Downtify.ScheduleScan(root, 0, ScheduleSync);
        OnPropertyChanged(nameof(HasFolder));
        _ = Library.OpenAsync(root);
    }

    void HandleRemoved(IReadOnlyList<string> removed)
    {
        // Les playlists ne sont JAMAIS modifiées ici : un fichier disparu y reste, grisé « Introuvable ».
        var set = removed.ToHashSet();
        if (Selection.Overlaps(set)) Selection = Selection.Except(set).ToHashSet();
        Player.RemoveTracks(set);
    }

    void HandleFolderEvent(IReadOnlyList<string> paths)
    {
        if (Library.Root is not { } root) return;
        var lower = paths.Select(p => p.ToLowerInvariant()).ToList();
        if (lower.Any(p => p.EndsWith(".m3u") || p.EndsWith(".m3u8") || p.Replace('\\', '/').Contains("/playlists")))
            Downtify.ScheduleScan(root, then: ScheduleSync);
        if (lower.Any(p => p.EndsWith(".jpg") || p.EndsWith(".jpeg") || p.EndsWith(".png") || p.EndsWith(".webp")))
        {
            ArtworkSource.ClearFolderCache();
            Platform.ArtworkChanged();
            ArtworkRevision++;
        }
        if (Player.Current is { } current)
        {
            if (TouchesLyrics(current, root, paths)) _ = RefreshNowPlayingExtras();
            if (TouchesClip(current, root, paths)) RefreshClip();
        }
    }

    /// <summary>Un événement du dossier concerne-t-il le .lrc du morceau en cours ?</summary>
    public static bool TouchesLyrics(Track track, string root, IEnumerable<string> eventPaths)
    {
        var lrc = PathUtil.Comparable(Path.ChangeExtension(track.FullPath(root), ".lrc"));
        return eventPaths.Any(p => PathUtil.Comparable(p) == lrc);
    }

    /// <summary>… ou un clip vidéo à côté de lui ?</summary>
    public static bool TouchesClip(Track track, string root, IEnumerable<string> eventPaths)
    {
        var candidates = ClipFinder.Candidates(track.FullPath(root)).Select(PathUtil.Comparable).ToHashSet();
        return eventPaths.Any(p => candidates.Contains(PathUtil.Comparable(p)));
    }

    public void RescheduleSync() => ScheduleSync();

    /// <summary>Import Downtify + mise à jour des infos mémorisées, une fois la bibliothèque stable.</summary>
    void ScheduleSync()
    {
        syncTask?.Cancel();
        syncTask = Ui.After(TimeSpan.FromMilliseconds(600), RunSync);
    }

    /// <summary>Exécute tout de suite la synchronisation (tests).</summary>
    public void RunSync()
    {
        if (!Library.HasLoaded || Library.Status != FolderStatus.Available || Library.IsScanning) return;
        Playlists.RefreshSnapshots(Library.TracksByPath);
        if (!Downtify.HasScanned || !Settings.Data.ImportDowntifyPlaylists) return;
        var lookup = Library.TracksByPath;
        Announce(Downtify.Sync(Playlists, lookup.ContainsKey));
    }

    void Announce(List<DowntifyImporter.Event> events)
    {
        if (events.Count == 0) return;
        var imported = events.OfType<DowntifyImporter.Event.Imported>().Select(e => e.Name).ToList();
        var appended = events.OfType<DowntifyImporter.Event.Appended>().ToList();
        if (imported.Count > 0)
        {
            var names = string.Join(", ", imported.Select(n => $"« {n} »"));
            ShowToast(imported.Count == 1 ? $"Playlist Downtify importée : {names}" : $"Playlists Downtify importées : {names}", ToastIcon.Download);
        }
        else if (appended.Count > 0)
            ShowToast($"{Format.Count(appended[0].Count, "nouveau titre", "nouveaux titres")} dans « {appended[0].Name} »", ToastIcon.Download);
    }

    public void RefreshClip()
    {
        if (Player.Current is not { } track || Library.Root is not { } root) { CurrentClip = null; return; }
        var clip = ClipFinder.Clip(track.FullPath(root));
        if (clip != CurrentClip) CurrentClip = clip;
    }

    /// <summary>Paroles + couleurs de la pochette du morceau en cours.</summary>
    public async Task RefreshNowPlayingExtras()
    {
        var gen = ++extrasGeneration;
        if (Player.Current is not { } track || Library.Root is not { } root)
        {
            Lyrics = null;
            NowPlayingArtwork = null;
            NowPlayingArtworkPath = null;
            CurrentClip = null;
            PublishNowPlaying(true);
            return;
        }
        Lyrics = null;
        RefreshClip();
        var lyricsTask = Task.Run(() => LyricsLoader.Load(track, root));
        NowPlayingArt art;
        try { art = await Platform.LoadArtworkAsync(track, root); }
        catch { art = new NowPlayingArt(null, ColorExtractor.Fallback.ToList()); }
        var loaded = await lyricsTask;
        if (gen != extrasGeneration || Player.Current?.Path != track.Path) return;
        Palette = art.Palette;
        NowPlayingArtworkPath = art.Data == null ? null : track.Path;
        NowPlayingArtwork = art.Data;
        Lyrics = loaded;
        PublishNowPlaying(true);
    }

    // MARK: Lecture

    public void Play(IReadOnlyList<Track> tracks, int startAt = 0, RecentItem? source = null)
    {
        var ok = Playable(tracks);
        if (ok.Count == 0) return;
        var start = 0;
        if (startAt >= 0 && startAt < tracks.Count)
        {
            var i = ok.FindIndex(t => t.Path == tracks[startAt].Path);
            if (i >= 0) start = i;
        }
        Player.Play(ok, start);
        if (source != null) NoteRecent(source);
    }

    public void PlayShuffled(IReadOnlyList<Track> tracks, RecentItem? source = null)
    {
        var ok = Playable(tracks);
        if (ok.Count == 0) return;
        Player.PlayShuffled(ok);
        if (source != null) NoteRecent(source);
    }

    /// <summary>Double-clic : un morceau → lit la liste à partir de lui ; plusieurs → lit la sélection.</summary>
    public void PlaySelection(IReadOnlySet<string> ids, IReadOnlyList<Track> display, RecentItem? source = null)
    {
        if (ids.Count == 0) return;
        if (ids.Count == 1)
        {
            var i = display.ToList().FindIndex(t => ids.Contains(t.Path));
            if (i < 0 || IsMissing(display[i].Path)) return;
            Play(display, i, source);
        }
        else Play(display.Where(t => ids.Contains(t.Path)).ToList(), 0, source);
    }

    public List<Track> OrderedTracks(IEnumerable<string> ids)
    {
        var set = ids.ToHashSet();
        var result = new List<Track>();
        var seen = new HashSet<string>();
        foreach (var p in VisibleOrder)
            if (set.Contains(p) && Library.TracksByPath.TryGetValue(p, out var t) && seen.Add(p)) result.Add(t);
        foreach (var t in Library.AllTracks)
            if (set.Contains(t.Path) && seen.Add(t.Path)) result.Add(t);
        return result;
    }

    public void ShowInExplorer(IEnumerable<string> paths)
    {
        if (Library.Root is not { } root) return;
        var full = paths.Where(Library.TracksByPath.ContainsKey).Select(p => PathUtil.ToFull(root, p)).ToList();
        if (full.Count > 0) Platform.Reveal(full);
    }

    public void ToggleFullPlayer()
    {
        if (Player.Current == null && !ShowFullPlayer) return;
        ShowFullPlayer = !ShowFullPlayer;
    }

    void PlaybackFailed(Track track)
    {
        if (Library.Root is not { } root) return;
        var full = track.FullPath(root);
        ShowToast($"Lecture impossible : {track.Title}", ToastIcon.Warning, "Afficher dans l'Explorateur", true,
            () => Platform.Reveal([full]));
    }

    // MARK: Écoutés récemment

    void NoteRecent(RecentItem item)
    {
        recentEntries.RemoveAll(e => e.Item == item);
        recentEntries.Insert(0, new RecentEntry(item, DateTime.UtcNow));
        if (recentEntries.Count > 16) recentEntries.RemoveRange(16, recentEntries.Count - 16);
        Recents = recentEntries.Select(e => e.Item).ToList();
        var data = Json.Serialize(recentEntries);
        var seq = JsonWriter.NextSequence();
        var url = recentsUrl;
        _ = Task.Run(() => JsonWriter.Shared.WriteAsync(data, url, seq));
    }

    void LoadRecents()
    {
        if (Json.TryRead<List<RecentEntry>>(recentsUrl) is not { } entries) return;
        recentEntries = entries.Where(e => e.Item != null).ToList();
        Recents = recentEntries.Select(e => e.Item).ToList();
    }

    // MARK: Playlists

    /// <summary>En lecture seule (fichier illisible), toute modification est refusée avec un message.</summary>
    bool EnsureWritable()
    {
        if (!Playlists.IsReadOnly) return true;
        ShowToast("Playlists en lecture seule : restaurez une sauvegarde d'abord", ToastIcon.Lock, null, true);
        return false;
    }

    void Deselect(IEnumerable<string> paths)
    {
        var set = paths.ToHashSet();
        if (Selection.Overlaps(set)) Selection = Selection.Except(set).ToHashSet();
    }

    public void Add(IReadOnlyList<string> paths, Guid id)
    {
        if (!EnsureWritable() || Playlists.Get(id) is not { } playlist || paths.Count == 0) return;
        var added = Playlists.Add(paths, id);
        Deselect(added);
        if (added.Count == 0)
        {
            ShowToast($"Déjà dans « {playlist.Name} »", ToastIcon.Info);
            return;
        }
        Library.MarkSeen(added);
        var message = added.Count == 1 ? $"Ajouté à « {playlist.Name} »" : $"{added.Count} morceaux ajoutés à « {playlist.Name} »";
        PushUndo(message, () => Playlists.Remove(added.ToHashSet(), id));
        ShowToast(message, ToastIcon.Check, undoable: true);
    }

    public Playlist? CreatePlaylist(string name, IReadOnlyList<string> paths)
    {
        if (!EnsureWritable()) return null;
        var created = Playlists.Create(name, paths);
        if (created == null) return null;
        Deselect(paths);
        Library.MarkSeen(paths);
        var message = paths.Count == 0 ? $"Playlist « {created.Name} » créée" : $"Ajouté à la nouvelle playlist « {created.Name} »";
        PushUndo(message, () =>
        {
            Playlists.Delete(created.Id);
            if (Route == Route.Playlist(created.Id)) Route = Route.Home;
        });
        ShowToast(message, ToastIcon.List, undoable: true);
        if (paths.Count == 0) Route = Route.Playlist(created.Id);
        return created;
    }

    public void RequestNewPlaylist(IReadOnlyList<string> paths)
    {
        if (!EnsureWritable()) return;
        NewPlaylistTargets = paths;
    }

    public void OpenPlaylistPicker()
    {
        var targets = OrderedTracks(Selection).Select(t => t.Path).ToList();
        if (targets.Count == 0 && Player.Current is { } c) targets = [c.Path];
        if (targets.Count == 0 || !EnsureWritable()) return;
        PickerTargets = targets;
        ShowPlaylistPicker = true;
    }

    public void RemoveFromPlaylist(IReadOnlyList<string> paths, Guid id)
    {
        if (!EnsureWritable() || Playlists.Get(id) is not { } playlist || paths.Count == 0) return;
        var removed = Playlists.Remove(paths.ToHashSet(), id);
        Deselect(paths);
        if (removed.Count == 0) return;
        var message = removed.Count == 1 ? $"Retiré de « {playlist.Name} »" : $"{removed.Count} morceaux retirés de « {playlist.Name} »";
        PushUndo(message, () => Playlists.Reinsert(removed, id));
        ShowToast(message, ToastIcon.Minus, undoable: true);
    }

    public void MovePlaylistTracks(Guid id, IReadOnlyCollection<int> from, int to)
    {
        if (!EnsureWritable() || Playlists.Get(id)?.TrackPaths.ToList() is not { } before) return;
        Playlists.Move(id, from, to);
        PushUndo("Réorganisation", () => Playlists.SetOrder(before, id));
    }

    public void RenamePlaylist(Guid id, string name)
    {
        if (!EnsureWritable() || Playlists.Get(id)?.Name is not { } old) return;
        Playlists.Rename(id, name);
        PushUndo("Renommer", () => Playlists.Rename(id, old));
    }

    public void DeletePlaylist(Guid id)
    {
        if (!EnsureWritable() || Playlists.Delete(id) is not { } d) return;
        if (Route == Route.Playlist(id)) Route = Route.Home;
        PushUndo("Suppression", () => Playlists.Restore(d.Playlist, d.Index));
        ShowToast($"Playlist « {d.Playlist.Name} » supprimée", ToastIcon.Trash, undoable: true);
    }

    public void RestoreBackup(PlaylistBackup backup)
    {
        try
        {
            Playlists.RestoreBackup(backup);
            undoStack.Clear();
            OnPropertyChanged(nameof(CanUndo));
            ShowToast($"Sauvegarde du {Format.DateTimeShort(backup.Date.ToUniversalTime())} restaurée", ToastIcon.Clock);
            ScheduleSync();
        }
        catch
        {
            ShowToast("Cette sauvegarde est illisible", ToastIcon.Warning, null, true);
        }
    }

    // MARK: Annuler & notifications

    void PushUndo(string label, Action action)
    {
        undoStack.Add(new UndoEntry(label, action));
        if (undoStack.Count > 50) undoStack.RemoveAt(0);
        OnPropertyChanged(nameof(CanUndo));
    }

    public void Undo()
    {
        if (undoStack.Count == 0) return;
        var entry = undoStack[^1];
        undoStack.RemoveAt(undoStack.Count - 1);
        OnPropertyChanged(nameof(CanUndo));
        entry.Action();
        var label = entry.Label.Length > 0 ? char.ToLowerInvariant(entry.Label[0]) + entry.Label[1..] : "";
        ShowToast("Annulé : " + label, ToastIcon.Undo);
    }

    public void ShowToast(string message, string icon, bool undoable = false) =>
        ShowToast(message, icon, undoable ? "Annuler" : null, false, Undo);

    public void ShowToast(string message, string icon, string? actionLabel, bool isError = false, Action? action = null)
    {
        toastAction = actionLabel == null ? null : action;
        Toast = new Toast(Guid.NewGuid(), message, icon, actionLabel, isError);
        toastTask?.Cancel();
        toastTask = Ui.After(TimeSpan.FromSeconds(actionLabel != null ? 5 : 2.8), () => Toast = null);
    }

    public void PerformToastAction()
    {
        var action = toastAction;
        toastAction = null;
        Toast = null;
        action?.Invoke();
    }

    public void DismissToast()
    {
        toastTask?.Cancel();
        Toast = null;
    }

    // MARK: Réglages

    /// <summary>Applique les réglages tout de suite (aucun redémarrage).</summary>
    void ApplySettings(SettingsData @new, SettingsData? old)
    {
        if (old == null || old.EqEnabled != @new.EqEnabled || !old.EqBands.SequenceEqual(@new.EqBands) || old.EqPreamp != @new.EqPreamp
            || old.CrossfadeSeconds != @new.CrossfadeSeconds || old.CrossfadeSkipsSameAlbum != @new.CrossfadeSkipsSameAlbum
            || old.NormalizeVolume != @new.NormalizeVolume)
        {
            Player.Loudness = @new.NormalizeVolume ? Loudness : null;
            Player.ApplyAudio(@new);
        }
        if (old != null && !old.ImportDowntifyPlaylists && @new.ImportDowntifyPlaylists && Library.Root is { } root)
            Downtify.ScheduleScan(root, 0, ScheduleSync);
        if (!@new.OnlineSearchEnabled && Route == Route.Online) Route = Route.Home;
        if (old?.ScreenSaverMode != @new.ScreenSaverMode || old?.ShareWithScreenSaver != @new.ShareWithScreenSaver)
            PublishNowPlaying(true);
        UpdateMetering();
    }

    /// <summary>Fond effectif du lecteur plein écran (clip absent → fond de secours).</summary>
    public PlayerBackdrop EffectiveBackdrop(bool hasClip)
    {
        var wanted = Settings.Data.PlayerBackdrop;
        return wanted == PlayerBackdrop.Clip && !hasClip ? Settings.Data.ClipFallback : wanted;
    }

    /// <summary>La mesure du niveau sonore ne tourne que si la pochette animée est visible.</summary>
    public void UpdateMetering()
    {
        var s = Settings.Data;
        var needed = ShowFullPlayer && IsWindowVisible
            && (s.PlayerBackdrop == PlayerBackdrop.Artwork
                || (s.PlayerBackdrop == PlayerBackdrop.Clip && s.ClipFallback == PlayerBackdrop.Artwork));
        Player.SetMetering(needed);
    }

    /// <summary>Envoie l'état « À l'écoute » à l'économiseur d'écran. <paramref name="quitting"/> : l'app se ferme.</summary>
    public void PublishNowPlaying(bool force = false, bool quitting = false)
    {
        var s = Settings.Data;
        if (!s.ShareWithScreenSaver) { Saver.Clear(); return; }
        var p = Player;
        var lines = (Lyrics?.Lines ?? []).Select(l => new SharedLyricLine(l.Time, l.Text)).ToList();
        Saver.Publish(p.Current, p.IsPlaying && !quitting, p.CurrentTime, p.Duration, s.ScreenSaverMode, lines,
            Lyrics?.IsSynced ?? false, Palette.ToList(), NowPlayingArtwork, NowPlayingArtworkPath, force, quitting);
    }

    /// <summary>Fermeture de l'app : tout est écrit tout de suite.</summary>
    public void Shutdown()
    {
        PublishNowPlaying(true, true);
        Player.SaveState(true);
        Settings.SaveBlocking();
        try { Playlists.FlushAsync().Wait(TimeSpan.FromSeconds(3)); } catch { }
        Library.SaveNow();
    }

    // MARK: Recherche en ligne

    void SetUpOnline()
    {
        Online.RootProvider = () => Library.Root;
        Online.SettingsProvider = () => Settings.Data;
        Online.Downloaded += item =>
        {
            if (item.State is not DownloadState.Done done) return;
            Library.ScheduleReconcile(LibraryStore.StableAge + 0.2);
            var title = item.Meta?.Title ?? item.Guess.Title;
            ShowToast($"« {title} » ajouté à ta bibliothèque", ToastIcon.Download, "Lire", false, () => PlayDownloaded(done.Path));
        };
        Online.DownloadFailed += item =>
            ShowToast($"Échec du téléchargement de « {item.Guess.Title} »", ToastIcon.Warning, null, true);
    }

    /// <summary>Barre de recherche : « Rechercher « … » en ligne ».</summary>
    public void SearchOnline(string text)
    {
        var q = text.Trim();
        if (q.Length == 0) return;
        ShowFullPlayer = false;
        Route = Route.Online;
        Online.Search(q);
    }

    /// <summary>Lit un morceau téléchargé (attend qu'il apparaisse dans la bibliothèque, 10 s au plus).</summary>
    public async void PlayDownloaded(string path)
    {
        for (var i = 0; i < 40; i++)
        {
            if (Library.TracksByPath.TryGetValue(path, out var track)) { Play([track]); return; }
            await Task.Delay(250);
        }
        ShowToast("Le morceau n'est pas encore dans la bibliothèque, réessayez dans un instant", ToastIcon.Hourglass);
    }

    /// <summary>Un résultat en ligne correspond-il à un morceau déjà présent ? (même titre, même artiste)</summary>
    public Track? LibraryMatch(TrackGuess guess)
    {
        if (!Library.TracksByTitle.TryGetValue(guess.Title.ToLowerInvariant(), out var candidates)) return null;
        var artist = OnlineText.Normalize(guess.Artist);
        return candidates.FirstOrDefault(t =>
        {
            var a = OnlineText.Normalize(t.Artist);
            return artist.Length == 0 || a.Length == 0 || a.Contains(artist) || artist.Contains(a);
        });
    }
}
