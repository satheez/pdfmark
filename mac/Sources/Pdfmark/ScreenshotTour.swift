import AppKit
import PdfmarkKit
import SwiftUI

/// `PDFMARK_SCREENSHOTS=<folder>`: makes the sample files, opens each screen with them, saves a PNG
/// of the window for each with `screencapture`, then quits. The GitHub build runs this to make the
/// README pictures.
@MainActor
enum ScreenshotTour {
    static var folder: URL? {
        guard let path = ProcessInfo.processInfo.environment["PDFMARK_SCREENSHOTS"], !path.isEmpty else { return nil }
        return URL(fileURLWithPath: path, isDirectory: true)
    }

    private static var log = ""

    static func run(into folder: URL) async {
        let fm = FileManager.default
        try? fm.createDirectory(at: folder, withIntermediateDirectories: true)
        let model = AppModel.shared
        model.language = "en"
        NSApp.appearance = NSAppearance(named: .aqua)

        let work = fm.temporaryDirectory.appendingPathComponent("Pdfmark samples", isDirectory: true)
        try? fm.removeItem(at: work)
        try? fm.createDirectory(at: work, withIntermediateDirectories: true)
        let report = work.appendingPathComponent("Annual report.pdf")
        let scan = work.appendingPathComponent("Scanned letter.pdf")
        let form = work.appendingPathComponent("Application form.pdf")
        let photo = work.appendingPathComponent("Holiday photo.jpg")
        let made = Samples.report(report) && Samples.scan(scan) && Samples.form(form)
            && (Samples.photo(width: 1600, height: 1200).map { Samples.write($0, .jpeg, to: photo) } ?? false)
        note("Samples: \(made)", folder)
        model.clearRecents()
        for url in [form, scan, report] { model.addRecent(url) }

        try? await Task.sleep(for: .seconds(1))
        guard let window = NSApp.windows.first(where: { $0.isVisible && $0.canBecomeMain }) else {
            note("No window", folder); NSApp.terminate(nil); return
        }
        window.setContentSize(NSSize(width: 1440, height: 900))
        window.center()
        NSApp.activate(ignoringOtherApps: true)

        await capture(window, as: "mac-home.png", in: folder)

        model.open([report])
        await capture(window, as: "mac-viewer.png", in: folder)

        model.go(.tool("merge"), with: [report, scan, photo])
        await capture(window, as: "mac-merge.png", in: folder)

        model.go(.tool("compress"), with: [scan, report])
        await capture(window, as: "mac-compress.png", in: folder)

        model.go(.tool("organise"), with: [report])
        await capture(window, as: "mac-organise.png", in: folder)

        model.go(.tool("sign"), with: [report])
        await capture(window, as: "mac-sign.png", in: folder)

        model.go(.tool("fill"), with: [form])
        await capture(window, as: "mac-fill.png", in: folder)

        model.go(.tool("split"), with: [report])
        await capture(window, as: "mac-split.png", in: folder)

        model.language = "ta"
        model.go(.home)
        await capture(window, as: "mac-tamil.png", in: folder)
        model.language = "en"

        NSApp.appearance = NSAppearance(named: .darkAqua)
        model.open([report])
        await capture(window, as: "mac-dark.png", in: folder)

        note("Done", folder)
        model.clearRecents()
        try? fm.removeItem(at: work)
        NSApp.terminate(nil)
    }

    private static func capture(_ window: NSWindow, as name: String, in folder: URL) async {
        try? await Task.sleep(for: .milliseconds(2500))
        window.displayIfNeeded()
        let file = folder.appendingPathComponent(name)
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        process.arguments = ["-x", "-o", "-l\(window.windowNumber)", file.path]
        await withCheckedContinuation { (done: CheckedContinuation<Void, Never>) in
            process.terminationHandler = { _ in done.resume() }
            do { try process.run() } catch { process.terminationHandler = nil; done.resume() }
        }
        let waiting = AppModel.shared.pending.filter { !$0.value.isEmpty }.keys.sorted()
        note((FileManager.default.fileExists(atPath: file.path) ? "Saved \(name)" : "Could not save \(name)")
            + (waiting.isEmpty ? "" : " (files not taken: \(waiting.joined(separator: ", ")))"), folder)
    }

    private static func note(_ line: String, _ folder: URL) {
        log += line + "\n"
        try? log.write(to: folder.appendingPathComponent("screenshots.log"), atomically: true, encoding: .utf8)
    }
}
