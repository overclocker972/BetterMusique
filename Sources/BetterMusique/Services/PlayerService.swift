import AppKit
import AVFoundation
import MediaPlayer
import Observation

/// Référence faible : les commandes multimédia ne gardent pas le lecteur en vie.
private final class WeakPlayer: @unchecked Sendable {
    weak var value: PlayerService?
    init(_ p: PlayerService) { value = p }
}

private struct PlaybackSnapshot: Codable {
    var queue: [String]
    var original: [String]
    var index: Int?
    var position: Double
    var shuffle: Bool
    var repeatMode: PlayerService.RepeatMode
    var volume: Double
}

/// Lecture : moteur AVAudioEngine (AudioPipeline) avec enchaînement sans blanc, fondu enchaîné,
/// égaliseur, normalisation ; file d'attente, aléatoire, répétition, Centre de contrôle et touches multimédia.
@MainActor @Observable
final class PlayerService {
    enum RepeatMode: String, Codable, Sendable { case off, all, one }

    private(set) var queue: [Track] = []
    private(set) var index: Int?
    private(set) var isPlaying = false
    private(set) var currentTime: Double = 0
    private(set) var duration: Double = 0
    private(set) var shuffle = false
    private(set) var repeatMode: RepeatMode = .off
    var volume: Double = 0.8 {
        didSet {
            pipeline.setVolume(Float(min(1, max(0, volume))))
            scheduleSave()
        }
    }

    var current: Track? {
        guard let index, queue.indices.contains(index) else { return nil }
        return queue[index]
    }

    /// ⏭ possible ? (faux sur le dernier morceau sans répétition)
    var canGoNext: Bool { nextIndex(auto: false) != nil }

    var upNext: [Track] {
        guard let index, index + 1 < queue.count else { return [] }
        return Array(queue[(index + 1)...])
    }

    @ObservationIgnored var onTrackStarted: (@MainActor (Track) -> Void)?
    /// Un fichier n'a pas pu être lu (fichier abîmé, format non pris en charge…).
    @ObservationIgnored var onPlaybackError: (@MainActor (Track) -> Void)?
    /// La sortie audio n'a pas pu démarrer (la lecture est repassée en pause).
    @ObservationIgnored var onOutputUnavailable: (@MainActor () -> Void)?
    /// Position / lecture modifiées (pour l'économiseur d'écran).
    @ObservationIgnored var onStateChanged: (@MainActor () -> Void)?
    /// Normalisation du volume (nil = désactivée).
    @ObservationIgnored var loudness: LoudnessStore?

    /// BM_MUTE=1 : aucun son (tests automatiques, captures).
    nonisolated static let muted = ProcessInfo.processInfo.environment["BM_MUTE"] == "1"

    @ObservationIgnored let pipeline: AudioPipeline
    @ObservationIgnored private var root: URL?
    @ObservationIgnored private var originalQueue: [Track] = []
    @ObservationIgnored private var observers: [NSObjectProtocol] = []
    @ObservationIgnored private var lastSave = Date.distantPast
    @ObservationIgnored private var saveTask: Task<Void, Never>?
    @ObservationIgnored private var artworkTask: Task<Void, Never>?
    @ObservationIgnored private var nowPlayingArtwork: MPMediaItemArtwork?
    @ObservationIgnored private var artworkPath: String?
    @ObservationIgnored private var restored = false
    @ObservationIgnored private var consecutiveFailures = 0
    @ObservationIgnored private let stateURL: URL
    @ObservationIgnored private var idCounter: UInt64 = 0
    @ObservationIgnored private var currentID: UInt64 = 0
    @ObservationIgnored private var pendingNext: (id: UInt64, index: Int, path: String)?
    @ObservationIgnored private var hasStream = false
    @ObservationIgnored private var ticker: Timer?

    init(stateURL: URL = AppPaths.playbackState) {
        self.stateURL = stateURL
        pipeline = AudioPipeline(muted: Self.muted)
        pipeline.setVolume(Float(volume))
        pipeline.onEvent = { [weak self] event in
            Task { @MainActor in self?.handle(event) }
        }
        let nc = NotificationCenter.default
        observers.append(nc.addObserver(forName: NSApplication.willTerminateNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.saveState(synchronously: true) }
        })
        Self.registerRemoteCommands(self)
    }

    deinit {
        pipeline.stop()
    }

    func setRoot(_ url: URL?) {
        if root != nil, root != url { stop() }
        root = url
    }

    // MARK: - Réglages audio

    func applyAudio(_ s: SettingsData) {
        pipeline.setEqualizer(enabled: s.eqEnabled, bands: s.eqBands, preamp: s.eqPreamp)
        pipeline.setCrossfade(s.crossfadeSeconds, skipSameAlbum: s.crossfadeSkipsSameAlbum)
        pipeline.setNormalization(s.normalizeVolume)
    }

    /// Niveau sonore actuel (0…1, lissé par l'appelant), pour la pochette animée.
    func audioLevel() -> Double { min(1, Double(pipeline.currentLevel) * 3.5) }
    func setMetering(_ on: Bool) { pipeline.setMetering(on) }

    // MARK: - Commandes publiques

    func play(_ tracks: [Track], startAt: Int = 0) {
        guard !tracks.isEmpty else { return }
        let start = min(max(0, startAt), tracks.count - 1)
        originalQueue = tracks
        if shuffle {
            var rest = tracks
            let first = rest.remove(at: start)
            rest.shuffle()
            queue = [first] + rest
            startPlayback(at: 0, autoplay: true)
        } else {
            queue = tracks
            startPlayback(at: start, autoplay: true)
        }
    }

    func playShuffled(_ tracks: [Track]) {
        guard !tracks.isEmpty else { return }
        shuffle = true
        play(tracks, startAt: Int.random(in: tracks.indices))
    }

    func playNext(_ tracks: [Track]) {
        guard !tracks.isEmpty else { return }
        guard let index else { play(tracks); return }
        queue.insert(contentsOf: tracks, at: index + 1)
        if let pos = originalQueue.firstIndex(where: { $0.path == queue[index].path }) {
            originalQueue.insert(contentsOf: tracks, at: pos + 1)
        } else {
            originalQueue += tracks
        }
        scheduleNext()
        scheduleSave()
    }

    func addToQueue(_ tracks: [Track]) {
        guard !tracks.isEmpty else { return }
        guard index != nil else { play(tracks); return }
        queue += tracks
        originalQueue += tracks
        scheduleNext()
        scheduleSave()
    }

    func togglePlayPause() {
        isPlaying ? pause() : resume()
    }

    func resume() {
        guard let index else { return }
        if !hasStream {
            startPlayback(at: index, autoplay: true, seekTo: currentTime)
            return
        }
        pipeline.play()
        isPlaying = true
        startTicker()
        updateNowPlaying()
    }

    func pause() {
        if let pos = pipeline.position(), pos.id == currentID { currentTime = pos.seconds }
        pipeline.pause()
        isPlaying = false
        updateNowPlaying()
        saveState()
    }

    func stop() {
        pipeline.stop()
        hasStream = false
        pendingNext = nil
        queue = []
        originalQueue = []
        index = nil
        isPlaying = false
        currentTime = 0
        duration = 0
        stopTicker()
        updateNowPlaying()
    }

    /// Morceau suivant. Sur le dernier morceau (sans répétition), ne fait rien.
    func next() {
        guard let n = nextIndex(auto: false) else { return }
        startPlayback(at: n, autoplay: true)
    }

    func previous() {
        guard let index else { return }
        if currentTime > 3 { seek(to: 0); return }
        if index > 0 {
            startPlayback(at: index - 1, autoplay: true)
        } else if repeatMode == .all, !queue.isEmpty {
            startPlayback(at: queue.count - 1, autoplay: true)
        } else {
            seek(to: 0)
        }
    }

    func seek(to seconds: Double) {
        guard current != nil else { return }
        let t = max(0, min(seconds, duration > 0 ? duration - 0.05 : seconds))
        currentTime = t
        if hasStream { pipeline.seek(to: t) }
        updateNowPlaying()
    }

    func setShuffle(_ on: Bool) {
        guard on != shuffle else { return }
        shuffle = on
        if let cur = current, let index {
            if on {
                originalQueue = queue
                var rest = queue
                rest.remove(at: index)
                rest.shuffle()
                queue = [cur] + rest
                self.index = 0
            } else {
                let base = originalQueue.isEmpty ? queue : originalQueue
                queue = base
                self.index = base.firstIndex { $0.path == cur.path } ?? 0
            }
            scheduleNext()
        }
        scheduleSave()
        updateNowPlaying()
    }

    func setRepeat(_ mode: RepeatMode) {
        repeatMode = mode
        scheduleNext()
        scheduleSave()
        updateNowPlaying()
    }

    func cycleRepeat() {
        switch repeatMode {
        case .off: setRepeat(.all)
        case .all: setRepeat(.one)
        case .one: setRepeat(.off)
        }
    }

    /// Des fichiers ont disparu du dossier. Si c'est le morceau en cours, on passe au suivant
    /// encore présent (au lieu de tout arrêter et de perdre la file d'attente).
    func removeTracks(_ paths: Set<String>) {
        guard queue.contains(where: { paths.contains($0.path) }) else { return }
        let curPath = current?.path
        let currentRemoved = curPath.map { paths.contains($0) } ?? false
        let wasPlaying = isPlaying
        let oldIndex = index ?? 0
        let removedBefore = queue.prefix(oldIndex).filter { paths.contains($0.path) }.count
        queue.removeAll { paths.contains($0.path) }
        originalQueue.removeAll { paths.contains($0.path) }
        if queue.isEmpty { stop(); return }
        if currentRemoved {
            let i = min(oldIndex - removedBefore, queue.count - 1)
            startPlayback(at: max(0, i), autoplay: wasPlaying)
        } else {
            index = queue.firstIndex { $0.path == curPath }
            scheduleNext()
        }
        scheduleSave()
    }

    // MARK: - Moteur

    private func newID() -> UInt64 { idCounter &+= 1; return idCounter }

    private func request(_ track: Track, id: UInt64) -> AudioPipeline.Request? {
        guard let root else { return nil }
        var gain: Float = 0
        if let loudness {
            if let g = loudness.gain(for: track) {
                gain = g
            } else {
                loudness.request(track, root: root) { [weak self] g in self?.pipeline.updateGain(id: id, dB: g) }
            }
        }
        return AudioPipeline.Request(id: id, url: track.url(in: root), gainDB: gain, albumKey: track.albumKey)
    }

    private func startPlayback(at i: Int, autoplay: Bool, seekTo: Double = 0) {
        guard queue.indices.contains(i) else { return }
        let id = newID()
        guard let req = request(queue[i], id: id) else { return }
        currentID = id
        index = i
        pendingNext = nil
        hasStream = true
        currentTime = seekTo
        duration = queue[i].duration
        pipeline.start(req, at: seekTo, play: autoplay)
        isPlaying = autoplay
        if autoplay { startTicker() } else { stopTicker() }
        scheduleNext()
        trackDidChange(started: autoplay)
    }

    /// Indique au moteur le morceau qui suit (préparé à l'avance → transition sans blanc).
    private func scheduleNext(skipping failed: Int? = nil) {
        guard index != nil, var n = nextIndex(auto: true) else {
            pendingNext = nil
            pipeline.setNext(nil)
            return
        }
        if let failed, n == failed {
            guard let after = following(n), after != index || repeatMode == .one else {
                pendingNext = nil; pipeline.setNext(nil); return
            }
            n = after
        }
        let path = queue[n].path
        if let p = pendingNext, p.index == n, p.path == path { return }
        let id = newID()
        guard let req = request(queue[n], id: id) else { return }
        pendingNext = (id, n, path)
        pipeline.setNext(req)
    }

    private func following(_ i: Int) -> Int? {
        if i + 1 < queue.count { return i + 1 }
        return repeatMode != .off ? 0 : nil
    }

    private func nextIndex(auto: Bool) -> Int? {
        guard let index, !queue.isEmpty else { return nil }
        if auto && repeatMode == .one { return index }
        if index + 1 < queue.count { return index + 1 }
        if repeatMode != .off { return 0 }
        return nil
    }

    private func handle(_ event: AudioPipeline.Event) {
        switch event {
        case .outputUnavailable:
            if let pos = pipeline.position(), pos.id == currentID { currentTime = pos.seconds }
            isPlaying = false
            stopTicker()
            updateNowPlaying()
            onOutputUnavailable?()
        case .duration(let id, let d):
            if id == currentID, d > 0, abs(d - duration) > 0.01 { duration = d }
        case .started(let id):
            guard let p = pendingNext, p.id == id, queue.indices.contains(p.index), queue[p.index].path == p.path else { return }
            currentID = id
            index = p.index
            pendingNext = nil
            currentTime = 0
            duration = queue[p.index].duration
            consecutiveFailures = 0
            scheduleNext()
            trackDidChange(started: true)
        case .finished(let id):
            guard id == currentID, let index else { return }
            // Fin de la file : on revient au début du dernier morceau, en pause.
            startPlayback(at: index, autoplay: false)
        case .failed(let id):
            if id == currentID {
                currentFailed()
            } else if let p = pendingNext, p.id == id {
                if queue.indices.contains(p.index) { reportFailure(queue[p.index]) }
                pendingNext = nil
                scheduleNext(skipping: p.index)
            }
        }
    }

    private func reportFailure(_ track: Track) {
        NSLog("BetterMusique: lecture impossible de \(track.path)")
        onPlaybackError?(track)
    }

    private func currentFailed() {
        guard let failed = current else { return }
        hasStream = false
        reportFailure(failed)
        consecutiveFailures += 1
        // On saute au suivant, mais jamais en boucle infinie si toute la file est illisible.
        if consecutiveFailures < 5, let n = nextIndex(auto: false), n != index {
            startPlayback(at: n, autoplay: true)
        } else {
            isPlaying = false
            consecutiveFailures = 0
            stopTicker()
            updateNowPlaying()
        }
    }

    private func startTicker() {
        guard ticker == nil else { return }
        let t = Timer(timeInterval: 0.1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        RunLoop.main.add(t, forMode: .common)
        ticker = t
    }

    private func stopTicker() {
        ticker?.invalidate()
        ticker = nil
    }

    private func tick() {
        guard isPlaying else { stopTicker(); return }
        if let pos = pipeline.position(), pos.id == currentID, pos.seconds.isFinite {
            currentTime = pos.seconds
        }
        if currentTime > 1 { consecutiveFailures = 0 }
        if Date().timeIntervalSince(lastSave) > 5 { saveState() }
    }

    private func trackDidChange(started: Bool) {
        if started, let t = current { onTrackStarted?(t) }
        updateNowPlaying()
        loadNowPlayingArtwork()
        saveState()
    }

    // MARK: - Centre de contrôle / touches multimédia

    nonisolated private static func registerRemoteCommands(_ player: PlayerService) {
        let c = MPRemoteCommandCenter.shared()
        let p = WeakPlayer(player)
        c.playCommand.addTarget { _ in Task { @MainActor in p.value?.resume() }; return .success }
        c.pauseCommand.addTarget { _ in Task { @MainActor in p.value?.pause() }; return .success }
        c.togglePlayPauseCommand.addTarget { _ in Task { @MainActor in p.value?.togglePlayPause() }; return .success }
        c.nextTrackCommand.addTarget { _ in Task { @MainActor in p.value?.next() }; return .success }
        c.previousTrackCommand.addTarget { _ in Task { @MainActor in p.value?.previous() }; return .success }
        c.changePlaybackPositionCommand.addTarget { event in
            guard let e = event as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            let t = e.positionTime
            Task { @MainActor in p.value?.seek(to: t) }
            return .success
        }
        c.changeShuffleModeCommand.addTarget { event in
            guard let e = event as? MPChangeShuffleModeCommandEvent else { return .commandFailed }
            let on = e.shuffleType != .off
            Task { @MainActor in p.value?.setShuffle(on) }
            return .success
        }
        c.changeRepeatModeCommand.addTarget { event in
            guard let e = event as? MPChangeRepeatModeCommandEvent else { return .commandFailed }
            let mode: RepeatMode = e.repeatType == .one ? .one : (e.repeatType == .all ? .all : .off)
            Task { @MainActor in p.value?.setRepeat(mode) }
            return .success
        }
    }

    nonisolated private static func makeArtwork(_ cgImage: CGImage) -> MPMediaItemArtwork {
        let size = NSSize(width: cgImage.width, height: cgImage.height)
        let image = NSImage(cgImage: cgImage, size: size)
        // Pochette en haute qualité (jusqu'à 1024 px) ; le système demande la taille qu'il affiche.
        return MPMediaItemArtwork(boundsSize: size) { requested in
            guard requested.width > 0, requested.width < size.width else { return image }
            let small = NSImage(size: requested)
            small.lockFocus()
            NSGraphicsContext.current?.imageInterpolation = .high
            image.draw(in: NSRect(origin: .zero, size: requested))
            small.unlockFocus()
            return small
        }
    }

    private func loadNowPlayingArtwork() {
        artworkTask?.cancel()
        guard let track = current, artworkPath != track.path else { return }
        artworkTask = Task { [weak self] in
            let image = await ArtworkLoader.shared.image(for: track, size: .large)
            guard let self, !Task.isCancelled, self.current?.path == track.path else { return }
            self.nowPlayingArtwork = image.map(Self.makeArtwork)
            self.artworkPath = track.path
            self.updateNowPlaying()
        }
    }

    private func updateNowPlaying() {
        let center = MPNowPlayingInfoCenter.default()
        guard let t = current else {
            center.nowPlayingInfo = nil
            center.playbackState = .stopped
            return
        }
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: t.title,
            MPMediaItemPropertyArtist: t.artist,
            MPMediaItemPropertyAlbumTitle: t.album,
            MPMediaItemPropertyAlbumArtist: t.albumArtist,
            MPMediaItemPropertyPlaybackDuration: duration > 0 ? duration : t.duration,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: currentTime,
            MPNowPlayingInfoPropertyPlaybackRate: isPlaying ? 1.0 : 0.0,
            MPNowPlayingInfoPropertyDefaultPlaybackRate: 1.0,
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue,
            MPNowPlayingInfoPropertyPlaybackQueueCount: queue.count,
            MPNowPlayingInfoPropertyPlaybackQueueIndex: index ?? 0
        ]
        if let n = t.trackNumber { info[MPMediaItemPropertyAlbumTrackNumber] = n }
        if let n = t.discNumber { info[MPMediaItemPropertyDiscNumber] = n }
        if let g = t.genre { info[MPMediaItemPropertyGenre] = g }
        if let art = nowPlayingArtwork, artworkPath == t.path { info[MPMediaItemPropertyArtwork] = art }
        center.nowPlayingInfo = info
        center.playbackState = isPlaying ? .playing : .paused
        let c = MPRemoteCommandCenter.shared()
        c.nextTrackCommand.isEnabled = canGoNext
        c.changeShuffleModeCommand.currentShuffleType = shuffle ? .items : .off
        c.changeRepeatModeCommand.currentRepeatType = repeatMode == .one ? .one : (repeatMode == .all ? .all : .off)
        onStateChanged?()
    }

    // MARK: - Persistance de l'état de lecture

    private func scheduleSave() {
        saveTask?.cancel()
        saveTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(600))
            guard !Task.isCancelled else { return }
            self?.saveState()
        }
    }

    func saveState(synchronously: Bool = false) {
        guard restored || !queue.isEmpty else { return }
        lastSave = Date()
        let snapshot = PlaybackSnapshot(
            queue: queue.map(\.path),
            original: originalQueue.map(\.path),
            index: index,
            position: currentTime,
            shuffle: shuffle,
            repeatMode: repeatMode,
            volume: volume
        )
        let url = stateURL
        let seq = JSONWriter.nextSequence()
        guard let data = try? JSONEncoder().encode(snapshot) else { return }
        if synchronously {
            JSONWriter.shared.writeBlocking(data, to: url, sequence: seq)
        } else {
            Task.detached(priority: .utility) { await JSONWriter.shared.write(data, to: url, sequence: seq) }
        }
    }

    /// Reprise au lancement. `restoreQueue == false` (réglage) : on ne garde que volume, aléatoire, répétition.
    func restore(lookup: [String: Track], restoreQueue: Bool = true) {
        guard !restored else { return }
        restored = true
        guard let data = try? Data(contentsOf: stateURL),
              let s = try? JSONDecoder().decode(PlaybackSnapshot.self, from: data) else { return }
        volume = s.volume
        repeatMode = s.repeatMode
        shuffle = s.shuffle
        let q = s.queue.compactMap { lookup[$0] }
        guard restoreQueue else { return }
        originalQueue = s.original.compactMap { lookup[$0] }
        guard !q.isEmpty else { return }
        var start = 0
        if let i = s.index, s.queue.indices.contains(i) {
            let path = s.queue[i]
            start = q.firstIndex { $0.path == path } ?? 0
        }
        queue = q
        startPlayback(at: start, autoplay: false, seekTo: s.position)
    }
}
