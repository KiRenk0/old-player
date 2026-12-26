import Foundation
#if canImport(Darwin)
import Darwin
#endif

public enum CastKind: String, Sendable {
    case dlna
    case airPlay
}

public struct CastDevice: Identifiable, Hashable, Sendable {
    public let id: String
    public let name: String
    public let kind: CastKind
    public let address: String
    public let controlUrl: String

    public init(id: String, name: String, kind: CastKind, address: String, controlUrl: String = "") {
        self.id = id
        self.name = name
        self.kind = kind
        self.address = address
        self.controlUrl = controlUrl
    }
}

/// DLNA SSDP discovery + SOAP AVTransport control + HTTP Range/MIME helpers.
/// Exact port of `DlnaCaster.kt` and `CastMediaServer.kt` helpers.
public enum DlnaCaster {
    private static let avTransport = "urn:schemas-upnp-org:service:AVTransport:1"

    public static func mimeTypeFor(_ fileName: String) -> String {
        switch (fileName as NSString).pathExtension.lowercased() {
        case "mp3": return "audio/mpeg"
        case "flac": return "audio/flac"
        case "m4a", "mp4", "aac", "alac": return "audio/mp4"
        case "ogg", "oga", "opus": return "audio/ogg"
        case "wav": return "audio/wav"
        case "aif", "aiff": return "audio/aiff"
        case "wma": return "audio/x-ms-wma"
        default: return "application/octet-stream"
        }
    }

    public static func parseRange(header: String?, total: Int64) -> (start: Int64, end: Int64)? {
        guard let header = header?.trimmingCharacters(in: .whitespaces),
              header.lowercased().hasPrefix("bytes="),
              total > 0 else { return nil }
        let spec = String(header.dropFirst(6)).split(separator: ",").first.map { String($0).trimmingCharacters(in: .whitespaces) } ?? ""
        guard let dash = spec.firstIndex(of: "-") else { return nil }
        let a = spec[..<dash].trimmingCharacters(in: .whitespaces)
        let b = spec[spec.index(after: dash)...].trimmingCharacters(in: .whitespaces)
        if a.isEmpty {
            guard let suffix = Int64(b), suffix > 0 else { return nil }
            return (max(0, total - suffix), total - 1)
        }
        guard let start = Int64(a), start >= 0, start < total else { return nil }
        let end = Int64(b).map { min($0, total - 1) } ?? (total - 1)
        return end >= start ? (start, end) : nil
    }

    public static func parseDeviceXml(locationUrl: String, xml: String) -> CastDevice? {
        guard let name = firstCapture(#"<friendlyName[^>]*>([^<]+)</friendlyName>"#, in: xml),
              !name.isEmpty else { return nil }
        let udn = firstCapture(#"<UDN[^>]*>([^<]+)</UDN>"#, in: xml) ?? locationUrl
        guard let serviceRange = try? NSRegularExpression(pattern: #"<service[^>]*>(.*?)</service>"#, options: [.caseInsensitive, .dotMatchesLineSeparators]) else {
            return nil
        }
        let ns = xml as NSString
        let matches = serviceRange.matches(in: xml, range: NSRange(location: 0, length: ns.length))
        var controlPath: String?
        for m in matches {
            let block = ns.substring(with: m.range(at: 1))
            if block.range(of: "AVTransport", options: .caseInsensitive) != nil {
                controlPath = firstCapture(#"<controlURL[^>]*>([^<]+)</controlURL>"#, in: block)
                if controlPath != nil { break }
            }
        }
        guard let ctrl = controlPath,
              let base = URL(string: locationUrl),
              let resolved = URL(string: ctrl, relativeTo: base)?.absoluteURL else {
            return nil
        }
        return CastDevice(id: udn, name: name, kind: .dlna, address: base.host ?? "", controlUrl: resolved.absoluteString)
    }

    public static func buildSetUriSoap(mediaUrl: String, track: Track, mimeType: String) -> String {
        let didl = """
        <DIDL-Lite xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/"><item id="1" parentID="0" restricted="1"><dc:title>\(esc(track.displayTitle))</dc:title><dc:creator>\(esc(track.displayArtist))</dc:creator><upnp:album>\(esc(track.displayAlbum))</upnp:album><upnp:class>object.item.audioItem.musicTrack</upnp:class><res protocolInfo="http-get:*:\(mimeType):*">\(esc(mediaUrl))</res></item></DIDL-Lite>
        """
        return buildSoap(
            action: "SetAVTransportURI",
            body: "<InstanceID>0</InstanceID><CurrentURI>\(esc(mediaUrl))</CurrentURI><CurrentURIMetaData>\(esc(didl))</CurrentURIMetaData>"
        )
    }

    public static func buildSoap(action: String, body: String) -> String {
        """
        <?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/"><s:Body><u:\(action) xmlns:u="\(avTransport)">\(body)</u:\(action)></s:Body></s:Envelope>
        """
    }

    public static func discover(timeoutMs: Int = 2500) async -> [CastDevice] {
        let locations = await Task.detached(priority: .utility) { () -> [String] in
            var found: [String] = []
            var seen = Set<String>()
            #if canImport(Darwin)
            let fd = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
            guard fd >= 0 else { return [] }
            defer { close(fd) }

            var tv = timeval(tv_sec: 0, tv_usec: 400_000)
            setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))

            var dest = sockaddr_in()
            dest.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
            dest.sin_family = sa_family_t(AF_INET)
            dest.sin_port = UInt16(1900).bigEndian
            inet_pton(AF_INET, "239.255.255.250", &dest.sin_addr)

            let msg = "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n\r\n"
            let msgBytes = Array(msg.utf8)
            _ = withUnsafePointer(to: &dest) { ptr in
                ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sa in
                    sendto(fd, msgBytes, msgBytes.count, 0, sa, socklen_t(MemoryLayout<sockaddr_in>.size))
                }
            }

            let deadline = Date().addingTimeInterval(Double(timeoutMs) / 1000.0)
            var buf = [UInt8](repeating: 0, count: 2048)
            while Date() < deadline {
                let n = recv(fd, &buf, buf.count, 0)
                if n <= 0 { continue }
                let text = String(decoding: buf.prefix(n), as: UTF8.self)
                for line in text.split(whereSeparator: { $0 == "\r" || $0 == "\n" }) {
                    let trimmed = line.trimmingCharacters(in: .whitespaces)
                    if trimmed.lowercased().hasPrefix("location:") {
                        let loc = String(trimmed.dropFirst(9)).trimmingCharacters(in: .whitespaces)
                        if !loc.isEmpty && seen.insert(loc).inserted {
                            found.append(loc)
                        }
                    }
                }
            }
            #endif
            return found
        }.value

        var devices: [CastDevice] = []
        for loc in locations {
            guard let url = URL(string: loc) else { continue }
            var req = URLRequest(url: url)
            req.timeoutInterval = 5
            if let (data, resp) = try? await URLSession.shared.data(for: req),
               let http = resp as? HTTPURLResponse, (200...299).contains(http.statusCode),
               let dev = parseDeviceXml(locationUrl: loc, xml: String(decoding: data, as: UTF8.self)) {
                devices.append(dev)
            }
        }
        return devices
    }

    public static func castTrack(device: CastDevice, mediaUrl: String, track: Track) async throws {
        let fileName = (track.uri as NSString).lastPathComponent
        let mime = mimeTypeFor(fileName)
        try await sendSoap(controlUrl: device.controlUrl, action: "SetAVTransportURI", xml: buildSetUriSoap(mediaUrl: mediaUrl, track: track, mimeType: mime))
        try await sendSoap(controlUrl: device.controlUrl, action: "Play", xml: buildSoap(action: "Play", body: "<InstanceID>0</InstanceID><Speed>1</Speed>"))
    }

    public static func pause(device: CastDevice) async throws {
        try await sendSoap(controlUrl: device.controlUrl, action: "Pause", xml: buildSoap(action: "Pause", body: "<InstanceID>0</InstanceID>"))
    }

    public static func resume(device: CastDevice) async throws {
        try await sendSoap(controlUrl: device.controlUrl, action: "Play", xml: buildSoap(action: "Play", body: "<InstanceID>0</InstanceID><Speed>1</Speed>"))
    }

    public static func stop(device: CastDevice) async throws {
        try await sendSoap(controlUrl: device.controlUrl, action: "Stop", xml: buildSoap(action: "Stop", body: "<InstanceID>0</InstanceID>"))
    }

    private static func sendSoap(controlUrl: String, action: String, xml: String) async throws {
        guard let url = URL(string: controlUrl) else { throw URLError(.badURL) }
        var req = URLRequest(url: url)
        req.httpMethod = "POST"
        req.timeoutInterval = 8
        req.setValue("text/xml; charset=utf-8", forHTTPHeaderField: "Content-Type")
        req.setValue("\"\(avTransport)#\(action)\"", forHTTPHeaderField: "SOAPACTION")
        req.httpBody = xml.data(using: .utf8)
        let (_, resp) = try await URLSession.shared.data(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        guard (200...299).contains(code) else {
            throw NSError(domain: "DlnaCaster", code: code, userInfo: [NSLocalizedDescriptionKey: "DLNA \(action) failed (\(code))"])
        }
    }

    private static func esc(_ s: String) -> String {
        s.replacingOccurrences(of: "&", with: "&amp;")
            .replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;")
            .replacingOccurrences(of: "\"", with: "&quot;")
    }

    private static func firstCapture(_ pattern: String, in text: String) -> String? {
        guard let re = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return nil }
        let ns = text as NSString
        guard let m = re.firstMatch(in: text, range: NSRange(location: 0, length: ns.length)),
              m.range(at: 1).location != NSNotFound else { return nil }
        return ns.substring(with: m.range(at: 1)).trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
