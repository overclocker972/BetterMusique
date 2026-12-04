import Foundation

/// Format des fichiers téléchargés.
enum DownloadFormat: String, Codable, CaseIterable, Identifiable, Sendable {
    case m4a, mp3
    var id: String { rawValue }
    var label: String {
        switch self {
        case .m4a: "M4A (AAC) : meilleure qualité, sans réencodage"
        case .mp3: "MP3 : compatible partout (réencodé)"
        }
    }
}

enum OnlineError: LocalizedError, Equatable {
    case toolsMissing(String)
    case noMusicFolder
    case download(String)
    case noAudio

    var errorDescription: String? {
        switch self {
        case .toolsMissing(let hint): "Outils manquants. Installez-les dans le Terminal : \(hint)"
        case .noMusicFolder: "Aucun dossier musique choisi."
        case .download(let m): m
        case .noAudio: "yt-dlp n'a produit aucun fichier audio."
        }
    }
}

/// Étapes d'un téléchargement, pour l'interface.
enum DownloadStage: Sendable, Equatable {
    case downloading(Double)
    case finishing
}

/// Recherche et téléchargement en arrière-plan via yt-dlp (+ ffmpeg pour les tags et la pochette),
/// rangés comme Downtify : « Artiste/Album/Artiste - Titre.ext » (+ cover.jpg, + .lrc).
struct OnlineDownloader: Sendable {
    let tools: OnlineTools
    let runner: any CommandRunning
    /// Paroles (LRC) d'un morceau, ou nil. Remplacé par un faux dans les tests (pas de réseau).
    var lyricsFetcher: @Sendable (DownloadMetadata, Double?) async -> String? = { meta, duration in
        await LyricsFetcher.fetch(meta, duration: duration)
    }
    /// Dossier de travail (fichiers partiels) : jamais dans le dossier musique.
    var workBase = FileManager.default.temporaryDirectory.appendingPathComponent("BetterMusique-downloads", isDirectory: true)

    // MARK: Recherche

    func search(_ query: String, source: OnlineSource, limit: Int) async throws -> [OnlineResult] {
        guard let yt = tools.ytDlp else { throw OnlineError.toolsMissing(tools.installHint ?? "brew install yt-dlp") }
        let q = query.replacingOccurrences(of: "\n", with: " ").trimmed
        let args = Self.commonArgs(tools) + ["--flat-playlist", "-J", "\(source.searchPrefix)\(limit):\(q)"]
        let result = try await runner.run(yt, args, onLine: nil)
        guard result.succeeded else { throw OnlineError.download(result.errorSummary) }
        return OnlineSearchParser.parse(result.stdout, source: source)
    }

    static func commonArgs(_ tools: OnlineTools) -> [String] {
        var a = ["--ignore-config", "--no-update", "--no-warnings", "--color", "never", "--encoding", "utf-8"]
        // YouTube a besoin d'un moteur JavaScript : yt-dlp n'active que deno par défaut, node marche aussi.
        if let node = tools.node { a += ["--js-runtimes", "node:\(node.path)"] }
        return a
    }

    // MARK: Téléchargement

    /// Télécharge `result` dans `root` et renvoie le chemin relatif du fichier créé.
    func download(_ result: OnlineResult, format: DownloadFormat, into root: URL, lyrics: Bool,
                  onStage: @escaping @Sendable (DownloadStage) -> Void) async throws -> (path: String, meta: DownloadMetadata) {
        guard let yt = tools.ytDlp, let ffmpeg = tools.ffmpeg else {
            throw OnlineError.toolsMissing(tools.installHint ?? "brew install yt-dlp ffmpeg")
        }
        let fm = FileManager.default
        let work = workBase.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: work) }

        // 1. yt-dlp : audio + miniature, infos complètes en JSON sur la sortie standard
        let selector = format == .m4a ? "bestaudio[ext=m4a]/bestaudio/best" : "bestaudio/best"
        let args = Self.commonArgs(tools) + [
            "--no-playlist", "-f", selector, "-x", "--audio-format", format.rawValue, "--audio-quality", "0",
            "--ffmpeg-location", ffmpeg.deletingLastPathComponent().path,
            "--write-thumbnail", "--convert-thumbnails", "jpg",
            "-o", work.appendingPathComponent("audio.%(ext)s").path,
            "-j", "--no-simulate", "--progress", "--newline",
            "--progress-template", "download:\(DownloadProgressParser.marker) %(progress._percent_str)s",
            result.url
        ]
        onStage(.downloading(0))
        let res = try await runner.run(yt, args) { line in
            if let p = DownloadProgressParser.progress(line) { onStage(.downloading(p)) }
        }
        try Task.checkCancellation()
        guard res.succeeded else { throw OnlineError.download(res.errorSummary) }
        onStage(.finishing)

        let info = res.stdout.split(whereSeparator: \.isNewline)
            .last { $0.hasPrefix("{") }
            .flatMap { DownloadedInfo.parse(String($0)) }
        let files = (try? fm.contentsOfDirectory(at: work, includingPropertiesForKeys: nil)) ?? []
        let audioExts: Set<String> = ["m4a", "mp3", "opus", "ogg", "webm", "aac", "flac", "wav"]
        guard let audio = files.first(where: { $0.pathExtension.lowercased() == format.rawValue })
                ?? files.first(where: { audioExts.contains($0.pathExtension.lowercased()) }) else {
            throw OnlineError.noAudio
        }
        let ext = audio.pathExtension.lowercased()
        let thumb = files.first { ["jpg", "jpeg", "png", "webp"].contains($0.pathExtension.lowercased()) }
        let meta = DownloadMetadata.resolve(guess: result.guess, info: info, source: result.source)

        // 2. Pochette carrée (les miniatures YouTube sont en 16:9)
        var cover: URL?
        if let thumb {
            let out = work.appendingPathComponent("cover-square.jpg")
            let r = try await runner.run(ffmpeg, ["-y", "-loglevel", "error", "-i", thumb.path,
                                                  "-vf", "crop='min(iw,ih)':'min(iw,ih)',scale='min(1000,iw)':-2",
                                                  "-frames:v", "1", "-q:v", "2", out.path], onLine: nil)
            if r.succeeded, fm.fileExists(atPath: out.path) { cover = out }
        }

        // 3. Tags + pochette intégrée (sans réencodage)
        let tagged = work.appendingPathComponent("final.\(ext)")
        var tagArgs = ["-y", "-loglevel", "error", "-i", audio.path]
        if let cover { tagArgs += ["-i", cover.path] }
        tagArgs += ["-map", "0:a"]
        if cover != nil, ext == "m4a" || ext == "mp3" {
            tagArgs += ["-map", "1:v", "-disposition:v:0", "attached_pic"]
        }
        tagArgs += ["-c", "copy", "-map_metadata", "-1",
                    "-metadata", "title=\(meta.title)", "-metadata", "artist=\(meta.artist)",
                    "-metadata", "album_artist=\(meta.artist)", "-metadata", "album=\(meta.album)",
                    "-metadata", "comment=\(result.url)"]
        if let y = meta.year { tagArgs += ["-metadata", "date=\(y)"] }
        if ext == "mp3" { tagArgs += ["-id3v2_version", "3"] }
        tagArgs.append(tagged.path)
        try Task.checkCancellation()
        let tagRes = try await runner.run(ffmpeg, tagArgs, onLine: nil)
        let finalFile = tagRes.succeeded && fm.fileExists(atPath: tagged.path) ? tagged : audio

        // 4. Rangement dans le dossier musique (nom unique si le fichier existe déjà)
        let rel = Self.uniquePath(meta.relativePath(ext: ext), in: root)
        let dest = root.appendingPathComponent(rel)
        let albumDir = dest.deletingLastPathComponent()
        try fm.createDirectory(at: albumDir, withIntermediateDirectories: true)
        try Task.checkCancellation()
        // Paroles et pochette d'abord : quand le morceau apparaît dans la bibliothèque, tout est déjà là.
        if lyrics, let lrc = await lyricsFetcher(meta, info?.duration ?? result.duration) {
            try? lrc.write(to: dest.deletingPathExtension().appendingPathExtension("lrc"), atomically: true, encoding: .utf8)
        }
        if let cover, !ArtworkLoader.folderNames.contains(where: { fm.fileExists(atPath: albumDir.appendingPathComponent($0).path) }) {
            try? fm.copyItem(at: cover, to: albumDir.appendingPathComponent("cover.jpg"))
        }
        try fm.moveItem(at: finalFile, to: dest)
        return (rel, meta)
    }

    /// « A/B/x.m4a » → « A/B/x (2).m4a » si le fichier existe déjà.
    static func uniquePath(_ rel: String, in root: URL) -> String {
        let fm = FileManager.default
        guard fm.fileExists(atPath: root.appendingPathComponent(rel).path) else { return rel }
        let ns = rel as NSString
        let base = ns.deletingPathExtension, ext = ns.pathExtension
        var n = 2
        while fm.fileExists(atPath: root.appendingPathComponent("\(base) (\(n)).\(ext)").path) { n += 1 }
        return "\(base) (\(n)).\(ext)"
    }
}

// MARK: - Paroles (LRCLIB, base libre et gratuite de paroles synchronisées)

enum LyricsFetcher {
    private struct Entry: Decodable {
        let syncedLyrics: String?
        let plainLyrics: String?
        let instrumental: Bool?
    }

    static func fetch(_ meta: DownloadMetadata, duration: Double?) async -> String? {
        let title = baseTitle(meta.title)
        var get = URLComponents(string: "https://lrclib.net/api/get")!
        get.queryItems = [URLQueryItem(name: "artist_name", value: meta.artist), URLQueryItem(name: "track_name", value: title)]
        if let duration { get.queryItems?.append(URLQueryItem(name: "duration", value: String(Int(duration.rounded())))) }
        if let url = get.url, let e: Entry = await request(url), let text = pick(e) { return text }

        var search = URLComponents(string: "https://lrclib.net/api/search")!
        search.queryItems = [URLQueryItem(name: "artist_name", value: meta.artist), URLQueryItem(name: "track_name", value: title)]
        guard let url = search.url, let list: [Entry] = await request(url) else { return nil }
        return list.lazy.compactMap { $0.syncedLyrics?.trimmed.nonEmpty }.first ?? list.lazy.compactMap(pick).first
    }

    /// « Lady Velvet (feat. Lina) » → « Lady Velvet » (LRCLIB indexe le titre sans les invités).
    static func baseTitle(_ t: String) -> String {
        let r = t.replacingOccurrences(of: #"\s*[\(\[](feat|ft|with|avec)\.?\s[^\)\]]*[\)\]]"#, with: "",
                                       options: [.regularExpression, .caseInsensitive])
        return r.trimmed.isEmpty ? t : r.trimmed
    }

    private static func pick(_ e: Entry) -> String? {
        if e.instrumental == true { return nil }
        return e.syncedLyrics?.trimmed.nonEmpty ?? e.plainLyrics?.trimmed.nonEmpty
    }

    private static func request<T: Decodable>(_ url: URL) async -> T? {
        var req = URLRequest(url: url, timeoutInterval: 10)
        req.setValue("BetterMusique (macOS)", forHTTPHeaderField: "User-Agent")
        guard let (data, resp) = try? await URLSession.shared.data(for: req),
              (resp as? HTTPURLResponse)?.statusCode == 200 else { return nil }
        return try? JSONDecoder().decode(T.self, from: data)
    }
}
