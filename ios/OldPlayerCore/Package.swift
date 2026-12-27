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
        // Built by native/build-media-ios.sh for device, simulator and macOS tests.
        .binaryTarget(name: "OPMedia", path: "Frameworks/OPMedia.xcframework"),
        .target(
            name: "CMedia",
            dependencies: ["OPMedia"],
            cxxSettings: [.headerSearchPath("../../Frameworks/include")],
            linkerSettings: [.linkedLibrary("c++")]
        ),
        .target(
            name: "OldPlayerCore",
            dependencies: ["CVoice", "CMedia"],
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
