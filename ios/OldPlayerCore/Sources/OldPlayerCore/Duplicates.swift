import Foundation

public struct DuplicateGroup: Identifiable, Sendable {
    public let reason: String
    public let tracks: [Track]
    public let recommended: Track
    public var id: String { "\(reason):\(recommended.id):\(tracks.count)" }

    public init(reason: String, tracks: [Track], recommended: Track) {
        self.reason = reason
        self.tracks = tracks
        self.recommended = recommended
    }
}

/// Exact port of `Duplicates.kt` / `Duplicates.cs`.
public enum DuplicateFinder {
    private static let lossless: Set<String> = [
        "FLAC", "ALAC", "WAV", "W64", "RF64", "AIFF", "AIF", "APE", "WV", "WAVPACK",
        "TTA", "TAK", "DSD", "DSF", "DFF", "SHN", "MLP", "TRUEHD"
    ]

    public static func find(_ tracks: [Track]) -> [DuplicateGroup] {
        var groups: [DuplicateGroup] = []
        var claimed = Set<Int64>()

        let metaBuckets = Dictionary(grouping: tracks.filter { !$0.title.trimmingCharacters(in: .whitespaces).isEmpty }) { t in
            "\(t.title.trimmingCharacters(in: .whitespaces).lowercased())\u{001F}\(t.artist.trimmingCharacters(in: .whitespaces).lowercased())"
        }
        for bucket in metaBuckets.values {
            let sorted = bucket.sorted { $0.durationMs < $1.durationMs }
            var cluster: [Track] = []
            for t in sorted {
                if cluster.isEmpty || abs(t.durationMs - cluster[0].durationMs) <= 3000 {
                    cluster.append(t)
                } else {
                    emit(cluster, reason: Tr("标题与艺术家相同", "Same title and artist"), groups: &groups, claimed: &claimed)
                    cluster = [t]
                }
            }
            emit(cluster, reason: Tr("标题与艺术家相同", "Same title and artist"), groups: &groups, claimed: &claimed)
        }

        let sizeBuckets = Dictionary(grouping: tracks.filter { !claimed.contains($0.id) && $0.size > 0 }) { $0.size }
        for bucket in sizeBuckets.values {
            let sorted = bucket.sorted { $0.durationMs < $1.durationMs }
            var cluster: [Track] = []
            for t in sorted {
                if cluster.isEmpty || abs(t.durationMs - cluster[0].durationMs) <= 1000 {
                    cluster.append(t)
                } else {
                    emit(cluster, reason: Tr("文件大小与时长相同", "Same size and length"), groups: &groups, claimed: &claimed)
                    cluster = [t]
                }
            }
            emit(cluster, reason: Tr("文件大小与时长相同", "Same size and length"), groups: &groups, claimed: &claimed)
        }
        return groups
    }

    private static func emit(_ cluster: [Track], reason: String, groups: inout [DuplicateGroup], claimed: inout Set<Int64>) {
        let distinctUris = Set(cluster.map { $0.uri.lowercased() })
        guard distinctUris.count >= 2 else { return }
        let ranked = cluster.sorted { qualityScore($0) > qualityScore($1) }
        groups.append(DuplicateGroup(reason: reason, tracks: ranked, recommended: ranked[0]))
        for t in ranked { claimed.insert(t.id) }
    }

    public static func qualityScore(_ t: Track) -> Int64 {
        let l: Int64 = lossless.contains(t.codec.uppercased()) ? 1_000_000_000 : 0
        return l
            + Int64(t.bitDepth) * 1_000_000
            + Int64(t.sampleRate) * 10
            + Int64(t.bitRate) * 100
            + Int64(t.rating) * 10
            + Int64(t.playCount)
    }
}
