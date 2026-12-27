import Foundation

/// What the system's metadata keys are called in `TagSet`. Names follow TagLib's property map, as on Windows and Android, so
/// a search written on one side finds the same songs on the others.
public enum ExtraTags {
    private static let id3: [String: String] = [
        "TBPM": "BPM", "TCOP": "COPYRIGHT", "TPUB": "LABEL", "TIT1": "CONTENTGROUP", "GRP1": "GROUPING", "TIT3": "SUBTITLE", "TKEY": "INITIALKEY",
        "TLAN": "LANGUAGE", "TMOO": "MOOD", "TEXT": "LYRICIST", "TPE3": "CONDUCTOR", "TPE4": "REMIXER", "TSRC": "ISRC", "TDRC": "DATE",
        "TDOR": "ORIGINALDATE", "TENC": "ENCODEDBY", "TSSE": "ENCODING", "TMED": "MEDIA", "TSOA": "ALBUMSORT", "TSOP": "ARTISTSORT", "TSOT": "TITLESORT",
        "TSO2": "ALBUMARTISTSORT", "TCMP": "COMPILATION", "TRCK": "TRACKNUMBER", "TPOS": "DISCNUMBER"
    ]
    private static let apple: [String: String] = [
        "\u{00A9}CMT": "COMMENT", "CPRT": "COPYRIGHT", "\u{00A9}GRP": "GROUPING", "\u{00A9}DAY": "DATE", "\u{00A9}TOO": "ENCODING", "TMPO": "BPM",
        "SOAL": "ALBUMSORT", "SOAR": "ARTISTSORT", "SONM": "TITLESORT", "SOAA": "ALBUMARTISTSORT"
    ]

    /// Nil for keys that are kept elsewhere or mean nothing here. `space` and `key` are the two halves of an identifier such
    /// as "id3/TBPM"; `info` is the name the file itself gave to a TXXX or COMM frame.
    public static func name(space: String, key: String, info: String?) -> String? {
        let key = (key.removingPercentEncoding ?? key).uppercased()
        switch space.lowercased() {
        case "id3", "org.id3":
            if key == "TXXX" || key == "TXX" { return info }
            if key == "COMM" { return (info ?? "").isEmpty ? "COMMENT" : nil }
            return id3[key]
        case "itsk", "com.apple.itunes":
            return apple[key]
        case "itlk":
            // Free-form tags are "com.apple.iTunes.NAME".
            return key.hasPrefix("COM.APPLE.ITUNES.") ? String(key.dropFirst(17)) : key
        case "vorb", "vorbis", "org.xiph.vorbis-comment", "caaf", "info":
            return key
        default:
            return nil
        }
    }
}
