import CVoice
import Foundation

/// What a transition has to know about an item: whose album it is on and its place there.
public struct MixInfo: Equatable, Sendable {
    public let album: String
    public let number: Int

    public init(album: String, number: Int) {
        self.album = album
        self.number = number
    }

    /// Whether `next` comes right after this one on the same album.
    public func runsInto(_ next: MixInfo) -> Bool { !album.isEmpty && album == next.album && next.number == number + 1 }
}

/// A piece of a song: stereo samples and the frame of the song they begin with.
public struct MixPiece: Sendable {
    public let samples: [Float]
    public let from: Int
}

/// Play the first song up to frame `cut`, then `samples` (stereo), then the second song from frame `resume` on.
public struct Transition: Sendable {
    /// Where the item that is heard stands when frame `at` of it sounds.
    public struct Place: Sendable {
        public let at: Int
        public let second: Bool
        public let itemFrame: Int
    }

    public let cut: Int
    public let samples: [Float]
    public let resume: Int
    public let places: [Place]
    public var onBeat = false
    public var beats = 0
    public var bpm = (first: 0.0, second: 0.0)
}

/// Turns true when nobody waits for a transition any more.
public final class MixStop: @unchecked Sendable {
    let handle = op_stop_new()
    private let lock = NSLock()
    private var set = false
    deinit { op_stop_free(handle) }

    public var isSet: Bool {
        lock.lock()
        defer { lock.unlock() }
        return set
    }

    func now() {
        lock.lock()
        set = true
        lock.unlock()
        op_stop_set(handle)
    }
}

/// Works out the way from one song into the next; nil when they are best played one after the other.
public typealias Mixer = @Sendable (_ first: MixPiece, _ second: MixPiece, _ rate: Int, _ joined: Bool, _ stop: MixStop) -> Transition?

public enum SmartMix {
    public static let tailSeconds = 45.0, headSeconds = 45.0

    /// shared/mix/smartmix.h: joins songs by beat, key and voice. See SmartMix.cs for how. `model`: voice.bin.
    public static func mixer(model: URL?) -> Mixer {
        { first, second, rate, joined, stop in
            let data = model.flatMap { try? Data(contentsOf: $0, options: .mappedIfSafe) } ?? Data()
            let made = data.withUnsafeBytes { raw in
                op_mix_make(raw.baseAddress, raw.count, first.samples, Int32(first.samples.count / 2), Int64(first.from), second.samples, Int32(second.samples.count / 2), Int64(second.from), Int32(rate), joined ? 1 : 0, stop.handle)
            }
            guard let made else { return nil }
            defer { op_mix_free(made) }
            let facts = op_mix_facts(made)
            return Transition(
                cut: Int(facts.cut),
                samples: Array(UnsafeBufferPointer(start: op_mix_samples(made), count: Int(facts.frames) * 2)),
                resume: Int(facts.resume),
                places: (0..<facts.places).map { i in
                    let p = op_mix_place(made, i)
                    return Transition.Place(at: Int(p.at), second: p.second != 0, itemFrame: Int(p.itemFrame))
                },
                onBeat: facts.onBeat != 0,
                beats: Int(facts.beats),
                bpm: (facts.firstBpm, facts.secondBpm)
            )
        }
    }
}

/// Runs a `Mixer` while the first song is playing. Reads both files itself, on a thread of its own.
final class MixPlanner: @unchecked Sendable {
    private let lock = NSLock()
    private let stop = MixStop()
    private var finished = false
    private var made: Transition?

    /// `from`: where the first item was started. Read the same way as the stream did, it gives the very same samples.
    init(_ mixer: @escaping Mixer, _ first: StreamItem, from: Double, _ second: StreamItem, rate: Int) {
        let thread = Thread { [self] in
            var result: Transition?
            if let tail = try? read(first, from, rate, SmartMix.tailSeconds, last: true), let head = try? read(second, 0, rate, SmartMix.headSeconds, last: false), !stop.isSet,
               let one = first.mix, let two = second.mix {
                result = mixer(tail, head, rate, one.runsInto(two), stop)
            }
            lock.lock()
            made = result
            finished = true
            lock.unlock()
        }
        thread.name = "com.oldplayer.mix"
        thread.qualityOfService = .utility
        thread.stackSize = 1 << 20
        thread.start()
    }

    var done: Bool {
        lock.lock()
        defer { lock.unlock() }
        return finished
    }

    var result: Transition? {
        lock.lock()
        defer { lock.unlock() }
        return made
    }

    func cancel() { stop.now() }

    /// The first or the last seconds of an item, counted as the stream counts them.
    private func read(_ item: StreamItem, _ from: Double, _ rate: Int, _ seconds: Double, last: Bool) throws -> MixPiece {
        let source = try item.open(rate)
        if item.start + from > 0 { source.seek(to: item.start + from) }
        let at = Int(from * Double(rate)), keep = Int(seconds * Double(rate))
        let limit = item.end.map { Int((($0 - item.start) * Double(rate)).rounded()) } ?? Int.max
        var ring = [Float](repeating: 0, count: keep * 2), block = [Float](repeating: 0, count: 8192 * 2)
        var got = 0
        while at + got < limit, last || got < keep {
            if stop.isSet { throw CancellationError() }
            let wanted = min(8192, limit - at - got, last ? Int.max : keep - got)
            let frames = try block.withUnsafeMutableBufferPointer { try source.read(into: $0.baseAddress!, frames: wanted) }
            if frames <= 0 { break }
            let to = got % keep, part = min(frames, keep - to)
            ring.replaceSubrange((2 * to)..<(2 * (to + part)), with: block[0..<(2 * part)])
            if frames > part { ring.replaceSubrange(0..<(2 * (frames - part)), with: block[(2 * part)..<(2 * frames)]) }
            got += frames
        }
        let count = min(got, keep), begin = (got - count) % keep, head = min(count, keep - begin)
        var samples = Array(ring[(2 * begin)..<(2 * (begin + head))]) + Array(ring[0..<(2 * (count - head))])
        if item.gain != 1 { for i in samples.indices { samples[i] *= item.gain } }
        return MixPiece(samples: samples, from: at + got - count)
    }
}
