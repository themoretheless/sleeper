// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "Sleeper",
    platforms: [.macOS(.v13)],
    products: [
        .library(name: "SleeperKit", targets: ["SleeperKit"]),
        .executable(name: "sleeper", targets: ["sleeper-cli"]),
        .executable(name: "SleeperApp", targets: ["SleeperApp"]),
    ],
    targets: [
        .target(
            name: "CSleeper",
            path: "Sources/CSleeper",
            publicHeadersPath: "include"
        ),
        .target(
            name: "SleeperKit",
            dependencies: ["CSleeper"],
            path: "Sources/SleeperKit",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("CoreAudio"),
                .linkedFramework("IOKit"),
                .linkedFramework("ServiceManagement"),
                .linkedFramework("UserNotifications"),
            ]
        ),
        .executableTarget(
            name: "sleeper-cli",
            dependencies: ["SleeperKit"],
            path: "Sources/sleeper-cli"
        ),
        .executableTarget(
            name: "SleeperApp",
            dependencies: ["SleeperKit"],
            path: "Sources/SleeperApp"
        ),
        .executableTarget(
            name: "sleeper-selftest",
            dependencies: ["SleeperKit"],
            path: "Sources/sleeper-selftest"
        ),
    ]
)
