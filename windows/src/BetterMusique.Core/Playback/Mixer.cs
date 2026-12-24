namespace BetterMusique.Core.Playback;

/// <summary>
/// Son d'un morceau en cours de décodage : PCM float stéréo 48 kHz, écrit par le décodeur (LibVLC, sur son fil)
/// et lu par le <see cref="Mixer"/> (fil de la carte son). Sait où il en est : position = départ + images jouées.
/// </summary>
public sealed class PcmStream
{
    public const int Rate = 48000;
    public const int Channels = 2;

    public ulong Id { get; }
    readonly object gate = new();
    readonly Queue<float[]> chunks = new();
    int headOffset;
    long bufferedSamples;
    double basePosition;
    long playedFrames;
    bool sourceEnded;
    bool discarding;
    DateTime discardUntil;

    /// <summary>Gain de normalisation visé (linéaire) ; le mixeur s'en approche en douceur.</summary>
    public volatile float GainTarget;
    /// <summary>Gain réellement appliqué (fil du mixeur uniquement).</summary>
    internal float GainNow;
    /// <summary>Assez de son en réserve pour commencer (ou recommencer après un manque) sans craquement.</summary>
    internal bool Primed;
    /// <summary>Rampe d'entrée (0 → 1) quand le son (re)démarre au milieu d'une onde : pas de clic.</summary>
    internal float Entry = 1f;
    /// <summary>Son qui allait être joué au moment d'un saut : le mixeur le fait disparaître en douceur.</summary>
    float[]? seekTail;

    public PcmStream(ulong id, double startPosition, float gain = 1)
    {
        Id = id;
        basePosition = Math.Max(0, startPosition);
        GainTarget = gain;
        GainNow = gain;
    }

    public long BufferedFrames { get { lock (gate) return bufferedSamples / Channels; } }

    /// <summary>Le décodeur n'enverra plus rien (fin du fichier).</summary>
    public bool SourceEnded { get { lock (gate) return sourceEnded; } }

    /// <summary>Fin du fichier atteinte et tout le son déjà joué.</summary>
    public bool Drained { get { lock (gate) return sourceEnded && bufferedSamples == 0; } }

    /// <summary>Position (secondes) du son envoyé à la carte son.</summary>
    public double Position { get { lock (gate) return basePosition + (double)playedFrames / Rate; } }

    /// <summary>Durée déjà envoyée à la carte son depuis le départ ou le dernier saut (secondes).</summary>
    public double PlayedSeconds { get { lock (gate) return (double)playedFrames / Rate; } }

    /// <summary>
    /// Le décodeur envoie des échantillons entiers 16 bits (entrelacés gauche/droite) : c'est le seul format
    /// que LibVLC 3 livre réellement à une application (il ignore la demande « flottant »).
    /// </summary>
    public void WriteS16(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0) return;
        var converted = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++) converted[i] = samples[i] / 32768f;
        Write(converted);
    }

    /// <summary>Échantillons flottants (entrelacés gauche/droite).</summary>
    public void Write(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return;
        lock (gate)
        {
            if (discarding)
            {
                // Après un saut : on jette ce qui précède le « vidage » du décodeur (sauf s'il ne vient jamais).
                if (DateTime.UtcNow < discardUntil) return;
                discarding = false;
            }
            chunks.Enqueue(samples.ToArray());
            bufferedSamples += samples.Length;
            sourceEnded = false;
        }
    }

    /// <summary>Le décodeur vide ses tampons (saut) : ce qui arrive ensuite correspond à la nouvelle position.</summary>
    public void Flush()
    {
        lock (gate)
        {
            // Fin de fichier : LibVLC vide aussi ses tampons en s'arrêtant. La réserve est alors la fin du morceau,
            // pas un reste d'avant un saut : on la garde (sinon les dernières ~0,3 s étaient coupées).
            if (sourceEnded) return;
            chunks.Clear();
            headOffset = 0;
            bufferedSamples = 0;
            discarding = false;
            Primed = false;
        }
    }

    /// <summary>On demande un saut à <paramref name="seconds"/> : la réserve est vidée, la position repart de là.</summary>
    public void BeginSeek(double seconds, bool awaitFlush = true)
    {
        lock (gate)
        {
            // Les quelques millisecondes qui allaient sortir : gardées pour un fondu de sortie (sinon : clic).
            var keep = (int)Math.Min(Mixer.TailFrames * Channels, bufferedSamples);
            if (keep > 0 && Primed)
            {
                var tail = new float[keep];
                var copied = 0;
                foreach (var c in chunks)
                {
                    var from = copied == 0 ? headOffset : 0;
                    var n = Math.Min(c.Length - from, keep - copied);
                    c.AsSpan(from, n).CopyTo(tail.AsSpan(copied));
                    copied += n;
                    if (copied >= keep) break;
                }
                seekTail = tail;
            }
            chunks.Clear();
            headOffset = 0;
            bufferedSamples = 0;
            basePosition = Math.Max(0, seconds);
            playedFrames = 0;
            sourceEnded = false;
            discarding = awaitFlush;
            discardUntil = DateTime.UtcNow.AddMilliseconds(600);
            Primed = false;
        }
    }

    /// <summary>Fin de l'ancien son après un saut (une seule fois), ou rien.</summary>
    internal float[]? TakeSeekTail()
    {
        lock (gate)
        {
            var t = seekTail;
            seekTail = null;
            return t;
        }
    }

    public void MarkEnded()
    {
        lock (gate) sourceEnded = true;
    }

    /// <summary>Copie jusqu'à <paramref name="frames"/> images dans <paramref name="dest"/>. Renvoie le nombre d'images copiées.</summary>
    internal int Read(Span<float> dest, int frames)
    {
        lock (gate)
        {
            var wanted = (int)Math.Min((long)frames * Channels, bufferedSamples);
            var copied = 0;
            while (copied < wanted)
            {
                var head = chunks.Peek();
                var n = Math.Min(head.Length - headOffset, wanted - copied);
                head.AsSpan(headOffset, n).CopyTo(dest.Slice(copied, n));
                copied += n;
                headOffset += n;
                if (headOffset >= head.Length) { chunks.Dequeue(); headOffset = 0; }
            }
            bufferedSamples -= copied;
            var read = copied / Channels;
            playedFrames += read;
            return read;
        }
    }
}

public abstract record MixerEvent
{
    /// <summary>Enchaînement sans blanc : ce morceau prend la suite (le précédent est fini).</summary>
    public sealed record Switched(ulong Id) : MixerEvent;
    /// <summary>Le morceau en cours est entièrement joué et rien ne suit.</summary>
    public sealed record Drained(ulong Id) : MixerEvent;
    /// <summary>Le morceau sortant d'un fondu enchaîné n'est plus audible (on peut arrêter son décodeur).</summary>
    public sealed record FadeOutDone(ulong Id) : MixerEvent;
}

/// <summary>
/// Mixeur logiciel : un morceau en cours, éventuellement un morceau sortant (fondu enchaîné à puissance constante)
/// et un morceau suivant déjà prêt (enchaînement sans blanc, à l'échantillon près). Volume, normalisation,
/// pause et reprise appliqués en rampes courtes : aucun clic, aucun saut de volume.
/// </summary>
public sealed class Mixer
{
    public const int Rate = PcmStream.Rate;
    public const int Channels = PcmStream.Channels;
    /// <summary>Réserve demandée avant de jouer un morceau (le décodeur livre en temps réel avec un peu d'avance).</summary>
    public const double PrimeSeconds = 0.15;

    readonly object gate = new();
    PcmStream? current, queued, outgoing;
    long fadeLength, fadePos;
    float volumeTarget = 0.8f, volumeNow = 0.8f;
    bool paused = true;
    float pauseGain;
    float[] scratch = new float[4096];
    float[] master = new float[2048], fadeIn = new float[2048], fadeOut = new float[2048], limit = new float[2048];
    double level;
    readonly List<MixerEvent> pending = new();

    /// <summary>Événements, appelés hors verrou depuis le fil de la carte son.</summary>
    public event Action<MixerEvent>? Event;

    /// <summary>Retard de la carte son (secondes) : retiré de la position pour coller à ce qu'on entend.</summary>
    public double OutputLatency { get; set; }

    /// <summary>Retard mesuré en direct par la carte son (son déjà mixé pas encore entendu) ; remplace la valeur fixe.</summary>
    public Func<double>? MeasuredLatency { get; set; }

    /// <summary>Copie de tout ce que le mixeur envoie à la carte son (test d'écoute uniquement).</summary>
    public delegate void TapHandler(ReadOnlySpan<float> samples);
    public TapHandler? Tap { get; set; }

    static readonly float VolumeStep = 1f / (0.04f * Rate);
    static readonly float PauseStep = 1f / (0.025f * Rate);
    static readonly float GainStep = 1f / (0.15f * Rate);
    static readonly float EntryStep = 1f / (0.008f * Rate);

    /// <summary>Durée (images) du fondu de sortie d'un son coupé : saut, morceau changé à la main, arrêt.</summary>
    public const int TailFrames = Rate * 12 / 1000;
    // Sons coupés en train de s'éteindre, déjà multipliés par leur gain et leur courbe de sortie :
    // plusieurs coupures rapprochées s'additionnent au lieu de s'interrompre l'une l'autre.
    readonly float[] tail = new float[TailFrames * Channels];
    readonly float[] tailIn = new float[TailFrames * Channels];
    int tailFrames, tailPos;

    /// <summary>Garde la suite immédiate de <paramref name="s"/> pour la faire disparaître en douceur, depuis le volume
    /// <paramref name="gain"/> auquel on l'entendait (fondu enchaîné compris).</summary>
    void CaptureTail(PcmStream s, float gain, bool requirePrimed = true)
    {
        if (paused && pauseGain <= 0) return;   // déjà silencieux
        if (requirePrimed && !s.Primed) return;
        if (gain <= 0) return;
        var n = s.Read(tailIn, TailFrames);
        AddTail(tailIn, n, gain);
    }

    void AddTail(ReadOnlySpan<float> samples, int frames, float gain)
    {
        if (frames <= 0) return;
        // Ce qui reste de la coupure précédente est ramené au début du tampon.
        var left = tailFrames - tailPos;
        if (left > 0 && tailPos > 0) tail.AsSpan(tailPos * Channels, left * Channels).CopyTo(tail);
        if (left < 0) left = 0;
        tail.AsSpan(left * Channels).Clear();
        for (var j = 0; j < frames; j++)
        {
            var w = gain * (float)Math.Cos((double)j / frames * Math.PI / 2);
            tail[j * 2] += samples[j * 2] * w;
            tail[j * 2 + 1] += samples[j * 2 + 1] * w;
        }
        tailFrames = Math.Max(left, frames);
        tailPos = 0;
    }

    /// <summary>Courbes du fondu enchaîné (puissance constante) à une position donnée.</summary>
    double FadeProgress(long pos) => fadeLength > 0 ? Math.Min(1.0, (double)pos / fadeLength) : 1.0;
    float FadeInAt(long pos) => fadeLength > 0 ? (float)Math.Sin(FadeProgress(pos) * Math.PI / 2) : 1f;
    float FadeOutAt(long pos) => fadeLength > 0 ? (float)Math.Cos(FadeProgress(pos) * Math.PI / 2) : 0f;

    /// <summary>Volume auquel on entend le morceau en cours (normalisation, entrée, fondu enchaîné).</summary>
    float CurrentGain(PcmStream s) => s.GainNow * Curve(s.Entry) * FadeInAt(fadePos);
    float OutgoingGain(PcmStream s) => s.GainNow * FadeOutAt(fadePos);

    // MARK: Commandes

    /// <summary>Nouveau morceau en cours (tout le reste est abandonné).</summary>
    public void SetCurrent(PcmStream? stream)
    {
        lock (gate)
        {
            if (current != null && current != stream) CaptureTail(current, CurrentGain(current));
            // Morceau sortant d'un fondu en cours : il s'éteint lui aussi en douceur.
            if (outgoing != null && outgoing != stream) CaptureTail(outgoing, OutgoingGain(outgoing), requirePrimed: false);
            current = stream;
            queued = null;
            outgoing = null;
            fadeLength = fadePos = 0;
        }
    }

    /// <summary>Morceau qui suivra le morceau en cours sans aucun blanc.</summary>
    public void Queue(PcmStream? stream)
    {
        lock (gate) queued = stream;
    }

    public void Unqueue(PcmStream stream)
    {
        lock (gate) if (queued == stream) queued = null;
    }

    /// <summary>
    /// Fondu enchaîné : <paramref name="incoming"/> devient le morceau en cours et monte pendant que l'actuel descend.
    /// </summary>
    public void Crossfade(PcmStream incoming, double seconds)
    {
        lock (gate)
        {
            if (outgoing != null)
            {
                CaptureTail(outgoing, OutgoingGain(outgoing), requirePrimed: false);
                pending.Add(new MixerEvent.FadeOutDone(outgoing.Id));
            }
            outgoing = current;
            current = incoming;
            if (queued == incoming) queued = null;
            fadeLength = Math.Max(1, (long)(seconds * Rate));
            fadePos = 0;
            if (outgoing == null) fadeLength = 0;
        }
        RaisePending();
    }

    /// <summary>Durée maximale de la fin de montée du morceau entrant quand le sortant est abandonné.</summary>
    const double DropFadeSeconds = 0.15;

    /// <summary>Abandonne le morceau sortant (saut) : il s'éteint en douceur et l'entrant finit sa montée en 150 ms.</summary>
    public void DropOutgoing()
    {
        lock (gate)
        {
            if (outgoing != null) CaptureTail(outgoing, OutgoingGain(outgoing), requirePrimed: false);
            outgoing = null;
            if (fadeLength <= 0) return;
            var p = FadeProgress(fadePos);
            var left = (1 - p) * fadeLength;
            if (p >= 1 || left <= 1) { fadeLength = fadePos = 0; return; }
            if (left > DropFadeSeconds * Rate)
            {
                // Même point de la courbe, fin plus rapide : le volume de l'entrant ne saute pas.
                var length = DropFadeSeconds * Rate / (1 - p);
                fadeLength = Math.Max(1, (long)Math.Round(length));
                fadePos = (long)Math.Round(p * fadeLength);
            }
        }
    }

    public bool HasOutgoing { get { lock (gate) return outgoing != null; } }

    public void Pause() { lock (gate) paused = true; }
    public void Resume() { lock (gate) paused = false; }
    public bool IsPaused { get { lock (gate) return paused; } }

    /// <summary>Volume (0…1, linéaire comme sur Mac).</summary>
    public void SetVolume(float v) { lock (gate) volumeTarget = Math.Clamp(v, 0, 1); }

    /// <summary>Niveau sonore récent (moyenne quadratique, 0…1) du morceau en cours, avant volume.</summary>
    public double Level { get { lock (gate) return level; } }

    /// <summary>Position du morceau en cours telle qu'on l'entend.</summary>
    public double PositionOf(PcmStream stream)
    {
        var p = stream.Position;
        bool playing;
        lock (gate) playing = stream == current && !paused;
        // Le retard de la carte son ne compte que pour le son effectivement parti (jamais avant le point de départ).
        var latency = OutputLatency;
        if (MeasuredLatency is { } measure)
        {
            try { latency = measure(); } catch { }
        }
        return playing ? p - Math.Min(Math.Max(0, latency), stream.PlayedSeconds) : p;
    }

    // MARK: Rendu (fil de la carte son)

    /// <summary>Remplit <paramref name="output"/> (stéréo entrelacée). Renvoie toujours la longueur demandée.</summary>
    public int Read(Span<float> output)
    {
        output.Clear();
        var frames = output.Length / Channels;
        lock (gate)
        {
            if (frames == 0) return output.Length;
            if (paused && pauseGain <= 0)
            {
                // En pause : on ne consomme rien (la position reste exacte).
                volumeNow = volumeTarget;
                level *= 0.8;
                return output.Length;
            }
            if (scratch.Length < frames * Channels) scratch = new float[frames * Channels];
            if (master.Length < frames) { master = new float[frames]; fadeIn = new float[frames]; fadeOut = new float[frames]; limit = new float[frames]; }

            // Gain commun par image : volume et pause, en rampes.
            var pauseTarget = paused ? 0f : 1f;
            for (var i = 0; i < frames; i++)
            {
                volumeNow = Approach(volumeNow, volumeTarget, VolumeStep);
                pauseGain = Approach(pauseGain, pauseTarget, PauseStep);
                master[i] = volumeNow * Curve(pauseGain);
            }

            // Fondu enchaîné (puissance constante : cos / sin). La montée de l'entrant continue même si le sortant
            // s'est arrêté avant la fin ; la courbe n'avance qu'au rythme des images réellement jouées par l'entrant.
            var fading = fadeLength > 0;
            if (fading)
                for (var i = 0; i < frames; i++) fadeIn[i] = FadeInAt(fadePos + i);

            double sumSquares = 0;
            long counted = 0;

            // Son coupé (saut, changement de morceau) : il s'éteint en 12 ms au lieu de s'arrêter net.
            if (current?.TakeSeekTail() is { } seekTail)
            {
                var n = Math.Min(seekTail.Length, tail.Length) / Channels;
                AddTail(seekTail, n, CurrentGain(current));
            }
            for (var i = 0; i < frames && tailPos < tailFrames; i++, tailPos++)
            {
                output[i * 2] += tail[tailPos * 2] * master[i];
                output[i * 2 + 1] += tail[tailPos * 2 + 1] * master[i];
            }

            // Morceau en cours, avec enchaînement sans blanc sur le suivant.
            var pos = 0;
            while (pos < frames && current is { } cur)
            {
                if (!cur.Primed)
                {
                    if (cur.BufferedFrames >= PrimeSeconds * Rate || cur.SourceEnded) { cur.Primed = true; cur.Entry = 0; }
                    else break;
                }
                var want = frames - pos;
                var got = cur.Read(scratch, want);
                for (var i = 0; i < got; i++)
                {
                    var f = pos + i;
                    cur.GainNow = Approach(cur.GainNow, cur.GainTarget, GainStep);
                    if (cur.Entry < 1f) cur.Entry = Math.Min(1f, cur.Entry + EntryStep);
                    var g = master[f] * cur.GainNow * Curve(cur.Entry) * (fading ? fadeIn[f] : 1f);
                    var l = scratch[i * 2];
                    var r = scratch[i * 2 + 1];
                    sumSquares += l * l + r * r;
                    output[f * 2] += l * g;
                    output[f * 2 + 1] += r * g;
                }
                counted += got;
                pos += got;
                if (got >= want) break;
                if (cur.Drained)
                {
                    if (queued is { } next)
                    {
                        current = next;
                        queued = null;
                        // Aucune réserve à attendre : la suite se colle à l'image près si elle est déjà là.
                        next.Primed = next.BufferedFrames > 0 || next.SourceEnded;
                        pending.Add(new MixerEvent.Switched(next.Id));
                        continue;
                    }
                    current = null;
                    pending.Add(new MixerEvent.Drained(cur.Id));
                }
                else cur.Primed = false;   // manque passager : on reconstitue une petite réserve
                break;
            }

            // Le fondu n'avance que pendant que l'entrant joue vraiment (disque lent : le sortant attend à son niveau).
            // Sans morceau entrant (terminé ou abandonné), il avance normalement.
            var advance = current == null ? frames : pos;

            // Morceau sortant.
            if (outgoing is { } outStream)
            {
                if (fading)
                    for (var i = 0; i < frames; i++) fadeOut[i] = FadeOutAt(fadePos + Math.Min(i, advance));
                var got = outStream.Read(scratch, frames);
                for (var i = 0; i < got; i++)
                {
                    outStream.GainNow = Approach(outStream.GainNow, outStream.GainTarget, GainStep);
                    var g = master[i] * outStream.GainNow * (fading ? fadeOut[i] : 0f);
                    output[i * 2] += scratch[i * 2] * g;
                    output[i * 2 + 1] += scratch[i * 2 + 1] * g;
                }
                if (got < frames && outStream.Drained)
                {
                    // Le sortant a fini avant la fin du fondu : l'entrant poursuit sa montée normalement.
                    pending.Add(new MixerEvent.FadeOutDone(outStream.Id));
                    outgoing = null;
                }
            }
            if (fading)
            {
                fadePos += advance;
                if (fadePos >= fadeLength)
                {
                    if (outgoing != null) pending.Add(new MixerEvent.FadeOutDone(outgoing.Id));
                    outgoing = null;
                    fadeLength = fadePos = 0;
                }
            }

            // Pas de saturation quand deux morceaux se superposent : limiteur doux plutôt qu'écrêtage.
            Limit(output, frames);

            var rms = counted > 0 ? Math.Sqrt(sumSquares / (counted * Channels)) : 0;
            level = rms > level ? level + (rms - level) * 0.5 : level + (rms - level) * 0.15;
        }
        RaisePending();
        Tap?.Invoke(output);
        return output.Length;
    }

    // MARK: Limiteur

    /// <summary>Plafond du limiteur : sous ce niveau le son n'est pas touché.</summary>
    const float Ceiling = 1f;
    static readonly float AttackStep = 1f / (0.005f * Rate);
    static readonly float ReleaseStep = 1f / (0.5f * Rate);
    static readonly int HoldFrames = (int)(0.06 * Rate);
    float limiterGain = 1f;
    int limiterHold;

    /// <summary>
    /// Limiteur de crête : le gain descend en douceur juste avant un dépassement (anticipation sur le bloc), reste bas
    /// un instant puis remonte lentement (pas de pompage). Sans dépassement, gain 1 : aucun effet.
    /// </summary>
    void Limit(Span<float> output, int frames)
    {
        float peak = 0;
        for (var i = 0; i < frames * Channels; i++) peak = Math.Max(peak, Math.Abs(output[i]));
        if (peak <= Ceiling && limiterGain >= 1f) return;

        // Gain nécessaire à chaque image, puis rampe de descente anticipée (passe arrière).
        var next = 1f;
        for (var i = frames - 1; i >= 0; i--)
        {
            var a = Math.Max(Math.Abs(output[i * 2]), Math.Abs(output[i * 2 + 1]));
            var need = a > Ceiling ? Ceiling / a : 1f;
            next = Math.Min(need, next + AttackStep);
            limit[i] = next;
        }
        // Passe avant : maintien puis remontée lente.
        var g = limiterGain;
        for (var i = 0; i < frames; i++)
        {
            var target = limit[i];
            if (target < g) { g = target; limiterHold = HoldFrames; }
            else if (limiterHold > 0) limiterHold--;
            else g = Math.Min(target, g + ReleaseStep);
            output[i * 2] = Math.Clamp(output[i * 2] * g, -Ceiling, Ceiling);
            output[i * 2 + 1] = Math.Clamp(output[i * 2 + 1] * g, -Ceiling, Ceiling);
        }
        limiterGain = g;
    }

    void RaisePending()
    {
        MixerEvent[] events;
        lock (gate)
        {
            if (pending.Count == 0) return;
            events = pending.ToArray();
            pending.Clear();
        }
        foreach (var e in events) Event?.Invoke(e);
    }

    static float Approach(float value, float target, float step) =>
        value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);

    /// <summary>Rampe de pause adoucie (sinus) : pas de « clic » à l'arrêt ni à la reprise.</summary>
    static float Curve(float x) => (float)(0.5 - 0.5 * Math.Cos(Math.Clamp(x, 0, 1) * Math.PI));
}
