import AppKit
import Foundation

/// Auto-test d'intégration sur la vraie bibliothèque : `BetterMusique --selftest <dossier>`.
///
/// Garanties de sécurité :
/// - le dossier musique réel est uniquement **lu** ; les tests d'écriture (FSEvents) se font
///   sur une copie de quelques fichiers dans un dossier temporaire ;
/// - les données de l'app (playlists, cache…) vont dans un dossier temporaire (Main force BM_SUPPORT_DIR).
@MainActor
enum SelfTest {
    private static var failures = 0

    private static func check(_ ok: Bool, _ label: String) {
        print(ok ? "  ✅ \(label)" : "  ❌ \(label)")
        if !ok { failures += 1 }
    }

    static func run(rootPath: String) {
        NSApplication.shared.setActivationPolicy(.prohibited)
        Task { @MainActor in
            await runAsync(root: URL(fileURLWithPath: (rootPath as NSString).expandingTildeInPath, isDirectory: true))
            print(failures == 0 ? "SELFTEST OK" : "SELFTEST ÉCHEC (\(failures))")
            exit(failures == 0 ? 0 : 1)
        }
        NSApplication.shared.run()
    }

    private static func runAsync(root: URL) async {
        let support = AppPaths.supportDirectory
        print("Dossier de données (temporaire) : \(support.path)")
        guard support.path != FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("BetterMusique").path else {
            print("Refus : le selftest ne doit jamais utiliser les vraies données.")
            failures += 1
            return
        }

        // 1. Scanner (lecture seule du vrai dossier)
        print("1. Scanner")
        let t0 = Date()
        let library = LibraryStore()
        ArtworkLoader.shared.setRoot(root)
        await library.open(root: root)
        library.close()
        print("  \(library.allTracks.count) morceaux, \(library.albums.count) albums, \(library.artists.count) artistes en \(String(format: "%.2f", Date().timeIntervalSince(t0))) s")
        check(library.status == .available, "dossier accessible")
        check(!library.allTracks.isEmpty, "des morceaux sont trouvés")
        check(library.allTracks.allSatisfy { !$0.title.isEmpty }, "tous les morceaux ont un titre")
        print("  Pochettes intégrées : \(library.allTracks.filter(\.hasEmbeddedArtwork).count)/\(library.allTracks.count)")

        // 2. Cache
        library.saveNow()
        try? await Task.sleep(for: .milliseconds(600))
        let t1 = Date()
        let library2 = LibraryStore()
        var loadedAt: Double?
        library2.onLoaded = { loadedAt = Date().timeIntervalSince(t1) }
        await library2.open(root: root)
        library2.close()
        print("2. Cache : bibliothèque disponible après \(String(format: "%.3f", loadedAt ?? -1)) s")
        check(library2.allTracks.count == library.allTracks.count, "le cache restitue tous les morceaux")
        check((loadedAt ?? 99) < 1.0, "chargement depuis le cache < 1 s")

        // 3. Pochettes
        print("3. Pochettes")
        if let t = library.allTracks.first {
            let small = await ArtworkLoader.shared.image(for: t, size: .small)
            let medium = await ArtworkLoader.shared.image(for: t, size: .medium)
            check(small != nil && medium != nil, "pochette chargée pour « \(t.title) »")
            check((small?.width ?? 999) <= 128 && (medium?.width ?? 999) <= 512, "tailles standard 128 / 512 px")
        }

        // 4. Paroles
        print("4. Paroles")
        if let t = library.allTracks.first(where: {
            FileManager.default.fileExists(atPath: $0.url(in: root).deletingPathExtension().appendingPathExtension("lrc").path)
        }) {
            let lyrics = await LyricsLoader.load(for: t, root: root)
            check(lyrics.isSynced && lyrics.lines.count > 3, "paroles .lrc synchronisées (\(lyrics.lines.count) lignes) pour « \(t.title) »")
        }

        // 5. Import Downtify (sur une copie temporaire de playlists.json)
        print("5. Playlists Downtify")
        let m3us = M3UParser.scan(root: root)
        let store = PlaylistStore(fileURL: support.appendingPathComponent("selftest-playlists.json"),
                                  backupsDirectory: support.appendingPathComponent("selftest-backups"))
        let importer = DowntifyImporter()
        importer.scheduleScan(root: root, delay: 0)
        for _ in 0..<40 where !importer.hasScanned { try? await Task.sleep(for: .milliseconds(50)) }
        let events = importer.sync(store: store) { library.tracksByPath[$0] != nil }
        for m in m3us {
            let found = m.trackPaths.filter { library.tracksByPath[$0] != nil }.count
            print("  \(m.name) : \(found)/\(m.trackPaths.count) morceaux résolus")
            check(found == m.trackPaths.count, "tous les chemins de « \(m.name) » sont résolus")
        }
        check(events.count == m3us.count, "chaque .m3u est importé une fois (\(events.count))")
        check(importer.sync(store: store) { library.tracksByPath[$0] != nil }.isEmpty, "pas de doublon à la deuxième synchronisation")
        await store.flush()

        // 6. Lecture
        print("6. Lecture")
        let player = PlayerService(stateURL: support.appendingPathComponent("selftest-playback.json"))
        player.setRoot(root)
        let tracks = Array(library.allTracks.prefix(3))
        player.play(tracks, startAt: 0)
        try? await Task.sleep(for: .seconds(2.5))
        check(player.isPlaying, "la lecture démarre")
        check(player.currentTime > 1.0, "le temps avance (\(String(format: "%.2f", player.currentTime)) s)")
        player.seek(to: max(0, tracks[0].duration - 1.5))
        try? await Task.sleep(for: .seconds(3))
        check(player.current?.path == tracks[1].path, "enchaînement automatique vers le morceau suivant")
        player.pause()

        // 7. Surveillance en temps réel, sur une COPIE temporaire (jamais dans le vrai dossier)
        print("7. Mise à jour en temps réel (FSEvents, dossier temporaire)")
        let tmpRoot = FileManager.default.temporaryDirectory.appendingPathComponent("bm-selftest-\(UUID().uuidString.prefix(6))")
        try? FileManager.default.createDirectory(at: tmpRoot, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tmpRoot) }
        if let src = library.allTracks.first {
            let ext = (src.path as NSString).pathExtension
            try? FileManager.default.copyItem(at: src.url(in: root), to: tmpRoot.appendingPathComponent("a.\(ext)"))
            let live = LibraryStore(cacheURL: support.appendingPathComponent("selftest-cache.json"))
            await live.open(root: tmpRoot)
            let name = "b.\(ext)"
            try? FileManager.default.copyItem(at: src.url(in: root), to: tmpRoot.appendingPathComponent(name))
            var appeared = false
            for _ in 0..<60 {
                try? await Task.sleep(for: .milliseconds(250))
                if live.tracksByPath[name] != nil { appeared = true; break }
            }
            check(appeared, "fichier ajouté détecté sans relancer")
            check(live.unseen.contains(name), "badge « Nouveau » sur le fichier ajouté")
            try? FileManager.default.removeItem(at: tmpRoot.appendingPathComponent(name))
            var gone = false
            for _ in 0..<40 {
                try? await Task.sleep(for: .milliseconds(250))
                if live.tracksByPath[name] == nil { gone = true; break }
            }
            check(gone, "fichier supprimé retiré automatiquement")
            live.close()
        }
    }
}
