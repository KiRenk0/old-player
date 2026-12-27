import Foundation

/// Serializable Audio Unit v3 descriptor and chain entry shared by core tests and the iOS AUv3 host.
public struct AuV3PluginDescriptor: Codable, Equatable, Identifiable, Sendable {
    public let componentType: UInt32
    public let componentSubType: UInt32
    public let componentManufacturer: UInt32
    public let name: String
    public let manufacturerName: String

    public var id: String { "\(componentType)-\(componentSubType)-\(componentManufacturer)" }

    public init(componentType: UInt32, componentSubType: UInt32, componentManufacturer: UInt32, name: String, manufacturerName: String) {
        self.componentType = componentType
        self.componentSubType = componentSubType
        self.componentManufacturer = componentManufacturer
        self.name = name
        self.manufacturerName = manufacturerName
    }
}

public struct AuV3ChainEntry: Codable, Equatable, Identifiable, Sendable {
    public let componentType: UInt32
    public let componentSubType: UInt32
    public let componentManufacturer: UInt32
    public let name: String
    public let manufacturerName: String
    public var enabled: Bool
    public var parameters: [String: Float]

    public var id: String { "\(componentType)-\(componentSubType)-\(componentManufacturer)" }

    public init(componentType: UInt32, componentSubType: UInt32, componentManufacturer: UInt32,
                name: String, manufacturerName: String, enabled: Bool = true, parameters: [String: Float] = [:]) {
        self.componentType = componentType
        self.componentSubType = componentSubType
        self.componentManufacturer = componentManufacturer
        self.name = name
        self.manufacturerName = manufacturerName
        self.enabled = enabled
        self.parameters = parameters
    }

    public static func decodeChain(_ json: String) -> [AuV3ChainEntry] {
        guard let data = json.data(using: .utf8), !json.isEmpty else { return [] }
        return (try? JSONDecoder().decode([AuV3ChainEntry].self, from: data)) ?? []
    }

    public static func encodeChain(_ chain: [AuV3ChainEntry]) -> String {
        guard let data = try? JSONEncoder().encode(chain), let s = String(data: data, encoding: .utf8) else { return "[]" }
        return s
    }
}
