using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;

namespace BetterMusique.Views;

/// <summary>
/// « --snapshot &lt;dossier&gt; » : parcourt les écrans principaux sans fenêtre visible et enregistre une capture de chacun
/// (vérification visuelle et captures du README). À lancer avec la bibliothèque de démo (BM_MUSIC_DIR) et BM_SUPPORT_DIR.
/// </summary>
public static class Snapshot
{
    static AppModel M => App.Model;

    public static async Task Run(MainWindow win, string dir, Action done)
    {
        Directory.CreateDirectory(dir);
        var only = Environment.GetEnvironmentVariable("BM_SNAPSHOT_ONLY")?.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        bool Want(string name) => only == null || only.Contains(name);
        try
        {
            win.Width = 1280;
            win.Height = 820;
            await Settle(400);
            for (var i = 0; i < 300 && (!M.Library.HasLoaded || M.Library.IsScanning); i++) await Settle(50);
            await Settle(300);

            async Task Shot(string name, Action? setup = null, int wait = 450, TopLevel? target = null)
            {
                if (!Want(name)) return;
                setup?.Invoke();
                await Settle(wait);
                var frame = (target ?? win).CaptureRenderedFrame();
                frame?.Save(Path.Combine(dir, name + ".png"));
                Console.WriteLine("capture : " + name);
            }

            void Go(Route r, LibraryTab tab = LibraryTab.Songs)
            {
                M.ShowFullPlayer = false;
                M.SearchText = "";
                M.NavPath = Array.Empty<NavItem>();
                M.LibraryTab = tab;
                M.Route = r;
            }

            var dark = M.Settings.Data.Appearance;
            M.Settings.Update(d => d.Appearance = AppearanceMode.Dark);
            await Shot("01-accueil", () => Go(Route.Home));
            await Shot("02-general", () => Go(Route.General));
            await Shot("03-bibliotheque-morceaux", () => Go(Route.Library));
            await Shot("04-bibliotheque-albums", () => Go(Route.Library, LibraryTab.Albums));
            await Shot("05-bibliotheque-artistes", () => Go(Route.Library, LibraryTab.Artists));
            if (M.Library.Albums.FirstOrDefault() is { } album)
                await Shot("06-album", () => { Go(Route.Library, LibraryTab.Albums); M.Push(new NavItem(NavKind.Album, album.Id)); });
            if (M.Library.Artists.FirstOrDefault() is { } artist)
                await Shot("07-artiste", () => { Go(Route.Library, LibraryTab.Artists); M.Push(new NavItem(NavKind.Artist, artist.Id)); });
            if (M.Playlists.Playlists.FirstOrDefault() is { } playlist)
                await Shot("08-playlist", () => Go(Route.Playlist(playlist.Id)));
            await Shot("09-recherche", () => { Go(Route.Home); M.SearchText = "a"; });
            await Shot("10-en-ligne", () => Go(Route.Online));

            // Lecture : premier album, pour le mini-lecteur, le lecteur plein écran et les paroles.
            var tracks = M.Library.AllTracks.OrderBy(t => t.Album).ThenBy(t => t.TrackNumber ?? 0).ToList();
            var withLyrics = tracks.FirstOrDefault(t => File.Exists(Path.ChangeExtension(t.FullPath(M.Library.Root!), ".lrc"))) ?? tracks.FirstOrDefault();
            if (withLyrics != null)
            {
                M.Play(tracks, tracks.IndexOf(withLyrics));
                await Settle(500);
                M.Player.Seek(Math.Min(40, Math.Max(0, M.Player.Duration * 0.3)));
                M.Player.Pause();
                await Shot("11-mini-lecteur", () => Go(Route.Home), 900);
                foreach (var (mode, name) in new[]
                         {
                             (PlayerBackdrop.Gradient, "12-lecteur-degrade"), (PlayerBackdrop.Turntable, "13-lecteur-tourne-disque"),
                             (PlayerBackdrop.Artwork, "14-lecteur-pochette"), (PlayerBackdrop.Clip, "15-lecteur-clip"),
                         })
                    await Shot(name, () => { M.Settings.Update(d => d.PlayerBackdrop = mode); M.ShowFullPlayer = true; }, 1200);
                M.ShowFullPlayer = false;
                M.Settings.Update(d => d.PlayerBackdrop = PlayerBackdrop.Artwork);

                // Fond d'écran animé du bureau (ici dans une fenêtre ordinaire, sans le glisser derrière les icônes).
                foreach (var (style, name) in new[]
                         {
                             (WallpaperStyle.Artwork, "19a-fond-ecran-pochette"), (WallpaperStyle.Gradient, "19b-fond-ecran-degrade"),
                             (WallpaperStyle.Turntable, "19c-fond-ecran-tourne-disque"),
                         })
                {
                    if (!Want(name)) continue;
                    M.Settings.Update(d => { d.WallpaperStyle = style; d.WallpaperShowsTrack = true; });
                    var ww = new Window { Width = 1280, Height = 720, SystemDecorations = SystemDecorations.None, Content = new WallpaperView() };
                    ww.Show();
                    await Shot(name, null, 1200, ww);
                    ww.Close();
                }
                M.Settings.Update(d => d.WallpaperStyle = WallpaperStyle.Artwork);
            }

            await Shot("16-ajouter-a-une-playlist", () =>
            {
                Go(Route.General);
                M.Selection = M.Library.AllTracks.Take(1).Select(t => t.Path).ToHashSet();
                M.OpenPlaylistPicker();
            });
            if (M.ShowPlaylistPicker && win.DialogLayer.Children.LastOrDefault() is { } picker)
            {
                win.DialogLayer.Children.Remove(picker);
                win.DialogLayer.IsHitTestVisible = false;
                M.ShowPlaylistPicker = false;
            }
            M.Selection = new HashSet<string>();

            M.Settings.Update(d => d.Appearance = AppearanceMode.Light);
            await Shot("17-accueil-clair", () => Go(Route.Home));
            await Shot("18-album-clair", () =>
            {
                Go(Route.Library, LibraryTab.Albums);
                if (M.Library.Albums.Skip(1).FirstOrDefault() is { } a) M.Push(new NavItem(NavKind.Album, a.Id));
            });
            M.Settings.Update(d => d.Appearance = AppearanceMode.Dark);

            var n = 20;
            foreach (SettingsWindow.Tab tab in Enum.GetValues<SettingsWindow.Tab>())
            {
                var name = $"{n++}-reglages-{tab.ToString().ToLowerInvariant()}";
                if (!Want(name)) continue;
                var sw = SettingsWindow.CreateForSnapshot(tab);
                sw.Show();
                await Shot(name, null, 700, sw);
                sw.Close();
            }
            M.Settings.Update(d => d.Appearance = dark);
            File.WriteAllText(Path.Combine(dir, "snapshot-app-ok.txt"), "ok");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("snapshot : " + e);
            Environment.ExitCode = 1;
        }
        finally
        {
            done();
            Watchdog();
        }
    }

    /// <summary>
    /// Les captures sont écrites : si des fils natifs (LibVLC du fond « clip ») retardent la fermeture,
    /// on quitte quand même au bout de quelques secondes.
    /// </summary>
    public static void Watchdog() => new Thread(() =>
    {
        Thread.Sleep(8000);
        Environment.Exit(Environment.ExitCode);
    }) { IsBackground = true }.Start();

    /// <summary>Laisse passer les mises à jour, animations et chargements d'images (rendu sans écran).</summary>
    static async Task Settle(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(16);
        }
    }
}
