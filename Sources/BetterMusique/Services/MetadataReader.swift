import AVFoundation
import Foundation

struct FileStamp: Sendable {
    let path: String
    let size: Int64
    let modified: Date
    let created: Date
}

/// Lecture des tags (ID3, iTunes, Vorbis…) via AVFoundation, avec repli sur le nom de fichier.
enum MetadataReader {
    static let audioExtensions: Set<String> = ["mp3", "m4a", "flac", "ogg", "opus", "aac", "wav", "aif", "aiff", "alac", "m4b"]

    private static func allItems(_ asset: AVURLAsset) async -> [AVMetadataItem] {
        var items: [AVMetadataItem] = []
        if let formats = try? await asset.load(.availableMetadataFormats) {
            for format in formats {
                if let list = try? await asset.loadMetadata(for: format) { items += list }
            }
        }
        if items.isEmpty, let common = try? await asset.load(.commonMetadata) { items = common }
        return items
    }

    static func read(stamp: FileStamp, root: URL, dateAdded: Date) async -> Track {
        let url = root.appendingPathComponent(stamp.path, isDirectory: false)
        let asset = AVURLAsset(url: url)

        var title: String?, artist: String?, album: String?, albumArtist: String?, genre: String?
        var year: Int?, trackNo: Int?, discNo: Int?
        var hasArt = false

        for item in await allItems(asset) {
            let key = item.commonKey
            let ident = item.identifier
            let raw = (ident?.rawValue ?? "").lowercased()

            if key == .commonKeyArtwork || ident == .id3MetadataAttachedPicture || ident == .iTunesMetadataCoverArt {
                hasArt = true
                continue
            }
            if ident == .id3MetadataUnsynchronizedLyric || ident == .iTunesMetadataLyrics || raw.contains("lyrics") { continue }

            if ident == .iTunesMetadataTrackNumber || ident == .iTunesMetadataDiscNumber {
                if let data = try? await item.load(.dataValue), data.count >= 4 {
                    let bytes = [UInt8](data)
                    let n = Int(bytes[2]) << 8 | Int(bytes[3])
                    if n > 0 {
                        if ident == .iTunesMetadataTrackNumber { trackNo = trackNo ?? n } else { discNo = discNo ?? n }
                    }
                }
                continue
            }

            guard let s = try? await item.load(.stringValue) else { continue }
            let v = s.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !v.isEmpty else { continue }

            if key == .commonKeyTitle || raw.hasSuffix("/title") {
                title = title ?? v
            } else if key == .commonKeyArtist || raw.hasSuffix("/artist") {
                artist = artist ?? v
            } else if key == .commonKeyAlbumName || raw.hasSuffix("/album") {
                album = album ?? v
            } else if ident == .id3MetadataBand || ident == .iTunesMetadataAlbumArtist
                        || raw.hasSuffix("/albumartist") || raw.hasSuffix("/album artist") || raw.hasSuffix("/album_artist") {
                albumArtist = albumArtist ?? v
            } else if ident == .id3MetadataTrackNumber || raw.hasSuffix("/tracknumber") {
                trackNo = trackNo ?? leadingInt(v)
            } else if ident == .id3MetadataPartOfASet || raw.hasSuffix("/discnumber") {
                discNo = discNo ?? leadingInt(v)
            } else if ident == .id3MetadataRecordingTime || ident == .id3MetadataYear || ident == .id3MetadataOriginalReleaseTime
                        || ident == .iTunesMetadataReleaseDate || key == .commonKeyCreationDate
                        || raw.hasSuffix("/date") || raw.hasSuffix("/year") {
                year = year ?? yearValue(v)
            } else if key == .commonKeyType || ident == .id3MetadataContentType || ident == .iTunesMetadataUserGenre || raw.hasSuffix("/genre") {
                if !(v.hasPrefix("(") && v.hasSuffix(")")) { genre = genre ?? v }
            }
        }

        if !hasArt, EmbeddedPicture.handles(url) {
            hasArt = await Task.detached(priority: .utility) { EmbeddedPicture.extract(from: url) != nil }.value
        }

        var duration = 0.0
        if let d = try? await asset.load(.duration), d.isNumeric, d.seconds.isFinite { duration = d.seconds }

        // Repli : « Artiste - Titre » et structure Artiste/Album/
        let fileName = ((stamp.path as NSString).lastPathComponent as NSString).deletingPathExtension
        var fnArtist: String?
        var fnTitle = fileName
        if let r = fileName.range(of: " - ") {
            fnArtist = String(fileName[..<r.lowerBound]).trimmingCharacters(in: .whitespaces)
            fnTitle = String(fileName[r.upperBound...]).trimmingCharacters(in: .whitespaces)
        }
        let dirComponents = (stamp.path as NSString).deletingLastPathComponent
            .split(separator: "/").map(String.init)
        let folderAlbum = dirComponents.last
        let folderArtist = dirComponents.count >= 2 ? dirComponents[dirComponents.count - 2] : nil

        let finalArtist = displayArtist(artist ?? fnArtist ?? folderArtist ?? "Artiste inconnu")
        let finalAlbumArtist = displayArtist(albumArtist ?? primaryArtist(finalArtist))

        return Track(
            path: stamp.path,
            title: title ?? fnTitle,
            artist: finalArtist,
            album: album ?? folderAlbum ?? "Sans album",
            albumArtist: finalAlbumArtist,
            year: year,
            trackNumber: trackNo,
            discNumber: discNo,
            genre: genre,
            duration: duration,
            hasEmbeddedArtwork: hasArt,
            fileSize: stamp.size,
            modified: stamp.modified,
            dateAdded: dateAdded
        )
    }

    static func embeddedLyrics(url: URL) async -> String? {
        let asset = AVURLAsset(url: url)
        for item in await allItems(asset) {
            let ident = item.identifier
            let raw = (ident?.rawValue ?? "").lowercased()
            if ident == .id3MetadataUnsynchronizedLyric || ident == .iTunesMetadataLyrics || raw.contains("lyrics") || raw.hasSuffix("/uslt") {
                if let s = try? await item.load(.stringValue), !s.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    return s
                }
            }
        }
        return nil
    }

    static func embeddedArtwork(url: URL) async -> Data? {
        if EmbeddedPicture.handles(url), let data = EmbeddedPicture.extract(from: url) { return data }
        let asset = AVURLAsset(url: url)
        for item in await allItems(asset) {
            if item.commonKey == .commonKeyArtwork || item.identifier == .id3MetadataAttachedPicture || item.identifier == .iTunesMetadataCoverArt {
                if let data = try? await item.load(.dataValue), !data.isEmpty { return data }
            }
        }
        return nil
    }

    // MARK: - Helpers

    static func displayArtist(_ s: String) -> String {
        s.replacingOccurrences(of: " ; ", with: ", ")
            .replacingOccurrences(of: "; ", with: ", ")
            .replacingOccurrences(of: ";", with: ", ")
    }

    static func primaryArtist(_ s: String) -> String {
        let first = s.components(separatedBy: CharacterSet(charactersIn: ";,")).first ?? s
        let trimmed = first.trimmingCharacters(in: .whitespaces)
        return trimmed.isEmpty ? s : trimmed
    }

    private static func leadingInt(_ s: String) -> Int? {
        let digits = s.prefix { $0.isNumber }
        return Int(digits).flatMap { $0 > 0 ? $0 : nil }
    }

    private static func yearValue(_ s: String) -> Int? {
        let digits = s.prefix(4)
        guard digits.count == 4, let y = Int(digits), y > 1000 else { return nil }
        return y
    }
}

/// Résultat d'une énumération du dossier musique.
enum ScanResult: Sendable {
    /// `complete == false` : certains sous-dossiers n'ont pas pu être lus → on ne retire rien.
    case success([String: FileStamp], complete: Bool)
    case missing
    case denied
}

/// Énumération récursive du dossier musique.
enum LibraryScanner {
    static func normalize(_ path: String) -> String { path.precomposedStringWithCanonicalMapping }

    /// État du dossier racine sans l'énumérer.
    static func check(root: URL) -> ScanResult? {
        let fm = FileManager.default
        let path = root.standardizedFileURL.path
        var isDir: ObjCBool = false
        guard fm.fileExists(atPath: path, isDirectory: &isDir), isDir.boolValue else { return .missing }
        do {
            _ = try fm.contentsOfDirectory(atPath: path)
            return nil
        } catch {
            let ns = error as NSError
            if ns.domain == NSCocoaErrorDomain && ns.code == NSFileReadNoSuchFileError { return .missing }
            return .denied
        }
    }

    static func enumerate(root: URL) -> ScanResult {
        if let problem = check(root: root) { return problem }
        let fm = FileManager.default
        let rootPath = root.standardizedFileURL.path
        let keys: [URLResourceKey] = [.isRegularFileKey, .fileSizeKey, .contentModificationDateKey, .creationDateKey]
        let errors = ErrorFlag()
        guard let enumerator = fm.enumerator(
            at: URL(fileURLWithPath: rootPath, isDirectory: true),
            includingPropertiesForKeys: keys,
            options: [.skipsHiddenFiles, .skipsPackageDescendants],
            errorHandler: { _, _ in errors.set(); return true }
        ) else { return .denied }

        let prefix = rootPath.hasSuffix("/") ? rootPath : rootPath + "/"
        var result: [String: FileStamp] = [:]
        while let url = enumerator.nextObject() as? URL {
            guard MetadataReader.audioExtensions.contains(url.pathExtension.lowercased()) else { continue }
            guard let values = try? url.resourceValues(forKeys: Set(keys)), values.isRegularFile == true else { continue }
            let full = url.standardizedFileURL.path
            guard full.hasPrefix(prefix) else { continue }
            let rel = normalize(String(full.dropFirst(prefix.count)))
            result[rel] = FileStamp(
                path: rel,
                size: Int64(values.fileSize ?? 0),
                modified: values.contentModificationDate ?? .distantPast,
                created: values.creationDate ?? values.contentModificationDate ?? Date()
            )
        }
        // Le dossier a pu disparaître pendant l'énumération (disque débranché).
        if let problem = check(root: root) { return problem }
        return .success(result, complete: !errors.isSet)
    }
}

private final class ErrorFlag: @unchecked Sendable {
    private let lock = NSLock()
    private var value = false
    func set() { lock.lock(); value = true; lock.unlock() }
    var isSet: Bool { lock.lock(); defer { lock.unlock() }; return value }
}
