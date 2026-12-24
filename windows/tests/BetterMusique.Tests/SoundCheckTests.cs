using BetterMusique.Core.Playback;

namespace BetterMusique.Tests;

/// <summary>
/// L'analyse de l'enregistrement de la machine Windows (« --audiotest ») : le scénario est rejoué ici dans le vrai
/// mixeur, sans carte son. Bon son → tout est OK ; un clic ajouté exprès → il est trouvé.
/// </summary>
public class SoundCheckTests
{
    const int Rate = Mixer.Rate;

    static float[] Decode(byte[] wav, double from = 0)
    {
        var frames = (wav.Length - 44) / 4;
        var skip = (int)(from * Rate);
        var f = new float[(frames - skip) * 2];
        for (var i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(wav, 44 + (skip * 2 + i) * 2) / 32768f;
        return f;
    }

    static PcmStream Track(int track, double from = 0, ulong? id = null)
    {
        var s = new PcmStream(id ?? (ulong)track + 1, from);
        s.Write(Decode(SoundCheck.TestTrackWav(track), from));
        s.MarkEnded();
        return s;
    }

    /// <summary>Le scénario du test Windows, au mixeur seul (blocs de 10 ms comme une carte son).</summary>
    static (float[] Mono, List<SoundCheck.Marker> Markers, List<SoundCheck.PositionSample> Positions) Scenario(bool dropOnSeek = true)
    {
        var m = new Mixer();
        m.SetVolume(1);
        m.Resume();
        var mono = new List<float>();
        var markers = new List<SoundCheck.Marker>();
        var positions = new List<SoundCheck.PositionSample>();
        var block = new float[Rate / 100 * 2];
        PcmStream cur = Track(0);
        var current = 0;
        m.SetCurrent(cur);
        double t = 0;
        void Run(double seconds, Func<bool>? until = null)
        {
            var end = t + seconds;
            while (t < end && !(until?.Invoke() ?? false))
            {
                m.Read(block);
                for (var i = 0; i < block.Length; i += 2) mono.Add(block[i]);
                t += 0.01;
                positions.Add(new(t, current, m.PositionOf(cur)));
            }
        }
        Run(0.3);
        Run(20, () => cur.Position >= 7);
        var b = Track(1);
        m.Crossfade(b, 3);
        cur = b; current = 1;
        var c = Track(2);
        m.Queue(c);
        m.Event += e => { if (e is MixerEvent.Switched { Id: 3 }) { current = 2; cur = c; } };
        Run(20, () => current == 2);
        Run(2);
        markers.Add(new("pause", t)); m.Pause(); Run(1);
        markers.Add(new("reprise", t)); m.Resume(); Run(1.5);
        // Saut à 7 s : la réserve est vidée, le décodeur renvoie le son à partir de 7 s un peu plus tard.
        markers.Add(new("saut", t)); c.BeginSeek(7, awaitFlush: false); Run(0.12);
        c.Write(Decode(SoundCheck.TestTrackWav(2), 7)); c.MarkEnded(); Run(2);
        // « Suivant » à la main.
        markers.Add(new("suivant", t));
        m.SetCurrent(null);
        var d = Track(3);
        m.SetCurrent(d);
        cur = d; current = 3;
        Run(2.5);
        // Fondu D → A ; une seconde après, saut à 3 s (comme VlcEngine.Seek : le morceau sortant est lâché).
        Run(20, () => d.Position >= 7);
        var a2 = Track(0, id: 5);
        m.Crossfade(a2, 3);
        cur = a2; current = 0;
        Run(1);
        markers.Add(new("saut fondu", t)); if (dropOnSeek) m.DropOutgoing();
        a2.BeginSeek(3, awaitFlush: false); Run(0.12);
        a2.Write(Decode(SoundCheck.TestTrackWav(0), 3)); a2.MarkEnded(); Run(1.5);
        // Fondu A → B ; une seconde après, « suivant » à la main → C.
        Run(20, () => a2.Position >= 7);
        var b2 = Track(1, id: 6);
        m.Crossfade(b2, 3);
        cur = b2; current = 1;
        Run(1);
        markers.Add(new("suivant fondu", t));
        m.SetCurrent(null);
        var c2 = Track(2, id: 7);
        m.SetCurrent(c2);
        cur = c2; current = 2;
        Run(2);
        markers.Add(new("arrêt", t)); m.Pause(); Run(0.5);
        return (mono.ToArray(), markers, positions);
    }

    [Fact]
    public void TestTracksStepOneNotePerSecond()
    {
        var wav = SoundCheck.TestTrackWav(0);
        Assert.Equal(44 + Rate * 10 * 4, wav.Length);
    }

    [Fact]
    public void CleanPlaybackPassesEveryCheck()
    {
        var (mono, markers, positions) = Scenario();
        var r = SoundCheck.Analyze(mono, Rate, markers, positions);
        Assert.True(r.Ok, string.Join("\n", r.Lines));
        Assert.Contains(r.Lines, l => l.StartsWith("OK    fondu enchaîné"));
        Assert.Contains(r.Lines, l => l.StartsWith("OK    position annoncée"));
        Assert.Contains(r.Lines, l => l.StartsWith("OK    saut pendant un fondu"));
        Assert.Contains(r.Lines, l => l.StartsWith("OK    « suivant » pendant un fondu"));
    }

    [Fact]
    public void FadeLeftRunningAfterASeekIsCaught()
    {
        var (mono, markers, positions) = Scenario(dropOnSeek: false);
        var r = SoundCheck.Analyze(mono, Rate, markers, positions);
        Assert.Contains(r.Lines, l => l.StartsWith("ÉCHEC saut pendant un fondu"));
    }

    [Fact]
    public void ClickAndLateAudioAreCaught()
    {
        var (mono, markers, positions) = Scenario();
        mono[(int)(5.5 * Rate)] += 0.6f;   // un clic
        // Son entendu 150 ms après la position annoncée (comme un retard de carte son non compté).
        var late = positions.Select(p => p with { Time = p.Time - 0.15 }).ToList();
        var r = SoundCheck.Analyze(mono, Rate, markers, late);
        Assert.Contains(r.Lines, l => l.StartsWith("ÉCHEC aucun clic"));
        Assert.Contains(r.Lines, l => l.StartsWith("ÉCHEC position annoncée"));
    }
}
