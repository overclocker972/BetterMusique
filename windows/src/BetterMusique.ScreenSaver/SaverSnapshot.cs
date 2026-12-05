using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Util;

namespace BetterMusique.ScreenSaver;

/// <summary>« --snapshot &lt;dossier&gt; » : chaque scène avec un état fictif (pochette facultative : BM_SNAPSHOT_ART).</summary>
static class SaverSnapshot
{
    public static async Task Run(string dir, Action done)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var lyrics = new List<SharedLyricLine>
            {
                new(0, "Le ciel se met à chanter"), new(4, "Rien ne presse ce soir"), new(8, "On garde la lumière"),
                new(12, "Au bord de la fenêtre"), new(16, "Les rues sont encore chaudes"), new(20, "Et la ville s'endort"),
                new(24, "On garde la lumière"), new(28, "Jusqu'au matin"),
            };
            var palette = new List<RGBColor> { new(0.2, 0.3, 0.75), new(0.55, 0.2, 0.7), new(0.9, 0.35, 0.5), new(0.15, 0.15, 0.45), new(0.7, 0.25, 0.6) };
            var scenes = new (string Name, SharedNowPlaying? State)[]
            {
                ("saver-tourne-disque", Make(ScreenSaverMode.Turntable)),
                ("saver-paroles", Make(ScreenSaverMode.Lyrics)),
                ("saver-animation", Make(ScreenSaverMode.Animation)),
                ("saver-calme", Make(ScreenSaverMode.Turntable) with { IsPlaying = false }),
            };

            SharedNowPlaying Make(ScreenSaverMode mode) => new()
            {
                IsPlaying = true, Title = "Northern Lights", Artist = "Nova Tides", Album = "Glass Horizons",
                Duration = 194, Position = 9, UpdatedAt = DateTime.UtcNow, Mode = mode, Lyrics = lyrics, LyricsSynced = true,
                Palette = palette, ArtworkFile = Environment.GetEnvironmentVariable("BM_SNAPSHOT_ART") is { Length: > 0 } ? "artwork.jpg" : null,
            };

            foreach (var (name, state) in scenes)
            {
                var stateDir = Path.Combine(Path.GetTempPath(), "bm-saver-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stateDir);
                try
                {
                    if (Environment.GetEnvironmentVariable("BM_SNAPSHOT_ART") is { Length: > 0 } art)
                        File.Copy(art, Path.Combine(stateDir, "artwork.jpg"));
                    if (state != null) File.WriteAllBytes(Path.Combine(stateDir, SharedNowPlaying.StateFile), Json.Serialize(state));
                    var w = new Window { Width = 1440, Height = 900, Content = new SaverView(new SaverState(stateDir)) };
                    w.Show();
                    var end = DateTime.UtcNow.AddMilliseconds(900);
                    while (DateTime.UtcNow < end)
                    {
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        await Task.Delay(16);
                    }
                    w.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
                    Console.WriteLine("capture : " + name);
                    w.Close();
                }
                finally
                {
                    try { Directory.Delete(stateDir, true); } catch { }
                }
            }
            File.WriteAllText(Path.Combine(dir, "snapshot-saver-ok.txt"), "ok");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("snapshot : " + e);
            Environment.ExitCode = 1;
        }
        finally
        {
            done();
            // Captures écrites : on ne laisse pas un fil natif retarder la fermeture.
            new Thread(() => { Thread.Sleep(8000); Environment.Exit(Environment.ExitCode); }) { IsBackground = true }.Start();
        }
    }
}
