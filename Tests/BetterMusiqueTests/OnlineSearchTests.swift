import Foundation
import Testing
@testable import BetterMusique

// Recherche en ligne : aucun accès réseau, yt-dlp et ffmpeg sont remplacés par des faux.
// Les fichiers « téléchargés » vont dans un dossier temporaire, jamais dans le vrai dossier musique.

// MARK: - Données de test (forme réelle de `yt-dlp --flat-playlist -J`)

enum OnlineFixtures {
    static func entry(_ id: String, _ title: String, channel: String, duration: Double?, views: Int? = nil,
                      live: String? = nil, extra: [String: Any] = [:]) -> [String: Any] {
        var e: [String: Any] = ["id": id, "title": title, "channel": channel, "url": "https://www.youtube.com/watch?v=\(id)",
                                "thumbnails": [["url": "https://i.ytimg.com/\(id)/small.jpg", "width": 360, "height": 202],
                                               ["url": "https://i.ytimg.com/\(id)/medium.jpg", "width": 720, "height": 404],
                                               ["url": "https://i.ytimg.com/\(id)/huge.jpg", "width": 1920, "height": 1080]]]
        if let duration { e["duration"] = duration }
        if let views { e["view_count"] = views }
        if let live { e["live_status"] = live }
        for (k, v) in extra { e[k] = v }
        return e
    }

    static func json(_ entries: [[String: Any]], warning: Bool = true) -> String {
        let data = try! JSONSerialization.data(withJSONObject: ["_type": "playlist", "entries": entries])
        let prefix = warning ? "WARNING: Your yt-dlp version is older than 90 days!\n" : ""
        return prefix + String(decoding: data, as: UTF8.self)
    }

    /// Ce que YouTube renvoie vraiment pour « Lady Velvet » (documentaires et biopic compris).
    static var velvetYouTube: [[String: Any]] { [
        entry("demoVid0001", "Mira - Lady Velvet (feat. Lina)", channel: "Mira 270", duration: 132, views: 29_049_661),
        entry("demoVid0002", "The VELVET Métiers d’art 2027 Show in Rome — VELVET Shows", channel: "VELVET", duration: 1461, views: 127_492, live: "was_live"),
        entry("demoVid0003", "Zola - VELVET (Official Music Video)", channel: "Zola", duration: 190, views: 167_910_708),
        entry("demoVid0004", "Lady Velvet (avec une actrice célèbre) - Biopic - Partie 2 en français", channel: "Films & Séries ", duration: 6324, views: 100_135),
        entry("demoVid0005", "Zola - VELVET (Lyrics)", channel: "7clouds", duration: 189, views: 34_392_918),
        entry("demoVid0006", "Lady Velvet: What secrets does the woman who revolutionized fashion hold? | Documentary", channel: "Portraits du Monde", duration: 3201, views: 74_459)
    ] }

    static var velvetSoundCloud: [[String: Any]] { [
        ["id": 1471154653, "title": "Lady Velvet", "uploader": "Rico Varon", "duration": 208.148,
         "url": "https://api.soundcloud.com/tracks/1471154653", "webpage_url": "https://soundcloud.com/rico/lady-velvet"],
        ["id": 483613233, "title": "Lady Velvet (feat. Foxy Red)", "uploader": "Nina Star", "duration": 30.0,
         "url": "https://api.soundcloud.com/tracks/483613233", "webpage_url": "https://soundcloud.com/nina/lady-velvet"]
    ] }
}

// MARK: - Faux yt-dlp / ffmpeg

/// Simule yt-dlp (recherche ou téléchargement) et ffmpeg (copie l'entrée vers la sortie).
struct FakeRunner: CommandRunning {
    var searchOutput: @Sendable (OnlineSource) -> String = { _ in OnlineFixtures.json([]) }
    var downloadInfo = #"{"title": "Mira - Lady Velvet (feat. Lina)", "channel": "Mira 270", "duration": 132, "upload_date": "20250314"}"#
    var failDownload: String?
    /// Échec seulement pour ces URL (ex. « soundcloud »), nil = toutes.
    var failOnlyURLsContaining: String?
    var calls: Calls = Calls()

    final class Calls: @unchecked Sendable {
        private let lock = NSLock()
        private var list: [(String, [String])] = []
        func add(_ exe: String, _ args: [String]) { lock.withLock { list.append((exe, args)) } }
        var all: [(String, [String])] { lock.withLock { list } }
    }

    func run(_ executable: URL, _ arguments: [String], onLine: (@Sendable (String) -> Void)?) async throws -> CommandResult {
        let exe = executable.lastPathComponent
        calls.add(exe, arguments)
        if exe == "ffmpeg" {
            guard let i = arguments.firstIndex(of: "-i"), let out = arguments.last else { return CommandResult(status: 1, stdout: "", stderr: "") }
            try? FileManager.default.removeItem(atPath: out)
            try FileManager.default.copyItem(atPath: arguments[i + 1], toPath: out)
            return CommandResult(status: 0, stdout: "", stderr: "")
        }
        // yt-dlp
        if let last = arguments.last, last.hasPrefix("ytsearch") || last.hasPrefix("scsearch") {
            return CommandResult(status: 0, stdout: searchOutput(last.hasPrefix("yt") ? .youtube : .soundcloud), stderr: "")
        }
        if let failDownload, failOnlyURLsContaining.map({ arguments.last?.contains($0) ?? false }) ?? true {
            return CommandResult(status: 1, stdout: "", stderr: "WARNING: x\nERROR: \(failDownload)\n")
        }
        guard let o = arguments.firstIndex(of: "-o"), let fmtIdx = arguments.firstIndex(of: "--audio-format") else {
            return CommandResult(status: 2, stdout: "", stderr: "ERROR: arguments inattendus")
        }
        let template = arguments[o + 1]
        let ext = arguments[fmtIdx + 1]
        let audio = template.replacingOccurrences(of: "%(ext)s", with: ext)
        let thumb = template.replacingOccurrences(of: "%(ext)s", with: "jpg")
        try Fixtures.wav(seconds: 0.2).write(to: URL(fileURLWithPath: audio))
        try Data([0xFF, 0xD8, 0xFF, 0xD9]).write(to: URL(fileURLWithPath: thumb))
        for p in ["  0.0%", " 42.5%", "100.0%"] { onLine?("BMPROG \(p)") }
        let json = downloadInfo
        onLine?(json)
        return CommandResult(status: 0, stdout: "BMPROG 100.0%\n" + json + "\n", stderr: "")
    }
}

extension OnlineTools {
    static let fake = OnlineTools(ytDlp: URL(fileURLWithPath: "/fake/yt-dlp"), ffmpeg: URL(fileURLWithPath: "/fake/ffmpeg"), node: nil)
}

private final class StageLog: @unchecked Sendable {
    private let lock = NSLock()
    private var stages: [DownloadStage] = []
    func add(_ s: DownloadStage) { lock.withLock { stages.append(s) } }
    var all: [DownloadStage] { lock.withLock { stages } }
}

// MARK: - Lecture des résultats

@Suite struct OnlineParsingTests {
    @Test func parsesYouTubeSearchDespiteWarnings() {
        let results = OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetYouTube), source: .youtube)
        #expect(results.count == 6)
        let first = results[0]
        #expect(first.id == "youtube:demoVid0001")
        #expect(first.url == "https://www.youtube.com/watch?v=demoVid0001")
        #expect(first.duration == 132)
        #expect(first.viewCount == 29_049_661)
        #expect(first.thumbnail == "https://i.ytimg.com/demoVid0001/medium.jpg")   // la plus grande ≤ 800 px
        #expect(results[1].isLive)
        #expect(results.map(\.rank) == Array(0..<6))
    }

    @Test func parsesSoundCloudWithPublicPageAndNumericID() {
        let results = OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetSoundCloud), source: .soundcloud)
        #expect(results.count == 2)
        #expect(results[0].id == "soundcloud:1471154653")
        #expect(results[0].url == "https://soundcloud.com/rico/lady-velvet")
        #expect(results[0].uploader == "Rico Varon")
    }

    @Test func garbageOrEmptyOutputGivesNoResults() {
        #expect(OnlineSearchParser.parse("", source: .youtube).isEmpty)
        #expect(OnlineSearchParser.parse("ERROR: unable to download", source: .youtube).isEmpty)
        #expect(OnlineSearchParser.parse("{ pas du json", source: .youtube).isEmpty)
    }

    @Test func duplicatesAndEntriesWithoutTitleAreSkipped() {
        let e = OnlineFixtures.entry("a", "Titre", channel: "C", duration: 200)
        var noTitle = OnlineFixtures.entry("b", "", channel: "C", duration: 200)
        noTitle["title"] = ""
        let results = OnlineSearchParser.parse(OnlineFixtures.json([e, e, noTitle]), source: .youtube)
        #expect(results.map(\.id) == ["youtube:a"])
    }

    @Test func downloadedInfoReadsYearFromUploadDate() {
        let info = DownloadedInfo.parse(#"{"title":"X","upload_date":"20250314","channel":"C","duration":131}"#)
        #expect(info?.year == 2025)
        #expect(info?.uploader == "C")
        let music = DownloadedInfo.parse(#"{"title":"X","track":"Lady Velvet","artists":["Mira","Lina"],"album":"Album","release_year":2024}"#)
        #expect(music?.artist == "Mira, Lina")
        #expect(music?.year == 2024)
        #expect(DownloadedInfo.parse("BMPROG 10%") == nil)
    }

    @Test func progressLines() {
        #expect(DownloadProgressParser.progress("BMPROG  42.5%") == 0.425)
        #expect(DownloadProgressParser.progress("BMPROG 100.0%") == 1)
        #expect(DownloadProgressParser.progress("BMPROG   N/A") == nil)
        #expect(DownloadProgressParser.progress("[download] 42%") == nil)
    }
}

// MARK: - Classement

@Suite struct OnlineRankingTests {
    private func all() -> [OnlineResult] {
        OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetYouTube), source: .youtube)
            + OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetSoundCloud), source: .soundcloud)
    }

    @Test func velvetPicksASongNotADocumentary() {
        let ranked = OnlineRanker.rank(all(), query: "Lady Velvet")
        let top2 = Set(ranked.prefix(2).map(\.id))
        #expect(top2.contains("youtube:demoVid0001"))         // Mira
        // Documentaires, biopic, défilé et extrait de 30 s tout en bas
        let bottom = Set(ranked.suffix(4).map(\.id))
        #expect(bottom == ["youtube:demoVid0002", "youtube:demoVid0004", "youtube:demoVid0006", "soundcloud:483613233"])
    }

    @Test func artistInQueryWins() {
        let ranked = OnlineRanker.rank(all(), query: "Lady Velvet Rico Varon")
        #expect(ranked.first?.id == "soundcloud:1471154653")
        let mira = OnlineRanker.rank(all(), query: "Mira Lady Velvet")
        #expect(mira.first?.id == "youtube:demoVid0001")
    }

    @Test func remixPenalizedUnlessAsked() {
        let original = OnlineResult(id: "youtube:o", source: .youtube, url: "u", title: "Artiste - Morceau", uploader: "Artiste",
                                    duration: 200, viewCount: 1000, thumbnail: nil, isLive: false, rank: 1, siteArtist: nil, siteTrack: nil)
        let remix = OnlineResult(id: "youtube:r", source: .youtube, url: "u", title: "Artiste - Morceau (Remix)", uploader: "DJ",
                                 duration: 200, viewCount: 1000, thumbnail: nil, isLive: false, rank: 0, siteArtist: nil, siteTrack: nil)
        #expect(OnlineRanker.rank([remix, original], query: "Artiste Morceau").first?.id == "youtube:o")
        #expect(OnlineRanker.rank([remix, original], query: "Artiste Morceau remix").first?.id == "youtube:r")
    }

    @Test func topicChannelAndLoopsAndLives() {
        func r(_ id: String, _ title: String, _ channel: String, _ d: Double, live: Bool = false) -> OnlineResult {
            OnlineResult(id: id, source: .youtube, url: "u", title: title, uploader: channel, duration: d, viewCount: nil,
                         thumbnail: nil, isLive: live, rank: 0, siteArtist: nil, siteTrack: nil)
        }
        let topic = r("t", "Morceau", "Artiste - Topic", 210)
        let loop = r("l", "Artiste - Morceau 1 hour", "Fan", 3600)
        let live = r("v", "Artiste - Morceau", "Artiste", 210, live: true)
        let ranked = OnlineRanker.rank([loop, live, topic], query: "Artiste Morceau")
        #expect(ranked.map(\.id) == ["t", "v", "l"])
        // « L'heure » dans un vrai titre n'est pas une boucle d'une heure
        let heure = r("h", "Artiste - À l'heure", "Artiste", 200)
        #expect(OnlineRanker.score(heure, query: "a l heure") > 40)
    }

    @Test func onlyPlausibleCandidatesGoToTheModel() {
        let ranked = OnlineRanker.rank(all(), query: "Lady Velvet")
        let ids = OnlineRanker.plausible(ranked, query: "Lady Velvet").map(\.id)
        #expect(ids.contains("youtube:demoVid0001"))
        #expect(ids.contains("soundcloud:1471154653"))
        #expect(!ids.contains("youtube:demoVid0004"))   // biopic
        #expect(!ids.contains("youtube:demoVid0006"))   // documentaire
    }

    @Test func ambiguityDetection() {
        let ranked = OnlineRanker.rank(all(), query: "Lady Velvet")
        #expect(OnlineRanker.isAmbiguous(Array(ranked.prefix(1)), query: "Lady Velvet") == false)
        // Mira et Rico Varon s'appellent tous deux « Lady Velvet » : le classement hésite → Apple Intelligence
        #expect(OnlineRanker.isAmbiguous(ranked, query: "Lady Velvet"))
    }
}

// MARK: - Texte, tags et chemins

@Suite struct OnlineTextTests {
    @Test func cleanTitleRemovesNoiseButKeepsFeat() {
        #expect(OnlineText.cleanTitle("Zola - VELVET (Official Music Video)") == "Zola - VELVET")
        #expect(OnlineText.cleanTitle("Mira - Lady Velvet (feat. Lina) [Clip Officiel]") == "Mira - Lady Velvet (feat. Lina)")
        #expect(OnlineText.cleanTitle("Song (Lyrics) | 7clouds") == "Song")
        #expect(OnlineText.cleanTitle("Morceau (Remix)") == "Morceau (Remix)")
        #expect(OnlineText.cleanTitle("Titre 【Official Audio】") == "Titre")
        #expect(OnlineText.cleanTitle("Titre (Vidéo Officielle) (HD)") == "Titre")
    }

    @Test func guessArtistAndTitle() {
        func r(_ title: String, _ channel: String, source: OnlineSource = .youtube, artist: String? = nil, track: String? = nil) -> TrackGuess {
            OnlineResult(id: "x", source: source, url: "u", title: title, uploader: channel, duration: 200, viewCount: nil,
                         thumbnail: nil, isLive: false, rank: 0, siteArtist: artist, siteTrack: track).guess
        }
        #expect(r("Mira - Lady Velvet (feat. Lina)", "Mira 270") == TrackGuess(artist: "Mira", title: "Lady Velvet (feat. Lina)"))
        #expect(r("Lady Velvet", "Rico Varon - Topic") == TrackGuess(artist: "Rico Varon", title: "Lady Velvet"))
        #expect(r("Lady Velvet", "Rico Varon", source: .soundcloud) == TrackGuess(artist: "Rico Varon", title: "Lady Velvet"))
        #expect(r("Hello (Official Video)", "AlmaVEVO") == TrackGuess(artist: "Alma", title: "Hello"))
        #expect(r("Clip", "Chaîne", artist: "Vrai Artiste", track: "Vrai Titre") == TrackGuess(artist: "Vrai Artiste", title: "Vrai Titre"))
        #expect(r("Rico Varón ft. Blue Rabbit - Lady Velvet (Visualizer)", "3MEN2 KBRN")
                == TrackGuess(artist: "Rico Varón", title: "Lady Velvet (feat. Blue Rabbit)"))
        #expect(r("Mira feat. Lina - Lady Velvet (feat. Lina)", "Mira 270") == TrackGuess(artist: "Mira", title: "Lady Velvet (feat. Lina)"))
        #expect(r("Robot Duo - Night Drive", "Robot Duo") == TrackGuess(artist: "Robot Duo", title: "Night Drive"))
        #expect(r("Mira Ft Lina Queen - Lady Velvet", "Ti Reupload", source: .soundcloud)
                == TrackGuess(artist: "Mira", title: "Lady Velvet (feat. Lina Queen)"))
    }

    @Test func metadataPrefersSiteTagsAndUsesTitleAsSingleAlbum() {
        let guess = TrackGuess(artist: "Mira", title: "Lady Velvet (feat. Lina)")
        let plain = DownloadMetadata.resolve(guess: guess, info: DownloadedInfo(title: "x", year: 2025))
        #expect(plain == DownloadMetadata(title: "Lady Velvet (feat. Lina)", artist: "Mira", album: "Lady Velvet (feat. Lina)", year: 2025))
        let music = DownloadMetadata.resolve(guess: guess, info: DownloadedInfo(artist: "MIRA", track: "Lady Velvet", album: "Petit Chef"))
        #expect(music.artist == "MIRA")
        #expect(music.title == "Lady Velvet")
        #expect(music.album == "Petit Chef")
        let multi = DownloadMetadata.resolve(guess: guess, info: DownloadedInfo(artist: "Mira, Lina", track: "Lady Velvet", artists: ["Mira", "Lina"]))
        #expect(multi.artist == "Mira")
        #expect(multi.title == "Lady Velvet (feat. Lina)")
        let comma = DownloadMetadata.resolve(guess: guess, info: DownloadedInfo(artist: "Earl, The Maker", track: "EARFQUAKE", artists: ["Earl, The Maker"]))
        #expect(comma.artist == "Earl, The Maker")
        // SoundCloud : « artist » = le compte qui a mis le son en ligne, jamais repris
        let reupload = DownloadMetadata.resolve(
            guess: TrackGuess(artist: "Mira", title: "Lady Velvet (feat. Lina Queen)"),
            info: DownloadedInfo(artist: "Ti Reupload", track: "Mira Ft Lina Queen - Lady Velvet", album: "x"), source: .soundcloud)
        #expect(reupload == DownloadMetadata(title: "Lady Velvet (feat. Lina Queen)", artist: "Mira", album: "Lady Velvet (feat. Lina Queen)", year: nil))
    }

    @Test func pathsAreSafeAndFollowDowntifyLayout() {
        let m = DownloadMetadata(title: "Why? / Because: \"yes\"", artist: "AB/CD", album: "...Album.", year: nil)
        #expect(m.relativePath(ext: "m4a") == "AB_CD/Album/AB_CD - Why_ _ Because_ _yes_.m4a")
        #expect(OnlineText.safeFileName("   ") == "Inconnu")
        #expect(OnlineText.safeFileName(String(repeating: "a", count: 300)).count == 120)
    }

    @Test func uniquePathAddsNumber() throws {
        let dir = TempDir("online-unique")
        dir.write("A/B/A - T.m4a", text: "x")
        dir.write("A/B/A - T (2).m4a", text: "x")
        #expect(OnlineDownloader.uniquePath("A/B/A - T.m4a", in: dir.url) == "A/B/A - T (3).m4a")
        #expect(OnlineDownloader.uniquePath("A/B/Autre.m4a", in: dir.url) == "A/B/Autre.m4a")
    }

    @Test func lyricsTitleWithoutFeaturing() {
        #expect(LyricsFetcher.baseTitle("Lady Velvet (feat. Lina)") == "Lady Velvet")
        #expect(LyricsFetcher.baseTitle("Song [ft. X]") == "Song")
        #expect(LyricsFetcher.baseTitle("Featuring") == "Featuring")
    }
}

// MARK: - Apple Intelligence (format de la question / lecture de la réponse, sans appeler le modèle)

@Suite struct AIPickerTests {
    @Test func answerParsing() {
        #expect(AIResultPicker.parseAnswer("2", count: 4) == 1)
        #expect(AIResultPicker.parseAnswer("Résultat 3.", count: 4) == 2)
        #expect(AIResultPicker.parseAnswer("0", count: 4) == nil)
        #expect(AIResultPicker.parseAnswer("7", count: 4) == nil)
        #expect(AIResultPicker.parseAnswer("aucun", count: 4) == nil)
    }

    @Test func promptListsCandidatesInOrder() {
        let results = OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetYouTube), source: .youtube)
        let p = AIResultPicker.prompt(query: "Lady Velvet", candidates: Array(results.prefix(3)))
        #expect(p.contains("Recherche : « Lady Velvet »"))
        #expect(p.contains("1. « Mira - Lady Velvet (feat. Lina) » — par Mira 270 — YouTube — 2:12 — 29 M vues"))
        #expect(p.contains("3. « Zola - VELVET (Official Music Video) »"))
    }
}

// MARK: - Téléchargement (faux yt-dlp / ffmpeg, dossier temporaire)

@Suite struct OnlineDownloadTests {
    private func mira() -> OnlineResult {
        OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetYouTube), source: .youtube)[0]
    }

    @Test func downloadTagsAndFilesLikeDowntify() async throws {
        let music = TempDir("online-music")
        let work = TempDir("online-work")
        let runner = FakeRunner()
        var d = OnlineDownloader(tools: .fake, runner: runner)
        d.workBase = work.url
        d.lyricsFetcher = { meta, duration in
            "[ar:\(meta.artist)]\n[00:01.00]Ligne (\(Int(duration ?? 0)) s)\n"
        }
        let stages = StageLog()
        let (path, meta) = try await d.download(mira(), format: .m4a, into: music.url, lyrics: true) { stages.add($0) }

        #expect(path == "Mira/Lady Velvet (feat. Lina)/Mira - Lady Velvet (feat. Lina).m4a")
        #expect(meta == DownloadMetadata(title: "Lady Velvet (feat. Lina)", artist: "Mira", album: "Lady Velvet (feat. Lina)", year: 2025))
        let fm = FileManager.default
        #expect(fm.fileExists(atPath: music.file(path).path))
        #expect(fm.fileExists(atPath: music.file("Mira/Lady Velvet (feat. Lina)/cover.jpg").path))
        let lrc = try String(contentsOf: music.file("Mira/Lady Velvet (feat. Lina)/Mira - Lady Velvet (feat. Lina).lrc"), encoding: .utf8)
        #expect(lrc.contains("[ar:Mira]"))
        #expect(lrc.contains("132 s"))
        // Rien ne traîne : ni fichiers partiels dans le dossier musique, ni dossier de travail
        #expect((try? fm.contentsOfDirectory(atPath: work.url.path))?.isEmpty ?? true)
        // Progression remontée, puis « finition »
        #expect(stages.all.contains(.downloading(0.425)))
        #expect(stages.all.last == .finishing)

        // Arguments clés passés à yt-dlp et ffmpeg
        let calls = runner.calls.all
        let yt = try #require(calls.first { $0.0 == "yt-dlp" }?.1)
        #expect(yt.contains("--ignore-config"))
        #expect(yt.contains("--no-playlist"))
        #expect(yt.last == "https://www.youtube.com/watch?v=demoVid0001")
        let tag = try #require(calls.last { $0.0 == "ffmpeg" }?.1)
        #expect(tag.contains("artist=Mira"))
        #expect(tag.contains("album=Lady Velvet (feat. Lina)"))
        #expect(tag.contains("date=2025"))
        #expect(tag.contains("attached_pic"))
    }

    @Test func existingCoverIsKeptAndSecondDownloadGetsNewName() async throws {
        let music = TempDir("online-music")
        let work = TempDir("online-work")
        var d = OnlineDownloader(tools: .fake, runner: FakeRunner())
        d.workBase = work.url
        d.lyricsFetcher = { _, _ in nil }
        music.write("Mira/Lady Velvet (feat. Lina)/folder.jpg", text: "pochette existante")
        let first = try await d.download(mira(), format: .mp3, into: music.url, lyrics: true) { _ in }
        let second = try await d.download(mira(), format: .mp3, into: music.url, lyrics: true) { _ in }
        #expect(first.path.hasSuffix("Mira - Lady Velvet (feat. Lina).mp3"))
        #expect(second.path.hasSuffix("Mira - Lady Velvet (feat. Lina) (2).mp3"))
        #expect(!FileManager.default.fileExists(atPath: music.file("Mira/Lady Velvet (feat. Lina)/cover.jpg").path))
        #expect(!FileManager.default.fileExists(atPath: music.file("Mira/Lady Velvet (feat. Lina)/Mira - Lady Velvet (feat. Lina).lrc").path))
    }

    @Test func ytDlpErrorIsReportedAndNothingIsWritten() async throws {
        let music = TempDir("online-music")
        let work = TempDir("online-work")
        var runner = FakeRunner()
        runner.failDownload = "[youtube] demoVid0001: Video unavailable"
        var d = OnlineDownloader(tools: .fake, runner: runner)
        d.workBase = work.url
        await #expect(throws: OnlineError.download("[youtube] demoVid0001: Video unavailable")) {
            _ = try await d.download(mira(), format: .m4a, into: music.url, lyrics: false) { _ in }
        }
        #expect((try? FileManager.default.contentsOfDirectory(atPath: music.url.path))?.isEmpty ?? true)
    }

    @Test func missingToolsAreExplained() async {
        let d = OnlineDownloader(tools: OnlineTools(ytDlp: nil, ffmpeg: nil, node: nil), runner: FakeRunner())
        await #expect(throws: OnlineError.toolsMissing("brew install yt-dlp ffmpeg")) {
            _ = try await d.search("x", source: .youtube, limit: 3)
        }
    }

    @Test func nodeIsGivenToYtDlpWhenInstalled() {
        var tools = OnlineTools.fake
        #expect(!OnlineDownloader.commonArgs(tools).contains("--js-runtimes"))
        tools.node = URL(fileURLWithPath: "/opt/homebrew/bin/node")
        let args = OnlineDownloader.commonArgs(tools)
        #expect(args.contains("node:/opt/homebrew/bin/node"))
    }
}

// MARK: - Page « Rechercher en ligne » (store complet, faux outils)

@MainActor @Suite struct OnlineStoreTests {
    private func makeStore(music: TempDir, work: TempDir, runner: FakeRunner, aiPick: Int?) -> OnlineMusicStore {
        let store = OnlineMusicStore(tools: .fake)
        store.makeDownloader = { tools in
            var d = OnlineDownloader(tools: tools, runner: runner)
            d.workBase = work.url
            d.lyricsFetcher = { _, _ in nil }
            return d
        }
        store.aiPicker = { _, _ in aiPick }
        store.rootProvider = { music.url }
        var s = SettingsData()
        s.onlineUseAI = true
        store.settingsProvider = { s }
        return store
    }

    private func waitUntil(_ condition: @MainActor () -> Bool) async {
        for _ in 0..<200 where !condition() { try? await Task.sleep(for: .milliseconds(10)) }
    }

    private var runner: FakeRunner {
        var r = FakeRunner()
        r.searchOutput = { source in
            OnlineFixtures.json(source == .youtube ? OnlineFixtures.velvetYouTube : OnlineFixtures.velvetSoundCloud)
        }
        return r
    }

    @Test func searchRanksThenAppleIntelligenceDecides() async {
        let music = TempDir("online-music"), work = TempDir("online-work")
        // Le modèle répond « 2 » parmi les 6 premiers du classement
        let store = makeStore(music: music, work: work, runner: runner, aiPick: 1)
        store.search("Lady Velvet")
        await waitUntil { store.bestSource == .ai }
        #expect(store.results.count == 8)
        #expect(store.bestSource == .ai)
        #expect(store.results.first?.id == store.bestID)
        #expect(store.searchedQuery == "Lady Velvet")
        #expect(!store.isSearching)
    }

    @Test func unusableAIAnswerKeepsRanking() async {
        let music = TempDir("online-music"), work = TempDir("online-work")
        let store = makeStore(music: music, work: work, runner: runner, aiPick: nil)
        store.search("Lady Velvet")
        await waitUntil { !store.isSearching && store.bestSource != .thinking }
        #expect(store.bestSource == .ranking)
        #expect(store.bestID == OnlineRanker.rank(store.results, query: "Lady Velvet").first?.id)
    }

    @Test func downloadQueueFinishesAndNotifies() async {
        let music = TempDir("online-music"), work = TempDir("online-work")
        let store = makeStore(music: music, work: work, runner: runner, aiPick: nil)
        var notified: [String] = []
        store.onDownloaded = { item in if case .done(let p) = item.state { notified.append(p) } }
        let result = OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetYouTube), source: .youtube)[0]
        store.download(result)
        store.download(result)   // doublon ignoré tant que le premier est en cours
        #expect(store.downloads.count == 1)
        await waitUntil { store.activeDownloads == 0 }
        #expect(notified == ["Mira/Lady Velvet (feat. Lina)/Mira - Lady Velvet (feat. Lina).m4a"])
        #expect(FileManager.default.fileExists(atPath: music.file(notified[0]).path))
        store.clearFinished()
        #expect(store.downloads.isEmpty)
    }

    @Test func failedDownloadCanBeRetried() async {
        let music = TempDir("online-music"), work = TempDir("online-work")
        var failing = runner
        failing.failDownload = "HTTP Error 403"
        let store = makeStore(music: music, work: work, runner: failing, aiPick: nil)
        let result = OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetYouTube), source: .youtube)[0]
        store.download(result)
        await waitUntil { store.activeDownloads == 0 }
        #expect(store.downloads.first?.state == .failed("HTTP Error 403"))
        // Les outils remarchent : « Réessayer »
        store.makeDownloader = { tools in
            var d = OnlineDownloader(tools: tools, runner: FakeRunner())
            d.workBase = work.url
            d.lyricsFetcher = { _, _ in nil }
            return d
        }
        store.retry(store.downloads[0].id)
        await waitUntil { store.activeDownloads == 0 }
        if case .done? = store.downloads.first?.state {} else { Issue.record("le nouvel essai aurait dû réussir") }
    }

    @Test func drmProtectedSoundCloudFallsBackToYouTube() async {
        let music = TempDir("online-music"), work = TempDir("online-work")
        var r = runner
        r.failDownload = "[soundcloud] 1471154653: This video is DRM protected"
        r.failOnlyURLsContaining = "soundcloud"
        // Recherche « Rico Varon Lady Velvet » sur YouTube → la version de la chaîne Topic
        r.searchOutput = { source in
            source == .youtube
                ? OnlineFixtures.json([OnlineFixtures.entry("rico1", "Lady Velvet", channel: "Rico Varon - Topic", duration: 208, views: 5_000_000),
                                       OnlineFixtures.entry("other", "Autre chose", channel: "X", duration: 200)])
                : OnlineFixtures.json(OnlineFixtures.velvetSoundCloud)
        }
        let store = makeStore(music: music, work: work, runner: r, aiPick: nil)
        let rico = OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetSoundCloud), source: .soundcloud)[0]
        store.download(rico)
        await waitUntil { store.activeDownloads == 0 }
        let item = store.downloads.first
        #expect(item?.fallback?.id == "youtube:rico1")
        #expect(item?.note == "SoundCloud a refusé (protégé par DRM), essai sur YouTube")
        guard case .done(let path)? = item?.state else {
            Issue.record("le plan B aurait dû réussir : \(String(describing: item?.state))")
            return
        }
        #expect(path == "Rico Varon/Lady Velvet/Rico Varon - Lady Velvet.m4a")
    }

    @Test func noFallbackToADifferentSong() async {
        let music = TempDir("online-music"), work = TempDir("online-work")
        var r = runner
        r.failDownload = "Video unavailable"
        r.searchOutput = { _ in OnlineFixtures.json([OnlineFixtures.entry("x", "Tout autre morceau", channel: "Y", duration: 200)]) }
        let store = makeStore(music: music, work: work, runner: r, aiPick: nil)
        let mira = OnlineSearchParser.parse(OnlineFixtures.json(OnlineFixtures.velvetYouTube), source: .youtube)[0]
        store.download(mira)
        await waitUntil { store.activeDownloads == 0 }
        #expect(store.downloads.first?.state == .failed("Video unavailable"))
        #expect(store.downloads.first?.fallback == nil)
    }

    @Test func autoDownloadTakesTheBest() async {
        let music = TempDir("online-music"), work = TempDir("online-work")
        let store = makeStore(music: music, work: work, runner: runner, aiPick: 0)
        var s = SettingsData()
        s.onlineAutoDownload = true
        store.settingsProvider = { s }
        store.search("Lady Velvet")
        await waitUntil { store.downloads.first.map { !$0.state.isActive } ?? false }
        #expect(store.downloads.count == 1)
        #expect(store.downloads.first?.result.id == store.bestID)
    }
}

// MARK: - Lancement de vrais processus (sans réseau)

@Suite struct ProcessRunnerTests {
    @Test func capturesOutputLinesAndStatus() async throws {
        final class Lines: @unchecked Sendable {
            let lock = NSLock(); var items: [String] = []
            func add(_ s: String) { lock.withLock { items.append(s) } }
        }
        let lines = Lines()
        let r = try await ProcessRunner().run(URL(fileURLWithPath: "/bin/sh"),
                                               ["-c", "printf 'un\\ndeux\\r\\ntrois'; echo 'ERROR: raté' >&2; exit 3"]) { lines.add($0) }
        #expect(r.status == 3)
        #expect(lines.items == ["un", "deux", "trois"])
        #expect(r.errorSummary == "raté")
    }

    @Test func cancellationStopsTheProcess() async throws {
        let start = Date()
        let task = Task {
            try await ProcessRunner().run(URL(fileURLWithPath: "/bin/sleep"), ["30"], onLine: nil)
        }
        try await Task.sleep(for: .milliseconds(200))
        task.cancel()
        let r = try await task.value
        #expect(r.status == -15)
        #expect(Date().timeIntervalSince(start) < 5)
    }

    @Test func locatesToolsFromOverrides() {
        let tools = OnlineTools.locate(environment: ["PATH": "", "BM_YTDLP": "/bin/sh", "BM_FFMPEG": "/nonexistent/ffmpeg", "BM_NODE": "/bin/ls"])
        #expect(tools.ytDlp?.path == "/bin/sh")
        #expect(tools.ffmpeg == nil)
        #expect(tools.installHint == "brew install ffmpeg")
    }
}


// MARK: - Essai réel (réseau, vrais yt-dlp / ffmpeg / Apple Intelligence), seulement sur demande :
//   BM_ONLINE_LIVE=1 BM_ONLINE_QUERY="titre artiste" ./scripts/test.sh --filter OnlineLiveTests
// Le fichier va dans un dossier temporaire effacé à la fin, jamais dans le vrai dossier musique.

@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["BM_ONLINE_LIVE"] == "1"))
struct OnlineLiveTests {
    @Test func realSearchPickAndDownload() async throws {
        let tools = OnlineTools.locate()
        try #require(tools.isReady, "yt-dlp et ffmpeg doivent être installés")
        let music = TempDir("online-live")
        let store = OnlineMusicStore(tools: tools)
        store.rootProvider = { music.url }
        var s = SettingsData()
        s.onlineUseAI = true
        s.onlineAutoDownload = true
        store.settingsProvider = { s }
        let start = Date()
        let query = try #require(ProcessInfo.processInfo.environment["BM_ONLINE_QUERY"], "BM_ONLINE_QUERY=\"titre artiste\" requis")
        store.search(query)
        for _ in 0..<1200 where store.downloads.first.map({ !$0.state.isActive }) != true {
            try await Task.sleep(for: .milliseconds(100))
        }
        print("LIVE recherche + téléchargement : \(Int(Date().timeIntervalSince(start))) s")
        for r in store.results.prefix(5) { print("LIVE résultat", r.source.label, "|", r.title, "|", r.uploader) }
        print("LIVE meilleur :", store.best?.title ?? "-", "choisi par", store.bestSource)
        let item = try #require(store.downloads.first)
        guard case .done(let path) = item.state else {
            Issue.record("échec : \(item.state)")
            return
        }
        print("LIVE fichier :", path, "| plan B :", item.note ?? "non")
        let url = music.file(path)
        let attrs = try FileManager.default.attributesOfItem(atPath: url.path)
        let size = (attrs[.size] as? NSNumber)?.int64Value ?? 0
        let track = await MetadataReader.read(stamp: FileStamp(path: path, size: size, modified: Date(), created: Date()),
                                              root: music.url, dateAdded: Date())
        print("LIVE tags :", track.title, "|", track.artist, "|", track.album, "|", track.year ?? 0,
              "| durée", Int(track.duration), "| pochette intégrée", track.hasEmbeddedArtwork)
        let dir = url.deletingLastPathComponent()
        print("LIVE dossier :", (try? FileManager.default.contentsOfDirectory(atPath: dir.path)) ?? [])
        #expect(track.duration > 60)
        #expect(track.hasEmbeddedArtwork)
        #expect(!track.artist.isEmpty)
    }
}
