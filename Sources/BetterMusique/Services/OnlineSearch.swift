import Foundation

// Recherche en ligne : logique pure (lecture du JSON de yt-dlp, classement des résultats,
// devinette artiste/titre, chemin de destination). Aucun accès réseau ici → entièrement testable.

enum OnlineSource: String, Codable, Sendable, CaseIterable {
    case youtube, soundcloud

    var label: String {
        switch self {
        case .youtube: "YouTube"
        case .soundcloud: "SoundCloud"
        }
    }

    var symbol: String {
        switch self {
        case .youtube: "play.rectangle.fill"
        case .soundcloud: "cloud.fill"
        }
    }

    /// Préfixe de recherche yt-dlp (« ytsearch10:… »).
    var searchPrefix: String {
        switch self {
        case .youtube: "ytsearch"
        case .soundcloud: "scsearch"
        }
    }
}

/// Un résultat de recherche (YouTube ou SoundCloud), tel que renvoyé par `yt-dlp --flat-playlist -J`.
struct OnlineResult: Identifiable, Hashable, Sendable {
    let id: String            // « youtube:<id> »
    let source: OnlineSource
    let url: String
    let title: String
    let uploader: String
    let duration: Double?
    let viewCount: Int?
    let thumbnail: String?
    let isLive: Bool
    /// Position dans les résultats du site (0 = premier).
    let rank: Int
    /// Artiste/titre fournis par le site (SoundCloud, YouTube Music), sinon nil.
    let siteArtist: String?
    let siteTrack: String?

    /// Artiste et titre qu'on écrira dans le fichier.
    var guess: TrackGuess { TrackGuess.from(self) }
}

/// Artiste + titre déduits d'un résultat.
struct TrackGuess: Hashable, Sendable {
    var artist: String
    var title: String

    /// « Rico Varón ft. Blue Rabbit » / « Lady Velvet » → « Rico Varón » / « Lady Velvet (feat. Blue Rabbit) »
    /// (comme Downtify / Spotify : un seul dossier par artiste principal).
    func movingFeaturingToTitle() -> TrackGuess {
        let pattern = #"\s+(?:ft\.?|feat\.?|featuring|avec)\s+(.+)$"#
        guard let re = try? NSRegularExpression(pattern: pattern, options: .caseInsensitive) else { return self }
        let ns = artist as NSString
        guard let m = re.firstMatch(in: artist, range: NSRange(location: 0, length: ns.length)) else { return self }
        let main = ns.substring(to: m.range.location).trimmed
        let guests = ns.substring(with: m.range(at: 1)).trimmed
        guard !main.isEmpty, !guests.isEmpty else { return self }
        let lowerTitle = title.lowercased()
        let hasFeat = ["feat", "ft.", "featuring", "avec "].contains { lowerTitle.contains($0) }
        return TrackGuess(artist: main, title: hasFeat ? title : "\(title) (feat. \(guests))")
    }

    static func from(_ r: OnlineResult) -> TrackGuess {
        let channel = OnlineText.cleanChannel(r.uploader)
        if let track = r.siteTrack?.trimmed, !track.isEmpty, let artist = r.siteArtist?.trimmed, !artist.isEmpty,
           r.source == .youtube {
            return TrackGuess(artist: artist, title: OnlineText.cleanTitle(track))
        }
        let cleaned = OnlineText.cleanTitle(r.title)
        // « Artiste - Titre » dans le titre de la vidéo
        if let (a, t) = OnlineText.splitArtistTitle(cleaned) {
            return TrackGuess(artist: a, title: t).movingFeaturingToTitle()
        }
        // Chaîne « Artiste - Topic » de YouTube Music : le titre est déjà le bon
        let artist = r.siteArtist?.trimmed.nonEmpty ?? channel
        return TrackGuess(artist: artist.isEmpty ? "Artiste inconnu" : artist, title: cleaned.isEmpty ? r.title : cleaned)
    }
}

// MARK: - Lecture du JSON de yt-dlp

enum OnlineSearchParser {
    /// Sortie de `yt-dlp --flat-playlist -J "ytsearch10:…"`. Les avertissements avant le JSON sont ignorés.
    static func parse(_ output: String, source: OnlineSource) -> [OnlineResult] {
        guard let start = output.firstIndex(of: "{"),
              let data = String(output[start...]).data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return [] }
        let entries = root["entries"] as? [[String: Any]] ?? []
        var seen = Set<String>()
        var results: [OnlineResult] = []
        for (i, e) in entries.enumerated() {
            guard let rawID = (e["id"] as? String) ?? (e["id"] as? NSNumber)?.stringValue else { continue }
            let id = "\(source.rawValue):\(rawID)"
            guard seen.insert(id).inserted else { continue }
            let url: String
            switch source {
            case .youtube:
                url = (e["url"] as? String).flatMap { $0.hasPrefix("http") ? $0 : nil }
                    ?? "https://www.youtube.com/watch?v=\(rawID)"
            case .soundcloud:
                // L'URL « api.soundcloud.com » marche aussi, mais la page publique est plus parlante.
                url = (e["webpage_url"] as? String) ?? (e["url"] as? String) ?? ""
            }
            guard !url.isEmpty, let title = e["title"] as? String, !title.isEmpty else { continue }
            let uploader = (e["channel"] as? String) ?? (e["uploader"] as? String) ?? ""
            let duration = (e["duration"] as? NSNumber)?.doubleValue
            let views = (e["view_count"] as? NSNumber)?.intValue
            let live = (e["live_status"] as? String).map { ["is_live", "was_live", "is_upcoming"].contains($0) } ?? false
            let artists = (e["artists"] as? [String])?.joined(separator: ", ")
            results.append(OnlineResult(
                id: id, source: source, url: url, title: title, uploader: uploader,
                duration: duration, viewCount: views, thumbnail: bestThumbnail(e), isLive: live, rank: i,
                siteArtist: (e["artist"] as? String) ?? artists, siteTrack: e["track"] as? String
            ))
        }
        return results
    }

    /// La plus grande miniature (au plus ~800 px de large, pour la liste).
    static func bestThumbnail(_ e: [String: Any]) -> String? {
        let thumbs = (e["thumbnails"] as? [[String: Any]] ?? []).compactMap { t -> (String, Int)? in
            guard let u = t["url"] as? String else { return nil }
            return (u, (t["width"] as? NSNumber)?.intValue ?? 0)
        }
        if let pick = thumbs.filter({ $0.1 <= 800 }).max(by: { $0.1 < $1.1 }) ?? thumbs.last { return pick.0 }
        return e["thumbnail"] as? String
    }
}

/// Infos complètes renvoyées par yt-dlp au moment du téléchargement (`-j --no-simulate`).
struct DownloadedInfo: Sendable, Equatable {
    var title: String?
    var artist: String?
    var track: String?
    var album: String?
    var year: Int?
    var uploader: String?
    var duration: Double?
    /// Liste des artistes quand le site la donne (YouTube Music) : le premier est l'artiste principal.
    var artists: [String]?

    static func parse(_ line: String) -> DownloadedInfo? {
        guard let data = line.data(using: .utf8),
              let e = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        var year = (e["release_year"] as? NSNumber)?.intValue
        if year == nil, let d = e["upload_date"] as? String, d.count >= 4 { year = Int(d.prefix(4)) }
        let artists = (e["artists"] as? [String])?.joined(separator: ", ")
        return DownloadedInfo(
            title: e["title"] as? String,
            artist: (e["artist"] as? String) ?? artists,
            track: e["track"] as? String,
            album: e["album"] as? String,
            year: year,
            uploader: (e["channel"] as? String) ?? (e["uploader"] as? String),
            duration: (e["duration"] as? NSNumber)?.doubleValue,
            artists: e["artists"] as? [String]
        )
    }
}

// MARK: - Classement

/// Note chaque résultat : on cherche la version originale (studio) du morceau demandé,
/// pas un live, un remix, un documentaire ou une vidéo de 10 heures.
enum OnlineRanker {
    /// Mots qui signalent « pas la version originale » (ignorés s'ils sont dans la recherche).
    static let badWords: [String] = [
        "live", "remix", "cover", "reprise", "karaoke", "instrumental", "sped up", "speed up", "slowed", "reverb",
        "nightcore", "8d", "bass boosted", "extended", "acapella", "a cappella", "mashup", "parody", "parodie",
        "reaction", "react", "documentary", "documentaire", "biopic", "interview", "tutorial", "tuto", "lesson",
        "full album", "album complet", "megamix", "dj set", "trailer", "teaser", "bande annonce", "concert",
        "partie", "episode", "making of", "behind the scenes", "snippet", "preview", "extrait", "ringtone",
        "fortnite", "minecraft", "version longue"
    ]

    /// `sourceBonus` : préférence pour YouTube (sans effet sur « est-ce le bon morceau ? »).
    static func score(_ r: OnlineResult, query: String, sourceBonus: Bool = true) -> Double {
        let q = OnlineText.normalize(query)
        let qTokens = OnlineText.tokens(q)
        let haystack = OnlineText.normalize(r.title + " " + r.uploader + " " + (r.siteArtist ?? ""))
        let hTokens = Set(OnlineText.tokens(haystack))
        var s = 0.0

        // 1. Les mots de la recherche sont-ils là ?
        if !qTokens.isEmpty {
            let found = qTokens.filter { hTokens.contains($0) }.count
            let coverage = Double(found) / Double(qTokens.count)
            s += 45 * coverage
            if found == qTokens.count { s += 10 }
            // Bonus si la recherche apparaît telle quelle dans le titre
            if OnlineText.normalize(r.title).contains(q) { s += 8 }
        }

        // 2. Durée d'un morceau
        if let d = r.duration {
            switch d {
            case ..<45: s -= 60                 // extrait, short
            case 45..<90: s -= 10
            case 90..<480: s += 15
            case 480..<720: s -= 12
            default: s -= 55                    // album entier, mix, documentaire, film
            }
            // SoundCloud Go+ : extrait de 30 s exactement
            if r.source == .soundcloud, abs(d - 30) < 0.6 { s -= 80 }
        } else {
            s -= 5
        }
        if r.isLive { s -= 40 }

        // 3. Mots « pas la version originale »
        let titleNorm = " " + OnlineText.normalize(r.title) + " "
        var penalty = 0.0
        for w in badWords {
            let nw = OnlineText.normalize(w)
            if !(" " + q + " ").contains(" \(nw) ") && titleNorm.contains(" \(nw) ") { penalty += 25 }
        }
        // « 1 hour », « 10 heures », « 2h » : boucles interminables
        if titleNorm.range(of: #" \d+ ?(h|hr|hrs|hour|hours|heure|heures) "#, options: .regularExpression) != nil { penalty += 25 }
        s -= min(penalty, 60)

        // 4. Signes d'une source officielle
        let channel = r.uploader.lowercased()
        if channel.hasSuffix(" - topic") { s += 20 }
        if channel.contains("vevo") { s += 8 }
        if titleNorm.contains(" official audio ") || titleNorm.contains(" audio officiel ") { s += 10 }
        else if titleNorm.contains(" official video ") || titleNorm.contains(" official music video ")
                    || titleNorm.contains(" clip officiel ") { s += 5 }
        if titleNorm.contains(" lyrics ") || titleNorm.contains(" paroles ") { s -= 3 }

        // 5. Popularité et ordre du site
        if let v = r.viewCount, v > 0 { s += min(20, log10(Double(v)) * 2.2) }
        s += Double(max(0, 10 - r.rank))
        // YouTube d'abord, SoundCloud en secours (beaucoup de morceaux de labels y sont protégés par DRM)
        if sourceBonus, r.source == .youtube { s += 10 }
        return s
    }

    /// Résultats triés du meilleur au moins bon.
    static func rank(_ results: [OnlineResult], query: String) -> [OnlineResult] {
        results
            .map { ($0, score($0, query: query)) }
            .sorted { $0.1 != $1.1 ? $0.1 > $1.1 : $0.0.rank < $1.0.rank }
            .map(\.0)
    }

    /// Candidats à montrer au modèle d'Apple : les résultats plausibles (à moins de 25 points du premier).
    static func plausible(_ ranked: [OnlineResult], query: String, limit: Int = 6) -> [OnlineResult] {
        guard let first = ranked.first else { return [] }
        let top = score(first, query: query, sourceBonus: false)
        return Array(ranked.prefix(limit).filter { score($0, query: query, sourceBonus: false) > top - 25 })
    }

    /// Le meilleur résultat est-il clairement devant ? (sinon on demande l'avis du modèle d'Apple)
    /// Comparé sans la préférence YouTube : deux morceaux différents au même titre restent « à départager ».
    static func isAmbiguous(_ ranked: [OnlineResult], query: String) -> Bool {
        guard ranked.count >= 2 else { return false }
        let scores = ranked.prefix(6).map { score($0, query: query, sourceBonus: false) }.sorted(by: >)
        return scores[0] - scores[1] < 25
    }
}

// MARK: - Texte

enum OnlineText {
    /// Minuscules, sans accents ni ponctuation, espaces simples.
    static func normalize(_ s: String) -> String {
        let folded = s.folding(options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive], locale: Locale(identifier: "fr_FR"))
        var out = ""
        out.reserveCapacity(folded.count)
        var lastSpace = true
        for ch in folded.lowercased() {
            if ch.isLetter || ch.isNumber {
                out.append(ch)
                lastSpace = false
            } else if !lastSpace {
                out.append(" ")
                lastSpace = true
            }
        }
        return out.trimmingCharacters(in: .whitespaces)
    }

    static func tokens(_ normalized: String) -> [String] {
        normalized.split(separator: " ").map(String.init)
    }

    /// Mentions à retirer d'un titre de vidéo : (Official Video), [Clip officiel], (Lyrics)…
    private static let noise: [String] = [
        "official music video", "official video", "official audio", "official lyric video", "official lyrics video",
        "official visualizer", "official clip", "clip officiel", "audio officiel", "video officielle", "vidéo officielle",
        "lyric video", "lyrics video", "lyrics", "lyric", "paroles", "audio", "visualizer", "visualiser", "music video",
        "videoclip", "video clip", "clip", "hd", "hq", "4k", "explicit", "clean", "official", "officiel", "officielle",
        "video", "vidéo"
    ]

    static func cleanTitle(_ title: String) -> String {
        var t = title
        // Segments entre parenthèses / crochets qui ne contiennent que du « bruit »
        let pattern = #"\s*[\(\[【]([^\)\]】]*)[\)\]】]"#
        if let re = try? NSRegularExpression(pattern: pattern) {
            let ns = t as NSString
            var pieces: [(NSRange, Bool)] = []
            for m in re.matches(in: t, range: NSRange(location: 0, length: ns.length)) {
                let inner = normalize(ns.substring(with: m.range(at: 1)))
                let isNoise = !inner.isEmpty && removeNoise(inner).isEmpty
                pieces.append((m.range, isNoise))
            }
            for (range, isNoise) in pieces.reversed() where isNoise {
                t = (t as NSString).replacingCharacters(in: range, with: "")
            }
        }
        // « Titre | Chaîne » ou « Titre // … »
        for sep in [" | ", " // ", " ｜ "] {
            if let r = t.range(of: sep) { t = String(t[..<r.lowerBound]) }
        }
        t = t.replacingOccurrences(of: #"\s{2,}"#, with: " ", options: .regularExpression)
        return t.trimmingCharacters(in: CharacterSet.whitespaces.union(CharacterSet(charactersIn: "-–—")))
    }

    /// « bruit » retiré : vide si le texte ne contenait que des mentions du type « Official Video ».
    private static func removeNoise(_ normalized: String) -> String {
        var s = " " + normalized + " "
        for n in noise.sorted(by: { $0.count > $1.count }) {
            s = s.replacingOccurrences(of: " \(normalize(n)) ", with: " ")
        }
        return s.trimmingCharacters(in: .whitespaces)
    }

    /// « Artiste - Titre » → (Artiste, Titre). Accepte -, –, — entourés d'espaces.
    static func splitArtistTitle(_ s: String) -> (String, String)? {
        for sep in [" - ", " – ", " — ", " ‒ "] {
            if let r = s.range(of: sep) {
                let a = String(s[..<r.lowerBound]).trimmed
                let t = String(s[r.upperBound...]).trimmed
                if !a.isEmpty, !t.isEmpty { return (a, t) }
            }
        }
        return nil
    }

    /// « Mira 270 », « ZolaVEVO », « Rico Varon - Topic » → nom d'artiste plausible.
    static func cleanChannel(_ s: String) -> String {
        var c = s.trimmed
        for suffix in [" - Topic", " – Topic", "VEVO", " Official", " Officiel", " (Official)", " TV"] where c.hasSuffix(suffix) {
            c = String(c.dropLast(suffix.count)).trimmed
        }
        return c
    }

    /// Nom de fichier / dossier sûr pour macOS (et lisible par Downtify / les clés USB FAT).
    static func safeFileName(_ s: String, fallback: String = "Inconnu") -> String {
        let forbidden = CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters).union(.newlines)
        var out = s.unicodeScalars.map { forbidden.contains($0) ? "_" : String($0) }.joined()
        out = out.replacingOccurrences(of: #"\s{2,}"#, with: " ", options: .regularExpression).trimmed
        while out.hasPrefix(".") { out.removeFirst() }
        while out.hasSuffix(".") { out.removeLast() }
        out = out.trimmed
        if out.count > 120 { out = String(out.prefix(120)).trimmed }
        return out.isEmpty ? fallback : out
    }
}

// MARK: - Destination

/// Métadonnées finales écrites dans le fichier.
struct DownloadMetadata: Sendable, Equatable {
    var title: String
    var artist: String
    var album: String
    var year: Int?

    /// Combine la devinette (titre de la vidéo) et les infos du site quand elles existent.
    static func resolve(guess: TrackGuess, info: DownloadedInfo?, source: OnlineSource = .youtube) -> DownloadMetadata {
        var g = guess
        // YouTube Music donne parfois l'artiste et le titre exacts. Sur SoundCloud, « artist » est le compte
        // qui a mis le son en ligne (souvent un ré-upload) : on s'en tient au titre.
        if source == .youtube, let track = info?.track?.trimmed.nonEmpty, let a = info?.artist?.trimmed.nonEmpty {
            g = TrackGuess(artist: a, title: OnlineText.cleanTitle(track))
            if let list = info?.artists?.map(\.trimmed).filter({ !$0.isEmpty }), list.count > 1 {
                // « Mira, Lina » → artiste « Mira », titre « … (feat. Lina) »
                g = TrackGuess(artist: list[0] + " feat. " + list.dropFirst().joined(separator: ", "), title: g.title)
            }
            g = g.movingFeaturingToTitle()
        }
        let title = g.title, artist = g.artist
        let album = (source == .youtube ? info?.album?.trimmed.nonEmpty : nil) ?? title   // single : l'album porte le nom du titre (comme Spotify)
        return DownloadMetadata(title: title, artist: artist, album: album, year: info?.year)
    }

    /// Rangement Downtify : « Artiste/Album/Artiste - Titre.ext » (chemin relatif au dossier musique).
    func relativePath(ext: String) -> String {
        let a = OnlineText.safeFileName(artist, fallback: "Artiste inconnu")
        let al = OnlineText.safeFileName(album, fallback: "Singles")
        let file = OnlineText.safeFileName("\(artist) - \(title)", fallback: "Morceau")
        return "\(a)/\(al)/\(file).\(ext)"
    }
}

/// Lit une ligne de progression (« BMPROG  42.3% ») → 0…1.
enum DownloadProgressParser {
    static let marker = "BMPROG"

    static func progress(_ line: String) -> Double? {
        guard let r = line.range(of: marker) else { return nil }
        let rest = line[r.upperBound...].trimmingCharacters(in: .whitespaces)
        let number = rest.prefix { $0.isNumber || $0 == "." || $0 == "," }.replacingOccurrences(of: ",", with: ".")
        guard let v = Double(number) else { return nil }
        return min(1, max(0, v / 100))
    }
}

extension String {
    var trimmed: String { trimmingCharacters(in: .whitespacesAndNewlines) }
    var nonEmpty: String? { isEmpty ? nil : self }
}
