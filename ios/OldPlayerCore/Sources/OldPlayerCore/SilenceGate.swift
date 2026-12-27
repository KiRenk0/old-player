import Foundation

/// Shortens long silences. What is quieter than -60 dB for more than half a second is left out until the music goes on.
/// Stereo. The same as `SilenceGate` in `Tempo.cs` and `Tempo.kt`.
struct SilenceGate {
    private static let quiet: Float = 0.001
    private static let piece = 64
    private let keepFrames: Int
    private var run = 0

    init(rate: Int) { keepFrames = rate / 2 }

    /// True while a silence is being left out.
    var skipping: Bool { run > keepFrames }

    /// Of the frames, those from `keep` up to `resume` are to be dropped. A block is far shorter than half a second, so there is only one such stretch.
    mutating func look(_ samples: UnsafePointer<Float>, frames: Int) -> (keep: Int, resume: Int) {
        var keep = -1, resume = -1
        var at = 0
        while at < frames {
            let n = min(Self.piece, frames - at)
            var loud = false
            for i in at * 2..<(at + n) * 2 where abs(samples[i]) > Self.quiet {
                loud = true
                break
            }
            if loud {
                if skipping && keep >= 0 { resume = at }
                run = 0
            } else {
                run += n
                if skipping && keep < 0 { keep = at }
            }
            at += Self.piece
        }
        if keep < 0 { return (frames, frames) }
        return (keep, resume < 0 ? frames : resume)
    }

    mutating func reset() { run = 0 }
}
