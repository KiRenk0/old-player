import Darwin
import Foundation
import Network
import OldPlayerCore

/// Ephemeral LAN HTTP server with a random per-session token path and byte-range streaming
/// for casting local tracks to DLNA renderers. Uses Apple `Network.framework` (`NWListener`).
final class CastMediaServer: @unchecked Sendable {
    private var listener: NWListener?
    private let queue = DispatchQueue(label: "com.oldplayer.cast-http")
    private let token: String = (0..<16).map { _ in String(format: "%02x", UInt8.random(in: 0...255)) }.joined()
    private let lock = NSLock()
    private var activeFileUrl: URL?
    private var activeFileSize: Int64 = 0
    private var activeMime: String = "application/octet-stream"
    private(set) var port: UInt16 = 0

    func start() async throws -> UInt16 {
        if let listener, listener.state == .ready, port > 0 { return port }
        stop()
        let params = NWParameters.tcp
        params.allowLocalEndpointReuse = true
        let l = try NWListener(using: params, on: .any)
        self.listener = l

        return try await withCheckedThrowingContinuation { cont in
            var resumed = false
            l.stateUpdateHandler = { [weak self] state in
                guard let self, !resumed else { return }
                switch state {
                case .ready:
                    resumed = true
                    let p = l.port?.rawValue ?? 0
                    self.port = p
                    cont.resume(returning: p)
                case .failed(let err):
                    resumed = true
                    cont.resume(throwing: err)
                default:
                    break
                }
            }
            l.newConnectionHandler = { [weak self] conn in
                self?.handle(connection: conn)
            }
            l.start(queue: queue)
        }
    }

    func setTrack(fileUrl: URL) async throws -> String {
        let p = try await start()
        let attrs = try FileManager.default.attributesOfItem(atPath: fileUrl.path)
        let size = (attrs[.size] as? NSNumber)?.int64Value ?? 0
        let name = fileUrl.lastPathComponent
        lock.lock()
        activeFileUrl = fileUrl
        activeFileSize = size
        activeMime = DlnaCaster.mimeTypeFor(name)
        lock.unlock()

        let ip = Self.localLanIp()
        let encoded = name.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? name
        return "http://\(ip):\(p)/\(token)/\(encoded)"
    }

    func stop() {
        listener?.cancel()
        listener = nil
        port = 0
    }

    private func handle(connection: NWConnection) {
        connection.start(queue: queue)
        connection.receive(minimumIncompleteLength: 1, maximumLength: 8192) { [weak self] data, _, _, error in
            guard let self, error == nil, let data, !data.isEmpty else {
                connection.cancel()
                return
            }
            let reqStr = String(decoding: data, as: UTF8.self)
            let lines = reqStr.components(separatedBy: "\r\n")
            guard let first = lines.first else {
                connection.cancel()
                return
            }
            let parts = first.split(separator: " ")
            guard parts.count >= 2 else {
                connection.cancel()
                return
            }
            let method = String(parts[0]).uppercased()
            let path = String(parts[1])
            var rangeHeader: String?
            for line in lines.dropFirst() {
                if line.lowercased().hasPrefix("range:") {
                    rangeHeader = line.dropFirst(6).trimmingCharacters(in: .whitespaces)
                    break
                }
            }

            self.lock.lock()
            let fileUrl = self.activeFileUrl
            let fileSize = self.activeFileSize
            let mime = self.activeMime
            let tok = self.token
            self.lock.unlock()

            guard path.hasPrefix("/\(tok)/"), let fileUrl,
                  let handle = try? FileHandle(forReadingFrom: fileUrl) else {
                let notFound = Data("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".utf8)
                connection.send(content: notFound, completion: .contentProcessed { _ in connection.cancel() })
                return
            }

            let range = DlnaCaster.parseRange(header: rangeHeader, total: fileSize)
            let start = range?.start ?? 0
            let end = range?.end ?? max(0, fileSize - 1)
            let sendLen = fileSize > 0 ? (end - start + 1) : 0

            var header = range != nil ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n"
            header += "Content-Type: \(mime)\r\n"
            header += "Accept-Ranges: bytes\r\n"
            if range != nil {
                header += "Content-Range: bytes \(start)-\(end)/\(fileSize)\r\n"
            }
            header += "Content-Length: \(sendLen)\r\n"
            header += "Connection: close\r\n\r\n"

            let headerData = Data(header.utf8)
            if method == "HEAD" {
                try? handle.close()
                connection.send(content: headerData, completion: .contentProcessed { _ in connection.cancel() })
                return
            }

            connection.send(content: headerData, completion: .contentProcessed { _ in
                try? handle.seek(toOffset: UInt64(max(0, start)))
                self.streamChunks(connection: connection, handle: handle, remaining: sendLen)
            })
        }
    }

    private func streamChunks(connection: NWConnection, handle: FileHandle, remaining: Int64) {
        if remaining <= 0 {
            try? handle.close()
            connection.send(content: nil, isComplete: true, completion: .contentProcessed { _ in connection.cancel() })
            return
        }
        let chunkSize = Int(min(Int64(64 * 1024), remaining))
        let data = (try? handle.read(upToCount: chunkSize)) ?? Data()
        if data.isEmpty {
            try? handle.close()
            connection.send(content: nil, isComplete: true, completion: .contentProcessed { _ in connection.cancel() })
            return
        }
        let nextRemaining = remaining - Int64(data.count)
        connection.send(content: data, completion: .contentProcessed { [weak self] err in
            if err != nil {
                try? handle.close()
                connection.cancel()
                return
            }
            self?.streamChunks(connection: connection, handle: handle, remaining: nextRemaining)
        })
    }

    static func localLanIp() -> String {
        var addrList: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&addrList) == 0, let first = addrList else { return "127.0.0.1" }
        defer { freeifaddrs(addrList) }

        var fallback: String?
        var ptr: UnsafeMutablePointer<ifaddrs>? = first
        while let current = ptr {
            let iface = current.pointee
            let flags = Int32(iface.ifa_flags)
            if (flags & IFF_UP) != 0, (flags & IFF_LOOPBACK) == 0,
               let addr = iface.ifa_addr, addr.pointee.sa_family == UInt8(AF_INET) {
                var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
                getnameinfo(addr, socklen_t(addr.pointee.sa_len), &hostname, socklen_t(hostname.count), nil, 0, NI_NUMERICHOST)
                let ip = String(cString: hostname)
                let name = String(cString: iface.ifa_name)
                if name == "en0" { return ip }
                if fallback == nil && !ip.isEmpty { fallback = ip }
            }
            ptr = iface.ifa_next
        }
        return fallback ?? "127.0.0.1"
    }
}
