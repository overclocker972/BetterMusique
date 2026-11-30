import Foundation

/// Pochettes intégrées que AVFoundation ne remonte pas :
/// - FLAC : bloc METADATA_BLOCK_PICTURE (type 6), ou champ Vorbis METADATA_BLOCK_PICTURE ;
/// - Ogg Vorbis / Opus : champ METADATA_BLOCK_PICTURE (base64) ou COVERART dans les commentaires.
enum EmbeddedPicture {
    static let handledExtensions: Set<String> = ["flac", "ogg", "oga", "opus"]
    private static let maxBlock = 32 * 1024 * 1024

    static func handles(_ url: URL) -> Bool { handledExtensions.contains(url.pathExtension.lowercased()) }

    /// Données de l'image (JPEG/PNG…) ou nil.
    static func extract(from url: URL) -> Data? {
        guard let handle = try? FileHandle(forReadingFrom: url) else { return nil }
        defer { try? handle.close() }
        guard let magic = try? handle.read(upToCount: 4), magic.count == 4 else { return nil }
        if magic == Data("fLaC".utf8) { return flac(handle) }
        if magic.prefix(3) == Data("ID3".utf8) {
            // FLAC précédé d'un tag ID3v2 : on le saute.
            guard let rest = try? handle.read(upToCount: 6), rest.count == 6 else { return nil }
            let b = [UInt8](rest)
            let size = (Int(b[2] & 0x7F) << 21) | (Int(b[3] & 0x7F) << 14) | (Int(b[4] & 0x7F) << 7) | Int(b[5] & 0x7F)
            let footer = (b[1] & 0x10) != 0 ? 10 : 0
            try? handle.seek(toOffset: UInt64(10 + size + footer))
            guard let m = try? handle.read(upToCount: 4), m == Data("fLaC".utf8) else { return nil }
            return flac(handle)
        }
        if magic == Data("OggS".utf8) {
            try? handle.seek(toOffset: 0)
            return ogg(handle)
        }
        return nil
    }

    // MARK: - FLAC

    private static func flac(_ handle: FileHandle) -> Data? {
        var fromComments: Data?
        for _ in 0..<128 {
            guard let header = try? handle.read(upToCount: 4), header.count == 4 else { return fromComments }
            let h = [UInt8](header)
            let isLast = h[0] & 0x80 != 0
            let type = h[0] & 0x7F
            let length = Int(h[1]) << 16 | Int(h[2]) << 8 | Int(h[3])
            if type == 6 || (type == 4 && fromComments == nil) {
                guard length <= maxBlock, let block = try? handle.read(upToCount: length), block.count == length else { return fromComments }
                if type == 6, let pic = parsePictureBlock(block) { return pic }
                if type == 4 { fromComments = pictureFromComments(block, offset: 0) }
            } else {
                guard let pos = try? handle.offset() else { return fromComments }
                try? handle.seek(toOffset: pos + UInt64(length))
            }
            if isLast { break }
        }
        return fromComments
    }

    /// Structure METADATA_BLOCK_PICTURE (entiers big-endian).
    static func parsePictureBlock(_ data: Data) -> Data? {
        var r = ByteReader(data)
        guard r.u32BE() != nil,
              let mimeLen = r.u32BE(), r.skip(Int(mimeLen)),
              let descLen = r.u32BE(), r.skip(Int(descLen)),
              r.skip(16),
              let dataLen = r.u32BE(), dataLen > 0,
              let bytes = r.bytes(Int(dataLen)) else { return nil }
        return bytes
    }

    // MARK: - Ogg

    private static func ogg(_ handle: FileHandle) -> Data? {
        // Reconstitue les deux premiers paquets du premier flux logique (identification + commentaires).
        var packets: [Data] = []
        var current = Data()
        var serial: UInt32?
        var total = 0
        while packets.count < 2 {
            guard let header = try? handle.read(upToCount: 27), header.count == 27,
                  header.prefix(4) == Data("OggS".utf8) else { return nil }
            let h = [UInt8](header)
            let pageSerial = UInt32(h[14]) | UInt32(h[15]) << 8 | UInt32(h[16]) << 16 | UInt32(h[17]) << 24
            let segCount = Int(h[26])
            guard let table = try? handle.read(upToCount: segCount), table.count == segCount else { return nil }
            let bodyLen = table.reduce(0) { $0 + Int($1) }
            guard let body = try? handle.read(upToCount: bodyLen), body.count == bodyLen else { return nil }
            total += bodyLen
            if total > maxBlock { return nil }
            if serial == nil { serial = pageSerial }
            guard pageSerial == serial else { continue }
            var offset = 0
            for lace in table {
                current.append(body.subdata(in: offset..<(offset + Int(lace))))
                offset += Int(lace)
                if lace < 255 {
                    packets.append(current)
                    current = Data()
                    if packets.count == 2 { break }
                }
            }
        }
        let comments = packets[1]
        if comments.starts(with: [0x03] + Array("vorbis".utf8)) { return pictureFromComments(comments, offset: 7) }
        if comments.starts(with: Array("OpusTags".utf8)) { return pictureFromComments(comments, offset: 8) }
        return nil
    }

    // MARK: - Commentaires Vorbis (entiers little-endian)

    static func pictureFromComments(_ data: Data, offset: Int) -> Data? {
        var r = ByteReader(data)
        guard r.skip(offset), let vendorLen = r.u32LE(), r.skip(Int(vendorLen)), let count = r.u32LE() else { return nil }
        var coverArt: Data?
        for _ in 0..<min(Int(count), 10_000) {
            guard let len = r.u32LE(), let entry = r.bytes(Int(len)) else { break }
            guard let eq = entry.firstIndex(of: UInt8(ascii: "=")) else { continue }
            let key = String(decoding: entry[entry.startIndex..<eq], as: UTF8.self).uppercased()
            let value = entry[(eq + 1)...]
            if key == "METADATA_BLOCK_PICTURE",
               let raw = Data(base64Encoded: Data(value), options: .ignoreUnknownCharacters),
               let pic = parsePictureBlock(raw) {
                return pic
            }
            if key == "COVERART", coverArt == nil {
                coverArt = Data(base64Encoded: Data(value), options: .ignoreUnknownCharacters)
            }
        }
        return coverArt
    }
}

/// Petit lecteur d'octets borné (jamais de lecture hors limites).
struct ByteReader {
    private let data: Data
    private var pos: Int

    init(_ data: Data) {
        self.data = data
        pos = data.startIndex
    }

    mutating func skip(_ n: Int) -> Bool {
        guard n >= 0, pos + n <= data.endIndex else { return false }
        pos += n
        return true
    }

    mutating func bytes(_ n: Int) -> Data? {
        guard n >= 0, pos + n <= data.endIndex else { return nil }
        defer { pos += n }
        return data.subdata(in: pos..<(pos + n))
    }

    mutating func u32BE() -> UInt32? {
        guard let b = bytes(4) else { return nil }
        return b.reduce(0) { $0 << 8 | UInt32($1) }
    }

    mutating func u32LE() -> UInt32? {
        guard let b = bytes(4) else { return nil }
        return b.reversed().reduce(0) { $0 << 8 | UInt32($1) }
    }
}
