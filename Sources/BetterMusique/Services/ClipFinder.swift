import Foundation

/// Clip vidéo à côté d'un morceau : Downtify l'enregistre sous « <nom du fichier audio>-video.mp4 ».
/// On accepte aussi .mov / .m4v, et le nom avec l'extension audio (« titre.mp3-video.mp4 »).
/// Ces fichiers ne sont jamais des morceaux (le scanner ne retient que les extensions audio).
enum ClipFinder {
    static let videoExtensions = ["mp4", "mov", "m4v"]

    static func candidates(for audio: URL) -> [URL] {
        let dir = audio.deletingLastPathComponent()
        let base = audio.deletingPathExtension().lastPathComponent
        let full = audio.lastPathComponent
        var out: [URL] = []
        for ext in videoExtensions {
            out.append(dir.appendingPathComponent("\(base)-video.\(ext)"))
            out.append(dir.appendingPathComponent("\(full)-video.\(ext)"))
            out.append(dir.appendingPathComponent("\(base).\(ext)"))
        }
        return out
    }

    static func clip(for audio: URL) -> URL? {
        let fm = FileManager.default
        return candidates(for: audio).first { fm.fileExists(atPath: $0.path) }
    }
}
