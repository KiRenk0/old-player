import Foundation

/// All the editable tags, including fields with columns of their own. Names follow TagLib's property map.
public enum TagFields {
    public static let known = ["TITLE", "ARTIST", "ALBUM", "ALBUMARTIST", "TRACKNUMBER", "TOTALTRACKS", "DISCNUMBER", "TOTALDISCS", "DATE", "GENRE", "COMPOSER", "COMMENT", "LABEL", "COPYRIGHT", "ISRC", "BPM", "MOOD", "LYRICIST", "CONDUCTOR", "REMIXER", "GROUPING"]
    public static func nameOf(_ text: String) -> String {
        let key = TagSet.nameOf(text)
        switch key {
        case "ALBUM ARTIST", "ALBUM_ARTIST": return "ALBUMARTIST"
        case "TRACK", "TRACK NUMBER": return "TRACKNUMBER"
        case "DISC", "DISC NUMBER": return "DISCNUMBER"
        case "YEAR": return "DATE"
        default: return key
        }
    }
    public static func of(_ song: Track) -> [String: String] {
        var tags = song.tags.asDictionary
        for (key, value) in [("TITLE", song.title), ("ARTIST", song.artist), ("ALBUM", song.album), ("ALBUMARTIST", song.albumArtist), ("GENRE", song.genre), ("COMPOSER", song.composer)] where !value.isEmpty { tags[key] = value }
        if tags["DATE"] == nil && song.year > 0 { tags["DATE"] = String(song.year) }
        if song.trackNo > 0 { tags["TRACKNUMBER"] = String(song.trackNo) }
        if song.discNo > 0 { tags["DISCNUMBER"] = String(song.discNo) }
        return tags
    }
    public static func gainTags(_ song: Track) -> [String: String] {
        var tags: [String: String] = [:]
        func put(_ key: String, _ value: Double?, _ format: String) {
            if let value, value.isFinite { tags[key] = String(format: format, value) }
        }
        put("REPLAYGAIN_TRACK_GAIN", song.trackGain, "%.2f dB"); put("REPLAYGAIN_TRACK_PEAK", song.trackPeak, "%.6f")
        put("REPLAYGAIN_ALBUM_GAIN", song.albumGain, "%.2f dB"); put("REPLAYGAIN_ALBUM_PEAK", song.albumPeak, "%.6f")
        return tags
    }
    public static func put(_ song: Track, _ tags: [String: String]) -> Track {
        func val(_ key: String) -> String { tags[key] ?? "" }
        func num(_ key: String) -> Int { Int(min(99999, max(0, TitleFormat.int(val(key))))) }
        var t = song
        t.title = val("TITLE"); t.artist = val("ARTIST"); t.album = val("ALBUM"); t.albumArtist = val("ALBUMARTIST"); t.genre = val("GENRE"); t.composer = val("COMPOSER")
        t.trackNo = num("TRACKNUMBER"); t.discNo = num("DISCNUMBER")
        let date = val("DATE")
        t.year = date.count >= 4 ? Int(TitleFormat.int(String(date.prefix(4)))) : 0
        t.tags = TagSet.from(tags.map { ($0.key, $0.value) })
        return t
    }
}

public enum TagAction: String, CaseIterable, Codable, Sendable { case set, remove, keep, replace, guess, number, caseText = "case", trim }

public struct TagStep: Equatable, Sendable {
    public var action: TagAction
    public var field, text, with: String
    public init(_ action: TagAction, field: String = "", text: String = "", with: String = "") {
        self.action = action; self.field = field; self.text = text; self.with = with
    }
}

public struct TagChange: Equatable, Sendable {
    public let track: Track
    public let field, old, new: String
}

/// Steps see the results of earlier steps. The preview and the actual write consume the same changes.
public enum TagScript {
    public static func write(_ steps: [TagStep]) -> String {
        let rows = steps.map { ["do": $0.action.rawValue, "field": $0.field, "text": $0.text, "with": $0.with] }
        guard let data = try? JSONSerialization.data(withJSONObject: rows, options: [.sortedKeys, .withoutEscapingSlashes]) else { return "[]" }
        return String(decoding: data, as: UTF8.self)
    }
    public static func read(_ json: String) -> [TagStep] {
        guard let list = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [Any] else { return [] }
        return list.compactMap { value in
            guard let row = value as? [String: Any], let action = TagAction(rawValue: row["do"] as? String ?? "") else { return nil }
            return TagStep(action, field: row["field"] as? String ?? "", text: row["text"] as? String ?? "", with: row["with"] as? String ?? "")
        }
    }

    public static func run(_ songs: [Track], _ steps: [TagStep]) throws -> [TagChange] {
        let before = songs.map(TagFields.of)
        var now = before
        let space = CharacterSet(charactersIn: " ")
        let utc = FormatScene(zone: TimeZone(secondsFromGMT: 0))
        for step in steps {
            let field = TagFields.nameOf(step.field)
            if field.isEmpty && ![TagAction.keep, .guess, .number].contains(step.action) || field == "*" && (step.action == .set || step.action == .number) {
                throw PatternError(Tr("请填写字段名", "A field name is missing"))
            }
            if step.action == .replace && step.text.isEmpty { throw PatternError(Tr("请填写要查找的文字", "The text to look for is missing")) }
            let format = step.action == .set ? try TitleFormat.parse(step.text) : nil
            let guess = step.action == .guess ? try NameGuess.parse(step.text) : nil
            let kept = Set(step.text.components(separatedBy: CharacterSet(charactersIn: ";,")).map(TagFields.nameOf))
            var next: [String: Int64] = [:]
            for i in songs.indices {
                var tags = now[i]
                func put(_ name: String, _ value: String) { tags[name] = value.trimmingCharacters(in: space).isEmpty ? nil : value }
                switch step.action {
                case .set:
                    if let format { put(field, format.apply(TagFields.put(songs[i], tags), scene: utc)) }
                case .guess:
                    for (name, value) in guess?.read(TitleFields.plainPath(songs[i].uri)) ?? [] { put(name, value) }
                case .keep: tags = tags.filter { kept.contains($0.key) }
                case .number:
                    var group = ""
                    if step.with == "album" || step.with == "disc" {
                        let song = TagFields.put(songs[i], tags)
                        let folder = TitleFields.pathParts(TitleFields.plainPath(song.uri)).dropLast().joined(separator: "/")
                        let by = !song.albumArtist.isEmpty || song.album.isEmpty ? song.albumArtist : folder
                        group = by + "\u{1f}" + song.displayAlbum
                        if step.with == "disc" { group += "\u{1f}" + (tags["DISCNUMBER"] ?? "") }
                    }
                    let n = next[group] ?? (step.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? 1 : TitleFormat.int(step.text))
                    next[group] = n + 1
                    put(field.isEmpty ? "TRACKNUMBER" : field, String(n))
                case .remove, .replace, .trim, .caseText:
                    for name in field == "*" ? Array(tags.keys) : [field] {
                        guard let old = tags[name] else { continue }
                        switch step.action {
                        case .remove: tags.removeValue(forKey: name)
                        case .replace: put(name, old.replacingOccurrences(of: step.text, with: step.with, options: .literal))
                        case .trim: put(name, old.replacingOccurrences(of: "[ \t\u{3000}]+", with: " ", options: .regularExpression).trimmingCharacters(in: space))
                        default:
                            switch step.with {
                            case "upper": put(name, old.uppercased())
                            case "lower": put(name, old.lowercased())
                            case "first": put(name, old.prefix(1).uppercased() + old.dropFirst().lowercased())
                            default: put(name, TitleFormat.caps(old, lowerRest: true))
                            }
                        }
                    }
                }
                now[i] = tags
            }
        }
        var changes: [TagChange] = []
        for i in songs.indices {
            for name in Set(before[i].keys).union(now[i].keys).sorted() {
                let old = before[i][name] ?? "", new = now[i][name] ?? ""
                if old != new { changes.append(TagChange(track: songs[i], field: name, old: old, new: new)) }
            }
        }
        return changes
    }
}

/// Reads tags from a path suffix. Only fields are special, punctuation such as [ ] is literal.
public struct NameGuess {
    private let regex: NSRegularExpression
    private let fields: [String]
    public static func parse(_ pattern: String) throws -> NameGuess {
        let parts = pattern.replacingOccurrences(of: "\\", with: "/").components(separatedBy: "%")
        guard parts.count % 2 == 1 else { throw PatternError(Tr("缺少“%”", "Missing “%”")) }
        guard parts.count > 1 else { throw PatternError(Tr("格式里要有 %字段%", "The pattern needs a %field%")) }
        var expression = "(?:^|/)", fields: [String] = []
        for (i, part) in parts.enumerated() {
            if i % 2 == 0 { expression += NSRegularExpression.escapedPattern(for: part); continue }
            let name = TagFields.nameOf(part)
            fields.append(name == "DUMMY" ? "" : name)
            expression += ["TRACKNUMBER", "DISCNUMBER", "DATE", "TOTALTRACKS", "TOTALDISCS"].contains(name) ? "([0-9]+)" : "([^/]+?)"
        }
        return NameGuess(regex: try NSRegularExpression(pattern: expression + "$"), fields: fields)
    }
    public func read(_ path: String) -> [(String, String)]? {
        var parts = TitleFields.pathParts(path)
        guard let file = parts.popLast() else { return nil }
        let value = (parts + [TitleFields.bare(file)]).joined(separator: "/")
        guard let result = regex.firstMatch(in: value, range: NSRange(value.startIndex..., in: value)) else { return nil }
        var tags: [(String, String)] = []
        for (i, key) in fields.enumerated() where !key.isEmpty {
            guard let range = Range(result.range(at: i + 1), in: value) else { continue }
            let text = value[range].trimmingCharacters(in: CharacterSet(charactersIn: " "))
            if !text.isEmpty { tags.append((key, key == "TRACKNUMBER" || key == "DISCNUMBER" ? String(TitleFormat.int(text)) : text)) }
        }
        return tags
    }
}
