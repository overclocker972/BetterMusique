using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BetterMusique.Core.Model;
using BetterMusique.Core.Online;
using BetterMusique.Core.Playback;

namespace BetterMusique.Tests;

public class SettingsTests
{
    [Fact]
    public void DefaultsMatchTheMacVersion()
    {
        var d = new SettingsData();
        Assert.True(d.RestoreQueueOnLaunch);
        Assert.True(d.KeepPlayingWhenWindowClosed);
        Assert.Equal(0.5, d.GlassIntensity);
        Assert.False(d.EqEnabled);
        Assert.Equal("neutral", d.EqPresetID);
        Assert.Equal(PlayerBackdrop.Gradient, d.PlayerBackdrop);
        Assert.Equal(ScreenSaverMode.Turntable, d.ScreenSaverMode);
        Assert.True(d.ImportDowntifyPlaylists);
    }

    [Fact]
    public void SavedAndReloaded()
    {
        using var dir = new TempDir();
        var s = new AppSettings(dir.File("settings.json"));
        s.Update(d => { d.GlassIntensity = 0.8; d.PlayerBackdrop = PlayerBackdrop.Clip; d.CrossfadeSeconds = 4; });
        s.SetBand(0, 3.3);
        s.SaveBlocking();
        var again = new AppSettings(dir.File("settings.json"));
        Assert.Equal(0.8, again.Data.GlassIntensity);
        Assert.Equal(PlayerBackdrop.Clip, again.Data.PlayerBackdrop);
        Assert.Equal(3.5, again.Data.EqBands[0]); // arrondi au demi-dB
        Assert.Null(again.Data.EqPresetID);       // réglage manuel : aucun préréglage
        var raw = JsonNode.Parse(File.ReadAllBytes(dir.File("settings.json")))!;
        Assert.Equal("clip", (string)raw["playerBackdrop"]!);
        Assert.NotNull(raw["eqBands"]);
    }

    [Fact]
    public void OldOrDamagedFileKeepsWhatItCan()
    {
        var d = SettingsData.Parse(Encoding.UTF8.GetBytes(
            """{"glassIntensity": 7, "lyricsScale": "grand", "playerBackdrop": "inconnu", "showLyrics": false, "eqBands": [1,2]}"""));
        Assert.Equal(1, d.GlassIntensity);           // borné
        Assert.Equal(1, d.LyricsScale);              // valeur illisible → défaut
        Assert.Equal(PlayerBackdrop.Gradient, d.PlayerBackdrop);
        Assert.False(d.ShowLyrics);                  // ce qui est lisible est gardé
        Assert.Equal(10, d.EqBands.Length);
        Assert.Equal(0.5, SettingsData.Parse("pas du json"u8.ToArray()).GlassIntensity);
    }

    [Fact]
    public void PresetsCustomSaveRenameDelete()
    {
        using var dir = new TempDir();
        var s = new AppSettings(dir.File("settings.json"));
        var rock = EQPreset.BuiltIn.First(p => p.Id == "rock");
        s.ApplyPreset(rock);
        Assert.True(s.Data.EqEnabled);
        Assert.Equal("rock", s.Data.EqPresetID);
        s.SetBand(9, 0);
        var mine = s.SaveCustomPreset("Ma voiture")!;
        Assert.Equal(mine.Id, s.Data.EqPresetID);
        s.SetBand(0, -2);
        s.SaveCustomPreset("ma VOITURE"); // même nom : mis à jour, pas dupliqué
        Assert.Single(s.Data.CustomPresets);
        Assert.Equal(-2, s.Data.CustomPresets[0].Bands[0]);
        s.RenameCustomPreset(mine.Id, "Trajet");
        Assert.Equal("Trajet", s.Data.CustomPresets[0].Name);
        s.ResetToDefaults();
        Assert.Single(s.Data.CustomPresets); // gardés par « Réinitialiser »
        s.DeleteCustomPreset(mine.Id);
        Assert.Empty(s.Data.CustomPresets);
    }

    [Fact]
    public void BuiltInPresetsAreComplete()
    {
        Assert.Equal(16, EQPreset.BuiltIn.Count);
        Assert.All(EQPreset.BuiltIn, p => Assert.Equal(10, p.Bands.Length));
        Assert.Equal(EQPreset.BuiltIn.Count, EQPreset.BuiltIn.Select(p => p.Id).Distinct().Count());
        Assert.Equal(10, EQPreset.FrequencyLabels.Length);
    }

    [Fact]
    public void LoudnessGainBringsQuietAndLoudTogether()
    {
        float[] Sine(float amp) => Enumerable.Range(0, 44100 * 2).Select(i => amp * MathF.Sin(i * 0.05f)).ToArray();
        LoudnessMath.Measure M(float amp)
        {
            var acc = new LoudnessMath.Accumulator(44100, 1);
            acc.Add(Sine(amp));
            return acc.Result();
        }
        var quiet = M(0.25f);
        var loud = M(0.9f);
        Assert.True(quiet.GainDb > 0);
        Assert.True(loud.GainDb < 0);
        Assert.InRange(quiet.LoudnessDb + quiet.GainDb - (loud.LoudnessDb + loud.GainDb), -3, 3);
        Assert.True(quiet.GainDb <= 8);
    }

    [Fact]
    public void SharedNowPlayingExtrapolatesPosition()
    {
        var at = DateTime.UtcNow;
        var s = new SharedNowPlaying { IsPlaying = true, Position = 10, Duration = 200, UpdatedAt = at };
        Assert.Equal(15, s.LivePosition(at.AddSeconds(5)), 3);
        Assert.False(s.IsStale(at.AddSeconds(5)));
        Assert.True(s.IsStale(at.AddSeconds(500)));
        var json = Encoding.UTF8.GetString(BetterMusique.Core.Util.Json.Serialize(s with { Mode = ScreenSaverMode.Lyrics }));
        Assert.Contains("\"mode\": \"lyrics\"", json);
    }
}

// Recherche en ligne : aucun accès réseau, yt-dlp et ffmpeg sont remplacés par des faux.

static class OnlineFixtures
{
    public static JsonObject Entry(string id, string title, string channel, double? duration, long? views = null, string? live = null)
    {
        var e = new JsonObject
        {
            ["id"] = id, ["title"] = title, ["channel"] = channel, ["url"] = $"https://www.youtube.com/watch?v={id}",
            ["thumbnails"] = new JsonArray(
                new JsonObject { ["url"] = $"https://i.ytimg.com/{id}/small.jpg", ["width"] = 360 },
                new JsonObject { ["url"] = $"https://i.ytimg.com/{id}/medium.jpg", ["width"] = 720 },
                new JsonObject { ["url"] = $"https://i.ytimg.com/{id}/huge.jpg", ["width"] = 1920 }),
        };
        if (duration is { } d) e["duration"] = d;
        if (views is { } v) e["view_count"] = v;
        if (live != null) e["live_status"] = live;
        return e;
    }

    public static string Json(IEnumerable<JsonNode> entries, bool warning = true) =>
        (warning ? "WARNING: Your yt-dlp version is older than 90 days!\n" : "")
        + new JsonObject { ["_type"] = "playlist", ["entries"] = new JsonArray(entries.Select(e => e.DeepClone()).ToArray()) }.ToJsonString();

    public static List<JsonNode> VelvetYouTube =>
    [
        Entry("demoVid0001", "Mira - Lady Velvet (feat. Lina)", "Mira 270", 132, 29_049_661),
        Entry("demoVid0002", "The VELVET Métiers d’art 2027 Show in Rome — VELVET Shows", "VELVET", 1461, 127_492, "was_live"),
        Entry("demoVid0003", "Zola - VELVET (Official Music Video)", "Zola", 190, 167_910_708),
        Entry("demoVid0004", "Lady Velvet (avec une actrice célèbre) - Biopic - Partie 2 en français", "Films & Séries ", 6324, 100_135),
        Entry("demoVid0005", "Zola - VELVET (Lyrics)", "7clouds", 189, 34_392_918),
        Entry("demoVid0006", "Lady Velvet: What secrets does the woman who revolutionized fashion hold? | Documentary", "Portraits du Monde", 3201, 74_459),
    ];

    public static List<JsonNode> VelvetSoundCloud =>
    [
        new JsonObject { ["id"] = 1471154653, ["title"] = "Lady Velvet", ["uploader"] = "Rico Varon", ["duration"] = 208.148,
            ["url"] = "https://api.soundcloud.com/tracks/1471154653", ["webpage_url"] = "https://soundcloud.com/rico/lady-velvet" },
        new JsonObject { ["id"] = 483613233, ["title"] = "Lady Velvet (feat. Foxy Red)", ["uploader"] = "Nina Star", ["duration"] = 30.0,
            ["url"] = "https://api.soundcloud.com/tracks/483613233", ["webpage_url"] = "https://soundcloud.com/nina/lady-velvet" },
    ];

    public static OnlineTools Fake => new("/fake/yt-dlp", "/fake/ffmpeg", null);
}

/// <summary>Simule yt-dlp (recherche ou téléchargement) et ffmpeg (copie l'entrée vers la sortie).</summary>
sealed class FakeRunner : ICommandRunner
{
    public Func<OnlineSource, string> SearchOutput { get; set; } = _ => OnlineFixtures.Json([]);
    public string DownloadInfo { get; set; } = """{"title": "Mira - Lady Velvet (feat. Lina)", "channel": "Mira 270", "duration": 132, "upload_date": "20250314"}""";
    public string? FailDownload { get; set; }
    public string? FailOnlyUrlsContaining { get; set; }
    public List<(string Exe, List<string> Args)> Calls { get; } = new();

    public Task<CommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, Action<string>? onLine, CancellationToken ct)
    {
        var exe = Path.GetFileName(executable);
        lock (Calls) Calls.Add((exe, arguments.ToList()));
        if (exe == "ffmpeg")
        {
            var i = arguments.ToList().IndexOf("-i");
            var output = arguments[^1];
            File.Copy(arguments[i + 1], output, true);
            return Task.FromResult(new CommandResult(0, "", ""));
        }
        var last = arguments[^1];
        if (last.StartsWith("ytsearch") || last.StartsWith("scsearch"))
            return Task.FromResult(new CommandResult(0, SearchOutput(last.StartsWith("yt") ? OnlineSource.Youtube : OnlineSource.Soundcloud), ""));
        if (FailDownload != null && (FailOnlyUrlsContaining == null || last.Contains(FailOnlyUrlsContaining)))
            return Task.FromResult(new CommandResult(1, "", $"WARNING: x\nERROR: {FailDownload}\n"));
        var args = arguments.ToList();
        var template = args[args.IndexOf("-o") + 1];
        var ext = args[args.IndexOf("--audio-format") + 1];
        File.WriteAllBytes(template.Replace("%(ext)s", ext), Fixtures.Wav(0.2));
        File.WriteAllBytes(template.Replace("%(ext)s", "jpg"), [0xFF, 0xD8, 0xFF, 0xD9]);
        foreach (var p in new[] { "  0.0%", " 42.5%", "100.0%" }) onLine?.Invoke($"BMPROG {p}");
        onLine?.Invoke(DownloadInfo);
        return Task.FromResult(new CommandResult(0, "BMPROG 100.0%\n" + DownloadInfo + "\n", ""));
    }
}

public class OnlineParsingTests
{
    [Fact]
    public void ParsesYouTubeSearchDespiteWarnings()
    {
        var results = OnlineSearchParser.Parse(OnlineFixtures.Json(OnlineFixtures.VelvetYouTube), OnlineSource.Youtube);
        Assert.Equal(6, results.Count);
        var first = results[0];
        Assert.Equal("youtube:demoVid0001", first.Id);
        Assert.Equal("https://www.youtube.com/watch?v=demoVid0001", first.Url);
        Assert.Equal(132, first.Duration);
        Assert.Equal(29_049_661, first.ViewCount);
        Assert.Equal("https://i.ytimg.com/demoVid0001/medium.jpg", first.Thumbnail);
        Assert.True(results[1].IsLive);
        Assert.Equal(Enumerable.Range(0, 6), results.Select(r => r.Rank));
    }

    [Fact]
    public void ParsesSoundCloudWithPublicPageAndNumericId()
    {
        var results = OnlineSearchParser.Parse(OnlineFixtures.Json(OnlineFixtures.VelvetSoundCloud), OnlineSource.Soundcloud);
        Assert.Equal(2, results.Count);
        Assert.Equal("soundcloud:1471154653", results[0].Id);
        Assert.Equal("https://soundcloud.com/rico/lady-velvet", results[0].Url);
        Assert.Equal("Rico Varon", results[0].Uploader);
    }

    [Fact]
    public void GarbageOrEmptyOutputGivesNoResults()
    {
        Assert.Empty(OnlineSearchParser.Parse("", OnlineSource.Youtube));
        Assert.Empty(OnlineSearchParser.Parse("ERROR: unable to download", OnlineSource.Youtube));
        Assert.Empty(OnlineSearchParser.Parse("{ pas du json", OnlineSource.Youtube));
    }

    [Fact]
    public void DownloadedInfoAndProgress()
    {
        var info = DownloadedInfo.Parse("""{"title":"X","upload_date":"20250314","channel":"C","duration":131}""");
        Assert.Equal(2025, info?.Year);
        Assert.Equal("C", info?.Uploader);
        var music = DownloadedInfo.Parse("""{"title":"X","track":"Lady Velvet","artists":["Mira","Lina"],"album":"Album","release_year":2024}""");
        Assert.Equal("Mira, Lina", music?.Artist);
        Assert.Equal(2024, music?.Year);
        Assert.Null(DownloadedInfo.Parse("BMPROG 10%"));
        Assert.Equal(0.425, DownloadProgressParser.Progress("BMPROG  42.5%")!.Value, 6);
        Assert.Equal(1, DownloadProgressParser.Progress("BMPROG 100.0%"));
        Assert.Null(DownloadProgressParser.Progress("BMPROG   N/A"));
        Assert.Null(DownloadProgressParser.Progress("[download] 42%"));
    }
}

public class OnlineRankingTests
{
    static List<OnlineResult> All() =>
        OnlineSearchParser.Parse(OnlineFixtures.Json(OnlineFixtures.VelvetYouTube), OnlineSource.Youtube)
            .Concat(OnlineSearchParser.Parse(OnlineFixtures.Json(OnlineFixtures.VelvetSoundCloud), OnlineSource.Soundcloud)).ToList();

    static OnlineResult R(string id, string title, string channel, double d, bool live = false, int rank = 0, long? views = null) =>
        new(id, OnlineSource.Youtube, "u", title, channel, d, views, null, live, rank, null, null);

    [Fact]
    public void VelvetPicksASongNotADocumentary()
    {
        var ranked = OnlineRanker.Rank(All(), "Lady Velvet");
        Assert.Contains("youtube:demoVid0001", ranked.Take(2).Select(r => r.Id));
        Assert.Equal(new HashSet<string> { "youtube:demoVid0002", "youtube:demoVid0004", "youtube:demoVid0006", "soundcloud:483613233" },
            ranked.TakeLast(4).Select(r => r.Id).ToHashSet());
    }

    [Fact]
    public void ArtistInQueryWins()
    {
        Assert.Equal("soundcloud:1471154653", OnlineRanker.Rank(All(), "Lady Velvet Rico Varon")[0].Id);
        Assert.Equal("youtube:demoVid0001", OnlineRanker.Rank(All(), "Mira Lady Velvet")[0].Id);
    }

    [Fact]
    public void RemixPenalizedUnlessAsked()
    {
        var original = R("youtube:o", "Artiste - Morceau", "Artiste", 200, rank: 1, views: 1000);
        var remix = R("youtube:r", "Artiste - Morceau (Remix)", "DJ", 200, rank: 0, views: 1000);
        Assert.Equal("youtube:o", OnlineRanker.Rank([remix, original], "Artiste Morceau")[0].Id);
        Assert.Equal("youtube:r", OnlineRanker.Rank([remix, original], "Artiste Morceau remix")[0].Id);
    }

    [Fact]
    public void TopicChannelAndLoopsAndLives()
    {
        var ranked = OnlineRanker.Rank([R("l", "Artiste - Morceau 1 hour", "Fan", 3600), R("v", "Artiste - Morceau", "Artiste", 210, live: true),
            R("t", "Morceau", "Artiste - Topic", 210)], "Artiste Morceau");
        Assert.Equal(["t", "v", "l"], ranked.Select(r => r.Id));
        Assert.True(OnlineRanker.Score(R("h", "Artiste - À l'heure", "Artiste", 200), "a l heure") > 40);
    }

    [Fact]
    public void PlausibleAndAmbiguous()
    {
        var ranked = OnlineRanker.Rank(All(), "Lady Velvet");
        var ids = OnlineRanker.Plausible(ranked, "Lady Velvet").Select(r => r.Id).ToList();
        Assert.Contains("youtube:demoVid0001", ids);
        Assert.Contains("soundcloud:1471154653", ids);
        Assert.DoesNotContain("youtube:demoVid0004", ids);
        Assert.False(OnlineRanker.IsAmbiguous(ranked.Take(1).ToList(), "Lady Velvet"));
        Assert.True(OnlineRanker.IsAmbiguous(ranked, "Lady Velvet"));
    }
}

public class OnlineTextTests
{
    [Fact]
    public void CleanTitleRemovesNoiseButKeepsFeat()
    {
        Assert.Equal("Zola - VELVET", OnlineText.CleanTitle("Zola - VELVET (Official Music Video)"));
        Assert.Equal("Mira - Lady Velvet (feat. Lina)", OnlineText.CleanTitle("Mira - Lady Velvet (feat. Lina) [Clip Officiel]"));
        Assert.Equal("Song", OnlineText.CleanTitle("Song (Lyrics) | 7clouds"));
        Assert.Equal("Morceau (Remix)", OnlineText.CleanTitle("Morceau (Remix)"));
        Assert.Equal("Titre", OnlineText.CleanTitle("Titre 【Official Audio】"));
        Assert.Equal("Titre", OnlineText.CleanTitle("Titre (Vidéo Officielle) (HD)"));
    }

    [Fact]
    public void GuessArtistAndTitle()
    {
        TrackGuess G(string title, string channel, OnlineSource source = OnlineSource.Youtube, string? artist = null, string? track = null) =>
            new OnlineResult("x", source, "u", title, channel, 200, null, null, false, 0, artist, track).Guess;
        Assert.Equal(new TrackGuess("Mira", "Lady Velvet (feat. Lina)"), G("Mira - Lady Velvet (feat. Lina)", "Mira 270"));
        Assert.Equal(new TrackGuess("Rico Varon", "Lady Velvet"), G("Lady Velvet", "Rico Varon - Topic"));
        Assert.Equal(new TrackGuess("Rico Varon", "Lady Velvet"), G("Lady Velvet", "Rico Varon", OnlineSource.Soundcloud));
        Assert.Equal(new TrackGuess("Alma", "Hello"), G("Hello (Official Video)", "AlmaVEVO"));
        Assert.Equal(new TrackGuess("Vrai Artiste", "Vrai Titre"), G("Clip", "Chaîne", artist: "Vrai Artiste", track: "Vrai Titre"));
        Assert.Equal(new TrackGuess("Rico Varón", "Lady Velvet (feat. Blue Rabbit)"), G("Rico Varón ft. Blue Rabbit - Lady Velvet (Visualizer)", "3MEN2 KBRN"));
        Assert.Equal(new TrackGuess("Mira", "Lady Velvet (feat. Lina)"), G("Mira feat. Lina - Lady Velvet (feat. Lina)", "Mira 270"));
        Assert.Equal(new TrackGuess("Mira", "Lady Velvet (feat. Lina Queen)"), G("Mira Ft Lina Queen - Lady Velvet", "Ti Reupload", OnlineSource.Soundcloud));
    }

    [Fact]
    public void MetadataPrefersSiteTagsAndUsesTitleAsSingleAlbum()
    {
        var guess = new TrackGuess("Mira", "Lady Velvet (feat. Lina)");
        Assert.Equal(new DownloadMetadata("Lady Velvet (feat. Lina)", "Mira", "Lady Velvet (feat. Lina)", 2025),
            DownloadMetadata.Resolve(guess, new DownloadedInfo(Title: "x", Year: 2025)));
        var music = DownloadMetadata.Resolve(guess, new DownloadedInfo(Artist: "MIRA", Track: "Lady Velvet", Album: "Petit Chef"));
        Assert.Equal(("MIRA", "Lady Velvet", "Petit Chef"), (music.Artist, music.Title, music.Album));
        var multi = DownloadMetadata.Resolve(guess, new DownloadedInfo(Artist: "Mira, Lina", Track: "Lady Velvet", Artists: ["Mira", "Lina"]));
        Assert.Equal(("Mira", "Lady Velvet (feat. Lina)"), (multi.Artist, multi.Title));
        var reupload = DownloadMetadata.Resolve(new TrackGuess("Mira", "Lady Velvet (feat. Lina Queen)"),
            new DownloadedInfo(Artist: "Ti Reupload", Track: "Mira Ft Lina Queen - Lady Velvet", Album: "x"), OnlineSource.Soundcloud);
        Assert.Equal(new DownloadMetadata("Lady Velvet (feat. Lina Queen)", "Mira", "Lady Velvet (feat. Lina Queen)", null), reupload);
    }

    [Fact]
    public void PathsAreSafeForWindowsAndFollowDowntifyLayout()
    {
        var m = new DownloadMetadata("Why? / Because: \"yes\"", "AB/CD", "...Album.", null);
        Assert.Equal("AB_CD/Album/AB_CD - Why_ _ Because_ _yes_.m4a", m.RelativePath("m4a"));
        Assert.Equal("Inconnu", OnlineText.SafeFileName("   "));
        Assert.Equal(120, OnlineText.SafeFileName(new string('a', 300)).Length);
        Assert.Equal("_CON", OnlineText.SafeFileName("CON")); // nom réservé de Windows
    }

    [Fact]
    public void UniquePathAddsNumber()
    {
        using var dir = new TempDir("online-unique");
        dir.Write("A/B/A - T.m4a", "x");
        dir.Write("A/B/A - T (2).m4a", "x");
        Assert.Equal("A/B/A - T (3).m4a", OnlineDownloader.UniquePath("A/B/A - T.m4a", dir.Path));
        Assert.Equal("A/B/Autre.m4a", OnlineDownloader.UniquePath("A/B/Autre.m4a", dir.Path));
    }

    [Fact]
    public void LyricsTitleWithoutFeaturing()
    {
        Assert.Equal("Lady Velvet", LyricsFetcher.BaseTitle("Lady Velvet (feat. Lina)"));
        Assert.Equal("Song", LyricsFetcher.BaseTitle("Song [ft. X]"));
        Assert.Equal("Featuring", LyricsFetcher.BaseTitle("Featuring"));
    }
}

public class OnlineDownloadTests
{
    static OnlineResult Mira() => OnlineSearchParser.Parse(OnlineFixtures.Json(OnlineFixtures.VelvetYouTube), OnlineSource.Youtube)[0];

    static OnlineDownloader Downloader(FakeRunner runner, TempDir work, Func<DownloadMetadata, double?, CancellationToken, Task<string?>>? lyrics = null) =>
        new(OnlineFixtures.Fake, runner) { WorkBase = work.Path, LyricsFetcher = lyrics ?? ((_, _, _) => Task.FromResult<string?>(null)) };

    [Fact]
    public async Task DownloadTagsAndFilesLikeDowntify()
    {
        using var music = new TempDir("online-music");
        using var work = new TempDir("online-work");
        var runner = new FakeRunner();
        var d = Downloader(runner, work, (meta, duration, _) => Task.FromResult<string?>($"[ar:{meta.Artist}]\n[00:01.00]Ligne ({(int)(duration ?? 0)} s)\n"));
        var stages = new List<DownloadStage>();
        var (path, meta) = await d.DownloadAsync(Mira(), DownloadFormat.M4a, music.Path, true, s => { lock (stages) stages.Add(s); }, default);

        Assert.Equal("Mira/Lady Velvet (feat. Lina)/Mira - Lady Velvet (feat. Lina).m4a", path);
        Assert.Equal(new DownloadMetadata("Lady Velvet (feat. Lina)", "Mira", "Lady Velvet (feat. Lina)", 2025), meta);
        Assert.True(File.Exists(music.File(path)));
        Assert.True(File.Exists(music.File("Mira/Lady Velvet (feat. Lina)/cover.jpg")));
        var lrc = File.ReadAllText(music.File("Mira/Lady Velvet (feat. Lina)/Mira - Lady Velvet (feat. Lina).lrc"));
        Assert.Contains("[ar:Mira]", lrc);
        Assert.Contains("132 s", lrc);
        Assert.Empty(Directory.GetFileSystemEntries(work.Path));
        Assert.Contains(new DownloadStage.Downloading(0.425), stages);
        Assert.IsType<DownloadStage.Finishing>(stages[^1]);

        var yt = runner.Calls.First(c => c.Exe == "yt-dlp").Args;
        Assert.Contains("--ignore-config", yt);
        Assert.Contains("--no-playlist", yt);
        Assert.Equal("https://www.youtube.com/watch?v=demoVid0001", yt[^1]);
        var tag = runner.Calls.Last(c => c.Exe == "ffmpeg").Args;
        Assert.Contains("artist=Mira", tag);
        Assert.Contains("album=Lady Velvet (feat. Lina)", tag);
        Assert.Contains("date=2025", tag);
        Assert.Contains("attached_pic", tag);
    }

    [Fact]
    public async Task ExistingCoverIsKeptAndSecondDownloadGetsNewName()
    {
        using var music = new TempDir("online-music");
        using var work = new TempDir("online-work");
        var d = Downloader(new FakeRunner(), work);
        music.Write("Mira/Lady Velvet (feat. Lina)/folder.jpg", "pochette existante");
        var first = await d.DownloadAsync(Mira(), DownloadFormat.Mp3, music.Path, true, _ => { }, default);
        var second = await d.DownloadAsync(Mira(), DownloadFormat.Mp3, music.Path, true, _ => { }, default);
        Assert.EndsWith("Mira - Lady Velvet (feat. Lina).mp3", first.Path);
        Assert.EndsWith("Mira - Lady Velvet (feat. Lina) (2).mp3", second.Path);
        Assert.False(File.Exists(music.File("Mira/Lady Velvet (feat. Lina)/cover.jpg")));
    }

    [Fact]
    public async Task YtDlpErrorIsReportedAndNothingIsWritten()
    {
        using var music = new TempDir("online-music");
        using var work = new TempDir("online-work");
        var d = Downloader(new FakeRunner { FailDownload = "[youtube] demoVid0001: Video unavailable" }, work);
        var e = await Assert.ThrowsAsync<OnlineException>(() => d.DownloadAsync(Mira(), DownloadFormat.M4a, music.Path, false, _ => { }, default));
        Assert.Equal("[youtube] demoVid0001: Video unavailable", e.Message);
        Assert.Empty(Directory.GetFileSystemEntries(music.Path));
    }

    [Fact]
    public async Task MissingToolsAreExplained()
    {
        var d = new OnlineDownloader(new OnlineTools(null, null, null), new FakeRunner());
        var e = await Assert.ThrowsAsync<OnlineException>(() => d.SearchAsync("x", OnlineSource.Youtube, 3, default));
        Assert.Equal(OnlineException.Kind.ToolsMissing, e.ErrorKind);
        Assert.Contains("yt-dlp", e.Message);
    }

    [Fact]
    public void NodeIsGivenToYtDlpWhenInstalled()
    {
        var args = OnlineDownloader.CommonArgs(new OnlineTools("/y", "/f", "/opt/node"));
        Assert.Equal("node:/opt/node", args[args.IndexOf("--js-runtimes") + 1]);
        Assert.DoesNotContain("--js-runtimes", OnlineDownloader.CommonArgs(OnlineFixtures.Fake));
    }

    static OnlineMusicStore Store(TempDir music, TempDir work, FakeRunner runner)
    {
        var s = new OnlineMusicStore(OnlineFixtures.Fake)
        {
            RootProvider = () => music.Path,
            ToolLocator = () => OnlineFixtures.Fake,
        };
        s.MakeDownloader = t => Downloader(runner, work);
        return s;
    }

    [Fact]
    public async Task DownloadQueueFinishesAndNotifies()
    {
        using var music = new TempDir("online-music");
        using var work = new TempDir("online-work");
        var store = Store(music, work, new FakeRunner());
        var notified = new List<string>();
        store.Downloaded += item => { if (item.State is DownloadState.Done d) notified.Add(d.Path); };
        store.Download(Mira());
        store.Download(Mira()); // doublon ignoré tant que le premier est en cours
        Assert.Single(store.Downloads);
        Assert.True(await Fixtures.WaitUntil(() => store.ActiveDownloads == 0));
        Assert.Equal(["Mira/Lady Velvet (feat. Lina)/Mira - Lady Velvet (feat. Lina).m4a"], notified);
        store.ClearFinished();
        Assert.Empty(store.Downloads);
    }

    [Fact]
    public async Task DrmProtectedSoundCloudFallsBackToYouTube()
    {
        using var music = new TempDir("online-music");
        using var work = new TempDir("online-work");
        var runner = new FakeRunner
        {
            FailDownload = "[soundcloud] 1471154653: This video is DRM protected",
            FailOnlyUrlsContaining = "soundcloud",
            SearchOutput = source => source == OnlineSource.Youtube
                ? OnlineFixtures.Json([OnlineFixtures.Entry("rico1", "Lady Velvet", "Rico Varon - Topic", 208, 5_000_000),
                    OnlineFixtures.Entry("other", "Autre chose", "X", 200)])
                : OnlineFixtures.Json(OnlineFixtures.VelvetSoundCloud),
        };
        var store = Store(music, work, runner);
        var rico = OnlineSearchParser.Parse(OnlineFixtures.Json(OnlineFixtures.VelvetSoundCloud), OnlineSource.Soundcloud)[0];
        store.Download(rico);
        Assert.True(await Fixtures.WaitUntil(() => store.ActiveDownloads == 0));
        var item = store.Downloads[0];
        Assert.Equal("youtube:rico1", item.Fallback?.Id);
        Assert.Equal("SoundCloud a refusé (protégé par DRM), essai sur YouTube", item.Note);
        Assert.Equal(new DownloadState.Done("Rico Varon/Lady Velvet/Rico Varon - Lady Velvet.m4a"), item.State);
    }

    [Fact]
    public async Task NoFallbackToADifferentSongAndRetry()
    {
        using var music = new TempDir("online-music");
        using var work = new TempDir("online-work");
        var runner = new FakeRunner
        {
            FailDownload = "Video unavailable",
            SearchOutput = _ => OnlineFixtures.Json([OnlineFixtures.Entry("x", "Tout autre morceau", "Y", 200)]),
        };
        var store = Store(music, work, runner);
        store.Download(Mira());
        Assert.True(await Fixtures.WaitUntil(() => store.ActiveDownloads == 0));
        Assert.Equal(new DownloadState.Failed("Video unavailable"), store.Downloads[0].State);
        Assert.Null(store.Downloads[0].Fallback);
        runner.FailDownload = null;
        store.Retry(store.Downloads[0].Id);
        Assert.True(await Fixtures.WaitUntil(() => store.Downloads[0].State is DownloadState.Done));
    }

    [Fact]
    public async Task SearchRanksAndAutoDownloadsTheBest()
    {
        using var music = new TempDir("online-music");
        using var work = new TempDir("online-work");
        var runner = new FakeRunner
        {
            SearchOutput = s => s == OnlineSource.Youtube ? OnlineFixtures.Json(OnlineFixtures.VelvetYouTube) : OnlineFixtures.Json(OnlineFixtures.VelvetSoundCloud),
        };
        var store = Store(music, work, runner);
        store.SettingsProvider = () => new SettingsData { OnlineAutoDownload = true };
        store.Search("Lady Velvet");
        Assert.True(await Fixtures.WaitUntil(() => store.Downloads.Count == 1 && !store.Downloads[0].State.IsActive));
        Assert.Equal(store.BestId, store.Downloads[0].Result.Id);
        Assert.Equal(8, store.Results.Count);
    }
}

public class ProcessRunnerTests
{
    [Fact]
    public async Task CapturesOutputLinesAndStatus()
    {
        var (exe, args) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", "echo un& echo deux& echo oups 1>&2& exit 3" })
            : ("/bin/sh", new[] { "-c", "echo un; echo deux; echo oups >&2; exit 3" });
        var lines = new List<string>();
        var r = await new ProcessRunner().RunAsync(exe, args, l => { lock (lines) lines.Add(l.Trim()); }, default);
        Assert.Equal(3, r.Status);
        Assert.Equal(["un", "deux"], lines);
        Assert.Equal("oups", r.ErrorSummary);
    }

    [Fact]
    public async Task CancellationStopsTheProcess()
    {
        var (exe, args) = OperatingSystem.IsWindows()
            ? ("powershell.exe", new[] { "-NoProfile", "-Command", "Start-Sleep -Seconds 30" })
            : ("/bin/sleep", new[] { "30" });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var start = DateTime.UtcNow;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(exe, args, null, cts.Token));
        Assert.True(DateTime.UtcNow - start < TimeSpan.FromSeconds(10));
    }
}
