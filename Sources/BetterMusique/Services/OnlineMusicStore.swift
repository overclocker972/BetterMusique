import Foundation
import Observation

/// Un téléchargement de la file.
struct DownloadItem: Identifiable, Equatable, Sendable {
    enum State: Equatable, Sendable {
        case queued
        case downloading(Double)
        case finishing
        case done(path: String)
        case failed(String)

        var isActive: Bool {
            switch self {
            case .queued, .downloading, .finishing: true
            case .done, .failed: false
            }
        }
    }

    let id = UUID()
    let result: OnlineResult
    let guess: TrackGuess
    var state: State = .queued
    /// Titre / artiste réellement écrits (connus à la fin).
    var meta: DownloadMetadata?
    /// Plan B : la source d'origine a échoué (DRM, vidéo supprimée…) → même morceau trouvé ailleurs.
    var fallback: OnlineResult?
    var note: String?
}

/// Comment le « meilleur résultat » a été choisi.
enum BestPickSource: Equatable, Sendable {
    case ranking
    case thinking      // classement affiché, Apple Intelligence réfléchit
    case ai
}

/// Page « Rechercher en ligne » : recherche YouTube + SoundCloud, choix du meilleur résultat
/// (classement + Apple Intelligence), file de téléchargements en arrière-plan.
@MainActor @Observable
final class OnlineMusicStore {
    var query = ""
    private(set) var results: [OnlineResult] = []
    private(set) var searchedQuery: String?
    private(set) var isSearching = false
    private(set) var searchError: String?
    private(set) var bestID: String?
    private(set) var bestSource: BestPickSource = .ranking
    private(set) var downloads: [DownloadItem] = []
    private(set) var tools: OnlineTools

    var activeDownloads: Int { downloads.filter { $0.state.isActive }.count }
    var best: OnlineResult? { results.first { $0.id == bestID } }

    /// Fournis par AppModel.
    @ObservationIgnored var rootProvider: @MainActor () -> URL? = { nil }
    @ObservationIgnored var settingsProvider: @MainActor () -> SettingsData = { SettingsData() }
    @ObservationIgnored var onDownloaded: (@MainActor (DownloadItem) -> Void)?
    @ObservationIgnored var onFailed: (@MainActor (DownloadItem) -> Void)?
    /// Remplaçables dans les tests.
    @ObservationIgnored var makeDownloader: @MainActor (OnlineTools) -> OnlineDownloader
    @ObservationIgnored var aiPicker: @Sendable (String, [OnlineResult]) async -> Int? = { q, c in
        await AIResultPicker.pick(query: q, candidates: c)
    }

    @ObservationIgnored private var searchTask: Task<Void, Never>?
    @ObservationIgnored private var searchGeneration = 0
    @ObservationIgnored private var queueTask: Task<Void, Never>?
    @ObservationIgnored private var currentDownloadID: UUID?

    init(tools: OnlineTools = .locate()) {
        self.tools = tools
        makeDownloader = { tools in
            var extra = [tools.ffmpeg, tools.node].compactMap { $0?.deletingLastPathComponent().path }
            if let yt = tools.ytDlp { extra.append(yt.deletingLastPathComponent().path) }
            return OnlineDownloader(tools: tools, runner: ProcessRunner(extraPath: extra))
        }
    }

    /// Cherche à nouveau yt-dlp / ffmpeg (après une installation).
    func refreshTools() {
        tools = OnlineTools.locate()
    }

    // MARK: - Recherche

    func search(_ text: String? = nil) {
        if let text { query = text }
        let q = query.trimmed
        guard !q.isEmpty else { return }
        searchTask?.cancel()
        searchGeneration += 1
        let gen = searchGeneration
        if !tools.isReady { refreshTools() }
        guard tools.ytDlp != nil else {
            searchError = OnlineError.toolsMissing(tools.installHint ?? "brew install yt-dlp").errorDescription
            results = []
            searchedQuery = q
            return
        }
        isSearching = true
        searchError = nil
        bestID = nil
        bestSource = .ranking
        let downloader = makeDownloader(tools)
        let settings = settingsProvider()
        let pick = aiPicker
        searchTask = Task { [weak self] in
            // YouTube et SoundCloud en parallèle ; SoundCloud sert de secours si YouTube ne trouve rien de bon.
            async let yt = Self.tryResults { try await downloader.search(q, source: .youtube, limit: 10) }
            async let sc = Self.tryResults { try await downloader.search(q, source: .soundcloud, limit: 6) }
            let (ytR, scR) = await (yt, sc)
            guard let self, gen == self.searchGeneration, !Task.isCancelled else { return }
            let all = (ytR.results ?? []) + (scR.results ?? [])
            let ranked = OnlineRanker.rank(all, query: q)
            self.results = ranked
            self.searchedQuery = q
            self.isSearching = false
            if ranked.isEmpty {
                self.searchError = ytR.error ?? scR.error
                return
            }
            self.bestID = ranked.first?.id

            // Apple Intelligence départage les premiers résultats quand le classement hésite.
            let candidates = OnlineRanker.plausible(ranked, query: q)
            if settings.onlineUseAI, candidates.count >= 2, OnlineRanker.isAmbiguous(ranked, query: q) {
                self.bestSource = .thinking
                let index = await pick(q, candidates)
                guard gen == self.searchGeneration, !Task.isCancelled else { return }
                if let index, candidates.indices.contains(index) {
                    let chosen = candidates[index]
                    self.bestID = chosen.id
                    self.bestSource = .ai
                    // Le choix passe en tête de liste
                    self.results = [chosen] + self.results.filter { $0.id != chosen.id }
                } else {
                    self.bestSource = .ranking
                }
            }
            if settings.onlineAutoDownload, let best = self.best { self.download(best) }
        }
    }

    private nonisolated static func tryResults(_ op: @Sendable () async throws -> [OnlineResult]) async -> (results: [OnlineResult]?, error: String?) {
        do { return (try await op(), nil) } catch { return (nil, error.localizedDescription) }
    }

    func clearSearch() {
        searchTask?.cancel()
        searchGeneration += 1
        query = ""
        results = []
        searchedQuery = nil
        searchError = nil
        bestID = nil
        isSearching = false
    }

    // MARK: - Téléchargements

    func download(_ result: OnlineResult) {
        // Déjà en file ou en cours : on ne le relance pas.
        if downloads.contains(where: { $0.result.id == result.id && $0.state.isActive }) { return }
        downloads.insert(DownloadItem(result: result, guess: result.guess), at: 0)
        processQueue()
    }

    func state(for result: OnlineResult) -> DownloadItem.State? {
        downloads.first { $0.result.id == result.id }?.state
    }

    func cancel(_ id: UUID) {
        guard let i = downloads.firstIndex(where: { $0.id == id }) else { return }
        if currentDownloadID == id {
            queueTask?.cancel()   // le processus yt-dlp est arrêté, la boucle reprend avec le suivant
        } else if downloads[i].state.isActive {
            downloads.remove(at: i)
        }
    }

    func retry(_ id: UUID) {
        guard let i = downloads.firstIndex(where: { $0.id == id }), case .failed = downloads[i].state else { return }
        downloads[i].state = .queued
        processQueue()
    }

    func remove(_ id: UUID) {
        downloads.removeAll { $0.id == id && !$0.state.isActive }
    }

    func clearFinished() {
        downloads.removeAll { !$0.state.isActive }
    }

    /// Un téléchargement à la fois (YouTube n'aime pas les rafales), dans l'ordre d'arrivée.
    private func processQueue() {
        guard queueTask == nil else { return }
        queueTask = Task { [weak self] in
            while let self, let item = self.downloads.last(where: { $0.state == .queued }) {
                await self.run(item)
                if Task.isCancelled {
                    // Annulation du morceau en cours seulement : on continue avec la suite.
                    self.queueTask = nil
                    self.processQueue()
                    return
                }
            }
            self?.queueTask = nil
        }
    }

    private func run(_ item: DownloadItem) async {
        let id = item.id
        currentDownloadID = id
        defer { currentDownloadID = nil }
        guard let root = rootProvider() else {
            update(id) { $0.state = .failed(OnlineError.noMusicFolder.errorDescription ?? "") }
            return
        }
        if !tools.isReady { refreshTools() }
        let settings = settingsProvider()
        let downloader = makeDownloader(tools)
        update(id) { $0.state = .downloading(0) }
        do {
            let done: (path: String, meta: DownloadMetadata)
            do {
                done = try await perform(item.result, id: id, downloader: downloader, root: root, settings: settings)
            } catch let error as OnlineError {
                // Plan B : même morceau sur l'autre site (ex. SoundCloud protégé par DRM → YouTube).
                guard !Task.isCancelled, case .download(let reason) = error,
                      let alt = await Self.findAlternative(for: item, downloader: downloader) else { throw error }
                try Task.checkCancellation()
                update(id) {
                    $0.fallback = alt
                    $0.note = "\(item.result.source.label) a refusé (\(Self.shortReason(reason))), essai sur \(alt.source.label)"
                    $0.state = .downloading(0)
                }
                done = try await perform(alt, id: id, downloader: downloader, root: root, settings: settings)
            }
            update(id) {
                $0.state = .done(path: done.path)
                $0.meta = done.meta
            }
            if let finished = downloads.first(where: { $0.id == id }) { onDownloaded?(finished) }
        } catch {
            if Task.isCancelled || error is CancellationError {
                downloads.removeAll { $0.id == id }
            } else {
                update(id) { $0.state = .failed(error.localizedDescription) }
                if let failed = downloads.first(where: { $0.id == id }) { onFailed?(failed) }
            }
        }
    }

    private func perform(_ result: OnlineResult, id: UUID, downloader: OnlineDownloader, root: URL,
                         settings: SettingsData) async throws -> (path: String, meta: DownloadMetadata) {
        try await downloader.download(result, format: settings.onlineFormat, into: root, lyrics: settings.onlineLyrics) { [weak self] stage in
            Task { @MainActor [weak self] in
                self?.update(id) { d in
                    guard d.state.isActive else { return }
                    switch stage {
                    case .downloading(let p): d.state = .downloading(p)
                    case .finishing: d.state = .finishing
                    }
                }
            }
        }
    }

    /// Cherche « artiste titre » sur l'autre site d'abord, puis sur le même, et garde un résultat
    /// qui porte bien le même titre (jamais un autre morceau par défaut).
    nonisolated static func findAlternative(for item: DownloadItem, downloader: OnlineDownloader) async -> OnlineResult? {
        let title = LyricsFetcher.baseTitle(item.guess.title)
        let query = "\(item.guess.artist) \(title)"
        let wanted = OnlineText.normalize(title)
        guard !wanted.isEmpty else { return nil }
        let order: [OnlineSource] = item.result.source == .soundcloud ? [.youtube, .soundcloud] : [.soundcloud, .youtube]
        for source in order {
            guard let found = try? await downloader.search(query, source: source, limit: 6) else { continue }
            let ranked = OnlineRanker.rank(found.filter { $0.id != item.result.id }, query: query)
            if let match = ranked.first(where: { r in
                OnlineText.normalize(r.guess.title).contains(wanted) && OnlineRanker.score(r, query: query) > 40
            }) {
                return match
            }
        }
        return nil
    }

    nonisolated static func shortReason(_ reason: String) -> String {
        let lower = reason.lowercased()
        if lower.contains("drm") { return "protégé par DRM" }
        if lower.contains("unavailable") || lower.contains("not available") { return "indisponible" }
        if lower.contains("403") || lower.contains("forbidden") { return "accès refusé" }
        if lower.contains("sign in") || lower.contains("age") { return "connexion requise" }
        return "erreur"
    }

    private func update(_ id: UUID, _ change: (inout DownloadItem) -> Void) {
        guard let i = downloads.firstIndex(where: { $0.id == id }) else { return }
        change(&downloads[i])
    }
}
