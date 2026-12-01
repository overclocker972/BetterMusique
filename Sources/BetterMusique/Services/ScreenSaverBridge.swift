import AppKit
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// Lien avec l'économiseur d'écran BetterMusique.saver :
/// - écrit l'état « À l'écoute » (titre, position, paroles, couleurs) + la pochette dans
///   ~/Library/Application Support/BetterMusique/ScreenSaver (l'économiseur peut lire ce dossier) ;
/// - installe le module dans ~/Library/Screen Savers.
@MainActor
final class ScreenSaverBridge {
    let directory: URL
    private var lastState: SharedNowPlaying?
    private var lastWrite = Date.distantPast
    private var artworkName: String?
    private var artworkKey: String?

    init(directory: URL = AppPaths.screenSaverDirectory) {
        self.directory = directory
    }

    func publish(track: Track?, isPlaying: Bool, position: Double, duration: Double, mode: ScreenSaverMode,
                 lyrics: [SharedLyricLine], synced: Bool, palette: [RGBColor], artwork: CGImage?, artworkOwner: String?, force: Bool,
                 synchronously: Bool = false) {
        // Pochette : écrite une seule fois par image (gardée quand rien ne joue, pour l'écran calme).
        // Seule une pochette appartenant au morceau en cours est écrite (sinon on garde la précédente
        // jusqu'à ce que la bonne soit chargée) ; quand rien ne joue, la dernière reste affichée.
        let owned = track == nil || artworkOwner == track?.path
        let key = artworkOwner
        if owned, let artwork, let key, artworkKey != key {
            artworkKey = key
            let name = "artwork-\(UUID().uuidString.prefix(8)).jpg"
            if Self.writeJPEG(artwork, to: directory.appendingPathComponent(name)) {
                let old = artworkName
                artworkName = name
                if let old { try? FileManager.default.removeItem(at: directory.appendingPathComponent(old)) }
            }
        }
        let state = SharedNowPlaying(
            isPlaying: isPlaying && track != nil,
            title: track?.title ?? lastState?.title ?? "",
            artist: track?.artist ?? lastState?.artist ?? "",
            album: track?.album ?? lastState?.album ?? "",
            duration: duration, position: position, updatedAt: Date(), mode: mode,
            lyrics: track == nil ? [] : lyrics, lyricsSynced: synced, palette: palette,
            // Jamais la pochette d'un autre morceau (morceau sans pochette, ou pas encore chargée).
            artworkFile: owned ? artworkName : nil)
        if !force, let last = lastState {
            // Seuls les vrais changements (morceau, lecture/pause, saut) sont écrits ;
            // l'économiseur extrapole la position entre deux écritures.
            var a = last, b = state
            a.updatedAt = b.updatedAt; a.position = 0; b.position = 0
            let drift = abs(last.livePosition(at: state.updatedAt) - state.position)
            if a == b && drift < 1.5 && Date().timeIntervalSince(lastWrite) < 30 { return }
        }
        lastState = state
        lastWrite = Date()
        let url = directory.appendingPathComponent(SharedPaths.stateFile)
        let seq = JSONWriter.nextSequence()
        guard let data = try? JSONWriter.encoder(pretty: false).encode(state) else { return }
        if synchronously { JSONWriter.shared.writeBlocking(data, to: url, sequence: seq); return }
        Task.detached(priority: .utility) { await JSONWriter.shared.write(data, to: url, sequence: seq) }
    }

    func clear() {
        guard lastState != nil else { return }
        lastState = nil
        try? FileManager.default.removeItem(at: directory.appendingPathComponent(SharedPaths.stateFile))
    }

    nonisolated static func writeJPEG(_ image: CGImage, to url: URL) -> Bool {
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard let dest = CGImageDestinationCreateWithURL(url as CFURL, UTType.jpeg.identifier as CFString, 1, nil) else { return false }
        CGImageDestinationAddImage(dest, image, [kCGImageDestinationLossyCompressionQuality: 0.9] as CFDictionary)
        return CGImageDestinationFinalize(dest)
    }

    // MARK: - Installation

    static let saverName = "BetterMusique.saver"

    /// Module fourni dans l'app (Contents/Resources/BetterMusique.saver).
    static var bundledSaver: URL? {
        guard let url = Bundle.main.resourceURL?.appendingPathComponent(saverName),
              FileManager.default.fileExists(atPath: url.path) else { return nil }
        return url
    }

    static var installedSaver: URL {
        SharedPaths.realHome.appendingPathComponent("Library/Screen Savers", isDirectory: true).appendingPathComponent(saverName)
    }

    static var installedVersion: String? {
        guard let b = Bundle(url: installedSaver) else { return nil }
        return b.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String
    }

    static var bundledVersion: String? {
        guard let url = bundledSaver, let b = Bundle(url: url) else { return nil }
        return b.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String
    }

    /// Copie le module dans ~/Library/Screen Savers (remplace une ancienne version). Renvoie une erreur lisible.
    static func install() -> String? {
        guard let src = bundledSaver else {
            return "Le module d'économiseur est introuvable dans l'app (version de développement ?)."
        }
        let fm = FileManager.default
        let dest = installedSaver
        do {
            try fm.createDirectory(at: dest.deletingLastPathComponent(), withIntermediateDirectories: true)
            if fm.fileExists(atPath: dest.path) { try fm.removeItem(at: dest) }
            try fm.copyItem(at: src, to: dest)
        } catch {
            return "Installation impossible : \(error.localizedDescription)"
        }
        // macOS garde l'ancienne version en mémoire : on relance son hôte d'économiseurs.
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/killall")
        p.arguments = ["legacyScreenSaver"]
        p.standardError = FileHandle.nullDevice
        p.standardOutput = FileHandle.nullDevice
        try? p.run()
        return nil
    }

    static func openScreenSaverSettings() {
        for s in ["x-apple.systempreferences:com.apple.ScreenSaver-Settings.extension",
                  "x-apple.systempreferences:com.apple.preference.desktopscreeneffect"] {
            if let url = URL(string: s), NSWorkspace.shared.open(url) { return }
        }
    }

    static func openLockScreenSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.Lock-Screen-Settings.extension") {
            NSWorkspace.shared.open(url)
        }
    }
}
