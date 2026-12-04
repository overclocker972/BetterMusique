using BetterMusique.Core.Model;
using BetterMusique.Core.Util;

namespace BetterMusique.Core.Playback;

/// <summary>
/// Normalisation du volume : niveau moyen d'un morceau (RMS par blocs de 400 ms, blocs silencieux ignorés)
/// et gain qui l'amène au niveau cible, sans saturer.
/// </summary>
public static class LoudnessMath
{
    public const float TargetDb = -14;

    public sealed record Measure(float LoudnessDb, float Peak)
    {
        public float GainDb
        {
            get
            {
                var wanted = TargetDb - LoudnessDb;
                // Pas plus que ce que permet la crête (+1 dB).
                var headroom = Peak > 0 ? -20 * MathF.Log10(Peak) + 1 : 12;
                return Math.Max(-12, Math.Min(8, Math.Min(wanted, headroom)));
            }
        }
    }

    /// <summary>Mesure à partir d'échantillons float (entrelacés) lus bloc par bloc.</summary>
    public sealed class Accumulator(int sampleRate, int channels)
    {
        readonly int block = Math.Max(1, (int)(sampleRate * 0.4)) * channels;
        double sumMs, current;
        int count, filled;
        float peak;

        public void Add(ReadOnlySpan<float> samples)
        {
            foreach (var s in samples)
            {
                var a = Math.Abs(s);
                if (a > peak) peak = a;
                current += s * s;
                if (++filled == block) Flush();
            }
        }

        void Flush()
        {
            var ms = current / Math.Max(1, filled);
            // Porte : on ignore les blocs sous -50 dBFS (silences, fondus).
            if (ms > 1e-5) { sumMs += ms; count++; }
            current = 0; filled = 0;
        }

        public Measure Result()
        {
            if (filled > 0) Flush();
            if (count == 0) return new Measure(TargetDb, peak);
            return new Measure((float)(10 * Math.Log10(sumMs / count)), peak);
        }
    }
}

/// <summary>Analyse d'un fichier (fournie par l'app : décodage Windows Media Foundation).</summary>
public interface ILoudnessAnalyzer
{
    LoudnessMath.Measure? Analyze(string fullPath);
}

/// <summary>Cache des mesures (loudness-cache.json), clé = chemin + taille + date.</summary>
public sealed class LoudnessStore
{
    readonly Dictionary<string, LoudnessMath.Measure> cache;
    readonly HashSet<string> inFlight = new();
    readonly string url;
    readonly ILoudnessAnalyzer? analyzer;
    CancellationTokenSource? saveTask;

    public LoudnessStore(ILoudnessAnalyzer? analyzer, string? url = null)
    {
        this.analyzer = analyzer;
        this.url = url ?? AppPaths.LoudnessCache;
        cache = Json.TryRead<Dictionary<string, LoudnessMath.Measure>>(this.url) ?? new();
    }

    public static string Key(Track t) => $"{t.Path}#{t.FileSize}#{new DateTimeOffset(t.Modified).ToUnixTimeSeconds()}";

    public float? Gain(Track t) => cache.TryGetValue(Key(t), out var m) ? m.GainDb : null;

    /// <summary>Lance l'analyse si besoin ; <paramref name="done"/> reçoit le gain (sur le fil de l'interface).</summary>
    public void Request(Track t, string root, Action<float> done)
    {
        var key = Key(t);
        if (cache.TryGetValue(key, out var m)) { done(m.GainDb); return; }
        if (analyzer == null || !inFlight.Add(key)) return;
        var path = t.FullPath(root);
        _ = Task.Run(() =>
        {
            LoudnessMath.Measure? result = null;
            try { result = analyzer.Analyze(path); } catch { }
            Ui.Post(() =>
            {
                inFlight.Remove(key);
                if (result == null) return;
                cache[key] = result;
                ScheduleSave();
                done(result.GainDb);
            });
        });
    }

    void ScheduleSave()
    {
        saveTask?.Cancel();
        saveTask = Ui.After(TimeSpan.FromSeconds(2), () =>
        {
            if (cache.Count > 20_000) cache.Clear();
            var data = Json.Serialize(cache, false);
            var seq = JsonWriter.NextSequence();
            _ = Task.Run(() => JsonWriter.Shared.WriteAsync(data, url, seq));
        });
    }
}
