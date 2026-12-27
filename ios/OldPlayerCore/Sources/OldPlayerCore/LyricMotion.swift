import Foundation

/// Where a word stands: visual row, distance from the left, width without the space after it.
public struct PlacedWord: Equatable, Sendable {
    public var row: Int
    public var x: Double
    public var width: Double
}

/// Up to where a line is sung. Everything in rows above is; in this row the light fades out around `x`.
public struct SungEdge: Equatable, Sendable {
    public let row: Int
    public let x: Double
}

/// How a letter of a word moves while it is sung, in parts of the letter size.
public struct LetterPose: Equatable, Sendable {
    public let rise: Double
    public let scale: Double
    public let glow: Double
}

/// Lays words out in rows. The views measure and draw them; the rest is the same everywhere.
public enum LyricFlow {
    public static func place(full: [Double], bare: [Double], width: Double, right: Bool) -> [PlacedWord] { place(full: full, bare: bare, width: width, align: right ? 1 : 0) }

    /// `full`: widths with the spaces after the words; `bare`: without. `align`: 0 at the left, 0.5 in the middle, 1 at the right.
    public static func place(full: [Double], bare: [Double], width: Double, align: Double) -> [PlacedWord] {
        var placed: [PlacedWord] = []
        var x = 0.0, row = 0, begin = 0
        for i in 0...full.count {
            if i == full.count || i > begin && x + bare[i] > width {
                if align > 0, i > begin {
                    let shift = (width - placed[i - 1].x - placed[i - 1].width) * align
                    for k in begin..<i { placed[k].x += shift }
                }
                if i == full.count { break }
                x = 0
                begin = i
                row += 1
            }
            placed.append(PlacedWord(row: row, x: x, width: bare[i]))
            x += full[i]
        }
        return placed
    }

    /// `soft`: half the width of the fade.
    public static func edge(_ words: [KaraokeToken], _ placed: [PlacedWord], ms: Double, soft: Double) -> SungEdge {
        var i = -1
        while i + 1 < words.count, Double(words[i + 1].startMs) <= ms { i += 1 }
        guard i >= 0 else { return SungEdge(row: 0, x: -.infinity) }
        var from = i, to = i
        while from > 0, placed[from - 1].row == placed[i].row { from -= 1 }
        while to + 1 < words.count, placed[to + 1].row == placed[i].row { to += 1 }
        let left = placed[from].x, right = placed[to].x + placed[to].width
        let share = (ms - Double(words[i].startMs)) / Double(max(1, words[i].endMs - words[i].startMs))
        let x = placed[i].x + placed[i].width * min(1, max(0, share))
        // Begins quite dark and ends quite light, without a jump on the way.
        return SungEdge(row: placed[i].row, x: x + soft * (2 * (x - left) / max(1, right - left) - 1))
    }

    /// Every word rises a little as it is sung and stays there. One that is held for long also swells and glows, letter after letter.
    public static func pose(_ word: KaraokeToken, last: Bool, letter: Int, of letters: Int, ms: Double) -> LetterPose {
        let since = ms - Double(word.startMs)
        if since <= 0 { return LetterPose(rise: 0, scale: 1, glow: 0) }
        var length = Double(word.endMs - word.startMs)
        let rise = 1 - pow(1 - min(1, since / max(700, length)), 3)
        if length < 1000 || letters > 7 { return LetterPose(rise: 0.05 * rise, scale: 1, glow: 0) }
        let d = length / 2000
        let amount = min(1.2, (d > 1 ? d.squareRoot() : d * d * d) * (last ? 0.96 : 0.6))
        if last { length *= 1.2 }
        let t = min(1, max(0, (since - length / 2.5 / Double(letters) * Double(letter)) / length))
        var bell = 1 - abs(2 * t - 1)
        bell = bell * bell * (3 - 2 * bell)
        return LetterPose(rise: 0.05 * rise + 0.025 * bell * amount, scale: 1 + 0.1 * bell * amount, glow: min(0.8, bell * amount))
    }
}

/// Moves the lines the way Apple Music does: the line being sung glides to its place on a spring and the lines below follow one
/// after the other; the further a line is from being sung, the dimmer and more blurred it is; a long rest shows three dots.
/// The same class is in the C# and Kotlin cores.
public final class LyricMotion {
    private struct Row {
        var top = 0.0, height = 0.0, y = 0.0, speed = 0.0, target = 0.0, wait = 0.0, active = 0.0, opacity = 0.0, blur = 0.0
    }

    /// The three dots: where they are, how large (0: none), and how far the rest is over.
    public struct Dots: Equatable, Sendable {
        public var y = 0.0
        public var scale = 0.0
        public var progress = 0.0
    }

    private static let stiffness = 100.0, damping = 16.7, staggerSeconds = 0.05, anchorPart = 0.3
    public static let smallScale = 0.97

    private var rows: [Row] = []
    private var document = LyricDocument.empty
    private var fresh = true
    private var focusKey = Int.min
    private var browsed = 0.0
    private var slot = 0.0
    private var clock: Double?

    public init() {}

    public var count: Int { rows.count }
    /// The line being sung, -1 before the first.
    public private(set) var current = -1
    /// The position smoothed to the frame, in ms.
    public var now: Double { clock ?? 0 }
    public func y(_ i: Int) -> Double { rows[i].y }
    public func height(_ i: Int) -> Double { rows[i].height }
    /// 1 while the line is sung, 0 otherwise, with a short way in between.
    public func active(_ i: Int) -> Double { rows[i].active }
    public func opacity(_ i: Int) -> Double { rows[i].opacity }
    /// Radius in parts of the letter size.
    public func blur(_ i: Int) -> Double { rows[i].blur }
    public func scale(_ i: Int) -> Double { Self.smallScale + (1 - Self.smallScale) * rows[i].active }
    public private(set) var dots = Dots()

    /// Begins anew with the first line at rest where it belongs.
    public func lay(_ document: LyricDocument, heights: [Double]) {
        self.document = document
        rows = heights.map { Row(height: $0) }
        browsed = 0
        clock = nil
        slot = 0
        var y = 0.0
        for i in rows.indices {
            rows[i].top = y
            y += rows[i].height
        }
        fresh = true
    }

    /// Scrolls by hand. Call before `step` with browsing.
    public func browse(by: Double) { browsed += by }

    /// `ms`: where the song is. `speed`: how fast it goes on, 0 when paused. `em`: letter size. True while anything still moves.
    @discardableResult
    public func step(_ dt: Double, ms: Double, speed: Double, view: Double, em: Double, browsing: Bool) -> Bool {
        // The sound card reports the position in steps; the eye would see them.
        if let c = clock, abs(ms - c) <= 150 {
            clock = c + dt * 1000 * speed + (ms - c) * min(1, dt * (speed > 0 ? 4 : 20))
        } else {
            clock = ms
        }
        guard let lowest = rows.last else { return false }
        if !document.synced {
            browsed = min(max(0, lowest.top + lowest.height - view + em), max(0, browsed))
            for i in rows.indices {
                rows[i].y = rows[i].top - browsed + em * 0.5
                rows[i].opacity = 1
                rows[i].active = 1
                rows[i].blur = 0
            }
            dots = Dots()
            return false
        }

        let now = self.now
        current = document.indexAt(ms: Int(now))
        let rest = document.countdownState(ms: Int(now))
        let focus = rest.active ? rest.nextLineIndex : max(0, current)
        // The dots leave shortly before the next line comes.
        let waiting = rest.active && rest.remainingMs > 350
        let goal = waiting ? em * 1.5 : 0
        slot = fresh ? goal : slot + (goal - slot) * (1 - exp(-dt * 9))
        let anchor = view * Self.anchorPart
        let focusTop = rows[focus].top
        browsed = browsing ? min(lowest.top - focusTop, max(-focusTop, browsed)) : 0

        // Lines on screen set out one after the other, from the top.
        let key = focus * 2 + (waiting ? 1 : 0)
        if key != focusKey {
            focusKey = key
            var wait = 0.0, by = Self.staggerSeconds
            for i in rows.indices {
                rows[i].wait = wait
                if rows[i].y + rows[i].height < 0 { continue }
                wait = min(0.6, wait + by)
                if i >= focus { by /= 1.05 }
            }
        }

        var moving = abs(goal - slot) > 0.2
        let ease = fresh ? 1 : 1 - exp(-dt * 7)
        let steps = max(1, Int((dt * 120).rounded(.up)))
        for i in rows.indices {
            var r = rows[i]
            let target = anchor + r.top - focusTop + (i >= focus ? slot : 0) - browsed
            if fresh {
                (r.y, r.speed, r.target, r.wait) = (target, 0, target, 0)
            } else if browsing {
                r.y += (target - r.y) * (1 - exp(-dt * 22))
                (r.speed, r.target, r.wait) = (0, target, 0)
            } else {
                r.wait -= dt
                if r.wait <= 0 { r.target = target }
                let h = dt / Double(steps)
                for _ in 0..<steps {
                    r.speed += (Self.stiffness * (r.target - r.y) - Self.damping * r.speed) * h
                    r.y += r.speed * h
                }
            }
            let sung = i == current && !rest.active ? 1.0 : 0
            let far = abs(i - focus)
            let opacity = browsing ? 0.55 : max(0.12, 0.4 - 0.05 * Double(max(0, far - 1)))
            let blur = browsing || sung > 0 ? 0 : min(0.16, 0.03 * Double(max(far, 1)))
            r.active += (sung - r.active) * ease
            r.opacity += (opacity - r.opacity) * ease
            r.blur += (blur - r.blur) * ease
            rows[i] = r
            if r.wait > 0 || abs(target - r.y) > 0.2 || abs(r.speed) > 1 || abs(sung - r.active) > 0.01 || abs(opacity - r.opacity) > 0.005 { moving = true }
        }

        if rest.active, slot > 0.5 {
            // Breathing, then a last breath before the voice comes in.
            let gone = Double(document.lines[rest.nextLineIndex].startMs) - now
            let been = gone * rest.progress / max(0.001, 1 - rest.progress)
            var scale = min(1, been / 500) * (1 + 0.08 * sin(been / 1000 * .pi * 0.7))
            if gone < 1000 { scale *= gone > 600 ? 1 + 0.2 * (1000 - gone) / 400 : 1.2 * max(0, (gone - 200) / 400) }
            dots = Dots(y: rows[rest.nextLineIndex].y - slot + em * 0.75, scale: max(0, scale), progress: rest.progress)
            moving = true
        } else {
            dots = Dots()
        }
        fresh = false
        return moving
    }
}
