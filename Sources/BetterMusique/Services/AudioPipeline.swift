import AVFoundation
import Accelerate
import AudioToolbox
import Foundation

// MARK: - Décodage

/// Lit un fichier audio et le convertit au format du moteur (stéréo, float, fréquence de sortie),
/// avec un gain (normalisation) appliqué directement aux échantillons.
protocol AudioDecoder: AnyObject {
    /// Durée en images au format de sortie.
    var lengthFrames: AVAudioFramePosition { get }
    func seek(toFrame frame: AVAudioFramePosition)
    /// nil = fin du fichier.
    func read(maxFrames: AVAudioFrameCount) -> AVAudioPCMBuffer?
    var gainDB: Float { get set }
}

extension AudioDecoder {
    /// Applique le gain (en rampe si le gain vient de changer, pour éviter un clic).
    func applyGain(_ buffer: AVAudioPCMBuffer, from previous: Float, to target: Float) {
        guard previous != 0 || target != 0, let data = buffer.floatChannelData else { return }
        let n = Int(buffer.frameLength)
        let a = powf(10, previous / 20), b = powf(10, target / 20)
        for c in 0..<Int(buffer.format.channelCount) {
            if a == b {
                var g = a
                vDSP_vsmul(data[c], 1, &g, data[c], 1, vDSP_Length(n))
            } else {
                var start = a, step = (b - a) / Float(max(1, n))
                vDSP_vrampmul(data[c], 1, &start, &step, data[c], 1, vDSP_Length(n))
            }
        }
    }
}

/// Décodeur principal : AVAudioFile (+ AVAudioConverter si la fréquence ou le nombre de canaux diffère).
final class FileDecoder: AudioDecoder {
    private let file: AVAudioFile
    private let src: AVAudioFormat
    private let out: AVAudioFormat
    private let converter: AVAudioConverter?
    private let ratio: Double
    private var appliedGain: Float = 0
    private var converterDone = false
    let lengthFrames: AVAudioFramePosition
    var gainDB: Float = 0

    init(url: URL, output: AVAudioFormat) throws {
        file = try AVAudioFile(forReading: url)
        src = file.processingFormat
        out = output
        ratio = output.sampleRate / src.sampleRate
        lengthFrames = AVAudioFramePosition(Double(file.length) * ratio)
        guard src.channelCount > 0, file.length > 0 else { throw CocoaError(.fileReadCorruptFile) }
        if src.sampleRate == output.sampleRate && src.channelCount <= 2 {
            converter = nil
        } else {
            let target = AVAudioFormat(standardFormatWithSampleRate: output.sampleRate, channels: min(2, src.channelCount))!
            guard let c = AVAudioConverter(from: src, to: target) else { throw CocoaError(.fileReadUnsupportedScheme) }
            c.downmix = src.channelCount > 2
            c.sampleRateConverterQuality = AVAudioQuality.high.rawValue
            converter = c
        }
    }

    func seek(toFrame frame: AVAudioFramePosition) {
        file.framePosition = max(0, min(file.length, AVAudioFramePosition(Double(frame) / ratio)))
        converter?.reset()
        converterDone = false
    }

    func read(maxFrames: AVAudioFrameCount) -> AVAudioPCMBuffer? {
        let decoded: AVAudioPCMBuffer?
        if let converter {
            decoded = convert(converter, maxFrames: maxFrames)
        } else {
            guard let buf = AVAudioPCMBuffer(pcmFormat: src, frameCapacity: maxFrames) else { return nil }
            do { try file.read(into: buf, frameCount: maxFrames) } catch { return nil }
            decoded = buf.frameLength > 0 ? buf : nil
        }
        guard let decoded else { return nil }
        let stereo = Self.toStereo(decoded, format: out)
        applyGain(stereo, from: appliedGain, to: gainDB)
        appliedGain = gainDB
        return stereo
    }

    private func convert(_ converter: AVAudioConverter, maxFrames: AVAudioFrameCount) -> AVAudioPCMBuffer? {
        guard !converterDone, let outBuf = AVAudioPCMBuffer(pcmFormat: converter.outputFormat, frameCapacity: maxFrames) else { return nil }
        let inFrames = AVAudioFrameCount(Double(maxFrames) / ratio) + 64
        let file = self.file, src = self.src
        var error: NSError?
        let status = converter.convert(to: outBuf, error: &error) { _, outStatus in
            guard let inBuf = AVAudioPCMBuffer(pcmFormat: src, frameCapacity: inFrames) else {
                outStatus.pointee = .endOfStream; return nil
            }
            do { try file.read(into: inBuf, frameCount: inFrames) } catch { outStatus.pointee = .endOfStream; return nil }
            if inBuf.frameLength == 0 { outStatus.pointee = .endOfStream; return nil }
            outStatus.pointee = .haveData
            return inBuf
        }
        if status == .endOfStream || status == .error { converterDone = true }
        return outBuf.frameLength > 0 ? outBuf : nil
    }

    /// Mono → les deux canaux ; stéréo → tel quel.
    static func toStereo(_ buf: AVAudioPCMBuffer, format: AVAudioFormat) -> AVAudioPCMBuffer {
        if buf.format == format { return buf }
        guard let st = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: buf.frameLength),
              let s = buf.floatChannelData, let d = st.floatChannelData else { return buf }
        st.frameLength = buf.frameLength
        let n = Int(buf.frameLength)
        d[0].update(from: s[0], count: n)
        d[1].update(from: buf.format.channelCount > 1 ? s[1] : s[0], count: n)
        // (même fréquence garantie par l'appelant : convertisseur ou fichier déjà à la bonne fréquence)
        return st
    }
}

/// Repli pour les formats que AVAudioFile ne sait pas ouvrir : AVAssetReader (décode tout ce que lit AVFoundation).
final class AssetDecoder: AudioDecoder {
    private let asset: AVURLAsset
    private let out: AVAudioFormat
    private var reader: AVAssetReader?
    private var output: AVAssetReaderTrackOutput?
    private var appliedGain: Float = 0
    let lengthFrames: AVAudioFramePosition
    var gainDB: Float = 0

    init(url: URL, output: AVAudioFormat) throws {
        asset = AVURLAsset(url: url)
        out = output
        let sem = DispatchSemaphore(value: 0)
        let box = ResultBox()
        let asset = self.asset
        Task.detached {
            box.tracks = (try? await asset.loadTracks(withMediaType: .audio)) ?? []
            box.duration = (try? await asset.load(.duration))?.seconds ?? 0
            sem.signal()
        }
        sem.wait()
        guard !box.tracks.isEmpty, box.duration.isFinite, box.duration > 0 else { throw CocoaError(.fileReadCorruptFile) }
        lengthFrames = AVAudioFramePosition(box.duration * output.sampleRate)
        trackBox = box
        try open(at: 0)
    }

    private final class ResultBox: @unchecked Sendable { var tracks: [AVAssetTrack] = []; var duration: Double = 0 }
    private let trackBox: ResultBox

    private func open(at frame: AVAudioFramePosition) throws {
        reader?.cancelReading()
        let r = try AVAssetReader(asset: asset)
        let settings: [String: Any] = [
            AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: out.sampleRate, AVNumberOfChannelsKey: 2,
            AVLinearPCMBitDepthKey: 32, AVLinearPCMIsFloatKey: true, AVLinearPCMIsNonInterleaved: false,
            AVLinearPCMIsBigEndianKey: false
        ]
        let o = AVAssetReaderTrackOutput(track: trackBox.tracks[0], outputSettings: settings)
        r.add(o)
        r.timeRange = CMTimeRange(start: CMTime(seconds: Double(frame) / out.sampleRate, preferredTimescale: 44100), duration: .positiveInfinity)
        guard r.startReading() else { throw r.error ?? CocoaError(.fileReadUnknown) }
        reader = r
        output = o
    }

    func seek(toFrame frame: AVAudioFramePosition) { try? open(at: frame) }

    func read(maxFrames: AVAudioFrameCount) -> AVAudioPCMBuffer? {
        guard let output, let sample = output.copyNextSampleBuffer(),
              let block = CMSampleBufferGetDataBuffer(sample) else { return nil }
        let frames = AVAudioFrameCount(CMSampleBufferGetNumSamples(sample))
        guard frames > 0, let buf = AVAudioPCMBuffer(pcmFormat: out, frameCapacity: frames), let d = buf.floatChannelData else { return nil }
        buf.frameLength = frames
        var length = 0
        var ptr: UnsafeMutablePointer<CChar>?
        guard CMBlockBufferGetDataPointer(block, atOffset: 0, lengthAtOffsetOut: nil, totalLengthOut: &length, dataPointerOut: &ptr) == noErr,
              let ptr, length >= Int(frames) * 8 else { return nil }
        ptr.withMemoryRebound(to: Float.self, capacity: Int(frames) * 2) { f in
            for i in 0..<Int(frames) { d[0][i] = f[2 * i]; d[1][i] = f[2 * i + 1] }
        }
        applyGain(buf, from: appliedGain, to: gainDB)
        appliedGain = gainDB
        return buf
    }
}

// MARK: - Moteur

/// Moteur de lecture : AVAudioEngine avec deux lecteurs (enchaînement sans blanc + fondu enchaîné),
/// égaliseur 10 bandes, préampli et limiteur. Tout l'état est confiné à une file série.
final class AudioPipeline: @unchecked Sendable {
    struct Request: Sendable, Equatable {
        let id: UInt64
        let url: URL
        var gainDB: Float
        let albumKey: String
    }

    enum Event: Sendable {
        /// Ce morceau devient le morceau en cours (transition automatique).
        case started(UInt64)
        /// Fin de la file après ce morceau.
        case finished(UInt64)
        /// Fichier illisible.
        case failed(UInt64)
        case duration(UInt64, Double)
        /// La sortie audio refuse de démarrer (après plusieurs essais) : la lecture est mise en pause.
        case outputUnavailable
    }

    static let bandFrequencies: [Float] = [32, 64, 125, 250, 500, 1000, 2000, 4000, 8000, 16000]

    var onEvent: (@Sendable (Event) -> Void)?

    private final class Stream: @unchecked Sendable {
        let req: Request
        let decoder: AudioDecoder
        let node: Int
        var nodeBase: AVAudioFramePosition = 0
        var startFrame: AVAudioFramePosition = 0
        var pending = 0
        var eof = false
        init(req: Request, decoder: AudioDecoder, node: Int) { self.req = req; self.decoder = decoder; self.node = node }
    }

    private struct Snapshot {
        var id: UInt64?
        var node = 0
        var nodeBase: AVAudioFramePosition = 0
        var startFrame: AVAudioFramePosition = 0
        var length: AVAudioFramePosition = 0
        var rate: Double = 44100
        var frozen: Double?
    }

    private let queue = DispatchQueue(label: "BetterMusique.audio", qos: .userInitiated)
    private let engine: AVAudioEngine
    private let nodes = [AVAudioPlayerNode(), AVAudioPlayerNode()]
    private let submix = AVAudioMixerNode()
    private let eq = AVAudioUnitEQ(numberOfBands: 10)
    private let limiter = AVAudioUnitEffect(audioComponentDescription: AudioComponentDescription(
        componentType: kAudioUnitType_Effect, componentSubType: kAudioUnitSubType_PeakLimiter,
        componentManufacturer: kAudioUnitManufacturer_Apple, componentFlags: 0, componentFlagsMask: 0))
    private var format: AVAudioFormat

    // État (file `queue`)
    private var current: Stream?
    private var follower: Stream?
    private var fading: Stream?
    private var nextReq: Request?
    private var nodeFrames: [AVAudioFramePosition] = [0, 0]
    private var playing = false
    private var crossfade: Double = 0
    private var crossfadeSkipsAlbums = true
    private var fadeStart: Date?
    private var fadeDuration: Double = 0
    private var timer: DispatchSourceTimer?
    private var idleSince: Date?
    private var startAttempts = 0
    /// Moteur mis en veille après une longue pause : morceau et position exacte à reprendre.
    private var suspended: (req: Request, seconds: Double)?
    private var eqTarget: (enabled: Bool, bands: [Float], preamp: Float) = (false, Array(repeating: 0, count: 10), 0)
    private var eqRampTask: DispatchWorkItem?
    private var normalizing = false
    private var meteringOn = false
    private var configObserver: NSObjectProtocol?

    // Lecture depuis d'autres fils (position, niveau)
    private let lock = NSLock()
    private var snap = Snapshot()
    private var level: Float = 0
    /// Dernière position valide (id, secondes), si l'horloge de rendu est momentanément indisponible.
    private var lastGood: (id: UInt64, seconds: Double)?

    private let chunk: AVAudioFrameCount
    private static let buffersAhead = 4

    init(muted: Bool = false) {
        let e = AVAudioEngine()
        let rate = e.outputNode.outputFormat(forBus: 0).sampleRate
        let fmt = AVAudioFormat(standardFormatWithSampleRate: rate > 8000 ? rate : 44100, channels: 2)!
        engine = e
        format = fmt
        chunk = AVAudioFrameCount(fmt.sampleRate * 0.4)
        self.muted = muted
        for n in nodes { engine.attach(n) }
        engine.attach(submix)
        engine.attach(eq)
        engine.attach(limiter)
        for (i, f) in Self.bandFrequencies.enumerated() {
            let b = eq.bands[i]
            b.frequency = f
            b.filterType = i == 0 ? .lowShelf : (i == 9 ? .highShelf : .parametric)
            b.bandwidth = 1.0
            b.gain = 0
            b.bypass = false
        }
        eq.globalGain = 0
        eq.bypass = true
        limiter.bypass = true
        connectGraph()
        engine.mainMixerNode.outputVolume = muted ? 0 : 1
        engine.prepare()
        configObserver = NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: engine, queue: nil) { [weak self] _ in
            guard let self else { return }
            self.queue.async { self.handleConfigurationChange() }
        }
    }

    private let muted: Bool

    private func connectGraph() {
        for (i, n) in nodes.enumerated() { engine.connect(n, to: submix, fromBus: 0, toBus: i, format: format) }
        engine.connect(submix, to: eq, format: format)
        engine.connect(eq, to: limiter, format: format)
        engine.connect(limiter, to: engine.mainMixerNode, format: format)
    }

    // MARK: API publique (thread-safe)

    func start(_ req: Request, at seconds: Double, play: Bool) {
        queue.async { self.doStart(req, at: seconds, play: play, announce: true) }
    }

    func setNext(_ req: Request?) {
        queue.async { self.doSetNext(req) }
    }

    func play() { queue.async { self.doPlay() } }
    func pause() { queue.async { self.doPause() } }

    func seek(to seconds: Double) {
        queue.async {
            if let susp = self.suspended {
                self.suspended = (susp.req, max(0, seconds))
                self.updateSnapshot(frozen: max(0, seconds), id: susp.req.id)
                return
            }
            guard let cur = self.current else { return }
            self.doStart(cur.req, at: seconds, play: self.playing, announce: false)
        }
    }

    func stop() { queue.async { self.hardStop(); self.suspended = nil; self.updateSnapshot() } }

    func setVolume(_ v: Float) {
        queue.async { if !self.muted { self.engine.mainMixerNode.outputVolume = max(0, min(1, v)) } }
    }

    func setCrossfade(_ seconds: Double, skipSameAlbum: Bool) {
        queue.async {
            self.crossfade = max(0, min(12, seconds))
            self.crossfadeSkipsAlbums = skipSameAlbum
        }
    }

    func setNormalization(_ on: Bool) { queue.async { self.normalizing = on; self.updateLimiter() } }

    /// Gain de normalisation d'un morceau (connu après analyse) : appliqué en douceur aux prochains tampons.
    func updateGain(id: UInt64, dB: Float) {
        queue.async {
            for s in [self.current, self.follower, self.fading] where s?.req.id == id { s?.decoder.gainDB = dB }
            if self.nextReq?.id == id { self.nextReq?.gainDB = dB }
        }
    }

    /// Égaliseur : les changements sont appliqués en rampe (~100 ms) pour éviter tout craquement.
    func setEqualizer(enabled: Bool, bands: [Double], preamp: Double) {
        let b = (0..<10).map { Float(bands.indices.contains($0) ? max(-12, min(12, bands[$0])) : 0) }
        queue.async {
            self.eqTarget = (enabled, b, Float(max(-12, min(12, preamp))))
            self.rampEqualizer()
        }
    }

    /// Mesure du niveau (pour la « respiration » de la pochette animée).
    func setMetering(_ on: Bool) {
        queue.async {
            guard on != self.meteringOn else { return }
            self.meteringOn = on
            if on {
                self.limiter.installTap(onBus: 0, bufferSize: 2048, format: nil) { buf, _ in
                    guard let d = buf.floatChannelData else { return }
                    var rms: Float = 0
                    vDSP_rmsqv(d[0], 1, &rms, vDSP_Length(buf.frameLength))
                    self.lock.withLock { self.level = rms }
                }
            } else {
                self.limiter.removeTap(onBus: 0)
                self.lock.withLock { self.level = 0 }
            }
        }
    }

    var currentLevel: Float { lock.withLock { level } }

    /// Position du morceau en cours (secondes), lisible depuis n'importe quel fil.
    func position() -> (id: UInt64, seconds: Double)? {
        let s = lock.withLock { snap }
        guard let id = s.id else { return nil }
        if let frozen = s.frozen { return (id, frozen) }
        let node = nodes[s.node]
        // Pas d'horloge de rendu valide (moteur en cours de démarrage…) : position inconnue,
        // l'appelant garde la dernière connue plutôt qu'une valeur fausse.
        guard let nt = node.lastRenderTime, nt.isSampleTimeValid,
              let pt = node.playerTime(forNodeTime: nt) else {
            return lock.withLock { lastGood?.id == id ? lastGood : nil }
        }
        let frame = s.startFrame + max(0, pt.sampleTime - s.nodeBase)
        let result = (id: id, seconds: Double(min(frame, s.length)) / s.rate)
        lock.withLock { lastGood = result }
        return result
    }

    // MARK: Interne

    private func makeDecoder(_ url: URL) -> AudioDecoder? {
        if let d = try? FileDecoder(url: url, output: format) { return d }
        return try? AssetDecoder(url: url, output: format)
    }

    private func hardStop() {
        for n in nodes { n.stop() }
        for i in nodes.indices { nodes[i].volume = 1 }
        nodeFrames = [0, 0]
        current = nil
        follower = nil
        fading = nil
        fadeStart = nil
    }

    private func doStart(_ req: Request, at seconds: Double, play: Bool, announce: Bool) {
        hardStop()
        suspended = nil
        guard let dec = makeDecoder(req.url) else {
            playing = false
            updateSnapshot()
            onEvent?(.failed(req.id))
            return
        }
        dec.gainDB = req.gainDB
        let s = Stream(req: req, decoder: dec, node: 0)
        let frame = AVAudioFramePosition(max(0, seconds) * format.sampleRate)
        s.startFrame = min(frame, max(0, dec.lengthFrames - 1))
        dec.seek(toFrame: s.startFrame)
        current = s
        if announce { onEvent?(.duration(req.id, Double(dec.lengthFrames) / format.sampleRate)) }
        fill(s)
        playing = play
        if play { startEngineAndNodes() }
        updateSnapshot(frozen: play ? nil : Double(s.startFrame) / format.sampleRate)
        updateTimer()
    }

    private func doSetNext(_ req: Request?) {
        if nextReq?.id == req?.id, nextReq?.url == req?.url { nextReq = req; return }
        nextReq = req
        if let f = follower, f.req.id != req?.id, let cur = current {
            // Le suivant déjà enchaîné a changé : on reprend le morceau en cours au même endroit.
            let pos = position()?.seconds ?? Double(cur.startFrame) / format.sampleRate
            doStart(cur.req, at: pos, play: playing, announce: false)
        } else if let cur = current, cur.eof, follower == nil, fading == nil {
            scheduleFollowerIfGapless(cur)
        }
    }

    /// Démarre la sortie audio. macOS la refuse parfois un court instant (erreur kAUStartIO) :
    /// on réessaie pendant ~2 s, puis on abandonne proprement (pause + message) au lieu de faire semblant de jouer.
    private func startEngineAndNodes() {
        if !engine.isRunning {
            do {
                try engine.start()
            } catch {
                startAttempts += 1
                if startAttempts <= 8 {
                    queue.asyncAfter(deadline: .now() + 0.25) { [weak self] in
                        guard let self, self.playing else { return }
                        self.startEngineAndNodes()
                    }
                } else {
                    NSLog("BetterMusique: sortie audio indisponible: \(error)")
                    startAttempts = 0
                    let pos = position()?.seconds
                    playing = false
                    idleSince = Date()
                    updateSnapshot(frozen: pos)
                    onEvent?(.outputUnavailable)
                }
                return
            }
        }
        startAttempts = 0
        for s in [current, follower, fading] { if let s { nodes[s.node].play() } }
        idleSince = nil
    }

    private func doPlay() {
        if let susp = suspended {
            // Reprise après mise en veille : on repart proprement de la position mémorisée.
            doStart(susp.req, at: susp.seconds, play: true, announce: false)
            return
        }
        guard current != nil else { return }
        playing = true
        startEngineAndNodes()
        updateSnapshot()
        updateTimer()
    }

    private func doPause() {
        guard playing else { return }
        // Un fondu en cours est terminé tout de suite.
        if let f = fading { nodes[f.node].stop(); fading = nil; fadeStart = nil; if let c = current { nodes[c.node].volume = 1 } }
        let pos = position()?.seconds
        for n in nodes { n.pause() }
        playing = false
        idleSince = Date()
        updateSnapshot(frozen: pos)
        updateTimer()
    }

    private func fill(_ s: Stream) {
        while s.pending < Self.buffersAhead && !s.eof {
            guard let buf = s.decoder.read(maxFrames: chunk) else {
                s.eof = true
                if s.pending == 0 { streamEnded(s) } else if s === current { scheduleFollowerIfGapless(s) }
                break
            }
            s.pending += 1
            nodeFrames[s.node] += AVAudioFramePosition(buf.frameLength)
            nodes[s.node].scheduleBuffer(buf, at: nil, options: [], completionCallbackType: .dataPlayedBack) { [weak self] _ in
                guard let self else { return }
                self.queue.async { self.bufferDone(s) }
            }
        }
    }

    private func bufferDone(_ s: Stream) {
        // Les rappels d'un flux remplacé (seek, arrêt) sont ignorés.
        guard s === current || s === follower || s === fading else { return }
        s.pending -= 1
        if s.eof && s.pending <= 0 { streamEnded(s) } else { fill(s) }
    }

    private func crossfadeApplies(_ cur: Stream, _ next: Request) -> Bool {
        guard crossfade > 0 else { return false }
        if crossfadeSkipsAlbums && !cur.req.albumKey.isEmpty && cur.req.albumKey == next.albumKey { return false }
        return Double(cur.decoder.lengthFrames) / format.sampleRate > crossfade * 2 + 1
    }

    /// Enchaînement sans blanc : le morceau suivant est programmé sur le même lecteur, juste après.
    private func scheduleFollowerIfGapless(_ cur: Stream) {
        guard follower == nil, let next = nextReq, !crossfadeApplies(cur, next) else { return }
        guard let dec = makeDecoder(next.url) else { return }
        dec.gainDB = next.gainDB
        let f = Stream(req: next, decoder: dec, node: cur.node)
        f.nodeBase = nodeFrames[cur.node]
        follower = f
        fill(f)
    }

    private func streamEnded(_ s: Stream) {
        if s === fading {
            nodes[s.node].stop()
            fading = nil
            return
        }
        guard s === current else { return }
        if let f = follower {
            current = f
            follower = nil
            updateSnapshot()
            onEvent?(.duration(f.req.id, Double(f.decoder.lengthFrames) / format.sampleRate))
            onEvent?(.started(f.req.id))
        } else {
            let id = s.req.id
            current = nil
            playing = false
            for n in nodes { n.stop() }
            idleSince = Date()
            updateSnapshot()
            updateTimer()
            onEvent?(.finished(id))
        }
    }

    private func updateSnapshot(frozen: Double? = nil, id: UInt64? = nil) {
        let s: Snapshot
        if current == nil, let id, let frozen {
            s = Snapshot(id: id, rate: format.sampleRate, frozen: frozen)
        } else if let c = current {
            s = Snapshot(id: c.req.id, node: c.node, nodeBase: c.nodeBase, startFrame: c.startFrame,
                         length: c.decoder.lengthFrames, rate: format.sampleRate, frozen: frozen)
        } else {
            s = Snapshot()
        }
        lock.withLock { snap = s }
    }

    // Minuterie : fondu enchaîné, rampes, mise en veille du moteur.
    private func updateTimer() {
        if timer == nil {
            let t = DispatchSource.makeTimerSource(queue: queue)
            t.schedule(deadline: .now() + 0.05, repeating: 1.0 / 30)
            t.setEventHandler { [weak self] in self?.tick() }
            t.resume()
            timer = t
        }
    }

    private func tick() {
        if playing, fading == nil, follower == nil, let cur = current, let next = nextReq, crossfadeApplies(cur, next),
           let pos = position()?.seconds {
            let remaining = Double(cur.decoder.lengthFrames) / format.sampleRate - pos
            if remaining <= crossfade && remaining > 0.3 { beginCrossfade(cur, next, duration: remaining) }
        }
        if let start = fadeStart, let cur = current {
            let p = min(1, Date().timeIntervalSince(start) / max(0.1, fadeDuration))
            nodes[cur.node].volume = Float(sin(p * .pi / 2))
            if let f = fading { nodes[f.node].volume = Float(cos(p * .pi / 2)) }
            if p >= 1 {
                fadeStart = nil
                if let f = fading { nodes[f.node].stop(); fading = nil }
                nodes[cur.node].volume = 1
            }
        }
        // Moteur en pause prolongée : on le met en veille (économie d'énergie).
        if !playing, let idle = idleSince, Date().timeIntervalSince(idle) > 8 {
            idleSince = nil
            if let cur = current {
                let pos = lock.withLock { snap.frozen } ?? Double(cur.startFrame) / format.sampleRate
                let req = cur.req
                hardStop()
                suspended = (req, pos)
                updateSnapshot(frozen: pos, id: req.id)
            }
            if engine.isRunning { engine.stop() }
        }
        if !playing && fadeStart == nil && idleSince == nil {
            timer?.cancel()
            timer = nil
        }
    }

    private func beginCrossfade(_ cur: Stream, _ next: Request, duration: Double) {
        guard let dec = makeDecoder(next.url) else { return }
        dec.gainDB = next.gainDB
        let other = 1 - cur.node
        nodes[other].stop()
        nodeFrames[other] = 0
        let s = Stream(req: next, decoder: dec, node: other)
        nodes[other].volume = 0
        fading = cur
        current = s
        fill(s)
        nodes[other].play()
        fadeStart = Date()
        fadeDuration = duration
        updateSnapshot()
        onEvent?(.duration(next.id, Double(dec.lengthFrames) / format.sampleRate))
        onEvent?(.started(next.id))
    }

    private func updateLimiter() {
        let needs = normalizing || (eqTarget.enabled && (eqTarget.preamp > 0 || eqTarget.bands.contains { $0 > 0 }))
        limiter.bypass = !needs
    }

    private func rampEqualizer() {
        eqRampTask?.cancel()
        let target = eqTarget
        if target.enabled { eq.bypass = false }
        updateLimiter()
        let startBands = eq.bands.prefix(10).map(\.gain)
        let startPre = eq.globalGain
        let endBands = target.enabled ? target.bands : Array(repeating: 0, count: 10)
        let endPre = target.enabled ? target.preamp : 0
        let steps = 8
        func step(_ k: Int) {
            let p = Float(k) / Float(steps)
            for i in 0..<10 { eq.bands[i].gain = startBands[i] + (endBands[i] - startBands[i]) * p }
            eq.globalGain = startPre + (endPre - startPre) * p
            if k < steps {
                let work = DispatchWorkItem { step(k + 1) }
                eqRampTask = work
                queue.asyncAfter(deadline: .now() + 0.012, execute: work)
            } else if !target.enabled {
                eq.bypass = true
            }
        }
        step(1)
    }

    /// Sortie audio changée (casque branché, AirPods…) : on reconstruit et on reprend au même endroit.
    private func handleConfigurationChange() {
        let pos = position()
        let wasPlaying = playing
        let req = current?.req
        hardStop()
        let rate = engine.outputNode.outputFormat(forBus: 0).sampleRate
        if rate > 8000, rate != format.sampleRate {
            format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 2)!
        }
        connectGraph()
        if let req, let pos, pos.id == req.id {
            doStart(req, at: pos.seconds, play: wasPlaying, announce: false)
        }
    }
}
