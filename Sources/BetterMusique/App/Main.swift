import Foundation

@main
@MainActor
enum Main {
    static func main() {
        let args = CommandLine.arguments
        if let i = args.firstIndex(of: "--selftest") {
            let root = i + 1 < args.count ? args[i + 1] : "~/Documents/Musique"
            // Sécurité : l'auto-test n'utilise jamais les vraies données de l'app.
            if (ProcessInfo.processInfo.environment["BM_SUPPORT_DIR"] ?? "").isEmpty {
                let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("bm-selftest-data-\(getpid())").path
                setenv("BM_SUPPORT_DIR", tmp, 1)
            }
            SelfTest.run(rootPath: root)
        } else {
            BetterMusiqueApp.main()
        }
    }
}
