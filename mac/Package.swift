// swift-tools-version:5.10
import PackageDescription

let package = Package(
    name: "Lidproof",
    platforms: [.macOS(.v14)],
    targets: [.executableTarget(name: "Lidproof", path: "Sources")]
)
