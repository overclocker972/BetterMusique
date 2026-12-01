import Foundation
import Observation

/// Une sauvegarde de playlists.json disponible pour restauration.
struct PlaylistBackup: Identifiable, Hashable, Sendable {
    let url: URL
    let date: Date
    let playlistCount: Int
    let trackCount: Int
    var id: URL { url }
    var kind: String {
        let name = url.lastPathComponent
        if name.hasPrefix("avant-restauration") { return "Avant restauration" }
        if name.hasPrefix("illisible") { return "Fichier illisible mis de côté" }
        if name.hasPrefix("v1") { return "Ancien format" }
        return "Automatique"
    }
}

/// Playlists BetterMusique, persistées en JSON dans Application Support.
///
/// Sécurité des données :
/// - schéma versionné (`schemaVersion`), migration de l'ancien format (tableau simple) ;
/// - si le fichier est illisible ou plus récent que l'app : **lecture seule**, rien n'est jamais réécrit ;
/// - après chaque sauvegarde réussie : rotation de 3 sauvegardes horodatées (Sauvegardes/auto-*.json) ;
/// - restauration d'une sauvegarde depuis l'interface.
@MainActor @Observable
final class PlaylistStore {
    private(set) var playlists: [Playlist] = []
    /// chemin de morceau → playlists qui le contiennent
    private(set) var membership: [String: [UUID]] = [:]
    /// fichier .m3u (nom) → lien vers une playlist
    private(set) var downtify: [String: DowntifyLink] = [:]
    /// Incrémenté à chaque modification (sert de clé aux caches de l'interface).
    private(set) var revision = 0
    /// Non nil = le fichier n'a pas pu être chargé → lecture seule.
    private(set) var loadProblem: String?
    private(set) var backups: [PlaylistBackup] = []

    var isReadOnly: Bool { loadProblem != nil }

    /// Fournit titre/artiste/durée d'un morceau présent, pour les mémoriser dans la playlist.
    /// Appelé après chaque modification (pour rafraîchir la recherche).
    @ObservationIgnored var onChanged: (@MainActor () -> Void)?

    @ObservationIgnored var snapshotProvider: (@MainActor (String) -> TrackSnapshot?)?

    @ObservationIgnored let fileURL: URL
    @ObservationIgnored let backupsDirectory: URL
    @ObservationIgnored private var lastSave: Task<Void, Never>?
    @ObservationIgnored private var backedUpThisSession = false

    nonisolated static let backupsToKeep = 3
    nonisolated static let backupMinimumInterval: TimeInterval = 10 * 60

    init(fileURL: URL = AppPaths.playlists, backupsDirectory: URL = AppPaths.backupsDirectory) {
        self.fileURL = fileURL
        self.backupsDirectory = backupsDirectory
        load()
    }

    // MARK: - Lecture

    func playlist(_ id: UUID) -> Playlist? { playlists.first { $0.id == id } }
    func contains(_ path: String, in id: UUID) -> Bool { membership[path]?.contains(id) ?? false }
    func names(for path: String) -> [String] {
        (membership[path] ?? []).compactMap { id in playlist(id)?.name }
    }
    /// Nom du .m3u Downtify lié à cette playlist, s'il y en a un.
    func downtifyFile(for id: UUID) -> String? {
        downtify.first { $0.value.playlistID == id }?.key
    }

    func uniqueName(_ base: String) -> String {
        let trimmed = base.trimmingCharacters(in: .whitespacesAndNewlines)
        let root = trimmed.isEmpty ? "Nouvelle playlist" : trimmed
        let existing = Set(playlists.map { $0.name.lowercased() })
        if !existing.contains(root.lowercased()) { return root }
        var n = 2
        while existing.contains("\(root) \(n)".lowercased()) { n += 1 }
        return "\(root) \(n)"
    }

    // MARK: - Modifications (toutes refusées en lecture seule)

    @discardableResult
    func create(name: String, paths: [String] = []) -> Playlist? {
        guard !isReadOnly else { return nil }
        var seen = Set<String>()
        let unique = paths.filter { seen.insert($0).inserted }
        var p = Playlist(name: uniqueName(name), trackPaths: unique)
        for path in unique { if let s = snapshotProvider?(path) { p.snapshots[path] = s } }
        playlists.append(p)
        didChange()
        return p
    }

    func restore(_ playlist: Playlist, at index: Int) {
        guard !isReadOnly, self.playlist(playlist.id) == nil else { return }
        playlists.insert(playlist, at: min(max(0, index), playlists.count))
        didChange()
    }

    func rename(_ id: UUID, to name: String) {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !isReadOnly, !trimmed.isEmpty, let i = index(id) else { return }
        playlists[i].name = trimmed
        playlists[i].modified = Date()
        didChange()
    }

    /// Supprime la playlist (jamais les fichiers). Renvoie la playlist et son index pour l'annulation.
    @discardableResult
    func delete(_ id: UUID) -> (Playlist, Int)? {
        guard !isReadOnly, let i = index(id) else { return nil }
        let removed = playlists.remove(at: i)
        didChange()
        return (removed, i)
    }

    /// Ajoute les morceaux absents à la fin ; renvoie ceux réellement ajoutés.
    @discardableResult
    func add(_ paths: [String], to id: UUID) -> [String] {
        guard !isReadOnly, let i = index(id) else { return [] }
        var existing = Set(playlists[i].trackPaths)
        var added: [String] = []
        for p in paths where existing.insert(p).inserted { added.append(p) }
        guard !added.isEmpty else { return [] }
        playlists[i].trackPaths += added
        for p in added { if let s = snapshotProvider?(p) { playlists[i].snapshots[p] = s } }
        playlists[i].modified = Date()
        didChange()
        return added
    }

    /// Retire des morceaux ; renvoie (chemin, index) pour pouvoir annuler.
    @discardableResult
    func remove(_ paths: Set<String>, from id: UUID) -> [(String, Int)] {
        guard !isReadOnly, let i = index(id) else { return [] }
        var removed: [(String, Int)] = []
        for (idx, p) in playlists[i].trackPaths.enumerated() where paths.contains(p) { removed.append((p, idx)) }
        guard !removed.isEmpty else { return [] }
        playlists[i].trackPaths.removeAll { paths.contains($0) }
        playlists[i].modified = Date()
        didChange()
        return removed
    }

    func reinsert(_ entries: [(String, Int)], into id: UUID) {
        guard !isReadOnly, let i = index(id) else { return }
        for (path, idx) in entries.sorted(by: { $0.1 < $1.1 }) where !playlists[i].trackPaths.contains(path) {
            playlists[i].trackPaths.insert(path, at: min(idx, playlists[i].trackPaths.count))
        }
        playlists[i].modified = Date()
        didChange()
    }

    func move(in id: UUID, from source: IndexSet, to destination: Int) {
        guard !isReadOnly, let i = index(id) else { return }
        playlists[i].trackPaths.move(fromOffsets: source, toOffset: destination)
        playlists[i].modified = Date()
        didChange()
    }

    func setOrder(_ paths: [String], in id: UUID) {
        guard !isReadOnly, let i = index(id) else { return }
        playlists[i].trackPaths = paths
        playlists[i].modified = Date()
        didChange()
    }

    /// Remplace un fichier introuvable par un autre (même morceau déplacé/renommé) dans toutes les playlists.
    /// Renvoie l'état précédent des playlists touchées, pour l'annulation.
    @discardableResult
    func relink(_ old: String, to new: String) -> [(UUID, [String])] {
        guard !isReadOnly, old != new else { return [] }
        var before: [(UUID, [String])] = []
        for i in playlists.indices where playlists[i].trackPaths.contains(old) {
            before.append((playlists[i].id, playlists[i].trackPaths))
            if playlists[i].trackPaths.contains(new) {
                playlists[i].trackPaths.removeAll { $0 == old }
            } else {
                playlists[i].trackPaths = playlists[i].trackPaths.map { $0 == old ? new : $0 }
            }
            if let s = snapshotProvider?(new) { playlists[i].snapshots[new] = s }
            playlists[i].modified = Date()
        }
        if !before.isEmpty { didChange() }
        return before
    }

    func restoreOrders(_ orders: [(UUID, [String])]) {
        guard !isReadOnly else { return }
        for (id, paths) in orders { if let i = index(id) { playlists[i].trackPaths = paths } }
        didChange()
    }

    /// Met à jour les infos mémorisées des morceaux présents (sans rien retirer).
    func refreshSnapshots(_ lookup: [String: Track]) {
        guard !isReadOnly else { return }
        var changed = false
        for i in playlists.indices {
            for path in playlists[i].trackPaths {
                guard let t = lookup[path] else { continue }
                let snap = TrackSnapshot(t)
                if playlists[i].snapshots[path] != snap { playlists[i].snapshots[path] = snap; changed = true }
            }
        }
        if changed { save() }
    }

    // MARK: - Downtify

    func setDowntifyLink(_ file: String, _ link: DowntifyLink) {
        guard !isReadOnly, downtify[file] != link else { return }
        downtify[file] = link
        didChange()
    }

    // MARK: - Persistance

    private func index(_ id: UUID) -> Int? { playlists.firstIndex { $0.id == id } }

    private func didChange() {
        rebuildMembership()
        revision &+= 1
        save()
        onChanged?()
    }

    private func rebuildMembership() {
        var m: [String: [UUID]] = [:]
        for p in playlists {
            for path in p.trackPaths { m[path, default: []].append(p.id) }
        }
        membership = m
    }

    enum Decoded {
        case current(PlaylistFile)
        case legacy([Playlist])
        case tooNew(Int)
    }

    /// Décode le contenu de playlists.json (nouveau format, ancien format, ou version inconnue).
    nonisolated static func decode(_ data: Data) throws -> Decoded {
        let decoder = JSONWriter.decoder()
        struct VersionProbe: Decodable { let schemaVersion: Int }
        if let probe = try? decoder.decode(VersionProbe.self, from: data) {
            if probe.schemaVersion > PlaylistFile.currentVersion { return .tooNew(probe.schemaVersion) }
            return .current(try decoder.decode(PlaylistFile.self, from: data))
        }
        return .legacy(try decoder.decode([Playlist].self, from: data))
    }

    private func load() {
        defer { rebuildMembership(); revision &+= 1; refreshBackups() }
        let fm = FileManager.default
        guard fm.fileExists(atPath: fileURL.path) else {
            loadProblem = nil
            return
        }
        let data: Data
        do {
            data = try Data(contentsOf: fileURL)
        } catch {
            loadProblem = "Le fichier des playlists n'a pas pu être lu (\(error.localizedDescription))."
            return
        }
        do {
            switch try Self.decode(data) {
            case .current(let file):
                playlists = file.playlists
                downtify = file.downtify
                loadProblem = nil
            case .legacy(let list):
                playlists = list
                downtify = [:]
                loadProblem = nil
                // Migration : on garde une copie de l'ancien format, puis on réécrit en v2.
                copyToBackups(prefix: "v1")
                save()
            case .tooNew(let v):
                loadProblem = "Le fichier des playlists vient d'une version plus récente de BetterMusique (schéma \(v))."
            }
        } catch {
            loadProblem = "Le fichier des playlists est illisible ou abîmé."
        }
    }

    /// Recharge depuis le disque (bouton « Réessayer » de la bannière).
    func reload() {
        playlists = []
        downtify = [:]
        load()
    }

    private func save() {
        guard !isReadOnly else { return }
        let file = PlaylistFile(playlists: playlists, downtify: downtify)
        let data: Data
        do {
            data = try JSONWriter.encoder().encode(file)
        } catch {
            NSLog("BetterMusique: encodage des playlists impossible: \(error)")
            return
        }
        let seq = JSONWriter.nextSequence()
        let url = fileURL
        let dir = backupsDirectory
        let force = !backedUpThisSession
        backedUpThisSession = true
        let previous = lastSave
        lastSave = Task { [weak self] in
            _ = await previous?.value
            let written = await JSONWriter.shared.write(data, to: url, sequence: seq) { written in
                Self.rotateBackups(of: written, in: dir, force: force)
            }
            if written { self?.refreshBackups() }
        }
    }

    /// Attend la fin des sauvegardes en cours (tests, fermeture).
    func flush() async {
        while let task = lastSave {
            await task.value
            if task == lastSave { break }
        }
    }

    /// Copie le fichier fraîchement écrit dans Sauvegardes/auto-<date>.json et ne garde que les 3 plus récentes.
    /// Une nouvelle copie au plus toutes les 10 minutes (et toujours à la première sauvegarde d'une session),
    /// pour que les 3 sauvegardes couvrent une vraie période.
    nonisolated static func rotateBackups(of file: URL, in dir: URL, force: Bool, now: Date = Date()) {
        let fm = FileManager.default
        try? fm.createDirectory(at: dir, withIntermediateDirectories: true)
        let autos = ((try? fm.contentsOfDirectory(atPath: dir.path)) ?? [])
            .filter { $0.hasPrefix("auto-") && $0.hasSuffix(".json") }
            .sorted()
        if !force, let newest = autos.last,
           let date = (try? fm.attributesOfItem(atPath: dir.appendingPathComponent(newest).path))?[.modificationDate] as? Date,
           now.timeIntervalSince(date) < backupMinimumInterval {
            return
        }
        var name = "auto-\(stamp(now)).json"
        var n = 2
        while fm.fileExists(atPath: dir.appendingPathComponent(name).path) {
            name = "auto-\(stamp(now))-\(n).json"; n += 1
        }
        guard (try? fm.copyItem(at: file, to: dir.appendingPathComponent(name))) != nil else { return }
        let all = (autos + [name]).sorted()
        for old in all.dropLast(backupsToKeep) {
            try? fm.removeItem(at: dir.appendingPathComponent(old))
        }
    }

    nonisolated static func stamp(_ date: Date) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd_HHmmss"
        return f.string(from: date)
    }

    private func copyToBackups(prefix: String) {
        let fm = FileManager.default
        try? fm.createDirectory(at: backupsDirectory, withIntermediateDirectories: true)
        guard fm.fileExists(atPath: fileURL.path) else { return }
        let dest = backupsDirectory.appendingPathComponent("\(prefix)-\(Self.stamp(Date())).json")
        try? fm.removeItem(at: dest)
        try? fm.copyItem(at: fileURL, to: dest)
    }

    func refreshBackups() {
        let dir = backupsDirectory
        let fm = FileManager.default
        let files = ((try? fm.contentsOfDirectory(atPath: dir.path)) ?? []).filter { $0.hasSuffix(".json") }
        backups = files.compactMap { name -> PlaylistBackup? in
            let url = dir.appendingPathComponent(name)
            let date = (try? fm.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date ?? .distantPast
            var lists: [Playlist] = []
            if let data = try? Data(contentsOf: url), let decoded = try? Self.decode(data) {
                switch decoded {
                case .current(let f): lists = f.playlists
                case .legacy(let l): lists = l
                case .tooNew: return nil
                }
            } else {
                return nil
            }
            return PlaylistBackup(url: url, date: date, playlistCount: lists.count,
                                  trackCount: lists.reduce(0) { $0 + $1.trackPaths.count })
        }
        .sorted { $0.date > $1.date }
    }

    /// Restaure une sauvegarde. Le fichier actuel est d'abord mis de côté (jamais supprimé).
    func restoreBackup(_ backup: PlaylistBackup) throws {
        let data = try Data(contentsOf: backup.url)
        let restored: PlaylistFile
        switch try Self.decode(data) {
        case .current(let f): restored = f
        case .legacy(let l): restored = PlaylistFile(playlists: l, downtify: [:])
        case .tooNew: throw CocoaError(.fileReadCorruptFile)
        }
        copyToBackups(prefix: isReadOnly ? "illisible" : "avant-restauration")
        playlists = restored.playlists
        downtify = restored.downtify
        loadProblem = nil
        didChange()
    }
}
