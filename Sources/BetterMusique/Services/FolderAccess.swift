import AppKit
import Observation

/// Accès au dossier musique : NSOpenPanel + security-scoped bookmark.
@MainActor @Observable
final class FolderAccess {
    private(set) var rootURL: URL?
    @ObservationIgnored private var accessing: URL?
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let environment: [String: String]
    private let bookmarkKey = "musicFolderBookmark"
    private let pathKey = "musicFolderPath"

    init(defaults: UserDefaults = .standard, environment: [String: String] = ProcessInfo.processInfo.environment) {
        self.defaults = defaults
        self.environment = environment
    }

    /// Dossier imposé pour cette session (tests, démo) : jamais enregistré dans les préférences.
    private var overridePath: String? {
        if let env = environment["BM_MUSIC_DIR"], !env.isEmpty { return env }
        return defaults.volatileDomain(forName: UserDefaults.argumentDomain)["musicRoot"] as? String
    }

    /// Vrai si le dossier vient d'un argument de test (`-musicRoot`, BM_MUSIC_DIR).
    var isTemporaryOverride: Bool { overridePath != nil }

    static var defaultFolder: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Documents/Musique", isDirectory: true)
    }

    /// Restaure le dossier mémorisé. `-musicRoot <chemin>` ou BM_MUSIC_DIR servent aux tests/démos.
    /// Si le dossier a disparu (renommé, disque débranché), on renvoie quand même son chemin :
    /// l'app affiche alors « Dossier introuvable » au lieu de l'écran de premier lancement.
    func restore() -> URL? {
        if let path = overridePath {
            let url = URL(fileURLWithPath: (path as NSString).expandingTildeInPath, isDirectory: true)
            // Bug corrigé (1.1) : ce dossier de test remplaçait le dossier musique enregistré.
            if FileManager.default.fileExists(atPath: url.path) { begin(url); rootURL = url; return url }
        }
        let storedPath = defaults.string(forKey: pathKey)
        guard let data = defaults.data(forKey: bookmarkKey) else {
            guard let storedPath else { return nil }
            let url = URL(fileURLWithPath: storedPath, isDirectory: true)
            rootURL = url
            return url
        }
        var stale = false
        var resolved = try? URL(resolvingBookmarkData: data, options: [.withSecurityScope], relativeTo: nil, bookmarkDataIsStale: &stale)
        if resolved == nil {
            resolved = try? URL(resolvingBookmarkData: data, options: [], relativeTo: nil, bookmarkDataIsStale: &stale)
        }
        if let url = resolved, FileManager.default.fileExists(atPath: url.path) {
            begin(url)
            if stale || storedPath != url.path { saveBookmark(url) }
            rootURL = url
            return url
        }
        // Signet impossible à résoudre (dossier absent) : on garde le dernier chemin connu.
        let fallback = resolved ?? storedPath.map { URL(fileURLWithPath: $0, isDirectory: true) }
        if let fallback { rootURL = fallback }
        return fallback
    }

    func choose() -> URL? {
        let panel = NSOpenPanel()
        panel.title = "Choisir le dossier musique"
        panel.message = "Sélectionnez le dossier qui contient votre musique (par exemple Documents ▸ Musique)."
        panel.prompt = "Choisir ce dossier"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.canCreateDirectories = false
        let preferred = rootURL ?? Self.defaultFolder
        panel.directoryURL = FileManager.default.fileExists(atPath: preferred.path)
            ? preferred
            : FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Documents")
        guard panel.runModal() == .OK, let url = panel.url else { return nil }
        use(url)
        return url
    }

    func use(_ url: URL) {
        begin(url)
        saveBookmark(url)
        rootURL = url
    }

    private func saveBookmark(_ url: URL) {
        var data = try? url.bookmarkData(options: [.withSecurityScope], includingResourceValuesForKeys: nil, relativeTo: nil)
        if data == nil { data = try? url.bookmarkData(options: [], includingResourceValuesForKeys: nil, relativeTo: nil) }
        if let data { defaults.set(data, forKey: bookmarkKey) }
        defaults.set(url.path, forKey: pathKey)
    }

    private func begin(_ url: URL) {
        if let accessing, accessing != url { accessing.stopAccessingSecurityScopedResource() }
        _ = url.startAccessingSecurityScopedResource()
        accessing = url
    }
}
