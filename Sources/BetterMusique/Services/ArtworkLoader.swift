import CoreGraphics
import Foundation
import ImageIO
import Synchronization

final class ImageBox: @unchecked Sendable {
    let image: CGImage
    init(_ image: CGImage) { self.image = image }
}

/// Tailles standard des pochettes : peu de variantes en cache, donc plus de réutilisation.
enum ArtworkSize: Int, Sendable {
    /// listes de morceaux, mini-lecteur
    case small = 128
    /// cartes (albums, playlists, accueil), en-têtes
    case medium = 512
    /// grande pochette du lecteur plein écran (affichée jusqu'à ~440 pt en Retina)
    case large = 1024

    static func forPixels(_ px: Int) -> ArtworkSize {
        px <= 128 ? .small : (px <= 512 ? .medium : .large)
    }
}

/// Chargement + cache des pochettes (intégrée → cover.jpg/folder.jpg → nil = placeholder).
///
/// - clé = chemin + date de modification + taille du fichier : une pochette modifiée est relue ;
/// - aucun « nil » n'est mémorisé : un fichier encore en téléchargement aura sa pochette plus tard ;
/// - coût en octets, plafond ~150 Mo.
final class ArtworkLoader: Sendable {
    static let shared = ArtworkLoader()
    static let costLimit = 150 * 1024 * 1024

    private let cache: Mutex<NSCache<NSString, ImageBox>>
    /// Dossier → image de dossier trouvée (ou absence), mémorisé 30 s seulement.
    private let folderLookups = Mutex<[String: (url: URL?, at: Date)]>([:])
    private let rootURL = Mutex<URL?>(nil)
    private static let folderNames = ["cover.jpg", "cover.jpeg", "cover.png", "folder.jpg", "folder.jpeg", "folder.png", "front.jpg", "album.jpg"]
    private static let imageExtensions: Set<String> = ["jpg", "jpeg", "png", "webp"]

    private init() {
        let c = NSCache<NSString, ImageBox>()
        c.totalCostLimit = Self.costLimit
        cache = Mutex(c)
    }

    func setRoot(_ url: URL?) {
        rootURL.withLock { $0 = url }
        clear()
    }

    func clear() {
        cache.withLock { $0.removeAllObjects() }
        folderLookups.withLock { $0.removeAll() }
    }

    private func cached(_ key: String) -> CGImage? { cache.withLock { $0.object(forKey: key as NSString)?.image } }

    private func store(_ image: CGImage, _ key: String) {
        let cost = image.bytesPerRow * image.height
        cache.withLock { $0.setObject(ImageBox(image), forKey: key as NSString, cost: cost) }
    }

    static func key(for track: Track, size: ArtworkSize) -> String {
        "t:\(track.path)#\(Int(track.modified.timeIntervalSince1970))#\(track.fileSize)#\(size.rawValue)"
    }

    func image(for track: Track, maxPixel: Int) async -> CGImage? {
        await image(for: track, size: .forPixels(maxPixel))
    }

    func image(for track: Track, size: ArtworkSize) async -> CGImage? {
        guard let root = rootURL.withLock({ $0 }) else { return nil }
        let key = Self.key(for: track, size: size)
        if let img = cached(key) { return img }

        var image: CGImage?
        if track.hasEmbeddedArtwork, let data = await MetadataReader.embeddedArtwork(url: track.url(in: root)) {
            image = Self.downsample(data: data, maxPixel: size.rawValue)
        }
        if image == nil { image = folderCover(directory: track.directory, root: root, size: size) }
        if let image { store(image, key) }
        return image
    }

    func image(atPath path: String, maxPixel: Int) async -> CGImage? {
        let size = ArtworkSize.forPixels(maxPixel)
        let mtime = (try? FileManager.default.attributesOfItem(atPath: path))?[.modificationDate] as? Date
        let key = "p:\(path)#\(Int(mtime?.timeIntervalSince1970 ?? 0))#\(size.rawValue)"
        if let img = cached(key) { return img }
        guard let image = Self.downsample(url: URL(fileURLWithPath: path), maxPixel: size.rawValue) else { return nil }
        store(image, key)
        return image
    }

    func artistImagePath(name: String) -> String? {
        guard let root = rootURL.withLock({ $0 }) else { return nil }
        let dir = root.appendingPathComponent(".metadata/ArtistImage", isDirectory: true)
        for ext in ["jpg", "jpeg", "png"] {
            let p = dir.appendingPathComponent("\(name).\(ext)").path
            if FileManager.default.fileExists(atPath: p) { return p }
        }
        return nil
    }

    private func folderImageURL(directory: String, root: URL) -> URL? {
        if let hit = folderLookups.withLock({ $0[directory] }), Date().timeIntervalSince(hit.at) < 30 { return hit.url }
        let dirURL = directory.isEmpty ? root : root.appendingPathComponent(directory, isDirectory: true)
        let fm = FileManager.default
        var found: URL?
        for name in Self.folderNames {
            let url = dirURL.appendingPathComponent(name)
            if fm.fileExists(atPath: url.path) { found = url; break }
        }
        if found == nil, !directory.isEmpty,
           let files = try? fm.contentsOfDirectory(atPath: dirURL.path),
           let first = files.sorted().first(where: { !$0.hasPrefix(".") && Self.imageExtensions.contains(($0 as NSString).pathExtension.lowercased()) }) {
            found = dirURL.appendingPathComponent(first)
        }
        folderLookups.withLock { $0[directory] = (found, Date()) }
        return found
    }

    private func folderCover(directory: String, root: URL, size: ArtworkSize) -> CGImage? {
        guard let url = folderImageURL(directory: directory, root: root) else { return nil }
        let mtime = (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date
        let key = "d:\(url.path)#\(Int(mtime?.timeIntervalSince1970 ?? 0))#\(size.rawValue)"
        if let img = cached(key) { return img }
        guard let image = Self.downsample(url: url, maxPixel: size.rawValue) else { return nil }
        store(image, key)
        return image
    }

    private static func thumbnail(_ source: CGImageSource, maxPixel: Int) -> CGImage? {
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceThumbnailMaxPixelSize: maxPixel
        ]
        return CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary)
    }

    static func downsample(data: Data, maxPixel: Int) -> CGImage? {
        guard let src = CGImageSourceCreateWithData(data as CFData, nil) else { return nil }
        return thumbnail(src, maxPixel: maxPixel)
    }

    static func downsample(url: URL, maxPixel: Int) -> CGImage? {
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        return thumbnail(src, maxPixel: maxPixel)
    }
}
