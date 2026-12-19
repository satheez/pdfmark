import AppKit
import SwiftUI

/// `Pdfmark --self-test <folder>` runs every tool on made-up files without a window (the GitHub
/// build runs it). Otherwise the app starts normally.
@main
enum Main {
    @MainActor static func main() {
        let args = CommandLine.arguments
        if let i = args.firstIndex(of: "--self-test") {
            let folder = i + 1 < args.count ? args[i + 1] : NSTemporaryDirectory() + "pdfmark-self-test"
            exit(SelfTest.run(folder: URL(fileURLWithPath: folder, isDirectory: true)))
        }
        PdfmarkApp.main()
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    @MainActor func applicationWillTerminate(_ notification: Notification) {
        AppModel.shared.cleanUp()
    }

    /// Double-clicked PDFs, "Open with" and files dropped on the Dock icon.
    @MainActor func application(_ application: NSApplication, open urls: [URL]) {
        AppModel.shared.open(urls)
    }
}

struct PdfmarkApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = AppModel.shared

    var body: some Scene {
        WindowGroup("Pdfmark", id: "main") {
            ContentView()
                .environmentObject(model)
                .frame(minWidth: 1000, minHeight: 640)
        }
        .defaultSize(width: 1280, height: 840)
        .windowResizability(.contentMinSize)
        .commands {
            CommandGroup(replacing: .newItem) {
                Button(model.t("home.open")) {
                    let urls = model.choose(pdf: true, images: false, multiple: false)
                    if !urls.isEmpty { model.open(urls) }
                }
                .keyboardShortcut("o", modifiers: .command)
                Button(model.t("common.back")) { model.go(.home) }
                    .keyboardShortcut("0", modifiers: .command)
            }
        }
    }
}
