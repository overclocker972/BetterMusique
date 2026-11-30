// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "BetterMusique",
    platforms: [.macOS(.v26)],
    targets: [
        .executableTarget(
            name: "BetterMusique",
            path: "Sources/BetterMusique",
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .testTarget(
            name: "BetterMusiqueTests",
            dependencies: ["BetterMusique"],
            path: "Tests/BetterMusiqueTests",
            swiftSettings: [.swiftLanguageMode(.v6)]
        )
    ]
)
