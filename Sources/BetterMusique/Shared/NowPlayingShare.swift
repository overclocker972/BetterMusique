import Foundation
import SwiftUI

// Fichier partagé entre l'app et l'économiseur d'écran BetterMusique.saver
// (compilé dans les deux : ne dépend de rien d'autre).

struct RGBColor: Sendable, Hashable, Codable {
    var r: Double, g: Double, b: Double
    var color: Color { Color(red: r, green: g, blue: b) }
}

/// Ce que l'économiseur affiche.
enum ScreenSaverMode: String, Codable, CaseIterable, Identifiable, Sendable {
    case turntable, lyrics, animation
    var id: String { rawValue }
    var label: String {
        switch self {
        case .turntable: "Tourne-disque"
        case .lyrics: "Paroles synchronisées"
        case .animation: "Animation"
        }
    }
}

struct SharedLyricLine: Codable, Hashable, Sendable {
    var time: Double?
    var text: String
}

/// État « À l'écoute » écrit par l'app (≈ 1 fois par seconde au plus) et lu par l'économiseur.
struct SharedNowPlaying: Codable, Equatable, Sendable {
    static let version = 1
    var version = SharedNowPlaying.version
    var isPlaying: Bool
    var title: String
    var artist: String
    var album: String
    var duration: Double
    /// Position au moment `updatedAt` ; l'économiseur extrapole si `isPlaying`.
    var position: Double
    var updatedAt: Date
    var mode: ScreenSaverMode
    var lyrics: [SharedLyricLine]
    var lyricsSynced: Bool
    var palette: [RGBColor]
    /// Nom du fichier de pochette (dans le même dossier), nil = pas de pochette.
    var artworkFile: String?

    func livePosition(at date: Date = Date()) -> Double {
        guard isPlaying else { return position }
        return min(duration > 0 ? duration : .infinity, position + max(0, date.timeIntervalSince(updatedAt)))
    }

    /// « En lecture » mais le morceau aurait dû finir depuis longtemps (app fermée brutalement…).
    func isStale(at date: Date = Date()) -> Bool {
        guard isPlaying else { return false }
        let elapsed = date.timeIntervalSince(updatedAt)
        if duration > 0 { return position + elapsed > duration + 15 }
        return elapsed > 15 * 60
    }

    static func activeLine(_ lines: [SharedLyricLine], at time: Double) -> Int? {
        var lo = 0, hi = lines.count - 1, result: Int?
        while lo <= hi {
            let mid = (lo + hi) / 2
            if let t = lines[mid].time, t <= time { result = mid; lo = mid + 1 } else { hi = mid - 1 }
        }
        return result
    }
}

enum SharedPaths {
    static let stateFile = "now-playing.json"

    /// Vrai dossier personnel (dans le bac à sable de l'économiseur, NSHomeDirectory() pointe ailleurs).
    static var realHome: URL {
        if let pw = getpwuid(getuid()), let dir = pw.pointee.pw_dir {
            return URL(fileURLWithPath: String(cString: dir), isDirectory: true)
        }
        return URL(fileURLWithPath: NSHomeDirectory(), isDirectory: true)
    }

    /// Dossier lu par l'économiseur : ~/Library/Application Support/BetterMusique/ScreenSaver
    static var saverDirectoryForSaver: URL {
        if let o = ProcessInfo.processInfo.environment["BM_SAVER_DIR"], !o.isEmpty { return URL(fileURLWithPath: o, isDirectory: true) }
        return realHome.appendingPathComponent("Library/Application Support/BetterMusique/ScreenSaver", isDirectory: true)
    }
}
