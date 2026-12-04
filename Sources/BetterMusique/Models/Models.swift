import Foundation

/// Un morceau de la bibliothèque. Identifié par son chemin relatif au dossier musique.
struct Track: Identifiable, Hashable, Codable, Sendable {
    let path: String
    var title: String
    var artist: String
    var album: String
    var albumArtist: String
    var year: Int?
    var trackNumber: Int?
    var discNumber: Int?
    var genre: String?
    var duration: Double
    var hasEmbeddedArtwork: Bool
    var fileSize: Int64
    var modified: Date
    var dateAdded: Date

    var id: String { path }
    var albumKey: String { Track.albumKey(album: album, artist: albumArtist) }
    var directory: String { (path as NSString).deletingLastPathComponent }

    static func albumKey(album: String, artist: String) -> String {
        album.lowercased() + "\u{1F}" + artist.lowercased()
    }

    func url(in root: URL) -> URL { root.appendingPathComponent(path, isDirectory: false) }
}

struct Album: Identifiable, Equatable, Sendable {
    let id: String
    let title: String
    let artist: String
    let year: Int?
    let tracks: [Track]
    let dateAdded: Date

    var cover: Track { tracks[0] }
    var duration: Double { tracks.reduce(0) { $0 + $1.duration } }
}

struct Artist: Identifiable, Equatable, Sendable {
    let id: String
    let name: String
    let albums: [Album]
    let tracks: [Track]
}

/// Ce qu'on retient d'un morceau dans une playlist, pour pouvoir l'afficher (et le relier)
/// même si le fichier a disparu du dossier.
struct TrackSnapshot: Codable, Hashable, Sendable {
    var title: String
    var artist: String
    var album: String
    var duration: Double

    init(title: String, artist: String, album: String, duration: Double) {
        self.title = title
        self.artist = artist
        self.album = album
        self.duration = duration
    }

    init(_ t: Track) { self.init(title: t.title, artist: t.artist, album: t.album, duration: t.duration) }
}

/// Playlist BetterMusique (sauvegardée en JSON).
struct Playlist: Identifiable, Codable, Hashable, Sendable {
    let id: UUID
    var name: String
    var trackPaths: [String]
    var created: Date
    var modified: Date
    /// chemin → infos du morceau (titre, artiste, durée) au moment où il était présent
    var snapshots: [String: TrackSnapshot]

    init(name: String, trackPaths: [String] = []) {
        id = UUID()
        self.name = name
        self.trackPaths = trackPaths
        created = Date()
        modified = Date()
        snapshots = [:]
    }

    private enum CodingKeys: String, CodingKey { case id, name, trackPaths, created, modified, snapshots }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(UUID.self, forKey: .id)
        name = try c.decode(String.self, forKey: .name)
        trackPaths = try c.decode([String].self, forKey: .trackPaths)
        created = try c.decodeIfPresent(Date.self, forKey: .created) ?? Date()
        modified = try c.decodeIfPresent(Date.self, forKey: .modified) ?? Date()
        snapshots = try c.decodeIfPresent([String: TrackSnapshot].self, forKey: .snapshots) ?? [:]
    }
}

/// Lien entre un fichier .m3u de Downtify et une playlist BetterMusique.
struct DowntifyLink: Codable, Hashable, Sendable {
    var playlistID: UUID
    /// Chemins déjà repris du .m3u : ils ne sont jamais ré-ajoutés (même si on les a retirés).
    var knownPaths: [String]
}

/// Contenu de playlists.json (schéma versionné).
struct PlaylistFile: Codable, Sendable {
    static let currentVersion = 2
    var schemaVersion: Int
    var playlists: [Playlist]
    var downtify: [String: DowntifyLink]

    init(playlists: [Playlist], downtify: [String: DowntifyLink]) {
        schemaVersion = Self.currentVersion
        self.playlists = playlists
        self.downtify = downtify
    }

    private enum CodingKeys: String, CodingKey { case schemaVersion, playlists, downtify }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        schemaVersion = try c.decode(Int.self, forKey: .schemaVersion)
        playlists = try c.decode([Playlist].self, forKey: .playlists)
        downtify = try c.decodeIfPresent([String: DowntifyLink].self, forKey: .downtify) ?? [:]
    }
}

/// Playlist .m3u lue dans le dossier Playlists de Downtify.
struct M3UPlaylist: Identifiable, Hashable, Sendable {
    let id: String          // nom du fichier (ex. « Road Trip.m3u »)
    let name: String
    let trackPaths: [String]
    let coverPath: String?  // chemin absolu d'une image à côté du .m3u
}

struct LyricLine: Identifiable, Hashable, Sendable {
    let id: Int
    let time: Double?
    let text: String
}

struct Lyrics: Equatable, Sendable {
    enum Source: Sendable { case lrcFile, embedded, none }
    var lines: [LyricLine]
    var isSynced: Bool
    var source: Source

    static let empty = Lyrics(lines: [], isSynced: false, source: .none)
}

enum Route: Hashable, Sendable {
    case home
    case general
    case library
    /// Recherche en ligne (YouTube / SoundCloud) et téléchargements.
    case online
    case playlist(UUID)
}

/// Élément « Écouté récemment » de l'Accueil.
enum RecentItem: Codable, Hashable, Sendable {
    case playlist(UUID)
    case album(String)
}

enum NavItem: Hashable, Sendable {
    case album(String)
    case artist(String)
}

enum LibraryTab: String, CaseIterable, Identifiable, Sendable {
    case songs = "Morceaux"
    case albums = "Albums"
    case artists = "Artistes"
    var id: String { rawValue }
}

enum Format {
    static func time(_ seconds: Double) -> String {
        guard seconds.isFinite, seconds >= 0 else { return "0:00" }
        let s = Int(seconds.rounded(.down))
        if s >= 3600 { return String(format: "%d:%02d:%02d", s / 3600, (s % 3600) / 60, s % 60) }
        return String(format: "%d:%02d", s / 60, s % 60)
    }

    static func totalDuration(_ seconds: Double) -> String {
        let minutes = Int((seconds / 60).rounded())
        if minutes >= 60 { return "\(minutes / 60) h \(minutes % 60) min" }
        return "\(minutes) min"
    }

    static func count(_ n: Int, _ singular: String, _ plural: String? = nil) -> String {
        "\(n) " + (n > 1 ? (plural ?? singular + "s") : singular)
    }
}

enum AppPaths {
    static let supportDirectory: URL = {
        let base: URL
        if let override = ProcessInfo.processInfo.environment["BM_SUPPORT_DIR"], !override.isEmpty {
            base = URL(fileURLWithPath: override, isDirectory: true)
        } else if ProcessInfo.processInfo.processName != "BetterMusique" {
            // Sécurité : un processus de test n'écrit jamais dans les vraies données.
            base = FileManager.default.temporaryDirectory
                .appendingPathComponent("BetterMusique-tests-\(ProcessInfo.processInfo.processIdentifier)", isDirectory: true)
        } else {
            base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
                .appendingPathComponent("BetterMusique", isDirectory: true)
        }
        try? FileManager.default.createDirectory(at: base, withIntermediateDirectories: true)
        return base
    }()

    static var libraryCache: URL { supportDirectory.appendingPathComponent("library-cache.json") }
    static var playlists: URL { supportDirectory.appendingPathComponent("playlists.json") }
    static var playbackState: URL { supportDirectory.appendingPathComponent("playback.json") }
    static var recents: URL { supportDirectory.appendingPathComponent("recents.json") }
    static var settings: URL { supportDirectory.appendingPathComponent("settings.json") }
    static var loudnessCache: URL { supportDirectory.appendingPathComponent("loudness-cache.json") }
    /// Partagé avec l'économiseur d'écran (état « À l'écoute » + pochette).
    static var screenSaverDirectory: URL { supportDirectory.appendingPathComponent("ScreenSaver", isDirectory: true) }
    static var backupsDirectory: URL { supportDirectory.appendingPathComponent("Sauvegardes", isDirectory: true) }
}
