import CVoice
import Foundation

/// Preparing: on, but the voice is not separated yet. TooSlow: this device cannot keep up, so singing went off again.
public enum SingState: Sendable { case off, preparing, on, tooSlow, failed }

/// Takes the voice out of stereo music, 64 overlapping looks of `window` frames at a time, each `hop` after the one before.
public protocol VoiceCutter: AnyObject {
    var hop: Int { get }
    var window: Int { get }
    /// After a jump. The first three hops that follow come out incomplete.
    func reset()
    /// `mix`: 63 * hop + window interleaved stereo frames. Writes count * hop frames, beginning where look `first` begins.
    func run(_ mix: UnsafePointer<Float>, first: Int, count: Int, voice: UnsafeMutablePointer<Float>)
}

/// `shared/sing/voice.h` with the network out of `shared/sing/voice.bin`.
public final class NativeVoiceCutter: VoiceCutter {
    private let handle: OpaquePointer
    public let hop: Int
    public var window: Int { 4 * hop }

    public init(model: URL, rate: Int) throws {
        let data = try Data(contentsOf: model, options: .mappedIfSafe)
        let opened = data.withUnsafeBytes { raw in raw.baseAddress.flatMap { op_voice_open($0, raw.count, Int32(rate)) } }
        guard let opened else { throw CocoaError(.fileReadCorruptFile) }
        handle = opened
        hop = Int(op_voice_hop(opened))
    }

    deinit { op_voice_close(handle) }
    public func reset() { op_voice_reset(handle) }
    public func run(_ mix: UnsafePointer<Float>, first: Int, count: Int, voice: UnsafeMutablePointer<Float>) {
        op_voice_run(handle, mix, Int32(first), Int32(count), voice)
    }
}

/// What a `SongStream` plays from: interleaved stereo at the stream's rate.
public protocol PcmSource: AnyObject {
    /// The whole file, 0 when not known.
    var seconds: Double { get }
    func seek(to seconds: Double)
    /// Returns the frames written, 0 at the end.
    func read(into buffer: UnsafeMutablePointer<Float>, frames: Int) throws -> Int
}

/// One thing to play. Start and end (seconds) cut a CUE track out of a longer file.
public struct StreamItem: @unchecked Sendable {
    public let track: Track
    public let start: Double
    public let end: Double?
    public let gain: Float
    /// Lets a `Mixer` join it to its neighbours.
    public let mix: MixInfo?
    public let open: (_ rate: Int) throws -> PcmSource

    public init(track: Track, start: Double = 0, end: Double? = nil, gain: Float = 1, mix: MixInfo? = nil, open: @escaping (_ rate: Int) throws -> PcmSource) {
        self.track = track
        self.start = start
        self.end = end
        self.gain = gain
        self.mix = mix
        self.open = open
    }
}

/// Decode thread -> ring buffer -> `render`, which the audio engine calls. The next item is appended to the same ring, so
/// consecutive tracks join with no gap, and crossfades are exact. Position follows what has actually been heard.
///
/// Sing runs a `VoiceCutter` along the ring, ahead of what is being heard, and keeps the voice in a second ring in which every
/// frame has the same number as in the first. `render` then gives mix - (1 - gain) * voice: the volume of the voice acts at
/// once, and with the voice at 100 % the music is untouched, bit for bit.
///
/// The same design as PlaybackEngine and Sing in windows/OldPlayer.Core/Audio and android/core/…/audio; keep the three in step.
/// All callbacks arrive on the main queue, and only for what is still playing.
public final class SongStream: @unchecked Sendable {
    private final class Voice {
        let item: StreamItem
        let source: PcmSource
        let limit: Int      // frames from the item's start
        var framesRead: Int // frames since the item's start
        let seconds: Double
        let startedAt: Double
        /// The same song played twice is two of these.
        let id = UUID()

        init(item: StreamItem, rate: Int, from: Double) throws {
            self.item = item
            startedAt = from
            source = try item.open(rate)
            seconds = max(0, (item.end ?? source.seconds) - item.start)
            limit = item.end.map { Int((($0 - item.start) * Double(rate)).rounded()) } ?? Int.max
            framesRead = Int(from * Double(rate))
            if item.start + from > 0 { source.seek(to: item.start + from) }
        }

        func read(_ buffer: UnsafeMutablePointer<Float>, _ frames: Int) throws -> Int {
            let wanted = min(frames, limit - framesRead)
            if wanted <= 0 { return 0 }
            let got = try source.read(into: buffer, frames: wanted)
            framesRead += got
            if item.gain != 1 { for i in 0..<got * 2 { buffer[i] *= item.gain } }
            return got
        }
    }

    /// From ring frame `atFrame` on, `track` is what the listener hears.
    private struct Segment {
        let atFrame: Int
        let itemFrame: Int
        let track: Track
        let seconds: Double
        let voice: UUID
    }

    private static let block = 2048
    // Of the 64 looks, 32 are used; what lies before and after them helps the network to judge.
    private static let looks = 64, keep = 32, before = 20, after = 12, leastKeep = 8, leastAfter = 4
    private static let fadeSeconds = 0.06
    private static let slipSeconds = 0.9

    public let rate: Int
    private let capacity: Int
    private let next: (Track) -> StreamItem?
    private let cutter: (Int) throws -> VoiceCutter
    private let decodeQueueName = "com.oldplayer.decode"

    // One lock with waiting for everything below. `render` holds it only to copy a few milliseconds.
    private let lock = NSCondition()
    private let ring: UnsafeMutablePointer<Float>
    private var epoch = 0 // counts the starts; whatever belongs to an older one gives up
    private var written = 0
    private var read = 0
    private var drained = false
    private var endRaised = false
    private var playing = false
    private var segments: [Segment] = []
    private var audible: Segment?
    private var crossfade = 0.0
    private var mixer: Mixer?
    private var lastRender: (at: TimeInterval, frames: Int) = (0, 0)

    private var sing = false
    private var level: Float = 1
    private var working = false
    private var singState = SingState.off
    private var voice: UnsafeMutablePointer<Float>?
    private var voiceEpoch = -1
    private var voiceFrom = 0
    private var voiceTo = 0 // frames voiceFrom..<voiceTo of the voice are there
    private var gain: Float = 1
    private var holdEpoch = -1
    private var holdSince: TimeInterval = 0

    public var onStarted: (Track, _ seconds: Double) -> Void = { _, _ in }
    public var onFinished: () -> Void = {}
    public var onFailed: (Track, Error) -> Void = { _, _ in }
    public var onSingState: (SingState) -> Void = { _ in }

    /// `next` is asked on the main queue, a few seconds before the end of the track it is given.
    public init(rate: Int, next: @escaping (Track) -> StreamItem?, cutter: @escaping (Int) throws -> VoiceCutter) {
        self.rate = rate
        self.next = next
        self.cutter = cutter
        // Five seconds: two ahead of what is heard, three when singing, and the past the separation looks back at.
        capacity = rate * 5
        ring = .allocate(capacity: capacity * 2)
        ring.initialize(repeating: 0, count: capacity * 2)
    }

    deinit {
        ring.deallocate()
        voice?.deallocate()
    }

    private func locked<T>(_ body: () throws -> T) rethrows -> T {
        lock.lock()
        defer { lock.unlock() }
        return try body()
    }

    private func now() -> TimeInterval { ProcessInfo.processInfo.systemUptime }

    /// Throws when the file will not open; what was playing then goes on.
    public func play(_ item: StreamItem, from: Double = 0, paused: Bool = false) throws {
        let first = try Voice(item: item, rate: rate, from: from)
        // Another song was asked for while one is playing: that fades away under the beginning of the new one.
        var head: [Float] = []
        if !paused, locked({ mixer != nil && playing && !sing && audible != nil && audible?.track.id != item.track.id }) {
            head = [Float](repeating: 0, count: Int(Self.slipSeconds * Double(rate)) * 2)
            let got = try head.withUnsafeMutableBufferPointer { try first.read($0.baseAddress!, $0.count / 2) }
            head.removeLast(head.count - got * 2)
        }
        let mine: Int = locked {
            let got = head.count / 2, left = min(written - read, got)
            for f in 0..<got {
                let up = Float(sin(min(1, Double(f) / (0.12 * Double(rate))) * .pi / 2)), down = f < left ? Float(cos(Double(f) / Double(left) * .pi / 2)) : 0
                let at = (read + f) % capacity * 2
                for c in 0...1 { head[2 * f + c] = head[2 * f + c] * up + (f < left ? ring[at + c] * down * down : 0) }
            }
            for i in head.indices { ring[i] = head[i] }
            epoch += 1
            written = got
            read = 0
            drained = false
            endRaised = false
            segments = []
            audible = Segment(atFrame: 0, itemFrame: Int(from * Double(rate)), track: item.track, seconds: first.seconds, voice: first.id)
            lastRender = (0, 0)
            playing = !paused
            lock.broadcast()
            return epoch
        }
        // The thread keeps the stream alive only while it has something to do.
        let thread = Thread { [weak self] in self?.decode(first, mine) }
        thread.name = decodeQueueName
        thread.qualityOfService = .userInitiated
        thread.start()
    }

    public func pause() { locked { playing = false } }
    public func resume() { locked { playing = audible != nil } }

    public func stop() {
        locked {
            epoch += 1
            playing = false
            audible = nil
            segments = []
            written = 0
            read = 0
            lock.broadcast()
        }
    }

    public func setCrossfade(seconds: Double) { locked { crossfade = max(0, seconds) } }

    /// Joins songs by beat, key and voice instead of a plain crossfade; nil turns it off.
    public func setMixer(_ mixer: Mixer?) { locked { self.mixer = mixer } }

    /// The length of what is being heard.
    public var duration: Double { locked { audible?.seconds ?? 0 } }

    /// Seconds into what is being heard. `latency`: what has been rendered but not heard yet, in seconds of music.
    public func position(latency: Double = 0, speed: Double = 1) -> Double {
        locked {
            guard let audible else { return 0 }
            // Rendering takes a piece at a time; in between, time goes on evenly.
            var ahead = latency
            if playing, lastRender.frames > 0 {
                let piece = Double(lastRender.frames) / Double(rate)
                ahead += piece - min(piece, max(0, now() - lastRender.at) * speed)
            }
            let frame = Double(read - audible.atFrame) - ahead * Double(rate)
            let at = (Double(audible.itemFrame) + max(0, frame)) / Double(rate)
            return audible.seconds > 0 ? min(audible.seconds, at) : at
        }
    }

    // MARK: - Decode thread

    private func alive(_ mine: Int) -> Bool { locked { epoch == mine } }

    private func decode(_ first: Voice, _ mine: Int) {
        var current = first
        var coming: Voice?
        var asked = false
        var fadeTotal = 0, fadeDone = 0 // fadeTotal is above 0 while crossfading into `coming`
        var planner: MixPlanner?
        var join: Transition? // worked out: how to get into `coming`, which stands ready behind it
        let block = UnsafeMutablePointer<Float>.allocate(capacity: Self.block * 2)
        let mix = UnsafeMutablePointer<Float>.allocate(capacity: Self.block * 2)
        defer { block.deallocate(); mix.deallocate(); planner?.cancel() }
        do {
            while alive(mine) {
                guard waitForRoom(mine) else { continue }
                let remaining = current.seconds > 0 ? Int(current.seconds * Double(rate)) - current.framesRead : Int.max
                let mixer = current.item.mix == nil ? nil : locked { self.mixer }
                let fade = mixer != nil ? 0 : Int(locked { crossfade } * Double(rate))
                // A transition takes some seconds to work out and may begin well before the end.
                if !asked, remaining < (mixer != nil ? rate * 110 : fade + rate * 5) {
                    asked = true
                    coming = openNext(after: current.item.track, mine)
                    if let mixer, let coming, coming.item.mix != nil, coming.item.track.id != current.item.track.id, min(current.seconds, coming.seconds) > 40 {
                        planner = MixPlanner(mixer, current.item, from: current.startedAt, coming.item, rate: rate)
                    }
                }
                if let ready = planner, ready.done {
                    // Nil when it is too late, or the listener has jumped past it.
                    join = ready.result.flatMap { $0.cut > current.framesRead ? $0 : nil }
                    planner = nil
                }
                if let ready = join, let new = coming, current.framesRead >= ready.cut {
                    join = nil
                    // It was asked for long ago; the queue may be another one by now.
                    guard stillNext(new.item.track, after: current.item.track, mine) else {
                        coming = nil
                        asked = remaining >= rate * 5
                        continue
                    }
                    // The second song goes on behind the transition; reading up to there leaves it on the very sample.
                    while new.framesRead < ready.resume { if try new.read(mix, min(Self.block, ready.resume - new.framesRead)) == 0 { break } }
                    play(ready, current, new, mine)
                    current = new
                    coming = nil
                    asked = false
                    continue
                }
                if fadeTotal == 0, fade > 0, let coming, remaining <= fade {
                    fadeTotal = max(1, min(fade, remaining))
                    fadeDone = 0
                    addSegment(coming, mine)
                }

                let frames = try current.read(block, join.map { min(Self.block, max(1, $0.cut - current.framesRead)) } ?? Self.block)
                if fadeTotal > 0, let new = coming {
                    // Keep reading the new track even if the old one ended slightly early.
                    let count = frames > 0 ? frames : min(Self.block, fadeTotal - fadeDone)
                    if frames == 0 { block.update(repeating: 0, count: Self.block * 2) }
                    let got = count > 0 ? try new.read(mix, count) : 0
                    for f in 0..<count {
                        let t = min(1, Double(fadeDone + f) / Double(fadeTotal)) * .pi / 2
                        let down = Float(cos(t)), up = Float(sin(t))
                        for i in (f * 2)...(f * 2 + 1) { block[i] = block[i] * down + (f < got ? mix[i] * up : 0) }
                    }
                    fadeDone += count
                    write(block, count, mine)
                    if fadeDone < fadeTotal && count > 0 { continue }
                    current = new
                    coming = nil
                    fadeTotal = 0
                    asked = false
                    continue
                }
                if frames > 0 {
                    write(block, frames, mine)
                    continue
                }
                // End of this item.
                if !asked { coming = openNext(after: current.item.track, mine) }
                else if mixer != nil, let new = coming, !stillNext(new.item.track, after: current.item.track, mine) { coming = openNext(after: current.item.track, mine) }
                guard let new = coming else { break }
                addSegment(new, mine)
                current = new
                coming = nil
                asked = false
            }
        } catch {
            let track = current.item.track
            tell(mine) { $0.onFailed(track, error) }
        }
        locked { if epoch == mine { drained = true; lock.broadcast() } }
    }

    /// Nil also when it will not open; the one who asked then finds out by playing it.
    private func openNext(after track: Track, _ mine: Int) -> Voice? {
        guard let item = DispatchQueue.main.sync(execute: { alive(mine) ? next(track) : nil }) else { return nil }
        return try? Voice(item: item, rate: rate, from: 0)
    }

    private func stillNext(_ track: Track, after: Track, _ mine: Int) -> Bool {
        DispatchQueue.main.sync { alive(mine) && next(after)?.track.id == track.id }
    }

    private func play(_ join: Transition, _ first: Voice, _ second: Voice, _ mine: Int) {
        var at = 0, place = 0
        let frames = join.samples.count / 2
        while at < frames, alive(mine) {
            guard waitForRoom(mine) else { continue }
            // The tempo changes on the way, so the place is told anew all the time.
            while place < join.places.count, join.places[place].at <= at {
                let p = join.places[place], v = p.second ? second : first
                locked { if epoch == mine { segments.append(Segment(atFrame: written, itemFrame: p.itemFrame, track: v.item.track, seconds: v.seconds, voice: v.id)) } }
                place += 1
            }
            let count = min(Self.block, frames - at)
            join.samples.withUnsafeBufferPointer { write($0.baseAddress! + 2 * at, count, mine) }
            at += count
        }
        locked { if epoch == mine { segments.append(Segment(atFrame: written, itemFrame: second.framesRead, track: second.item.track, seconds: second.seconds, voice: second.id)) } }
    }

    private func addSegment(_ v: Voice, _ mine: Int) {
        locked { if epoch == mine { segments.append(Segment(atFrame: written, itemFrame: 0, track: v.item.track, seconds: v.seconds, voice: v.id)) } }
    }

    /// How far decoding may run ahead of what is heard. The voice takes about a second of future to tell apart.
    private var ahead: Int { rate * (sing ? 3 : 2) }

    /// `render` only wakes this thread when a good part has been heard, so the device can sleep in between.
    private func waitForRoom(_ mine: Int) -> Bool {
        locked {
            guard epoch == mine else { return false }
            if written - read + Self.block <= ahead { return true }
            if sing { lock.broadcast() } // enough is there for the separation to go on
            _ = lock.wait(until: Date(timeIntervalSinceNow: 0.5))
            return false
        }
    }

    private func write(_ samples: UnsafePointer<Float>, _ frames: Int, _ mine: Int) {
        locked {
            guard epoch == mine, frames > 0 else { return }
            let at = written % capacity, head = min(frames, capacity - at)
            (ring + at * 2).update(from: samples, count: head * 2)
            ring.update(from: samples + head * 2, count: (frames - head) * 2)
            written += frames
        }
    }

    private func tell(_ mine: Int, _ what: @escaping (SongStream) -> Void) {
        DispatchQueue.main.async { [weak self] in
            guard let self, self.alive(mine) else { return }
            what(self)
        }
    }

    // MARK: - Sing

    /// Separates the voice from the music while it plays. `level` 1 leaves it alone, 0 takes it out.
    public func setSing(_ on: Bool, level: Float) {
        let start: Bool = locked {
            self.level = min(1, max(0, level))
            guard on != sing else { return false }
            sing = on
            change(on ? .preparing : .off)
            lock.broadcast()
            guard on, !working else { return false }
            working = true
            return true
        }
        guard start else { return }
        let thread = Thread { [weak self] in self?.cut() }
        thread.name = "com.oldplayer.voice"
        thread.qualityOfService = .userInteractive
        thread.start()
    }

    /// Under the lock.
    private func change(_ s: SingState) {
        guard singState != s else { return }
        singState = s
        DispatchQueue.main.async { [weak self] in self?.onSingState(s) }
    }

    /// Louder and softer as the ear hears it, like the volume control.
    private static func gain(for level: Float) -> Float { level >= 0.999 ? 1 : level * level }

    private func cut() {
        do {
            let cutter = try self.cutter(rate)
            let hop = cutter.hop, span = (Self.looks - 1) * hop + cutter.window
            let mix = UnsafeMutablePointer<Float>.allocate(capacity: span * 2)
            let out = UnsafeMutablePointer<Float>.allocate(capacity: Self.looks * hop * 2)
            defer { mix.deallocate(); out.deallocate() }
            var mine = -1, slow = 0
            var next = 0 // the look to go on with
            var going = false
            var cost = 0.1 // seconds for one run
            var waiting = now(), off: TimeInterval = 0

            while true {
                lock.lock()
                if voice == nil {
                    voice = .allocate(capacity: capacity * 2)
                    voice?.initialize(repeating: 0, count: capacity * 2)
                    voiceEpoch = -1
                }
                if sing { off = 0 } else {
                    // Leaves the music a moment to come back before the voice is gone, then frees 80 MB.
                    if off == 0 { off = now() }
                    if now() - off > 1.5 {
                        voice?.deallocate()
                        voice = nil
                        voiceFrom = 0
                        voiceTo = 0
                        working = false
                        lock.unlock()
                        return
                    }
                }
                if mine != epoch || voiceEpoch != epoch {
                    mine = epoch
                    voiceEpoch = epoch
                    voiceFrom = 0
                    voiceTo = 0
                    going = false
                }
                if going, next * hop <= read, written > read { going = false } // fell behind what is heard
                if !going {
                    // Aim at what will be heard once this run is done. The first three hops come out incomplete.
                    let at = read == 0 ? 0 : min(written, read + Int(cost * Double(rate)))
                    next = at / hop - 3
                    cutter.reset()
                }
                // The newest complete look; rounds down below zero, too.
                let last = drained ? next + Self.looks : Int((Double(written - cutter.window) / Double(hop)).rounded(.down))
                let urgent = going ? Double(next * hop - read) < Double(rate) * 0.35 : now() - waiting > 0.2
                let full = last >= next + Self.keep + Self.after - 1
                var count = 0
                if (drained && next * hop >= written) || written == 0 { count = 0 }
                else if full { count = Self.keep }
                else if urgent { count = last - Self.leastAfter - next + 1 }
                if count < (drained ? 1 : Self.leastKeep) {
                    if written == 0 { waiting = now() }
                    _ = lock.wait(until: Date(timeIntervalSinceNow: urgent ? 0.01 : 0.1))
                    lock.unlock()
                    continue
                }
                count = min(count, Self.looks - Self.leastAfter)
                let start = full && count == Self.keep ? next - Self.before : min(next, last - Self.looks + 1)
                copyMix(from: start * hop, into: mix, frames: span)
                lock.unlock()

                let begun = now()
                cutter.run(mix, first: next - start, count: count, voice: out)
                cost = now() - begun

                lock.lock()
                if epoch == mine, let voice {
                    if !going { voiceFrom = max(0, (next + 3) * hop) }
                    var i = max(0, -next * hop)
                    while i < count * hop {
                        let into = (next * hop + i) % capacity, n = min(count * hop - i, capacity - into)
                        (voice + into * 2).update(from: out + i * 2, count: n * 2)
                        i += n
                    }
                    next += count
                    voiceTo = next * hop
                    going = true
                    waiting = now()
                    if sing { change(.on) }
                    slow = count >= Self.keep && cost > 0.9 * Double(count * hop) / Double(rate) ? slow + 1 : 0
                    if slow >= 6 {
                        slow = 0
                        sing = false
                        change(.tooSlow)
                    }
                }
                lock.unlock()
            }
        } catch {
            ErrorLog.shared.record("Sing", "\(error)")
            locked {
                sing = false
                working = false
                change(.failed)
            }
        }
    }

    /// Under the lock. Silence where there is nothing, or nothing any more.
    private func copyMix(from: Int, into: UnsafeMutablePointer<Float>, frames: Int) {
        into.update(repeating: 0, count: frames * 2)
        let start = max(from, max(0, written - capacity)), end = min(from + frames, written)
        guard end > start else { return }
        let at = start % capacity, head = min(end - start, capacity - at)
        (into + (start - from) * 2).update(from: ring + at * 2, count: head * 2)
        (into + (start - from + head) * 2).update(from: ring, count: (end - start - head) * 2)
    }

    // MARK: - Audio thread

    /// At the very start, waits a moment for the voice so that a song does not begin with a burst of it. Under the lock.
    private func holds() -> Bool {
        guard sing, read == 0, level < 0.999, !(drained && written == 0) else { return false }
        if voiceEpoch == epoch, voiceTo > rate / 10 { return false }
        if holdEpoch != epoch {
            holdEpoch = epoch
            holdSince = now()
        }
        if now() - holdSince > 0.9 { return false }
        gain = Self.gain(for: level) // begin with the voice where it should be
        return true
    }

    /// Always fills both, with silence where there is nothing. Returns false when all of it is silence.
    @discardableResult
    public func render(_ left: UnsafeMutablePointer<Float>, _ right: UnsafeMutablePointer<Float>, frames: Int) -> Bool {
        lock.lock()
        var count = 0
        if playing, !holds() {
            count = min(frames, written - read)
            var at = read % capacity
            for i in 0..<count {
                left[i] = ring[at * 2]
                right[i] = ring[at * 2 + 1]
                at += 1
                if at == capacity { at = 0 }
            }
            if count > 0 { mixVoice(left, right, count) }
            read += count
            lastRender = (now(), count)
            if Double(written - read) < Double(ahead) * (sing ? 0.8 : 0.5) { lock.broadcast() }

            var started: Segment?
            while let first = segments.first, first.atFrame <= read {
                // Inside a transition the place is told anew all the time; only another song has started.
                if audible?.voice != first.voice { started = first }
                audible = first
                segments.removeFirst()
            }
            let mine = epoch
            if let started { tell(mine) { $0.onStarted(started.track, started.seconds) } }
            if drained, !endRaised, read >= written {
                endRaised = true
                tell(mine) { $0.onFinished() }
            }
        }
        lock.unlock()
        for i in count..<max(count, frames) {
            left[i] = 0
            right[i] = 0
        }
        return count > 0
    }

    private func mixVoice(_ left: UnsafeMutablePointer<Float>, _ right: UnsafeMutablePointer<Float>, _ count: Int) {
        let step = 1 / Float(Self.fadeSeconds * Double(rate))
        guard let voice, voiceEpoch == epoch, sing || gain < 1, voiceTo > read, voiceFrom < read + count else {
            gain = min(1, gain + step * Float(count))
            return
        }
        let target = sing ? Self.gain(for: level) : 1
        let fade = Int(Self.fadeSeconds * Double(rate))
        // The voice has to be back at its own volume before it runs out.
        let end = drained && voiceTo >= written ? Int.max : voiceTo
        for f in max(voiceFrom, read)..<min(voiceTo, read + count) {
            let goal = end - f <= fade ? 1 : target
            gain = gain < goal ? min(goal, gain + step) : max(goal, gain - step)
            if gain == 1 { continue }
            let i = f - read, at = f % capacity * 2, cut = 1 - gain
            left[i] -= cut * voice[at]
            right[i] -= cut * voice[at + 1]
        }
    }
}
