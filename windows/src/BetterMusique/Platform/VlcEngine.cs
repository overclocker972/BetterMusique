using System.Globalization;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Util;
using LibVLCSharp.Shared;

namespace BetterMusique.Platform;

/// <summary>LibVLC partagé (audio de l'app et clips vidéo du lecteur plein écran).</summary>
public static class VlcRuntime
{
    static LibVLC? instance;
    static bool failed;
    static readonly object gate = new();
    /// <summary>Raison du dernier échec de chargement (autotest, journal).</summary>
    public static string? LastError { get; private set; }

    public static LibVLC? TryGet()
    {
        lock (gate)
        {
            if (instance != null || failed) return instance;
            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    // Développement sur Mac uniquement : LibVLC de VLC.app.
                    const string macLib = "/Applications/VLC.app/Contents/MacOS/lib";
                    if (!Directory.Exists(macLib)) throw new DirectoryNotFoundException(macLib);
                    // Les modules de VLC.app ne sont pas à côté de libvlc : on les indique (environnement natif).
                    setenv("VLC_PLUGIN_PATH", "/Applications/VLC.app/Contents/MacOS/plugins", 1);
                    global::LibVLCSharp.Shared.Core.Initialize(macLib);
                }
                else global::LibVLCSharp.Shared.Core.Initialize();
                instance = new LibVLC("--quiet", "--no-video-title-show", "--no-osd", "--no-snapshot-preview", "--file-caching=300");
                instance.SetUserAgent("BetterMusique", "BetterMusique/1.3.0");
                instance.SetAppId("BetterMusique", "1.3.0", "");
            }
            catch (Exception e)
            {
                failed = true;
                LastError = e.GetType().Name + " : " + e.Message;
                Log.Write("LibVLC : " + e.Message);
            }
            return instance;
        }
    }

    [System.Runtime.InteropServices.DllImport("libc")]
    static extern int setenv(string name, string value, int overwrite);

    public static LibVLC Get() => TryGet() ?? throw new InvalidOperationException("LibVLC introuvable");
}

/// <summary>
/// Moteur audio LibVLC. Deux lecteurs alternent : le morceau suivant est lancé juste avant la fin du précédent
/// (enchaînement quasi sans blanc) ou en fondu enchaîné. Égaliseur 10 bandes, normalisation par gain, mesure du niveau.
/// </summary>
public sealed class VlcEngine : IAudioEngine
{
    sealed class Slot(MediaPlayer player)
    {
        public readonly MediaPlayer Player = player;
        public AudioRequest? Request;
        public double Fade = 1;
        public bool Started;
        public double PendingStart;
        public bool Ended;
        public Media? Media;
    }

    public event Action<AudioEvent>? Event;
    readonly LibVLC vlc;
    readonly Slot[] slots;
    int current;
    Slot? outgoing;
    DateTime fadeStart;
    double fadeDuration;
    AudioRequest? next;
    float volume = 0.8f;
    bool normalize;
    double crossfade;
    bool skipSameAlbum = true;
    Equalizer? equalizer;
    bool metering;
    readonly Timer timer;
    readonly object gate = new();
    const double GaplessLead = 0.12;

    public static VlcEngine Create() => new(VlcRuntime.Get());

    VlcEngine(LibVLC vlc)
    {
        this.vlc = vlc;
        slots = [MakeSlot(), MakeSlot()];
        timer = new Timer(_ => Tick(), null, 40, 40);
    }

    Slot MakeSlot()
    {
        var slot = new Slot(new MediaPlayer(vlc) { EnableHardwareDecoding = false });
        slot.Player.EndReached += (_, _) => ThreadPool.QueueUserWorkItem(_ => OnEnded(slot));
        slot.Player.EncounteredError += (_, _) => ThreadPool.QueueUserWorkItem(_ => OnError(slot));
        slot.Player.LengthChanged += (_, e) =>
        {
            var id = slot.Request?.Id;
            var len = e.Length / 1000.0;
            if (id is { } i && len > 0) ThreadPool.QueueUserWorkItem(_ => Event?.Invoke(new AudioEvent.DurationKnown(i, len)));
        };
        return slot;
    }

    Slot Cur => slots[current];
    Slot Other => slots[1 - current];

    void Raise(AudioEvent e) => ThreadPool.QueueUserWorkItem(_ => Event?.Invoke(e));

    // MARK: Commandes

    public void Start(AudioRequest request, double at, bool play)
    {
        lock (gate)
        {
            StopSlot(Other);
            if (outgoing != null) { StopSlot(outgoing); outgoing = null; }
            var slot = Cur;
            StopSlot(slot);
            slot.Request = request;
            slot.Fade = 1;
            slot.PendingStart = Math.Max(0, at);
            slot.Started = false;
            slot.Ended = false;
            if (play) Launch(slot);
            if (request.Duration > 0) Raise(new AudioEvent.DurationKnown(request.Id, request.Duration));
        }
    }

    void Launch(Slot slot)
    {
        if (slot.Request is not { } req) return;
        var media = new Media(vlc, req.Path, FromType.FromPath);
        media.AddOption(":no-video");
        if (slot.PendingStart > 0.05) media.AddOption(":start-time=" + slot.PendingStart.ToString("0.###", CultureInfo.InvariantCulture));
        slot.Media?.Dispose();
        slot.Media = media;
        slot.Player.Media = media;
        ApplyEqualizer(slot);
        ApplyVolume(slot);
        slot.Started = true;
        slot.Ended = false;
        if (!slot.Player.Play()) Raise(new AudioEvent.Failed(req.Id));
    }

    static void StopSlot(Slot slot)
    {
        if (slot.Started) slot.Player.Stop();
        slot.Started = false;
        slot.Ended = false;
        slot.Request = null;
        slot.Fade = 1;
    }

    public void SetNext(AudioRequest? request)
    {
        lock (gate) next = request;
    }

    public void Play()
    {
        lock (gate)
        {
            var c = Cur;
            if (c.Request == null) return;
            if (!c.Started || c.Ended) { if (c.Ended) c.PendingStart = 0; Launch(c); }
            else c.Player.SetPause(false);
        }
    }

    public void Pause()
    {
        lock (gate)
        {
            if (outgoing != null) { StopSlot(outgoing); outgoing = null; }
            var c = Cur;
            if (c.Started && c.Player.IsPlaying) c.Player.SetPause(true);
            if (c.Fade < 1) { c.Fade = 1; ApplyVolume(c); }
        }
    }

    public void Seek(double seconds)
    {
        lock (gate)
        {
            if (outgoing != null) { StopSlot(outgoing); outgoing = null; }
            var c = Cur;
            if (Other.Started && Other != c) StopSlot(Other);
            c.Fade = 1;
            ApplyVolume(c);
            if (c.Started && !c.Ended) c.Player.Time = (long)(Math.Max(0, seconds) * 1000);
            else { c.PendingStart = seconds; if (c.Ended) { c.Started = false; c.Ended = false; } }
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            foreach (var s in slots) StopSlot(s);
            outgoing = null;
            next = null;
        }
    }

    public void SetVolume(float v)
    {
        lock (gate)
        {
            volume = Math.Clamp(v, 0, 1);
            foreach (var s in slots) ApplyVolume(s);
        }
    }

    public void SetCrossfade(double seconds, bool skip)
    {
        lock (gate) { crossfade = Math.Max(0, seconds); skipSameAlbum = skip; }
    }

    public void SetNormalization(bool on)
    {
        lock (gate)
        {
            normalize = on;
            foreach (var s in slots) ApplyVolume(s);
        }
    }

    public void UpdateGain(ulong id, float db)
    {
        lock (gate)
        {
            foreach (var s in slots)
                if (s.Request is { } r && r.Id == id) { s.Request = r with { GainDb = db }; ApplyVolume(s); }
            if (next is { } n && n.Id == id) next = n with { GainDb = db };
        }
    }

    void ApplyVolume(Slot s)
    {
        var gain = normalize && s.Request is { } r ? Math.Pow(10, r.GainDb / 20.0) : 1;
        var v = (int)Math.Round(100 * volume * gain * Math.Clamp(s.Fade, 0, 1));
        var clamped = Math.Clamp(v, 0, 200);
        if (s.Player.Volume != clamped) s.Player.Volume = clamped;
    }

    // MARK: Égaliseur

    /// <summary>Fréquences des 10 bandes de LibVLC.</summary>
    static readonly double[] VlcFrequencies = [60, 170, 310, 600, 1000, 3000, 6000, 12000, 14000, 16000];

    /// <summary>Gains de nos 10 bandes (32 Hz…16 kHz) ramenés sur celles de LibVLC (interpolation logarithmique).</summary>
    public static double[] MapBands(double[] bands)
    {
        var src = EQPreset.Frequencies;
        var result = new double[VlcFrequencies.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var f = Math.Log10(VlcFrequencies[i]);
            if (f <= Math.Log10(src[0])) { result[i] = bands[0]; continue; }
            if (f >= Math.Log10(src[^1])) { result[i] = bands[^1]; continue; }
            var j = 0;
            while (j + 1 < src.Length && Math.Log10(src[j + 1]) < f) j++;
            var a = Math.Log10(src[j]);
            var b = Math.Log10(src[j + 1]);
            var t = (f - a) / (b - a);
            result[i] = bands[j] + (bands[j + 1] - bands[j]) * t;
        }
        return result;
    }

    /// <summary>Préampli effectif : on retire une partie de la plus forte bande positive (limiteur, pas de saturation).</summary>
    public static double Headroom(double[] bands, double preamp) => Math.Clamp(preamp - Math.Max(0, bands.Max()) * 0.75, -20, 20);

    public void SetEqualizer(bool enabled, double[] bands, double preamp)
    {
        lock (gate)
        {
            equalizer?.Dispose();
            equalizer = null;
            if (enabled && bands.Length == 10)
            {
                var eq = new Equalizer();
                var mapped = MapBands(bands);
                for (uint i = 0; i < eq.BandCount && i < mapped.Length; i++) eq.SetAmp((float)Math.Clamp(mapped[i], -20, 20), i);
                eq.SetPreamp((float)Headroom(bands, preamp));
                equalizer = eq;
            }
            foreach (var s in slots) ApplyEqualizer(s);
        }
    }

    void ApplyEqualizer(Slot s)
    {
        if (equalizer != null) s.Player.SetEqualizer(equalizer);
        else s.Player.UnsetEqualizer();
    }

    // MARK: Position, niveau

    public (ulong Id, double Seconds)? Position()
    {
        lock (gate)
        {
            var c = Cur;
            if (c.Request is not { } r) return null;
            if (!c.Started) return (r.Id, c.PendingStart);
            if (c.Ended) return (r.Id, r.Duration);
            var t = c.Player.Time;
            return (r.Id, t < 0 ? c.PendingStart : t / 1000.0);
        }
    }

    public void SetMetering(bool on) => metering = on;

    public double CurrentLevel() => metering ? OutputMeter.Peak() : 0;

    // MARK: Enchaînement

    void Tick()
    {
        AudioEvent? started = null;
        lock (gate)
        {
            // Fondu sortant
            if (outgoing != null)
            {
                var p = fadeDuration <= 0 ? 1 : (DateTime.UtcNow - fadeStart).TotalSeconds / fadeDuration;
                var c = Cur;
                if (p >= 1 || outgoing.Ended)
                {
                    StopSlot(outgoing);
                    outgoing = null;
                    c.Fade = 1;
                    ApplyVolume(c);
                }
                else
                {
                    // Puissance constante : cos/sin.
                    outgoing.Fade = Math.Cos(p * Math.PI / 2);
                    c.Fade = Math.Sin(p * Math.PI / 2);
                    ApplyVolume(outgoing);
                    ApplyVolume(c);
                }
            }
            var cur = Cur;
            if (next is not { } n || cur.Request is not { } r || !cur.Started || cur.Ended || !cur.Player.IsPlaying || outgoing != null) return;
            var len = cur.Player.Length > 0 ? cur.Player.Length / 1000.0 : r.Duration;
            if (len <= 0) return;
            var remaining = len - cur.Player.Time / 1000.0;
            var fade = crossfade > 0 && !(skipSameAlbum && n.AlbumKey == r.AlbumKey) ? Math.Min(crossfade, len / 2) : 0;
            if (fade > 0 && remaining <= fade)
            {
                started = Advance(n, fade);
            }
            else if (fade == 0 && remaining <= GaplessLead)
            {
                started = Advance(n, 0);
            }
        }
        if (started != null) Event?.Invoke(started);
    }

    /// <summary>Le morceau suivant devient le morceau en cours (l'ancien finit en fondu ou s'arrête à sa fin).</summary>
    AudioEvent Advance(AudioRequest n, double fade)
    {
        var old = Cur;
        current = 1 - current;
        var c = Cur;
        StopSlot(c);
        c.Request = n;
        c.PendingStart = 0;
        c.Fade = fade > 0 ? 0 : 1;
        next = null;
        Launch(c);
        outgoing = old;
        fadeStart = DateTime.UtcNow;
        fadeDuration = fade > 0 ? fade : 0.5;
        if (fade == 0) { old.Fade = 1; }
        return new AudioEvent.Started(n.Id);
    }

    void OnEnded(Slot slot)
    {
        AudioEvent? ev = null;
        lock (gate)
        {
            slot.Ended = true;
            if (slot == outgoing)
            {
                StopSlot(slot);
                outgoing = null;
                Cur.Fade = 1;
                ApplyVolume(Cur);
                return;
            }
            if (slot != Cur || slot.Request is not { } r) return;
            if (next is { } n) ev = Advance(n, 0);
            else ev = new AudioEvent.Finished(r.Id);
        }
        Event?.Invoke(ev);
    }

    void OnError(Slot slot)
    {
        ulong? id;
        lock (gate)
        {
            id = slot.Request?.Id;
            if (slot == outgoing) { outgoing = null; return; }
            slot.Started = false;
        }
        if (id is { } i) Event?.Invoke(new AudioEvent.Failed(i));
    }

    public void Dispose()
    {
        timer.Dispose();
        lock (gate)
        {
            foreach (var s in slots)
            {
                try { s.Player.Stop(); } catch { }
                s.Player.Dispose();
                s.Media?.Dispose();
            }
            equalizer?.Dispose();
        }
    }
}

/// <summary>Niveau de sortie de la carte son (Windows : compteur de crête du périphérique audio par défaut).</summary>
static class OutputMeter
{
#if WINDOWS
    static NAudio.CoreAudioApi.MMDevice? device;
    static DateTime lastLookup;
#endif

    public static double Peak()
    {
#if WINDOWS
        try
        {
            if (device == null || DateTime.UtcNow - lastLookup > TimeSpan.FromSeconds(10))
            {
                lastLookup = DateTime.UtcNow;
                using var e = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                device = e.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            }
            return device.AudioMeterInformation.MasterPeakValue;
        }
        catch { device = null; }
#endif
        return 0;
    }
}

/// <summary>Analyse du volume (normalisation) avec Windows Media Foundation : mp3, m4a/aac, wav, flac, wma.</summary>
public static class LoudnessAnalyzerFactory
{
    public static ILoudnessAnalyzer? Create()
    {
#if WINDOWS
        return new MediaFoundationAnalyzer();
#else
        return null;
#endif
    }

#if WINDOWS
    sealed class MediaFoundationAnalyzer : ILoudnessAnalyzer
    {
        public LoudnessMath.Measure? Analyze(string fullPath)
        {
            var ext = Path.GetExtension(fullPath).ToLowerInvariant();
            if (ext is ".ogg" or ".opus") return null;   // non pris en charge par Media Foundation
            using var reader = new NAudio.Wave.MediaFoundationReader(fullPath);
            var samples = NAudio.Wave.WaveExtensionMethods.ToSampleProvider(reader);
            var acc = new LoudnessMath.Accumulator(samples.WaveFormat.SampleRate, samples.WaveFormat.Channels);
            var buffer = new float[samples.WaveFormat.SampleRate * samples.WaveFormat.Channels];
            int n;
            while ((n = samples.Read(buffer, 0, buffer.Length)) > 0) acc.Add(buffer.AsSpan(0, n));
            return acc.Result();
        }
    }
#endif
}
