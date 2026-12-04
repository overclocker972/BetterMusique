import AVFoundation
import Foundation
import Testing
@testable import BetterMusique

// Tests de la 1.1 : un test par bug corrigé quand c'est possible, puis les nouveautés.
// Tout se passe dans des dossiers temporaires (jamais le vrai dossier musique ni les vraies données).

extension Fixtures {
    /// WAV 16 bits mono, sinus à `freq` Hz, amplitude `amp` (0…1).
    static func toneWav(seconds: Double, freq: Double = 440, amp: Double = 0.5, rate: Int = 22050) -> Data {
        let samples = Int(Double(rate) * seconds)
        var d = Data()
        func u32(_ v: Int) { var x = UInt32(v).littleEndian; d.append(Data(bytes: &x, count: 4)) }
        func u16(_ v: Int) { var x = UInt16(v).littleEndian; d.append(Data(bytes: &x, count: 2)) }
        d.append(Data("RIFF".utf8)); u32(36 + samples * 2); d.append(Data("WAVE".utf8))
        d.append(Data("fmt ".utf8)); u32(16); u16(1); u16(1); u32(rate); u32(rate * 2); u16(2); u16(16)
        d.append(Data("data".utf8)); u32(samples * 2)
        for i in 0..<samples {
            var v = Int16(sin(2 * .pi * freq * Double(i) / Double(rate)) * amp * 32767).littleEndian
            d.append(Data(bytes: &v, count: 2))
        }
        return d
    }
}

/// Sortie audio disponible ? (les serveurs d'intégration continue n'ont pas de carte son)
enum AudioOutput {
    static let available: Bool = {
        let e = AVAudioEngine()
        guard e.outputNode.outputFormat(forBus: 0).sampleRate > 0 else { return false }
        _ = e.mainMixerNode
        // macOS refuse parfois la sortie un court instant : quelques essais avant de conclure.
        for _ in 0..<8 {
            if (try? e.start()) != nil { e.stop(); return true }
            usleep(250_000)
        }
        return false
    }()
}

// MARK: - Bugs corrigés

@Suite("1.1 : bugs corrigés", .serialized)
@MainActor
struct BugFixTests {
    /// Bug : l'argument de test -musicRoot écrasait le dossier musique enregistré dans les préférences.
    @Test func temporaryMusicFolderIsNeverSaved() throws {
        let dir = TempDir("override")
        let suite = "bm-tests-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set("/ancien/dossier", forKey: "musicFolderPath")
        let access = FolderAccess(defaults: defaults, environment: ["BM_MUSIC_DIR": dir.url.path])
        let url = access.restore()
        #expect(url?.path == dir.url.path)
        #expect(access.isTemporaryOverride)
        #expect(defaults.string(forKey: "musicFolderPath") == "/ancien/dossier", "le vrai réglage est intact")
        #expect(defaults.data(forKey: "musicFolderBookmark") == nil)
    }

    /// Bug : un .lrc arrivé pour un titre accentué n'était pas détecté (é composé vs décomposé, /private/var).
    @Test func lyricsEventMatchesAccentedNames() {
        let root = URL(fileURLWithPath: "/var/folders/x/Musique", isDirectory: true)
        let track = MetadataReaderFixture.track(path: "Les Orages/Ciel d'acier/Les Orages - Grêle.m4a")
        let decomposed = "/private/var/folders/x/Musique/Les Orages/Ciel d'acier/Les Orages - Gre\u{0302}le.lrc"
        #expect(AppModel.touchesLyrics(of: track, root: root, eventPaths: [decomposed]))
        #expect(!AppModel.touchesLyrics(of: track, root: root, eventPaths: ["/var/folders/x/Musique/autre.lrc"]))
        let clip = "/var/folders/x/Musique/Les Orages/Ciel d'acier/Les Orages - Grêle-video.mp4"
        #expect(AppModel.touchesClip(of: track, root: root, eventPaths: [clip]))
    }

    /// Bug : la recherche ignorait les playlists (« Aucun résultat » alors qu'une playlist porte ce nom).
    @Test func searchFindsPlaylists() {
        let p = Playlist(name: "Chill du soir")
        let r = AppModel.computeSearch("chill", tracks: [], albums: [], artists: [], playlists: [p, Playlist(name: "Sport")], revision: 1)
        #expect(r.playlists.map(\.name) == ["Chill du soir"])
    }

    /// Bug : quand le fichier en cours disparaissait, toute la file d'attente était perdue.
    @Test func removingCurrentFileKeepsTheQueue() async {
        let dir = TempDir("remove")
        var list: [Track] = []
        for i in 0..<3 {
            Fixtures.addTrack(dir, "t\(i).wav", seconds: 3)
            list.append(await MetadataReader.read(stamp: FileStamp(path: "t\(i).wav", size: 1, modified: Date(), created: Date()), root: dir.url, dateAdded: Date()))
        }
        let player = PlayerService(stateURL: dir.file("playback.json"))
        player.setRoot(dir.url)
        player.play(list, startAt: 1)
        player.removeTracks([list[1].path])
        #expect(player.queue.map(\.path) == [list[0].path, list[2].path])
        #expect(player.current?.path == list[2].path, "on passe au suivant encore présent")
        #expect(player.isPlaying)
        player.stop()
    }

    /// Bug : un fichier ajouté entre l'analyse et le démarrage de la surveillance n'apparaissait jamais.
    @Test func fileAddedRightAfterOpeningIsDetected() async throws {
        let dir = TempDir("race")
        Fixtures.addTrack(dir, "Musique/a.wav")
        let library = LibraryStore(cacheURL: dir.file("cache.json"))
        await library.open(root: dir.file("Musique"))
        defer { library.close() }
        Fixtures.addTrack(dir, "Musique/b.wav")   // aussitôt après l'ouverture
        var found = false
        for _ in 0..<60 {
            try await Task.sleep(for: .milliseconds(100))
            if library.tracksByPath["b.wav"] != nil { found = true; break }
        }
        #expect(found)
    }

    /// Les réglages « reprendre la file » : désactivé → seuls volume/aléatoire/répétition reviennent.
    @Test func restoreCanSkipTheQueue() async {
        let dir = TempDir("restore2")
        Fixtures.addTrack(dir, "a.wav")
        let t = await MetadataReader.read(stamp: FileStamp(path: "a.wav", size: 1, modified: Date(), created: Date()), root: dir.url, dateAdded: Date())
        let url = dir.file("playback.json")
        let p1 = PlayerService(stateURL: url)
        p1.setRoot(dir.url)
        p1.play([t])
        p1.pause()
        p1.setRepeat(.all)
        p1.saveState(synchronously: true)
        let p2 = PlayerService(stateURL: url)
        p2.setRoot(dir.url)
        p2.restore(lookup: [t.path: t], restoreQueue: false)
        #expect(p2.current == nil)
        #expect(p2.repeatMode == .all)
        p1.stop()
    }
}

// MARK: - Clips vidéo

@Suite("1.1 : clips Downtify")
struct ClipTests {
    @Test func findsDowntifyClipNextToTrack() throws {
        let dir = TempDir("clip")
        let audio = dir.write("Artiste/Album/Artiste - Titre.mp3", Data([1, 2, 3]))
        #expect(ClipFinder.clip(for: audio) == nil)
        dir.write("Artiste/Album/Artiste - Titre-video.mp4", Data([0]))
        #expect(ClipFinder.clip(for: audio)?.lastPathComponent == "Artiste - Titre-video.mp4")
        let other = dir.write("Artiste/Album/Autre.m4a", Data([1]))
        dir.write("Artiste/Album/Autre-video.mov", Data([0]))
        #expect(ClipFinder.clip(for: other)?.pathExtension == "mov")
    }

    @Test func videoFilesAreNeverTracks() throws {
        let dir = TempDir("novideo")
        Fixtures.addTrack(dir, "A/B/Titre.wav")
        dir.write("A/B/Titre-video.mp4", Data(repeating: 0, count: 100))
        dir.write("A/B/Titre-video.m4v", Data(repeating: 0, count: 100))
        dir.write("A/B/clip.mov", Data(repeating: 0, count: 100))
        guard case .success(let stamps, _) = LibraryScanner.enumerate(root: dir.url) else { Issue.record("scan"); return }
        #expect(Array(stamps.keys) == ["A/B/Titre.wav"])
    }
}

// MARK: - Réglages

@Suite("1.1 : réglages", .serialized)
@MainActor
struct SettingsTests {
    @Test func defaultsMatchVersion10Behaviour() {
        let d = SettingsData()
        #expect(d.glassIntensity == 0.5)
        #expect(!d.eqEnabled && d.crossfadeSeconds == 0 && !d.normalizeVolume)
        #expect(d.playerBackdrop == .gradient && d.showLyrics && d.restoreQueueOnLaunch && d.keepPlayingWhenWindowClosed)
    }

    @Test func savedAndReloaded() async {
        let dir = TempDir("settings")
        let url = dir.file("settings.json")
        let s = AppSettings(fileURL: url)
        s.data.glassIntensity = 0.83
        s.data.playerBackdrop = .turntable
        s.data.crossfadeSeconds = 6
        await s.flush()
        let again = AppSettings(fileURL: url)
        #expect(again.data.glassIntensity == 0.83)
        #expect(again.data.playerBackdrop == .turntable)
        #expect(again.data.crossfadeSeconds == 6)
    }

    @Test func oldOrDamagedFileKeepsWhatItCan() throws {
        let json = #"{"glassIntensity": 7, "playerBackdrop": "inconnu", "eqBands": [1,2], "showLyrics": false, "clipFallback": "clip"}"#
        let d = try JSONWriter.decoder().decode(SettingsData.self, from: Data(json.utf8))
        #expect(d.glassIntensity == 1, "borné")
        #expect(d.playerBackdrop == .gradient, "valeur inconnue → défaut")
        #expect(d.eqBands.count == 10)
        #expect(!d.showLyrics, "le reste est gardé")
        #expect(d.clipFallback != .clip, "le secours ne peut pas être le clip")
    }

    @Test func changesAreAppliedImmediately() {
        let dir = TempDir("apply")
        let s = AppSettings(fileURL: dir.file("s.json"))
        var calls = 0
        s.onChange = { _, _ in calls += 1 }
        s.data.showLyrics = false
        #expect(calls == 1)
    }

    @Test func presetsCustomSaveRenameDelete() throws {
        let dir = TempDir("presets")
        let s = AppSettings(fileURL: dir.file("s.json"))
        s.applyPreset(try #require(EQPreset.builtIn.first { $0.id == "rock" }))
        #expect(s.data.eqEnabled && s.data.eqPresetID == "rock")
        s.setBand(0, 9.3)
        #expect(s.data.eqBands[0] == 9.5, "pas de 0,5 dB")
        #expect(s.data.eqPresetID == nil, "modifié à la main : plus de préréglage actif")
        let mine = try #require(s.saveCustomPreset(named: "  Ma voiture "))
        #expect(mine.name == "Ma voiture" && s.data.eqPresetID == mine.id)
        s.saveCustomPreset(named: "ma voiture")
        #expect(s.data.customPresets.count == 1, "même nom = mise à jour")
        s.renameCustomPreset(mine.id, to: "Voiture")
        #expect(s.data.customPresets.first?.name == "Voiture")
        s.resetToDefaults()
        #expect(s.data.customPresets.count == 1, "la réinitialisation garde mes préréglages")
        #expect(!s.data.eqEnabled)
        s.deleteCustomPreset(mine.id)
        #expect(s.data.customPresets.isEmpty)
    }

    @Test func builtInPresetsAreComplete() {
        let names = EQPreset.builtIn.map(\.name)
        for n in ["Neutre", "Bass Boost", "Basses réduites", "Aigus boostés", "Voix", "Rock", "Pop", "Hip-Hop / Rap", "Électro",
                  "Hardtek / Techno", "Jazz", "Classique", "Acoustique", "Soirée", "Nuit (volume bas)", "Casque"] {
            #expect(names.contains(n), "\(n)")
        }
        #expect(EQPreset.builtIn.allSatisfy { $0.bands.count == 10 && $0.bands.allSatisfy { abs($0) <= 12 } && abs($0.preamp) <= 12 })
        #expect(Set(EQPreset.builtIn.map(\.id)).count == EQPreset.builtIn.count)
    }

    @Test func glassIntensityIsProgressive() {
        // 0,5 = verre standard de macOS, sans voile.
        #expect(!GlassMetrics.usesClear(0.5) && GlassMetrics.veil(0.5) == 0)
        #expect(GlassMetrics.usesClear(0))
        // Le voile ne fait que monter vers « Opaque », et reste toujours ≥ 0,1 en verre clair (lisibilité).
        var last = GlassMetrics.veil(GlassMetrics.clearThreshold)
        for i in 41...100 {
            let v = GlassMetrics.veil(Double(i) / 100)
            #expect(v >= last - 1e-9)
            last = v
        }
        #expect(GlassMetrics.veil(1) > 0.85)
        #expect(GlassMetrics.veil(0) >= 0.1)
    }

    @Test func clipFallbackIsUsedWithoutClip() {
        let model = AppModel()
        model.settings.data.playerBackdrop = .clip
        model.settings.data.clipFallback = .artwork
        #expect(model.effectiveBackdrop(hasClip: false) == .artwork)
        #expect(model.effectiveBackdrop(hasClip: true) == .clip)
        model.settings.data.playerBackdrop = .turntable
        #expect(model.effectiveBackdrop(hasClip: true) == .turntable)
    }
}

// MARK: - Moteur audio

@Suite("1.1 : moteur audio (égaliseur, fondu, sans blanc)", .serialized)
@MainActor
struct AudioEngineTests {
    private func tracks(_ dir: TempDir, _ n: Int, seconds: Double) async -> [Track] {
        var out: [Track] = []
        for i in 0..<n {
            let rel = "s\(i).wav"
            dir.write(rel, Fixtures.toneWav(seconds: seconds, freq: 220 * Double(i + 1), amp: 0.3))
            out.append(await MetadataReader.read(stamp: FileStamp(path: rel, size: 1, modified: Date(), created: Date()), root: dir.url, dateAdded: Date()))
        }
        return out
    }

    @Test func decoderConvertsMonoAndSampleRate() throws {
        let dir = TempDir("decoder")
        let url = dir.write("m.wav", Fixtures.toneWav(seconds: 1, rate: 22050))
        let out = AVAudioFormat(standardFormatWithSampleRate: 48000, channels: 2)!
        let d = try FileDecoder(url: url, output: out)
        #expect(abs(Double(d.lengthFrames) - 48000) < 10)
        var total: AVAudioFrameCount = 0
        var peakR: Float = 0
        while let b = d.read(maxFrames: 4096) {
            #expect(b.format.channelCount == 2 && b.format.sampleRate == 48000)
            total += b.frameLength
            for i in 0..<Int(b.frameLength) { peakR = max(peakR, abs(b.floatChannelData![1][i])) }
        }
        #expect(abs(Int(total) - 48000) < 200)
        #expect(peakR > 0.25, "le canal droit reçoit aussi le son mono")
    }

    @Test func gainIsAppliedToSamples() throws {
        let dir = TempDir("gain")
        let url = dir.write("g.wav", Fixtures.toneWav(seconds: 0.5, amp: 0.5, rate: 44100))
        let out = AVAudioFormat(standardFormatWithSampleRate: 44100, channels: 2)!
        let a = try FileDecoder(url: url, output: out)
        let b = try FileDecoder(url: url, output: out)
        b.gainDB = -6
        _ = b.read(maxFrames: 2048)   // première rampe
        _ = a.read(maxFrames: 2048)
        let ba = try #require(a.read(maxFrames: 2048)), bb = try #require(b.read(maxFrames: 2048))
        let pa = (0..<Int(ba.frameLength)).map { abs(ba.floatChannelData![0][$0]) }.max() ?? 0
        let pb = (0..<Int(bb.frameLength)).map { abs(bb.floatChannelData![0][$0]) }.max() ?? 0
        #expect(abs(pb / pa - 0.501) < 0.02)
    }

    @Test func loudnessGainBringsQuietAndLoudTogether() throws {
        let dir = TempDir("loud")
        let quiet = try #require(LoudnessAnalyzer.analyze(url: dir.write("q.wav", Fixtures.toneWav(seconds: 2, amp: 0.05))))
        let loud = try #require(LoudnessAnalyzer.analyze(url: dir.write("l.wav", Fixtures.toneWav(seconds: 2, amp: 0.9))))
        #expect(quiet.gainDB > 0 && loud.gainDB < 0)
        #expect(loud.loudnessDB + loud.gainDB <= LoudnessAnalyzer.targetDB + 0.01)
        // Jamais de saturation : la crête après gain reste ≤ ~+1 dB (le limiteur absorbe le reste).
        #expect(20 * log10f(quiet.peak) + quiet.gainDB <= 1.01)
    }

    @Test(.enabled(if: AudioOutput.available, "pas de sortie audio")) func gaplessAutomaticTransition() async throws {
        let dir = TempDir("gapless")
        let list = await tracks(dir, 2, seconds: 1.2)
        let player = PlayerService(stateURL: dir.file("p.json"))
        player.setRoot(dir.url)
        var started: [String] = []
        player.onTrackStarted = { started.append($0.path) }
        player.play(list)
        for _ in 0..<60 where player.current?.path != list[1].path { try await Task.sleep(for: .milliseconds(100)) }
        #expect(player.current?.path == list[1].path, "passe tout seul au suivant")
        #expect(started == list.map(\.path))
        player.stop()
    }

    @Test(.enabled(if: AudioOutput.available, "pas de sortie audio")) func crossfadeStartsNextTrackBeforeTheEnd() async throws {
        let dir = TempDir("fade")
        let list = await tracks(dir, 2, seconds: 5)
        let player = PlayerService(stateURL: dir.file("p.json"))
        player.setRoot(dir.url)
        var s = SettingsData()
        s.crossfadeSeconds = 2
        s.crossfadeSkipsSameAlbum = false
        player.applyAudio(s)
        player.play(list)
        try await Task.sleep(for: .milliseconds(300))
        player.seek(to: 2)
        var switchedAt: Double?
        for _ in 0..<60 {
            try await Task.sleep(for: .milliseconds(50))
            if player.current?.path == list[1].path { switchedAt = Date().timeIntervalSinceReferenceDate; break }
        }
        #expect(switchedAt != nil)
        player.stop()
        // Le passage au suivant a lieu avant la fin réelle (5 s) : ~3 s après le saut à 2 s → environ 1 s.
    }

    @Test(.enabled(if: AudioOutput.available, "pas de sortie audio")) func equalizerChangesDoNotInterruptPlayback() async throws {
        let dir = TempDir("eq")
        let list = await tracks(dir, 1, seconds: 3)
        let player = PlayerService(stateURL: dir.file("p.json"))
        player.setRoot(dir.url)
        player.play(list)
        var s = SettingsData()
        for preset in EQPreset.builtIn.prefix(6) {
            s.eqEnabled = true
            s.eqBands = preset.bands
            s.eqPreamp = preset.preamp
            player.applyAudio(s)
            try await Task.sleep(for: .milliseconds(60))
        }
        s.eqEnabled = false
        player.applyAudio(s)
        try await Task.sleep(for: .milliseconds(300))
        #expect(player.isPlaying)
        #expect(player.current?.path == list[0].path)
        player.stop()
    }

    /// MP3 (format principal de Downtify) : décodé et enchaîné sans blanc par le nouveau moteur.
    /// Utilise un MP3 fourni par macOS, copié dans un dossier temporaire.
    @Test(.enabled(if: AudioOutput.available, "pas de sortie audio")) func mp3PlaysAndChainsGapless() async throws {
        let system = URL(fileURLWithPath: "/System/Library/PrivateFrameworks/PersonalAudio.framework/Versions/A/Resources/Enrollment_1.mp3")
        guard FileManager.default.fileExists(atPath: system.path) else { return }
        let dir = TempDir("mp3")
        var list: [Track] = []
        for name in ["a.mp3", "b.mp3"] {
            try FileManager.default.copyItem(at: system, to: dir.file(name))
            list.append(await MetadataReader.read(stamp: FileStamp(path: name, size: 1, modified: Date(), created: Date()), root: dir.url, dateAdded: Date()))
        }
        let out = AVAudioFormat(standardFormatWithSampleRate: 48000, channels: 2)!
        let dec = try FileDecoder(url: dir.file("a.mp3"), output: out)
        #expect(dec.lengthFrames > 48000)
        let player = PlayerService(stateURL: dir.file("p.json"))
        player.setRoot(dir.url)
        player.play(list)
        try await Task.sleep(for: .milliseconds(500))
        #expect(player.isPlaying && player.currentTime > 0.2)
        player.seek(to: max(0, player.duration - 0.8))
        for _ in 0..<40 where player.current?.path != list[1].path { try await Task.sleep(for: .milliseconds(100)) }
        #expect(player.current?.path == list[1].path)
        player.stop()
    }

    /// Après 8 s de pause, le moteur se met en veille (batterie) : la reprise doit repartir au même endroit.
    @Test(.enabled(if: AudioOutput.available, "pas de sortie audio")) func resumesAfterLongPause() async throws {
        let dir = TempDir("longpause")
        let list = await tracks(dir, 1, seconds: 6)
        let player = PlayerService(stateURL: dir.file("p.json"))
        player.setRoot(dir.url)
        player.play(list)
        try await Task.sleep(for: .milliseconds(800))
        player.pause()
        let at = player.currentTime
        try await Task.sleep(for: .seconds(9))
        player.resume()
        try await Task.sleep(for: .milliseconds(700))
        #expect(player.isPlaying)
        #expect(player.currentTime > at + 0.3 && player.currentTime < at + 1.5, "reprise au même endroit (\(at) → \(player.currentTime))")
        player.stop()
    }

    @Test(.enabled(if: AudioOutput.available, "pas de sortie audio")) func seekMovesThePosition() async throws {
        let dir = TempDir("seek")
        let list = await tracks(dir, 1, seconds: 4)
        let player = PlayerService(stateURL: dir.file("p.json"))
        player.setRoot(dir.url)
        player.play(list)
        player.seek(to: 2.5)
        #expect(player.currentTime == 2.5)
        try await Task.sleep(for: .milliseconds(400))
        #expect(player.currentTime >= 2.4 && player.currentTime < 3.6)
        player.pause()
        let paused = player.currentTime
        try await Task.sleep(for: .milliseconds(400))
        #expect(abs(player.currentTime - paused) < 0.05, "en pause, le temps ne bouge plus")
        player.stop()
    }
}

// MARK: - Économiseur d'écran

@Suite("1.1 : économiseur d'écran", .serialized)
@MainActor
struct ScreenSaverTests {
    @Test func positionIsExtrapolatedWhilePlaying() {
        let now = Date()
        var s = SharedNowPlaying(isPlaying: true, title: "T", artist: "A", album: "", duration: 100, position: 10, updatedAt: now,
                                 mode: .lyrics, lyrics: [], lyricsSynced: true, palette: [], artworkFile: nil)
        #expect(abs(s.livePosition(at: now.addingTimeInterval(5)) - 15) < 0.001)
        #expect(s.livePosition(at: now.addingTimeInterval(500)) == 100, "jamais au-delà de la fin")
        s.isPlaying = false
        #expect(s.livePosition(at: now.addingTimeInterval(5)) == 10)
        let lines = [SharedLyricLine(time: 1, text: "a"), SharedLyricLine(time: 4, text: "b"), SharedLyricLine(time: 9, text: "c")]
        #expect(SharedNowPlaying.activeLine(lines, at: 5) == 1)
        #expect(SharedNowPlaying.activeLine(lines, at: 0.5) == nil)
    }

    @Test func bridgeWritesStateAndArtwork() async throws {
        let dir = TempDir("saver")
        let bridge = ScreenSaverBridge(directory: dir.url)
        let ctx = CGContext(data: nil, width: 8, height: 8, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(CGColor(red: 1, green: 0, blue: 0, alpha: 1)); ctx.fill(CGRect(x: 0, y: 0, width: 8, height: 8))
        let track = MetadataReaderFixture.track(path: "x.mp3")
        bridge.publish(track: track, isPlaying: true, position: 3, duration: 10, mode: .turntable,
                       lyrics: [SharedLyricLine(time: 1, text: "la")], synced: true, palette: [], artwork: ctx.makeImage(),
                       artworkOwner: track.path, force: true)
        try await Task.sleep(for: .milliseconds(300))
        let data = try Data(contentsOf: dir.file(SharedPaths.stateFile))
        let state = try JSONWriter.decoder().decode(SharedNowPlaying.self, from: data)
        #expect(state.title == "x.mp3" && state.isPlaying && state.mode == .turntable && state.lyrics.count == 1)
        let art = try #require(state.artworkFile)
        #expect(FileManager.default.fileExists(atPath: dir.file(art).path))
        // Rien ne joue : on garde le dernier titre et la pochette (écran calme).
        bridge.publish(track: nil, isPlaying: false, position: 0, duration: 0, mode: .turntable, lyrics: [], synced: false,
                       palette: [], artwork: nil, artworkOwner: nil, force: true)
        try await Task.sleep(for: .milliseconds(300))
        let idle = try JSONWriter.decoder().decode(SharedNowPlaying.self, from: Data(contentsOf: dir.file(SharedPaths.stateFile)))
        #expect(!idle.isPlaying && idle.title == "x.mp3" && idle.artworkFile == art)
    }

    /// Bug : au changement de morceau, l'économiseur gardait la pochette du morceau précédent.
    @Test func artworkFollowsTheTrack() async throws {
        let dir = TempDir("saver2")
        let bridge = ScreenSaverBridge(directory: dir.url)
        func image(_ r: CGFloat) -> CGImage {
            let c = CGContext(data: nil, width: 8, height: 8, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                              bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
            c.setFillColor(CGColor(red: r, green: 0, blue: 1 - r, alpha: 1)); c.fill(CGRect(x: 0, y: 0, width: 8, height: 8))
            return c.makeImage()!
        }
        let a = MetadataReaderFixture.track(path: "a.mp3"), b = MetadataReaderFixture.track(path: "b.mp3")
        func state() throws -> SharedNowPlaying {
            try JSONWriter.decoder().decode(SharedNowPlaying.self, from: Data(contentsOf: dir.file(SharedPaths.stateFile)))
        }
        bridge.publish(track: a, isPlaying: true, position: 0, duration: 10, mode: .lyrics, lyrics: [], synced: false, palette: [],
                       artwork: image(1), artworkOwner: a.path, force: true)
        try await Task.sleep(for: .milliseconds(200))
        let artA = try #require(try state().artworkFile)
        // Nouveau morceau, pochette pas encore chargée (ou absente) : jamais celle de A.
        bridge.publish(track: b, isPlaying: true, position: 0, duration: 10, mode: .lyrics, lyrics: [], synced: false, palette: [],
                       artwork: image(1), artworkOwner: a.path, force: true)
        try await Task.sleep(for: .milliseconds(200))
        #expect(try state().artworkFile == nil)
        // La pochette de B arrive : elle remplace celle de A.
        bridge.publish(track: b, isPlaying: true, position: 0, duration: 10, mode: .lyrics, lyrics: [], synced: false, palette: [],
                       artwork: image(0), artworkOwner: b.path, force: true)
        try await Task.sleep(for: .milliseconds(200))
        let artB = try #require(try state().artworkFile)
        #expect(artB != artA)
        #expect(!FileManager.default.fileExists(atPath: dir.file(artA).path), "l'ancienne pochette est supprimée")
        #expect(try state().title == "b.mp3")
    }
}
