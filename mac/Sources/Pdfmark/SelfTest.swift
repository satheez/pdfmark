import AppKit
import PDFKit
import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

/// `Pdfmark --self-test <folder>`: makes sample files and runs every tool the way the app does,
/// checks each result with macOS's own PDF reader, and writes self-test.log into the folder.
/// Exits 0 when everything worked.
@MainActor
enum SelfTest {
    static var log = ""
    static var folder = URL(fileURLWithPath: NSTemporaryDirectory())
    static var ok = true

    static func note(_ s: String) {
        print(s)
        log += s + "\n"
        try? log.write(to: folder.appendingPathComponent("self-test.log"), atomically: true, encoding: .utf8)
    }

    static func check(_ label: String, _ good: Bool, _ detail: String = "") {
        note((good ? "✓ " : "✗ ") + label + (detail.isEmpty ? "" : ": " + detail))
        if !good { ok = false }
    }

    static func pages(_ url: URL, password: String? = nil) -> Int {
        guard let doc = PDFDocument(url: url) else { return -1 }
        if doc.isLocked, let password { doc.unlock(withPassword: password) }
        return doc.isLocked ? -2 : doc.pageCount
    }

    static func run(folder: URL) -> Int32 {
        self.folder = folder
        let fm = FileManager.default
        try? fm.createDirectory(at: folder, withIntermediateDirectories: true)
        guard let dir = SharedFiles.locate(), let files = try? SharedFiles.load(from: dir) else {
            note("✗ shared files not found"); return 1
        }
        note("Shared files: \(dir.path)")
        note("Engine \(Engine.version), \(files.tools.count) tools")
        let f = { (name: String) in folder.appendingPathComponent(name) }

        let report = f("report.pdf"), scan = f("scan.pdf"), form = f("form.pdf"), jpg = f("photo.jpg")
        guard Samples.report(report), Samples.scan(scan), Samples.form(form),
              let photo = Samples.photo(width: 1600, height: 1200), Samples.write(photo, .jpeg, to: jpg) else {
            note("✗ couldn't make the sample files"); return 1
        }
        let heic = f("photo.heic")
        let haveHeic = Samples.write(photo, .heic, to: heic, quality: 0.9)

        func run(_ label: String, _ request: [String: Any]) -> Answer? {
            do {
                let a = try Engine.run(request)
                return a
            } catch {
                check(label, false, "\(error)")
                return nil
            }
        }

        // Info and ranges.
        if let info = try? PdfInfo.read(report) { check("info", info.pages == 5 && info.title == "Annual report 2026", "\(info.pages) pages, “\(info.title)”") }
        check("ranges", PageRanges.check("1-2, 4-", count: 5)?.pages == 4)

        // Merge: PDFs, a page range and pictures (HEIC through macOS).
        var inputs: [[String: Any]] = [["path": report.path, "pages": "1-2"], ["path": scan.path], ["path": jpg.path]]
        if haveHeic, let readable = Rendering.engineReadable(heic, workDir: folder) { inputs.append(["path": readable.path, "kind": "image"]) }
        if run("merge", ["op": "merge", "inputs": inputs, "output": f("merged.pdf").path]) != nil {
            check("merge", pages(f("merged.pdf")) == inputs.count + 1, "\(pages(f("merged.pdf"))) pages")
        }

        // Split.
        if let a = run("split", ["op": "split", "path": report.path, "mode": "every", "every": 2, "outputDir": folder.path, "baseName": "Report"]) {
            let outs = a.list("outputs").compactMap { $0["path"] as? String }
            check("split", outs.count == 3 && outs.allSatisfy { pages(URL(fileURLWithPath: $0)) > 0 }, outs.map { URL(fileURLWithPath: $0).lastPathComponent }.joined(separator: ", "))
        }

        // Organise: turn, reorder, blank page.
        if run("organise", ["op": "organise", "sources": [["path": report.path]], "output": f("organised.pdf").path,
                            "pages": [["source": 0, "page": 3, "rotate": 90], ["blank": true], ["source": 0, "page": 1]]]) != nil {
            let doc = PDFDocument(url: f("organised.pdf"))
            check("organise", doc?.pageCount == 3 && doc?.page(at: 0)?.rotation == 90, "rotation \(doc?.page(at: 0)?.rotation ?? -1)")
        }

        // Compress, at a preset and to a target size.
        if let a = run("compress", ["op": "compress", "path": scan.path, "output": f("scan-compressed.pdf").path, "preset": "medium"]) {
            let before = a.int64("inputBytes"), after = a.int64("bytes")
            check("compress", after < before / 2 && pages(f("scan-compressed.pdf")) == 1, "\(Formatting.bytes(before)) → \(Formatting.bytes(after))")
        }
        if let a = run("compress-target", ["op": "compress", "path": scan.path, "output": f("scan-small.pdf").path, "preset": "high", "targetBytes": 300_000]) {
            check("compress to 300 KB", a.bool("fits") && a.int64("bytes") <= 300_000, Formatting.bytes(a.int64("bytes")))
        }

        // Sign: a signature picture and text, Latin and Tamil.
        let sig = f("signature.png")
        let tamil = f("tamil.png")
        if let ink = Samples.photo(width: 300, height: 100), let trimmed = Ink.removeWhite(ink, threshold: 0.6).map(Ink.trim),
           let png = Rendering.png(trimmed), (try? png.write(to: sig)) != nil,
           let t = TextPicture.png("ஒப்புதல்", height: 20, color: .black), (try? t.write(to: tamil)) != nil {
            let items: [[String: Any]] = [
                ["page": 1, "x": 300, "y": 600, "width": 180, "height": 60, "image": sig.path],
                ["page": 1, "x": 60, "y": 560, "width": 200, "height": 18, "text": "Signed by Satheez"],
                ["page": 2, "x": 60, "y": 560, "width": 120, "height": 20, "text": "ஒப்புதல்", "image": tamil.path],
            ]
            if run("sign", ["op": "stamp", "path": report.path, "output": f("signed.pdf").path, "items": items]) != nil {
                let text = PDFDocument(url: f("signed.pdf"))?.page(at: 0)?.string ?? ""
                check("sign", text.contains("Signed by Satheez"), "page 1 text has the typed line")
            }
        } else {
            check("sign", false, "couldn't make the signature picture")
        }

        // Fill a form made by PDFKit, then read the value back with PDFKit.
        if let a = run("form fields", ["op": "formFields", "path": form.path]) {
            let names = a.list("fields").compactMap { $0["name"] as? String }
            check("form fields", names.contains("fullName") && names.contains("agree"), names.joined(separator: ", "))
            if run("fill", ["op": "fillForm", "path": form.path, "output": f("form-filled.pdf").path,
                            "values": ["fullName": "Satheez", "agree": true]]) != nil {
                let widget = PDFDocument(url: f("form-filled.pdf"))?.page(at: 0)?.annotations.first { $0.fieldName == "fullName" }
                check("fill", widget?.widgetStringValue == "Satheez", widget?.widgetStringValue ?? "no field")
            }
        }

        // Pictures to PDF and back.
        if run("pictures to pdf", ["op": "imagesToPdf", "images": [jpg.path], "output": f("photo.pdf").path,
                                   "layout": ["pageSize": "a4", "orientation": "auto", "margin": 24]]) != nil {
            check("pictures to pdf", pages(f("photo.pdf")) == 1)
        }
        if let doc = PDFDocument(url: report), let page = doc.page(at: 0), let img = Rendering.image(page, scale: 150 / 72) {
            let out = f("report page 1.png")
            check("pdf to pictures", Rendering.write(img, to: out, jpeg: false, dpi: 150) && img.width == Int((595 * 150 / 72.0).rounded()), "\(img.width)×\(img.height)")
        }

        // Watermark, page numbers and crop.
        if run("watermark", ["op": "watermark", "path": report.path, "output": f("watermarked.pdf").path, "text": "DRAFT", "tile": true]) != nil {
            let text = PDFDocument(url: f("watermarked.pdf"))?.page(at: 4)?.string ?? ""
            check("watermark", text.contains("DRAFT"), "page 5 text has the watermark")
        }
        if run("page numbers", ["op": "pageNumbers", "path": report.path, "output": f("numbered.pdf").path, "pages": "2-",
                                "format": "{n} / {total}", "position": "bottomRight"]) != nil {
            let doc = PDFDocument(url: f("numbered.pdf"))
            let first = doc?.page(at: 0)?.string ?? "", second = doc?.page(at: 1)?.string ?? ""
            check("page numbers", second.contains("1 / 4") && !first.contains("/ 4"), "page 2 shows 1 / 4")
        }
        if run("crop", ["op": "crop", "path": report.path, "output": f("cropped.pdf").path, "left": 72, "top": 36, "pages": "1"]) != nil {
            let doc = PDFDocument(url: f("cropped.pdf"))
            let a = doc?.page(at: 0)?.bounds(for: .cropBox).size ?? .zero, b = doc?.page(at: 1)?.bounds(for: .cropBox).size ?? .zero
            check("crop", abs(a.width - 523) < 1 && abs(a.height - 806) < 1 && abs(b.width - 595) < 1, "page 1 is \(Int(a.width))×\(Int(a.height))")
        }

        // PDF to Word and text.
        if run("pdf to word", ["op": "exportText", "path": report.path, "output": f("report.docx").path, "format": "docx"]) != nil {
            let head = (try? Data(contentsOf: f("report.docx")))?.prefix(2)
            check("pdf to word", head == Data("PK".utf8), "a zip-based .docx")
        }
        if run("pdf to text", ["op": "exportText", "path": report.path, "output": f("report.txt").path, "format": "txt", "pages": "1"]) != nil {
            let text = (try? String(contentsOf: f("report.txt"), encoding: .utf8)) ?? ""
            check("pdf to text", text.contains("Annual report 2026"), "\(text.count) characters")
        }

        // Text recognition: a page saved as a picture, then read back with Vision.
        if let doc = PDFDocument(url: report), let page = doc.page(at: 0), let img = Rendering.image(page, scale: 150 / 72),
           Rendering.write(img, to: f("report-scan.png"), jpeg: false, dpi: 150),
           run("scan of the report", ["op": "imagesToPdf", "images": [f("report-scan.png").path], "output": f("report-scan.pdf").path,
                                      "layout": ["pageSize": "fit", "margin": 0]]) != nil,
           let scanned = PDFDocument(url: f("report-scan.pdf"))?.page(at: 0) {
            let words = TextRecognition.words(scanned)
            if run("recognise text", ["op": "addTextLayer", "path": f("report-scan.pdf").path, "output": f("report-searchable.pdf").path,
                                      "pages": [["page": 1, "words": words]]]) != nil {
                let text = (try? Engine.run(["op": "text", "path": f("report-searchable.pdf").path]))?.list("pages").first?["text"] as? String ?? ""
                check("recognise text", text.contains("Annual") && text.contains("report"), "\(words.count) words")
            }
        }

        // Annotations come back as PDFKit annotations.
        if run("annotate", ["op": "annotate", "path": report.path, "output": f("annotated.pdf").path, "items": [
            ["page": 1, "kind": "highlight", "x": 40, "y": 110, "width": 300, "height": 20],
            ["page": 1, "kind": "rectangle", "x": 300, "y": 300, "width": 120, "height": 80],
            ["page": 1, "kind": "ink", "strokes": [[[100, 400], [140, 420], [180, 400]]]],
            ["page": 1, "kind": "note", "x": 500, "y": 60, "text": "சரிபார்க்கவும் – please check"],
        ]]) != nil {
            let annots = PDFDocument(url: f("annotated.pdf"))?.page(at: 0)?.annotations ?? []
            let types = annots.compactMap(\.type)
            let note = annots.first { $0.type == "Text" }?.contents ?? ""
            check("annotate", types.count == 4 && note.hasPrefix("சரிபார்க்கவும்"), types.joined(separator: ", "))
        }

        // Redaction: the page becomes a picture with no text left on it.
        if let doc = PDFDocument(url: report), let page = doc.page(at: 0),
           let png = Redaction.png(page, boxes: [CGRect(x: 30, y: 100, width: 400, height: 40)]), (try? png.write(to: f("redact-page.png"))) != nil,
           run("redact", ["op": "redact", "path": report.path, "output": f("redacted.pdf").path, "pages": [["page": 1, "image": f("redact-page.png").path]]]) != nil {
            let out = PDFDocument(url: f("redacted.pdf"))
            let first = out?.page(at: 0)?.string ?? "", second = out?.page(at: 1)?.string ?? ""
            check("redact", out?.pageCount == 5 && !first.contains("Annual") && second.contains("Chapter"), "page 1 has \(first.count) characters of text")
        }

        // Passwords.
        if run("protect", ["op": "protect", "path": report.path, "output": f("locked.pdf").path, "userPassword": "kural 1330"]) != nil {
            check("protect", pages(f("locked.pdf")) == -2 && pages(f("locked.pdf"), password: "kural 1330") == 5, "macOS asks for the password and it opens")
            if run("unprotect", ["op": "unprotect", "path": f("locked.pdf").path, "password": "kural 1330", "output": f("unlocked.pdf").path]) != nil {
                check("unprotect", pages(f("unlocked.pdf")) == 5)
            }
        }

        // Errors come back as codes the app can show.
        do {
            try Engine.run(["op": "merge", "inputs": [["path": report.path]], "output": report.path])
            check("refuses to overwrite", false)
        } catch {
            check("refuses to overwrite", (error as? EngineError)?.code == "sameAsOriginal")
        }
        let name = Naming.outputName(original: "Report.pdf", suffix: "-signed", extension: "pdf", existing: ["Report-signed.pdf"], policy: .number)
        check("naming", name == "Report-signed 2.pdf", name ?? "nil")

        note(ok ? "✓ self-test passed" : "✗ self-test failed")
        return ok ? 0 : 1
    }
}
