import Foundation
import Observation

private struct LibraryCache: Codable {
    var version: Int
    var rootPath: String
    var tracks: [Track]
    var unseen: [String]
}

/// État du dossier musique.
enum FolderStatus: Equatable, Sendable {
    case unknown
    case available
    /// Dossier renommé, supprimé, ou disque débranché.
    case missing
    /// Le dossier existe mais macOS refuse l'accès.
    case denied

    var isProblem: Bool { self == .missing || self == .denied }
}

/// Bibliothèque : cache disque, scan incrémental et mise à jour en temps réel (FSEvents).
@MainActor @Observable
final class LibraryStore {
    private(set) var tracksByPath: [String: Track] = [:]
    private(set) var allTracks: [Track] = []
    private(set) var albums: [Album] = []
    private(set) var artists: [Artist] = []
    private(set) var albumsByID: [String: Album] = [:]
    private(set) var artistsByID: [String: Artist] = [:]
    /// titre en minuscules → morceaux (pour relier un fichier introuvable)
    private(set) var tracksByTitle: [String: [Track]] = [:]
    private(set) var unseen: Set<String> = []
    private(set) var isScanning = false
    private(set) var scanTotal = 0
    private(set) var scanDone = 0
    private(set) var hasLoaded = false
    private(set) var root: URL?
    private(set) var status: FolderStatus = .unknown
    /// Incrémenté à chaque reconstruction des index (clé des caches de l'interface).
    private(set) var revision = 0

    @ObservationIgnored var onTracksRemoved: (@MainActor ([String]) -> Void)?
    @ObservationIgnored var onFolderEvent: (@MainActor ([String]) -> Void)?
    @ObservationIgnored var onLoaded: (@MainActor () -> Void)?
    @ObservationIgnored var onRebuilt: (@MainActor () -> Void)?
    @ObservationIgnored var onStatusChanged: (@MainActor (FolderStatus) -> Void)?

    @ObservationIgnored private var watcher: FolderWatcher?
    @ObservationIgnored private var pendingSizes: [String: Int64] = [:]
    @ObservationIgnored private var reconcileRunning = false
    @ObservationIgnored private var reconcileAgain = false
    @ObservationIgnored private var scheduled: Task<Void, Never>?
    @ObservationIgnored private var saveTask: Task<Void, Never>?
    @ObservationIgnored private var recoveryTask: Task<Void, Never>?
    @ObservationIgnored private var isFirstEverScan = false
    @ObservationIgnored private var generation = 0
    @ObservationIgnored private var loadedNotified = false
    @ObservationIgnored private var lastRebuild = Date.distantPast
    @ObservationIgnored private var rebuildDirty = false
    @ObservationIgnored let cacheURL: URL

    private static let cacheVersion = 3
    private static let rebuildInterval: TimeInterval = 0.5
    private static let ignoredEventExtensions: Set<String> = ["lrc", "jpg", "jpeg", "png", "webp", "json", "m3u", "m3u8", "txt", "mp4", "mov", "m4v"]

    init(cacheURL: URL = AppPaths.libraryCache) {
        self.cacheURL = cacheURL
    }

    // MARK: - Ouverture

    func open(root newRoot: URL) async {
        stopWatcher()
        recoveryTask?.cancel()
        generation += 1
        let gen = generation
        root = newRoot
        tracksByPath = [:]
        unseen = []
        pendingSizes = [:]
        loadedNotified = false
        hasLoaded = false
        setStatus(.unknown)
        rebuild()

        let rootPath = newRoot.standardizedFileURL.path
        let cacheURL = self.cacheURL
        let cache = await Task.detached(priority: .userInitiated) { () -> LibraryCache? in
            guard let data = try? Data(contentsOf: cacheURL) else { return nil }
            return try? JSONDecoder().decode(LibraryCache.self, from: data)
        }.value
        guard gen == generation else { return }

        if let cache, cache.rootPath == rootPath, cache.version == Self.cacheVersion {
            tracksByPath = Dictionary(cache.tracks.map { ($0.path, $0) }, uniquingKeysWith: { a, _ in a })
            unseen = Set(cache.unseen).intersection(tracksByPath.keys)
            isFirstEverScan = false
            rebuild()
            notifyLoaded()   // lancement instantané depuis le cache
        } else {
            isFirstEverScan = true
        }

        await reconcile()
        guard gen == generation else { return }
        if status == .available { startWatcher(newRoot) }
        notifyLoaded()
    }

    private func notifyLoaded() {
        guard !loadedNotified, root != nil else { return }
        if tracksByPath.isEmpty && isScanning { return }
        loadedNotified = true
        hasLoaded = true
        onLoaded?()
    }

    private func setStatus(_ s: FolderStatus) {
        guard status != s else { return }
        status = s
        onStatusChanged?(s)
    }

    // MARK: - Surveillance

    private func startWatcher(_ url: URL) {
        stopWatcher()
        let w = FolderWatcher(path: url.standardizedFileURL.path) { [weak self] events in
            Task { @MainActor in self?.handleEvents(events) }
        }
        watcher = w
        // FSEventStreamStart ouvre le dossier : cette ouverture peut attendre (autorisation macOS,
        // disque lent). On la fait hors du thread principal pour ne jamais figer l'interface.
        Task.detached(priority: .utility) { [weak self] in
            let ok = w.start()
            await MainActor.run { [weak self] in
                guard let self, self.watcher === w else { return }
                if ok {
                    // Ce qui est arrivé entre l'analyse et le démarrage de la surveillance n'a déclenché
                    // aucun événement : une passe rapide le rattrape.
                    self.scheduleReconcile(after: 0.1)
                } else {
                    self.watcher = nil
                }
            }
        }
    }

    private func stopWatcher() {
        watcher?.stop()
        watcher = nil
    }

    func handleEvents(_ events: [FolderEvent]) {
        guard let root else { return }
        if events.contains(where: { $0.rootChanged || $0.unmounted }) {
            // Le dossier lui-même a bougé : on vérifie tout de suite s'il est toujours là.
            if let problem = LibraryScanner.check(root: root) {
                if case .denied = problem { becameUnavailable(.denied) } else { becameUnavailable(.missing) }
                return
            }
            // Toujours là (ex. remis en place) : on redémarre la surveillance sur un flux neuf.
            startWatcher(root)
            scheduleReconcile(after: 0.3)
            return
        }
        if events.contains(where: \.mustRescan) {
            scheduleReconcile(after: 0.5)
            return
        }
        let paths = events.map(\.path)
        onFolderEvent?(paths)
        let relevant = paths.contains { p in
            let name = (p as NSString).lastPathComponent
            if name == ".DS_Store" { return false }
            let ext = (p as NSString).pathExtension.lowercased()
            return !Self.ignoredEventExtensions.contains(ext)
        }
        if relevant { scheduleReconcile(after: 0.5) }
    }

    private func becameUnavailable(_ s: FolderStatus) {
        stopWatcher()
        scheduled?.cancel()
        setStatus(s)
        hasLoaded = true
        startRecoveryPolling()
    }

    /// Tant que le dossier est absent, on vérifie toutes les 3 s s'il est revenu (disque rebranché…).
    private func startRecoveryPolling() {
        recoveryTask?.cancel()
        let gen = generation
        recoveryTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(3))
                guard let self, gen == self.generation, let root = self.root else { return }
                let problem = await Task.detached(priority: .utility) { LibraryScanner.check(root: root) }.value
                if problem == nil {
                    await self.retry()
                    return
                }
            }
        }
    }

    /// Bouton « Réessayer » (et retour automatique du dossier).
    func retry() async {
        guard let root else { return }
        recoveryTask?.cancel()
        recoveryTask = nil
        await reconcile()
        if status == .available, watcher == nil { startWatcher(root) }
    }

    func scheduleReconcile(after seconds: Double) {
        scheduled?.cancel()
        scheduled = Task { [weak self] in
            try? await Task.sleep(for: .seconds(seconds))
            guard !Task.isCancelled else { return }
            // Tâche non structurée : une annulation ultérieure ne doit pas interrompre la lecture des tags.
            Task { @MainActor [weak self] in await self?.reconcile() }
        }
    }

    func rescan() {
        Task { await retry() }
    }

    // MARK: - Réconciliation

    func reconcile() async {
        guard let root else { return }
        if reconcileRunning { reconcileAgain = true; return }
        reconcileRunning = true
        let gen = generation
        repeat {
            reconcileAgain = false
            await reconcilePass(root: root, gen: gen)
        } while reconcileAgain && gen == generation
        reconcileRunning = false
    }

    private func reconcilePass(root: URL, gen: Int) async {
        let result = await Task.detached(priority: .utility) { LibraryScanner.enumerate(root: root) }.value
        guard gen == generation else { return }

        let stamps: [String: FileStamp]
        let complete: Bool
        switch result {
        case .missing:
            becameUnavailable(.missing)
            return
        case .denied:
            becameUnavailable(.denied)
            return
        case .success(let s, let c):
            stamps = s
            complete = c
        }
        if status != .available {
            setStatus(.available)
            recoveryTask?.cancel()
        }

        // Si l'énumération est incomplète (sous-dossier illisible), on ne retire rien.
        let removed = complete ? tracksByPath.keys.filter { stamps[$0] == nil } : []
        var toRead: [FileStamp] = []
        var waiting = false
        let now = Date()

        for (path, stamp) in stamps {
            if let t = tracksByPath[path], t.fileSize == stamp.size,
               abs(t.modified.timeIntervalSince(stamp.modified)) < 0.5 { continue }
            // Le fichier est-il fini d'écrire ? (taille stable depuis ≥ 2 s)
            let age = now.timeIntervalSince(stamp.modified)
            let stable: Bool
            if age < 2 {
                stable = false
            } else if isFirstEverScan || age >= 6 {
                stable = true
            } else {
                stable = pendingSizes[path] == stamp.size
            }
            if !stable {
                pendingSizes[path] = stamp.size
                waiting = true
                continue
            }
            pendingSizes[path] = nil
            toRead.append(stamp)
        }

        var changed = false
        if !removed.isEmpty {
            for p in removed {
                tracksByPath[p] = nil
                unseen.remove(p)
                pendingSizes[p] = nil
            }
            changed = true
            rebuildDirty = true
        }

        if !toRead.isEmpty {
            isScanning = true
            scanTotal = toRead.count
            scanDone = 0
            let firstEver = isFirstEverScan
            let sorted = toRead.sorted { $0.path < $1.path }
            var start = 0
            while start < sorted.count {
                let batch = Array(sorted[start..<min(start + 48, sorted.count)])
                start += 48
                var dates: [String: Date] = [:]
                for s in batch {
                    dates[s.path] = tracksByPath[s.path]?.dateAdded ?? (firstEver ? min(s.created, s.modified) : Date())
                }
                let results = await Self.readBatch(batch, root: root, dates: dates)
                guard gen == generation else { isScanning = false; return }
                for t in results {
                    let isNew = tracksByPath[t.path] == nil
                    tracksByPath[t.path] = t
                    if isNew && !firstEver { unseen.insert(t.path) }
                }
                scanDone += batch.count
                rebuildDirty = true
                // Pendant un long scan : au plus 2 reconstructions par seconde.
                if Date().timeIntervalSince(lastRebuild) >= Self.rebuildInterval {
                    rebuild()
                    notifyLoaded()
                }
            }
            isScanning = false
            changed = true
        }

        if rebuildDirty { rebuild() }   // une seule reconstruction finale par passe
        if isFirstEverScan { isFirstEverScan = false; changed = true }
        if changed { scheduleSave() }
        if !removed.isEmpty { onTracksRemoved?(removed) }
        notifyLoaded()
        if waiting { scheduleReconcile(after: 2.0) }
    }

    nonisolated private static func readBatch(_ stamps: [FileStamp], root: URL, dates: [String: Date]) async -> [Track] {
        await withTaskGroup(of: Track.self) { group in
            for s in stamps {
                let date = dates[s.path] ?? Date()
                group.addTask { await MetadataReader.read(stamp: s, root: root, dateAdded: date) }
            }
            var out: [Track] = []
            for await t in group { out.append(t) }
            return out
        }
    }

    // MARK: - « Nouveau »

    func markSeen<S: Sequence>(_ paths: S) where S.Element == String {
        var changed = false
        for p in paths where unseen.contains(p) {
            unseen.remove(p)
            changed = true
        }
        if changed { scheduleSave() }
    }

    func markAllSeen() {
        guard !unseen.isEmpty else { return }
        unseen = []
        scheduleSave()
    }

    // MARK: - Index dérivés

    private func rebuild() {
        rebuildDirty = false
        lastRebuild = Date()
        let tracks = tracksByPath.values.sorted(by: Self.libraryOrder)
        allTracks = tracks

        var groups: [String: [Track]] = [:]
        var byTitle: [String: [Track]] = [:]
        for t in tracks {
            groups[t.albumKey, default: []].append(t)
            byTitle[t.title.lowercased(), default: []].append(t)
        }
        tracksByTitle = byTitle
        let builtAlbums = groups.map { key, ts -> Album in
            let sorted = ts.sorted(by: Self.albumOrder)
            return Album(
                id: key,
                title: sorted[0].album,
                artist: sorted[0].albumArtist,
                year: ts.compactMap(\.year).max(),
                tracks: sorted,
                dateAdded: ts.map(\.dateAdded).max() ?? .distantPast
            )
        }.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
        albums = builtAlbums
        albumsByID = Dictionary(builtAlbums.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })

        var byArtist: [String: [Album]] = [:]
        for a in builtAlbums { byArtist[a.artist.lowercased(), default: []].append(a) }
        let builtArtists = byArtist.map { key, als -> Artist in
            let sortedAlbums = als.sorted { ($0.year ?? 0, $0.title) > ($1.year ?? 0, $1.title) }
            return Artist(id: key, name: als[0].artist, albums: sortedAlbums, tracks: sortedAlbums.flatMap(\.tracks))
        }.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        artists = builtArtists
        artistsByID = Dictionary(builtArtists.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        revision &+= 1
        onRebuilt?()
    }

    nonisolated static func albumOrder(_ a: Track, _ b: Track) -> Bool {
        if (a.discNumber ?? 1) != (b.discNumber ?? 1) { return (a.discNumber ?? 1) < (b.discNumber ?? 1) }
        if (a.trackNumber ?? 999) != (b.trackNumber ?? 999) { return (a.trackNumber ?? 999) < (b.trackNumber ?? 999) }
        return a.title.localizedStandardCompare(b.title) == .orderedAscending
    }

    nonisolated static func libraryOrder(_ a: Track, _ b: Track) -> Bool {
        let c1 = a.albumArtist.localizedStandardCompare(b.albumArtist)
        if c1 != .orderedSame { return c1 == .orderedAscending }
        let c2 = a.album.localizedStandardCompare(b.album)
        if c2 != .orderedSame { return c2 == .orderedAscending }
        if albumOrder(a, b) { return true }
        if albumOrder(b, a) { return false }
        return a.path < b.path
    }

    // MARK: - Cache

    private func scheduleSave() {
        saveTask?.cancel()
        saveTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(1))
            guard !Task.isCancelled else { return }
            self?.saveNow()
        }
    }

    func saveNow() {
        guard let root else { return }
        let cache = LibraryCache(
            version: Self.cacheVersion,
            rootPath: root.standardizedFileURL.path,
            tracks: Array(tracksByPath.values),
            unseen: Array(unseen)
        )
        let url = cacheURL
        let seq = JSONWriter.nextSequence()
        Task.detached(priority: .utility) {
            guard let data = try? JSONEncoder().encode(cache) else { return }
            await JSONWriter.shared.write(data, to: url, sequence: seq)
        }
    }

    /// Arrêt propre (changement de dossier, tests).
    func close() {
        generation += 1
        stopWatcher()
        recoveryTask?.cancel()
        scheduled?.cancel()
    }
}
