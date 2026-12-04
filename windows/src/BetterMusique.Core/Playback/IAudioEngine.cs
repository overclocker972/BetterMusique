namespace BetterMusique.Core.Playback;

/// <summary>Morceau demandé au moteur audio.</summary>
public sealed record AudioRequest(ulong Id, string Path, float GainDb, string AlbumKey, double Duration);

public abstract record AudioEvent
{
    /// <summary>Ce morceau devient le morceau en cours (transition automatique).</summary>
    public sealed record Started(ulong Id) : AudioEvent;
    /// <summary>Fin de la file après ce morceau.</summary>
    public sealed record Finished(ulong Id) : AudioEvent;
    /// <summary>Fichier illisible.</summary>
    public sealed record Failed(ulong Id) : AudioEvent;
    public sealed record DurationKnown(ulong Id, double Seconds) : AudioEvent;
    /// <summary>La sortie audio refuse de démarrer : la lecture est mise en pause.</summary>
    public sealed record OutputUnavailable : AudioEvent;
}

/// <summary>
/// Moteur audio (LibVLC sous Windows). Enchaîne seul le morceau suivant (sans blanc, ou en fondu enchaîné)
/// et le signale par <see cref="AudioEvent.Started"/>. Les événements peuvent arriver sur n'importe quel fil.
/// </summary>
public interface IAudioEngine : IDisposable
{
    event Action<AudioEvent>? Event;
    void Start(AudioRequest request, double at, bool play);
    void SetNext(AudioRequest? request);
    void Play();
    void Pause();
    void Seek(double seconds);
    void Stop();
    void SetVolume(float volume);
    void SetCrossfade(double seconds, bool skipSameAlbum);
    void SetNormalization(bool on);
    void UpdateGain(ulong id, float db);
    void SetEqualizer(bool enabled, double[] bands, double preamp);
    /// <summary>Position du morceau en cours (secondes).</summary>
    (ulong Id, double Seconds)? Position();
    /// <summary>Niveau sonore actuel (0…1), pour la « respiration » de la pochette animée.</summary>
    double CurrentLevel();
    void SetMetering(bool on);
}

/// <summary>Moteur muet (tests, BM_MUTE=1) : il avance le temps sans jouer de son.</summary>
public sealed class SilentEngine : IAudioEngine
{
    public event Action<AudioEvent>? Event;
    AudioRequest? current, next;
    double startPos;
    DateTime? startedAt;
    Timer? timer;
    readonly object gate = new();

    public void Start(AudioRequest request, double at, bool play)
    {
        lock (gate)
        {
            current = request;
            startPos = at;
            startedAt = play ? DateTime.UtcNow : null;
            EnsureTimer();
        }
        if (request.Duration > 0) Event?.Invoke(new AudioEvent.DurationKnown(request.Id, request.Duration));
    }

    void EnsureTimer() => timer ??= new Timer(_ => Tick(), null, 200, 200);

    void Tick()
    {
        AudioEvent? ev = null;
        lock (gate)
        {
            if (current == null || startedAt == null || current.Duration <= 0) return;
            if (Elapsed() < current.Duration) return;
            if (next != null)
            {
                current = next; next = null; startPos = 0; startedAt = DateTime.UtcNow;
                ev = new AudioEvent.Started(current.Id);
            }
            else
            {
                var id = current.Id;
                startedAt = null; startPos = current.Duration;
                ev = new AudioEvent.Finished(id);
            }
        }
        Event?.Invoke(ev);
    }

    double Elapsed() => startPos + (startedAt is { } s ? (DateTime.UtcNow - s).TotalSeconds : 0);

    public void SetNext(AudioRequest? request) { lock (gate) next = request; }
    public void Play() { lock (gate) { if (current != null && startedAt == null) startedAt = DateTime.UtcNow; } }
    public void Pause() { lock (gate) { startPos = Elapsed(); startedAt = null; } }
    public void Seek(double seconds) { lock (gate) { startPos = seconds; if (startedAt != null) startedAt = DateTime.UtcNow; } }
    public void Stop() { lock (gate) { current = null; next = null; startedAt = null; startPos = 0; } }
    public void SetVolume(float volume) { }
    public void SetCrossfade(double seconds, bool skipSameAlbum) { }
    public void SetNormalization(bool on) { }
    public void UpdateGain(ulong id, float db) { }
    public void SetEqualizer(bool enabled, double[] bands, double preamp) { }
    public (ulong Id, double Seconds)? Position() { lock (gate) return current == null ? null : (current.Id, Elapsed()); }
    public double CurrentLevel() => 0;
    public void SetMetering(bool on) { }
    public void Dispose() => timer?.Dispose();
}
