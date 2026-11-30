import Foundation

/// Paroles : .lrc à côté du fichier → paroles intégrées (synchronisées ou non) → rien.
enum LyricsLoader {
    static func load(for track: Track, root: URL) async -> Lyrics {
        let audio = track.url(in: root)
        let base = audio.deletingPathExtension()
        for ext in ["lrc", "LRC", "Lrc"] {
            guard let data = try? Data(contentsOf: base.appendingPathExtension(ext)),
                  let text = M3UParser.decodeText(data) else { continue }
            let parsed = parse(text, source: .lrcFile)
            if !parsed.lines.isEmpty { return parsed }
            break
        }
        if let text = await MetadataReader.embeddedLyrics(url: audio) {
            let parsed = parse(text, source: .embedded)
            if !parsed.lines.isEmpty { return parsed }
        }
        return .empty
    }

    /// Balises d'en-tête LRC reconnues (les autres crochets sont du texte, ex. « [Refrain : Artiste] »).
    private static let metadataKeys: Set<String> = ["ar", "ti", "al", "au", "by", "length", "re", "ve", "la", "tool", "#", "id", "lang", "author", "version"]

    static func parse(_ text: String, source: Lyrics.Source) -> Lyrics {
        var timed: [(time: Double, order: Int, text: String)] = []
        var plain: [String] = []
        var offset = 0.0
        var body = text
        if body.hasPrefix("\u{FEFF}") { body.removeFirst() }

        for rawLine in body.components(separatedBy: .newlines) {
            var line = Substring(rawLine.trimmingCharacters(in: .whitespaces))
            var times: [Double] = []
            var isMeta = false
            while line.first == "[", let close = line.firstIndex(of: "]") {
                let tag = line[line.index(after: line.startIndex)..<close]
                if let t = parseTime(tag) {
                    times.append(t)
                } else if tag.lowercased().hasPrefix("offset:") {
                    offset = (Double(tag.dropFirst(7).trimmingCharacters(in: .whitespaces)) ?? 0) / 1000
                    isMeta = true
                } else if times.isEmpty, let colon = tag.firstIndex(of: ":"),
                          metadataKeys.contains(tag[..<colon].trimmingCharacters(in: .whitespaces).lowercased()) {
                    isMeta = true
                } else {
                    break
                }
                line = line[line.index(after: close)...]
            }
            let content = stripWordTimestamps(String(line)).trimmingCharacters(in: .whitespaces)
            if !times.isEmpty {
                for t in times { timed.append((t, timed.count, content)) }
            } else if !isMeta {
                plain.append(content)
            }
        }

        if !timed.isEmpty {
            // Tri stable : deux lignes au même instant gardent l'ordre du fichier.
            timed.sort { ($0.time, $0.order) < ($1.time, $1.order) }
            var lines: [LyricLine] = []
            for (t, _, s) in timed {
                if s.isEmpty, lines.last?.text.isEmpty ?? true { continue }
                lines.append(LyricLine(id: lines.count, time: max(0, t - offset), text: s))
            }
            while lines.last?.text.isEmpty == true { lines.removeLast() }
            return Lyrics(lines: lines, isSynced: true, source: source)
        }

        var cleaned: [String] = []
        for s in plain {
            if s.isEmpty && (cleaned.last?.isEmpty ?? true) { continue }
            cleaned.append(s)
        }
        while cleaned.last?.isEmpty == true { cleaned.removeLast() }
        let lines = cleaned.enumerated().map { LyricLine(id: $0.offset, time: nil, text: $0.element) }
        return Lyrics(lines: lines, isSynced: false, source: lines.isEmpty ? .none : source)
    }

    static func parseTime(_ s: Substring) -> Double? {
        let parts = s.split(separator: ":", omittingEmptySubsequences: false)
        guard parts.count == 2 || parts.count == 3,
              let minutes = Int(parts[0].trimmingCharacters(in: .whitespaces)), minutes >= 0,
              parts[1].trimmingCharacters(in: .whitespaces).first?.isNumber == true else { return nil }
        var secondString = String(parts[1])
        if parts.count == 3 { secondString += "." + parts[2] }
        guard let seconds = Double(secondString.trimmingCharacters(in: .whitespaces)) else { return nil }
        return Double(minutes) * 60 + seconds
    }

    /// Supprime les marqueurs mot à mot de l'« Enhanced LRC » : <00:12.34>
    private static func stripWordTimestamps(_ s: String) -> String {
        guard s.contains("<") else { return s }
        return s.replacing(/<\d+:\d+(?:[.:]\d+)?>/, with: "")
    }

    /// Index de la ligne active pour un temps donné (recherche dichotomique).
    static func activeIndex(in lines: [LyricLine], at time: Double) -> Int? {
        var lo = 0, hi = lines.count - 1, result: Int?
        while lo <= hi {
            let mid = (lo + hi) / 2
            if let t = lines[mid].time, t <= time {
                result = mid
                lo = mid + 1
            } else {
                hi = mid - 1
            }
        }
        return result
    }
}
