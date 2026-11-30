import AppKit
import AVFoundation
import MediaPlayer
import Observation

private struct PlaybackSnapshot: Codable {
    var queue: [String]
    var original: [String]
    var index: Int?
    var position: Double
    var shuffle: Bool
    var repeatMode: PlayerService.RepeatMode
    var volume: Double
}

/// Lecture : AVQueuePlayer avec préchargement du morceau suivant (enchaînement sans coupure),
/// file d'attente, aléatoire, répétition, Centre de contrôle et touches multimédia.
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
        didSet { player.volume = Float(volume); scheduleSave() }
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

    @ObservationIgnored private let player = AVQueuePlayer()
    @ObservationIgnored private var root: URL?
    @ObservationIgnored private var currentItem: AVPlayerItem?
    @ObservationIgnored private var preloadedItem: AVPlayerItem?
    @ObservationIgnored private var preloadedIndex: Int?
    @ObservationIgnored private var originalQueue: [Track] = []
    @ObservationIgnored private var timeObserver: Any?
    @ObservationIgnored private var observers: [NSObjectProtocol] = []
    @ObservationIgnored private var lastSave = Date.distantPast
    @ObservationIgnored private var saveTask: Task<Void, Never>?
    @ObservationIgnored private var artworkTask: Task<Void, Never>?
    @ObservationIgnored private var nowPlayingArtwork: MPMediaItemArtwork?
    @ObservationIgnored private var artworkPath: String?
    @ObservationIgnored private var restored = false
    @ObservationIgnored private var statusObservations: [ObjectIdentifier: NSKeyValueObservation] = [:]
    @ObservationIgnored private var consecutiveFailures = 0
    @ObservationIgnored private let stateURL: URL

    init(stateURL: URL = AppPaths.playbackState) {
        self.stateURL = stateURL
        player.volume = Float(volume)
        player.actionAtItemEnd = .advance
        timeObserver = player.addPeriodicTimeObserver(
            forInterval: CMTime(seconds: 0.1, preferredTimescale: 600), queue: .main
        ) { [weak self] time in
            let seconds = time.seconds
            MainActor.assumeIsolated { self?.tick(seconds) }
        }
        let nc = NotificationCenter.default
        observers.append(nc.addObserver(forName: AVPlayerItem.didPlayToEndTimeNotification, object: nil, queue: .main) { [weak self] note in
            let id = note.object.map { ObjectIdentifier($0 as AnyObject) }
            MainActor.assumeIsolated { self?.itemEnded(id) }
        })
        observers.append(nc.addObserver(forName: AVPlayerItem.failedToPlayToEndTimeNotification, object: nil, queue: .main) { [weak self] note in
            let id = note.object.map { ObjectIdentifier($0 as AnyObject) }
            MainActor.assumeIsolated { self?.itemFailed(id) }
        })
        observers.append(nc.addObserver(forName: NSApplication.willTerminateNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.saveState(synchronously: true) }
        })
        Self.registerRemoteCommands(self)
    }

    func setRoot(_ url: URL?) {
        if root != nil, root != url { stop() }
        root = url
    }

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
        preloadNext()
        scheduleSave()
    }

    func addToQueue(_ tracks: [Track]) {
        guard !tracks.isEmpty else { return }
        guard index != nil else { play(tracks); return }
        queue += tracks
        originalQueue += tracks
        preloadNext()
        scheduleSave()
    }

    func togglePlayPause() {
        isPlaying ? pause() : resume()
    }

    func resume() {
        guard let index else { return }
        if player.currentItem == nil || player.currentItem !== currentItem {
            startPlayback(at: index, autoplay: true, seekTo: currentTime)
            return
        }
        player.play()
        isPlaying = true
        updateNowPlaying()
    }

    func pause() {
        player.pause()
        isPlaying = false
        updateNowPlaying()
        saveState()
    }

    func stop() {
        player.removeAllItems()
        currentItem = nil
        preloadedItem = nil
        preloadedIndex = nil
        queue = []
        originalQueue = []
        index = nil
        isPlaying = false
        currentTime = 0
        duration = 0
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
        let t = max(0, min(seconds, duration > 0 ? duration - 0.05 : seconds))
        currentTime = t
        player.seek(to: CMTime(seconds: t, preferredTimescale: 600), toleranceBefore: .zero, toleranceAfter: .zero)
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
            preloadNext()
        }
        scheduleSave()
    }

    func cycleRepeat() {
        switch repeatMode {
        case .off: repeatMode = .all
        case .all: repeatMode = .one
        case .one: repeatMode = .off
        }
        preloadNext()
        scheduleSave()
    }

    /// Des fichiers ont disparu du dossier.
    func removeTracks(_ paths: Set<String>) {
        guard queue.contains(where: { paths.contains($0.path) }) else { return }
        if let cur = current, paths.contains(cur.path) {
            stop()
            return
        }
        let curPath = current?.path
        queue.removeAll { paths.contains($0.path) }
        originalQueue.removeAll { paths.contains($0.path) }
        index = queue.firstIndex { $0.path == curPath }
        preloadNext()
        scheduleSave()
    }

    // MARK: - Moteur

    private func makeItem(_ track: Track) -> AVPlayerItem? {
        guard let root else { return nil }
        let item = AVPlayerItem(url: track.url(in: root))
        item.preferredForwardBufferDuration = 10
        let id = ObjectIdentifier(item)
        // Un fichier illisible passe en .failed sans forcément envoyer de notification de fin.
        statusObservations[id] = item.observe(\.status, options: [.new]) { [weak self] item, _ in
            guard item.status == .failed else { return }
            Task { @MainActor [weak self] in self?.itemFailed(id) }
        }
        return item
    }

    private func startPlayback(at i: Int, autoplay: Bool, seekTo: Double = 0) {
        guard queue.indices.contains(i), let item = makeItem(queue[i]) else { return }
        player.removeAllItems()
        pruneObservations(keeping: [item])
        preloadedItem = nil
        preloadedIndex = nil
        currentItem = item
        index = i
        player.insert(item, after: nil)
        currentTime = seekTo
        duration = queue[i].duration
        if seekTo > 0 { seekWhenReady(item, to: seekTo) }
        preloadNext()
        if autoplay {
            player.play()
            isPlaying = true
        } else {
            player.pause()
            isPlaying = false
        }
        trackDidChange(started: autoplay)
    }

    private func seekWhenReady(_ item: AVPlayerItem, to seconds: Double) {
        Task { @MainActor [weak self] in
            for _ in 0..<80 {
                if item.status != .unknown { break }
                try? await Task.sleep(for: .milliseconds(50))
            }
            guard let self, self.currentItem === item, item.status == .readyToPlay else { return }
            item.seek(to: CMTime(seconds: seconds, preferredTimescale: 600), toleranceBefore: .zero, toleranceAfter: .zero, completionHandler: nil)
            self.currentTime = seconds
        }
    }

    /// Prépare l'élément suivant dans l'AVQueuePlayer → transition sans blanc.
    private func preloadNext() {
        if let pre = preloadedItem, pre !== currentItem { player.remove(pre) }
        preloadedItem = nil
        preloadedIndex = nil
        guard let currentItem, let n = nextIndex(auto: true), let item = makeItem(queue[n]) else { return }
        if player.canInsert(item, after: currentItem) {
            player.insert(item, after: currentItem)
            preloadedItem = item
            preloadedIndex = n
        }
    }

    private func nextIndex(auto: Bool) -> Int? {
        guard let index, !queue.isEmpty else { return nil }
        if auto && repeatMode == .one { return index }
        if index + 1 < queue.count { return index + 1 }
        if repeatMode != .off { return 0 }
        return nil
    }

    private func itemEnded(_ id: ObjectIdentifier?) {
        guard let currentItem, id == ObjectIdentifier(currentItem) else { return }
        if let pre = preloadedItem, let n = preloadedIndex {
            self.currentItem = pre
            index = n
            preloadedItem = nil
            preloadedIndex = nil
            currentTime = 0
            duration = queue[n].duration
            consecutiveFailures = 0
            pruneObservations(keeping: [pre])
            preloadNext()
            trackDidChange(started: true)
        } else if let index {
            // Fin de la file : on revient au début du dernier morceau, en pause.
            startPlayback(at: index, autoplay: false)
        }
    }

    private func itemFailed(_ id: ObjectIdentifier?) {
        guard let currentItem, id == ObjectIdentifier(currentItem), let failed = current else { return }
        guard statusObservations[ObjectIdentifier(currentItem)] != nil else { return } // déjà traité
        statusObservations[ObjectIdentifier(currentItem)] = nil
        NSLog("BetterMusique: lecture impossible de \(failed.path)")
        onPlaybackError?(failed)
        consecutiveFailures += 1
        // On saute au suivant, mais jamais en boucle infinie si toute la file est illisible.
        if consecutiveFailures < 5, let n = nextIndex(auto: false), n != index {
            startPlayback(at: n, autoplay: true)
        } else {
            player.pause()
            isPlaying = false
            consecutiveFailures = 0
            updateNowPlaying()
        }
    }

    private func pruneObservations(keeping items: [AVPlayerItem]) {
        let keep = Set(items.map(ObjectIdentifier.init))
        statusObservations = statusObservations.filter { keep.contains($0.key) }
    }

    private func tick(_ seconds: Double) {
        guard let item = currentItem, player.currentItem === item else { return }
        if seconds.isFinite, seconds >= 0 { currentTime = seconds }
        let d = item.duration.seconds
        let newDuration = d.isFinite && d > 0 ? d : (current?.duration ?? 0)
        if abs(newDuration - duration) > 0.01 { duration = newDuration }
        let playing = player.timeControlStatus != .paused
        if playing != isPlaying {
            isPlaying = playing
            updateNowPlaying()
        }
        if playing && currentTime > 1 { consecutiveFailures = 0 }
        if isPlaying && Date().timeIntervalSince(lastSave) > 5 { saveState() }
    }

    private func trackDidChange(started: Bool) {
        if started, let t = current { onTrackStarted?(t) }
        updateNowPlaying()
        loadNowPlayingArtwork()
        saveState()
    }

    // MARK: - Centre de contrôle / touches multimédia

    nonisolated private static func registerRemoteCommands(_ p: PlayerService) {
        let c = MPRemoteCommandCenter.shared()
        c.playCommand.addTarget { _ in Task { @MainActor in p.resume() }; return .success }
        c.pauseCommand.addTarget { _ in Task { @MainActor in p.pause() }; return .success }
        c.togglePlayPauseCommand.addTarget { _ in Task { @MainActor in p.togglePlayPause() }; return .success }
        c.nextTrackCommand.addTarget { _ in Task { @MainActor in p.next() }; return .success }
        c.previousTrackCommand.addTarget { _ in Task { @MainActor in p.previous() }; return .success }
        c.changePlaybackPositionCommand.addTarget { event in
            guard let e = event as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            let t = e.positionTime
            Task { @MainActor in p.seek(to: t) }
            return .success
        }
    }

    nonisolated private static func makeArtwork(_ cgImage: CGImage) -> MPMediaItemArtwork {
        let size = NSSize(width: cgImage.width, height: cgImage.height)
        let image = NSImage(cgImage: cgImage, size: size)
        return MPMediaItemArtwork(boundsSize: size) { _ in image }
    }

    private func loadNowPlayingArtwork() {
        artworkTask?.cancel()
        guard let track = current, artworkPath != track.path else { return }
        artworkTask = Task { [weak self] in
            let image = await ArtworkLoader.shared.image(for: track, maxPixel: 600)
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
            MPMediaItemPropertyPlaybackDuration: duration > 0 ? duration : t.duration,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: currentTime,
            MPNowPlayingInfoPropertyPlaybackRate: isPlaying ? 1.0 : 0.0,
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue
        ]
        if let art = nowPlayingArtwork, artworkPath == t.path { info[MPMediaItemPropertyArtwork] = art }
        center.nowPlayingInfo = info
        center.playbackState = isPlaying ? .playing : .paused
        MPRemoteCommandCenter.shared().nextTrackCommand.isEnabled = canGoNext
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

    func restore(lookup: [String: Track]) {
        guard !restored else { return }
        restored = true
        guard let data = try? Data(contentsOf: stateURL),
              let s = try? JSONDecoder().decode(PlaybackSnapshot.self, from: data) else { return }
        volume = s.volume
        repeatMode = s.repeatMode
        shuffle = s.shuffle
        let q = s.queue.compactMap { lookup[$0] }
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
