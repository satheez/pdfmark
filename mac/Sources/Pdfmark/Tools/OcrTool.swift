import AppKit
import PDFKit
import PdfmarkKit
import SwiftUI
import Vision

/// Text recognition with macOS's own engine (Vision). Each page is drawn, its words are found with
/// their boxes, and the engine puts them on the page as invisible text, so scans can be searched,
/// copied and turned into Word documents. Nothing leaves the computer.
enum TextRecognition {
    /// About 220 dots per inch: small print is still readable.
    static let scale: CGFloat = 220 / 72

    /// The words on a page, with their boxes in points as the page is shown.
    static func words(_ page: PDFPage) -> [[String: Any]] {
        let shown = Rendering.shownSize(page)
        guard let image = Rendering.image(page, scale: scale) else { return [] }
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.usesLanguageCorrection = true
        request.automaticallyDetectsLanguage = true
        let handler = VNImageRequestHandler(cgImage: image, options: [:])
        guard (try? handler.perform([request])) != nil else { return [] }
        var out: [[String: Any]] = []
        func add(_ text: String, _ box: CGRect) {
            // Vision's boxes run from 0 to 1, with the origin at the bottom left.
            out.append(["text": text, "x": box.minX * shown.width, "y": (1 - box.maxY) * shown.height,
                        "width": box.width * shown.width, "height": box.height * shown.height])
        }
        for observation in request.results ?? [] {
            guard let candidate = observation.topCandidates(1).first else { continue }
            let line = candidate.string
            let pieces = wordRanges(line)
            var placed = 0
            for range in pieces {
                if let box = try? candidate.boundingBox(for: range)?.boundingBox, box.width > 0, box.height > 0 {
                    add(String(line[range]), box)
                    placed += 1
                }
            }
            // When Vision can't box each word, the line goes on as one piece.
            if placed < pieces.count {
                out.removeLast(placed)
                add(line, observation.boundingBox)
            }
        }
        return out
    }

    /// The parts of a line between spaces.
    static func wordRanges(_ s: String) -> [Range<String.Index>] {
        var ranges: [Range<String.Index>] = []
        var start: String.Index?
        var i = s.startIndex
        while i < s.endIndex {
            if s[i].isWhitespace {
                if let st = start { ranges.append(st..<i); start = nil }
            } else if start == nil {
                start = i
            }
            i = s.index(after: i)
        }
        if let st = start { ranges.append(st..<s.endIndex) }
        return ranges
    }

    /// The pages (from 1) that have no text of their own yet.
    static func pagesWithoutText(_ url: URL, password: String?, among pages: [Int]) -> [Int] {
        var request: [String: Any] = ["op": "text", "path": url.path, "pages": pages]
        if let password { request["password"] = password }
        guard let a = try? Engine.run(request) else { return pages }
        let withText = Set(a.list("pages").compactMap { p -> Int? in
            let text = (p["text"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            return text.isEmpty ? nil : (p["page"] as? NSNumber)?.intValue
        })
        return pages.filter { !withText.contains($0) }
    }

    /// Recognises the pages and saves a searchable copy at `output`. Throws noTextFound when no
    /// page had any words.
    @discardableResult
    static func searchableCopy(_ url: URL, password: String?, pages: [Int], output: URL) async throws -> Answer {
        let list = try await Task.detached { () throws -> [[String: Any]] in
            guard let doc = Rendering.document(url, password: password) else { throw EngineError("damaged") }
            return pages.compactMap { n -> [String: Any]? in
                guard let page = doc.page(at: n - 1) else { return nil }
                return ["page": n, "words": TextRecognition.words(page)]
            }
        }.value
        var request: [String: Any] = ["op": "addTextLayer", "path": url.path, "output": output.path, "pages": list]
        if let password { request["password"] = password }
        return try await Engine.runAsync(request)
    }
}

struct OcrTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var pages = ""
    @State private var skip = true

    var body: some View {
        ToolPage(tool: "ocr", saveTitle: model.t("ocr.save"), canSave: PageChoice.valid(pages, single.entry), save: save) {
            SinglePdfGate(tool: "ocr", single: single) { entry in
                PageStrip(entry: entry, highlight: PageChoice.highlighted(pages, entry))
            }
        } side: {
            PagesOption(text: $pages)
            Toggle(model.t("ocr.skip"), isOn: $skip)
            Label(model.t("ocr.note"), systemImage: "text.viewfinder").font(.caption).foregroundStyle(.secondary)
        }
    }

    private func save() {
        guard let e = single.entry else { return }
        let all = pages.trimmingCharacters(in: .whitespaces).isEmpty ? Array(1...max(e.pages, 1)) : PageRanges.pages(pages, count: e.pages)
        let chosen = skip ? TextRecognition.pagesWithoutText(e.url, password: e.password, among: all) : all
        guard !chosen.isEmpty else {
            model.show(Banner(text: model.t("ocr.allHaveText"), isError: true))
            return
        }
        guard let out = model.saveLocation(suggest: model.suggestedName(for: e.url, tool: "ocr"), next: e.url) else { return }
        let url = e.url, password = e.password
        Task {
            if let a = await model.work({ try await TextRecognition.searchableCopy(url, password: password, pages: chosen, output: out) }) {
                model.showSaved([out], passwordRemoved: a.bool("passwordRemoved"))
            }
        }
    }
}
