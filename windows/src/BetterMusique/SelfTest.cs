using BetterMusique.Core.Library;
using BetterMusique.Core.Playback;
using BetterMusique.Platform;

namespace BetterMusique;

/// <summary>
/// « --selftest &lt;dossier musique&gt; &lt;rapport&gt; » : vérifie sur une vraie machine Windows (intégration continue) ce que les
/// tests unitaires ne peuvent pas voir : LibVLC embarqué, lecture réelle (volume 0), égaliseur, mesure du volume,
/// pochettes et paroles intégrées. Code de sortie 0 = tout va bien. Ne touche jamais aux données de l'utilisateur.
/// </summary>
static class SelfTest
{
    public static int Run(string musicDir, string reportPath)
    {
        var lines = new List<string>();
        var ok = true;
        Core.Util.Log.Sink = m => { lock (lines) lines.Add("      journal : " + m); };
        // Rapport écrit au fil de l'eau, et plantage éventuel noté dedans (sinon on ne saurait pas où ça casse).
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            lock (lines) lines.Add("PLANTAGE : " + e.ExceptionObject);
            WriteReport();
        };
        void Check(string name, Func<string?> test)
        {
            try
            {
                var err = test();
                lines.Add((err == null ? "OK    " : "ÉCHEC ") + name + (err == null ? "" : " : " + err));
                ok &= err == null;
            }
            catch (Exception e)
            {
                lines.Add("ÉCHEC " + name + " : " + e.GetType().Name + " " + e.Message);
                ok = false;
            }
            WriteReport();
        }

        var files = Directory.Exists(musicDir)
            ? Directory.EnumerateFiles(musicDir, "*", SearchOption.AllDirectories).Where(MetadataReader.IsAudio).OrderBy(x => x, StringComparer.Ordinal).ToList()
            : [];
        Check("bibliothèque de démo", () => files.Count > 0 ? null : "aucun fichier audio dans " + musicDir);
        Check("LibVLC embarqué", () => VlcRuntime.TryGet() != null ? null : "LibVLC introuvable (" + VlcRuntime.LastError + ")");
        Check("sortie audio", () =>
        {
            using var engine = VlcEngine.Create();
            engine.Start(new AudioRequest(1, files.FirstOrDefault() ?? "", 0, "", 0), 0, false);
            engine.SetVolume(0);
            engine.Play();
            Thread.Sleep(600);
            lines.Add("      " + engine.OutputKind);
            engine.Stop();
            return null;
        });
        Check("lecture réelle (volume 0)", () =>
        {
            if (files.Count == 0) return "pas de fichier";
            using var engine = VlcEngine.Create();
            var failed = false;
            double? duration = null;
            engine.Event += e =>
            {
                if (e is AudioEvent.Failed) failed = true;
                if (e is AudioEvent.DurationKnown d) duration = d.Seconds;
            };
            engine.SetVolume(0);
            engine.SetEqualizer(true, [3, 2, 0, -1, 0, 1, 2, 3, 2, 1], 0);
            engine.Start(new AudioRequest(1, files[0], 0, "", 0), 0, true);
            var end = DateTime.UtcNow.AddSeconds(8);
            double pos = 0, level = 0;
            while (DateTime.UtcNow < end && !failed)
            {
                Thread.Sleep(200);
                pos = engine.Position()?.Seconds ?? 0;
                level = Math.Max(level, engine.CurrentLevel());
                if (pos > 1.0 && duration != null) break;
            }
            lines.Add($"      niveau du son décodé : {level:0.000}");
            // Son bien interprété : un niveau normal. Un mauvais format donne ~0 (ou n'importe quoi).
            if (level < 0.05 || level > 1.0) return $"son décodé incohérent (niveau {level:0.000})";
            engine.Stop();
            lines.Add("      sortie audio : " + engine.OutputKind);
            if (failed) return "fichier refusé par le moteur";
            if (pos <= 0.5) return $"la position n'avance pas ({pos:0.00} s)";
            return duration is > 0 ? null : "durée inconnue";
        });
        Check("fondu enchaîné (3 s)", () => Transition(files, 3, lines));
        Check("enchaînement sans blanc", () => Transition(files, 0, lines));
        Check("saut et pause (position exacte)", () =>
        {
            if (files.Count == 0) return "pas de fichier";
            using var engine = VlcEngine.Create();
            engine.SetVolume(0);
            engine.Start(new AudioRequest(1, files[0], 0, "", 0), 0, true);
            Thread.Sleep(1200);
            engine.Seek(6);
            Thread.Sleep(1000);
            var afterSeek = engine.Position()?.Seconds ?? 0;
            engine.Pause();
            Thread.Sleep(150);
            var paused = engine.Position()?.Seconds ?? 0;
            Thread.Sleep(800);
            var stillPaused = engine.Position()?.Seconds ?? 0;
            engine.Play();
            Thread.Sleep(700);
            var resumed = engine.Position()?.Seconds ?? 0;
            engine.Stop();
            lines.Add($"      saut à 6 s → {afterSeek:0.00} s après 1 s ; pause {paused:0.00} → {stillPaused:0.00} ; reprise {resumed:0.00}");
            if (afterSeek < 6.5 || afterSeek > 7.3) return $"position après le saut : {afterSeek:0.00} s (attendu ≈ 7)";
            if (Math.Abs(stillPaused - paused) > 0.02) return "la position bouge pendant la pause";
            if (resumed - stillPaused < 0.3) return "la lecture ne reprend pas";
            return null;
        });
        Check("mesure du volume (normalisation)", () =>
        {
            if (files.Count == 0) return "pas de fichier";
            var analyzer = LoudnessAnalyzerFactory.Create();
            if (analyzer == null) return OperatingSystem.IsWindows() ? "analyseur indisponible" : null;   // Media Foundation : Windows seulement
            return analyzer.Analyze(files[0]) != null ? null : "mesure impossible";
        });
        Check("pochettes intégrées ou à côté", () =>
            files.Any(f => MetadataReader.EmbeddedArtwork(f) != null) || Directory.EnumerateFiles(musicDir, "cover.*", SearchOption.AllDirectories).Any()
                ? null : "aucune pochette trouvée");
        Check("économiseur d'écran livré", () =>
            !OperatingSystem.IsWindows() || ScreenSaverSetup.BundledSaver != null ? null : "BetterMusique.scr absent à côté de l'exe");

        lines.Add(ok ? "RÉSULTAT : OK" : "RÉSULTAT : ÉCHEC");
        WriteReport();
        foreach (var l in lines) Console.WriteLine(l);
        return ok ? 0 : 1;

        void WriteReport()
        {
            try
            {
                if (Path.GetDirectoryName(Path.GetFullPath(reportPath)) is { } d) Directory.CreateDirectory(d);
                lock (lines) File.WriteAllLines(reportPath, lines);
            }
            catch { }
        }
    }

    /// <summary>
    /// Fin d'un morceau puis le suivant : le changement doit arriver au bon moment (début du fondu, ou fin exacte du
    /// morceau sans fondu) et le suivant doit ensuite avancer normalement.
    /// </summary>
    static string? Transition(List<string> files, double fade, List<string> lines)
    {
        if (files.Count < 2) return "il faut deux fichiers";
        using var engine = VlcEngine.Create();
        double? length = null;
        DateTime? startedAt = null;
        var failed = false;
        engine.Event += e =>
        {
            if (e is AudioEvent.DurationKnown { Id: 1 } d) length = d.Seconds;
            if (e is AudioEvent.Started { Id: 2 }) startedAt ??= DateTime.UtcNow;
            if (e is AudioEvent.Failed) failed = true;
        };
        engine.SetVolume(0);
        engine.SetCrossfade(fade, false);
        // Durée réelle d'abord (on démarre 5 s avant la fin).
        engine.Start(new AudioRequest(1, files[0], 0, "a", 0), 0, false);
        engine.Play();
        var wait = DateTime.UtcNow.AddSeconds(5);
        while (length == null && DateTime.UtcNow < wait) Thread.Sleep(50);
        if (length is not { } len) return "durée inconnue";
        engine.Start(new AudioRequest(1, files[0], 0, "a", len), len - 5, true);
        engine.SetNext(new AudioRequest(2, files[1], 0, "b", 0));
        var t0 = DateTime.UtcNow;
        var end = t0.AddSeconds(9);
        while (startedAt == null && DateTime.UtcNow < end && !failed) Thread.Sleep(20);
        if (failed) return "fichier refusé";
        if (startedAt is not { } at) return "le morceau suivant n'a pas démarré";
        var delay = (at - t0).TotalSeconds;
        Thread.Sleep(1500);
        var pos = engine.Position();
        engine.Stop();
        // Sans fondu : le suivant commence à la fin (5 s) ; avec fondu : au début du fondu (5 - fondu).
        var expected = 5 - fade;
        lines.Add($"      changement après {delay:0.00} s (attendu ≈ {expected:0.0}) ; suivant à {pos?.Seconds:0.00} s 1,5 s plus tard");
        if (Math.Abs(delay - expected) > 0.35) return $"changement à {delay:0.00} s au lieu de ≈ {expected:0.0} s";
        if (pos is not { Id: 2 } p || p.Seconds < 1.0 || p.Seconds > 2.0) return $"position du suivant inattendue ({pos?.Seconds:0.00} s)";
        return null;
    }
}
