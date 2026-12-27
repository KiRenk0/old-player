import Foundation
import CryptoKit

public struct AudioJobError: LocalizedError {
    public let errorDescription: String?
    public init(_ reason: String) { errorDescription = reason }
}

/// A decoded CUE range. Positions are rounded separately so adjacent tracks share exactly one boundary.
public final class SongReader {
    public let decoder: MediaFile
    private var remaining: Int64?
    public init(_ song: Track, rate: Int? = nil, channels: Int? = nil, skip: Double = 0) throws {
        guard let url = URL(string: song.uri), url.isFileURL else { throw CocoaError(.fileReadNoPermission) }
        let d = try MediaFile(url, strict: true)
        decoder = d
        let hz = rate ?? d.outputRate
        d.configure(rate: hz, channels: channels ?? d.outputChannels)
        guard hz > 0, (1...64).contains(d.outputChannels) else { throw CocoaError(.fileReadCorruptFile) }
        let start = Double(song.cueStartMs) / 1000 + skip
        if start > 0 { try d.seek(start) }
        if let end = song.cueEndMs {
            let last = (Double(end) * Double(hz) / 1000).rounded()
            remaining = max(0, Int64(last - (start * Double(hz)).rounded()))
        }
    }
    public func read(_ x: inout [Float]) throws -> Int {
        try Task.checkCancellation()
        let channels = decoder.outputChannels
        let frames = min(remaining ?? Int64.max, Int64(x.count / channels))
        if frames == 0 { return 0 }
        let n = try decoder.read(&x, count: Int(frames) * channels)
        guard decoder.damage == 0, n > 0 || remaining == nil else { throw CocoaError(.fileReadCorruptFile) }
        if let left = remaining { remaining = left - Int64(n / channels) }
        return n
    }
}

public enum AudioJobs {
    private static let invalid = AudioJobError(Tr("音频校验失败", "Audio verification failed"))
    private static func validate(_ file: MediaFile, frames: Int64) throws {
        guard frames > 0, file.damage == 0, Double(frames) / Double(file.outputRate) + 1 >= file.seconds else { throw invalid }
    }

    /// The FLAC checksum is over signed little-endian PCM, without frame headers or padding.
    public static func check(_ url: URL) throws -> String {
        let d = try MediaFile(url, strict: true)
        let expected = d.streamInfo?.suffix(16)
        let verify = (1...24).contains(d.bitDepth) && expected?.contains(where: { $0 != 0 }) == true
        let bytes = verify ? (d.bitDepth + 7) / 8 : 0
        let scale = pow(2.0, Double(d.bitDepth - 1))
        var hash = Insecure.MD5(), frames: Int64 = 0
        var x = [Float](repeating: 0, count: 8192 * d.outputChannels)
        var pcm = [UInt8](repeating: 0, count: x.count * bytes)
        while true {
            try Task.checkCancellation()
            let n = try d.read(&x)
            if n == 0 { break }
            frames += Int64(n / d.outputChannels)
            if verify {
                for i in 0..<n {
                    let v = Int((Double(x[i]) * scale).rounded())
                    for j in 0..<bytes { pcm[i * bytes + j] = UInt8(truncatingIfNeeded: v >> (8 * j)) }
                }
                hash.update(data: Data(pcm.prefix(n * bytes)))
            }
        }
        try validate(d, frames: frames)
        if verify, let expected {
            guard Data(hash.finalize()) == expected else { throw invalid }
            return Tr("FLAC 校验和一致", "FLAC checksum matches")
        }
        return Tr("全曲解码通过", "Decoded to the end")
    }

    public struct Comparison {
        public var samples = 0, different = 0
        public var first: Double?, peak: Double = 0
        public var identical: Bool { samples > 0 && different == 0 }
    }

    public static func compare(_ a: Track, _ b: Track) throws -> Comparison {
        let left = try SongReader(a), right = try SongReader(b)
        let rate = left.decoder.outputRate, channels = left.decoder.outputChannels
        for d in [left.decoder, right.decoder] {
            guard d.outputRate == rate, d.outputChannels == channels, !d.isDsd,
                  d.bitDepth <= 24 || d.codec.hasPrefix("pcm_f32") else {
                throw AudioJobError(Tr("需相同采样率、声道数，最多 24 位整数或 32 位浮点", "Use matching rates and channels, up to 24-bit integer or 32-bit float"))
            }
        }
        var x = [Float](repeating: 0, count: channels * 8192), y = x
        var result = Comparison(), readA: Int64 = 0, readB: Int64 = 0
        while true {
            let n = try left.read(&x), m = try right.read(&y)
            if n == 0 && m == 0 { break }
            readA += Int64(n / channels); readB += Int64(m / channels)
            for i in 0..<max(n, m) {
                let v = i < n ? x[i] : 0, w = i < m ? y[i] : 0
                if i < min(n, m), v == w { continue }
                if result.first == nil { result.first = Double((result.samples + i) / channels) / Double(rate) }
                result.different += 1
                result.peak = max(result.peak, abs(Double(v) - Double(w)))
            }
            result.samples += max(n, m)
        }
        guard readA > 0, readB > 0 else { throw invalid }
        if !a.isCue { try validate(left.decoder, frames: readA) }
        if !b.isCue { try validate(right.decoder, frames: readB) }
        return result
    }

    /// Writes only to a private, new file. The caller publishes it and its optional cue sheet after readback.
    public static func encode(_ songs: [Track], to url: URL, preset p: ConvertPreset, sound: SoundPreset?, lyrics: String?,
                              impulse: @escaping (String, Int) -> [[Float]]? = { _, _ in nil }) throws -> [Double] {
        guard let first = songs.first, !FileManager.default.fileExists(atPath: url.path) else { throw CocoaError(.fileWriteFileExists) }
        let original = try SongReader(first).decoder
        let info = ConvertSource(codec: original.codec, sampleRate: original.sampleRate, channels: original.channels, bitDepth: original.bitDepth, isDsd: original.isDsd, isLossless: original.isLossless)
        let spec = p.specFor(info)
        let rate = spec.rate, channels = spec.channels
        let encoder = try MediaEncoder(url, format: spec.format.rawValue, rate: rate, channels: channels, bits: spec.bits, quality: spec.quality)
        var hash = SHA256(), frames: Int64 = 0, starts = [Double]()
        var x = [Float](repeating: 0, count: channels * 8192)
        for song in songs {
            let reader = try SongReader(song, rate: rate, channels: channels)
            let before = frames
            starts.append(Double(before) / Double(rate))
            let gain = ReplayGain(trackDb: song.trackGain, trackPeak: song.trackPeak, albumDb: song.albumGain, albumPeak: song.albumPeak).linear(mode: p.gain)
            let eq = Equalizer(rate: rate, channels: channels), peq = ParametricEqualizer(rate: rate, channels: channels)
            let chain = EffectChain(rate: rate, channels: channels, equalizer: { eq.run($0, frames: $1) }, parametric: { peq.process($0, frames: $1) }, impulse: impulse)
            if let sound, p.effects {
                eq.set(enabled: sound.eqOn, preampDb: sound.eqPreamp, gainsDb: sound.eqGains)
                peq.set(enabled: sound.peqOn, preampDb: sound.peq.preampDb, bands: sound.peq.bands)
                chain.set(sound.effects)
            }
            let limiter = Limiter(rate: rate, channels: channels)
            let scale = spec.bits == 16 ? 32768.0 : 8388608.0
            while true {
                let n = try reader.read(&x)
                if n == 0 { break }
                if gain != 1 { for i in 0..<n { x[i] *= gain } }
                if p.effects { x.withUnsafeMutableBufferPointer { chain.process($0.baseAddress!, frames: n / channels) } }
                if p.effects || gain > 1 { limiter.process(&x, count: n) }
                for i in 0..<n {
                    guard x[i].isFinite else { throw invalid }
                    if spec.bits == 16 || spec.bits == 24 {
                        x[i] = Float(max(-scale, min(scale - 1, (Double(x[i]) * scale).rounded(.toNearestOrEven))) / scale)
                    }
                    x[i] += 0
                }
                try encoder.write(x, count: n)
                if p.format.isLossless { x.withUnsafeBytes { hash.update(bufferPointer: UnsafeRawBufferPointer(rebasing: $0[..<(n * 4)])) } }
                frames += Int64(n / channels)
            }
            guard frames > before else { throw invalid }
            if !song.isCue { try validate(reader.decoder, frames: frames - before) }
        }
        try encoder.finish()
        var fields = [String: String]()
        if p.tags {
            fields = original.tags.filter { !$0.key.hasPrefix("REPLAYGAIN_") && !["CUESHEET", "ENCODER", "METADATA_BLOCK_PICTURE"].contains($0.key) }
            if p.merge {
                let all = songs.map { TagFields.of($0) }
                fields = TagFields.of(first).filter { key, value in !["TRACKNUMBER", "TOTALTRACKS"].contains(key) && all.allSatisfy { $0[key] == value } }
                fields["TITLE"] = first.displayAlbum
            } else {
                if first.isCue { fields.merge(TagFields.of(first)) { _, b in b } }
                if let lyrics { fields["LYRICS"] = lyrics }
                if !p.effects && p.gain == .off { fields.merge(TagFields.gainTags(first)) { _, b in b } }
            }
        }
        if p.tags || p.cover { try MediaFile.writeNew(url, fields: fields, cover: p.cover ? original.cover : nil) }
        let check = try MediaFile(url, strict: true)
        guard check.outputChannels == channels, check.outputRate == rate else { throw invalid }
        var got: Int64 = 0, verified = SHA256()
        while true {
            try Task.checkCancellation()
            let n = try check.read(&x)
            if n == 0 { break }
            got += Int64(n / channels)
            if p.format.isLossless {
                for i in 0..<n { x[i] += 0 }
                x.withUnsafeBytes { verified.update(bufferPointer: UnsafeRawBufferPointer(rebasing: $0[..<(n * 4)])) }
            }
        }
        try validate(check, frames: got)
        if p.format.isLossless {
            guard frames == got, hash.finalize() == verified.finalize() else { throw invalid }
        } else if abs(got - frames) > Int64(rate / 5) { throw invalid }
        return starts
    }
}
