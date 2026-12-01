// Génère une bibliothèque de DÉMO 100 % libre de droits (artistes fictifs, sons synthétisés,
// pochettes en dégradé générées, paroles originales) pour tester l'app ou faire des captures.
//
//   swift scripts/make-demo-library.swift <dossier-de-sortie>
//
// Puis : BM_MUSIC_DIR=<dossier> BM_SUPPORT_DIR=$(mktemp -d) open -n build/BetterMusique.app
// (ou lancer directement build/BetterMusique.app/Contents/MacOS/BetterMusique avec ces variables ;
// BM_DEBUG_SNAPSHOTS=<dossier> BM_DEBUG_SHOWCASE=1 BM_MUTE=1 en plus refait les captures du README ;
// deux morceaux ont un clip « -video.mp4 » pour tester le fond « Clip vidéo »)
import AVFoundation
import AppKit
import Foundation

let args = CommandLine.arguments
guard args.count > 1 else { print("usage: make-demo-library.swift <dossier>"); exit(2) }
let root = URL(fileURLWithPath: (args[1] as NSString).expandingTildeInPath, isDirectory: true)
let fm = FileManager.default
try fm.createDirectory(at: root, withIntermediateDirectories: true)

struct Album { let artist: String; let title: String; let year: Int; let colors: (NSColor, NSColor); let tracks: [String]; let base: Double }

let albums: [Album] = [
    Album(artist: "Nova Tides", title: "Glass Horizons", year: 2025,
          colors: (NSColor(red: 0.10, green: 0.45, blue: 0.95, alpha: 1), NSColor(red: 0.75, green: 0.20, blue: 0.85, alpha: 1)),
          tracks: ["Northern Lights", "Paper Planes", "Slow Motion City", "Afterglow"], base: 220),
    Album(artist: "Mira Solène", title: "Sel & Soleil", year: 2024,
          colors: (NSColor(red: 1.00, green: 0.55, blue: 0.20, alpha: 1), NSColor(red: 0.95, green: 0.25, blue: 0.40, alpha: 1)),
          tracks: ["Marée basse", "Les heures dorées", "Carte postale"], base: 262),
    Album(artist: "Kairo Lane", title: "Midnight Transit", year: 2026,
          colors: (NSColor(red: 0.05, green: 0.70, blue: 0.60, alpha: 1), NSColor(red: 0.10, green: 0.15, blue: 0.45, alpha: 1)),
          tracks: ["Last Train Home", "Neon Rain", "Empty Platforms", "Sunrise Line"], base: 196),
    Album(artist: "Les Lumières Douces", title: "Aube", year: 2023,
          colors: (NSColor(red: 0.98, green: 0.80, blue: 0.30, alpha: 1), NSColor(red: 0.40, green: 0.75, blue: 0.35, alpha: 1)),
          tracks: ["Premier café", "Jardin d'hiver", "Fenêtre ouverte"], base: 247),
]

func cover(_ a: Album) -> Data {
    let size = 1000
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let rect = NSRect(x: 0, y: 0, width: size, height: size)
    NSGradient(starting: a.colors.0, ending: a.colors.1)!.draw(in: rect, angle: -45)
    for i in 0..<5 {   // quelques cercles translucides
        NSColor(white: 1, alpha: 0.10 + Double(i) * 0.03).setFill()
        let r = Double(160 + i * 70)
        NSBezierPath(ovalIn: NSRect(x: 620 - r / 2 - Double(i * 40), y: 640 - r / 2 - Double(i * 60), width: r, height: r)).fill()
    }
    let style = NSMutableParagraphStyle(); style.alignment = .left
    (a.title as NSString).draw(in: NSRect(x: 70, y: 150, width: 860, height: 140), withAttributes: [
        .font: NSFont.systemFont(ofSize: 92, weight: .heavy), .foregroundColor: NSColor.white, .paragraphStyle: style])
    (a.artist.uppercased() as NSString).draw(in: NSRect(x: 74, y: 90, width: 860, height: 60), withAttributes: [
        .font: NSFont.systemFont(ofSize: 40, weight: .semibold), .foregroundColor: NSColor(white: 1, alpha: 0.85), .kern: 6])
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .jpeg, properties: [.compressionFactor: 0.9])!
}

/// Petit morceau d'ambiance synthétisé (accords doux), écrit en AAC/M4A.
func synthesize(to url: URL, base: Double, seed: Int, seconds: Double) throws {
    let rate = 44100.0
    let format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 2)!
    let tmp = url.deletingPathExtension().appendingPathExtension("tmp.m4a")
    let file = try AVAudioFile(forWriting: tmp, settings: [AVFormatIDKey: kAudioFormatMPEG4AAC, AVSampleRateKey: rate,
                                                          AVNumberOfChannelsKey: 2, AVEncoderBitRateKey: 128_000])
    let progressions: [[Double]] = [[0, 4, 7], [-3, 0, 4], [5, 9, 12], [-5, -1, 2]]
    let chunk = AVAudioFrameCount(rate)
    var t = 0
    for second in 0..<Int(seconds) {
        let buf = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: chunk)!
        buf.frameLength = chunk
        let chord = progressions[(second / 4 + seed) % progressions.count]
        let l = buf.floatChannelData![0], r = buf.floatChannelData![1]
        for i in 0..<Int(chunk) {
            let time = Double(t) / rate
            var v = 0.0
            for (k, semi) in chord.enumerated() {
                let f = base * pow(2, semi / 12)
                v += sin(2 * .pi * f * time + Double(k)) * (0.6 + 0.4 * sin(2 * .pi * 0.2 * time + Double(k)))
            }
            let beat = (time * 2).truncatingRemainder(dividingBy: 1)
            v += sin(2 * .pi * base / 2 * time) * exp(-beat * 6) * 0.8
            let fade = min(1, time / 2, (seconds - time) / 3)
            let s = Float(v * 0.07 * max(0, fade))
            l[i] = s; r[i] = s * 0.95
            t += 1
        }
        try file.write(from: buf)
    }
    _ = file   // fermé à la sortie de portée
}

func tag(_ src: URL, to dst: URL, title: String, album: Album, number: Int, art: Data) async throws {
    let asset = AVURLAsset(url: src)
    guard let export = AVAssetExportSession(asset: asset, presetName: AVAssetExportPresetPassthrough) else { throw CocoaError(.fileWriteUnknown) }
    func item(_ id: AVMetadataIdentifier, _ value: NSCopying & NSObjectProtocol) -> AVMetadataItem {
        let m = AVMutableMetadataItem(); m.identifier = id; m.value = value; return m
    }
    var meta = [
        item(.iTunesMetadataSongName, title as NSString),
        item(.iTunesMetadataArtist, album.artist as NSString),
        item(.iTunesMetadataAlbumArtist, album.artist as NSString),
        item(.iTunesMetadataAlbum, album.title as NSString),
        item(.iTunesMetadataReleaseDate, "\(album.year)" as NSString),
        item(.iTunesMetadataUserGenre, "Démo" as NSString),
    ]
    let cov = AVMutableMetadataItem(); cov.identifier = .iTunesMetadataCoverArt; cov.value = art as NSData; cov.dataType = kCMMetadataBaseDataType_JPEG as String
    meta.append(cov)
    let trk = AVMutableMetadataItem(); trk.identifier = .iTunesMetadataTrackNumber
    trk.value = Data([0, 0, 0, UInt8(number), 0, UInt8(album.tracks.count), 0, 0]) as NSData
    meta.append(trk)
    export.metadata = meta
    try await export.export(to: dst, as: .m4a)
}

/// Clip vidéo de démo (H.264, sans son), nommé comme Downtify : « <morceau>-video.mp4 ».
func writeClip(to url: URL, seconds: Double, colors: (NSColor, NSColor)) throws {
    try? fm.removeItem(at: url)
    let w = 640, h = 360, fps = 24
    let writer = try AVAssetWriter(outputURL: url, fileType: .mp4)
    let input = AVAssetWriterInput(mediaType: .video, outputSettings: [AVVideoCodecKey: AVVideoCodecType.h264, AVVideoWidthKey: w, AVVideoHeightKey: h])
    let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: [
        kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA, kCVPixelBufferWidthKey as String: w, kCVPixelBufferHeightKey as String: h])
    writer.add(input)
    writer.startWriting(); writer.startSession(atSourceTime: .zero)
    let c1 = colors.0.usingColorSpace(.deviceRGB)!, c2 = colors.1.usingColorSpace(.deviceRGB)!
    for f in 0..<Int(seconds * Double(fps)) {
        while !input.isReadyForMoreMediaData { usleep(1000) }
        var pb: CVPixelBuffer?
        CVPixelBufferPoolCreatePixelBuffer(nil, adaptor.pixelBufferPool!, &pb)
        guard let pb else { continue }
        CVPixelBufferLockBaseAddress(pb, [])
        let ctx = CGContext(data: CVPixelBufferGetBaseAddress(pb), width: w, height: h, bitsPerComponent: 8, bytesPerRow: CVPixelBufferGetBytesPerRow(pb),
                            space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)!
        let t = Double(f) / Double(fps)
        let g = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: [c1.cgColor, c2.cgColor] as CFArray, locations: [0, 1])!
        ctx.drawLinearGradient(g, start: CGPoint(x: 0, y: Double(h) * (0.5 + 0.5 * sin(t / 3))), end: CGPoint(x: Double(w), y: 0), options: [])
        for k in 0..<8 {
            let x = Double(w) * (0.5 + 0.42 * sin(t * (0.35 + Double(k) * 0.12) + Double(k)))
            let y = Double(h) * (0.5 + 0.38 * cos(t * (0.3 + Double(k) * 0.1) + Double(k) * 2))
            let r = 26 + 22 * sin(t * 2 + Double(k))
            ctx.setFillColor(CGColor(red: 1, green: 1, blue: 1, alpha: 0.18 + 0.04 * Double(k % 3)))
            ctx.fillEllipse(in: CGRect(x: x - r, y: y - r, width: 2 * r, height: 2 * r))
        }
        CVPixelBufferUnlockBaseAddress(pb, [])
        adaptor.append(pb, withPresentationTime: CMTime(value: CMTimeValue(f), timescale: CMTimeScale(fps)))
    }
    input.markAsFinished()
    let done = DispatchSemaphore(value: 0)
    writer.finishWriting { done.signal() }
    done.wait()
}

let lyrics: [String: [String]] = [
    "Northern Lights": ["Cold air on the window", "We count the stars out loud", "Every light is a promise", "Painted over the clouds",
                        "Northern lights, northern lights", "Hold the night a little longer", "Northern lights, northern lights",
                        "We are brighter, we are stronger", "Snow falls on the rooftops", "Silence like a song",
                        "Follow every colour", "Till the morning comes along"],
    "Marée basse": ["La mer s'en va sans bruit", "Elle laisse des coquillages", "Je marche dans la nuit", "Sur le sable des rivages",
                    "Marée basse, marée basse", "Les vagues reviendront", "Marée basse, le temps passe", "Et nous chanterons"],
    "Last Train Home": ["Ticket in my pocket", "City in the rain", "Lights along the tunnel", "Whisper out your name",
                        "Last train home, last train home", "Carry me through the dark", "Last train home, I'm not alone",
                        "With the city in my heart"],
]

var m3u: [String: [String]] = ["Road Trip": [], "Focus": [], "Soirée tranquille": []]
for (ai, album) in albums.enumerated() {
    let dir = root.appendingPathComponent(album.artist).appendingPathComponent(album.title)
    try fm.createDirectory(at: dir, withIntermediateDirectories: true)
    let art = cover(album)
    try art.write(to: dir.appendingPathComponent("cover.jpg"))
    for (ti, title) in album.tracks.enumerated() {
        let name = "\(album.artist) - \(title)"
        let dst = dir.appendingPathComponent(name + ".m4a")
        try? fm.removeItem(at: dst)
        let raw = dir.appendingPathComponent(name + ".raw.m4a")
        try synthesize(to: raw, base: album.base * (1 + Double(ti) * 0.06), seed: ai + ti, seconds: Double(95 + ti * 17))
        try? fm.removeItem(at: raw)
        try fm.moveItem(at: raw.deletingPathExtension().appendingPathExtension("tmp.m4a"), to: raw)
        try await tag(raw, to: dst, title: title, album: album, number: ti + 1, art: art)
        try fm.removeItem(at: raw)
        if let lines = lyrics[title] {
            var lrc = "[ar:\(album.artist)]\n[ti:\(title)]\n[al:\(album.title)]\n"
            for (i, line) in lines.enumerated() {
                let s = 6 + i * 6
                lrc += String(format: "[%02d:%02d.00]%@\n", s / 60, s % 60, line)
            }
            try lrc.write(to: dir.appendingPathComponent(name + ".lrc"), atomically: true, encoding: .utf8)
        }
        if ["Northern Lights", "Last Train Home"].contains(title) {
            try writeClip(to: dir.appendingPathComponent(name + "-video.mp4"), seconds: Double(95 + ti * 17), colors: album.colors)
        }
        let rel = "../\(album.artist)/\(album.title)/\(name).m4a"
        switch (ai, ti) {
        case (0, _), (2, 0): m3u["Road Trip"]!.append(rel)
        case (2, 1), (3, 1): m3u["Focus"]!.append(rel)
        case (1, 0), (1, 1), (3, 0): m3u["Soirée tranquille"]!.append(rel)
        default: break   // reste dans Général
        }
        print("✓ \(name)")
    }
}
let pl = root.appendingPathComponent("Playlists")
try fm.createDirectory(at: pl, withIntermediateDirectories: true)
for (name, items) in m3u {
    try ("#EXTM3U\n" + items.map { "#EXTINF:-1,\($0)\n\($0)" }.joined(separator: "\n") + "\n")
        .write(to: pl.appendingPathComponent("\(name).m3u"), atomically: true, encoding: .utf8)
}
print("Bibliothèque de démo prête : \(root.path)")
