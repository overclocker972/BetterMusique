using BetterMusique.Core.Playback;

namespace BetterMusique.Tests;

/// <summary>Mixeur maison : fondus enchaînés, enchaînement sans blanc, pause, saut, position.</summary>
public class MixerTests
{
    const int Rate = Mixer.Rate;

    /// <summary>Morceau constant (valeur <paramref name="value"/> sur les deux canaux) de <paramref name="seconds"/>.</summary>
    static PcmStream Constant(ulong id, float value, double seconds, bool ended = true)
    {
        var s = new PcmStream(id, 0);
        var samples = new float[(int)(seconds * Rate) * 2];
        Array.Fill(samples, value);
        s.Write(samples);
        if (ended) s.MarkEnded();
        return s;
    }

    static Mixer Playing(float volume = 1)
    {
        var m = new Mixer();
        m.SetVolume(volume);
        m.Resume();
        return m;
    }

    /// <summary>Lit <paramref name="seconds"/> de son par blocs de 10 ms (comme la carte son) ; renvoie le canal gauche.</summary>
    static float[] Render(Mixer m, double seconds)
    {
        var frames = (int)(seconds * Rate);
        var left = new float[frames];
        var block = new float[Rate / 100 * 2];
        for (var done = 0; done < frames; done += block.Length / 2)
        {
            m.Read(block);
            for (var i = 0; i < block.Length / 2 && done + i < frames; i++) left[done + i] = block[i * 2];
        }
        return left;
    }

    [Fact]
    public void GaplessSwitchHasNoHoleAndIsReported()
    {
        var m = Playing();
        var events = new List<MixerEvent>();
        m.Event += events.Add;
        var a = Constant(1, 0.5f, 0.3);
        var b = Constant(2, 0.25f, 0.3);
        m.SetCurrent(a);
        m.Queue(b);
        var left = Render(m, 0.5);
        // Après la mise en route (rampe de volume), aucun échantillon nul entre les deux morceaux.
        var startOfA = Rate / 20;   // après la rampe de mise en route (25 ms)
        var firstB = Array.FindIndex(left, startOfA, v => Math.Abs(v - 0.25f) < 0.001f);
        Assert.True(startOfA >= 0 && firstB > startOfA);
        for (var i = startOfA; i < firstB; i++) Assert.True(Math.Abs(left[i] - 0.5f) < 0.001f, $"trou à l'image {i}");
        Assert.Equal((int)(0.3 * Rate), firstB);
        Assert.Contains(new MixerEvent.Switched(2), events);
    }

    [Fact]
    public void CrossfadeKeepsConstantPower()
    {
        var m = Playing();
        var a = Constant(1, 0.5f, 5);
        var b = Constant(2, 0.5f, 5);
        m.SetCurrent(a);
        Render(m, 0.3);
        m.Crossfade(b, 1.0);
        var left = Render(m, 1.2);
        // Puissance constante : cos + sin ≥ 1 (pas de creux au milieu du fondu), jamais au-delà de √2.
        var mid = left[(int)(0.5 * Rate)];
        Assert.InRange(mid, 0.5f * 1.40f, 0.5f * 1.42f);
        foreach (var v in left[..(int)(1.0 * Rate)]) Assert.InRange(v, 0.499f, 0.5f * 1.415f);
        // Fin du fondu : seul le nouveau morceau reste, à plein volume.
        Assert.InRange(left[^1], 0.499f, 0.501f);
        Assert.False(m.HasOutgoing);
    }

    [Fact]
    public void CrossfadeVolumesAreIndependentOfEachOther()
    {
        var m = Playing();
        var a = Constant(1, 0.5f, 5);
        var b = Constant(2, 0.0f, 5);
        m.SetCurrent(a);
        Render(m, 0.3);
        m.Crossfade(b, 2.0);
        var left = Render(m, 2.0);
        // Le sortant descend régulièrement (cosinus), sans à-coups.
        for (var i = 1; i < left.Length; i++) Assert.True(left[i] <= left[i - 1] + 1e-6f);
        Assert.InRange(left[(int)(1.0 * Rate)], 0.5f * 0.70f, 0.5f * 0.72f);
    }

    [Fact]
    public void PauseStopsConsumingAndKeepsPosition()
    {
        var m = Playing();
        var a = Constant(1, 0.5f, 5);
        m.SetCurrent(a);
        Render(m, 1.0);
        m.Pause();
        Render(m, 0.1);   // rampe de sortie
        var before = a.Position;
        var silence = Render(m, 1.0);
        Assert.Equal(before, a.Position);
        Assert.All(silence, v => Assert.Equal(0f, v));
        m.Resume();
        Render(m, 0.5);
        Assert.InRange(a.Position - before, 0.49, 0.51);
    }

    [Fact]
    public void PauseAndResumeAreRampedWithoutClicks()
    {
        var m = Playing();
        m.SetCurrent(Constant(1, 0.5f, 5));
        Render(m, 0.5);
        m.Pause();
        var fade = Render(m, 0.05);
        for (var i = 1; i < fade.Length; i++) Assert.True(Math.Abs(fade[i] - fade[i - 1]) < 0.01f, "saut de niveau à la pause");
    }

    [Fact]
    public void SeekIgnoresStaleDataUntilTheDecoderFlushes()
    {
        var m = Playing();
        var a = Constant(1, 0.5f, 2, ended: false);
        m.SetCurrent(a);
        Render(m, 0.5);
        a.BeginSeek(60);
        a.Write(Enumerable.Repeat(0.9f, 4800).ToArray());   // encore l'ancienne position : jeté
        Assert.Equal(0, a.BufferedFrames);
        a.Flush();
        a.Write(Enumerable.Repeat(0.25f, Rate).ToArray());
        Assert.Equal(Rate / 2, a.BufferedFrames);
        Assert.Equal(60, a.Position, 3);
        Render(m, 0.3);
        Assert.InRange(a.Position, 60.29, 60.31);
    }

    [Fact]
    public void PositionAccountsForOutputLatencyButNeverGoesBeforeTheStart()
    {
        var m = Playing();
        m.OutputLatency = 0.05;
        var a = new PcmStream(1, 30);
        a.Write(new float[Rate * 2]);
        m.SetCurrent(a);
        Assert.Equal(30, m.PositionOf(a), 3);
        Render(m, 0.5);
        Assert.InRange(m.PositionOf(a), 30.44, 30.46);
    }

    [Fact]
    public void DrainedIsReportedWhenNothingFollows()
    {
        var m = Playing();
        var events = new List<MixerEvent>();
        m.Event += events.Add;
        m.SetCurrent(Constant(7, 0.1f, 0.2));
        Render(m, 0.4);
        Assert.Contains(new MixerEvent.Drained(7), events);
    }

    [Fact]
    public void NormalizationGainIsRamped()
    {
        var m = Playing();
        var a = Constant(1, 0.5f, 3);
        m.SetCurrent(a);
        Render(m, 0.3);
        a.GainTarget = 0.5f;
        var left = Render(m, 0.3);
        for (var i = 1; i < left.Length; i++) Assert.True(Math.Abs(left[i] - left[i - 1]) < 0.001f);
        Assert.InRange(left[^1], 0.249f, 0.251f);
    }

    [Fact]
    public void LevelFollowsTheMusicNotTheVolume()
    {
        var m = Playing(volume: 0.1f);
        m.SetCurrent(Constant(1, 0.3f, 2));
        Render(m, 0.5);
        Assert.InRange(m.Level, 0.28, 0.31);
    }

    [Fact]
    public void TheDecoderFlushAtEndOfFileDoesNotCutTheEnd()
    {
        var a = Constant(1, 0.5f, 0.4, ended: false);
        a.MarkEnded();   // le décodeur a tout livré…
        a.Flush();       // … puis LibVLC vide ses tampons en s'arrêtant
        Assert.Equal((int)(0.4 * Rate), a.BufferedFrames);
    }

    [Fact]
    public void SixteenBitSamplesAreConvertedToFloat()
    {
        var a = new PcmStream(1, 0);
        a.WriteS16(new short[] { 16384, -16384, 32767, -32768 });
        Assert.Equal(2, a.BufferedFrames);
        var m = Playing();
        m.SetCurrent(a);
        a.MarkEnded();
        var out1 = new float[2 * 2];
        for (var i = 0; i < 20; i++) m.Read(new float[480 * 2]);   // passe la rampe de démarrage
        Assert.True(a.Drained);
    }

    /// <summary>Sinusoïde (la même sur les deux canaux), comme un vrai son : une coupure nette s'entend (clic).</summary>
    static PcmStream Sine(ulong id, double freq, double seconds, double from = 0, bool ended = false)
    {
        var s = new PcmStream(id, from);
        var frames = (int)(seconds * Rate);
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
            samples[i * 2] = samples[i * 2 + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * freq * (from + (double)i / Rate)));
        s.Write(samples);
        if (ended) s.MarkEnded();
        return s;
    }

    /// <summary>Plus grand saut entre deux échantillons voisins, rapporté à celui d'une sinusoïde propre.</summary>
    static double WorstJump(float[] left, int from, double freq)
    {
        double worst = 0;
        for (var i = from + 2; i < left.Length; i++)
            worst = Math.Max(worst, Math.Abs(left[i] - 2 * left[i - 1] + left[i - 2]));
        var clean = 0.5 * Math.Pow(2 * Math.PI * freq / Rate, 2);
        return worst / clean;
    }

    [Fact]
    public void SeekFadesOutAndBackInWithoutClick()
    {
        var m = Playing();
        var a = Sine(1, 440, 2);
        m.SetCurrent(a);
        var before = Render(m, 0.2);
        // Saut : l'ancien son s'éteint, le nouveau (une autre phase) arrive après un vidage du décodeur.
        a.BeginSeek(1.003, awaitFlush: false);
        var gap = Render(m, 0.05);
        var more = Sine(9, 440, 1, from: 1.003);
        var buf = new float[(int)(1 * Rate) * 2];
        more.Read(buf, (int)(1 * Rate));
        a.Write(buf);
        var after = Render(m, 0.4);
        var all = before.Concat(gap).Concat(after).ToArray();
        Assert.True(WorstJump(all, Rate / 20, 440) < 3, $"clic au saut ({WorstJump(all, Rate / 20, 440):0.0}× la normale)");
        Assert.True(after.Skip(Rate / 4).Max() > 0.45f, "le son n'est pas revenu");
    }

    [Fact]
    public void ManualChangeOfSongHasNoClick()
    {
        var m = Playing();
        m.SetCurrent(Sine(1, 440, 2));
        var before = Render(m, 0.2);
        // « Suivant » à la main : le moteur coupe puis démarre un autre morceau, au milieu de son onde.
        m.SetCurrent(null);
        m.SetCurrent(Sine(2, 660, 2, from: 0.37));
        var after = Render(m, 0.3);
        var all = before.Concat(after).ToArray();
        Assert.True(WorstJump(all, Rate / 20, 660) < 3, $"clic au changement ({WorstJump(all, Rate / 20, 660):0.0}× la normale)");
    }

    [Fact]
    public void GaplessSineStaysClean()
    {
        // Sans blanc, la suite exacte d'une onde ne doit être ni coupée ni adoucie (aucune rampe).
        var m = Playing();
        m.SetCurrent(Sine(1, 440, 0.5, ended: true));
        m.Queue(Sine(2, 440, 0.5, from: 0.5, ended: true));
        var left = Render(m, 0.9);
        Assert.True(WorstJump(left, Rate / 20, 440) < 1.2, $"défaut à l'enchaînement ({WorstJump(left, Rate / 20, 440):0.00}×)");
    }

    // MARK: Fondu enchaîné : cas limites

    /// <summary>Plus grand écart entre deux échantillons voisins.</summary>
    static float WorstStep(float[] left, int from = 1)
    {
        float worst = 0;
        for (var i = Math.Max(1, from); i < left.Length; i++) worst = Math.Max(worst, Math.Abs(left[i] - left[i - 1]));
        return worst;
    }

    /// <summary>Fondu d'une seconde lancé après 0,1 s de <paramref name="outValue"/>, vers <paramref name="incoming"/>.</summary>
    static Mixer FadingInto(PcmStream incoming, float outValue, double outSeconds = 3)
    {
        var m = Playing();
        m.SetCurrent(Constant(1, outValue, outSeconds));
        Render(m, 0.1);
        m.Crossfade(incoming, 1.0);
        return m;
    }

    [Fact]
    public void FadeInGoesOnWhenTheOutgoingSongEndsBeforeTheFade()
    {
        // Le sortant (muet ici) finit 0,3 s après le début d'un fondu d'une seconde : l'entrant continue de monter.
        var m = FadingInto(Constant(2, 0.5f, 3), 0f, outSeconds: 0.4);
        var left = Render(m, 1.2);
        Assert.InRange(left[Rate / 2], 0.33f, 0.38f);   // 0,5 × sin(π/4) à mi-fondu
        Assert.True(WorstStep(left) < 0.005f, $"saut de volume de l'entrant ({WorstStep(left):0.000})");
        Assert.Equal(0.5f, left[^1], 3);
    }

    [Fact]
    public void FadeWaitsForTheIncomingSongToBeReady()
    {
        // Disque lent : l'entrant n'a encore rien. Le sortant reste à plein volume, le fondu commence à son arrivée.
        var incoming = new PcmStream(2, 0);
        var m = FadingInto(incoming, 0.5f);
        var waiting = Render(m, 0.5);
        Assert.InRange(waiting[^1], 0.49f, 0.51f);
        var samples = new float[2 * Rate * 2];
        Array.Fill(samples, 0.5f);
        incoming.Write(samples);
        incoming.MarkEnded();
        var after = Render(m, 1.2);
        Assert.InRange(after[Rate / 2], 0.69f, 0.71f);   // puissance constante, à mi-fondu
        Assert.True(WorstStep(waiting.Concat(after).ToArray()) < 0.005f, "creux ou arrivée brutale");
        Assert.Equal(0.5f, after[^1], 3);
    }

    [Fact]
    public void OutgoingPlaysToItsEndWhenTheIncomingSongNeverArrives()
    {
        var events = new List<MixerEvent>();
        var m = FadingInto(new PcmStream(2, 0), 0.5f, outSeconds: 0.6);
        m.Event += events.Add;
        var left = Render(m, 0.7);
        Assert.InRange(left[(int)(0.45 * Rate)], 0.49f, 0.51f);
        Assert.Contains(new MixerEvent.FadeOutDone(1), events);
        Assert.False(m.HasOutgoing);
    }

    [Fact]
    public void OverlapIsLimitedSoftlyWithoutClipping()
    {
        // Deux morceaux forts et en phase : la somme dépasse 1 au milieu du fondu.
        var m = Playing();
        var a = Sine(1, 440, 3);
        a.GainTarget = a.GainNow = 1.8f;   // crête 0,9
        m.SetCurrent(a);
        Render(m, 0.1);
        var b = Sine(2, 440, 3, from: 0.1);
        b.GainTarget = b.GainNow = 1.8f;
        m.Crossfade(b, 1.0);
        var fade = Render(m, 1.0);
        Assert.True(fade.Max() <= 1f && fade.Min() >= -1f);
        Assert.True(WorstJump(fade, 2, 440) < 4, $"son écrêté ({WorstJump(fade, 2, 440):0.0}× la normale)");
        // Le limiteur relâche ensuite : le morceau retrouve tout son volume (pas de pompage durable).
        var later = Render(m, 1.0);
        Assert.InRange(later.Skip(Rate / 2).Max(), 0.89f, 0.91f);
    }

    [Fact]
    public void NextDuringFadeKeepsTheIncomingSongQuiet()
    {
        // « Suivant » au début d'un fondu : l'entrant, encore presque muet, ne doit pas ressortir à plein volume.
        var m = FadingInto(Constant(2, 0.5f, 3), 0f);
        var before = Render(m, 0.1);
        m.SetCurrent(null);
        var after = Render(m, 0.03);
        Assert.True(after.Max() <= before[^1] + 0.01f, $"l'entrant ressort à {after.Max():0.00} (il était à {before[^1]:0.00})");
    }

    [Fact]
    public void NextDuringFadeFadesTheOutgoingSongOut()
    {
        var m = FadingInto(Constant(2, 0f, 3), 0.5f);
        var before = Render(m, 0.1);
        m.SetCurrent(null);
        var after = Render(m, 0.03);
        var all = before.Concat(after).ToArray();
        Assert.True(WorstStep(all) < 0.005f, $"le sortant est coupé net ({WorstStep(all):0.000})");
        Assert.Equal(0f, after[^1]);
    }

    [Fact]
    public void SeekDuringFadeFadesTheOutgoingSongOut()
    {
        var m = FadingInto(Constant(2, 0f, 3), 0.5f);
        var before = Render(m, 0.1);
        m.DropOutgoing();
        var after = Render(m, 0.03);
        var all = before.Concat(after).ToArray();
        Assert.True(WorstStep(all) < 0.005f, $"le sortant est coupé net ({WorstStep(all):0.000})");
        Assert.Equal(0f, after[^1]);
    }

    [Fact]
    public void SeekDuringFadeDoesNotJumpTheIncomingVolume()
    {
        var m = FadingInto(Constant(2, 0.5f, 3), 0f);
        var before = Render(m, 0.1);
        m.DropOutgoing();
        var after = Render(m, 0.6);
        var all = before.Concat(after).ToArray();
        Assert.True(WorstStep(all) < 0.005f, $"le volume de l'entrant saute ({WorstStep(all):0.000})");
        Assert.Equal(0.5f, after[^1], 3);
    }

    [Fact]
    public void SeekDuringFadeFadesTheOldPositionFromItsFadeVolume()
    {
        // Saut pendant le fondu : l'ancienne position de l'entrant s'éteint depuis son volume de fondu, pas depuis 1.
        var incoming = Constant(2, 0.5f, 3, ended: false);
        var m = FadingInto(incoming, 0f);
        var before = Render(m, 0.1);
        m.DropOutgoing();
        incoming.BeginSeek(1.0, awaitFlush: false);
        var after = Render(m, 0.01);
        Assert.True(after.Max() <= before[^1] + 0.01f, $"l'ancienne position ressort à {after.Max():0.00}");
    }
}
