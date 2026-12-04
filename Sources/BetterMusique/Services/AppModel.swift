import AppKit
import SwiftUI

struct Toast: Identifiable, Equatable {
    let id = UUID()
    let message: String
    let symbol: String
    /// Libellé du bouton (« Annuler », « Afficher dans le Finder »…), nil = pas de bouton.
    let actionLabel: String?
    var isError = false

    static func == (a: Toast, b: Toast) -> Bool { a.id == b.id }
}

private struct UndoEntry {
    let label: String
    let action: @MainActor () -> Void
}

/// Résultats de recherche (calculés hors du thread principal).
struct SearchResults: Sendable {
    let query: String
    let tracks: [Track]
    let albums: [Album]
    let artists: [Artist]
    var playlists: [Playlist] = []
    let revision: Int
}

/// Liste affichée (triée) et mémorisée.
struct DisplayList {
    let tracks: [Track]
    let indexByPath: [String: Int]
    let token: Int
}

private struct RecentEntry: Codable, Hashable {
    var item: RecentItem
    var date: Date
}

/// Point central de l'app : relie bibliothèque, playlists, lecteur et état d'interface.
@MainActor @Observable
final class AppModel {
    static let shared = AppModel()

    let library = LibraryStore()
    let playlists = PlaylistStore()
    let downtify = DowntifyImporter()
    let player = PlayerService()
    let access = FolderAccess()
    let settings = AppSettings()
    let loudness = LoudnessStore()
    let saver = ScreenSaverBridge()
    let online = OnlineMusicStore()

    var route: Route? = .home {
        didSet {
            guard oldValue != route else { return }
            selection = []
            navPath = []
            if !searchText.isEmpty { searchText = "" }
        }
    }
    var navPath: [NavItem] = []
    var selection: Set<String> = []
    /// Ordre d'affichage de la liste visible (pour ordonner une sélection multiple)
    @ObservationIgnored var visibleOrder: [String] = []
    var searchText = "" {
        didSet { if searchText != oldValue { scheduleSearch() } }
    }
    private(set) var search: SearchResults?
    var libraryTab: LibraryTab = .songs
    var showFullPlayer = false {
        didSet { if showFullPlayer != oldValue { updateMetering(); if !showFullPlayer { showQuickEqualizer = false } } }
    }
    var toast: Toast?
    var showPlaylistPicker = false
    var pickerTargets: [String] = []
    var newPlaylistTargets: [String]?
    var renamingPlaylist: Playlist?
    var deletingPlaylist: Playlist?
    var lyrics: Lyrics?
    var palette: [RGBColor] = ColorExtractor.fallback
    var artworkRevision = 0
    /// Clip vidéo à côté du morceau en cours (Downtify : « <fichier>-video.mp4 »).
    var currentClip: URL?
    /// Grande pochette du morceau en cours (fonds du lecteur, économiseur).
    var nowPlayingArtwork: CGImage?
    /// Morceau auquel appartient `nowPlayingArtwork` (la pochette arrive après le changement de morceau).
    @ObservationIgnored var nowPlayingArtworkPath: String?
    /// Popover de l'égaliseur ouvert depuis le lecteur plein écran.
    var showQuickEqualizer = false
    /// Fenêtre visible à l'écran (sinon on met en pause les animations coûteuses).
    private(set) var isWindowVisible = true
    private(set) var recents: [RecentItem] = []
    var showBackups = false
    /// Ouvre la fenêtre Réglages (fourni par la vue racine).
    @ObservationIgnored var openSettingsAction: (@MainActor () -> Void)?

    func openSettings(tab: SettingsTab? = nil) {
        openSettingsAction?()
        if let tab {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) {
                NotificationCenter.default.post(name: .bmOpenSettingsTab, object: tab)
            }
        }
    }

    /// ⌘F : incrémenté pour donner le focus au champ de recherche.
    var searchFocusRequest = 0

    func focusSearch() {
        if showFullPlayer { toggleFullPlayer() }
        searchFocusRequest &+= 1
    }

    @ObservationIgnored private var undoStack: [UndoEntry] = []
    @ObservationIgnored private var toastTask: Task<Void, Never>?
    @ObservationIgnored private var toastAction: (@MainActor () -> Void)?
    @ObservationIgnored private var keyMonitor: Any?
    @ObservationIgnored private var bootstrapped = false
    @ObservationIgnored private var searchTask: Task<Void, Never>?
    @ObservationIgnored private var searchRevision = 0
    @ObservationIgnored private var syncTask: Task<Void, Never>?
    @ObservationIgnored private var recentEntries: [RecentEntry] = []
    @ObservationIgnored private var generalMemo: (key: [Int], tracks: [Track])?
    @ObservationIgnored private var unseenMemo: (key: [Int], count: Int)?
    @ObservationIgnored private var displayMemo: [String: (key: [Int], list: DisplayList)] = [:]
    @ObservationIgnored private var windowObservers: [NSObjectProtocol] = []

    var canUndo: Bool { !undoStack.isEmpty }

    // MARK: - Collections dérivées (mémorisées)

    /// Change dès que la bibliothèque ou les playlists changent.
    var dataToken: Int { library.revision &* 1_000_003 &+ playlists.revision }

    /// « Général » : tout ce qui n'est dans aucune playlist BetterMusique.
    var generalTracks: [Track] {
        let key = [library.revision, playlists.revision]
        if let memo = generalMemo, memo.key == key { return memo.tracks }
        let membership = playlists.membership
        let tracks = library.allTracks.filter { membership[$0.path] == nil }
        generalMemo = (key, tracks)
        return tracks
    }

    var generalUnseenCount: Int {
        let unseen = library.unseen
        let key = [library.revision, playlists.revision, unseen.count]
        if let memo = unseenMemo, memo.key == key { return memo.count }
        let membership = playlists.membership
        let count = unseen.reduce(0) { $0 + (membership[$1] == nil && library.tracksByPath[$1] != nil ? 1 : 0) }
        unseenMemo = (key, count)
        return count
    }

    /// Liste triée mémorisée : le tri n'est refait que si les données ou le tri changent.
    func displayList(id: String, tracks: [Track], sort: TrackSort?, extraToken: Int = 0) -> DisplayList {
        let key = [dataToken, extraToken, sort?.hashValue ?? 0, tracks.count]
        if let memo = displayMemo[id], memo.key == key { return memo.list }
        let sorted = sort?.apply(tracks) ?? tracks
        var index: [String: Int] = [:]
        index.reserveCapacity(sorted.count)
        for (i, t) in sorted.enumerated() where index[t.path] == nil { index[t.path] = i }
        var hasher = Hasher()
        hasher.combine(key)
        hasher.combine(id)
        let list = DisplayList(tracks: sorted, indexByPath: index, token: hasher.finalize())
        if displayMemo.count > 40 { displayMemo.removeAll() }
        displayMemo[id] = (key, list)
        return list
    }

    // MARK: - Morceaux introuvables

    func isMissing(_ path: String) -> Bool { library.tracksByPath[path] == nil }

    /// Morceaux d'une playlist, y compris ceux dont le fichier est introuvable (affichés grisés).
    func tracks(for playlist: Playlist) -> [Track] {
        playlist.trackPaths.map { path in
            library.tracksByPath[path] ?? Self.placeholder(path: path, snapshot: playlist.snapshots[path])
        }
    }

    func playableTracks(for playlist: Playlist) -> [Track] {
        playlist.trackPaths.compactMap { library.tracksByPath[$0] }
    }

    func playable(_ tracks: [Track]) -> [Track] { tracks.filter { library.tracksByPath[$0.path] != nil } }

    static func placeholder(path: String, snapshot: TrackSnapshot?) -> Track {
        let file = ((path as NSString).lastPathComponent as NSString).deletingPathExtension
        return Track(
            path: path,
            title: snapshot?.title ?? file,
            artist: snapshot?.artist ?? "",
            album: snapshot?.album ?? "",
            albumArtist: snapshot?.artist ?? "",
            year: nil, trackNumber: nil, discNumber: nil, genre: nil,
            duration: snapshot?.duration ?? 0,
            hasEmbeddedArtwork: false,
            fileSize: 0,
            modified: .distantPast,
            dateAdded: .distantPast
        )
    }

    /// Un fichier introuvable a-t-il réapparu ailleurs (même titre, artiste, durée) ?
    func relinkCandidate(for path: String, in playlistID: UUID) -> Track? {
        guard isMissing(path), let playlist = playlists.playlist(playlistID),
              let snap = playlist.snapshots[path] else { return nil }
        let candidates = library.tracksByTitle[snap.title.lowercased()] ?? []
        let matches = candidates.filter {
            $0.path != path
                && $0.artist.compare(snap.artist, options: [.caseInsensitive, .diacriticInsensitive]) == .orderedSame
                && (snap.duration <= 0 || abs($0.duration - snap.duration) <= 2)
                && !playlist.trackPaths.contains($0.path)
        }
        // On préfère un fichier qui n'est encore dans aucune playlist (typiquement : le même, déplacé).
        return matches.first { playlists.membership[$0.path] == nil } ?? matches.first
    }

    func relink(_ old: String, to new: Track) {
        guard ensureWritable() else { return }
        var before: [(UUID, [String])] = []
        withAnimation(.spring(response: 0.42, dampingFraction: 0.9)) {
            before = playlists.relink(old, to: new.path)
        }
        guard !before.isEmpty else { return }
        library.markSeen([new.path])
        let message = "Relié à « \(new.title) »"
        pushUndo(message) { [weak self] in self?.playlists.restoreOrders(before) }
        showToast(message, symbol: "link", undoable: true)
    }

    // MARK: - Recherche (différée de 150 ms, calculée hors du thread principal)

    private func scheduleSearch() {
        searchTask?.cancel()
        let query = searchText.trimmingCharacters(in: .whitespaces)
        guard !query.isEmpty else { search = nil; return }
        searchRevision += 1
        let rev = searchRevision
        let tracks = library.allTracks, albums = library.albums, artists = library.artists
        let lists = playlists.playlists
        searchTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(150))
            guard !Task.isCancelled else { return }
            let results = await Task.detached(priority: .userInitiated) {
                Self.computeSearch(query, tracks: tracks, albums: albums, artists: artists, playlists: lists, revision: rev)
            }.value
            guard let self, !Task.isCancelled, rev == self.searchRevision else { return }
            self.search = results
        }
    }

    nonisolated static func computeSearch(_ q: String, tracks: [Track], albums: [Album], artists: [Artist],
                                          playlists: [Playlist] = [], revision: Int) -> SearchResults {
        let words = q.split(separator: " ").map(String.init)
        func matches(_ fields: [String]) -> Bool {
            words.allSatisfy { w in fields.contains { $0.localizedStandardContains(w) } }
        }
        return SearchResults(
            query: q,
            tracks: tracks.filter { matches([$0.title, $0.artist, $0.album]) },
            albums: albums.filter { matches([$0.title, $0.artist]) },
            artists: artists.filter { matches([$0.name]) },
            playlists: playlists.filter { matches([$0.name]) },
            revision: revision
        )
    }

    // MARK: - Démarrage

    func bootstrap() {
        guard !bootstrapped else { return }
        bootstrapped = true
        installKeyMonitor()
        observeWindowVisibility()
        loadRecents()
        applySettings(settings.data, previous: nil)
        settings.onChange = { [weak self] old, new in self?.applySettings(new, previous: old) }
        player.onStateChanged = { [weak self] in self?.publishNowPlaying() }
        windowObservers.append(NotificationCenter.default.addObserver(forName: NSApplication.willTerminateNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.publishNowPlaying(force: true, quitting: true)
                self?.settings.saveBlocking()
            }
        })
        playlists.snapshotProvider = { [weak self] path in
            self?.library.tracksByPath[path].map(TrackSnapshot.init)
        }
        library.onTracksRemoved = { [weak self] removed in self?.handleRemoved(removed) }
        library.onFolderEvent = { [weak self] paths in self?.handleFolderEvent(paths) }
        library.onLoaded = { [weak self] in
            guard let self else { return }
            self.player.restore(lookup: self.library.tracksByPath, restoreQueue: self.settings.data.restoreQueueOnLaunch)
            self.scheduleSync()
        }
        library.onRebuilt = { [weak self] in
            guard let self else { return }
            self.scheduleSync()
            if !self.searchText.isEmpty { self.scheduleSearch() }
        }
        playlists.onChanged = { [weak self] in
            guard let self, !self.searchText.isEmpty else { return }
            self.scheduleSearch()
        }
        player.onTrackStarted = { [weak self] track in self?.library.markSeen([track.path]) }
        player.onPlaybackError = { [weak self] track in self?.playbackFailed(track) }
        player.onOutputUnavailable = { [weak self] in
            self?.showToast("Sortie audio indisponible : réessayez (ou vérifiez le son dans Réglages Système)",
                            symbol: "speaker.slash.fill", actionLabel: nil, isError: true)
        }
        setUpOnline()
        if let url = access.restore() { openLibrary(url) }
        DebugDriver.startIfRequested(self)
    }

    func chooseFolder() {
        guard let url = access.choose() else { return }
        openLibrary(url)
    }

    /// Bouton « Réessayer » de l'écran « Dossier introuvable ».
    func retryFolder() {
        if let url = access.restore(), url.standardizedFileURL != library.root?.standardizedFileURL {
            openLibrary(url)   // le dossier a été déplacé : le signet pointe vers son nouvel emplacement
        } else {
            Task { await library.retry() }
        }
    }

    private func openLibrary(_ url: URL) {
        ArtworkLoader.shared.setRoot(url)
        player.setRoot(url)
        selection = []
        navPath = []
        artworkRevision += 1
        downtify.reset()
        downtify.scheduleScan(root: url, delay: 0) { [weak self] in self?.scheduleSync() }
        Task { await library.open(root: url) }
    }

    private func handleRemoved(_ removed: [String]) {
        // Les playlists ne sont JAMAIS modifiées ici : un fichier disparu y reste, grisé « Introuvable ».
        let set = Set(removed)
        selection.subtract(set)
        player.removeTracks(set)
    }

    private func handleFolderEvent(_ paths: [String]) {
        guard let root = library.root else { return }
        let lower = paths.map { $0.lowercased() }
        if lower.contains(where: { $0.hasSuffix(".m3u") || $0.hasSuffix(".m3u8") || $0.contains("/playlists") }) {
            downtify.scheduleScan(root: root) { [weak self] in self?.scheduleSync() }
        }
        if lower.contains(where: { $0.hasSuffix(".jpg") || $0.hasSuffix(".jpeg") || $0.hasSuffix(".png") || $0.hasSuffix(".webp") }) {
            ArtworkLoader.shared.clear()
            artworkRevision += 1
        }
        if let current = player.current {
            if Self.touchesLyrics(of: current, root: root, eventPaths: paths) { Task { await refreshNowPlayingExtras() } }
            if Self.touchesClip(of: current, root: root, eventPaths: paths) { refreshClip() }
        }
    }

    /// Forme comparable d'un chemin : NFC + minuscules (FSEvents peut renvoyer « é » décomposé)
    /// et /private/var → /var.
    nonisolated static func comparable(_ path: String) -> String {
        var p = path.precomposedStringWithCanonicalMapping.lowercased()
        if p.hasPrefix("/private/") { p.removeFirst("/private".count) }
        return p
    }

    /// Un événement du dossier concerne-t-il le .lrc du morceau en cours ?
    nonisolated static func touchesLyrics(of track: Track, root: URL, eventPaths: [String]) -> Bool {
        let lrc = comparable(track.url(in: root).deletingPathExtension().path + ".lrc")
        return eventPaths.contains { comparable($0) == lrc }
    }

    /// … ou un clip vidéo à côté de lui ?
    nonisolated static func touchesClip(of track: Track, root: URL, eventPaths: [String]) -> Bool {
        let candidates = Set(ClipFinder.candidates(for: track.url(in: root)).map { comparable($0.path) })
        return eventPaths.contains { candidates.contains(comparable($0)) }
    }

    /// Import Downtify + mise à jour des infos mémorisées, une fois la bibliothèque stable.
    func rescheduleSync() { scheduleSync() }

    private func scheduleSync() {
        syncTask?.cancel()
        syncTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(600))
            guard let self, !Task.isCancelled else { return }
            guard self.library.hasLoaded, self.library.status == .available, !self.library.isScanning else { return }
            self.playlists.refreshSnapshots(self.library.tracksByPath)
            guard self.downtify.hasScanned, self.settings.data.importDowntifyPlaylists else { return }
            let lookup = self.library.tracksByPath
            var events: [DowntifyImporter.Event] = []
            withAnimation(.spring(response: 0.42, dampingFraction: 0.9)) {
                events = self.downtify.sync(store: self.playlists) { lookup[$0] != nil }
            }
            self.announce(events)
        }
    }

    private func announce(_ events: [DowntifyImporter.Event]) {
        guard !events.isEmpty else { return }
        let imported = events.compactMap { if case .imported(let n, _) = $0 { n } else { nil } }
        let appended = events.compactMap { if case .appended(let n, let c) = $0 { (n, c) } else { nil } }
        if !imported.isEmpty {
            let names = imported.map { "« \($0) »" }.joined(separator: ", ")
            showToast(imported.count == 1 ? "Playlist Downtify importée : \(names)" : "Playlists Downtify importées : \(names)",
                      symbol: "arrow.down.circle.fill")
        } else if let (name, count) = appended.first {
            showToast("\(Format.count(count, "nouveau titre", "nouveaux titres")) dans « \(name) »", symbol: "arrow.down.circle.fill")
        }
    }

    func refreshClip() {
        guard let track = player.current, let root = library.root else { currentClip = nil; return }
        let clip = ClipFinder.clip(for: track.url(in: root))
        if clip != currentClip { currentClip = clip }
    }

    /// Paroles + couleurs de la pochette du morceau en cours.
    func refreshNowPlayingExtras() async {
        guard let track = player.current, let root = library.root else {
            lyrics = nil
            nowPlayingArtwork = nil
            nowPlayingArtworkPath = nil
            currentClip = nil
            publishNowPlaying(force: true)
            return
        }
        lyrics = nil
        refreshClip()
        async let loadedLyrics = LyricsLoader.load(for: track, root: root)
        let image = await ArtworkLoader.shared.image(for: track, size: .small)
        let large = await ArtworkLoader.shared.image(for: track, size: .large)
        let newPalette = await Task.detached(priority: .utility) {
            image.map { ColorExtractor.palette(from: $0) } ?? ColorExtractor.fallback
        }.value
        let result = await loadedLyrics
        guard player.current?.path == track.path else { return }
        withAnimation(.easeInOut(duration: 1.2)) {
            palette = newPalette
            nowPlayingArtwork = large
        }
        nowPlayingArtworkPath = large == nil ? nil : track.path
        lyrics = result
        publishNowPlaying(force: true)
    }

    // MARK: - Lecture

    func play(_ tracks: [Track], startAt: Int = 0, source: RecentItem? = nil) {
        let ok = playable(tracks)
        guard !ok.isEmpty else { return }
        // Ajuste l'index de départ si des morceaux introuvables ont été écartés.
        var start = 0
        if tracks.indices.contains(startAt), let i = ok.firstIndex(where: { $0.path == tracks[startAt].path }) { start = i }
        player.play(ok, startAt: start)
        if let source { noteRecent(source) }
    }

    func playShuffled(_ tracks: [Track], source: RecentItem? = nil) {
        let ok = playable(tracks)
        guard !ok.isEmpty else { return }
        player.playShuffled(ok)
        if let source { noteRecent(source) }
    }

    /// Double-clic : un morceau → lit la liste à partir de lui ; plusieurs → lit la sélection.
    func playSelection(_ ids: Set<String>, in display: [Track], source: RecentItem? = nil) {
        guard !ids.isEmpty else { return }
        if ids.count == 1, let i = display.firstIndex(where: { ids.contains($0.path) }) {
            guard !isMissing(display[i].path) else { return }
            play(display, startAt: i, source: source)
        } else {
            play(display.filter { ids.contains($0.path) }, source: source)
        }
    }

    func orderedTracks(_ ids: some Collection<String>) -> [Track] {
        let set = Set(ids)
        var result: [Track] = []
        var seen = Set<String>()
        for p in visibleOrder where set.contains(p) {
            if let t = library.tracksByPath[p] { result.append(t); seen.insert(p) }
        }
        for t in library.allTracks where set.contains(t.path) && !seen.contains(t.path) { result.append(t) }
        return result
    }

    func showInFinder(_ paths: [String]) {
        guard let root = library.root else { return }
        let urls = paths.compactMap { library.tracksByPath[$0]?.url(in: root) }
        guard !urls.isEmpty else { return }
        NSWorkspace.shared.activateFileViewerSelecting(urls)
    }

    func toggleFullPlayer() {
        guard player.current != nil || showFullPlayer else { return }
        withAnimation(.spring(response: 0.55, dampingFraction: 0.86)) { showFullPlayer.toggle() }
    }

    private func playbackFailed(_ track: Track) {
        guard let root = library.root else { return }
        let url = track.url(in: root)
        showToast("Lecture impossible : \(track.title)", symbol: "exclamationmark.triangle.fill",
                  actionLabel: "Afficher dans le Finder", isError: true) {
            NSWorkspace.shared.activateFileViewerSelecting([url])
        }
    }

    // MARK: - Écoutés récemment

    private func noteRecent(_ item: RecentItem) {
        recentEntries.removeAll { $0.item == item }
        recentEntries.insert(RecentEntry(item: item, date: Date()), at: 0)
        if recentEntries.count > 16 { recentEntries.removeLast(recentEntries.count - 16) }
        recents = recentEntries.map(\.item)
        let seq = JSONWriter.nextSequence()
        if let data = try? JSONWriter.encoder().encode(recentEntries) {
            let url = AppPaths.recents
            Task.detached(priority: .utility) { await JSONWriter.shared.write(data, to: url, sequence: seq) }
        }
    }

    private func loadRecents() {
        guard let data = try? Data(contentsOf: AppPaths.recents),
              let entries = try? JSONWriter.decoder().decode([RecentEntry].self, from: data) else { return }
        recentEntries = entries
        recents = entries.map(\.item)
    }

    // MARK: - Playlists

    /// En lecture seule (fichier illisible), toute modification est refusée avec un message.
    private func ensureWritable() -> Bool {
        guard playlists.isReadOnly else { return true }
        showToast("Playlists en lecture seule : restaurez une sauvegarde d'abord", symbol: "lock.fill", actionLabel: nil, isError: true)
        return false
    }

    func add(_ paths: [String], to id: UUID) {
        guard ensureWritable(), let playlist = playlists.playlist(id), !paths.isEmpty else { return }
        var added: [String] = []
        withAnimation(.spring(response: 0.42, dampingFraction: 0.9)) {
            added = playlists.add(paths, to: id)
            selection.subtract(added)
        }
        guard !added.isEmpty else {
            showToast("Déjà dans « \(playlist.name) »", symbol: "info.circle.fill")
            return
        }
        library.markSeen(added)
        let message = added.count == 1
            ? "Ajouté à « \(playlist.name) »"
            : "\(added.count) morceaux ajoutés à « \(playlist.name) »"
        pushUndo(message) { [weak self] in
            withAnimation(.spring(response: 0.42, dampingFraction: 0.9)) { _ = self?.playlists.remove(Set(added), from: id) }
        }
        showToast(message, symbol: "checkmark.circle.fill", undoable: true)
    }

    func createPlaylist(named name: String, adding paths: [String]) {
        guard ensureWritable() else { return }
        var created: Playlist?
        withAnimation(.spring(response: 0.42, dampingFraction: 0.9)) {
            created = playlists.create(name: name, paths: paths)
            selection.subtract(paths)
        }
        guard let created else { return }
        library.markSeen(paths)
        let message = paths.isEmpty
            ? "Playlist « \(created.name) » créée"
            : "Ajouté à la nouvelle playlist « \(created.name) »"
        pushUndo(message) { [weak self] in
            withAnimation(.smooth) { _ = self?.playlists.delete(created.id) }
            if self?.route == .playlist(created.id) { self?.route = .home }
        }
        showToast(message, symbol: "music.note.list", undoable: true)
        if paths.isEmpty { route = .playlist(created.id) }
    }

    func requestNewPlaylist(with paths: [String]) {
        guard ensureWritable() else { return }
        newPlaylistTargets = paths
    }

    func openPlaylistPicker() {
        var targets = orderedTracks(selection).map(\.path)
        if targets.isEmpty, let current = player.current { targets = [current.path] }
        guard !targets.isEmpty, ensureWritable() else { return }
        pickerTargets = targets
        showPlaylistPicker = true
    }

    func removeFromPlaylist(_ paths: [String], _ id: UUID) {
        guard ensureWritable(), let playlist = playlists.playlist(id), !paths.isEmpty else { return }
        var removed: [(String, Int)] = []
        withAnimation(.spring(response: 0.42, dampingFraction: 0.9)) {
            removed = playlists.remove(Set(paths), from: id)
            selection.subtract(paths)
        }
        guard !removed.isEmpty else { return }
        let message = removed.count == 1
            ? "Retiré de « \(playlist.name) »"
            : "\(removed.count) morceaux retirés de « \(playlist.name) »"
        pushUndo(message) { [weak self] in
            withAnimation(.smooth) { self?.playlists.reinsert(removed, into: id) }
        }
        showToast(message, symbol: "minus.circle.fill", undoable: true)
    }

    func movePlaylistTracks(_ id: UUID, from: IndexSet, to: Int) {
        guard ensureWritable(), let before = playlists.playlist(id)?.trackPaths else { return }
        playlists.move(in: id, from: from, to: to)
        pushUndo("Réorganisation") { [weak self] in self?.playlists.setOrder(before, in: id) }
    }

    func renamePlaylist(_ id: UUID, to name: String) {
        guard ensureWritable(), let old = playlists.playlist(id)?.name else { return }
        playlists.rename(id, to: name)
        pushUndo("Renommer") { [weak self] in self?.playlists.rename(id, to: old) }
    }

    func deletePlaylist(_ id: UUID) {
        guard ensureWritable(), let (removed, index) = playlists.delete(id) else { return }
        if route == .playlist(id) { route = .home }
        pushUndo("Suppression") { [weak self] in withAnimation(.smooth) { self?.playlists.restore(removed, at: index) } }
        showToast("Playlist « \(removed.name) » supprimée", symbol: "trash.fill", undoable: true)
    }

    func restoreBackup(_ backup: PlaylistBackup) {
        do {
            try playlists.restoreBackup(backup)
            undoStack.removeAll()
            showToast("Sauvegarde du \(backup.date.formatted(date: .abbreviated, time: .shortened)) restaurée", symbol: "clock.arrow.circlepath")
            scheduleSync()
        } catch {
            showToast("Cette sauvegarde est illisible", symbol: "exclamationmark.triangle.fill", actionLabel: nil, isError: true)
        }
    }

    // MARK: - Annuler & notifications

    private func pushUndo(_ label: String, _ action: @escaping @MainActor () -> Void) {
        undoStack.append(UndoEntry(label: label, action: action))
        if undoStack.count > 50 { undoStack.removeFirst() }
    }

    func undo() {
        guard let entry = undoStack.popLast() else { return }
        entry.action()
        showToast("Annulé : " + entry.label.prefix(1).lowercased() + entry.label.dropFirst(), symbol: "arrow.uturn.backward.circle.fill")
    }

    func showToast(_ message: String, symbol: String, undoable: Bool = false) {
        showToast(message, symbol: symbol, actionLabel: undoable ? "Annuler" : nil) { [weak self] in self?.undo() }
    }

    func showToast(_ message: String, symbol: String, actionLabel: String?, isError: Bool = false,
                   action: (@MainActor () -> Void)? = nil) {
        toastAction = actionLabel == nil ? nil : action
        withAnimation(.spring(response: 0.4, dampingFraction: 0.82)) {
            toast = Toast(message: message, symbol: symbol, actionLabel: actionLabel, isError: isError)
        }
        toastTask?.cancel()
        toastTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(actionLabel != nil ? 5 : 2.8))
            guard !Task.isCancelled else { return }
            withAnimation(.easeOut(duration: 0.3)) { self?.toast = nil }
        }
    }

    func performToastAction() {
        let action = toastAction
        toastAction = nil
        withAnimation(.easeOut(duration: 0.2)) { toast = nil }
        action?()
    }

    // MARK: - Visibilité de la fenêtre

    private func observeWindowVisibility() {
        let nc = NotificationCenter.default
        let names: [Notification.Name] = [
            NSWindow.didChangeOcclusionStateNotification, NSWindow.didMiniaturizeNotification,
            NSWindow.didDeminiaturizeNotification, NSApplication.didHideNotification, NSApplication.didUnhideNotification
        ]
        for name in names {
            windowObservers.append(nc.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.updateWindowVisibility() }
            })
        }
    }

    private func updateWindowVisibility() {
        let visible = !NSApp.isHidden && NSApp.windows.contains {
            $0.isVisible && !$0.isMiniaturized && $0.occlusionState.contains(.visible) && $0.frame.width > 600
        }
        if visible != isWindowVisible {
            isWindowVisible = visible
            updateMetering()
        }
    }

    // MARK: - Clavier

    private func installKeyMonitor() {
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            let handled = MainActor.assumeIsolated { self?.handleKey(event) ?? false }
            return handled ? nil : event
        }
    }

    /// Vrai si un champ de texte a le focus (recherche, renommage…).
    static var isEditingText: Bool {
        NSApp.keyWindow?.firstResponder is NSText
    }

    private func handleKey(_ event: NSEvent) -> Bool {
        let code = event.keyCode
        let flags = event.modifierFlags.intersection([.command, .option, .control, .shift])
        guard let window = NSApp.keyWindow else { return false }

        if window.firstResponder is NSText {
            // ⌘Z, ⌘←, ⌘→ appartiennent au champ de texte : on ne les laisse pas aux menus de l'app.
            let isArrow = code == 123 || code == 124
            if isArrow && flags.contains(.command) && flags.isSubset(of: [.command, .shift]) {
                window.firstResponder?.keyDown(with: event)
                return true
            }
            if code == 6 && flags == [.command] {           // ⌘Z
                NSApp.sendAction(Selector(("undo:")), to: nil, from: nil)
                return true
            }
            if code == 6 && flags == [.command, .shift] {   // ⇧⌘Z
                NSApp.sendAction(Selector(("redo:")), to: nil, from: nil)
                return true
            }
            return false
        }

        // Ne jamais intercepter les touches dans une feuille ou les réglages
        guard !window.isSheet, window.attachedSheet == nil,
              !(window.identifier?.rawValue.lowercased().contains("settings") ?? false) else { return false }
        switch code {
        case 49 where flags.isEmpty: // espace
            player.togglePlayPause()
            return true
        case 53 where showFullPlayer: // échap
            toggleFullPlayer()
            return true
        default:
            return false
        }
    }
}
