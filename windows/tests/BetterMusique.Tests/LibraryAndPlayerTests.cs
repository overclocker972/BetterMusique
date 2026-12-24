using BetterMusique.Core.Library;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Services;

namespace BetterMusique.Tests;

[Collection("AppPaths")]
public class LibraryTests
{
    /// <summary>La sauvegarde du cache se fait en arrière-plan (écriture atomique) : on attend le fichier, pas un délai fixe.</summary>
    static async Task SaveAndWait(LibraryStore lib, TempDir support)
    {
        var path = support.File("library-cache.json");
        lib.SaveNow();
        for (var i = 0; i < 200 && !File.Exists(path); i++) await Task.Delay(50);
        Assert.True(File.Exists(path), "cache de la bibliothèque non écrit");
    }

    static async Task<LibraryStore> Open(TempDir support, string root)
    {
        var lib = new LibraryStore(support.File("library-cache.json"));
        await lib.OpenAsync(root);
        return lib;
    }

    [Fact]
    public async Task ReadsTagsAndFallsBackToFileAndFolderNames()
    {
        using var support = new TempDir();
        using var root = new TempDir("musique");
        Fixtures.AddTrack(root, "Nova Tides/Horizon/01 Départ.wav", title: "Départ", artist: "Nova Tides", album: "Horizon", track: 1);
        Fixtures.AddTrack(root, "Kairo Lane/Sans tags/Kairo Lane - Minuit.wav");
        Fixtures.AddTrack(root, "Lumières/Album/Sans tiret.wav");
        root.Write("Lumières/Album/cover.jpg", [0xFF, 0xD8, 0xFF, 0xD9]);
        root.Write("Lumières/Album/Sans tiret-video.mp4", [0]);
        root.Write(".cache/caché.wav", Fixtures.Wav());
        var lib = await Open(support, root.Path);

        Assert.Equal(FolderStatus.Available, lib.Status);
        Assert.Equal(3, lib.AllTracks.Count); // ni la vidéo, ni l'image, ni le dossier caché
        var tagged = lib.TracksByPath["Nova Tides/Horizon/01 Départ.wav"];
        Assert.Equal(("Départ", "Nova Tides", "Horizon", 1), (tagged.Title, tagged.Artist, tagged.Album, tagged.TrackNumber));
        Assert.InRange(tagged.Duration, 0.9, 1.1);
        var byName = lib.TracksByPath["Kairo Lane/Sans tags/Kairo Lane - Minuit.wav"];
        Assert.Equal(("Minuit", "Kairo Lane", "Sans tags"), (byName.Title, byName.Artist, byName.Album));
        var byFolder = lib.TracksByPath["Lumières/Album/Sans tiret.wav"];
        Assert.Equal(("Sans tiret", "Lumières", "Album"), (byFolder.Title, byFolder.Artist, byFolder.Album));
        Assert.Equal(3, lib.Albums.Count);
        Assert.Empty(lib.Unseen); // premier scan : rien n'est « nouveau »
        lib.Close();
    }

    [Fact]
    public async Task NewFileIsDetectedInRealTimeOnlyOnceFinished()
    {
        LibraryStore.StableAge = 0.4;
        try
        {
            using var support = new TempDir();
            using var root = new TempDir("musique");
            Fixtures.AddTrack(root, "A/1.wav");
            var lib = await Open(support, root.Path);
            Assert.Single(lib.AllTracks);
            await Task.Delay(300); // la surveillance démarre

            // Un fichier « en cours de téléchargement » : il grandit petit à petit, et reste ouvert en écriture.
            var path = root.File("A/2.wav");
            var wav = Fixtures.Wav();
            await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                var chunk = wav.Length / 10;
                for (var i = 0; i < 9; i++)
                {
                    fs.Write(wav, i * chunk, chunk);
                    await fs.FlushAsync();
                    await Task.Delay(200);
                }
                Assert.Single(lib.AllTracks); // pas encore : le fichier n'est pas fini
                fs.Write(wav, 9 * chunk, wav.Length - 9 * chunk);
            }
            Assert.True(await Fixtures.WaitUntil(() => lib.AllTracks.Count == 2, 10));
            Assert.Contains("A/2.wav", lib.Unseen); // nouveau → badge dans Général

            File.Delete(root.File("A/1.wav"));
            Assert.True(await Fixtures.WaitUntil(() => lib.AllTracks.Count == 1, 10));
            lib.Close();
        }
        finally { LibraryStore.StableAge = 2; }
    }

    [Fact]
    public async Task MissingRootIsReportedNotEmptied()
    {
        using var support = new TempDir();
        var root = new TempDir("musique");
        Fixtures.AddTrack(root, "A/1.wav");
        var lib = await Open(support, root.Path);
        Assert.Single(lib.AllTracks);
        await SaveAndWait(lib, support);
        lib.Close();
        root.Dispose(); // dossier débranché / supprimé

        var again = await Open(support, root.Path);
        Assert.Equal(FolderStatus.Missing, again.Status);
        Assert.Single(again.AllTracks); // le cache est gardé : rien n'est perdu
        again.Close();
    }

    [Fact]
    public async Task CacheGivesInstantLaunch()
    {
        using var support = new TempDir();
        using var root = new TempDir("musique");
        Fixtures.AddTrack(root, "A/1.wav", title: "Un");
        var lib = await Open(support, root.Path);
        await SaveAndWait(lib, support);
        lib.Close();
        var cached = new LibraryStore(support.File("library-cache.json"));
        var loaded = false;
        cached.Loaded += () => loaded = cached.AllTracks.Count == 1;
        await cached.OpenAsync(root.Path);
        Assert.True(loaded);
        Assert.Equal("Un", cached.AllTracks[0].Title);
        cached.Close();
    }

    /// <summary>
    /// Changer de dossier de musique pendant le scan du précédent : le nouveau dossier doit être lu
    /// (avant : la demande était mise en attente puis oubliée, la bibliothèque restait vide).
    /// </summary>
    [Fact]
    public async Task ChangingFolderDuringAScanReadsTheNewFolder()
    {
        using var support = new TempDir();
        using var first = new TempDir("premier");
        using var second = new TempDir("second");
        var wav = Fixtures.Wav(0.2);
        for (var i = 0; i < 600; i++)
        {
            var path = first.Write($"A/{i:D3}.wav", wav);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        }
        Fixtures.AddTrack(second, "B/Seul.wav", title: "Seul");

        using var ui = new PumpContext();
        var lib = await ui.Run(() => Task.FromResult(new LibraryStore(support.File("library-cache.json"))));
        var openFirst = ui.Run(async () => { await lib.OpenAsync(first.Path); return true; });
        Assert.True(await Fixtures.WaitUntil(() => lib.ScanDone > 0), "le premier scan n'a pas commencé");
        Assert.False(openFirst.IsCompleted, "le premier scan est fini trop tôt pour le test");

        await ui.Run(async () => { await lib.OpenAsync(second.Path); return true; });
        await openFirst;

        Assert.Equal(FolderStatus.Available, lib.Status);
        Assert.True(lib.HasLoaded);
        Assert.Equal("Seul", Assert.Single(lib.AllTracks).Title);
        lib.Close();
    }
}

[Collection("AppPaths")]
public class AppModelTests
{
    [Fact]
    public async Task GeneralPlaylistsAndMissingTracks()
    {
        using var support = new IsolatedSupport();
        using var root = new TempDir("musique");
        Fixtures.AddTrack(root, "A/1.wav", title: "Un", artist: "Mira", album: "X");
        Fixtures.AddTrack(root, "A/2.wav", title: "Deux", artist: "Mira", album: "X");
        Fixtures.AddTrack(root, "A/3.wav", title: "Trois", artist: "Mira", album: "X");
        var model = new AppModel();
        model.Bootstrap();
        model.ChooseFolder(root.Path);
        Assert.True(await Fixtures.WaitUntil(() => model.Library.AllTracks.Count == 3));
        Assert.Equal(3, model.GeneralTracks.Count);

        var p = model.CreatePlaylist("Chill", ["A/1.wav", "A/2.wav"])!;
        Assert.Equal(["A/3.wav"], model.GeneralTracks.Select(t => t.Path));
        model.Undo(); // annule la création
        Assert.Equal(3, model.GeneralTracks.Count);
        Assert.Null(model.Playlists.Get(p.Id));

        p = model.CreatePlaylist("Chill", ["A/1.wav"])!;
        model.Add(["A/1.wav"], p.Id);
        Assert.Equal("Déjà dans « Chill »", model.Toast?.Message);

        // Fichier supprimé : il reste dans la playlist, grisé, et revient quand il réapparaît ailleurs.
        File.Move(root.File("A/1.wav"), root.File("A/1 déplacé.wav"));
        model.Library.Rescan();
        Assert.True(await Fixtures.WaitUntil(() => model.IsMissing("A/1.wav") && model.Library.TracksByPath.ContainsKey("A/1 déplacé.wav")));
        Assert.Equal(["A/1.wav"], model.Playlists.Get(p.Id)!.TrackPaths);
        var placeholder = model.TracksFor(model.Playlists.Get(p.Id)!)[0];
        Assert.Equal("Un", placeholder.Title);
        var candidate = model.RelinkCandidate("A/1.wav", p.Id);
        Assert.Equal("A/1 déplacé.wav", candidate?.Path);
        model.Relink("A/1.wav", candidate!);
        Assert.Equal(["A/1 déplacé.wav"], model.Playlists.Get(p.Id)!.TrackPaths);
        await model.Playlists.FlushAsync();
        model.Library.Close();
    }

    [Fact]
    public void SearchMatchesEveryWordAcrossFields()
    {
        Track[] tracks = [Fixtures.Track("a", title: "Départ", artist: "Nova Tides", album: "Horizon"),
            Fixtures.Track("b", title: "Minuit", artist: "Kairo Lane", album: "Néons")];
        var r = SearchResults.Compute("nova depart", tracks, [], [], [new Playlist("Road Trip")], 1);
        Assert.Equal(["a"], r.Tracks.Select(t => t.Path));
        Assert.Single(SearchResults.Compute("road", tracks, [], [], [new Playlist("Road Trip")], 1).Playlists);
        Assert.Single(SearchResults.Compute("NEONS", tracks, [], [], [], 1).Tracks);
    }

    [Fact]
    public void SortingIsNaturalAndStable()
    {
        Track[] tracks = [Fixtures.Track("x/Piste 10"), Fixtures.Track("x/Piste 2"), Fixtures.Track("x/piste 1")];
        Assert.Equal(["piste 1", "Piste 2", "Piste 10"], new TrackSort(SortKey.Title, true).Apply(tracks).Select(t => t.Title));
        Assert.Equal(new TrackSort(SortKey.DateAdded, false), TrackSort.Initial(TrackListContext.General));
        Assert.Equal(new TrackSort(SortKey.DateAdded, false), new TrackSort(SortKey.Title, true).Toggled(SortKey.DateAdded));
    }

    [Fact]
    public void LyricsAndClipEventsMatchAccentedNames()
    {
        var t = Fixtures.Track("Artiste/Album/Été.mp3");
        var root = Path.Combine(Path.GetTempPath(), "Musique");
        var lrc = Path.Combine(root, "Artiste", "Album", "Été.lrc"); // « É » décomposé
        Assert.True(AppModel.TouchesLyrics(t, root, [lrc]));
        Assert.True(AppModel.TouchesClip(t, root, [Path.Combine(root, "Artiste", "Album", "Été-video.mp4")]));
        Assert.False(AppModel.TouchesClip(t, root, [Path.Combine(root, "Artiste", "Album", "Autre-video.mp4")]));
    }

    [Fact]
    public void FindsDowntifyClipNextToTrack()
    {
        using var root = new TempDir();
        var audio = Fixtures.AddTrack(root, "A/Titre.mp3");
        Assert.Null(ClipFinder.Clip(audio));
        var clip = root.Write("A/Titre-video.mp4", [0]);
        Assert.Equal(clip, ClipFinder.Clip(audio));
    }
}

public class PlayerTests
{
    static (PlayerService, TempDir) Make()
    {
        var dir = new TempDir();
        var p = new PlayerService(new SilentEngine(), dir.File("playback.json"));
        p.SetRoot(dir.Path);
        return (p, dir);
    }

    static List<Track> Tracks(int n) => Enumerable.Range(1, n).Select(i => Fixtures.Track($"t{i}.mp3")).ToList();

    [Fact]
    public void NextOnLastTrackDoesNothing()
    {
        var (p, dir) = Make();
        using var _ = dir;
        p.Play(Tracks(2), 1);
        Assert.False(p.CanGoNext);
        p.Next();
        Assert.Equal("t2.mp3", p.Current?.Path);
        p.SetRepeat(RepeatMode.All);
        Assert.True(p.CanGoNext);
        p.Next();
        Assert.Equal("t1.mp3", p.Current?.Path);
        p.Dispose();
    }

    [Fact]
    public void ShuffleKeepsCurrentFirstAndRestoresOrder()
    {
        var (p, dir) = Make();
        using var _ = dir;
        var list = Tracks(20);
        p.Play(list, 5);
        p.SetShuffle(true);
        Assert.Equal(0, p.Index);
        Assert.Equal("t6.mp3", p.Current?.Path);
        Assert.Equal(list.Select(t => t.Path).Order(), p.Queue.Select(t => t.Path).Order());
        p.SetShuffle(false);
        Assert.Equal(list.Select(t => t.Path), p.Queue.Select(t => t.Path));
        Assert.Equal(5, p.Index);
        p.Dispose();
    }

    [Fact]
    public void PreviousRestartsAfterThreeSeconds()
    {
        var (p, dir) = Make();
        using var _ = dir;
        p.Play(Tracks(3), 1);
        p.Seek(10);
        p.Previous();
        Assert.Equal(1, p.Index);
        Assert.Equal(0, p.CurrentTime);
        p.Previous();
        Assert.Equal(0, p.Index);
        p.Dispose();
    }

    [Fact]
    public void RemovingCurrentFileKeepsTheQueue()
    {
        var (p, dir) = Make();
        using var _ = dir;
        p.Play(Tracks(4), 1);
        p.RemoveTracks(new HashSet<string> { "t2.mp3" });
        Assert.Equal(["t1.mp3", "t3.mp3", "t4.mp3"], p.Queue.Select(t => t.Path));
        Assert.Equal("t3.mp3", p.Current?.Path);
        Assert.True(p.IsPlaying);
        p.Dispose();
    }

    [Fact]
    public void RepeatCyclesAndPlayNextInserts()
    {
        var (p, dir) = Make();
        using var _ = dir;
        p.CycleRepeat(); Assert.Equal(RepeatMode.All, p.RepeatMode);
        p.CycleRepeat(); Assert.Equal(RepeatMode.One, p.RepeatMode);
        p.CycleRepeat(); Assert.Equal(RepeatMode.Off, p.RepeatMode);
        p.Play(Tracks(3));
        p.PlayNext([Fixtures.Track("x.mp3")]);
        Assert.Equal(["t1.mp3", "x.mp3", "t2.mp3", "t3.mp3"], p.Queue.Select(t => t.Path));
        p.AddToQueue([Fixtures.Track("y.mp3")]);
        Assert.Equal("y.mp3", p.Queue[^1].Path);
        p.Dispose();
    }

    [Fact]
    public void StateIsSavedAndRestored()
    {
        var (p, dir) = Make();
        using var _ = dir;
        var list = Tracks(3);
        p.Play(list, 2);
        p.Seek(42);
        p.Volume = 0.3;
        p.SetRepeat(RepeatMode.One);
        p.Pause();
        p.SaveState(true);
        p.Dispose();

        var restored = new PlayerService(new SilentEngine(), dir.File("playback.json"));
        restored.SetRoot(dir.Path);
        restored.Restore(list.ToDictionary(t => t.Path));
        Assert.Equal("t3.mp3", restored.Current?.Path);
        Assert.Equal(42, restored.CurrentTime, 1);
        Assert.Equal(0.3, restored.Volume, 3);
        Assert.Equal(RepeatMode.One, restored.RepeatMode);
        Assert.False(restored.IsPlaying);

        var noQueue = new PlayerService(new SilentEngine(), dir.File("playback.json"));
        noQueue.Restore(list.ToDictionary(t => t.Path), restoreQueue: false);
        Assert.Null(noQueue.Current);
        Assert.Equal(0.3, noQueue.Volume, 3);
        restored.Dispose();
        noQueue.Dispose();
    }

    [Fact]
    public async Task AutomaticTransitionToNextTrack()
    {
        var (p, dir) = Make();
        using var _ = dir;
        p.Play([Fixtures.Track("a.mp3", duration: 0.3), Fixtures.Track("b.mp3", duration: 0.3)]);
        Assert.True(await Fixtures.WaitUntil(() => p.Current?.Path == "b.mp3"));
        Assert.True(await Fixtures.WaitUntil(() => !p.IsPlaying));
        Assert.Equal("b.mp3", p.Current?.Path); // fin de file : retour au début du dernier morceau, en pause
        p.Dispose();
    }

    /// <summary>Moteur piloté par le test : il note les demandes et laisse le test émettre les événements.</summary>
    sealed class ScriptedEngine : IAudioEngine
    {
        public event Action<AudioEvent>? Event;
        public AudioRequest? Current, Next;
        public void Raise(AudioEvent e) => Event?.Invoke(e);
        public void Start(AudioRequest request, double at, bool play) { Current = request; }
        public void SetNext(AudioRequest? request) => Next = request;
        public void Play() { }
        public void Pause() { }
        public void Seek(double seconds) { }
        public void Stop() { Current = null; Next = null; }
        public void SetVolume(float volume) { }
        public void SetCrossfade(double seconds, bool skipSameAlbum) { }
        public void SetNormalization(bool on) { }
        public void UpdateGain(ulong id, float db) { }
        public void SetEqualizer(bool enabled, double[] bands, double preamp) { }
        public (ulong Id, double Seconds)? Position() => Current == null ? null : (Current.Id, 0);
        public double CurrentLevel() => 0;
        public void SetMetering(bool on) { }
        public void Dispose() { }
    }

    static (PlayerService, ScriptedEngine, TempDir) MakeScripted()
    {
        var dir = new TempDir();
        var engine = new ScriptedEngine();
        var p = new PlayerService(engine, dir.File("playback.json"));
        p.SetRoot(dir.Path);
        return (p, engine, dir);
    }

    [Fact]
    public void EndOfTrackGoesOnWhenTheEngineCouldNotChain()
    {
        // Le moteur n'a pas pu préparer le suivant à temps (durée annoncée trop longue, morceau plus court
        // que le fondu…) : il signale la fin du morceau. La file continue, elle ne s'arrête pas.
        var (p, engine, dir) = MakeScripted();
        using var _ = dir;
        p.Play(Tracks(3));
        engine.Raise(new AudioEvent.Finished(engine.Current!.Id));
        Assert.Equal("t2.mp3", p.Current?.Path);
        Assert.True(p.IsPlaying);
        Assert.EndsWith("t2.mp3", engine.Current!.Path);
        p.Dispose();
    }

    [Fact]
    public void EndOfQueueStillPausesOnTheLastTrack()
    {
        var (p, engine, dir) = MakeScripted();
        using var _ = dir;
        p.Play(Tracks(2), 1);
        engine.Raise(new AudioEvent.Finished(engine.Current!.Id));
        Assert.Equal("t2.mp3", p.Current?.Path);
        Assert.False(p.IsPlaying);
        p.Dispose();
    }

    [Fact]
    public void TrackStartedJustBeforeAQueueChangeIsShown()
    {
        // Le moteur commence le fondu vers t2 ; avant que l'interface ne l'apprenne, on insère un morceau
        // après le morceau en cours. Le moteur joue bien t2 : l'affichage doit suivre.
        var (p, engine, dir) = MakeScripted();
        using var _ = dir;
        var list = Tracks(3);
        p.Play(list);
        var started = engine.Next!;
        p.PlayNext([Fixtures.Track("x.mp3")]);
        Assert.NotEqual(started.Id, engine.Next!.Id);
        engine.Raise(new AudioEvent.Started(started.Id));
        Assert.Equal("t2.mp3", p.Current?.Path);
        Assert.Equal(2, p.Index);
        Assert.EndsWith("t3.mp3", engine.Next!.Path);
        p.Dispose();
    }
}
