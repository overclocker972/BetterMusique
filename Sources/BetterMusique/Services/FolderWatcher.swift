import CoreServices
import Foundation

/// Un événement FSEvents : chemin + drapeaux.
struct FolderEvent: Sendable {
    let path: String
    let flags: FSEventStreamEventFlags

    func has(_ flag: Int) -> Bool { flags & FSEventStreamEventFlags(flag) != 0 }

    /// Le dossier surveillé lui-même a été renommé, déplacé ou supprimé.
    var rootChanged: Bool { has(kFSEventStreamEventFlagRootChanged) }
    /// Un volume a été démonté (disque débranché).
    var unmounted: Bool { has(kFSEventStreamEventFlagUnmount) }
    /// FSEvents a perdu des événements : il faut tout réanalyser.
    var mustRescan: Bool {
        has(kFSEventStreamEventFlagMustScanSubDirs) || has(kFSEventStreamEventFlagKernelDropped)
            || has(kFSEventStreamEventFlagUserDropped)
    }
}

/// Surveillance récursive d'un dossier via FSEvents.
///
/// Gestion mémoire : le flux garde une référence forte sur le watcher (callbacks retain/release
/// du contexte). `stop()` invalide puis libère le flux, ce qui relâche le watcher.
/// Un watcher arrêté ne peut pas redémarrer : on en crée un nouveau.
final class FolderWatcher: @unchecked Sendable {
    private let lock = NSLock()
    private var stream: FSEventStreamRef?
    private var stopped = false
    let path: String
    private let handler: @Sendable ([FolderEvent]) -> Void

    init(path: String, handler: @escaping @Sendable ([FolderEvent]) -> Void) {
        self.path = path
        self.handler = handler
    }

    @discardableResult
    func start() -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard stream == nil, !stopped else { return stream != nil }
        var context = FSEventStreamContext(
            version: 0,
            info: Unmanaged.passUnretained(self).toOpaque(),
            retain: { info in
                guard let info else { return nil }
                _ = Unmanaged<FolderWatcher>.fromOpaque(info).retain()
                return info
            },
            release: { info in
                guard let info else { return }
                Unmanaged<FolderWatcher>.fromOpaque(info).release()
            },
            copyDescription: nil
        )
        let callback: FSEventStreamCallback = { _, info, count, eventPaths, eventFlags, _ in
            guard let info else { return }
            let watcher = Unmanaged<FolderWatcher>.fromOpaque(info).takeUnretainedValue()
            let array = Unmanaged<CFArray>.fromOpaque(eventPaths).takeUnretainedValue()
            let paths = (array as? [String]) ?? []
            var events: [FolderEvent] = []
            events.reserveCapacity(count)
            for i in 0..<min(count, paths.count) {
                events.append(FolderEvent(path: paths[i], flags: eventFlags[i]))
            }
            watcher.deliver(events)
        }
        let flags = UInt32(kFSEventStreamCreateFlagFileEvents | kFSEventStreamCreateFlagUseCFTypes
                           | kFSEventStreamCreateFlagWatchRoot | kFSEventStreamCreateFlagNoDefer)
        guard let s = FSEventStreamCreate(
            kCFAllocatorDefault, callback, &context,
            [path] as CFArray,
            FSEventStreamEventId(kFSEventStreamEventIdSinceNow),
            0.4, flags
        ) else { return false }
        FSEventStreamSetDispatchQueue(s, DispatchQueue.main)
        guard FSEventStreamStart(s) else {
            FSEventStreamInvalidate(s)
            FSEventStreamRelease(s)
            return false
        }
        stream = s
        return true
    }

    private func deliver(_ events: [FolderEvent]) {
        lock.lock()
        let active = !stopped
        lock.unlock()
        if active { handler(events) }
    }

    func stop() {
        lock.lock()
        stopped = true
        let s = stream
        stream = nil
        lock.unlock()
        guard let s else { return }
        FSEventStreamStop(s)
        FSEventStreamInvalidate(s)
        FSEventStreamRelease(s)   // relâche aussi la référence que le flux gardait sur ce watcher
    }

    var isRunning: Bool {
        lock.lock(); defer { lock.unlock() }
        return stream != nil
    }
}
