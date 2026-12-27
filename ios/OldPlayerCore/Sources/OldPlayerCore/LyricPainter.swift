import CoreGraphics
import CoreText
import Foundation
import SwiftUI

/// How letters are filled: evenly, or light up to `from` and dark from `to` on.
public enum LyricFill {
    case flat(Double)
    case fade(from: Double, to: Double, light: Double, dark: Double)
}

/// What `LyricPainter` draws on: the screen, or a picture in memory.
public protocol LyricInk {
    /// Changes made inside `work` end with it.
    mutating func scoped(_ work: (inout Self) -> Void)
    mutating func move(x: Double, y: Double)
    mutating func grow(_ scale: Double, x: Double, y: Double)
    mutating func haze(_ radius: Double)
    mutating func write(_ text: String, font: CTFont, x: Double, baseline: Double, fill: LyricFill)
    mutating func dot(x: Double, y: Double, radius: Double, alpha: Double)
}

/// Drawn by the graphics chip, in a SwiftUI `Canvas`.
public struct ScreenInk: LyricInk {
    private var context: GraphicsContext
    private let color: Color

    public init(_ context: GraphicsContext, color: Color) {
        self.context = context
        self.color = color
    }

    public mutating func scoped(_ work: (inout ScreenInk) -> Void) {
        var copy = self
        work(&copy)
    }

    public mutating func move(x: Double, y: Double) { context.translateBy(x: x, y: y) }

    public mutating func grow(_ scale: Double, x: Double, y: Double) {
        guard abs(scale - 1) > 1e-4 else { return }
        context.translateBy(x: x, y: y)
        context.scaleBy(x: scale, y: scale)
        context.translateBy(x: -x, y: -y)
    }

    public mutating func haze(_ radius: Double) { if radius > 0.2 { context.addFilter(.blur(radius: radius)) } }

    public mutating func write(_ text: String, font: CTFont, x: Double, baseline: Double, fill: LyricFill) {
        var resolved = context.resolve(Text(verbatim: text).font(Font(font)))
        switch fill {
        case .flat(let alpha):
            resolved.shading = .color(color.opacity(alpha))
        case .fade(let from, let to, let light, let dark):
            resolved.shading = .linearGradient(Gradient(colors: [color.opacity(light), color.opacity(dark)]), startPoint: CGPoint(x: from, y: 0), endPoint: CGPoint(x: to, y: 0))
        }
        let room = CGSize(width: 100_000, height: 100_000)
        context.draw(resolved, at: CGPoint(x: x, y: baseline - resolved.firstBaseline(in: room)), anchor: .topLeading)
    }

    public mutating func dot(x: Double, y: Double, radius: Double, alpha: Double) {
        context.fill(Path(ellipseIn: CGRect(x: x - radius, y: y - radius, width: radius * 2, height: radius * 2)), with: .color(color.opacity(alpha)))
    }
}

/// Drawn by the processor. The context's origin has to be at the top left.
public struct PictureInk: LyricInk {
    private let context: CGContext

    public init(_ context: CGContext) {
        self.context = context
        context.textMatrix = CGAffineTransform(scaleX: 1, y: -1)
    }

    public mutating func scoped(_ work: (inout PictureInk) -> Void) {
        context.saveGState()
        work(&self)
        context.restoreGState()
    }

    public mutating func move(x: Double, y: Double) { context.translateBy(x: x, y: y) }

    public mutating func grow(_ scale: Double, x: Double, y: Double) {
        context.translateBy(x: x, y: y)
        context.scaleBy(x: scale, y: scale)
        context.translateBy(x: -x, y: -y)
    }

    public mutating func haze(_ radius: Double) {}

    public mutating func write(_ text: String, font: CTFont, x: Double, baseline: Double, fill: LyricFill) {
        let line = LyricPainter.line(text, font)
        context.saveGState()
        context.textPosition = CGPoint(x: x, y: baseline)
        switch fill {
        case .flat(let alpha):
            context.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: alpha))
            CTLineDraw(line, context)
        case .fade(let from, let to, let light, let dark):
            // CTLineDraw takes no notice of a clipping text mode, so the letters are drawn apart and the light is laid into them.
            let size = Double(CTFontGetSize(font)), width = CTLineGetTypographicBounds(line, nil, nil, nil)
            context.beginTransparencyLayer(in: CGRect(x: x - size * 0.3, y: baseline - size * 1.3, width: width + size * 0.6, height: size * 1.9), auxiliaryInfo: nil)
            defer { context.endTransparencyLayer() }
            context.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
            CTLineDraw(line, context)
            context.setBlendMode(.sourceIn)
            let colors = [CGColor(srgbRed: 1, green: 1, blue: 1, alpha: light), CGColor(srgbRed: 1, green: 1, blue: 1, alpha: dark)]
            if let space = CGColorSpace(name: CGColorSpace.sRGB), let gradient = CGGradient(colorsSpace: space, colors: colors as CFArray, locations: nil) {
                context.drawLinearGradient(gradient, start: CGPoint(x: from, y: 0), end: CGPoint(x: to, y: 0), options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
            }
        }
        context.restoreGState()
    }

    public mutating func dot(x: Double, y: Double, radius: Double, alpha: Double) {
        context.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: alpha))
        context.fillEllipse(in: CGRect(x: x - radius, y: y - radius, width: radius * 2, height: radius * 2))
    }
}

/// Draws lyrics the way Apple Music shows them: large lines at the left (the second voice of a duet at the right), the one being
/// sung bright, the others dim and blurred. `LyricMotion` moves the lines and `LyricFlow` the words; this class measures and
/// draws. Words light up one by one when the lyrics time them, or while singing; otherwise the line does.
public final class LyricPainter {
    private struct Word {
        let text: String
        // The letters apart, for a word that is held for long.
        var letters: [(text: String, x: Double, width: Double)] = []
    }

    /// One run of words: a line, its translation, or what the backing singers sing under it.
    private struct Run {
        let tokens: [KaraokeToken]
        let words: [Word]
        let placed: [PlacedWord]
        let rows: [(text: String, x: Double)]
        let font: CTFont
        let size: Double
        let timed: Bool
        var rowHeight: Double { size * 1.28 }
        var height: Double { rows.isEmpty ? size * 0.6 : Double(rows.count) * rowHeight }
    }

    private struct Row {
        let line: LyricLine
        let main: Run
        let roman: Run?
        let translation: [Run]
        let backing: Run?
        let whole: Bool
        let height: Double
    }

    private static let unsung = 0.36, small = 0.62, gap = 0.12, spoken = 0.55, spokenGap = 0.08

    public let motion = LyricMotion()
    private let document: LyricDocument
    private let em: Double
    private let side: Double
    private let room: Double
    private let plain: Bool
    private let look: LyricLook
    private var rows: [Row] = []

    /// `plain`: without blur, glow and soft ends, for recordings, which are drawn without the graphics chip.
    public init(_ document: LyricDocument, width: Double, em: Double, side: Double, plain: Bool = false, look: LyricLook = LyricLook()) {
        self.look = look
        self.document = document
        self.em = em
        self.side = side
        self.plain = plain
        room = max(40, width - 2 * side)
        rows = document.lines.map(build)
        motion.lay(document, heights: rows.map(\.height))
    }

    static func line(_ text: String, _ font: CTFont) -> CTLine {
        let attributes: [NSAttributedString.Key: Any] = [
            NSAttributedString.Key(kCTFontAttributeName as String): font,
            NSAttributedString.Key(kCTForegroundColorFromContextAttributeName as String): true
        ]
        return CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: attributes))
    }

    private static func width(_ text: String, _ font: CTFont) -> Double { CTLineGetTypographicBounds(line(text, font), nil, nil, nil) }

    private func font(_ size: Double) -> CTFont {
        if !look.font.isEmpty {
            let bold = [kCTFontFamilyNameAttribute: look.font, kCTFontTraitsAttribute: [kCTFontSymbolicTrait: CTFontSymbolicTraits.traitBold.rawValue]] as CFDictionary
            return CTFontCreateWithFontDescriptor(CTFontDescriptorCreateWithAttributes(bold), size, nil)
        }
        return CTFontCreateUIFontForLanguage(.emphasizedSystem, size, nil) ?? CTFontCreateWithName("Helvetica-Bold" as CFString, size, nil)
    }

    /// Letters that join change when they are drawn apart.
    private static func joined(_ text: String) -> Bool {
        text.unicodeScalars.contains { (0x0590...0x08FF).contains($0.value) || (0x0900...0x0DFF).contains($0.value) || (0xFB1D...0xFEFC).contains($0.value) }
    }

    private func align(_ line: LyricLine) -> Double { line.right ? 1 : look.centered ? 0.5 : 0 }

    private func build(_ line: LyricLine) -> Row {
        let align = align(line)
        let main = run(line, em, align: align)
        var height = main.height
        var roman: Run?
        if look.roman, let text = line.roman, !text.isEmpty {
            let made = run(LyricLine(startMs: 0, endMs: 0, text: text, words: [], translation: nil), em * Self.spoken, align: align)
            height += em * Self.spokenGap + made.height
            roman = made
        }
        var translation: [Run] = []
        for part in (look.translation ? line.translation ?? "" : "").split(separator: "\n") {
            translation.append(run(LyricLine(startMs: 0, endMs: 0, text: String(part), words: [], translation: nil), em * Self.small, align: align))
        }
        if !translation.isEmpty { height += em * Self.gap + translation.map(\.height).reduce(0, +) }
        let backing = line.background.map { run($0, em * Self.small, align: align) }
        if let backing { height += em * Self.gap + backing.height }
        height += em * (document.synced ? 0.72 : 0.3) * min(4, max(0.3, look.spacing))
        return Row(line: line, main: main, roman: roman, translation: translation, backing: backing, whole: !document.synced || Self.joined(line.text), height: height)
    }

    private func run(_ line: LyricLine, _ size: Double, align: Double) -> Run {
        let tokens = line.karaokeWords()
        let font = font(size)
        var full: [Double] = [], bare: [Double] = [], words: [Word] = []
        for token in tokens {
            var end = token.text[...]
            while let c = end.last, c.isWhitespace { end.removeLast() }
            let text = String(end)
            full.append(Self.width(token.text, font))
            bare.append(Self.width(text, font))
            var word = Word(text: token.text)
            if line.hasWords, token.endMs - token.startMs >= 1000, text.count <= 7, !Self.joined(text) {
                var before = ""
                for c in text {
                    word.letters.append((String(c), Self.width(before, font), Self.width(String(c), font)))
                    before.append(c)
                }
            }
            words.append(word)
        }
        let placed = LyricFlow.place(full: full, bare: bare, width: room, align: align)
        var rows: [(text: String, x: Double)] = []
        for (word, at) in zip(words, placed) {
            if at.row == rows.count { rows.append((word.text, at.x)) } else { rows[at.row].text += word.text }
        }
        return Run(tokens: tokens, words: words, placed: placed, rows: rows, font: font, size: size, timed: line.hasWords)
    }

    /// Words are on their way through the line being sung, so every frame looks different.
    public func sweeping(byWord: Bool) -> Bool {
        guard document.synced, rows.indices.contains(motion.current) else { return false }
        let row = rows[motion.current]
        return (byWord || row.main.timed) && motion.now < Double(max(row.line.effectiveEndMs, row.line.background?.endMs ?? 0) + 1500)
    }

    public func line(at y: Double) -> LyricLine? {
        guard document.synced, let i = rows.indices.first(where: { y >= motion.y($0) && y < motion.y($0) + rows[$0].height }) else { return nil }
        return document.lines[i]
    }

    /// Draws a window `height` high whose top left corner is at the origin.
    public func draw<Ink: LyricInk>(_ ink: inout Ink, height: Double, byWord: Bool) {
        for (i, row) in rows.enumerated() {
            let y = motion.y(i)
            if y > height + em || y + row.height < -em { continue }
            let active = motion.active(i), dim = motion.opacity(i)
            // Recordings have no soft ends, so lines go out before they reach the edge.
            let left = plain ? min(1, max(0, min(y + row.height * 0.5, height - y - row.height * 0.5) / (em * 1.6))) : 1
            ink.scoped { ink in
                ink.move(x: side, y: y)
                ink.grow(motion.scale(i), x: room * align(row.line), y: row.height / 2)
                if !plain, look.blur { ink.haze(motion.blur(i) * em) }
                draw(&ink, row, active, (dim + (Self.unsung - dim) * active) * left, (dim + (1 - dim) * active) * left, byWord)
            }
        }
        let d = motion.dots
        guard d.scale > 0 else { return }
        let r = em * 0.17, step = em * 0.52
        let left = look.centered ? side + room / 2 - step - r : side
        ink.scoped { ink in
            ink.grow(d.scale, x: left + step + r, y: d.y)
            for i in 0..<3 { ink.dot(x: left + r + Double(i) * step, y: d.y, radius: r, alpha: 0.25 + 0.75 * min(1, max(0, d.progress * 3 - Double(i)))) }
        }
    }

    private func draw<Ink: LyricInk>(_ ink: inout Ink, _ row: Row, _ active: Double, _ unsung: Double, _ sung: Double, _ byWord: Bool) {
        draw(&ink, row.main, top: 0, active: active, unsung, sung, always: byWord, never: row.whole)
        var y = row.main.height
        if let roman = row.roman {
            y += em * Self.spokenGap
            draw(&ink, roman, top: y, active: 0, unsung, active > 0.004 ? unsung + (sung - unsung) * 0.6 : sung * 0.85, always: false, never: true)
            y += roman.height
        }
        if !row.translation.isEmpty { y += em * Self.gap }
        for part in row.translation {
            draw(&ink, part, top: y, active: 0, unsung, active > 0.004 ? unsung + (sung - unsung) * 0.45 : sung * 0.8, always: false, never: true)
            y += part.height
        }
        if let backing = row.backing {
            draw(&ink, backing, top: y + em * Self.gap, active: active, unsung * 0.8, sung * 0.8, always: byWord, never: Self.joined(backing.rows.map(\.text).joined()))
        }
    }

    private func draw<Ink: LyricInk>(_ ink: inout Ink, _ run: Run, top: Double, active: Double, _ unsung: Double, _ sung: Double, always: Bool, never: Bool) {
        let ascent = Double(CTFontGetAscent(run.font)), descent = Double(CTFontGetDescent(run.font))
        let base = top + (run.rowHeight - descent + ascent) / 2
        guard active > 0.004, !never, run.timed || always else {
            for (i, row) in run.rows.enumerated() { ink.write(row.text, font: run.font, x: row.x, baseline: base + Double(i) * run.rowHeight, fill: .flat(sung)) }
            return
        }
        let now = motion.now, soft = run.size * 0.4
        let edge = LyricFlow.edge(run.tokens, run.placed, ms: now, soft: soft)
        for (i, word) in run.words.enumerated() {
            let at = run.placed[i]
            let y = base + Double(at.row) * run.rowHeight
            // Dark, light, or the edge of the light runs through it.
            func fill(_ x: Double, _ width: Double) -> LyricFill {
                if at.row < edge.row || at.row == edge.row && x + width <= edge.x - soft { return .flat(sung) }
                if at.row > edge.row || x >= edge.x + soft { return .flat(unsung) }
                return .fade(from: edge.x - soft, to: edge.x + soft, light: sung, dark: unsung)
            }
            let last = i == run.words.count - 1
            if word.letters.isEmpty {
                let pose = LyricFlow.pose(run.tokens[i], last: last, letter: 0, of: 99, ms: now)
                ink.write(word.text, font: run.font, x: at.x, baseline: y - pose.rise * run.size * active, fill: fill(at.x, at.width))
                continue
            }
            for (k, letter) in word.letters.enumerated() {
                let pose = LyricFlow.pose(run.tokens[i], last: last, letter: k, of: word.letters.count, ms: now)
                let x = at.x + letter.x, up = y - pose.rise * run.size * active, glow = pose.glow * active
                ink.scoped { ink in
                    ink.grow(1 + (pose.scale - 1) * active, x: x + letter.width / 2, y: up - run.size * 0.3)
                    if glow > 0.01, !plain, look.glow {
                        ink.scoped { ink in
                            ink.haze(run.size * 0.25)
                            ink.write(letter.text, font: run.font, x: x, baseline: up, fill: .flat(sung * glow))
                        }
                    }
                    ink.write(letter.text, font: run.font, x: x, baseline: up, fill: fill(x, letter.width))
                }
            }
        }
    }
}
