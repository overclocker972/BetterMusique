import Foundation
@testable import BetterMusique

/// Dossier temporaire supprimé à la fin du test.
final class TempDir {
    let url: URL
    init(_ name: String = "bm") {
        url = TempDir.base.appendingPathComponent("\(name)-\(UUID().uuidString.prefix(8))", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    }
    deinit { try? FileManager.default.removeItem(at: url) }

    /// Avec scripts/test.sh : sous BM_SUPPORT_DIR (effacé à la fin, même si une écriture tardive
    /// recrée un dossier) ; sinon dans le dossier temporaire de macOS.
    static let base: URL = {
        if let s = ProcessInfo.processInfo.environment["BM_SUPPORT_DIR"], !s.isEmpty {
            let u = URL(fileURLWithPath: s, isDirectory: true).appendingPathComponent("tmp", isDirectory: true)
            try? FileManager.default.createDirectory(at: u, withIntermediateDirectories: true)
            return u
        }
        return FileManager.default.temporaryDirectory
    }()

    func file(_ rel: String) -> URL { url.appendingPathComponent(rel) }

    @discardableResult
    func write(_ rel: String, _ data: Data) -> URL {
        let u = file(rel)
        try? FileManager.default.createDirectory(at: u.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: u)
        return u
    }

    @discardableResult
    func write(_ rel: String, text: String) -> URL { write(rel, Data(text.utf8)) }
}

enum Fixtures {
    /// WAV PCM 16 bits mono 8 kHz (silence), lisible par AVFoundation.
    static func wav(seconds: Double) -> Data {
        let rate = 8000, samples = Int(Double(rate) * seconds)
        let dataSize = samples * 2
        var d = Data()
        func u32(_ v: Int) { var x = UInt32(v).littleEndian; d.append(Data(bytes: &x, count: 4)) }
        func u16(_ v: Int) { var x = UInt16(v).littleEndian; d.append(Data(bytes: &x, count: 2)) }
        d.append(Data("RIFF".utf8)); u32(36 + dataSize); d.append(Data("WAVE".utf8))
        d.append(Data("fmt ".utf8)); u32(16); u16(1); u16(1); u32(rate); u32(rate * 2); u16(2); u16(16)
        d.append(Data("data".utf8)); u32(dataSize)
        d.append(Data(count: dataSize))
        return d
    }

    /// Fichier audio « ancien » (date de modif dans le passé) pour passer le contrôle de stabilité.
    @discardableResult
    static func addTrack(_ dir: TempDir, _ rel: String, seconds: Double = 3) -> URL {
        let u = dir.write(rel, wav(seconds: seconds))
        try? FileManager.default.setAttributes([.modificationDate: Date().addingTimeInterval(-60)], ofItemAtPath: u.path)
        return u
    }

    static func be32(_ v: Int) -> Data { var x = UInt32(v).bigEndian; return Data(bytes: &x, count: 4) }
    static func le32(_ v: Int) -> Data { var x = UInt32(v).littleEndian; return Data(bytes: &x, count: 4) }

    static let png1x1 = Data(base64Encoded: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")!

    /// Structure METADATA_BLOCK_PICTURE.
    static func pictureBlock(_ image: Data) -> Data {
        var d = Data()
        d += be32(3)                                   // couverture avant
        let mime = Data("image/png".utf8); d += be32(mime.count) + mime
        let desc = Data("cover".utf8); d += be32(desc.count) + desc
        d += be32(1) + be32(1) + be32(32) + be32(0)
        d += be32(image.count) + image
        return d
    }

    static func vorbisComments(_ entries: [String]) -> Data {
        var d = Data()
        let vendor = Data("test".utf8)
        d += le32(vendor.count) + vendor + le32(entries.count)
        for e in entries { let b = Data(e.utf8); d += le32(b.count) + b }
        return d
    }

    static func flac(blocks: [(type: UInt8, data: Data)]) -> Data {
        var d = Data("fLaC".utf8)
        for (i, b) in blocks.enumerated() {
            let last: UInt8 = i == blocks.count - 1 ? 0x80 : 0
            d.append(last | b.type)
            d.append(UInt8((b.data.count >> 16) & 0xFF)); d.append(UInt8((b.data.count >> 8) & 0xFF)); d.append(UInt8(b.data.count & 0xFF))
            d += b.data
        }
        return d
    }

    /// Pages Ogg (≤ 255 segments par page, paquets longs répartis sur plusieurs pages ; CRC non vérifié).
    static func ogg(packets: [Data]) -> Data {
        var d = Data()
        var seq = 0
        for p in packets {
            var lacing: [UInt8] = Array(repeating: 255, count: p.count / 255)
            lacing.append(UInt8(p.count % 255))
            var offset = 0
            var first = true
            while !lacing.isEmpty {
                let chunk = Array(lacing.prefix(255))
                lacing.removeFirst(chunk.count)
                let size = chunk.reduce(0) { $0 + Int($1) }
                d += Data("OggS".utf8)
                d.append(0)
                d.append((seq == 0 ? 2 : 0) | (first ? 0 : 1))   // début de flux / suite de paquet
                d += Data(count: 8)
                d += le32(1234) + le32(seq) + le32(0)
                d.append(UInt8(chunk.count))
                d += Data(chunk)
                d += p.subdata(in: offset..<(offset + size))
                offset += size
                first = false
                seq += 1
            }
        }
        return d
    }
}

extension Data {
    static func + (a: Data, b: Data) -> Data { var c = a; c.append(b); return c }
    static func += (a: inout Data, b: Data) { a.append(b) }
}
