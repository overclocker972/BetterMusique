using System.Diagnostics;
using BetterMusique.Core.Playback;
using BetterMusique.Platform;

namespace BetterMusique;

/// <summary>
/// « --audiotest &lt;dossier de travail&gt; &lt;rapport&gt; » : sur une machine Windows avec une carte son (même virtuelle),
/// joue un scénario avec le vrai moteur (fondu, enchaînement sans blanc, pause, saut, suivant, puis saut et suivant
/// en plein fondu) et enregistre ce qui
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
    /// <summary>Un enregistrement (entrée du câble virtuel, ou boucle de la sortie) : canal gauche + horodatage des paquets.</summary>
    sealed class Recorder : IDisposable
    {
        readonly NAudio.Wave.IWaveIn capture;
        readonly List<float> mono = new();
        readonly List<(double Time, long Frames)> packets = new();
        readonly ManualResetEventSlim stopped = new();
        readonly Stopwatch clock;
        readonly bool isFloat;
        public string Name { get; }
        public int Rate => capture.WaveFormat.SampleRate;
        public string? Error { get; private set; }

        public Recorder(NAudio.Wave.IWaveIn capture, string name, Stopwatch clock)
        {
            this.capture = capture;
            this.clock = clock;
            Name = name;
            var f = capture.WaveFormat;
            isFloat = f.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat
                      || (f is NAudio.Wave.WaveFormatExtensible x && x.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
            capture.DataAvailable += (_, e) =>
            {
                var now = clock.Elapsed.TotalSeconds;
                var bytes = f.BitsPerSample / 8;
                var frame = bytes * f.Channels;
                lock (mono)
                {
                    for (var i = 0; i + frame <= e.BytesRecorded; i += frame)
                        mono.Add(isFloat ? BitConverter.ToSingle(e.Buffer, i)
                            : bytes == 2 ? BitConverter.ToInt16(e.Buffer, i) / 32768f
                            : bytes == 3 ? ((e.Buffer[i] << 8 | e.Buffer[i + 1] << 16 | e.Buffer[i + 2] << 24) >> 8) / 8388608f
                            : BitConverter.ToInt32(e.Buffer, i) / 2147483648f);
                    packets.Add((now, mono.Count));
                }
            };
            capture.RecordingStopped += (_, e) =>
            {
                if (e.Exception != null) Error = e.Exception.Message;
                stopped.Set();
            };
        }

        public string Describe()
        {
            var f = capture.WaveFormat;
            return $"{Name} : {f.SampleRate} Hz, {f.BitsPerSample} bits {(isFloat ? "flottant" : "entier")}, {f.Channels} canaux";
        }

        public void Start() => capture.StartRecording();

        public void Stop()
        {
            try { capture.StopRecording(); } catch { }
            stopped.Wait(3000);
        }

        /// <summary>Le son enregistré, et l'instant (horloge du test) de son premier échantillon.</summary>
        public (float[] Samples, double Zero, int Packets) Result()
        {
            lock (mono)
                // Paquet arrivé le plus tôt par rapport à son contenu : le moins retardé par l'ordonnanceur.
                return (mono.ToArray(), packets.Count == 0 ? 0 : packets.Min(p => p.Time - (double)p.Frames / Rate), packets.Count);
        }

        public void Dispose() => capture.Dispose();
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateOperation
    {
        void GetActivateResult(out int hr, out IntPtr unknown);
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateCompletion
    {
        void ActivateCompleted(IActivateOperation op);
    }

    /// <summary>Fin de l'activation de la boucle du processus (rappelée par Windows sur un autre fil).
    /// Garde le pointeur brut : l'objet .NET qui l'enveloppe est créé ensuite, sur le fil qui s'en sert.</summary>
    [System.Runtime.InteropServices.ComVisible(true)]
    sealed class ActivationDone : IActivateCompletion, IAgileObject
    {
        public readonly TaskCompletionSource<IntPtr> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ActivateCompleted(IActivateOperation op)
        {
            try
            {
                op.GetActivateResult(out var hr, out var unknown);
                if (hr != 0) Done.SetException(System.Runtime.InteropServices.Marshal.GetExceptionForHR(hr)!);
                else if (unknown == IntPtr.Zero) Done.SetException(new InvalidOperationException("activation sans objet"));
                else Done.SetResult(unknown);
            }
            catch (Exception e) { Done.SetException(e); }
        }
    }

    /// <summary>Enregistre le son d'un processus (et de ses enfants) tel que le moteur audio de Windows le reçoit.</summary>
    sealed class ProcessLoopbackCapture : NAudio.Wave.IWaveIn
    {
        [System.Runtime.InteropServices.DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
        static extern void ActivateAudioInterfaceAsync([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string path,
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid riid, IntPtr activationParams,
            IActivateCompletion handler, out IActivateOperation operation);

        readonly NAudio.CoreAudioApi.AudioClient client;
        readonly AutoResetEvent ready = new(false);
        Thread? thread;
        volatile bool running;

        public NAudio.Wave.WaveFormat WaveFormat { get; set; } = NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        public event EventHandler<NAudio.Wave.WaveInEventArgs>? DataAvailable;
        public event EventHandler<NAudio.Wave.StoppedEventArgs>? RecordingStopped;

        // L'objet audio de Windows ne passe pas d'un appartement COM à l'autre : tout se fait sur des fils MTA
        // (fil du pool ici, fil d'enregistrement ensuite), jamais sur le fil principal STA de l'app.
        public ProcessLoopbackCapture(uint processId) => client = Task.Run(() => Open(processId)).GetAwaiter().GetResult();

        NAudio.CoreAudioApi.AudioClient Open(uint processId)
        {
            var client = Activate(processId);
            client.Initialize(NAudio.CoreAudioApi.AudioClientShareMode.Shared,
                NAudio.CoreAudioApi.AudioClientStreamFlags.Loopback | NAudio.CoreAudioApi.AudioClientStreamFlags.EventCallback
                | NAudio.CoreAudioApi.AudioClientStreamFlags.AutoConvertPcm | NAudio.CoreAudioApi.AudioClientStreamFlags.SrcDefaultQuality,
                200_000, 0, WaveFormat, Guid.Empty);
            client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
            return client;
        }

        static NAudio.CoreAudioApi.AudioClient Activate(uint processId)
        {
            // AUDIOCLIENT_ACTIVATION_PARAMS { PROCESS_LOOPBACK, processId, INCLUDE_TARGET_PROCESS_TREE } dans un PROPVARIANT VT_BLOB.
            var param = System.Runtime.InteropServices.Marshal.AllocHGlobal(12);
            var blob = System.Runtime.InteropServices.Marshal.AllocHGlobal(24);
            try
            {
                System.Runtime.InteropServices.Marshal.WriteInt32(param, 0, 1);
                System.Runtime.InteropServices.Marshal.WriteInt32(param, 4, (int)processId);
                System.Runtime.InteropServices.Marshal.WriteInt32(param, 8, 0);
                for (var i = 0; i < 24; i += 4) System.Runtime.InteropServices.Marshal.WriteInt32(blob, i, 0);
                System.Runtime.InteropServices.Marshal.WriteInt16(blob, 0, 65);
                System.Runtime.InteropServices.Marshal.WriteInt32(blob, 8, 12);
                System.Runtime.InteropServices.Marshal.WriteIntPtr(blob, 16, param);
                var done = new ActivationDone();
                ActivateAudioInterfaceAsync("VAD\\Process_Loopback", typeof(NAudio.CoreAudioApi.Interfaces.IAudioClient).GUID, blob, done, out _);
                if (!done.Done.Task.Wait(5000)) throw new TimeoutException("activation de la boucle du processus");
                var unknown = done.Done.Task.Result;
                try
                {
                    var iid = typeof(NAudio.CoreAudioApi.Interfaces.IAudioClient).GUID;
                    var hr = System.Runtime.InteropServices.Marshal.QueryInterface(unknown, in iid, out var audio);
                    if (hr != 0) throw new InvalidOperationException($"IAudioClient refusé (0x{hr:X8})");
                    try
                    {
                        var client = (NAudio.CoreAudioApi.Interfaces.IAudioClient)System.Runtime.InteropServices.Marshal.GetUniqueObjectForIUnknown(audio);
                        return new NAudio.CoreAudioApi.AudioClient(client);
                    }
                    finally { System.Runtime.InteropServices.Marshal.Release(audio); }
                }
                finally { System.Runtime.InteropServices.Marshal.Release(unknown); }
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeHGlobal(param);
                System.Runtime.InteropServices.Marshal.FreeHGlobal(blob);
            }
        }

        public void StartRecording()
        {
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "boucle du processus" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        void Loop()
        {
            Exception? error = null;
            try
            {
                var capture = client.AudioCaptureClient;
                var frame = WaveFormat.BlockAlign;
                var buffer = new byte[frame * 48000];
                client.Start();
                while (running)
                {
                    ready.WaitOne(50);
                    while (capture.GetNextPacketSize() > 0)
                    {
                        var data = capture.GetBuffer(out var frames, out var flags);
                        var bytes = Math.Min(frames * frame, buffer.Length);
                        if ((flags & NAudio.CoreAudioApi.AudioClientBufferFlags.Silent) != 0) Array.Clear(buffer, 0, bytes);
                        else System.Runtime.InteropServices.Marshal.Copy(data, buffer, 0, bytes);
                        capture.ReleaseBuffer(frames);
                        DataAvailable?.Invoke(this, new NAudio.Wave.WaveInEventArgs(buffer, bytes));
                    }
                }
                client.Stop();
            }
            catch (Exception e) { error = e; }
            client.Dispose();
            RecordingStopped?.Invoke(this, new NAudio.Wave.StoppedEventArgs(error));
        }

        public void StopRecording()
        {
            running = false;
            thread?.Join(3000);
        }

        public void Dispose()
        {
            if (thread == null) Task.Run(client.Dispose).Wait();
            else StopRecording();
        }
    }

    /// <summary>Morceaux joués, par numéro (1 = A…) : fichier de test et nom. A, B et C sont rejoués pour la fin du scénario.</summary>
    static readonly (int File, string Name)[] Plays = [(0, "A"), (1, "B"), (2, "C"), (3, "D"), (0, "A2"), (1, "B2"), (2, "C2")];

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

        var clock = Stopwatch.StartNew();
        // Deux écoutes : ce que l'app envoie à Windows (boucle, après le moteur audio de Windows)
        // et l'autre bout du câble virtuel (en plus : le retard propre du câble, qu'il ne déclare pas).
        // La boucle de toute la sortie reste muette sur certaines machines (ex. la VM Windows des Actions GitHub avec
        // VB-CABLE : que des zéros, même pour un simple son de test) ; la boucle du processus (Windows 10 2104+)
        // passe par le moteur audio de Windows et donne bien le son envoyé par l'app. Repli sur l'ancienne boucle.
        Recorder loop;
        try { loop = new(new ProcessLoopbackCapture((uint)Environment.ProcessId), "envoyé à Windows par l'app (boucle du processus)", clock); }
        catch (Exception e)
        {
            lines.Add("boucle du processus indisponible (" + e.Message + ") : boucle de toute la sortie");
            loop = new(new NAudio.Wave.WasapiLoopbackCapture(), "envoyé à la carte son (boucle)", clock);
        }
        var recorders = new List<Recorder> { loop };
        var cable = devices.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase));
        if (cable != null) recorders.Add(new(new NAudio.CoreAudioApi.WasapiCapture(cable, false, 10), "sortie du câble virtuel", clock));

        var markers = new List<(string Name, double Time)>();
        var positions = new List<(double Time, ulong Id, double Seconds)>();
        var started = new HashSet<ulong>();
        void Mark(string name) { lock (markers) markers.Add((name, clock.Elapsed.TotalSeconds)); }

        using var engine = VlcEngine.Create();
        var sent = new List<float>(Mixer.Rate * 60);
        engine.Tap = samples =>
        {
            lock (sent) for (var i = 0; i < samples.Length; i += 2) sent.Add(samples[i]);
        };
        var latencies = new List<double>();
        engine.Event += e =>
        {
            if (e is AudioEvent.Started s) lock (started) if (started.Add(s.Id)) Mark("début " + Plays[(int)s.Id - 1].Name);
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

        AudioRequest Request(ulong id) => new(id, tracks[Plays[id - 1].File], 0, Plays[id - 1].Name.ToLowerInvariant(), 10);

        logger.Start();
        Thread.Sleep(300);
        engine.SetVolume(1);
        engine.SetNormalization(false);
        engine.SetCrossfade(3, false);
        engine.Start(new AudioRequest(1, tracks[0], 0, "a", 10), 0, true);
        // Enregistrements lancés une fois la sortie de l'app ouverte (au démarrage de A, avant que son son n'arrive) :
        // la boucle d'un périphérique sans aucun flux de sortie ouvert ne rendait que du silence sur la machine de test.
        foreach (var r in recorders.ToList())
        {
            try { r.Start(); lines.Add("enregistrement " + r.Describe()); }
            catch (Exception e)
            {
                lines.Add($"      {r.Name} : impossible ({e.Message})");
                r.Dispose();
                recorders.Remove(r);
            }
        }
        if (recorders.Count == 0) { Volatile.Write(ref logging, false); lines.Add("ÉCHEC enregistrement impossible"); return false; }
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
            Mark("suivant"); engine.Start(Request(4), 0, true);
            Thread.Sleep(2500);
            // Fondu D → A (3 s) ; une seconde après son début, saut à 3 s : D doit se taire, A continuer à 3 s.
            engine.SetCrossfade(3, false);
            engine.SetNext(Request(5));
            flow = WaitStarted(5, 15);
        }
        if (flow)
        {
            Thread.Sleep(1000);
            Mark("saut fondu"); engine.Seek(3);
            Thread.Sleep(1500);
            // Fondu A → B ; une seconde après son début, « suivant » à la main → C : A et B doivent se taire.
            engine.SetNext(Request(6));
            flow = WaitStarted(6, 15);
        }
        if (flow)
        {
            Thread.Sleep(1000);
            Mark("suivant fondu"); engine.Start(Request(7), 0, true);
            Thread.Sleep(2000);
        }
        Mark("arrêt"); engine.Stop();
        Thread.Sleep(500);
        Volatile.Write(ref logging, false);
        lines.Add("sortie du moteur : " + engine.OutputKind);
        foreach (var r in recorders) r.Stop();
        if (!flow) { lines.Add("ÉCHEC scénario : le morceau suivant n'a pas démarré"); return false; }

        lock (latencies)
            if (latencies.Count > 0)
            {
                var sorted = latencies.OrderBy(v => v).ToList();
                lines.Add($"retard retiré de la position : {sorted[sorted.Count / 2] * 1000:0} ms (de {sorted[0] * 1000:0} à {sorted[^1] * 1000:0} ms)");
            }
        List<(string Name, double Time)> rawMarks;
        lock (markers) rawMarks = markers.ToList();
        List<(double Time, ulong Id, double Seconds)> rawLog;
        lock (positions) rawLog = positions.ToList();
        File.WriteAllLines(Path.Combine(workDir, "positions.txt"), rawLog.Select(p => FormattableString.Invariant($"{p.Time:0.000}\t{Plays[(int)p.Id - 1].Name}\t{p.Seconds:0.000}")));

        var ok = true;
        var first = true;
        foreach (var r in recorders)
        {
            var (samples, zero, packets) = r.Result();
            r.Dispose();
            var file = first ? "recording.wav" : "recording-cable.wav";
            using (var wav = new NAudio.Wave.WaveFileWriter(Path.Combine(workDir, file), NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(r.Rate, 1)))
                wav.WriteSamples(samples, 0, samples.Length);
            lines.Add("");
            lines.Add($"== {r.Name} ({samples.Length / (double)r.Rate:0.00} s, {packets} paquets{(r.Error != null ? ", interrompu : " + r.Error : "")}) → {file}");
            var marks = rawMarks.Select(m => new SoundCheck.Marker(m.Name, m.Time - zero)).ToList();
            var log = rawLog.Select(p => new SoundCheck.PositionSample(p.Time - zero, Plays[(int)p.Id - 1].File, p.Seconds)).ToList();
            if (first) lines.Add("repères : " + string.Join(", ", marks.Select(m => $"{m.Name} {m.Time:0.000} s")));
            var result = SoundCheck.Analyze(samples, r.Rate, marks, log);
            if (first)
            {
                // Le jugement : ce que Windows envoie à la carte son. Après le câble virtuel : pour information.
                lines.AddRange(result.Lines);
                ok &= result.Ok;
            }
            else lines.AddRange(result.Lines.Select(l => "      (info) " + l.Trim()));
            first = false;
        }

        // Clics : le son tel que BetterMusique l'a confié à Windows.
        float[] mixed;
        lock (sent) mixed = sent.ToArray();
        var (analyzed, clicks) = SoundCheck.ClicksBeforeWindows(mixed, Mixer.Rate);
        lines.Add("");
        lines.Add(!analyzed ? "ÉCHEC son envoyé par BetterMusique : non analysable"
            : clicks.Count == 0 ? "OK    aucun clic dans le son envoyé par BetterMusique à Windows"
            : "ÉCHEC clics dans le son envoyé par BetterMusique : " + string.Join(", ", clicks.Take(6).Select(c => $"×{c.Ratio:0} à {c.Time:0.000} s")));
        ok &= analyzed && clicks.Count == 0;
        using (var wav = new NAudio.Wave.WaveFileWriter(Path.Combine(workDir, "sent-by-app.wav"), NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(Mixer.Rate, 1)))
            wav.WriteSamples(mixed, 0, mixed.Length);
        return ok;
    }
#endif
}
