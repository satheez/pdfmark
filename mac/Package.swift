// swift-tools-version:5.9
import PackageDescription

// build.sh builds the engine (core/, Rust) into .rust/libpdfmark_core.a before Swift builds.
let engineLibrary = Context.packageDirectory + "/.rust"

let package = Package(
    name: "Pdfmark",
    platforms: [.macOS(.v14)],
    targets: [
        // The engine's C interface (core/include/pdfmark.h).
        .target(name: "CPdfmark", path: "Sources/CPdfmark"),
        // What the Mac app shares with the Windows app: tools, strings, file names and sizes, and
        // calls into the engine. Foundation only, with tests.
        .target(
            name: "PdfmarkKit",
            dependencies: ["CPdfmark"],
            path: "Sources/PdfmarkKit",
            linkerSettings: [
                .unsafeFlags(["-L", engineLibrary]),
                .linkedLibrary("pdfmark_core"),
                .linkedFramework("CoreFoundation"),
                .linkedFramework("Security"),
            ]
        ),
        // The Mac app.
        .executableTarget(name: "Pdfmark", dependencies: ["PdfmarkKit"], path: "Sources/Pdfmark"),
        // Runs the cases in shared/tests, the same ones the Windows tests run, and the engine.
        .testTarget(name: "PdfmarkKitTests", dependencies: ["PdfmarkKit"], path: "Tests/PdfmarkKitTests"),
    ]
)
