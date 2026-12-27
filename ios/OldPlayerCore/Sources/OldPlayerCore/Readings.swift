import Foundation

/// How a part of a line is read: the UTF-16 units from `start` on, and their sound in Latin letters.
public struct ReadingPiece: Equatable, Sendable {
    public var start: Int
    public var length: Int
    public var text: String
}

/// Makes the line that tells how lyrics are read, on this device and while they load: romaji for Japanese, pinyin for Chinese,
/// romanised Korean, and Latin letters for Cyrillic and Greek. A port of windows/OldPlayer.Core/Lyrics/Readings.cs; the two must
/// agree with shared/testdata/readings.json. The words come out of shared/readings/readings.dat.
public enum Readings {
    private typealias Unit = UInt16

    // How words are joined, see make-readings.py.
    private static let host: UInt8 = 1, afterHost: UInt8 = 2, always: UInt8 = 4, prefix: UInt8 = 8

    private static let lock = NSLock()
    private static var source: URL?
    private static var loaded: Words?

    /// Tells where readings.dat is; it is read when the first line needs it.
    public static func use(_ file: URL?) {
        lock.lock()
        defer { lock.unlock() }
        source = file
        loaded = nil
    }

    private static func words() -> Words? {
        lock.lock()
        defer { lock.unlock() }
        if loaded == nil, let source {
            loaded = (try? Data(contentsOf: source)).flatMap { Words([UInt8]($0)) }
            if loaded == nil { ErrorLog.shared.record("readings", "readings.dat") }
            Self.source = nil
        }
        return loaded
    }

    // MARK: - The whole song

    /// Gives every line that needs one its reading. A reading that came with the lyrics, in TTML or as a second line in Latin
    /// letters, is used instead of a made one. `chinese`: Chinese lines get pinyin too.
    public static func add(_ document: LyricDocument, chinese: Bool) -> LyricDocument {
        var kana = 0, east = 0
        for l in document.lines {
            let some = l.text.utf16.contains(where: isKana)
            if some { kana += 1 }
            if some || l.text.utf16.contains(where: isHan) { east += 1 }
        }
        let japanese = kana > 0 && Double(kana) >= Double(east) * 0.3
        return LyricDocument(lines: document.lines.map { line($0, japanese, chinese) }, synced: document.synced)
    }

    private static func line(_ line: LyricLine, _ songJapanese: Bool, _ chinese: Bool) -> LyricLine {
        let units = Array(line.text.utf16)
        var japanese = songJapanese || units.filter(isKana).count > 1
        let background = line.background.map { Self.line($0, japanese, chinese) }
        var pieces = of(line.text, japanese: japanese)
        // Characters nobody writes in Japanese: a Chinese line among Japanese ones.
        if japanese, !units.contains(where: isKana), pieces.contains(where: { $0.text.utf16.contains(where: isHan) }) {
            japanese = false
            pieces = of(line.text, japanese: false)
        }
        var given = line.roman
        func with(_ translation: String?, _ reading: LyricLine?) -> LyricLine {
            LyricLine(startMs: line.startMs, endMs: line.endMs, text: line.text, words: line.words, translation: translation, right: line.right, background: background, roman: given, reading: reading)
        }
        // A script that is not known here can still come with its reading.
        if pieces.isEmpty { return with(line.translation, given.map { LyricLine(startMs: line.startMs, endMs: line.endMs, text: $0, words: [], translation: nil, right: line.right) }) }

        // A line of romaji under the original is common in downloaded lyrics; the parser cannot tell it from a translation.
        var translation = line.translation
        if given == nil, let below = translation {
            var parts = below.components(separatedBy: "\n")
            let made = letters(pieces.map(\.text).joined())
            if let found = parts.firstIndex(where: { p in !p.utf16.contains { isHan($0) || isKana($0) || isHangul($0) } && alike(made, letters(p)) >= 0.55 }) {
                given = parts.remove(at: found).trimmingCharacters(in: .whitespaces)
                translation = parts.isEmpty ? nil : parts.joined(separator: "\n")
            }
        }
        let pinyin = !japanese && !units.contains(where: isKana) && units.contains(where: isHan) && !units.contains(where: isHangul)
        if given == nil, pinyin, !chinese { return with(translation, nil) }
        if let given { pieces = spread(given, pieces) }
        return with(translation, timed(line, pieces))
    }

    private static func even(_ x: Double) -> Int { Int(x.rounded(.toNearestOrEven)) }

    /// The reading as a line of its own, whose words light up together with the characters they stand for.
    private static func timed(_ line: LyricLine, _ pieces: [ReadingPiece]) -> LyricLine {
        let tokens = line.karaokeWords()
        func at(_ place: Int) -> Int {
            var last = line.startMs
            for t in tokens {
                if place <= t.charStart { return max(last, t.startMs) }
                if place < t.charStart + t.charLength { return t.startMs + even(Double((t.endMs - t.startMs) * (place - t.charStart)) / Double(t.charLength)) }
                last = t.endMs
            }
            return last
        }
        let words = pieces.enumerated().map { i, p in
            LyricWord(startMs: at(p.start), endMs: max(at(p.start), at(p.start + p.length)), text: i + 1 < pieces.count ? p.text + " " : p.text)
        }
        return LyricLine(startMs: words[0].startMs, endMs: words[words.count - 1].endMs, text: pieces.map(\.text).joined(separator: " "), words: words, translation: nil, right: line.right)
    }

    /// Lays a given reading over the made one, by how many letters have gone by.
    private static func spread(_ given: String, _ made: [ReadingPiece]) -> [ReadingPiece] {
        let words = given.split(separator: " ").map(String.init)
        let all = Double(words.reduce(0) { $0 + $1.utf16.count }), total = Double(made.reduce(0) { $0 + $1.text.utf16.count })
        func place(_ share: Double) -> Int {
            var letters = share * total
            for p in made {
                let count = Double(p.text.utf16.count)
                if letters <= count { return p.start + even(Double(p.length) * letters / count) }
                letters -= count
            }
            return made[made.count - 1].start + made[made.count - 1].length
        }
        var gone = 0.0
        return words.map { w in
            let from = place(gone / all)
            gone += Double(w.utf16.count)
            return ReadingPiece(start: from, length: max(0, place(gone / all) - from), text: w)
        }
    }

    private static func letters(_ s: String) -> [UInt8] {
        s.decomposedStringWithCanonicalMapping.utf8.compactMap { (97...122).contains($0) ? $0 : (65...90).contains($0) ? $0 + 32 : nil }
    }

    /// The share of letter pairs two texts have in common.
    private static func alike(_ a: [UInt8], _ b: [UInt8]) -> Double {
        if a.count < 2 || b.count < 2 { return a == b && !a.isEmpty ? 1 : 0 }
        var pairs: [Int: Int] = [:]
        for i in 1..<a.count { pairs[Int(a[i - 1]) << 8 | Int(a[i]), default: 0] += 1 }
        var same = 0
        for i in 1..<b.count {
            let pair = Int(b[i - 1]) << 8 | Int(b[i])
            if let n = pairs[pair], n > 0 {
                same += 1
                pairs[pair] = n - 1
            }
        }
        return 2 * Double(same) / Double(a.count + b.count - 2)
    }

    // MARK: - One line

    private static func isKana(_ c: Unit) -> Bool { (0x3041...0x3096).contains(c) || (0x30A1...0x30FA).contains(c) }
    private static func isHan(_ c: Unit) -> Bool { (0x4E00...0x9FFF).contains(c) || (0x3400...0x4DBF).contains(c) || c == 0x3005 || c == 0x3006 }
    private static func isHangul(_ c: Unit) -> Bool { (0xAC00...0xD7A3).contains(c) }
    private static func isCyrillic(_ c: Unit) -> Bool { (0x0400...0x045F).contains(c) || c == 0x0490 || c == 0x0491 }
    private static func isGreek(_ c: Unit) -> Bool { (0x0386...0x03CE).contains(c) }
    private static func isWord(_ c: Unit) -> Bool {
        if c == 0x27 || c == 0x2019 || c == 0x2D { return true }
        guard c < 0x250, let scalar = Unicode.Scalar(c) else { return false }
        return Character(scalar).isLetter || CharacterSet.decimalDigits.contains(scalar)
    }
    private static let bar: Unit = 0x30FC // ー

    private static func string(_ units: ArraySlice<Unit>) -> String { String(decoding: units, as: UTF16.self) }

    /// How a line is read, piece by piece; nothing when it is in Latin letters anyway.
    public static func of(_ line: String, japanese: Bool) -> [ReadingPiece] {
        let u = Array(line.utf16)
        guard u.contains(where: { isKana($0) || isHan($0) || isHangul($0) || isCyrillic($0) || isGreek($0) }) else { return [] }
        var pieces: [ReadingPiece] = []
        var i = 0
        while i < u.count {
            let c = u[i], from = i
            func run(_ of: (Unit) -> Bool) { while i < u.count, of(u[i]) { i += 1 } }
            if isKana(c) || japanese && isHan(c) {
                run { isKana($0) || $0 == bar || japanese && isHan($0) }
                Self.japanese(u, from, i, &pieces)
            } else if isHan(c) {
                run(isHan)
                chinese(u, from, i, &pieces)
            } else if isHangul(c) {
                run(isHangul)
                pieces.append(ReadingPiece(start: from, length: i - from, text: korean(u[from..<i])))
            } else if isCyrillic(c) {
                run(isCyrillic)
                pieces.append(ReadingPiece(start: from, length: i - from, text: table(string(u[from..<i]), cyrillic, greek: false)))
            } else if isGreek(c) {
                run(isGreek)
                pieces.append(ReadingPiece(start: from, length: i - from, text: table(string(u[from..<i]), greek, greek: true)))
            } else if isWord(c) {
                run(isWord)
                pieces.append(ReadingPiece(start: from, length: i - from, text: string(u[from..<i])))
            } else {
                i += 1
                if let sign = signs[c], let last = pieces.last, !last.text.hasSuffix(sign) { pieces[pieces.count - 1].text += sign }
            }
        }
        return pieces
    }

    private static let signs: [Unit: String] = {
        var all: [Unit: String] = [:]
        for (from, to) in [("、，,", ","), ("。．.", "."), ("！!", "!"), ("？?", "?"), ("；;", ";"), ("：:", ":"), ("…", "…")] { for c in from.utf16 { all[c] = to } }
        return all
    }()

    // MARK: - Japanese

    private struct Node {
        var cost: Int
        var context: Int
        var from: Int
        var before: Int // among those that end where this one begins
        var kana: [Unit]
        var flags: UInt8
    }

    private static let signContext = 2, nounContext = 1277, loanCost = 9461, kanjiCost = 11426, oddCost = 13069
    private static let nani = Array("ナニ".utf16), nan = Array("ナン".utf16), nanBefore = Set("でてのだなと年回度人時枚個千万本曲番".utf16)

    private static func japanese(_ line: [Unit], _ from: Int, _ to: Int, _ pieces: inout [ReadingPiece]) {
        guard let d = words() else {
            pieces.append(ReadingPiece(start: from, length: to - from, text: romaji(katakana(line[from..<to]))))
            return
        }
        let n = to - from
        var ends = [[Node]](repeating: [], count: n + 1)
        ends[0] = [Node(cost: 0, context: 0, from: 0, before: -1, kana: [], flags: 0)]
        func put(_ at: Int, _ length: Int, _ context: Int, _ cost: Int, _ kana: [Unit], _ flags: UInt8) {
            var best = -1, least = Int.max
            for (i, p) in ends[at].enumerated() {
                let total = p.cost + d.link(p.context, context)
                if total < least { (least, best) = (total, i) }
            }
            ends[at + length].append(Node(cost: least + cost, context: context, from: at, before: best, kana: kana, flags: flags))
        }
        func loan(_ c: Unit) -> Bool { (0x30A1...0x30FC).contains(c) }
        for i in 0..<n where !ends[i].isEmpty {
            var found = false
            for length in 1...min(d.longest, n - i) {
                let part = line[(from + i)..<(from + i + length)]
                let word = d.find(part)
                if word < 0 { continue }
                found = true
                for e in d.first[word]..<d.first[word + 1] {
                    let kana = d.kana(e)
                    put(i, length, Int(d.context[e]), Int(d.cost[e]), kana.isEmpty ? katakana(part) : kana, d.flags[e])
                }
            }
            let c = line[from + i]
            if loan(c) {
                var length = 1
                while i + length < n, loan(line[from + i + length]) { length += 1 }
                put(i, length, nounContext, loanCost, Array(line[(from + i)..<(from + i + length)]), 0)
            } else if isHan(c) {
                put(i, 1, nounContext, kanjiCost, c == 0x3005 && i > 0 ? [] : [c], 0)
            } else if !found {
                put(i, 1, signContext, oddCost, katakana([c]), 0)
            }
        }

        var chain: [(from: Int, to: Int, kana: [Unit], flags: UInt8)] = []
        var end = n, index = 0
        for (i, p) in ends[n].enumerated() where p.cost + d.link(p.context, 0) < ends[n][index].cost + d.link(ends[n][index].context, 0) { index = i }
        while end > 0 {
            let p = ends[end][index]
            chain.append((from + p.from, from + end, p.kana, p.flags))
            (end, index) = (p.from, p.before)
        }
        chain.reverse()

        var start = 0
        var before: UInt8 = 0
        var sound: [Unit] = []
        func close(_ at: Int) {
            if !sound.isEmpty { pieces.append(ReadingPiece(start: start, length: at - start, text: romaji(sound))) }
            sound = []
        }
        for (i, l) in chain.enumerated() {
            // なに is なん before these, whatever the dictionary thinks.
            let kana = l.kana == nani && l.to < line.count && i + 1 < chain.count && nanBefore.contains(line[l.to]) ? nan : l.kana
            if sound.isEmpty || before & prefix == 0 && l.flags & always == 0 && (l.flags & afterHost == 0 || before & host == 0) {
                close(l.from)
                start = l.from
            }
            sound += kana
            before = l.flags
        }
        close(to)
    }

    private static func katakana(_ s: ArraySlice<Unit>) -> [Unit] { s.map { (0x3041...0x3096).contains($0) ? $0 + 0x60 : $0 } }

    // From ァ (30A1) to ヺ (30FA).
    private static let sounds = ("a a i i u u e e o o ka ga ki gi ku gu ke ge ko go sa za shi ji su zu se ze so zo ta da chi ji - tsu zu te de to do na ni nu ne no ha ba pa hi bi pi fu bu pu he be pe ho bo po " +
        "ma mi mu me mo ya ya yu yu yo yo ra ri ru re ro wa wa i e o n vu ka ke va vi ve vo").split(separator: " ").map(String.init)
    private static let glides: [Unit: String] = [0x30E3: "a", 0x30E5: "u", 0x30E7: "o"]
    private static let smalls: [Unit: String] = [0x30A1: "a", 0x30A3: "i", 0x30A5: "u", 0x30A7: "e", 0x30A9: "o", 0x30E5: "yu"]
    private static let long: [Character: Character] = ["a": "ā", "i": "ī", "u": "ū", "e": "ē", "o": "ō"]

    /// Hepburn, long vowels as they are written in kana.
    private static func romaji(_ kana: [Unit]) -> String {
        var b = ""
        var twice = false
        var i = 0
        while i < kana.count {
            let c = kana[i], at = i
            i += 1
            if c == 0x30C3 { // ッ
                twice = true
                continue
            }
            if c == bar {
                if let last = b.last, let v = long[last] {
                    b.removeLast()
                    b.append(v)
                }
                continue
            }
            guard (0x30A1...0x30FA).contains(c) else {
                b += string([c])
                continue
            }
            var s = sounds[Int(c) - 0x30A1]
            let next = i < kana.count ? kana[i] : 0
            if let v = glides[next], s.count > 1, s.last == "i" {
                s = String(s.dropLast()) + (["shi", "chi", "ji"].contains(s) ? "" : "y") + v
                i += 1
            } else if let v = smalls[next], let foreign = loan(c, v) {
                s = foreign
                i += 1
            }
            let head = s.first ?? "a"
            if twice, head != "-", !"aiueon".contains(head) { b.append(s.hasPrefix("ch") ? "t" : head) }
            twice = false
            if b.last == "n", at > 0, kana[at - 1] == 0x30F3, "aiueoy".contains(head) { b.append("'") }
            b += s
        }
        return b
    }

    private static func loan(_ c: Unit, _ v: String) -> String? {
        switch c {
        case 0x30D5: return "f" + v // フ
        case 0x30F4: return "v" + v // ヴ
        case 0x30C4 where v != "yu": return "ts" + v // ツ
        case 0x30B7 where v == "e": return "she"
        case 0x30C1 where v == "e": return "che"
        case 0x30B8 where v == "e": return "je"
        case 0x30C6 where v == "i" || v == "yu": return "t" + v // テ
        case 0x30C7 where v == "i" || v == "yu": return "d" + v // デ
        case 0x30C8 where v == "u": return "tu"
        case 0x30C9 where v == "u": return "du"
        case 0x30A6 where v == "i" || v == "e" || v == "o": return "w" + v // ウ
        default: return nil
        }
    }

    // MARK: - Chinese

    private static func chinese(_ line: [Unit], _ from: Int, _ to: Int, _ pieces: inout [ReadingPiece]) {
        guard let d = words() else { return }
        let n = to - from
        let plain = line[from..<to].map { d.simple($0) }
        // As few words as possible, and rather one long word than two of middling length.
        var cost = [Int](repeating: Int.max, count: n + 1), back = [Int](repeating: 0, count: n + 1), word = back
        cost[0] = 0
        for i in 0..<n {
            for length in 1...min(8, n - i) {
                let found = length == 1 ? -1 : d.phrase(plain[i..<(i + length)])
                if length > 1, found < 0 { continue }
                let total = cost[i] + 1000 - length * length
                if total < cost[i + length] { (cost[i + length], back[i + length], word[i + length]) = (total, i, found) }
            }
        }
        func near(_ place: Int) -> Unit { place >= from && place < to ? plain[place - from] : line.indices.contains(place) ? line[place] : 0 }
        func single(_ i: Int) -> Int {
            if plain[i] == 0x5730, i > 1, plain[i - 1] == plain[i - 2] { return d.light } // 慢慢地
            let after = d.neighbour(plain[i], near(from + i + 1), true), behind = d.neighbour(plain[i], near(from + i - 1), false)
            return max(after.sure, behind.sure) == 0 ? d.sound(line[from + i]) : behind.sure > after.sure ? behind.sound : after.sound
        }
        var found = [Int](repeating: -1, count: n)
        var end = n
        while end > 0 {
            for i in back[end]..<end { found[i] = word[end] >= 0 ? d.phraseSound(word[end], i - back[end]) : single(i) }
            end = back[end]
        }
        for i in 0..<n where found[i] >= 0 { pieces.append(ReadingPiece(start: from + i, length: 1, text: d.syllables[found[i]])) }
    }

    // MARK: - Korean, Cyrillic, Greek

    private static func list(_ s: String) -> [String] { s.split(separator: " ").map { $0 == "-" ? "" : String($0) } }
    private static let starts = list("g kk n d tt r m b pp s ss - j jj ch k t p h")
    private static let vowels = list("a ae ya yae eo e yeo ye o wa wae oe yo u wo we wi yu eu ui i")
    // What a final sounds like at the end, what of it stays before a vowel, and what moves over to it.
    private static let finals = list("- k k k n n n t l k m l l l p l m p p t t ng t t k t p t")
    private static let stays = list("- - - k n n n - - l l l l l l - - - p - - ng - - - - - -")
    private static let moves = list("- g kk s - j - d r g m b s t p r m b s s ss - j ch k t p -")

    /// The Revised Romanisation of a word, with the sounds that change where syllables meet.
    private static func korean(_ word: ArraySlice<Unit>) -> String {
        let codes = word.map { Int($0) - 0xAC00 }
        var b = "", start = starts[codes[0] / 588]
        for (i, code) in codes.enumerated() {
            let final = code % 28
            b += start + vowels[code / 28 % 21]
            if i == codes.count - 1 {
                b += finals[final]
                break
            }
            let following = codes[i + 1]
            start = starts[following / 588]
            if final == 0 { continue }
            var end = finals[final]
            let breath = final == 6 || final == 15 || final == 27 // ㄶ ㅀ ㅎ
            if start.isEmpty {
                (end, start) = (stays[final], moves[final])
                if following / 28 % 21 == 20 { start = final == 7 ? "j" : final == 25 || final == 13 ? "ch" : start } // 굳이, 같이
            } else if breath, start == "g" || start == "d" || start == "j" {
                if final == 27 { end = "" }
                start = start == "g" ? "k" : start == "d" ? "t" : "ch"
            } else if final == 27 {
                end = start == "n" || start == "m" ? "n" : ""
            } else if start == "n" || start == "m" {
                end = ["k": "ng", "t": "n", "p": "m"][end] ?? end
            } else if start == "r" {
                switch end {
                case "k": (end, start) = ("ng", "n")
                case "t": (end, start) = ("n", "n")
                case "p": (end, start) = ("m", "n")
                case "m", "ng": start = "n"
                case "n", "l": (end, start) = ("l", "l")
                default: break
                }
            }
            if end == "l", start == "n" { start = "l" }
            b += end
        }
        return b
    }

    private static let cyrillic = pairs("а a б b в v г g д d е e ё yo ж zh з z и i й y к k л l м m н n о o п p р r с s т t у u ф f х kh ц ts ч ch ш sh щ shch ъ - ы y ь - э e ю yu я ya і i ї yi є ye ґ g ў w ђ đ ј j љ lj њ nj ћ ć џ dž")
    private static let greek = pairs("α a β v γ g δ d ε e ζ z η i θ th ι i κ k λ l μ m ν n ξ x ο o π p ρ r σ s ς s τ t υ y φ f χ ch ψ ps ω o ου ou αι ai ει ei οι oi αυ av ευ ev μπ b ντ d γκ g γγ ng τσ ts τζ tz")

    private static func pairs(_ text: String) -> [String: String] {
        let all = text.split(separator: " ").map(String.init)
        var map: [String: String] = [:]
        for i in stride(from: 0, to: all.count - 1, by: 2) { map[all[i]] = all[i + 1] == "-" ? "" : all[i + 1] }
        return map
    }

    private static func table(_ word: String, _ table: [String: String], greek: Bool) -> String {
        var lower = word.lowercased().unicodeScalars.map { $0 }
        if greek { lower = word.lowercased().decomposedStringWithCanonicalMapping.unicodeScalars.filter { ("α"..."ω").contains($0) } }
        var b = ""
        var i = 0
        while i < lower.count {
            if i + 1 < lower.count, let two = table[String(Character(lower[i])) + String(Character(lower[i + 1]))] {
                b += two
                i += 2
                continue
            }
            let one = String(Character(lower[i]))
            b += table[one] ?? one
            i += 1
        }
        if let first = word.first, first.isUppercase, let head = b.first { b = head.uppercased() + b.dropFirst() }
        return b
    }

    // MARK: - The file

    private final class Words {
        let longest: Int
        let first: [Int]
        let context: [UInt16]
        let cost: [Int16]
        let flags: [UInt8]
        let syllables: [String]
        /// The syllable de.
        let light: Int
        private let word: [Int], letters: [UInt16]
        private let kanaAt: [Int], kanaBytes: [UInt8]
        private let contexts: Int, links: [UInt8]
        private var characters: [UInt16: (simple: UInt16, sound: Int)] = [:]
        private let phraseAt: [Int], phraseLetters: [UInt16], phraseSounds: [UInt16]
        private var near: [UInt64: (sound: Int, sure: Int)] = [:]

        init?(_ file: [UInt8]) {
            guard file.count > 32, file[0...3].elementsEqual("RDG1".utf8) else { return nil }
            var at = 4
            func number() -> Int {
                at += 4
                return Int(file[at - 4]) | Int(file[at - 3]) << 8 | Int(file[at - 2]) << 16 | Int(file[at - 1]) << 24
            }
            func bytes(_ count: Int) -> [UInt8] {
                at += count
                return Array(file[(at - count)..<at])
            }
            func shorts(_ count: Int) -> [UInt16] {
                let from = at
                at += 2 * count
                return file.withUnsafeBufferPointer { f in (0..<count).map { UInt16(f[from + 2 * $0]) | UInt16(f[from + 2 * $0 + 1]) << 8 } }
            }
            func sums(_ lengths: [UInt8]) -> [Int] {
                var all = [0]
                all.reserveCapacity(lengths.count + 1)
                var sum = 0
                for l in lengths {
                    sum += Int(l)
                    all.append(sum)
                }
                return all
            }

            let count = number(), letterCount = number(), entries = number(), kanaCount = number()
            contexts = number()
            // What follows from these must be there, or the file is cut off.
            guard count > 0, entries > 0, 3 * count + 2 * letterCount + 6 * entries + kanaCount + contexts * contexts < file.count else { return nil }
            let lengths = bytes(count)
            longest = Int(lengths.max() ?? 1)
            word = sums(lengths)
            letters = shorts(letterCount)
            first = sums(bytes(count))
            context = shorts(entries)
            cost = shorts(entries).map { Int16(bitPattern: $0) }
            flags = bytes(entries)
            kanaAt = sums(bytes(entries))
            kanaBytes = bytes(kanaCount)
            links = bytes(contexts * contexts)

            let syllableCount = number(), syllableBytes = number()
            let ends = sums(bytes(syllableCount)), coded = bytes(syllableBytes)
            syllables = (0..<syllableCount).map { String(decoding: coded[ends[$0]..<ends[$0 + 1]], as: UTF8.self) }
            light = syllables.firstIndex(of: "de") ?? -1
            let characterCount = number()
            let rows = shorts(characterCount * 3)
            characters.reserveCapacity(characterCount)
            for i in 0..<characterCount { characters[rows[3 * i]] = (rows[3 * i + 1], Int(rows[3 * i + 2])) }
            let phrases = number(), phraseCount = number()
            phraseAt = sums(bytes(phrases))
            phraseLetters = shorts(phraseCount)
            phraseSounds = shorts(phraseCount)
            for _ in 0..<number() {
                let row = shorts(3), rest = bytes(2)
                near[Self.key(row[0], row[1], rest[0] == 1)] = (Int(row[2]), Int(rest[1]))
            }
        }

        private static func key(_ c: UInt16, _ other: UInt16, _ after: Bool) -> UInt64 { UInt64(c) << 17 | UInt64(other) << 1 | (after ? 1 : 0) }

        private func search(_ text: ArraySlice<UInt16>, _ letters: [UInt16], _ starts: [Int]) -> Int {
            var lo = 0, hi = starts.count - 2
            while lo <= hi {
                let mid = (lo + hi) / 2, from = starts[mid], size = starts[mid + 1] - from
                var order = 0, k = 0
                while order == 0, k < text.count, k < size {
                    order = Int(text[text.startIndex + k]) - Int(letters[from + k])
                    k += 1
                }
                if order == 0 { order = text.count - size }
                if order == 0 { return mid }
                if order < 0 { hi = mid - 1 } else { lo = mid + 1 }
            }
            return -1
        }

        func find(_ text: ArraySlice<UInt16>) -> Int { search(text, letters, word) }
        func phrase(_ text: ArraySlice<UInt16>) -> Int { search(text, phraseLetters, phraseAt) }
        func phraseSound(_ which: Int, _ place: Int) -> Int { Int(phraseSounds[phraseAt[which] + place]) }
        func link(_ before: Int, _ after: Int) -> Int { Int(Int8(bitPattern: links[before * contexts + after])) * 96 }
        func kana(_ entry: Int) -> [UInt16] { kanaBytes[kanaAt[entry]..<kanaAt[entry + 1]].map { UInt16($0) + 0x30A0 } }
        func simple(_ c: UInt16) -> UInt16 { characters[c]?.simple ?? c }
        func sound(_ c: UInt16) -> Int { characters[c]?.sound ?? -1 }
        func neighbour(_ c: UInt16, _ other: UInt16, _ after: Bool) -> (sound: Int, sure: Int) { near[Self.key(c, other, after)] ?? (-1, 0) }
    }
}
