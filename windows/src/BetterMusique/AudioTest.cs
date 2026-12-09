using System.Diagnostics;
using BetterMusique.Core.Playback;
using BetterMusique.Platform;

namespace BetterMusique;

/// <summary>
/// « --audiotest &lt;dossier de travail&gt; &lt;rapport&gt; » : sur une machine Windows avec une carte son (même virtuelle),
/// joue un scénario avec le vrai moteur (fondu, enchaînement sans blanc, pause, saut, suivant) et enregistre ce qui
/// sort réellement de la carte son, puis l'analyse (<see cref="SoundCheck"/>). Laisse recording.wav pour l'écoute.
/// N'utilise que des sons de test générés dans le dossier de travail.
/// </summary>
static class AudioTest
{
    public static int Run(string workDir, string reportPath)
    {
        var lines = new List<string>();
        void Write()
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
                if (dir != null) Directory.CreateDirectory(dir);
                lock (lines) File.WriteAllLines(reportPath, lines);
            }
            catch { }
        }
        Core.Util.Log.Sink = m => { lock (lines) lines.Add("      journal : " + m); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            lock (lines) lines.Add("PLANTAGE : " + e.ExceptionObject);
            Write();
        };
        try
        {
#if WINDOWS
            var ok = Scenario(workDir, lines);
#else
            lines.Add("ÉCHEC test du son : Windows uniquement");
            var ok = false;
#endif
            lines.Add("RÉSULTAT : " + (ok ? "OK" : "ÉCHEC"));
            Write();
            return ok ? 0 : 1;
        }
        catch (Exception e)
        {
            lock (lines) lines.Add("ÉCHEC test du son : " + e);
            Write();
            return 1;
        }
    }

#if WINDOWS
    static bool Scenario(string workDir, List<string> lines)
    {
        Directory.CreateDirectory(workDir);
        var tracks = new string[4];
        for (var k = 0; k < 4; k++)
        {
            tracks[k] = Path.Combine(workDir, $"test-{"ABCD"[k]}.wav");
            File.WriteAllBytes(tracks[k], SoundCheck.TestTrackWav(k));
        }

        using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        try { lines.Add("sortie par défaut : " + devices.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia).FriendlyName); }
        catch (Exception e) { lines.Add("ÉCHEC carte son : aucune sortie (" + e.Message + ")"); return false; }

        // Enregistrement : l'autre bout du câble virtuel s'il existe (flux continu), sinon ce que joue la sortie.
        var cable = devices.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase));
        NAudio.CoreAudioApi.WasapiCapture capture = cable != null
            ? new NAudio.CoreAudioApi.WasapiCapture(cable, false, 10)
            : new NAudio.Wave.WasapiLoopbackCapture();
        var format = capture.WaveFormat;
        var isFloat = format.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat
                      || (format is NAudio.Wave.WaveFormatExtensible x && x.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
        lines.Add($"enregistrement : {(cable != null ? cable.FriendlyName : "sortie par défaut (boucle)")}, {format.SampleRate} Hz, {format.BitsPerSample} bits {(isFloat ? "flottant" : "entier")}, {format.Channels} canaux");

        var clock = Stopwatch.StartNew();
        var mono = new List<float>(format.SampleRate * 40);
        var packets = new List<(double Time, long Frames)>();
        var stopped = new ManualResetEventSlim();
        void Hook(NAudio.CoreAudioApi.WasapiCapture c)
        {
            var fmt = c.WaveFormat;
            format = fmt;
            isFloat = fmt.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat
                      || (fmt is NAudio.Wave.WaveFormatExtensible ext && ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
            c.DataAvailable += (_, e) =>
            {
                var now = clock.Elapsed.TotalSeconds;
                var bytesPerSample = format.BitsPerSample / 8;
                var frameBytes = bytesPerSample * format.Channels;
                lock (mono)
                {
                    for (var i = 0; i + frameBytes <= e.BytesRecorded; i += frameBytes)
                    {
                        float v = isFloat ? BitConverter.ToSingle(e.Buffer, i)
                            : bytesPerSample == 2 ? BitConverter.ToInt16(e.Buffer, i) / 32768f
                            : bytesPerSample == 3 ? ((e.Buffer[i] << 8 | e.Buffer[i + 1] << 16 | e.Buffer[i + 2] << 24) >> 8) / 8388608f
                            : BitConverter.ToInt32(e.Buffer, i) / 2147483648f;
                        mono.Add(v);
                    }
                    packets.Add((now, mono.Count));
                }
            };
            c.RecordingStopped += (_, e) =>
            {
                if (e.Exception != null) lock (lines) lines.Add("      enregistrement interrompu : " + e.Exception.Message);
                stopped.Set();
            };
        }
        Hook(capture);

        var markers = new List<(string Name, double Time)>();
        var positions = new List<(double Time, ulong Id, double Seconds)>();
        var started = new HashSet<ulong>();
        void Mark(string name) { lock (markers) markers.Add((name, clock.Elapsed.TotalSeconds)); }

        using var engine = VlcEngine.Create();
        var sent = new List<float>(Mixer.Rate * 40);
        engine.Tap = samples =>
        {
            lock (sent) for (var i = 0; i < samples.Length; i += 2) sent.Add(samples[i]);
        };
        var latencies = new List<double>();
        engine.Event += e =>
        {
            if (e is AudioEvent.Started s) lock (started) if (started.Add(s.Id)) Mark("début " + "ABCD"[(int)s.Id - 1]);
            if (e is AudioEvent.Failed f) Mark("refusé " + f.Id);
        };
        var logging = true;
        var logger = new Thread(() =>
        {
            while (Volatile.Read(ref logging))
            {
                if (engine.Position() is { } p)
                {
                    lock (positions) positions.Add((clock.Elapsed.TotalSeconds, p.Id, p.Seconds));
                    lock (latencies) latencies.Add(engine.CurrentLatency);
                }
                Thread.Sleep(10);
            }
        }) { IsBackground = true };

        bool WaitStarted(ulong id, double seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until) { lock (started) if (started.Contains(id)) return true; Thread.Sleep(10); }
            return false;
        }

        try { capture.StartRecording(); }
        catch (UnauthorizedAccessException) when (cable != null)
        {
            // Enregistrer une entrée = accès au micro (réglage de confidentialité de Windows) : on écoute alors
            // directement ce que joue la sortie (boucle), qui ne demande aucune autorisation.
            lines.Add("      entrée du câble refusée (accès au micro) : enregistrement en boucle de la sortie");
            capture.Dispose();
            capture = new NAudio.Wave.WasapiLoopbackCapture();
            Hook(capture);
            lines.Add($"enregistrement : sortie par défaut (boucle), {format.SampleRate} Hz, {format.BitsPerSample} bits {(isFloat ? "flottant" : "entier")}, {format.Channels} canaux");
            capture.StartRecording();
        }
        logger.Start();
        Thread.Sleep(300);
        engine.SetVolume(1);
        engine.SetNormalization(false);
        engine.SetCrossfade(3, false);
        engine.Start(new AudioRequest(1, tracks[0], 0, "a", 10), 0, true);
        engine.SetNext(new AudioRequest(2, tracks[1], 0, "b", 10));
        var flow = WaitStarted(2, 15);
        if (flow)
        {
            engine.SetCrossfade(0, false);
            engine.SetNext(new AudioRequest(3, tracks[2], 0, "c", 10));
            flow = WaitStarted(3, 15);
        }
        if (flow)
        {
            engine.SetNext(null);
            Thread.Sleep(2000);
            Mark("pause"); engine.Pause();
            Thread.Sleep(1000);
            Mark("reprise"); engine.Play();
            Thread.Sleep(1500);
            Mark("saut"); engine.Seek(7);
            Thread.Sleep(1500);
            Mark("suivant"); engine.Start(new AudioRequest(4, tracks[3], 0, "d", 10), 0, true);
            Thread.Sleep(2500);
        }
        Mark("arrêt"); engine.Stop();
        Thread.Sleep(500);
        Volatile.Write(ref logging, false);
        lines.Add("sortie du moteur : " + engine.OutputKind);
        capture.StopRecording();
        stopped.Wait(3000);
        capture.Dispose();
        if (!flow) { lines.Add("ÉCHEC scénario : le morceau suivant n'a pas démarré"); return false; }

        // Début de l'enregistrement sur l'horloge : le paquet arrivé le plus tôt par rapport à son contenu.
        float[] samples;
        double zero;
        lock (mono)
        {
            samples = mono.ToArray();
            zero = packets.Count == 0 ? 0 : packets.Min(p => p.Time - (double)p.Frames / format.SampleRate);
        }
        lines.Add($"enregistré : {samples.Length / (double)format.SampleRate:0.00} s, {packets.Count} paquets");
        using (var wav = new NAudio.Wave.WaveFileWriter(Path.Combine(workDir, "recording.wav"), NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, 1)))
            wav.WriteSamples(samples, 0, samples.Length);

        List<SoundCheck.Marker> marks;
        lock (markers) marks = markers.Select(m => new SoundCheck.Marker(m.Name, m.Time - zero)).ToList();
        List<SoundCheck.PositionSample> log;
        lock (positions) log = positions.Select(p => new SoundCheck.PositionSample(p.Time - zero, (int)p.Id - 1, p.Seconds)).ToList();
        lines.Add("repères : " + string.Join(", ", marks.Select(m => $"{m.Name} {m.Time:0.000} s")));
        File.WriteAllLines(Path.Combine(workDir, "positions.txt"), log.Select(p => FormattableString.Invariant($"{p.Time:0.000}\t{"ABCD"[p.Track]}\t{p.Seconds:0.000}")));

        lock (latencies)
            if (latencies.Count > 0)
            {
                var sorted = latencies.OrderBy(v => v).ToList();
                lines.Add($"retard retiré de la position : {sorted[sorted.Count / 2] * 1000:0} ms (de {sorted[0] * 1000:0} à {sorted[^1] * 1000:0} ms)");
            }

        var result = SoundCheck.Analyze(samples, format.SampleRate, marks, log);
        lines.AddRange(result.Lines);

        // Le même contrôle des clics sur le son tel que BetterMusique l'a confié à Windows.
        float[] mixed;
        lock (sent) mixed = sent.ToArray();
        var (analyzed, clicks) = SoundCheck.ClicksBeforeWindows(mixed, Mixer.Rate);
        lines.Add(!analyzed ? "      son envoyé par BetterMusique : non analysable"
            : clicks.Count == 0 ? "      son envoyé par BetterMusique à Windows : aucun clic (un clic de l'enregistrement viendrait de la carte son ou de Windows)"
            : "      son envoyé par BetterMusique à Windows : " + string.Join(", ", clicks.Take(6).Select(c => $"clic ×{c.Ratio:0} à {c.Time:0.000} s du début du son")));
        using (var wav = new NAudio.Wave.WaveFileWriter(Path.Combine(workDir, "sent-by-app.wav"), NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(Mixer.Rate, 1)))
            wav.WriteSamples(mixed, 0, mixed.Length);
        return result.Ok;
    }
#endif
}
