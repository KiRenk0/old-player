// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "OldPlayerCore",
    platforms: [
        .iOS(.v17),
        .macOS(.v14)
    ],
    products: [
        .library(
            name: "OldPlayerCore",
            targets: ["OldPlayerCore"]
        )
    ],
    targets: [
        .target(
            name: "OldPlayerCore",
            linkerSettings: [
                .linkedLibrary("sqlite3")
            ]
        ),
        .testTarget(
            name: "OldPlayerCoreTests",
            dependencies: ["OldPlayerCore"]
        )
    ]
)
