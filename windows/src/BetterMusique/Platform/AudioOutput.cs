using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Util;

namespace BetterMusique.Platform;

/// <summary>
/// Sortie son du mixeur. Sous Windows : WASAPI (session audio propre à BetterMusique, suit le périphérique par défaut :
/// casque branché, enceintes Bluetooth…). Sans carte son (ou hors Windows) : une horloge consomme le son en temps réel,
/// pour que la lecture avance quand même.
/// </summary>
public sealed class AudioOutput : IDisposable
{
    readonly Mixer mixer;
    readonly object gate = new();
    IOutput? output;
    bool running;
    bool disposed;
    /// <summary>Pertes de la sortie WASAPI récentes : au-delà de 3 en 20 s, on passe au secours (pas de boucle sans fin).</summary>
    readonly Queue<DateTime> losses = new();
    DateTime avoidWasapiUntil;
#if WINDOWS
    DeviceWatcher? watcher;
#endif

    public AudioOutput(Mixer mixer)
    {
        this.mixer = mixer;
#if WINDOWS
        try { watcher = new DeviceWatcher(() => ThreadPool.QueueUserWorkItem(_ => Restart())); }
        catch (Exception e) { Log.Write("audio : suivi des périphériques indisponible : " + e.Message); }
#endif
    }

    public bool IsRunning { get { lock (gate) return running; } }

    /// <summary>Nom de la sortie utilisée (autotest).</summary>
    public string Kind { get { lock (gate) return output?.Kind ?? "arrêtée"; } }

    public void Start()
    {
        lock (gate)
        {
            if (running || disposed) return;
            running = true;
            Open();
        }
    }

    /// <summary>Arrête la sortie (lecture en pause depuis un moment) : Windows peut alors mettre le PC en veille.</summary>
    public void Stop()
    {
        lock (gate)
        {
            if (!running) return;
            running = false;
            output?.Dispose();
            output = null;
        }
    }

    /// <summary>Le périphérique par défaut a changé ou a disparu : on rouvre la sortie.</summary>
    void Restart()
    {
        lock (gate)
        {
            if (!running || disposed) return;
            output?.Dispose();
            output = null;
            Open();
        }
    }

    /// <summary>La sortie s'est arrêtée toute seule (périphérique débranché, erreur) : on la rouvre.</summary>
    void Lost()
    {
        lock (gate)
        {
            var now = DateTime.UtcNow;
            losses.Enqueue(now);
            while (losses.Count > 0 && now - losses.Peek() > TimeSpan.FromSeconds(20)) losses.Dequeue();
            if (losses.Count >= 3)
            {
                avoidWasapiUntil = now.AddMinutes(1);
                losses.Clear();
                Log.Write("audio : WASAPI s'arrête sans cesse, secours pendant 1 min");
            }
        }
        try { Restart(); } catch (Exception e) { Log.Write("audio : " + e.Message); }
    }

    void Open()
    {
        IOutput? o = null;
#if WINDOWS
        if (!Muted)
        {
            Action lost = () => ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(400); Lost(); });
            if (DateTime.UtcNow >= avoidWasapiUntil)
            {
                try { o = new WasapiOutput(mixer, lost); }
                catch (Exception e) { Log.Write("audio : WASAPI indisponible (" + e.Message + "), essai avec WinMM"); }
            }
            if (o == null)
            {
                // Secours avec du vrai son : l'ancienne interface de Windows convertit elle-même le format.
                try { o = new WaveOutOutput(mixer, lost); }
                catch (Exception e) { Log.Write("audio : WinMM indisponible (" + e.Message + "), horloge de secours"); }
            }
        }
#endif
        o ??= new ClockOutput(mixer);
        Log.Write("audio : sortie " + o.Kind);
        mixer.OutputLatency = o.Latency;
        mixer.MeasuredLatency = o.MeasuredLatency;
        output = o;
    }

    /// <summary>BM_AUDIO_DEVICE=none : jamais de carte son (tests), seulement l'horloge.</summary>
    static bool Muted => Environment.GetEnvironmentVariable("BM_AUDIO_DEVICE") == "none";

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            running = false;
            output?.Dispose();
            output = null;
        }
#if WINDOWS
        watcher?.Dispose();
#endif
    }

    interface IOutput : IDisposable
    {
        double Latency { get; }
        /// <summary>Retard réel mesuré en continu, si la carte son sait le dire.</summary>
        Func<double>? MeasuredLatency => null;
        string Kind { get; }
    }

    /// <summary>Sans carte son : consomme le son au rythme de l'horloge, par blocs de 10 ms.</summary>
    sealed class ClockOutput : IOutput
    {
        readonly Thread thread;
        volatile bool stop;
        public double Latency => 0;
        public string Kind => "horloge (sans carte son)";

        public ClockOutput(Mixer mixer)
        {
            thread = new Thread(() =>
            {
                var buffer = new float[Mixer.Rate / 50 * Mixer.Channels];
                var clock = Stopwatch.StartNew();
                long done = 0;
                while (!stop)
                {
                    var due = (long)(clock.Elapsed.TotalSeconds * Mixer.Rate);
                    while (done + buffer.Length / Mixer.Channels <= due && !stop)
                    {
                        try { mixer.Read(buffer); }
                        catch (Exception e) { Log.Write("audio : " + e.Message); }
                        done += buffer.Length / Mixer.Channels;
                    }
                    Thread.Sleep(5);
                }
            }) { IsBackground = true, Name = "BetterMusique clock output", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public void Dispose()
        {
            stop = true;
            if (Thread.CurrentThread != thread) thread.Join(500);
        }
    }

#if WINDOWS
    /// <summary>WASAPI partagé, flottant 48 kHz stéréo (Windows convertit si la carte son est réglée autrement).</summary>
    sealed class WasapiOutput : IOutput
    {
        readonly NAudio.Wave.WasapiOut player;
        readonly NAudio.CoreAudioApi.MMDevice device;
        public double Latency { get; }
        public string Kind => "WASAPI : " + SafeName();

        public WasapiOutput(Mixer mixer, Action lost)
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            device = enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            const int latencyMs = 60;
            player = new NAudio.Wave.WasapiOut(device, NAudio.CoreAudioApi.AudioClientShareMode.Shared, true, latencyMs);
            var provider = new Provider(mixer);
            try { player.Init(provider); }
            catch
            {
                try { player.Dispose(); } catch { }
                try { device.Dispose(); } catch { }
                throw;
            }
            player.PlaybackStopped += (_, e) =>
            {
                if (e.Exception != null)
                {
                    Log.Write("audio : sortie interrompue : " + e.Exception.Message);
                    lost();
                }
            };
            player.Play();
            Latency = latencyMs / 1000.0;
            // Retard réel : son déjà confié à Windows mais pas encore joué (« padding » du tampon, relevé à chaque
            // remplissage) + retard propre de la chaîne (StreamLatency). La valeur fixe ne servait que d'estimation :
            // mesurée sur une vraie machine, l'annonce était ~85 ms en avance sur le son (paroles trop tôt).
            try
            {
                if (typeof(NAudio.Wave.WasapiOut).GetField("audioClient", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        ?.GetValue(player) is NAudio.CoreAudioApi.AudioClient client)
                {
                    provider.Client = client;
                    streamLatency = client.StreamLatency / 1e7;
                    Log.Write($"audio : retard de la chaîne {streamLatency * 1000:0} ms, tampon {client.BufferSize * 1000.0 / Mixer.Rate:0} ms");
                }
            }
            catch (Exception e) { Log.Write("audio : retard non mesurable (" + e.Message + ")"); }
            if (provider.Client != null) MeasuredLatency = () => provider.Queued() + streamLatency;
        }

        double streamLatency;
        public Func<double>? MeasuredLatency { get; }

        string SafeName()
        {
            try { return device.FriendlyName; } catch { return "?"; }
        }

        public void Dispose()
        {
            try { player.Stop(); } catch { }
            try { player.Dispose(); } catch { }
            try { device.Dispose(); } catch { }
        }

        internal sealed class Provider(Mixer mixer) : NAudio.Wave.IWaveProvider
        {
            public NAudio.Wave.WaveFormat WaveFormat { get; } = NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(Mixer.Rate, Mixer.Channels);

            /// <summary>Client WASAPI (pour lire le remplissage du tampon), si accessible.</summary>
            public NAudio.CoreAudioApi.AudioClient? Client;
            long stampTicks;
            long queuedFrames;

            /// <summary>Son mixé pas encore joué, maintenant (secondes) : en attente au dernier remplissage, moins le temps écoulé.</summary>
            public double Queued()
            {
                var ticks = Interlocked.Read(ref stampTicks);
                if (ticks == 0) return 0;
                var elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - ticks) / (double)System.Diagnostics.Stopwatch.Frequency;
                return Math.Max(0, Interlocked.Read(ref queuedFrames) / (double)Mixer.Rate - elapsed);
            }

            public int Read(byte[] buffer, int offset, int count)
            {
                if (Client is { } c)
                {
                    // Appelé juste avant d'ajouter ces images derrière celles qui attendent déjà dans le tampon.
                    try
                    {
                        var padding = c.CurrentPadding;
                        Interlocked.Exchange(ref queuedFrames, padding + count / (4 * Mixer.Channels));
                        Interlocked.Exchange(ref stampTicks, System.Diagnostics.Stopwatch.GetTimestamp());
                    }
                    catch { Client = null; }
                }
                var usable = count - count % (4 * Mixer.Channels);
                try { mixer.Read(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, usable))); }
                catch (Exception e) { Log.Write("audio : " + e.Message); Array.Clear(buffer, offset, usable); }
                if (usable < count) Array.Clear(buffer, offset + usable, count - usable);
                return count;
            }
        }
    }

    /// <summary>Secours : WinMM (waveOut), périphérique par défaut de Windows.</summary>
    sealed class WaveOutOutput : IOutput
    {
        readonly NAudio.Wave.WaveOutEvent player;
        public double Latency { get; }
        public string Kind => "WinMM";

        public WaveOutOutput(Mixer mixer, Action lost)
        {
            player = new NAudio.Wave.WaveOutEvent { DesiredLatency = 120, NumberOfBuffers = 3 };
            try { player.Init(new WasapiOutput.Provider(mixer)); }
            catch
            {
                // Libéré tout de suite (et pas par le ramasse-miettes, plus tard, sur un autre fil).
                try { player.Dispose(); } catch { }
                GC.SuppressFinalize(player);
                throw;
            }
            player.PlaybackStopped += (_, e) => { if (e.Exception != null) { Log.Write("audio : WinMM interrompu : " + e.Exception.Message); lost(); } };
            player.Play();
            Latency = 0.12;
        }

        public void Dispose()
        {
            try { player.Stop(); } catch { }
            try { player.Dispose(); } catch { }
        }
    }

    /// <summary>Prévient quand le périphérique audio par défaut change (casque branché, Bluetooth…).</summary>
    sealed class DeviceWatcher : NAudio.CoreAudioApi.Interfaces.IMMNotificationClient, IDisposable
    {
        readonly NAudio.CoreAudioApi.MMDeviceEnumerator enumerator = new();
        readonly Action changed;
        DateTime last;

        public DeviceWatcher(Action changed)
        {
            this.changed = changed;
            enumerator.RegisterEndpointNotificationCallback(this);
        }

        public void OnDefaultDeviceChanged(NAudio.CoreAudioApi.DataFlow flow, NAudio.CoreAudioApi.Role role, string defaultDeviceId)
        {
            if (flow != NAudio.CoreAudioApi.DataFlow.Render || role != NAudio.CoreAudioApi.Role.Multimedia) return;
            // Windows envoie souvent plusieurs notifications d'affilée.
            if ((DateTime.UtcNow - last).TotalMilliseconds < 200) return;
            last = DateTime.UtcNow;
            try { changed(); } catch { }
        }

        public void OnDeviceStateChanged(string deviceId, NAudio.CoreAudioApi.DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, NAudio.CoreAudioApi.PropertyKey key) { }

        public void Dispose()
        {
            try { enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
            enumerator.Dispose();
        }
    }
#endif
}
