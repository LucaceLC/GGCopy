// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "GGCopy",
    platforms: [.macOS(.v13)],
    targets: [
        // Core: pure logic (selection geometry, hotkey parsing, annotation model)
        // No AppKit dependency so it is unit-testable.
        .target(
            name: "GGCopyCore",
            path: "Sources/GGCopyCore"
        ),
        // App: macOS native executable (AppKit + ScreenCaptureKit)
        .executableTarget(
            name: "GGCopy",
            dependencies: ["GGCopyCore"],
            path: "Sources/GGCopy"
        ),
        .testTarget(
            name: "GGCopyCoreTests",
            dependencies: ["GGCopyCore"],
            path: "Tests/GGCopyCoreTests"
        ),
    ]
)
