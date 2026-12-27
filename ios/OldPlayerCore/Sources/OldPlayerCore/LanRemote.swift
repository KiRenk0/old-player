import Foundation

public final class LanAuth {
    private var tokens = Set<String>()
    public private(set) var pairCode: String
    public var shareLibrary: Bool = false

    public init(fixedCode: String? = nil) {
        self.pairCode = fixedCode ?? String(Int.random(in: 100000...999999))
    }

    public func rotateCode() -> String {
        pairCode = String(Int.random(in: 100000...999999))
        return pairCode
    }

    public func tryPair(code: String?) -> String? {
        guard let code, code.trimmingCharacters(in: .whitespaces) == pairCode else { return nil }
        let tok = (0..<24).map { _ in String(format: "%02x", UInt8.random(in: 0...255)) }.joined()
        tokens.insert(tok)
        return tok
    }

    public func validateToken(_ token: String?) -> Bool {
        guard let token, !token.isEmpty else { return false }
        return tokens.contains(token)
    }

    public func revokeAll() {
        tokens.removeAll()
    }

    public func isRouteAllowed(_ path: String) -> Bool {
        let low = path.lowercased()
        if low.hasPrefix("/api/library") || low.hasPrefix("/api/stream/") || low.hasPrefix("/api/cover/") {
            return shareLibrary
        }
        return true
    }
}
