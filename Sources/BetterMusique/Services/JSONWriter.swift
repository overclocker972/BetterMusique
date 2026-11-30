import Foundation
import Synchronization

/// Un seul écrivain série pour tous les fichiers JSON de l'app (playlists, état de lecture, cache…).
/// - Les écritures sont atomiques et exécutées l'une après l'autre.
/// - Chaque demande reçoit un numéro au moment de l'appel : une version plus ancienne
///   n'écrase jamais une version plus récente déjà écrite (« la plus récente gagne »).
actor JSONWriter {
    static let shared = JSONWriter()

    private static let counter = Mutex<UInt64>(0)
    private var lastWritten: [URL: UInt64] = [:]

    /// Numéro d'ordre à prendre *au moment* où l'état est capturé.
    nonisolated static func nextSequence() -> UInt64 {
        counter.withLock { $0 += 1; return $0 }
    }

    /// Écrit `data` si aucune version plus récente n'a déjà été écrite.
    /// `afterWrite` s'exécute (dans l'acteur) seulement si l'écriture a réussi.
    @discardableResult
    func write(_ data: Data, to url: URL, sequence: UInt64,
               afterWrite: (@Sendable (URL) -> Void)? = nil) -> Bool {
        if let last = lastWritten[url], last > sequence { return false }
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try data.write(to: url, options: .atomic)
            lastWritten[url] = sequence
            afterWrite?(url)
            return true
        } catch {
            NSLog("BetterMusique: échec d'écriture de \(url.lastPathComponent): \(error)")
            return false
        }
    }

    /// Variante bloquante (fermeture de l'app) : passe par le même acteur, donc reste sérielle.
    nonisolated func writeBlocking(_ data: Data, to url: URL, sequence: UInt64) {
        let done = DispatchSemaphore(value: 0)
        Task.detached(priority: .userInitiated) {
            await self.write(data, to: url, sequence: sequence)
            done.signal()
        }
        _ = done.wait(timeout: .now() + 2)
    }

    /// Encodeur commun : JSON lisible, clés triées, dates ISO 8601.
    nonisolated static func encoder(pretty: Bool = true) -> JSONEncoder {
        let e = JSONEncoder()
        e.outputFormatting = pretty ? [.prettyPrinted, .sortedKeys] : []
        e.dateEncodingStrategy = .iso8601
        return e
    }

    nonisolated static func decoder() -> JSONDecoder {
        let d = JSONDecoder()
        d.dateDecodingStrategy = .iso8601
        return d
    }
}
