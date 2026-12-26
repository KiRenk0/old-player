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
        // The voice separation out of shared/sing/voice.h. Has to keep up with the music in debug builds as well.
        .target(
            name: "CVoice",
            cxxSettings: [
                .unsafeFlags(["-O3", "-ffp-contract=fast"])
            ],
            linkerSettings: [
                .linkedLibrary("c++")
            ]
        ),
        .target(
            name: "OldPlayerCore",
            dependencies: ["CVoice"],
            linkerSettings: [
                .linkedLibrary("sqlite3")
            ]
        ),
        .testTarget(
            name: "OldPlayerCoreTests",
            dependencies: ["OldPlayerCore", "CVoice"]
        )
    ],
    cxxLanguageStandard: .cxx20
)
