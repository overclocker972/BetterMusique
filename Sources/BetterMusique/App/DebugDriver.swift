import AppKit
import SwiftUI

/// Pilote de test de l'interface, activé uniquement par la variable d'environnement
/// BM_DEBUG_SNAPSHOTS=<dossier>. Joue un scénario et photographie la fenêtre.
@MainActor
enum DebugDriver {
    static func startIfRequested(_ model: AppModel) {
        guard let dir = ProcessInfo.processInfo.environment["BM_DEBUG_SNAPSHOTS"] else { return }
        // Le scénario crée/supprime des playlists : uniquement avec des données isolées.
        guard !(ProcessInfo.processInfo.environment["BM_SUPPORT_DIR"] ?? "").isEmpty else {
            print("[driver] refusé : BM_SUPPORT_DIR doit pointer vers un dossier de test")
            return
        }
        let out = URL(fileURLWithPath: dir, isDirectory: true)
        try? FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
        let scheme = ProcessInfo.processInfo.environment["BM_DEBUG_APPEARANCE"]
        if scheme == "light" { NSApp.appearance = NSAppearance(named: .aqua) }
        if scheme == "dark" { NSApp.appearance = NSAppearance(named: .darkAqua) }
        Task { @MainActor in await run(model, out: out) }
    }

    private static func log(_ s: String) { print("[driver] \(s)"); fflush(stdout) }

    private typealias WindowImageFn = @convention(c) (CGRect, UInt32, UInt32, UInt32) -> Unmanaged<CGImage>?

    /// Capture réelle (composée, avec le verre) de la fenêtre de l'app, si le système le permet.
    private static func composited(_ window: NSWindow) -> CGImage? {
        guard let handle = dlopen("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", RTLD_NOW),
              let sym = dlsym(handle, "CGWindowListCreateImage") else { return nil }
        let fn = unsafeBitCast(sym, to: WindowImageFn.self)
        // kCGWindowListOptionIncludingWindow = 8, kCGWindowImageBoundsIgnoreFraming = 1
        return fn(.null, 8, UInt32(window.windowNumber), 1)?.takeRetainedValue()
    }

    private static func snap(_ name: String, _ out: URL) {
        guard let window = NSApp.windows.first(where: { $0.isVisible && $0.contentView != nil && !$0.isSheet && $0.frame.width > 600 }),
              let view = window.contentView?.superview ?? window.contentView else { log("pas de fenêtre"); return }
        if let img = composited(window), img.width > 100 {
            let rep = NSBitmapImageRep(cgImage: img)
            if let data = rep.representation(using: .png, properties: [:]) {
                try? data.write(to: out.appendingPathComponent("\(name).png"))
                log("capture \(name) (réelle)")
                return
            }
        }
        guard let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: rep)
        if let data = rep.representation(using: .png, properties: [:]) {
            try? data.write(to: out.appendingPathComponent("\(name).png"))
            log("capture \(name)")
        }
    }

    private static func render(_ view: some View, _ name: String, _ out: URL) {
        let renderer = ImageRenderer(content: view.background(Color(white: 0.12)).environment(\.colorScheme, .dark))
        renderer.scale = 2
        if let img = renderer.nsImage, let tiff = img.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
           let png = rep.representation(using: .png, properties: [:]) {
            try? png.write(to: out.appendingPathComponent("\(name).png"))
            log("rendu \(name)")
        }
    }

    private static func wait(_ s: Double) async { try? await Task.sleep(for: .seconds(s)) }

    private static func run(_ model: AppModel, out: URL) async {
        for _ in 0..<60 where !model.library.hasLoaded { await wait(0.25) }
        await wait(2)
        log("au démarrage : \(model.playlists.playlists.count) playlists [\(model.playlists.playlists.map(\.name).joined(separator: ", "))], morceau restauré : \(model.player.current?.title ?? "aucun") à \(Int(model.player.currentTime)) s, file de \(model.player.queue.count)")
        if ProcessInfo.processInfo.environment["BM_DEBUG_STARTUP_ONLY"] != nil { NSApp.terminate(nil); return }
        if ProcessInfo.processInfo.environment["BM_DEBUG_SHOWCASE"] != nil {
            // Captures « vitrine » pour le README, sans modifier les playlists.
            if let w = NSApp.windows.first(where: { $0.frame.width > 600 }) {
                w.setFrame(NSRect(x: 80, y: 80, width: 1280, height: 820), display: true)
            }
            await wait(4)   // laisse disparaître les bandeaux d'information
            snap("home", out)
            model.route = .general
            await wait(1.5)
            snap("general", out)
            if let biggest = model.playlists.playlists.max(by: { $0.trackPaths.count < $1.trackPaths.count }) {
                model.route = .playlist(biggest.id)
                await wait(1.5)
                snap("playlist", out)
            }
            if let root = model.library.root, let withLRC = model.library.allTracks.first(where: {
                FileManager.default.fileExists(atPath: $0.url(in: root).deletingPathExtension().appendingPathExtension("lrc").path)
            }) {
                model.play([withLRC])
                model.player.seek(to: 38)
            }
            await wait(1)
            model.toggleFullPlayer()
            await wait(3)
            snap("player", out)
            model.player.pause()
            await wait(0.5)
            NSApp.terminate(nil)
            return
        }
        if ProcessInfo.processInfo.environment["BM_DEBUG_IDLE"] != nil {
            snap("idle-1", out)
            NSApp.activate(ignoringOtherApps: true)
            NSApp.windows.first(where: { $0.frame.width > 600 })?.makeKeyAndOrderFront(nil)
            await wait(2)
            snap("idle-2-active", out)
            if let w = NSApp.windows.first(where: { $0.frame.width > 600 }) {
                w.setFrame(NSRect(x: 100, y: 100, width: 1200, height: 780), display: true)
            }
            await wait(2)
            snap("idle-3-moved", out)
            if let w = NSApp.windows.first(where: { $0.frame.width > 600 }) { log("frame \(w.frame) key=\(w.isKeyWindow) main=\(w.isMainWindow)") }
            NSApp.terminate(nil)
            return
        }
        if ProcessInfo.processInfo.environment["BM_DEBUG_PROBLEM"] != nil, let root = model.library.root,
           root.path.hasPrefix(FileManager.default.temporaryDirectory.resolvingSymlinksInPath().path)
            || root.path.hasPrefix(FileManager.default.temporaryDirectory.path) {
            // Scénario « problèmes », uniquement sur un dossier temporaire.
            model.route = .general
            await wait(1.5)
            log("lecture seule : \(model.playlists.isReadOnly)")
            snap("p1-readonly", out)
            let moved = root.deletingLastPathComponent().appendingPathComponent("renommé-\(UUID().uuidString.prefix(4))")
            try? FileManager.default.moveItem(at: root, to: moved)
            await wait(2.5)
            log("après renommage : statut \(model.library.status), morceaux \(model.library.allTracks.count)")
            snap("p2-missing", out)
            render(FolderProblemView(status: .missing).environment(model).frame(width: 900, height: 560), "p2-offscreen", out)
            render(ReadOnlyBanner().environment(model).frame(width: 900), "p1-offscreen-banner", out)
            try? FileManager.default.moveItem(at: moved, to: root)
            await wait(6)
            log("après retour : statut \(model.library.status), morceaux \(model.library.allTracks.count)")
            snap("p3-back", out)
            NSApp.terminate(nil)
            return
        }
        if let w = NSApp.windows.first(where: { $0.frame.width > 600 }) {
            w.setFrame(NSRect(x: 80, y: 80, width: 1280, height: 820), display: true)
        }
        await wait(1)
        snap("00-home", out)
        model.route = .general
        await wait(1.2)
        snap("01-general", out)
        if model.generalTracks.count < 3, let first = model.playlists.playlists.first {
            // Tout est déjà rangé : on libère 3 titres pour tester Général.
            model.removeFromPlaylist(Array(first.trackPaths.prefix(3)), first.id)
            await wait(1.2)
            log("3 titres retirés de « \(first.name) » → Général : \(model.generalTracks.count) \(model.generalTracks.count >= 3 ? "✅" : "❌")")
            snap("01b-general-filled", out)
        }
        let before = model.generalTracks.count
        log("Général: \(before) morceaux")

        // Sélection multiple → barre de sélection
        let picks = Array(model.generalTracks.sorted { $0.dateAdded > $1.dateAdded }.prefix(3)).map(\.path)
        model.selection = Set(picks)
        await wait(1.2)
        snap("02-selection", out)

        // Créer une playlist avec la sélection → disparaissent de Général
        model.createPlaylist(named: "Chill du soir", adding: picks)
        await wait(1.5)
        let after = model.generalTracks.count
        log("après ajout : Général \(before) → \(after) \(after == before - 3 ? "✅" : "❌")")
        snap("03-toast-after-add", out)

        // Deuxième playlist + ajout du même morceau
        model.createPlaylist(named: "Sport", adding: [picks[0]])
        let chill = model.playlists.playlists.first { $0.name == "Chill du soir" }!.id
        let sport = model.playlists.playlists.first { $0.name == "Sport" }!.id
        model.removeFromPlaylist([picks[0]], chill)
        await wait(0.5)
        log("retiré d'une seule playlist → toujours hors Général : \(model.generalTracks.count == after ? "✅" : "❌")")
        model.removeFromPlaylist([picks[0]], sport)
        await wait(0.8)
        log("retiré de toutes → revient dans Général : \(model.generalTracks.count == after + 1 ? "✅" : "❌")")
        model.undo()
        await wait(0.5)
        log("⌘Z → ressort de Général : \(model.generalTracks.count == after ? "✅" : "❌")")

        // Page playlist
        model.route = .playlist(chill)
        await wait(1.5)
        snap("04-playlist", out)

        // Lecture → bulle
        if let p = model.playlists.playlist(chill) {
            model.play(model.tracks(for: p), source: .playlist(p.id))
        }
        await wait(2)
        log("lecture : \(model.player.isPlaying ? "✅" : "❌") \(model.player.current?.title ?? "-") t=\(String(format: "%.1f", model.player.currentTime))")
        snap("05-miniplayer", out)

        // Bibliothèque : albums puis artistes
        model.route = .library
        model.libraryTab = .albums
        await wait(2)
        snap("06-albums", out)
        model.libraryTab = .artists
        await wait(2)
        snap("07-artists", out)
        model.libraryTab = .songs
        await wait(1.5)
        snap("08-songs", out)

        // Accueil avec les playlists
        model.route = .home
        await wait(1.5)
        snap("09-home-after", out)

        // Plein écran + paroles
        if let withLRC = model.library.allTracks.first(where: { t in
            guard let root = model.library.root else { return false }
            return FileManager.default.fileExists(atPath: t.url(in: root).deletingPathExtension().appendingPathExtension("lrc").path)
        }) {
            model.play([withLRC])
            model.player.seek(to: 35)
        }
        model.route = .general
        await wait(1)
        model.toggleFullPlayer()
        await wait(3)
        log("paroles : \(model.lyrics?.lines.count ?? -1) lignes, synchro \(model.lyrics?.isSynced ?? false)")
        snap("10-fullplayer", out)
        await wait(4)
        snap("11-fullplayer-later", out)
        let offscreen = ProcessInfo.processInfo.environment["BM_DEBUG_OFFSCREEN"] != nil
        for (name, w, h) in [("13-offscreen-full", 1280.0, 820.0), ("14-offscreen-min", 940.0, 600.0)] where offscreen {
            let renderer = ImageRenderer(content: OffscreenFullPlayer().environment(model).frame(width: w, height: h)
                .background(Color(red: 0.35, green: 0.12, blue: 0.3)))
            renderer.scale = 2
            if let img = renderer.nsImage, let tiff = img.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
               let png = rep.representation(using: .png, properties: [:]) {
                try? png.write(to: out.appendingPathComponent("\(name).png"))
                log("capture \(name)")
            }
        }
        model.toggleFullPlayer()
        await wait(1.2)

        // Recherche
        await wait(2)
        snap("11b-after-close", out)
        model.searchText = "chill"
        await wait(2)
        snap("12-search", out)
        model.searchText = ""

        model.player.pause()
        log("terminé")
        if ProcessInfo.processInfo.environment["BM_DEBUG_QUIT"] != nil {
            await wait(1)
            NSApp.terminate(nil)
        }
    }
}

private struct OffscreenFullPlayer: View {
    @Namespace private var ns
    var body: some View { FullPlayerView(playerNS: ns) }
}
