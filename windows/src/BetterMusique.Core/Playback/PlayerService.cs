using BetterMusique.Core.Model;
using BetterMusique.Core.Util;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterMusique.Core.Playback;

public enum RepeatMode { Off, All, One }

/// <summary>
/// Lecture : file d'attente, aléatoire, répétition, reprise au lancement, saut des fichiers illisibles.
/// Le son lui-même est confié à un <see cref="IAudioEngine"/> (LibVLC sous Windows).
/// </summary>
public sealed partial class PlayerService : ObservableObject, IDisposable
{
    sealed class PlaybackSnapshot
    {
        public List<string> Queue { get; set; } = new();
        public List<string> Original { get; set; } = new();
        public int? Index { get; set; }
        public double Position { get; set; }
        public bool Shuffle { get; set; }
        public RepeatMode RepeatMode { get; set; }
        public double Volume { get; set; } = 0.8;
    }

    [ObservableProperty] private IReadOnlyList<Track> queue = Array.Empty<Track>();
    [ObservableProperty] private int? index;
    [ObservableProperty] private bool isPlaying;
    [ObservableProperty] private double currentTime;
    [ObservableProperty] private double duration;
    [ObservableProperty] private bool shuffle;
    [ObservableProperty] private RepeatMode repeatMode = RepeatMode.Off;
    double volume = 0.8;

    public double Volume
    {
        get => volume;
        set
        {
            var v = Math.Clamp(value, 0, 1);
            if (SetProperty(ref volume, v))
            {
                Engine.SetVolume((float)v);
                ScheduleSave();
            }
        }
    }

    public Track? Current => Index is { } i && i >= 0 && i < Queue.Count ? Queue[i] : null;

    /// <summary>⏭ possible ? (faux sur le dernier morceau sans répétition)</summary>
    public bool CanGoNext => NextIndex(false) != null;

    public IReadOnlyList<Track> UpNext => Index is { } i && i + 1 < Queue.Count ? Queue.Skip(i + 1).ToList() : Array.Empty<Track>();

    public event Action<Track>? TrackStarted;
    /// <summary>Un fichier n'a pas pu être lu.</summary>
    public event Action<Track>? PlaybackError;
    /// <summary>La sortie audio n'a pas pu démarrer (la lecture est repassée en pause).</summary>
    public event Action? OutputUnavailable;
    /// <summary>Morceau, lecture/pause, position sautée, aléatoire ou répétition modifiés (panneau média, économiseur).</summary>
    public event Action? NowPlayingChanged;
    /// <summary>Le morceau en cours a changé.</summary>
    public event Action? CurrentChanged;

    /// <summary>Normalisation du volume (null = désactivée).</summary>
    public LoudnessStore? Loudness { get; set; }

    /// <summary>BM_MUTE=1 : aucun son (tests automatiques, captures).</summary>
    public static bool Muted => Environment.GetEnvironmentVariable("BM_MUTE") == "1";

    public IAudioEngine Engine { get; }
    string? root;
    List<Track> originalQueue = new();
    DateTime lastSave = DateTime.MinValue;
    CancellationTokenSource? saveTask;
    bool restored;
    int consecutiveFailures;
    readonly string stateUrl;
    ulong idCounter, currentId;
    (ulong Id, int Index, string Path)? pendingNext;
    /// <summary>Suivant remplacé par une modification de la file : le moteur a pu le démarrer juste avant
    /// de l'apprendre (fondu déjà commencé), et son « Started » arrive alors après coup.</summary>
    (ulong Id, string Path)? replacedNext;
    bool hasStream;
    Timer? ticker;
    bool tickQueued;

    public PlayerService(IAudioEngine engine, string? stateUrl = null)
    {
        this.stateUrl = stateUrl ?? AppPaths.PlaybackState;
        Engine = engine;
        Engine.SetVolume((float)volume);
        Engine.Event += e => Ui.Post(() => Handle(e));
    }

    public void Dispose()
    {
        ticker?.Dispose();
        Engine.Dispose();
    }

    public void SetRoot(string? url)
    {
        if (root != null && root != url) Stop();
        root = url;
    }

    // MARK: Réglages audio

    public void ApplyAudio(SettingsData s)
    {
        Engine.SetEqualizer(s.EqEnabled, s.EqBands, s.EqPreamp);
        Engine.SetCrossfade(s.CrossfadeSeconds, s.CrossfadeSkipsSameAlbum);
        Engine.SetNormalization(s.NormalizeVolume);
    }

    public double AudioLevel() => Math.Min(1, Engine.CurrentLevel() * 3.5);
    public void SetMetering(bool on) => Engine.SetMetering(on);

    // MARK: Commandes publiques

    public void Play(IReadOnlyList<Track> tracks, int startAt = 0)
    {
        if (tracks.Count == 0) return;
        var start = Math.Clamp(startAt, 0, tracks.Count - 1);
        originalQueue = tracks.ToList();
        if (Shuffle)
        {
            var rest = tracks.ToList();
            var first = rest[start];
            rest.RemoveAt(start);
            Shuffled(rest);
            Queue = new[] { first }.Concat(rest).ToList();
            StartPlayback(0, true);
        }
        else
        {
            Queue = tracks.ToList();
            StartPlayback(start, true);
        }
    }

    static readonly Random Rng = new();
    static void Shuffled<T>(List<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = Rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    public void PlayShuffled(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        Shuffle = true;
        Play(tracks, Rng.Next(tracks.Count));
    }

    public void PlayNext(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        if (Index is not { } i) { Play(tracks); return; }
        var q = Queue.ToList();
        q.InsertRange(i + 1, tracks);
        var curPath = q[i].Path;
        var pos = originalQueue.FindIndex(t => t.Path == curPath);
        if (pos >= 0) originalQueue.InsertRange(pos + 1, tracks);
        else originalQueue.AddRange(tracks);
        Queue = q;
        ScheduleNext();
        ScheduleSave();
    }

    public void AddToQueue(IReadOnlyList<Track> tracks)
    {
        if (tracks.Count == 0) return;
        if (Index == null) { Play(tracks); return; }
        Queue = Queue.Concat(tracks).ToList();
        originalQueue.AddRange(tracks);
        ScheduleNext();
        ScheduleSave();
    }

    public void TogglePlayPause()
    {
        if (IsPlaying) Pause(); else Resume();
    }

    public void Resume()
    {
        if (Index is not { } i) return;
        if (!hasStream)
        {
            StartPlayback(i, true, CurrentTime);
            return;
        }
        Engine.Play();
        IsPlaying = true;
        StartTicker();
        UpdateNowPlaying();
    }

    public void Pause()
    {
        if (Engine.Position() is { } pos && pos.Id == currentId) CurrentTime = pos.Seconds;
        Engine.Pause();
        IsPlaying = false;
        UpdateNowPlaying();
        SaveState();
    }

    public void Stop()
    {
        Engine.Stop();
        hasStream = false;
        pendingNext = null;
        replacedNext = null;
        Queue = Array.Empty<Track>();
        originalQueue = new();
        Index = null;
        IsPlaying = false;
        CurrentTime = 0;
        Duration = 0;
        StopTicker();
        CurrentChanged?.Invoke();
        UpdateNowPlaying();
    }

    /// <summary>Morceau suivant. Sur le dernier morceau (sans répétition), ne fait rien.</summary>
    public void Next()
    {
        if (NextIndex(false) is { } n) StartPlayback(n, true);
    }

    public void Previous()
    {
        if (Index is not { } i) return;
        if (CurrentTime > 3) { Seek(0); return; }
        if (i > 0) StartPlayback(i - 1, true);
        else if (RepeatMode == RepeatMode.All && Queue.Count > 0) StartPlayback(Queue.Count - 1, true);
        else Seek(0);
    }

    public void Seek(double seconds)
    {
        if (Current == null) return;
        var t = Math.Max(0, Math.Min(seconds, Duration > 0 ? Duration - 0.05 : seconds));
        CurrentTime = t;
        if (hasStream) Engine.Seek(t);
        UpdateNowPlaying();
    }

    public void SetShuffle(bool on)
    {
        if (on == Shuffle) return;
        Shuffle = on;
        if (Current is { } cur && Index is { } i)
        {
            if (on)
            {
                originalQueue = Queue.ToList();
                var rest = Queue.ToList();
                rest.RemoveAt(i);
                Shuffled(rest);
                Queue = new[] { cur }.Concat(rest).ToList();
                Index = 0;
            }
            else
            {
                var baseList = originalQueue.Count == 0 ? Queue.ToList() : originalQueue;
                Queue = baseList.ToList();
                var found = baseList.FindIndex(t => t.Path == cur.Path);
                Index = found < 0 ? 0 : found;
            }
            ScheduleNext();
        }
        ScheduleSave();
        UpdateNowPlaying();
    }

    public void SetRepeat(RepeatMode mode)
    {
        RepeatMode = mode;
        ScheduleNext();
        ScheduleSave();
        UpdateNowPlaying();
    }

    public void CycleRepeat() => SetRepeat(RepeatMode switch
    {
        RepeatMode.Off => RepeatMode.All,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off,
    });

    /// <summary>
    /// Des fichiers ont disparu du dossier. Si c'est le morceau en cours, on passe au suivant encore présent
    /// (au lieu de tout arrêter et de perdre la file d'attente).
    /// </summary>
    public void RemoveTracks(IReadOnlySet<string> paths)
    {
        if (!Queue.Any(t => paths.Contains(t.Path))) return;
        var curPath = Current?.Path;
        var currentRemoved = curPath != null && paths.Contains(curPath);
        var wasPlaying = IsPlaying;
        var oldIndex = Index ?? 0;
        var removedBefore = Queue.Take(oldIndex).Count(t => paths.Contains(t.Path));
        var q = Queue.Where(t => !paths.Contains(t.Path)).ToList();
        originalQueue.RemoveAll(t => paths.Contains(t.Path));
        if (q.Count == 0) { Stop(); return; }
        Queue = q;
        if (currentRemoved)
        {
            var i = Math.Min(oldIndex - removedBefore, q.Count - 1);
            StartPlayback(Math.Max(0, i), wasPlaying);
        }
        else
        {
            var found = q.FindIndex(t => t.Path == curPath);
            Index = found < 0 ? null : found;
            ScheduleNext();
        }
        ScheduleSave();
    }

    // MARK: Moteur

    ulong NewId() => ++idCounter;

    AudioRequest? Request(Track track, ulong id)
    {
        if (root == null) return null;
        float gain = 0;
        if (Loudness != null)
        {
            if (Loudness.Gain(track) is { } g) gain = g;
            else Loudness.Request(track, root, g => Engine.UpdateGain(id, g));
        }
        return new AudioRequest(id, track.FullPath(root), gain, track.AlbumKey, track.Duration);
    }

    void StartPlayback(int i, bool autoplay, double seekTo = 0)
    {
        if (i < 0 || i >= Queue.Count) return;
        var id = NewId();
        if (Request(Queue[i], id) is not { } req) return;
        currentId = id;
        Index = i;
        pendingNext = null;
        replacedNext = null;
        hasStream = true;
        CurrentTime = seekTo;
        Duration = Queue[i].Duration;
        Engine.Start(req, seekTo, autoplay);
        IsPlaying = autoplay;
        if (autoplay) StartTicker(); else StopTicker();
        ScheduleNext();
        TrackDidChange(autoplay);
    }

    /// <summary>Indique au moteur le morceau qui suit (préparé à l'avance → transition sans blanc).</summary>
    void ScheduleNext(int? skipping = null)
    {
        if (Index == null || NextIndex(true) is not { } n0)
        {
            Replace();
            pendingNext = null;
            Engine.SetNext(null);
            return;
        }
        var n = n0;
        if (skipping is { } failed && n == failed)
        {
            if (Following(n) is not { } after || (after == Index && RepeatMode != RepeatMode.One))
            {
                Replace(); pendingNext = null; Engine.SetNext(null); return;
            }
            n = after;
        }
        var path = Queue[n].Path;
        if (pendingNext is { } p && p.Index == n && p.Path == path) return;
        var id = NewId();
        if (Request(Queue[n], id) is not { } req) return;
        Replace();
        pendingNext = (id, n, path);
        Engine.SetNext(req);
    }

    void Replace()
    {
        if (pendingNext is { } old) replacedNext = (old.Id, old.Path);
    }

    /// <summary>Place dans la file du morceau que le moteur vient de démarrer, ou null s'il n'y est plus.</summary>
    int? StartedIndex(ulong id)
    {
        if (pendingNext is { } p && p.Id == id)
            return p.Index < Queue.Count && Queue[p.Index].Path == p.Path ? p.Index : null;
        if (replacedNext is not { } r || r.Id != id) return null;
        var from = Index is { } i ? i + 1 : 0;
        for (var k = 0; k < Queue.Count; k++)
        {
            var j = (from + k) % Queue.Count;
            if (Queue[j].Path == r.Path) return j;
        }
        return null;
    }

    int? Following(int i)
    {
        if (i + 1 < Queue.Count) return i + 1;
        return RepeatMode != RepeatMode.Off ? 0 : null;
    }

    int? NextIndex(bool auto)
    {
        if (Index is not { } i || Queue.Count == 0) return null;
        if (auto && RepeatMode == RepeatMode.One) return i;
        if (i + 1 < Queue.Count) return i + 1;
        if (RepeatMode != RepeatMode.Off) return 0;
        return null;
    }

    void Handle(AudioEvent e)
    {
        switch (e)
        {
            case AudioEvent.OutputUnavailable:
                if (Engine.Position() is { } pos && pos.Id == currentId) CurrentTime = pos.Seconds;
                IsPlaying = false;
                StopTicker();
                UpdateNowPlaying();
                OutputUnavailable?.Invoke();
                break;
            case AudioEvent.DurationKnown d:
                if (d.Id == currentId && d.Seconds > 0 && Math.Abs(d.Seconds - Duration) > 0.01) Duration = d.Seconds;
                break;
            case AudioEvent.Started s:
                if (StartedIndex(s.Id) is not { } si) return;
                currentId = s.Id;
                Index = si;
                pendingNext = null;
                replacedNext = null;
                CurrentTime = 0;
                Duration = Queue[si].Duration;
                consecutiveFailures = 0;
                ScheduleNext();
                TrackDidChange(true);
                break;
            case AudioEvent.Finished f:
                if (f.Id != currentId || Index is not { } idx) return;
                // Le moteur n'a pas pu enchaîner seul (suivant pas prêt à temps) : la file continue.
                if (NextIndex(true) is { } following) StartPlayback(following, true);
                // Fin de la file : on revient au début du dernier morceau, en pause.
                else StartPlayback(idx, false);
                break;
            case AudioEvent.Failed fl:
                if (fl.Id == currentId) CurrentFailed();
                else if (pendingNext is { } pn && pn.Id == fl.Id)
                {
                    if (pn.Index < Queue.Count) ReportFailure(Queue[pn.Index]);
                    pendingNext = null;
                    ScheduleNext(pn.Index);
                }
                break;
        }
    }

    void ReportFailure(Track track)
    {
        Log.Write("lecture impossible de " + track.Path);
        PlaybackError?.Invoke(track);
    }

    void CurrentFailed()
    {
        if (Current is not { } failed) return;
        hasStream = false;
        ReportFailure(failed);
        consecutiveFailures++;
        // On saute au suivant, mais jamais en boucle infinie si toute la file est illisible.
        if (consecutiveFailures < 5 && NextIndex(false) is { } n && n != Index)
            StartPlayback(n, true);
        else
        {
            IsPlaying = false;
            consecutiveFailures = 0;
            StopTicker();
            UpdateNowPlaying();
        }
    }

    void StartTicker()
    {
        if (ticker != null) return;
        ticker = new Timer(_ =>
        {
            if (tickQueued) return;
            tickQueued = true;
            Ui.Post(() => { tickQueued = false; Tick(); });
        }, null, 50, 50);
    }

    void StopTicker()
    {
        ticker?.Dispose();
        ticker = null;
    }

    void Tick()
    {
        if (!IsPlaying) { StopTicker(); return; }
        if (Engine.Position() is { } pos && pos.Id == currentId && double.IsFinite(pos.Seconds))
            CurrentTime = Duration > 0 ? Math.Min(pos.Seconds, Duration) : pos.Seconds;
        if (CurrentTime > 1) consecutiveFailures = 0;
        if (DateTime.UtcNow - lastSave > TimeSpan.FromSeconds(5)) SaveState();
    }

    void TrackDidChange(bool started)
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(CanGoNext));
        CurrentChanged?.Invoke();
        if (started && Current is { } t) TrackStarted?.Invoke(t);
        UpdateNowPlaying();
        SaveState();
    }

    void UpdateNowPlaying()
    {
        OnPropertyChanged(nameof(CanGoNext));
        NowPlayingChanged?.Invoke();
    }

    partial void OnQueueChanged(IReadOnlyList<Track> value) => OnPropertyChanged(nameof(CanGoNext));
    partial void OnRepeatModeChanged(RepeatMode value) => OnPropertyChanged(nameof(CanGoNext));

    // MARK: Persistance de l'état de lecture

    void ScheduleSave()
    {
        saveTask?.Cancel();
        saveTask = Ui.After(TimeSpan.FromMilliseconds(600), () => SaveState());
    }

    public void SaveState(bool synchronously = false)
    {
        if (!restored && Queue.Count == 0) return;
        lastSave = DateTime.UtcNow;
        var snapshot = new PlaybackSnapshot
        {
            Queue = Queue.Select(t => t.Path).ToList(),
            Original = originalQueue.Select(t => t.Path).ToList(),
            Index = Index,
            Position = CurrentTime,
            Shuffle = Shuffle,
            RepeatMode = RepeatMode,
            Volume = Volume,
        };
        var data = Json.Serialize(snapshot, false);
        var seq = JsonWriter.NextSequence();
        if (synchronously) JsonWriter.Shared.WriteBlocking(data, stateUrl, seq);
        else _ = Task.Run(() => JsonWriter.Shared.WriteAsync(data, stateUrl, seq));
    }

    /// <summary>Reprise au lancement. restoreQueue faux (réglage) : on ne garde que volume, aléatoire, répétition.</summary>
    public void Restore(IReadOnlyDictionary<string, Track> lookup, bool restoreQueue = true)
    {
        if (restored) return;
        restored = true;
        var s = Json.TryRead<PlaybackSnapshot>(stateUrl);
        if (s == null) { Log.Write("reprise : pas de lecture précédente"); return; }
        Volume = s.Volume;
        RepeatMode = s.RepeatMode;
        Shuffle = s.Shuffle;
        var q = s.Queue.Select(p => lookup.TryGetValue(p, out var t) ? t : null).OfType<Track>().ToList();
        if (!restoreQueue) return;
        originalQueue = s.Original.Select(p => lookup.TryGetValue(p, out var t) ? t : null).OfType<Track>().ToList();
        Log.Write($"reprise : {q.Count} morceau(x) retrouvé(s) sur {s.Queue.Count}");
        if (q.Count == 0) return;
        var start = 0;
        if (s.Index is { } i && i >= 0 && i < s.Queue.Count)
        {
            var path = s.Queue[i];
            var found = q.FindIndex(t => t.Path == path);
            start = found < 0 ? 0 : found;
        }
        Queue = q;
        StartPlayback(start, false, s.Position);
    }
}
