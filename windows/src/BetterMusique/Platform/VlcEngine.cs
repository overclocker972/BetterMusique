using System.Globalization;
using System.Runtime.CompilerServices;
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
                // « amem,none » : le son passe toujours par le mixeur de BetterMusique. LibVLC n'ouvre jamais la sortie
                // son de Windows (volume partagé entre lecteurs, plantages possibles sans carte son), clips compris.
                instance = new LibVLC("--quiet", "--no-video-title-show", "--no-osd", "--no-snapshot-preview", "--file-caching=300", "--aout=amem,none");
                var version = typeof(VlcRuntime).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.4.2";
                instance.SetUserAgent("BetterMusique", "BetterMusique/" + version);
                instance.SetAppId("BetterMusique", version, "");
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
/// Moteur audio LibVLC + mixeur maison. LibVLC ne fait que décoder (et l'égaliseur) : il remet le son à BetterMusique,
/// qui le mixe et l'envoie à la carte son. Les volumes ne passent donc plus par Windows, où LibVLC partage un seul
/// réglage entre tous ses lecteurs (ce qui cassait les fondus enchaînés : les deux morceaux se disputaient le volume).
/// Deux lecteurs alternent : le suivant est préparé un peu avant la fin, puis enchaîné à l'échantillon près
/// ou en fondu à puissance constante.
/// </summary>
public sealed class VlcEngine : IAudioEngine
{
    sealed class Slot
    {
        public readonly MediaPlayer Player;
        public AudioRequest? Request;
        public volatile PcmStream? Stream;
        public bool Started;
        public double PendingStart;
        public bool Ended;
        public Media? Media;
        // Délégués conservés : LibVLC les appelle depuis ses fils.
        public MediaPlayer.LibVLCAudioPlayCb? PlayCb;
        public MediaPlayer.LibVLCAudioPauseCb? PauseCb;
        public MediaPlayer.LibVLCAudioResumeCb? ResumeCb;
        public MediaPlayer.LibVLCAudioFlushCb? FlushCb;
        public MediaPlayer.LibVLCAudioDrainCb? DrainCb;
        public Slot(MediaPlayer player) => Player = player;
    }

    public event Action<AudioEvent>? Event;
    readonly LibVLC vlc;
    readonly Slot[] slots;
    readonly Mixer mixer = new();
    readonly AudioOutput output;
    int current;
    /// <summary>Morceau suivant déjà lancé (dans l'autre lecteur), et la durée du fondu prévu (0 = sans blanc).</summary>
    Slot? preload;
    double preloadFade;
    /// <summary>Morceau qui s'éteint pendant un fondu enchaîné.</summary>
    Slot? outgoing;
    AudioRequest? next;
    bool normalize;
    double crossfade;
    bool skipSameAlbum = true;
    Equalizer? equalizer;
    bool playing;
    DateTime idleSince = DateTime.UtcNow;
    readonly Timer timer;
    readonly object gate = new();
    /// <summary>Moteur fermé : plus aucun appel aux lecteurs LibVLC (libérés), quel que soit le fil.</summary>
    bool disposed;

    /// <summary>Avance avec laquelle le morceau suivant est lancé pour un enchaînement sans blanc.</summary>
    const double GaplessLead = 1.5;
    /// <summary>Avance supplémentaire avant un fondu (le temps que LibVLC ouvre le fichier).</summary>
    const double FadeLead = 0.8;
    /// <summary>En pause depuis ce temps : la carte son est libérée (le PC peut se mettre en veille).</summary>
    static readonly TimeSpan IdleRelease = TimeSpan.FromSeconds(8);

    public static VlcEngine Create() => new(VlcRuntime.Get());

    VlcEngine(LibVLC vlc)
    {
        this.vlc = vlc;
        output = new AudioOutput(mixer);
        slots = [MakeSlot(), MakeSlot()];
        mixer.Event += OnMixer;
        mixer.SetVolume(0.8f);
        timer = new Timer(_ => Safe(Tick), null, 30, 30);
    }

    /// <summary>Sortie utilisée (autotest).</summary>
    public string OutputKind => output.Kind;

    /// <summary>Copie de ce qui part vers la carte son (test d'écoute).</summary>
    public Mixer.TapHandler? Tap { set => mixer.Tap = value; }

    /// <summary>Retard actuel retiré de la position (secondes), mesuré si la carte son le permet.</summary>
    public double CurrentLatency => mixer.MeasuredLatency is { } m ? m() : mixer.OutputLatency;

    Slot MakeSlot()
    {
        var slot = new Slot(new MediaPlayer(vlc) { EnableHardwareDecoding = false });
        slot.PlayCb = (_, samples, count, _) =>
        {
            try
            {
                if (slot.Stream is not { } s || count == 0 || samples == IntPtr.Zero) return;
                // count = nombre d'images (échantillons par canal) ; S16N stéréo = 2 × 2 octets par image.
                var n = checked((int)count * PcmStream.Channels);
                unsafe { s.WriteS16(new ReadOnlySpan<short>((void*)samples, n)); }
            }
            catch (Exception e) { Log.Write("moteur audio (son reçu) : " + e.Message); }
        };
        slot.PauseCb = (_, _) => { };
        slot.ResumeCb = (_, _) => { };
        slot.FlushCb = (_, _) => slot.Stream?.Flush();
        slot.DrainCb = _ => slot.Stream?.MarkEnded();
        // S16N : format natif d'amem dans LibVLC 3 (vérifié : « FL32 » est ignoré et on recevrait quand même du 16 bits).
        slot.Player.SetAudioFormat("S16N", PcmStream.Rate, PcmStream.Channels);
        slot.Player.SetAudioCallbacks(slot.PlayCb, slot.PauseCb, slot.ResumeCb, slot.FlushCb, slot.DrainCb);
        slot.Player.EndReached += (_, _) => ThreadPool.QueueUserWorkItem(_ => Safe(() => OnEnded(slot)));
        slot.Player.EncounteredError += (_, _) => ThreadPool.QueueUserWorkItem(_ => Safe(() => OnError(slot)));
        slot.Player.LengthChanged += (_, e) =>
        {
            var id = slot.Request?.Id;
            var len = e.Length / 1000.0;
            if (id is { } i && len > 0) Raise(new AudioEvent.DurationKnown(i, len));
        };
        return slot;
    }

    Slot Cur => slots[current];
    Slot Other => slots[1 - current];

    void Raise(AudioEvent e) => ThreadPool.QueueUserWorkItem(_ => Safe(() => Event?.Invoke(e)));

    /// <summary>Travail de fond du moteur : une erreur est notée dans le journal, jamais un plantage de l'app.</summary>
    static void Safe(Action action)
    {
        try { action(); }
        catch (Exception e) { Log.Write("moteur audio : " + e); }
    }

    // MARK: Commandes

    public void Start(AudioRequest request, double at, bool play)
    {
        lock (gate)
        {
            if (disposed) return;
            mixer.SetCurrent(null);
            foreach (var s in slots) StopSlot(s);
            outgoing = null;
            preload = null;
            var slot = Cur;
            slot.Request = request;
            slot.PendingStart = Math.Max(0, at);
            if (play)
            {
                Launch(slot);
                mixer.SetCurrent(slot.Stream);
                SetPlaying(true);
            }
            else SetPlaying(false);
            if (request.Duration > 0) Raise(new AudioEvent.DurationKnown(request.Id, request.Duration));
        }
    }

    /// <summary>Ouvre le fichier du lecteur et commence à décoder (le son arrive dans un nouveau <see cref="PcmStream"/>).</summary>
    void Launch(Slot slot)
    {
        if (slot.Request is not { } req) return;
        var media = new Media(vlc, req.Path, FromType.FromPath);
        media.AddOption(":no-video");
        if (slot.PendingStart > 0.05) media.AddOption(":start-time=" + slot.PendingStart.ToString("0.###", CultureInfo.InvariantCulture));
        slot.Stream = new PcmStream(req.Id, slot.PendingStart > 0.05 ? slot.PendingStart : 0, GainFor(req));
        slot.Media?.Dispose();
        slot.Media = media;
        slot.Player.Media = media;
        ApplyEqualizer(slot);
        slot.Started = true;
        slot.Ended = false;
        if (!slot.Player.Play()) Raise(new AudioEvent.Failed(req.Id));
    }

    /// <summary>Arrête le décodage d'un lecteur. Les rappels audio ne prennent jamais <see cref="gate"/> : pas d'interblocage.</summary>
    static void StopSlot(Slot slot)
    {
        if (slot.Started) slot.Player.Stop();
        slot.Stream = null;
        slot.Started = false;
        slot.Ended = false;
        slot.Request = null;
    }

    void SetPlaying(bool on)
    {
        playing = on;
        if (on)
        {
            output.Start();
            mixer.Resume();
        }
        else
        {
            mixer.Pause();
            idleSince = DateTime.UtcNow;
        }
    }

    public void SetNext(AudioRequest? request)
    {
        lock (gate)
        {
            if (disposed) return;
            if (preload?.Request is { } p && request is { } r && p.Id == r.Id) return;
            CancelPreload();
            next = request;
        }
    }

    /// <summary>Le morceau suivant préparé n'est plus le bon (file modifiée) : on l'abandonne.</summary>
    void CancelPreload()
    {
        if (preload is not { } p) return;
        if (p.Stream is { } s) mixer.Unqueue(s);
        StopSlot(p);
        preload = null;
    }

    public void Play()
    {
        lock (gate)
        {
            if (disposed) return;
            var c = Cur;
            if (c.Request == null) return;
            var drained = c.Stream?.Drained ?? true;
            if (!c.Started || (c.Ended && drained))
            {
                if (c.Ended) c.PendingStart = 0;
                StopSlot(c, keepRequest: true);
                Launch(c);
                mixer.SetCurrent(c.Stream);
            }
            else
            {
                foreach (var s in ActiveSlots()) s.Player.SetPause(false);
            }
            SetPlaying(true);
        }
    }

    /// <summary>Comme <see cref="StopSlot(Slot)"/>, en gardant le morceau (pour le relancer).</summary>
    static void StopSlot(Slot slot, bool keepRequest)
    {
        var req = slot.Request;
        var pending = slot.PendingStart;
        StopSlot(slot);
        if (keepRequest) { slot.Request = req; slot.PendingStart = pending; }
    }

    IEnumerable<Slot> ActiveSlots()
    {
        if (Cur.Started && !Cur.Ended) yield return Cur;
        if (outgoing is { Started: true, Ended: false } o) yield return o;
        if (preload is { Started: true, Ended: false } p) yield return p;
    }

    public void Pause()
    {
        lock (gate)
        {
            if (disposed) return;
            SetPlaying(false);
            // Le décodeur s'arrête aussi : il garde sa place, la réserve déjà décodée reste dans le mixeur.
            foreach (var s in ActiveSlots()) s.Player.SetPause(true);
            if (!Cur.Started && Cur.Stream == null) return;
            if (Cur.Stream is { } st) Cur.PendingStart = st.Position;
        }
    }

    public void Seek(double seconds)
    {
        lock (gate)
        {
            if (disposed) return;
            var t = Math.Max(0, seconds);
            if (outgoing != null) { mixer.DropOutgoing(); StopSlot(outgoing); outgoing = null; }
            CancelPreload();
            var c = Cur;
            c.PendingStart = t;
            if (!c.Started) return;
            if (!c.Ended && c.Stream is { } s)
            {
                s.BeginSeek(t);
                c.Player.Time = (long)(t * 1000);
            }
            else
            {
                // Le décodeur avait fini le fichier : on le rouvre à la bonne position.
                StopSlot(c, keepRequest: true);
                c.PendingStart = t;
                if (playing)
                {
                    Launch(c);
                    mixer.SetCurrent(c.Stream);
                }
                else mixer.SetCurrent(null);
            }
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            if (disposed) return;
            mixer.SetCurrent(null);
            foreach (var s in slots) StopSlot(s);
            outgoing = null;
            preload = null;
            next = null;
            SetPlaying(false);
        }
    }

    public void SetVolume(float v) => mixer.SetVolume(Math.Clamp(v, 0, 1));

    public void SetCrossfade(double seconds, bool skip)
    {
        lock (gate)
        {
            if (disposed) return;
            var changed = Math.Abs(crossfade - seconds) > 0.01 || skipSameAlbum != skip;
            crossfade = Math.Clamp(seconds, 0, 12);
            skipSameAlbum = skip;
            // Le suivant avait été préparé avec l'ancien réglage : on le préparera à nouveau.
            if (changed && preload != null && !mixer.HasOutgoing) CancelPreload();
        }
    }

    public void SetNormalization(bool on)
    {
        lock (gate)
        {
            if (disposed) return;
            normalize = on;
            foreach (var s in slots)
                if (s.Stream is { } st && s.Request is { } r) st.GainTarget = GainFor(r);
        }
    }

    float GainFor(AudioRequest r) => normalize ? (float)Math.Pow(10, r.GainDb / 20.0) : 1f;

    public void UpdateGain(ulong id, float db)
    {
        lock (gate)
        {
            if (disposed) return;
            foreach (var s in slots)
                if (s.Request is { } r && r.Id == id)
                {
                    s.Request = r with { GainDb = db };
                    if (s.Stream is { } st) st.GainTarget = GainFor(s.Request);
                }
            if (next is { } n && n.Id == id) next = n with { GainDb = db };
        }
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

    /// <summary>
    /// Dans LibVLC, le son ressort au même niveau avec un préampli de +12 dB (ses préréglages l'utilisent tous) ;
    /// à 0 dB il est 12 dB plus faible (vérifié). Notre 0 dB (comme sur Mac) correspond donc à +12 dB chez LibVLC.
    /// </summary>
    public const double VlcUnityPreamp = 12;

    /// <summary>Préampli effectif : on retire une partie de la plus forte bande positive (limiteur, pas de saturation).</summary>
    public static double Headroom(double[] bands, double preamp) => Math.Clamp(preamp - Math.Max(0, bands.Max()) * 0.75, -20, 20);

    public void SetEqualizer(bool enabled, double[] bands, double preamp)
    {
        lock (gate)
        {
            if (disposed) return;
            equalizer?.Dispose();
            equalizer = null;
            if (enabled && bands.Length == 10)
            {
                var eq = new Equalizer();
                var mapped = MapBands(bands);
                for (uint i = 0; i < eq.BandCount && i < mapped.Length; i++) eq.SetAmp((float)Math.Clamp(mapped[i], -20, 20), i);
                eq.SetPreamp((float)Math.Clamp(Headroom(bands, preamp) + VlcUnityPreamp, -20, 20));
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

    /// <summary>Boîte (une seule référence) : lue sans verrou depuis l'interface, jamais à moitié écrite.</summary>
    volatile StrongBox<(ulong Id, double Seconds)?> lastPosition = new(null);

    public (ulong Id, double Seconds)? Position()
    {
        // Appelée par l'interface toutes les 50 ms : elle n'attend jamais un arrêt de lecteur (Player.Stop,
        // parfois long) fait sous le verrou, sinon la fenêtre se fige pendant les enchaînements.
        if (!Monitor.TryEnter(gate, 15)) return lastPosition.Value;
        try
        {
            (ulong Id, double Seconds)? pos;
            var c = Cur;
            if (disposed || c.Request is not { } r) pos = null;
            else if (c.Stream is not { } s) pos = (r.Id, c.PendingStart);
            else if (c.Ended && s.Drained) pos = (r.Id, Math.Max(s.Position, r.Duration));
            else pos = (r.Id, mixer.PositionOf(s));
            lastPosition = new(pos);
            return pos;
        }
        finally { Monitor.Exit(gate); }
    }

    public void SetMetering(bool on) { }

    /// <summary>Niveau du morceau en cours (calculé par le mixeur, indépendant du volume et des autres applications).</summary>
    public double CurrentLevel() => mixer.Level;

    // MARK: Enchaînement

    double LengthOf(Slot s)
    {
        var len = s.Player.Length;
        return len > 0 ? len / 1000.0 : s.Request?.Duration ?? 0;
    }

    /// <summary>Durée du fondu vers <paramref name="n"/> (0 = enchaînement sans blanc). Mêmes règles que sur Mac.</summary>
    double FadeFor(AudioRequest r, AudioRequest n, double len)
    {
        if (crossfade <= 0) return 0;
        if (skipSameAlbum && r.AlbumKey.Length > 0 && r.AlbumKey == n.AlbumKey) return 0;
        return len > crossfade * 2 + 1 ? crossfade : 0;
    }

    void Tick()
    {
        AudioEvent? started = null;
        lock (gate)
        {
            if (disposed) return;
            if (!playing)
            {
                if (output.IsRunning && DateTime.UtcNow - idleSince > IdleRelease) output.Stop();
                return;
            }
            var cur = Cur;
            if (cur.Request is not { } r || cur.Stream is not { } stream || !cur.Started) return;
            var len = LengthOf(cur);
            var remaining = len > 0 ? len - stream.Position : double.MaxValue;
            // Fichier entièrement décodé : il reste exactement le son en réserve, quelle que soit la durée annoncée
            // (souvent fausse, ou approximative après un saut) : sinon le fondu commence trop tard, voire jamais.
            if (stream.SourceEnded) remaining = Math.Min(remaining, stream.BufferedFrames / (double)PcmStream.Rate);

            // Préparer le suivant un peu avant la fin.
            if (next is { } n && preload == null && outgoing == null && (cur.Ended || remaining <= (crossfade > 0 ? crossfade + FadeLead : GaplessLead)))
            {
                var fade = FadeFor(r, n, len);
                if (fade == 0 || remaining <= fade + FadeLead || cur.Ended)
                {
                    var o = Other;
                    StopSlot(o);
                    o.Request = n;
                    o.PendingStart = 0;
                    Launch(o);
                    preload = o;
                    preloadFade = fade;
                    if (fade == 0) mixer.Queue(o.Stream);
                }
            }

            // Début du fondu enchaîné.
            if (preload is { } p && preloadFade > 0 && p.Stream is { } incoming && remaining <= preloadFade)
            {
                mixer.Crossfade(incoming, Math.Max(0.3, Math.Min(preloadFade, remaining)));
                outgoing = cur;
                current = Array.IndexOf(slots, p);
                preload = null;
                next = null;
                started = new AudioEvent.Started(p.Request!.Id);
            }
        }
        if (started != null) Event?.Invoke(started);
    }

    /// <summary>Événements du mixeur (fil de la carte son) : traités à part pour ne jamais la bloquer.</summary>
    void OnMixer(MixerEvent e) => ThreadPool.QueueUserWorkItem(_ => Safe(() =>
    {
        AudioEvent? ev = null;
        lock (gate)
        {
            if (disposed) return;
            switch (e)
            {
                case MixerEvent.Switched sw:
                    // Enchaînement sans blanc : le morceau préparé est devenu le morceau en cours.
                    if (preload?.Stream is { } ps && ps.Id == sw.Id)
                    {
                        var old = Cur;
                        current = Array.IndexOf(slots, preload);
                        preload = null;
                        next = null;
                        StopSlot(old);
                        ev = new AudioEvent.Started(sw.Id);
                    }
                    break;
                case MixerEvent.FadeOutDone fo:
                    if (outgoing?.Stream is { } os && os.Id == fo.Id) { StopSlot(outgoing); outgoing = null; }
                    break;
                case MixerEvent.Drained d:
                    if (Cur.Stream is not { } cs || cs.Id != d.Id) break;
                    if (preload is { Stream: { } pst } pl)
                    {
                        // Fin plus tôt que prévu (durée estimée) : le suivant prend la suite tout de suite.
                        mixer.SetCurrent(pst);
                        var old = Cur;
                        current = Array.IndexOf(slots, pl);
                        preload = null;
                        next = null;
                        StopSlot(old);
                        ev = new AudioEvent.Started(pst.Id);
                    }
                    else if (Cur.Request is { } r)
                    {
                        Cur.Ended = true;
                        ev = new AudioEvent.Finished(r.Id);
                    }
                    break;
            }
        }
        if (ev != null) Event?.Invoke(ev);
    }));

    void OnEnded(Slot slot)
    {
        lock (gate)
        {
            if (disposed) return;
            if (slot.Request == null) return;
            slot.Ended = true;
            // Le décodeur a fini ; le mixeur joue encore la réserve puis signale la fin (Drained / Switched).
            slot.Stream?.MarkEnded();
        }
    }

    void OnError(Slot slot)
    {
        ulong? id;
        lock (gate)
        {
            if (disposed) return;
            id = slot.Request?.Id;
            if (slot == outgoing) { mixer.DropOutgoing(); StopSlot(slot); outgoing = null; return; }
            if (slot == preload)
            {
                CancelPreload();
                next = null;
            }
            else
            {
                slot.Stream?.MarkEnded();
                slot.Started = false;
            }
        }
        if (id is { } i) Event?.Invoke(new AudioEvent.Failed(i));
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        // D'abord la carte son (le mixeur ne produit plus d'événements), puis la minuterie, puis les lecteurs.
        output.Dispose();
        mixer.SetCurrent(null);
        using (var done = new ManualResetEvent(false))
            if (timer.Dispose(done)) done.WaitOne(1000);
        lock (gate)
        {
            foreach (var s in slots)
            {
                s.Stream = null;
                try { s.Player.Stop(); } catch { }
                s.Player.Dispose();
                s.Media?.Dispose();
            }
            equalizer?.Dispose();
        }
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
