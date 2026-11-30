import Foundation
import Observation

/// Lecture des .m3u du dossier « Playlists » de Downtify (jamais d'écriture dans ces fichiers).
enum M3UParser {
    /// Trouve le dossier Playlists (insensible à la casse) et lit tous ses .m3u / .m3u8.
    static func scan(root: URL) -> [M3UPlaylist] {
        let fm = FileManager.default
        guard let entries = try? fm.contentsOfDirectory(atPath: root.path),
              let dirName = entries.first(where: { $0.lowercased() == "playlists" }) else { return [] }
        let dir = root.appendingPathComponent(dirName, isDirectory: true)
        guard let files = try? fm.contentsOfDirectory(atPath: dir.path) else { return [] }

        return files
            .filter { !$0.hasPrefix(".") && ["m3u", "m3u8"].contains(($0 as NSString).pathExtension.lowercased()) }
            .sorted { $0.localizedStandardCompare($1) == .orderedAscending }
            .compactMap { file -> M3UPlaylist? in
                let url = dir.appendingPathComponent(file)
                guard let data = try? Data(contentsOf: url) else { return nil }
                let utf8Only = (file as NSString).pathExtension.lowercased() == "m3u8"
                guard let text = decodeText(data, utf8Only: utf8Only) else { return nil }
                let paths = parse(text, m3uDirectory: dir, root: root)
                let base = (file as NSString).deletingPathExtension
                var cover: String?
                for ext in ["jpg", "jpeg", "png", "webp"] {
                    let p = dir.appendingPathComponent("\(base).\(ext)").path
                    if fm.fileExists(atPath: p) { cover = p; break }
                }
                return M3UPlaylist(id: LibraryScanner.normalize(file), name: LibraryScanner.normalize(base),
                                   trackPaths: paths, coverPath: cover)
            }
    }

    /// UTF-8 (avec ou sans BOM), UTF-16 avec BOM, puis Windows-1252 pour les vieux .m3u.
    static func decodeText(_ data: Data, utf8Only: Bool = false) -> String? {
        if data.starts(with: [0xFF, 0xFE]) || data.starts(with: [0xFE, 0xFF]) {
            return String(data: data, encoding: .utf16)
        }
        if var s = String(data: data, encoding: .utf8) {
            if s.hasPrefix("\u{FEFF}") { s.removeFirst() }
            return s
        }
        if utf8Only { return nil }
        return String(data: data, encoding: .windowsCP1252) ?? String(data: data, encoding: .isoLatin1)
    }

    /// Chemins relatifs au dossier musique, dans l'ordre du fichier, **sans doublon**.
    /// Gère : commentaires #…, chemins relatifs (y compris avec « \ » Windows), absolus, URL file://
    /// (encodées en %), fins de ligne CRLF, et racine passant par un lien symbolique.
    static func parse(_ text: String, m3uDirectory: URL, root: URL) -> [String] {
        // La racine peut passer par un lien symbolique (/var → /private/var…) : on accepte les deux formes.
        let rootPrefixes = Set([root.standardizedFileURL.path, root.resolvingSymlinksInPath().standardizedFileURL.path])
            .map { $0.hasSuffix("/") ? $0 : $0 + "/" }
        let fm = FileManager.default
        var seen = Set<String>()
        var paths: [String] = []
        // Base de résolution toujours traitée comme un dossier (sinon « ../ » remonte d'un cran de trop).
        let base = URL(fileURLWithPath: m3uDirectory.path, isDirectory: true)

        for raw in text.components(separatedBy: .newlines) {
            var line = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if line.hasPrefix("\u{FEFF}") { line.removeFirst() }
            guard !line.isEmpty, !line.hasPrefix("#") else { continue }

            var candidates: [URL] = []
            if line.lowercased().hasPrefix("file:") {
                if let u = URL(string: line), u.isFileURL { candidates.append(u) }
                else if let decoded = line.removingPercentEncoding, let u = URL(string: decoded) { candidates.append(u) }
            } else if line.contains("://") {
                continue // flux web : ignoré
            } else {
                let unixLine = line.replacingOccurrences(of: "\\", with: "/")
                let variants = [unixLine] + (unixLine.contains("%") ? [unixLine.removingPercentEncoding].compactMap { $0 } : [])
                for v in variants {
                    candidates.append(v.hasPrefix("/") ? URL(fileURLWithPath: v) : URL(fileURLWithPath: v, relativeTo: base))
                }
            }
            // On garde le premier candidat qui existe ; sinon le premier tout court (fichier pas encore téléchargé).
            guard let chosen = candidates.first(where: { fm.fileExists(atPath: $0.path) }) ?? candidates.first else { continue }
            let forms = [chosen.standardizedFileURL.path, chosen.resolvingSymlinksInPath().standardizedFileURL.path]
            guard let rel = forms.lazy.compactMap({ full in
                rootPrefixes.first { full.hasPrefix($0) }.map { String(full.dropFirst($0.count)) }
            }).first.map(LibraryScanner.normalize) else { continue }
            if seen.insert(rel).inserted { paths.append(rel) }
        }
        return paths
    }
}

/// Importe automatiquement chaque .m3u de Downtify comme une vraie playlist BetterMusique.
/// - une seule fois par .m3u (le lien est mémorisé dans playlists.json) ;
/// - les morceaux ajoutés plus tard au .m3u sont ajoutés à la fin de la playlist ;
/// - ce que l'utilisateur a modifié (titres retirés, ordre, nom) n'est jamais réécrit.
@MainActor @Observable
final class DowntifyImporter {
    enum Event: Equatable {
        case imported(name: String, count: Int)
        case linked(name: String)
        case appended(name: String, count: Int)
    }

    private(set) var m3us: [M3UPlaylist] = []
    /// Pochette fournie par Downtify à côté du .m3u, par playlist liée.
    private(set) var covers: [UUID: String] = [:]

    @ObservationIgnored private var generation = 0
    @ObservationIgnored private var pending: Task<Void, Never>?
    @ObservationIgnored private(set) var hasScanned = false

    /// Relit les .m3u après un court délai ; les lectures concurrentes sont annulées (seule la plus récente compte).
    func scheduleScan(root: URL, delay: Double = 0.4, then: (@MainActor () -> Void)? = nil) {
        generation += 1
        let gen = generation
        pending?.cancel()
        pending = Task { [weak self] in
            if delay > 0 { try? await Task.sleep(for: .seconds(delay)) }
            guard !Task.isCancelled else { return }
            let loaded = await Task.detached(priority: .utility) { M3UParser.scan(root: root) }.value
            guard let self, gen == self.generation, !Task.isCancelled else { return }
            if loaded != self.m3us { self.m3us = loaded }
            self.hasScanned = true
            then?()
        }
    }

    func reset() {
        generation += 1
        pending?.cancel()
        m3us = []
        covers = [:]
        hasScanned = false
    }

    /// Applique les .m3u connus aux playlists. Renvoie ce qui a changé (pour un petit message).
    @discardableResult
    func sync(store: PlaylistStore, present: (String) -> Bool) -> [Event] {
        guard !store.isReadOnly else { return [] }
        var events: [Event] = []
        var newCovers: [UUID: String] = [:]

        for m3u in m3us {
            let available = m3u.trackPaths.filter(present)
            if var link = store.downtify[m3u.id] {
                let known = Set(link.knownPaths)
                let fresh = available.filter { !known.contains($0) }
                if !fresh.isEmpty {
                    if let p = store.playlist(link.playlistID) {
                        let added = store.add(fresh, to: p.id)
                        if !added.isEmpty { events.append(.appended(name: p.name, count: added.count)) }
                    }
                    link.knownPaths += fresh
                    store.setDowntifyLink(m3u.id, link)
                }
                if let cover = m3u.coverPath { newCovers[link.playlistID] = cover }
                continue
            }

            guard !available.isEmpty else { continue } // rien de téléchargé pour l'instant
            let linkedIDs = Set(store.downtify.values.map(\.playlistID))
            if let existing = store.playlists.first(where: {
                $0.name.compare(m3u.name, options: [.caseInsensitive, .diacriticInsensitive]) == .orderedSame
                    && !linkedIDs.contains($0.id)
            }) {
                // Playlist déjà convertie à la main : on la relie, sans rien ajouter ni dupliquer.
                store.setDowntifyLink(m3u.id, DowntifyLink(playlistID: existing.id, knownPaths: available))
                events.append(.linked(name: existing.name))
                if let cover = m3u.coverPath { newCovers[existing.id] = cover }
            } else if let created = store.create(name: m3u.name, paths: available) {
                store.setDowntifyLink(m3u.id, DowntifyLink(playlistID: created.id, knownPaths: available))
                events.append(.imported(name: created.name, count: available.count))
                if let cover = m3u.coverPath { newCovers[created.id] = cover }
            }
        }
        if newCovers != covers { covers = newCovers }
        return events
    }
}
