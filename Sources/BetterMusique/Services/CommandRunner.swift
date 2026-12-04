import Foundation

/// Résultat d'une commande externe.
struct CommandResult: Sendable {
    let status: Int32
    let stdout: String
    let stderr: String

    var succeeded: Bool { status == 0 }
    /// Dernière ligne d'erreur utile (« ERROR: … » de yt-dlp, sinon la dernière ligne non vide).
    var errorSummary: String {
        let lines = stderr.split(whereSeparator: \.isNewline).map(String.init)
        if let e = lines.last(where: { $0.hasPrefix("ERROR:") }) {
            return String(e.dropFirst("ERROR:".count)).trimmed
        }
        return lines.last(where: { !$0.trimmed.isEmpty && !$0.hasPrefix("WARNING:") })?.trimmed ?? "code \(status)"
    }
}

/// Lance un programme en arrière-plan (jamais de fenêtre, jamais de Terminal).
/// Protocole pour que les tests remplacent yt-dlp / ffmpeg par un faux.
protocol CommandRunning: Sendable {
    /// `onLine` reçoit chaque ligne de la sortie standard au fil de l'eau (progression).
    func run(_ executable: URL, _ arguments: [String], onLine: (@Sendable (String) -> Void)?) async throws -> CommandResult
}

struct ProcessRunner: CommandRunning {
    /// Dossiers ajoutés au PATH du programme lancé (ffmpeg, node…), une app lancée du Finder ayant un PATH minimal.
    var extraPath: [String] = []

    func run(_ executable: URL, _ arguments: [String], onLine: (@Sendable (String) -> Void)?) async throws -> CommandResult {
        let process = Process()
        process.executableURL = executable
        process.arguments = arguments
        var env = ProcessInfo.processInfo.environment
        let path = (extraPath + [env["PATH"] ?? "", "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin"])
            .filter { !$0.isEmpty }.joined(separator: ":")
        env["PATH"] = path
        env["PYTHONIOENCODING"] = "utf-8"
        env["PYTHONUNBUFFERED"] = "1"
        env["LANG"] = env["LANG"] ?? "fr_FR.UTF-8"
        process.environment = env
        process.standardInput = FileHandle.nullDevice
        let out = Pipe(), err = Pipe()
        process.standardOutput = out
        process.standardError = err

        let box = ProcessBox(process)
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (cont: CheckedContinuation<CommandResult, Error>) in
                do {
                    try process.run()
                } catch {
                    cont.resume(throwing: error)
                    return
                }
                if box.wasCancelled { process.terminate() }   // annulé juste avant le lancement
                let group = DispatchGroup()
                let stdoutBuf = LockedData(), stderrBuf = LockedData()
                // Lecture bloquante sur des files dédiées : rien n'est perdu à la fin du processus.
                group.enter()
                DispatchQueue.global(qos: .utility).async {
                    let handle = out.fileHandleForReading
                    var pending = Data()
                    while true {
                        let chunk = handle.availableData
                        if chunk.isEmpty { break }
                        stdoutBuf.append(chunk)
                        guard let onLine else { continue }
                        pending.append(chunk)
                        while let nl = pending.firstIndex(where: { $0 == 0x0A || $0 == 0x0D }) {
                            let lineData = pending[pending.startIndex..<nl]
                            pending.removeSubrange(pending.startIndex...nl)
                            if let line = String(data: lineData, encoding: .utf8), !line.isEmpty { onLine(line) }
                        }
                    }
                    if let onLine, !pending.isEmpty, let line = String(data: pending, encoding: .utf8) { onLine(line) }
                    group.leave()
                }
                group.enter()
                DispatchQueue.global(qos: .utility).async {
                    let handle = err.fileHandleForReading
                    while true {
                        let chunk = handle.availableData
                        if chunk.isEmpty { break }
                        stderrBuf.append(chunk)
                    }
                    group.leave()
                }
                group.notify(queue: .global(qos: .utility)) {
                    process.waitUntilExit()
                    let status = box.wasCancelled ? -15 : process.terminationStatus
                    cont.resume(returning: CommandResult(
                        status: status,
                        stdout: String(decoding: stdoutBuf.data, as: UTF8.self),
                        stderr: String(decoding: stderrBuf.data, as: UTF8.self)
                    ))
                }
            }
        } onCancel: {
            box.cancel()
        }
    }
}

/// Accès thread-safe au processus pour l'annulation.
private final class ProcessBox: @unchecked Sendable {
    private let lock = NSLock()
    private let process: Process
    private var cancelled = false

    init(_ p: Process) { process = p }

    var wasCancelled: Bool { lock.withLock { cancelled } }

    func cancel() {
        lock.withLock { cancelled = true }
        if process.isRunning { process.terminate() }
    }
}

private final class LockedData: @unchecked Sendable {
    private let lock = NSLock()
    private var storage = Data()
    func append(_ d: Data) { lock.withLock { storage.append(d) } }
    var data: Data { lock.withLock { storage } }
}

// MARK: - Outils installés

/// yt-dlp, ffmpeg et (facultatif) node, cherchés là où Homebrew, pip et les installeurs les mettent.
struct OnlineTools: Sendable, Equatable {
    var ytDlp: URL?
    var ffmpeg: URL?
    var node: URL?

    var isReady: Bool { ytDlp != nil && ffmpeg != nil }

    /// Commande d'installation à proposer quand il manque quelque chose.
    var installHint: String? {
        switch (ytDlp == nil, ffmpeg == nil) {
        case (true, true): "brew install yt-dlp ffmpeg"
        case (true, false): "brew install yt-dlp"
        case (false, true): "brew install ffmpeg"
        default: nil
        }
    }

    static func locate(environment: [String: String] = ProcessInfo.processInfo.environment) -> OnlineTools {
        let dirs = searchDirectories(environment: environment)
        func find(_ name: String, override: String) -> URL? {
            if let o = environment[override], !o.isEmpty {
                return FileManager.default.isExecutableFile(atPath: o) ? URL(fileURLWithPath: o) : nil
            }
            for d in dirs {
                let p = (d as NSString).appendingPathComponent(name)
                if FileManager.default.isExecutableFile(atPath: p) { return URL(fileURLWithPath: p) }
            }
            return nil
        }
        return OnlineTools(ytDlp: find("yt-dlp", override: "BM_YTDLP"),
                           ffmpeg: find("ffmpeg", override: "BM_FFMPEG"),
                           node: find("node", override: "BM_NODE"))
    }

    static func searchDirectories(environment: [String: String]) -> [String] {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        var dirs = (environment["PATH"] ?? "").split(separator: ":").map(String.init)
        dirs += ["/opt/homebrew/bin", "/usr/local/bin", "\(home)/.local/bin", "\(home)/bin"]
        // pip : /Library/Frameworks/Python.framework/Versions/3.x/bin et ~/Library/Python/3.x/bin
        for base in ["/Library/Frameworks/Python.framework/Versions", "\(home)/Library/Python"] {
            let versions = (try? FileManager.default.contentsOfDirectory(atPath: base)) ?? []
            for v in versions.sorted(by: { $0.compare($1, options: .numeric) == .orderedDescending }) {
                dirs.append("\(base)/\(v)/bin")
            }
        }
        dirs += ["/usr/bin", "/bin"]
        var seen = Set<String>()
        return dirs.filter { seen.insert($0).inserted }
    }
}
