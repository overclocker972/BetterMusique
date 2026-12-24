namespace BetterMusique.Core.Playback;

/// <summary>
/// Analyse d'un enregistrement de ce qui sort vraiment de la carte son (test « --audiotest » sur une machine Windows
/// avec carte son virtuelle). Les morceaux de test sont des notes qui montent d'un cran chaque seconde : en écoutant
/// l'enregistrement on sait quel morceau joue, à quelle seconde du fichier, et à quel volume. On en déduit le décalage
/// entre la position annoncée (celle des paroles) et le son entendu, la forme des fondus, les blancs et les clics.
/// </summary>
public static class SoundCheck
{
    public const int Segments = 10;
    public const double SegmentStep = 25;

    /// <summary>Note de départ de chaque morceau de test (bandes séparées : on les distingue même superposés).</summary>
    public static double BaseFrequency(int track) => 300 + 300 * track;

    public static double Frequency(int track, int segment) => BaseFrequency(track) + SegmentStep * segment;

    /// <summary>Morceau de test : 10 s, une note par seconde (phase continue), amplitude 0,5, PCM 16 bits stéréo.</summary>
    public static byte[] TestTrackWav(int track, int rate = 48000)
    {
        var frames = rate * Segments;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var data = frames * 4;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        double phase = 0;
        for (var n = 0; n < frames; n++)
        {
            var f = Frequency(track, Math.Min(Segments - 1, n / rate));
            var v = (short)Math.Round(0.5 * Math.Sin(phase) * short.MaxValue);
            phase += 2 * Math.PI * f / rate;
            if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
            w.Write(v); w.Write(v);
        }
        return ms.ToArray();
    }

    /// <summary>Ce qui s'est passé pendant l'enregistrement (temps en secondes depuis le début de l'enregistrement).</summary>
    public sealed record Marker(string Name, double Time);

    /// <summary>Position annoncée par le moteur à un instant donné (ce qu'utilisent les paroles).</summary>
    public sealed record PositionSample(double Time, int Track, double Seconds);

    public sealed class Result
    {
        public List<string> Lines { get; } = new();
        public bool Ok { get; set; } = true;

        public void Check(string name, string? error, string detail)
        {
            Lines.Add((error == null ? "OK    " : "ÉCHEC ") + name + (error == null ? "" : " : " + error));
            if (detail.Length > 0) Lines.Add("      " + detail);
            if (error != null) Ok = false;
        }
    }

    /// <summary>
    /// Scénario joué : A (fondu 3 s) → B (sans blanc) → C ; pause 1 s ; reprise ; saut à 7 s ; « suivant » à la main → D ;
    /// fondu D → A, saut à 3 s en plein fondu ; fondu A → B, « suivant » à la main en plein fondu → C.
    /// </summary>
    public static Result Analyze(float[] mono, int rate, IReadOnlyList<Marker> markers, IReadOnlyList<PositionSample> positions)
    {
        var r = new Result();
        double M(string name) => markers.FirstOrDefault(m => m.Name == name)?.Time ?? double.NaN;
        var a = new Analyzer(mono, rate);

        // Niveau normal : morceau A bien installé.
        var onsetA = a.Onset(0, 0, 3);
        if (double.IsNaN(onsetA)) { r.Check("son enregistré", "aucun son du morceau A dans l'enregistrement", ""); return r; }
        var level = a.Median(0, onsetA + 1.5, onsetA + 4.5);
        r.Check("son enregistré", level > 0.05 ? null : $"niveau trop faible ({level:0.000})", $"niveau du morceau A : {level:0.000} (fichier : 0,5)");
        if (level <= 0.05) return r;

        // 1. Position annoncée (paroles) contre son entendu : à chaque changement de note, le fichier est à une seconde ronde.
        var errors = new List<(double Time, int Track, double Error)>();
        for (var t = 0; t < 4; t++)
            foreach (var (time, filePos) in a.Boundaries(t, level))
                if (Interpolate(positions, t, time) is { } announced) errors.Add((time, t, announced - filePos));
        if (errors.Count < 6) r.Check("position annoncée = son entendu (paroles)", $"trop peu de repères ({errors.Count})", "");
        else
        {
            var sorted = errors.Select(e => e.Error).OrderBy(x => x).ToList();
            var median = sorted[sorted.Count / 2];
            var worst = errors.MaxBy(e => Math.Abs(e.Error - median));
            var spread = Math.Abs(worst.Error - median);
            var perTrack = string.Join(", ", errors.GroupBy(e => e.Track).OrderBy(g => g.Key).Select(g =>
                $"{"ABCD"[g.Key]} {string.Join(" ", g.Select(e => $"{e.Error * 1000:+0;-0}"))}"));
            var detail = $"{errors.Count} repères ; écart médian {median * 1000:+0;-0} ms (+ = la position annoncée est en avance sur le son), " +
                         $"pire écart à la médiane {spread * 1000:0} ms (morceau {"ABCD"[worst.Track]}, à {worst.Time:0.00} s) ; en ms : {perTrack}";
            r.Check("position annoncée = son entendu (paroles)",
                Math.Abs(median) > 0.08 ? $"décalage de {median * 1000:+0;-0} ms" : spread > 0.08 ? $"décalage variable ({spread * 1000:0} ms)" : null, detail);
        }

        // 2. Fondu enchaîné A → B (3 s, puissance constante).
        var fadeFrom = onsetA + 5;
        var fadeTo = onsetA + 12;
        // Début : B devient audible ; fin : A a disparu (courbes cos/sin, seuil 3 % ≈ 40 ms d'erreur sur 3 s).
        var fadeStart = a.FirstAbove(1, level * 0.03, fadeFrom, fadeTo);
        var fadeEnd = double.IsNaN(fadeStart) ? double.NaN : a.FirstBelowAfter(0, level * 0.03, fadeStart, fadeTo);
        if (double.IsNaN(fadeStart) || double.IsNaN(fadeEnd)) r.Check("fondu enchaîné A → B", "fondu introuvable", "");
        else
        {
            double worstPower = 0, worstAt = fadeStart;
            for (var t = fadeStart; t <= fadeEnd; t += 0.02)
            {
                var p = (Math.Pow(a.Level(0, t), 2) + Math.Pow(a.Level(1, t), 2)) / (level * level);
                if (Math.Abs(p - 1) > worstPower) { worstPower = Math.Abs(p - 1); worstAt = t; }
            }
            var length = fadeEnd - fadeStart;
            var startsAt = fadeStart - onsetA;
            r.Check("fondu enchaîné A → B",
                Math.Abs(length - 3) > 0.3 ? $"durée {length:0.00} s au lieu de 3 s"
                : Math.Abs(startsAt - 7) > 0.3 ? $"commence à {startsAt:0.00} s du morceau au lieu de 7 s"
                : worstPower > 0.25 ? $"volume pas régulier (écart {worstPower * 100:0} % à {worstAt:0.00} s)" : null,
                $"de {startsAt:0.00} s à {fadeEnd - onsetA:0.00} s du morceau A ({length:0.00} s) ; puissance totale stable à {worstPower * 100:0} % près");
        }

        // 3. Enchaînement sans blanc B → C.
        var onsetC = a.Onset(2, fadeTo - 1, fadeTo + 12);
        if (double.IsNaN(onsetC)) r.Check("enchaînement sans blanc B → C", "le morceau C n'a pas démarré", "");
        else
        {
            var (minRatio, minAt) = a.MinBroadband(onsetC - 0.3, onsetC + 0.3, level);
            r.Check("enchaînement sans blanc B → C", minRatio < 0.7 ? $"creux à {minRatio * 100:0} % du niveau à {minAt:0.000} s" : null,
                $"C commence à {onsetC:0.000} s ; niveau le plus bas autour de la jonction : {minRatio * 100:0} %");
        }

        // 4. Pause d'une seconde puis reprise.
        var pause = M("pause");
        var resume = M("reprise");
        if (!double.IsNaN(pause) && !double.IsNaN(resume))
        {
            var silentFrom = a.FirstSilent(pause - 0.1, resume + 0.5, level);
            var back = a.FirstAbove(2, level * 0.9, silentFrom, resume + 1);
            var silent = back - silentFrom;
            r.Check("pause et reprise",
                double.IsNaN(silentFrom) ? "le son ne s'est pas arrêté"
                : double.IsNaN(back) ? "le son n'est pas revenu"
                : Math.Abs(silent - (resume - pause)) > 0.2 ? $"silence de {silent:0.00} s pour une pause de {resume - pause:0.00} s" : null,
                $"silence de {silent:0.00} s (pause demandée : {resume - pause:0.00} s) ; son coupé {(silentFrom - pause) * 1000:0} ms après la demande");
        }

        // 5. Blancs : aucun trou pendant la lecture, sauf aux endroits attendus (pause, saut, changement à la main).
        var seek = M("saut");
        var skip = M("suivant");
        var stop = M("arrêt");
        var expected = new List<(double From, double To, string Why)>();
        if (!double.IsNaN(pause)) expected.Add((pause - 0.05, resume + 0.4, "pause"));
        if (!double.IsNaN(seek)) expected.Add((seek - 0.05, seek + 0.6, "saut"));
        if (!double.IsNaN(skip)) expected.Add((skip - 0.05, skip + 0.6, "suivant"));
        var seekInFade = M("saut fondu");
        var skipInFade = M("suivant fondu");
        if (!double.IsNaN(seekInFade)) expected.Add((seekInFade - 0.05, seekInFade + 0.6, "saut pendant un fondu"));
        if (!double.IsNaN(skipInFade)) expected.Add((skipInFade - 0.05, skipInFade + 0.6, "suivant pendant un fondu"));
        var end = double.IsNaN(stop) ? mono.Length / (double)rate - 0.5 : stop - 0.05;
        var holes = a.Holes(onsetA + 0.2, end, level);
        var unexpected = holes.Where(h => !expected.Any(e => h.From >= e.From && h.To <= e.To)).ToList();
        var known = holes.Except(unexpected).Select(h => $"{expected.First(e => h.From >= e.From && h.To <= e.To).Why} {(h.To - h.From) * 1000:0} ms");
        r.Check("aucun blanc imprévu", unexpected.Count > 0 ? string.Join(", ", unexpected.Select(h => $"blanc de {(h.To - h.From) * 1000:0} ms à {h.From:0.000} s")) : null,
            "blancs attendus : " + (known.Any() ? string.Join(", ", known) : "aucun"));

        // 6. Saut et « suivant » en plein fondu : le morceau qui s'effaçait se tait aussitôt, celui qu'on écoute
        //    continue à plein niveau (pas de fondu figé à mi-chemin, pas de retour du morceau précédent).
        if (!double.IsNaN(seekInFade))
        {
            double d = a.Median(3, seekInFade + 0.7, seekInFade + 1.2), na = a.Median(0, seekInFade + 0.7, seekInFade + 1.2);
            r.Check("saut pendant un fondu D → A",
                d > level * 0.03 ? $"D encore audible après le saut ({d / level * 100:0} %)"
                : na < level * 0.9 ? $"A pas à plein niveau après le saut ({na / level * 100:0} %)" : null,
                $"après le saut : A {na / level * 100:0} %, D {d / level * 100:0} %");
        }
        if (!double.IsNaN(skipInFade))
        {
            double na = a.Median(0, skipInFade + 0.7, skipInFade + 1.5), b = a.Median(1, skipInFade + 0.7, skipInFade + 1.5),
                c = a.Median(2, skipInFade + 0.7, skipInFade + 1.5);
            r.Check("« suivant » pendant un fondu A → B",
                Math.Max(na, b) > level * 0.03 ? $"A ou B encore audible après « suivant » (A {na / level * 100:0} %, B {b / level * 100:0} %)"
                : c < level * 0.9 ? $"C pas à plein niveau après « suivant » ({c / level * 100:0} %)" : null,
                $"après « suivant » : C {c / level * 100:0} %, A {na / level * 100:0} %, B {b / level * 100:0} %");
        }

        // 7. Clics : saut anormal entre deux échantillons voisins (coupure nette). La jonction B → C est exclue :
        //    les deux fichiers de test ne se raccordent pas (ce n'est pas un défaut de lecture).
        var exclude = double.IsNaN(onsetC) ? new List<(double, double)>() : [(onsetC - 0.03, onsetC + 0.03)];
        var clicks = a.Clicks(onsetA - 0.1, mono.Length / (double)rate, level, Frequency(3, Segments - 1), exclude);
        string Near(double t) => markers.OrderBy(m => Math.Abs(m.Time - t)).Select(m => Math.Abs(m.Time - t) < 1 ? $" (près de « {m.Name} »)" : "").FirstOrDefault() ?? "";
        r.Check("aucun clic", clicks.Count > 0 ? string.Join(", ", clicks.Take(6).Select(c => $"{c.Time:0.000} s ×{c.Ratio:0}{Near(c.Time)}")) : null,
            clicks.Count > 0 ? $"{clicks.Count} clic(s)" : "plus grand écart entre échantillons voisins dans la normale");
        return r;
    }

    /// <summary>
    /// Clics seuls, sur le son tel que BetterMusique l'envoie à Windows (avant la carte son) : permet de savoir si un
    /// défaut de l'enregistrement vient de l'app ou de la chaîne de Windows / de la carte son virtuelle.
    /// </summary>
    public static (bool Analyzed, List<(double Time, double Ratio)> Clicks) ClicksBeforeWindows(float[] mono, int rate)
    {
        var a = new Analyzer(mono, rate);
        var onsetA = a.Onset(0, 0, 3);
        if (double.IsNaN(onsetA)) return (false, []);
        var level = a.Median(0, onsetA + 1.5, onsetA + 4.5);
        var onsetC = a.Onset(2, onsetA + 10, onsetA + 25);
        var exclude = double.IsNaN(onsetC) ? new List<(double, double)>() : [(onsetC - 0.03, onsetC + 0.03)];
        return (true, a.Clicks(onsetA - 0.1, mono.Length / (double)rate, level, Frequency(3, Segments - 1), exclude));
    }

    /// <summary>Position annoncée pour le morceau <paramref name="track"/> à l'instant <paramref name="time"/> (interpolée).</summary>
    static double? Interpolate(IReadOnlyList<PositionSample> log, int track, double time)
    {
        PositionSample? before = null, after = null;
        foreach (var p in log)
        {
            if (p.Track != track) continue;
            if (p.Time <= time) before = p;
            else { after = p; break; }
        }
        if (before == null || after == null || after.Time - before.Time > 0.15) return null;
        // Pas d'interpolation à travers un saut de position (saut, pause).
        if (Math.Abs(after.Seconds - before.Seconds - (after.Time - before.Time)) > 0.05) return null;
        return before.Seconds + (time - before.Time) / (after.Time - before.Time) * (after.Seconds - before.Seconds);
    }

    sealed class Analyzer(float[] x, int rate)
    {
        const double Window = 0.08;
        readonly Dictionary<(int, int, long), double> cache = new();

        double[]? hann;
        double hannSum;

        /// <summary>Amplitude (0…1) de la fréquence <paramref name="freq"/> autour de <paramref name="t"/> (Goertzel, fenêtre de Hann).</summary>
        double Amp(double freq, double t)
        {
            var n = (int)(Window * rate);
            if (hann == null)
            {
                hann = new double[n];
                for (var i = 0; i < n; i++) hann[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1));
                hannSum = hann.Sum();
            }
            var start = (int)(t * rate) - n / 2;
            if (start < 0 || start + n > x.Length) return 0;
            var coeff = 2 * Math.Cos(2 * Math.PI * freq / rate);
            double s1 = 0, s2 = 0;
            for (var i = 0; i < n; i++)
            {
                var s0 = x[start + i] * hann[i] + coeff * s1 - s2;
                s2 = s1;
                s1 = s0;
            }
            var power = s1 * s1 + s2 * s2 - coeff * s1 * s2;
            return 2 * Math.Sqrt(Math.Max(0, power)) / hannSum;
        }

        double SegAmp(int track, int seg, double t)
        {
            var key = (track, seg, (long)Math.Round(t * 1000));
            if (!cache.TryGetValue(key, out var v)) cache[key] = v = Amp(Frequency(track, seg), Math.Round(t * 1000) / 1000);
            return v;
        }

        /// <summary>Volume du morceau <paramref name="track"/> (quelle que soit sa seconde en cours).</summary>
        public double Level(int track, double t)
        {
            // Énergie de toute la bande du morceau (pas d'une seule note : au changement de note, chacune n'occupe
            // que la moitié de la fenêtre). Points tous les 1/fenêtre ; la fenêtre de Hann compte 1,5 fois l'énergie.
            var key = (track, -1, (long)Math.Round(t * 1000));
            if (cache.TryGetValue(key, out var cached)) return cached;
            var step = 1 / Window;
            double energy = 0;
            for (var f = BaseFrequency(track) - 2 * step; f <= Frequency(track, Segments - 1) + 2 * step + 0.01; f += step)
            {
                var a = Amp(f, Math.Round(t * 1000) / 1000);
                energy += a * a;
            }
            return cache[key] = Math.Sqrt(energy / 1.5);
        }

        public double Median(int track, double from, double to)
        {
            var v = new List<double>();
            for (var t = from; t < to; t += 0.05) v.Add(Level(track, t));
            v.Sort();
            return v.Count == 0 ? 0 : v[v.Count / 2];
        }

        public double Onset(int track, double from, double to)
        {
            // Niveau de référence : le plus fort de ce morceau dans la plage.
            double peak = 0;
            for (var t = from; t < to; t += 0.05) peak = Math.Max(peak, Level(track, t));
            if (peak < 0.02) return double.NaN;
            for (var t = from; t < to; t += 0.002) if (Level(track, t) > peak * 0.5) return t;
            return double.NaN;
        }

        public double FirstBelowAfter(int track, double threshold, double from, double to)
        {
            for (var t = from; t < to; t += 0.01) if (Level(track, t) < threshold) return t;
            return double.NaN;
        }

        public double FirstAbove(int track, double threshold, double from, double to)
        {
            for (var t = from; t < to; t += 0.01) if (!double.IsNaN(t) && Level(track, t) >= threshold) return t;
            return double.NaN;
        }

        /// <summary>Changements de note du morceau : (instant, seconde ronde du fichier).</summary>
        public IEnumerable<(double Time, double FilePos)> Boundaries(int track, double level)
        {
            var duration = x.Length / (double)rate;
            var last = -1;
            double lastT = 0;
            for (var t = Window; t < duration - Window; t += 0.01)
            {
                var best = -1;
                double bestV = level * 0.6;
                for (var s = 0; s < Segments; s++)
                {
                    var v = SegAmp(track, s, t);
                    if (v > bestV) { bestV = v; best = s; }
                }
                if (best >= 0 && last >= 0 && best == last + 1 && t - lastT < 0.05)
                {
                    // Instant exact : là où les deux notes ont la même force (fenêtre symétrique).
                    double lo = t - 0.01, hi = t;
                    for (var k = 0; k < 12; k++)
                    {
                        var mid = (lo + hi) / 2;
                        if (Amp(Frequency(track, last), mid) > Amp(Frequency(track, best), mid)) lo = mid; else hi = mid;
                    }
                    // Le morceau doit être à plein volume (pas en plein fondu) pour un repère fiable.
                    if (Level(track, t - 0.15) > level * 0.9 && Level(track, t + 0.15) > level * 0.9)
                        yield return ((lo + hi) / 2, best);
                }
                if (best >= 0) { last = best; lastT = t; }
            }
        }

        double Rms(double from, double to)
        {
            int a = Math.Max(0, (int)(from * rate)), b = Math.Min(x.Length, (int)(to * rate));
            double s = 0;
            for (var i = a; i < b; i++) s += x[i] * x[i];
            return b > a ? Math.Sqrt(s / (b - a)) : 0;
        }

        public (double Ratio, double At) MinBroadband(double from, double to, double level)
        {
            var normal = level / Math.Sqrt(2);
            double min = double.MaxValue, at = from;
            for (var t = from; t < to; t += 0.0025)
            {
                var v = Rms(t, t + 0.005) / normal;
                if (v < min) { min = v; at = t; }
            }
            return (min, at);
        }

        public double FirstSilent(double from, double to, double level)
        {
            for (var t = from; t < to; t += 0.0025) if (Rms(t, t + 0.005) < level * 0.02) return t;
            return double.NaN;
        }

        public List<(double From, double To)> Holes(double from, double to, double level)
        {
            var holes = new List<(double, double)>();
            double? start = null;
            for (var t = from; t < to; t += 0.0025)
            {
                var quiet = Rms(t, t + 0.005) < level / Math.Sqrt(2) * 0.1;
                if (quiet && start == null) start = t;
                if (!quiet && start is { } s) { holes.Add((s, t + 0.005)); start = null; }
            }
            if (start is { } open) holes.Add((open, to));
            return holes;
        }

        public List<(double Time, double Ratio)> Clicks(double from, double to, double level, double maxFreq, List<(double From, double To)> exclude)
        {
            // Une sinusoïde propre ne « saute » jamais plus que niveau × (2πf/fréquence d'échantillonnage)².
            var clean = level * Math.Pow(2 * Math.PI * maxFreq / rate, 2);
            var found = new List<(double, double)>();
            double lastAt = -1;
            for (var i = Math.Max(2, (int)(from * rate)); i < Math.Min(x.Length, (int)(to * rate)); i++)
            {
                var d = Math.Abs(x[i] - 2 * x[i - 1] + x[i - 2]);
                if (d < clean * 4) continue;
                var t = (double)i / rate;
                if (exclude.Any(e => t >= e.From && t <= e.To)) continue;
                if (t - lastAt < 0.05) continue;
                found.Add((t, d / clean));
                lastAt = t;
            }
            return found;
        }
    }
}
