import AppKit
import Foundation
import Observation
import ServiceManagement

/// Fond du lecteur plein écran.
enum PlayerBackdrop: String, Codable, CaseIterable, Identifiable, Sendable {
    case gradient, turntable, clip, artwork
    var id: String { rawValue }
    var label: String {
        switch self {
        case .gradient: "Dégradé animé"
        case .turntable: "Tourne-disque"
        case .clip: "Clip vidéo"
        case .artwork: "Pochette animée"
        }
    }
    var symbol: String {
        switch self {
        case .gradient: "drop.halffull"
        case .turntable: "record.circle"
        case .clip: "film"
        case .artwork: "photo"
        }
    }
}

enum AppearanceMode: String, Codable, CaseIterable, Identifiable, Sendable {
    case system, light, dark
    var id: String { rawValue }
    var label: String {
        switch self {
        case .system: "Automatique"
        case .light: "Clair"
        case .dark: "Sombre"
        }
    }
}

/// Préréglage d'égaliseur : 10 bandes (32 Hz → 16 kHz) + préampli, en dB.
struct EQPreset: Codable, Hashable, Identifiable, Sendable {
    var id: String
    var name: String
    var bands: [Double]
    var preamp: Double
    var isBuiltIn = false

    static let frequencyLabels = ["32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"]

    private static func p(_ id: String, _ name: String, _ b: [Double], _ pre: Double = 0) -> EQPreset {
        EQPreset(id: id, name: name, bands: b, preamp: pre, isBuiltIn: true)
    }

    static let builtIn: [EQPreset] = [
        p("neutral", "Neutre", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        p("bass-boost", "Bass Boost", [6, 5.5, 4.5, 3, 1, 0, 0, 0, 0, 0], -3),
        p("bass-cut", "Basses réduites", [-6, -5, -4, -2.5, -1, 0, 0, 0, 0, 0]),
        p("treble-boost", "Aigus boostés", [0, 0, 0, 0, 0, 1, 2.5, 4, 5, 5.5], -2.5),
        p("vocal", "Voix", [-3, -2.5, -1, 1, 3, 4, 4, 3, 1, 0], -2),
        p("rock", "Rock", [4.5, 3.5, 2, 0, -1, -1, 1, 3, 4, 4.5], -2.5),
        p("pop", "Pop", [-1, 0, 1.5, 3, 4, 3, 1.5, 0, -0.5, -1], -1.5),
        p("hiphop", "Hip-Hop / Rap", [5, 4.5, 3, 1.5, -0.5, -1, 0.5, 1, 2, 2.5], -3),
        p("electro", "Électro", [4.5, 4, 1.5, 0, -1.5, 1, 0.5, 1.5, 4, 4.5], -3),
        p("hardtek", "Hardtek / Techno", [6.5, 5.5, 3, 0, -2, -1, 1, 3, 4, 3], -4),
        p("jazz", "Jazz", [3, 2, 1, 2, -1.5, -1.5, 0, 1.5, 2.5, 3], -1.5),
        p("classical", "Classique", [3, 2.5, 1.5, 1, 0, 0, 0, 1.5, 2.5, 3], -1.5),
        p("acoustic", "Acoustique", [3, 2.5, 2, 1, 1, 1, 2, 2.5, 2, 1.5], -1.5),
        p("party", "Soirée", [5, 4, 2, 0, 0, 0, 0, 1.5, 3, 4], -3),
        p("night", "Nuit (volume bas)", [5, 4, 2, 0, -1, -1, 0, 1, 3, 4], -7),
        p("headphones", "Casque", [2, 1.5, 0.5, 0, -0.5, -1, 0, 1, 1.5, 1], -1)
    ]
}

/// Tous les réglages de l'app. Valeurs par défaut = comportement de la 1.0.
struct SettingsData: Codable, Equatable, Sendable {
    // Général
    var restoreQueueOnLaunch = true
    var keepPlayingWhenWindowClosed = true
    // Apparence
    var appearance: AppearanceMode = .system
    /// 0 = très transparent, 1 = opaque. 0,5 = verre « normal » de macOS.
    var glassIntensity = 0.5
    // Audio
    var eqEnabled = false
    var eqBands: [Double] = Array(repeating: 0, count: 10)
    var eqPreamp = 0.0
    var eqPresetID: String? = "neutral"
    var customPresets: [EQPreset] = []
    var crossfadeSeconds = 0.0
    var crossfadeSkipsSameAlbum = true
    var normalizeVolume = false
    // Lecteur
    var playerBackdrop: PlayerBackdrop = .gradient
    var clipFallback: PlayerBackdrop = .gradient
    var showLyrics = true
    var lyricsScale = 1.0
    var artworkBlur = true
    var clipDim = 0.35
    // Bibliothèque
    var importDowntifyPlaylists = true
    // Recherche en ligne (YouTube / SoundCloud → dossier musique)
    var onlineSearchEnabled = true
    var onlineUseAI = true
    var onlineAutoDownload = false
    var onlineFormat: DownloadFormat = .m4a
    var onlineLyrics = true
    // Écran verrouillé / économiseur
    var screenSaverMode: ScreenSaverMode = .turntable
    var shareWithScreenSaver = true

    init() {}

    init(from decoder: Decoder) throws {
        // Chaque clé est facultative : un ancien fichier (ou une clé inconnue) ne fait jamais tout perdre.
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = SettingsData()
        func v<T: Decodable>(_ k: CodingKeys, _ fallback: T) -> T { (try? c.decodeIfPresent(T.self, forKey: k)) ?? fallback }
        restoreQueueOnLaunch = v(.restoreQueueOnLaunch, d.restoreQueueOnLaunch)
        keepPlayingWhenWindowClosed = v(.keepPlayingWhenWindowClosed, d.keepPlayingWhenWindowClosed)
        appearance = v(.appearance, d.appearance)
        glassIntensity = min(1, max(0, v(.glassIntensity, d.glassIntensity)))
        eqEnabled = v(.eqEnabled, d.eqEnabled)
        let bands = v(.eqBands, d.eqBands)
        eqBands = bands.count == 10 ? bands.map { min(12, max(-12, $0)) } : d.eqBands
        eqPreamp = min(12, max(-12, v(.eqPreamp, d.eqPreamp)))
        eqPresetID = v(.eqPresetID, d.eqPresetID)
        customPresets = v(.customPresets, d.customPresets).filter { $0.bands.count == 10 }
        crossfadeSeconds = min(12, max(0, v(.crossfadeSeconds, d.crossfadeSeconds)))
        crossfadeSkipsSameAlbum = v(.crossfadeSkipsSameAlbum, d.crossfadeSkipsSameAlbum)
        normalizeVolume = v(.normalizeVolume, d.normalizeVolume)
        playerBackdrop = v(.playerBackdrop, d.playerBackdrop)
        let fb = v(.clipFallback, d.clipFallback)
        clipFallback = fb == .clip ? .gradient : fb
        showLyrics = v(.showLyrics, d.showLyrics)
        lyricsScale = min(1.4, max(0.7, v(.lyricsScale, d.lyricsScale)))
        artworkBlur = v(.artworkBlur, d.artworkBlur)
        clipDim = min(0.8, max(0, v(.clipDim, d.clipDim)))
        importDowntifyPlaylists = v(.importDowntifyPlaylists, d.importDowntifyPlaylists)
        onlineSearchEnabled = v(.onlineSearchEnabled, d.onlineSearchEnabled)
        onlineUseAI = v(.onlineUseAI, d.onlineUseAI)
        onlineAutoDownload = v(.onlineAutoDownload, d.onlineAutoDownload)
        onlineFormat = v(.onlineFormat, d.onlineFormat)
        onlineLyrics = v(.onlineLyrics, d.onlineLyrics)
        screenSaverMode = v(.screenSaverMode, d.screenSaverMode)
        shareWithScreenSaver = v(.shareWithScreenSaver, d.shareWithScreenSaver)
    }

    var allPresets: [EQPreset] { EQPreset.builtIn + customPresets }
}

/// Réglages observables, sauvegardés dans settings.json (Application Support/BetterMusique)
/// et appliqués immédiatement.
@MainActor @Observable
final class AppSettings {
    var data: SettingsData {
        didSet {
            guard data != oldValue else { return }
            scheduleSave()
            onChange?(oldValue, data)
        }
    }

    @ObservationIgnored var onChange: (@MainActor (SettingsData, SettingsData) -> Void)?
    @ObservationIgnored let fileURL: URL
    @ObservationIgnored private var saveTask: Task<Void, Never>?

    init(fileURL: URL = AppPaths.settings) {
        self.fileURL = fileURL
        if let raw = try? Data(contentsOf: fileURL), let decoded = try? JSONWriter.decoder().decode(SettingsData.self, from: raw) {
            data = decoded
        } else {
            data = SettingsData()
        }
    }

    private func scheduleSave() {
        saveTask?.cancel()
        saveTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(300))
            guard !Task.isCancelled else { return }
            self?.saveNow()
        }
    }

    func saveNow() {
        let seq = JSONWriter.nextSequence()
        guard let raw = try? JSONWriter.encoder().encode(data) else { return }
        let url = fileURL
        Task.detached(priority: .utility) { await JSONWriter.shared.write(raw, to: url, sequence: seq) }
    }

    /// Fermeture de l'app : écriture immédiate (un réglage changé juste avant de quitter n'est pas perdu).
    func saveBlocking() {
        saveTask?.cancel()
        let seq = JSONWriter.nextSequence()
        guard let raw = try? JSONWriter.encoder().encode(data) else { return }
        JSONWriter.shared.writeBlocking(raw, to: fileURL, sequence: seq)
    }

    func flush() async {
        saveTask?.cancel()
        let seq = JSONWriter.nextSequence()
        guard let raw = try? JSONWriter.encoder().encode(data) else { return }
        await JSONWriter.shared.write(raw, to: fileURL, sequence: seq)
    }

    /// « Réinitialiser » : tout revient aux valeurs par défaut, sauf les préréglages d'égaliseur créés.
    func resetToDefaults() {
        var fresh = SettingsData()
        fresh.customPresets = data.customPresets
        data = fresh
    }

    // MARK: Égaliseur

    func applyPreset(_ preset: EQPreset) {
        var d = data
        d.eqBands = preset.bands
        d.eqPreamp = preset.preamp
        d.eqPresetID = preset.id
        d.eqEnabled = true
        data = d
    }

    /// Une bande ou le préampli a été modifié à la main : plus aucun préréglage n'est « actif ».
    func setBand(_ i: Int, _ value: Double) {
        guard data.eqBands.indices.contains(i) else { return }
        data.eqBands[i] = (min(12, max(-12, value)) * 2).rounded() / 2
        data.eqPresetID = matchingPresetID()
    }

    func setPreamp(_ value: Double) {
        data.eqPreamp = (min(12, max(-12, value)) * 2).rounded() / 2
        data.eqPresetID = matchingPresetID()
    }

    private func matchingPresetID() -> String? {
        data.allPresets.first { $0.bands == data.eqBands && $0.preamp == data.eqPreamp }?.id
    }

    @discardableResult
    func saveCustomPreset(named name: String) -> EQPreset? {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        var d = data
        if let i = d.customPresets.firstIndex(where: { $0.name.compare(trimmed, options: .caseInsensitive) == .orderedSame }) {
            d.customPresets[i].bands = d.eqBands
            d.customPresets[i].preamp = d.eqPreamp
            d.eqPresetID = d.customPresets[i].id
            data = d
            return d.customPresets[i]
        }
        let preset = EQPreset(id: "custom-" + UUID().uuidString, name: trimmed, bands: d.eqBands, preamp: d.eqPreamp)
        d.customPresets.append(preset)
        d.eqPresetID = preset.id
        data = d
        return preset
    }

    func deleteCustomPreset(_ id: String) {
        var d = data
        d.customPresets.removeAll { $0.id == id }
        if d.eqPresetID == id { d.eqPresetID = nil }
        data = d
    }

    func renameCustomPreset(_ id: String, to name: String) {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, let i = data.customPresets.firstIndex(where: { $0.id == id }) else { return }
        data.customPresets[i].name = trimmed
    }
}

/// Lancement à l'ouverture de session (SMAppService). L'état vient du système, pas d'un fichier.
@MainActor
enum LaunchAtLogin {
    static var isEnabled: Bool { SMAppService.mainApp.status == .enabled }
    static var needsApproval: Bool { SMAppService.mainApp.status == .requiresApproval }

    /// Renvoie un message d'erreur lisible si macOS refuse.
    static func set(_ on: Bool) -> String? {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            return nil
        } catch {
            return on
                ? "macOS n'a pas pu ajouter BetterMusique aux éléments d'ouverture (\(error.localizedDescription)). L'app doit être dans le dossier Applications."
                : "Impossible de retirer BetterMusique des éléments d'ouverture (\(error.localizedDescription))."
        }
    }
}
