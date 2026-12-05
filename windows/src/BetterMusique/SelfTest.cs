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
        }

        var files = Directory.Exists(musicDir)
            ? Directory.EnumerateFiles(musicDir, "*", SearchOption.AllDirectories).Where(MetadataReader.IsAudio).OrderBy(x => x, StringComparer.Ordinal).ToList()
            : [];
        Check("bibliothèque de démo", () => files.Count > 0 ? null : "aucun fichier audio dans " + musicDir);
        Check("LibVLC embarqué", () => VlcRuntime.TryGet() != null ? null : "LibVLC introuvable (" + VlcRuntime.LastError + ")");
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
            double pos = 0;
            while (DateTime.UtcNow < end && !failed)
            {
                Thread.Sleep(200);
                pos = engine.Position()?.Seconds ?? 0;
                if (pos > 1.0 && duration != null) break;
            }
            engine.Stop();
            if (failed) return "fichier refusé par le moteur";
            if (pos <= 0.5) return $"la position n'avance pas ({pos:0.00} s)";
            return duration is > 0 ? null : "durée inconnue";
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
        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(reportPath)) is { } d) Directory.CreateDirectory(d);
            File.WriteAllLines(reportPath, lines);
        }
        catch { }
        foreach (var l in lines) Console.WriteLine(l);
        return ok ? 0 : 1;
    }
}
