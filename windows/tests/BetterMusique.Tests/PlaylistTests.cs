using System.Text.Json.Nodes;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playlists;
using BetterMusique.Core.Util;

namespace BetterMusique.Tests;

public class PlaylistStoreTests
{
    static PlaylistStore Make(TempDir dir) => new(dir.File("playlists.json"), dir.File("Sauvegardes"));

    /// <summary>Général = morceaux qui ne sont dans aucune playlist.</summary>
    static List<string> General(IEnumerable<string> all, PlaylistStore s) => all.Where(p => !s.Membership.ContainsKey(p)).ToList();

    [Fact]
    public void GeneralLeavesAndComesBack()
    {
        using var dir = new TempDir();
        var store = Make(dir);
        string[] all = ["a.mp3", "b.mp3", "c.mp3", "d.mp3"];
        var p1 = store.Create("Chill")!;
        var p2 = store.Create("Sport")!;
        store.Add(["a.mp3", "b.mp3"], p1.Id);
        store.Add(["a.mp3"], p2.Id);
        Assert.Equal(["c.mp3", "d.mp3"], General(all, store));
        store.Remove(new HashSet<string> { "a.mp3" }, p1.Id);
        Assert.Equal(["c.mp3", "d.mp3"], General(all, store)); // encore dans Sport
        var undo = store.Remove(new HashSet<string> { "a.mp3" }, p2.Id);
        Assert.Equal(["a.mp3", "c.mp3", "d.mp3"], General(all, store)); // dans aucune playlist → revient
        store.Reinsert(undo, p2.Id);
        Assert.Equal(["c.mp3", "d.mp3"], General(all, store));
        Assert.Empty(store.Add(["b.mp3"], p1.Id)); // pas de doublon
    }

    [Fact]
    public async Task PersistsAndReloadsWithOrder()
    {
        using var dir = new TempDir();
        var store = Make(dir);
        var p = store.Create("Ordre", ["1", "2", "3"])!;
        store.Move(p.Id, [2], 0);
        store.Rename(p.Id, "Renommée");
        await store.FlushAsync();
        var reloaded = Make(dir);
        Assert.False(reloaded.IsReadOnly);
        Assert.Equal(["3", "1", "2"], reloaded.Get(p.Id)!.TrackPaths);
        Assert.Equal("Renommée", reloaded.Get(p.Id)!.Name);
        var raw = JsonNode.Parse(File.ReadAllBytes(dir.File("playlists.json")))!;
        Assert.Equal(PlaylistFile.CurrentVersion, (int)raw["schemaVersion"]!);
    }

    [Fact]
    public void MoveFollowsListSemantics()
    {
        using var dir = new TempDir();
        var store = Make(dir);
        var p = store.Create("M", ["a", "b", "c", "d"])!;
        store.Move(p.Id, [0], 3); // « a » avant « d »
        Assert.Equal(["b", "c", "a", "d"], store.Get(p.Id)!.TrackPaths);
        store.Move(p.Id, [1, 3], 0);
        Assert.Equal(["c", "d", "b", "a"], store.Get(p.Id)!.TrackPaths);
    }

    [Fact]
    public async Task MigratesVersion1Array()
    {
        using var dir = new TempDir();
        dir.Write("playlists.json", """
            [{"id":"7D3C6B1E-1111-4C59-9B0B-5B1B8C1E2F00","name":"Ancienne","trackPaths":["x.mp3"],
              "created":"2025-01-01T10:00:00Z","modified":"2025-01-01T10:00:00Z"}]
            """);
        var store = Make(dir);
        Assert.False(store.IsReadOnly);
        Assert.Equal("Ancienne", store.Playlists[0].Name);
        await store.FlushAsync();
        Assert.Contains(Directory.GetFiles(dir.File("Sauvegardes")), f => Path.GetFileName(f).StartsWith("v1-"));
        Assert.Equal(["x.mp3"], Make(dir).Playlists[0].TrackPaths);
    }

    [Fact]
    public async Task CorruptFileMeansReadOnlyAndNeverOverwritten()
    {
        using var dir = new TempDir();
        const string garbage = "{ ceci n'est pas du JSON";
        dir.Write("playlists.json", garbage);
        var store = Make(dir);
        Assert.True(store.IsReadOnly);
        Assert.Null(store.Create("X"));
        store.RefreshSnapshots(new Dictionary<string, Track>());
        await store.FlushAsync();
        await Task.Delay(100);
        Assert.Equal(garbage, File.ReadAllText(dir.File("playlists.json")));
    }

    [Fact]
    public void NewerSchemaIsReadOnly()
    {
        using var dir = new TempDir();
        dir.Write("playlists.json", """{"schemaVersion": 99, "playlists": []}""");
        var store = Make(dir);
        Assert.True(store.IsReadOnly);
        Assert.Contains("plus récente", store.LoadProblem);
    }

    [Fact]
    public void BackupRotationKeepsThree()
    {
        using var dir = new TempDir();
        var file = dir.Write("playlists.json", "{}");
        var backups = dir.File("Sauvegardes");
        for (var i = 0; i < 6; i++) PlaylistStore.RotateBackups(file, backups, true, DateTime.Now.AddHours(i - 10));
        Assert.Equal(3, Directory.GetFiles(backups, "auto-*").Length);
        // Sans « force », pas de nouvelle copie si la dernière a moins de 10 minutes.
        PlaylistStore.RotateBackups(file, backups, false, DateTime.Now.AddHours(-5).AddMinutes(5));
        Assert.Equal(3, Directory.GetFiles(backups, "auto-*").Length);
    }

    [Fact]
    public async Task RestoreBackupFromReadOnlyState()
    {
        using var dir = new TempDir();
        var good = Make(dir);
        good.Create("Précieuse", ["a", "b"]);
        await good.FlushAsync();
        var goodData = File.ReadAllBytes(dir.File("playlists.json"));
        Directory.CreateDirectory(dir.File("Sauvegardes"));
        File.WriteAllBytes(dir.File("Sauvegardes/auto-2026-01-01_000000.json"), goodData);
        dir.Write("playlists.json", "abîmé");

        var store = Make(dir);
        Assert.True(store.IsReadOnly);
        var backup = store.Backups.First(b => Path.GetFileName(b.Path).StartsWith("auto-2026"));
        Assert.Equal(1, backup.PlaylistCount);
        store.RestoreBackup(backup);
        Assert.False(store.IsReadOnly);
        Assert.Equal("Précieuse", store.Playlists[0].Name);
        await store.FlushAsync();
        Assert.Contains(Directory.GetFiles(dir.File("Sauvegardes")), f => Path.GetFileName(f).StartsWith("illisible-"));
        Assert.Equal(["a", "b"], Make(dir).Playlists[0].TrackPaths);
    }

    [Fact]
    public void RelinkReplacesPathEverywhere()
    {
        using var dir = new TempDir();
        var store = Make(dir);
        var p1 = store.Create("Un", ["vieux.mp3", "autre.mp3"])!;
        var p2 = store.Create("Deux", ["neuf.mp3", "vieux.mp3"])!;
        var before = store.Relink("vieux.mp3", "neuf.mp3");
        Assert.Equal(["neuf.mp3", "autre.mp3"], store.Get(p1.Id)!.TrackPaths);
        Assert.Equal(["neuf.mp3"], store.Get(p2.Id)!.TrackPaths);
        store.RestoreOrders(before);
        Assert.Equal(["neuf.mp3", "vieux.mp3"], store.Get(p2.Id)!.TrackPaths);
    }

    [Fact]
    public void UniqueNames()
    {
        using var dir = new TempDir();
        var store = Make(dir);
        Assert.Equal("Nouvelle playlist", store.Create("")!.Name);
        Assert.Equal("Nouvelle playlist 2", store.Create("  ")!.Name);
        Assert.Equal("Chill", store.Create("Chill")!.Name);
        Assert.Equal("chill 2", store.Create("chill")!.Name);
    }

    /// <summary>Un playlists.json écrit par la version Mac se lit tel quel, et se réécrit au même format.</summary>
    [Fact]
    public async Task ReadsAndWritesTheMacFormat()
    {
        using var dir = new TempDir();
        dir.Write("playlists.json", """
            {
              "downtify" : {
                "Road Trip.m3u" : { "knownPaths" : [ "Nova Tides/Horizon/01 Départ.mp3" ], "playlistID" : "0F4D7C1A-2B3C-4D5E-8F90-A1B2C3D4E5F6" }
              },
              "playlists" : [ {
                "created" : "2026-03-01T09:15:00Z",
                "id" : "0F4D7C1A-2B3C-4D5E-8F90-A1B2C3D4E5F6",
                "modified" : "2026-03-02T18:40:12Z",
                "name" : "Road Trip",
                "snapshots" : { "Nova Tides/Horizon/01 Départ.mp3" : { "album" : "Horizon", "artist" : "Nova Tides", "duration" : 201.5, "title" : "Départ" } },
                "trackPaths" : [ "Nova Tides/Horizon/01 Départ.mp3" ]
              } ],
              "schemaVersion" : 2
            }
            """);
        var store = Make(dir);
        Assert.False(store.IsReadOnly);
        var p = Assert.Single(store.Playlists);
        Assert.Equal(new DateTime(2026, 3, 1, 9, 15, 0, DateTimeKind.Utc), p.Created);
        Assert.Equal("Départ", p.Snapshots["Nova Tides/Horizon/01 Départ.mp3"].Title);
        Assert.Equal(p.Id, store.Downtify["Road Trip.m3u"].PlaylistId);

        store.Rename(p.Id, "Road Trip 2026");
        await store.FlushAsync();
        var raw = JsonNode.Parse(File.ReadAllBytes(dir.File("playlists.json")))!;
        var written = raw["playlists"]![0]!;
        Assert.Equal("0F4D7C1A-2B3C-4D5E-8F90-A1B2C3D4E5F6", (string)written["id"]!);
        Assert.Equal("2026-03-01T09:15:00Z", (string)written["created"]!);   // pas de fraction de seconde (Swift .iso8601)
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$", (string)written["modified"]!);
        Assert.Equal("0F4D7C1A-2B3C-4D5E-8F90-A1B2C3D4E5F6", (string)raw["downtify"]!["Road Trip.m3u"]!["playlistID"]!);
        Assert.NotNull(written["trackPaths"]);
        Assert.NotNull(written["snapshots"]!["Nova Tides/Horizon/01 Départ.mp3"]!["duration"]);
    }
}

public class JsonWriterTests
{
    [Fact]
    public async Task LatestWinsEvenIfOlderArrivesLast()
    {
        using var dir = new TempDir();
        var url = dir.File("etat.json");
        var writer = new JsonWriter();
        var old = JsonWriter.NextSequence();
        var @new = JsonWriter.NextSequence();
        Assert.True(await writer.WriteAsync("nouveau"u8.ToArray(), url, @new));
        Assert.False(await writer.WriteAsync("ancien"u8.ToArray(), url, old));
        Assert.Equal("nouveau", File.ReadAllText(url));
    }

    [Fact]
    public void BlockingWriteCreatesFolderAndLeavesNoTemporaryFile()
    {
        using var dir = new TempDir();
        var url = dir.File("sous/dossier/sync.json");
        JsonWriter.Shared.WriteBlocking("ok"u8.ToArray(), url, JsonWriter.NextSequence());
        Assert.Equal("ok", File.ReadAllText(url));
        Assert.Single(Directory.GetFiles(dir.File("sous/dossier")));
    }
}

public class DowntifyTests
{
    sealed class Lib
    {
        public readonly TempDir Root;
        readonly HashSet<string> files = new();
        public Lib(TempDir root) { Root = root; Directory.CreateDirectory(root.File("Playlists")); }
        public void Track(string rel) { Fixtures.AddTrack(Root, rel); files.Add(rel); }
        public void M3u(string name, IEnumerable<string> paths) =>
            Root.Write($"Playlists/{name}.m3u", "#EXTM3U\n" + string.Join("\n", paths.Select(p => $"#EXTINF:60,x\n../{p}")));
        public Func<string, bool> Present { get { var f = files.ToHashSet(); return f.Contains; } }
    }

    static (TempDir, PlaylistStore, DowntifyImporter, Lib) Setup()
    {
        var dir = new TempDir("downtify");
        var store = new PlaylistStore(dir.File("data/playlists.json"), dir.File("data/Sauvegardes"));
        return (dir, store, new DowntifyImporter(), new Lib(dir));
    }

    static void Scan(DowntifyImporter importer, string root)
    {
        importer.SetM3us(M3UParser.Scan(root));
    }

    [Fact]
    public void ImportsOnceThenAppendsOnlyNewTracks()
    {
        var (dir, store, importer, lib) = Setup();
        using var _ = dir;
        lib.Track("A/1.mp3"); lib.Track("A/2.mp3"); lib.Track("A/3.mp3");
        lib.M3u("Road Trip", ["A/1.mp3", "A/2.mp3"]);
        Scan(importer, dir.Path);
        var events = importer.Sync(store, lib.Present);
        Assert.Equal([new DowntifyImporter.Event.Imported("Road Trip", 2)], events);
        var id = store.Playlists[0].Id;
        Assert.Equal("Road Trip.m3u", store.DowntifyFile(id));
        Assert.Empty(importer.Sync(store, lib.Present)); // importé une seule fois

        store.Rename(id, "Mon Road Trip");
        store.Remove(new HashSet<string> { "A/1.mp3" }, id);

        lib.M3u("Road Trip", ["A/1.mp3", "A/2.mp3", "A/3.mp3"]);
        Scan(importer, dir.Path);
        events = importer.Sync(store, lib.Present);
        Assert.Equal([new DowntifyImporter.Event.Appended("Mon Road Trip", 1)], events);
        Assert.Equal(["A/2.mp3", "A/3.mp3"], store.Get(id)!.TrackPaths); // le titre retiré n'est pas remis
        Assert.Equal("Mon Road Trip", store.Get(id)!.Name);
        Assert.Single(store.Playlists);
    }

    [Fact]
    public async Task NeverWritesIntoM3U()
    {
        var (dir, store, importer, lib) = Setup();
        using var _ = dir;
        lib.Track("A/1.mp3");
        lib.M3u("Liste", ["A/1.mp3"]);
        var url = dir.File("Playlists/Liste.m3u");
        var before = File.ReadAllBytes(url);
        var date = File.GetLastWriteTimeUtc(url);
        Scan(importer, dir.Path);
        importer.Sync(store, lib.Present);
        store.Remove(new HashSet<string> { "A/1.mp3" }, store.Playlists[0].Id);
        await store.FlushAsync();
        Assert.Equal(before, File.ReadAllBytes(url));
        Assert.Equal(date, File.GetLastWriteTimeUtc(url));
    }

    [Fact]
    public void TracksNotYetDownloadedArriveLater()
    {
        var (dir, store, importer, lib) = Setup();
        using var _ = dir;
        lib.Track("A/1.mp3");
        lib.M3u("Liste", ["A/1.mp3", "A/2.mp3"]);
        Scan(importer, dir.Path);
        importer.Sync(store, lib.Present);
        var id = store.Playlists[0].Id;
        Assert.Equal(["A/1.mp3"], store.Get(id)!.TrackPaths);
        lib.Track("A/2.mp3");
        Assert.Equal([new DowntifyImporter.Event.Appended("Liste", 1)], importer.Sync(store, lib.Present));
        Assert.Equal(["A/1.mp3", "A/2.mp3"], store.Get(id)!.TrackPaths);
    }

    [Fact]
    public void ExistingConvertedPlaylistIsLinkedWithoutDuplicate()
    {
        var (dir, store, importer, lib) = Setup();
        using var _ = dir;
        lib.Track("A/1.mp3"); lib.Track("A/2.mp3");
        lib.M3u("Soirée tranquille", ["A/1.mp3", "A/2.mp3"]);
        var old = store.Create("soiree Tranquille", ["A/1.mp3"])!;
        Scan(importer, dir.Path);
        Assert.Equal([new DowntifyImporter.Event.Linked("soiree Tranquille")], importer.Sync(store, lib.Present));
        Assert.Single(store.Playlists);
        Assert.Equal(["A/1.mp3"], store.Get(old.Id)!.TrackPaths);
        Assert.Equal("Soirée tranquille.m3u", store.DowntifyFile(old.Id));
    }

    [Fact]
    public void DeletedLinkedPlaylistIsNotRecreated()
    {
        var (dir, store, importer, lib) = Setup();
        using var _ = dir;
        lib.Track("A/1.mp3");
        lib.M3u("Liste", ["A/1.mp3"]);
        Scan(importer, dir.Path);
        importer.Sync(store, lib.Present);
        store.Delete(store.Playlists[0].Id);
        Assert.Empty(importer.Sync(store, lib.Present));
        Assert.Empty(store.Playlists);
    }

    [Fact]
    public async Task LinksSurviveRestart()
    {
        var (dir, store, importer, lib) = Setup();
        using var _ = dir;
        lib.Track("A/1.mp3");
        lib.M3u("Liste", ["A/1.mp3"]);
        Scan(importer, dir.Path);
        importer.Sync(store, lib.Present);
        await store.FlushAsync();
        var reopened = new PlaylistStore(dir.File("data/playlists.json"), dir.File("data/Sauvegardes"));
        var importer2 = new DowntifyImporter();
        Scan(importer2, dir.Path);
        Assert.Empty(importer2.Sync(reopened, lib.Present));
        Assert.Single(reopened.Playlists);
    }
}
