import AppKit
import Observation

/// Accès au dossier musique : NSOpenPanel + security-scoped bookmark.
@MainActor @Observable
final class FolderAccess {
    private(set) var rootURL: URL?
    @ObservationIgnored private var accessing: URL?
    private let bookmarkKey = "musicFolderBookmark"
    private let pathKey = "musicFolderPath"

    static var defaultFolder: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Documents/Musique", isDirectory: true)
    }

    /// Restaure le dossier mémorisé. L'argument `-musicRoot <chemin>` sert aux tests.
    /// Si le dossier a disparu (renommé, disque débranché), on renvoie quand même son chemin :
    /// l'app affiche alors « Dossier introuvable » au lieu de l'écran de premier lancement.
    func restore() -> URL? {
        // BM_MUSIC_DIR=<dossier> : dossier imposé (démo, tests), jamais mémorisé dans les préférences.
        if let forced = Self.forcedFolder {
            begin(forced)
            rootURL = forced
            return forced
        }
        if let path = UserDefaults.standard.string(forKey: "musicRoot") {
            let url = URL(fileURLWithPath: (path as NSString).expandingTildeInPath, isDirectory: true)
            if FileManager.default.fileExists(atPath: url.path) { use(url); return url }
        }
        let storedPath = UserDefaults.standard.string(forKey: pathKey)
        guard let data = UserDefaults.standard.data(forKey: bookmarkKey) else {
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

    /// Dossier imposé par la variable d'environnement BM_MUSIC_DIR (mode démo / tests).
    static var forcedFolder: URL? {
        guard let path = ProcessInfo.processInfo.environment["BM_MUSIC_DIR"], !path.isEmpty else { return nil }
        return URL(fileURLWithPath: (path as NSString).expandingTildeInPath, isDirectory: true)
    }

    private func saveBookmark(_ url: URL) {
        guard Self.forcedFolder == nil else { return }   // mode démo : rien n'est écrit dans les préférences
        var data = try? url.bookmarkData(options: [.withSecurityScope], includingResourceValuesForKeys: nil, relativeTo: nil)
        if data == nil { data = try? url.bookmarkData(options: [], includingResourceValuesForKeys: nil, relativeTo: nil) }
        if let data { UserDefaults.standard.set(data, forKey: bookmarkKey) }
        UserDefaults.standard.set(url.path, forKey: pathKey)
    }

    private func begin(_ url: URL) {
        if let accessing, accessing != url { accessing.stopAccessingSecurityScopedResource() }
        _ = url.startAccessingSecurityScopedResource()
        accessing = url
    }
}
