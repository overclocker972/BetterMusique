import AVFoundation
import Accelerate
import Foundation

/// Normalisation du volume : mesure le niveau moyen d'un morceau (RMS par blocs de 400 ms,
/// blocs silencieux ignorés) et calcule le gain qui l'amène au niveau cible, sans saturer.
enum LoudnessAnalyzer {
    static let targetDB: Float = -14

    struct Measure: Codable, Equatable, Sendable {
        var loudnessDB: Float
        var peak: Float
        var gainDB: Float {
            let wanted = targetDB - loudnessDB
            // Pas plus que ce que permet la crête (+1 dB, le limiteur absorbe le reste).
            let headroom = peak > 0 ? -20 * log10f(peak) + 1 : 12
            return max(-12, min(8, min(wanted, headroom)))
        }
    }

    static func analyze(url: URL) -> Measure? {
        guard let file = try? AVAudioFile(forReading: url) else { return nil }
        let fmt = file.processingFormat
        let block = AVAudioFrameCount(fmt.sampleRate * 0.4)
        guard block > 0, let buf = AVAudioPCMBuffer(pcmFormat: fmt, frameCapacity: block * 16) else { return nil }
        var sumMS: Double = 0, count = 0
        var peak: Float = 0
        while true {
            do { try file.read(into: buf) } catch { break }
            let n = Int(buf.frameLength)
            if n == 0 { break }
            guard let data = buf.floatChannelData else { break }
            var start = 0
            while start < n {
                let len = min(Int(block), n - start)
                var ms: Float = 0
                for ch in 0..<Int(fmt.channelCount) {
                    var m: Float = 0
                    vDSP_measqv(data[ch] + start, 1, &m, vDSP_Length(len))
                    ms += m
                    var p: Float = 0
                    vDSP_maxmgv(data[ch] + start, 1, &p, vDSP_Length(len))
                    peak = max(peak, p)
                }
                ms /= Float(fmt.channelCount)
                // Porte : on ignore les blocs sous -50 dBFS (silences, fondus).
                if ms > 1e-5 { sumMS += Double(ms); count += 1 }
                start += len
            }
        }
        guard count > 0 else { return Measure(loudnessDB: targetDB, peak: peak) }
        let db = Float(10 * log10(sumMS / Double(count)))
        return Measure(loudnessDB: db, peak: peak)
    }
}

/// Cache des mesures (loudness-cache.json), clé = chemin + taille + date.
@MainActor
final class LoudnessStore {
    private var cache: [String: LoudnessAnalyzer.Measure] = [:]
    private var inFlight: Set<String> = []
    private let url: URL
    private var saveTask: Task<Void, Never>?

    init(url: URL = AppPaths.loudnessCache) {
        self.url = url
        if let data = try? Data(contentsOf: url),
           let decoded = try? JSONDecoder().decode([String: LoudnessAnalyzer.Measure].self, from: data) {
            cache = decoded
        }
    }

    static func key(_ t: Track) -> String { "\(t.path)#\(t.fileSize)#\(Int(t.modified.timeIntervalSince1970))" }

    func gain(for t: Track) -> Float? { cache[Self.key(t)]?.gainDB }

    /// Lance l'analyse si besoin ; `done` reçoit le gain (sur le fil principal).
    func request(_ t: Track, root: URL, done: @escaping @MainActor (Float) -> Void) {
        let key = Self.key(t)
        if let m = cache[key] { done(m.gainDB); return }
        guard !inFlight.contains(key) else { return }
        inFlight.insert(key)
        let fileURL = t.url(in: root)
        Task {
            let m = await Task.detached(priority: .utility) { LoudnessAnalyzer.analyze(url: fileURL) }.value
            self.inFlight.remove(key)
            guard let m else { return }
            self.cache[key] = m
            self.scheduleSave()
            done(m.gainDB)
        }
    }

    private func scheduleSave() {
        saveTask?.cancel()
        saveTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(2))
            guard let self, !Task.isCancelled else { return }
            if self.cache.count > 20_000 { self.cache.removeAll() }
            let seq = JSONWriter.nextSequence()
            guard let data = try? JSONEncoder().encode(self.cache) else { return }
            let url = self.url
            Task.detached(priority: .utility) { await JSONWriter.shared.write(data, to: url, sequence: seq) }
        }
    }
}
