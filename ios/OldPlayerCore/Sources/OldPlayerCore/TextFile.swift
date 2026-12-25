import Foundation

/// Reads lyric and CUE files, which are often GBK or Shift-JIS with no marker saying so.
/// Exact port of `TextFile.kt`.
public enum TextFile {
    public static func decode(_ data: Data) -> String {
        decode(Array(data))
    }

    public static func decode(_ bytes: [UInt8]) -> String {
        if bytes.count >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF {
            return String(decoding: bytes[3...], as: UTF8.self)
        }
        if bytes.count >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE {
            return String(bytes: bytes[2...], encoding: .utf16LittleEndian) ?? ""
        }
        if bytes.count >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF {
            return String(bytes: bytes[2...], encoding: .utf16BigEndian) ?? ""
        }
        if let utf8 = String(bytes: bytes, encoding: .utf8) {
            return utf8
        }

        // Kana almost never shows up when GBK text is misread as Shift-JIS without errors also appearing,
        // so accept Shift-JIS only when it decodes cleanly and actually contains kana.
        let jis = attempt(bytes, encoding: CFStringEncoding(CFStringEncodings.dosJapanese.rawValue))
            ?? attempt(bytes, encoding: CFStringEncoding(CFStringEncodings.shiftJIS.rawValue))
        if let jis {
            var kana = 0
            var nonAscii = 0
            for scalar in jis.unicodeScalars {
                if scalar.value > 0x7F { nonAscii += 1 }
                if scalar.value >= 0x3041 && scalar.value <= 0x30FE { kana += 1 }
            }
            if kana * 10 > nonAscii {
                return jis
            }
        }

        if let gb = attempt(bytes, encoding: CFStringEncoding(CFStringEncodings.GB_18030_2000.rawValue)) {
            return gb
        }
        if let jis {
            return jis
        }
        if let big5 = attempt(bytes, encoding: CFStringEncoding(CFStringEncodings.big5.rawValue)) {
            return big5
        }
        return String(bytes: bytes, encoding: .isoLatin1) ?? String(decoding: bytes, as: UTF8.self)
    }

    private static func attempt(_ bytes: [UInt8], encoding: CFStringEncoding) -> String? {
        guard !bytes.isEmpty else { return "" }
        guard CFStringIsEncodingAvailable(encoding) else { return nil }
        let cfStr = bytes.withUnsafeBufferPointer { buf -> CFString? in
            guard let base = buf.baseAddress else { return nil }
            return CFStringCreateWithBytes(kCFAllocatorDefault, base, buf.count, encoding, false)
        }
        return cfStr as String?
    }
}
