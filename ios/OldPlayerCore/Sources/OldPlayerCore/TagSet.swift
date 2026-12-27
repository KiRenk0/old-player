import Foundation

/// A song's tags beyond the ones the library has columns for. Names are in capitals. The same as `TagSet.cs` / `TagSet.kt`.
public struct TagSet: Hashable, Codable, Sendable {
    public static let empty = TagSet(stored: [:])

    private var map: [String: String]

    /// Rows as they were stored.
    public init(stored rows: [String: String]) { map = rows }

    public var count: Int { map.count }
    public var items: [(name: String, value: String)] { map.keys.sorted().map { (name: $0, value: map[$0] ?? "") } }
    public var asDictionary: [String: String] { map }
    public subscript(name: String) -> String? { map.isEmpty ? nil : map[name.uppercased()] }

    private static let most = 64
    private static let longestValue = 1000

    // Kept elsewhere: in columns, in the lyric view, or as the cover.
    private static let elsewhere: Set<String> = [
        "TITLE", "ARTIST", "ALBUM", "ALBUMARTIST", "ALBUM ARTIST", "ALBUM_ARTIST", "GENRE", "COMPOSER", "YEAR", "TRACK", "TRACKNUMBER", "DISC", "DISCNUMBER",
        "UNSYNCEDLYRICS", "UNSYNCED LYRICS", "SYNCEDLYRICS", "METADATA_BLOCK_PICTURE", "COVERART", "COVERARTMIME",
        // What containers say about themselves.
        "MAJOR_BRAND", "MINOR_VERSION", "COMPATIBLE_BRANDS", "HANDLER_NAME", "VENDOR_ID", "CREATION_TIME"
    ]
    private static let elsewhereStarts = ["LYRICS", "REPLAYGAIN_", "ITUN", "COVER ART"]

    /// TagLib and FFmpeg call some tags differently; TagLib's names win.
    private static let sameAs: [String: String] = [
        "PUBLISHER": "LABEL", "ENCODER": "ENCODING", "ENCODED_BY": "ENCODEDBY", "ENCODED-BY": "ENCODEDBY", "TRACKTOTAL": "TOTALTRACKS", "DISCTOTAL": "TOTALDISCS",
        "ALBUM-SORT": "ALBUMSORT", "ARTIST-SORT": "ARTISTSORT", "TITLE-SORT": "TITLESORT", "SORT_ALBUM": "ALBUMSORT", "SORT_ARTIST": "ARTISTSORT", "SORT_NAME": "TITLESORT",
        "TBPM": "BPM", "TMPO": "BPM", "TSRC": "ISRC", "TMOO": "MOOD", "TKEY": "INITIALKEY", "TEXT": "LYRICIST", "TPE4": "REMIXER", "TMED": "MEDIA",
        "TIT3": "SUBTITLE", "TDOR": "ORIGINALDATE", "GRP1": "GROUPING",
        "MUSICBRAINZ ALBUM ID": "MUSICBRAINZ_ALBUMID", "MUSICBRAINZ ARTIST ID": "MUSICBRAINZ_ARTISTID", "MUSICBRAINZ ALBUM ARTIST ID": "MUSICBRAINZ_ALBUMARTISTID",
        "MUSICBRAINZ RELEASE GROUP ID": "MUSICBRAINZ_RELEASEGROUPID", "MUSICBRAINZ RELEASE TRACK ID": "MUSICBRAINZ_RELEASETRACKID", "MUSICBRAINZ TRACK ID": "MUSICBRAINZ_TRACKID",
        "MUSICBRAINZ DISC ID": "MUSICBRAINZ_DISCID", "ACOUSTID ID": "ACOUSTID_ID", "ACOUSTID FINGERPRINT": "ACOUSTID_FINGERPRINT"
    ]

    static func nameOf(_ raw: String) -> String {
        var name = raw.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        if name.hasPrefix("WM/") { name = String(name.dropFirst(3)) }
        return sameAs[name] ?? name
    }

    /// Picks what is worth keeping from everything a file says. Repeated names become one value, joined with " / ".
    public static func from(_ raw: [(String, String)]) -> TagSet { from(raw, whole: false) }

    /// Copying tags between files does not use the database limits on value length or field count.
    public static func from(_ raw: [(String, String)], whole: Bool) -> TagSet {
        let edges = CharacterSet(charactersIn: "\0 \r\n")
        var kept: [String: [String]] = [:]
        for (rawName, rawValue) in raw {
            var name = nameOf(rawName)
            var value = rawValue.trimmingCharacters(in: edges)
            // "3/12" holds the album's length as well, which has no column.
            if ["TRACK", "TRACKNUMBER", "DISC", "DISCNUMBER"].contains(name), let slash = value.firstIndex(of: "/"), slash > value.startIndex {
                name = name.hasPrefix("T") ? "TOTALTRACKS" : "TOTALDISCS"
                value = String(value[value.index(after: slash)...].trimmingCharacters(in: CharacterSet(charactersIn: " ")).drop(while: { $0 == "0" }))
            }
            if name.isEmpty || name.count > 60 || value.isEmpty || value.unicodeScalars.contains("\u{FFFD}") || elsewhere.contains(name)
                || elsewhereStarts.contains(where: { name.hasPrefix($0) }) { continue }
            if name == "DATE" && value.count <= 4 { continue } // the year has its own column
            if !whole { value = String(value.prefix(longestValue)) }
            if !(kept[name]?.contains(value) ?? false) { kept[name, default: []].append(value) }
        }
        var rows: [String: String] = [:]
        for name in kept.keys.sorted().prefix(whole ? kept.count : most) { rows[name] = kept[name]?.joined(separator: " / ") }
        return TagSet(stored: rows)
    }
}
