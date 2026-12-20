import AppKit
import PDFKit
import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

// Tools that change the pages of one PDF: Watermark, Page numbers and Crop; and PDF to Word.

/// The pages a tool works on, as typed ("1-3, 5"); empty means every page.
struct PagesOption: View {
    @EnvironmentObject var model: AppModel
    @Binding var text: String
    var hint: String?

    var body: some View {
        OptionGroup(title: model.t("toImages.pages")) {
            TextField(hint ?? model.t("toImages.pagesHint"), text: $text).textFieldStyle(.roundedBorder)
            Text(model.t("split.rangesHint")).font(.caption).foregroundStyle(.secondary)
        }
    }
}

@MainActor
enum PageChoice {
    static func valid(_ text: String, _ entry: FileEntry?) -> Bool {
        guard let entry else { return false }
        return text.trimmingCharacters(in: .whitespaces).isEmpty || PageRanges.check(text, count: entry.pages) != nil
    }

    static func highlighted(_ text: String, _ entry: FileEntry) -> Set<Int> {
        text.trimmingCharacters(in: .whitespaces).isEmpty ? [] : Set(PageRanges.pages(text, count: entry.pages))
    }

    /// The pages as the engine takes them: missing for every page.
    static func add(_ text: String, to request: inout [String: Any]) {
        let t = text.trimmingCharacters(in: .whitespaces)
        if !t.isEmpty { request["pages"] = t }
    }

    /// Asks where to save, then runs one engine request that writes a changed copy of the PDF.
    static func saveCopy(model: AppModel, entry e: FileEntry, tool: String, request: [String: Any]) {
        guard let out = model.saveLocation(suggest: model.suggestedName(for: e.url, tool: tool), next: e.url) else { return }
        var request = request
        request["path"] = e.url.path
        request["output"] = out.path
        if let p = e.password { request["password"] = p }
        let ready = request
        Task {
            if let a = await model.work({ try await Engine.runAsync(ready) }) {
                model.showSaved([out], passwordRemoved: a.bool("passwordRemoved"))
            }
        }
    }
}

struct WatermarkTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var kind = "text"
    @State private var text = ""
    @State private var picture: URL?
    @State private var size = 60.0
    @State private var strength = 0.25
    @State private var diagonal = true
    @State private var tile = false
    @State private var color = Color(red: 0.55, green: 0.58, blue: 0.63)
    @State private var pages = ""

    var body: some View {
        ToolPage(tool: "watermark", saveTitle: model.t("watermark.save"), canSave: canSave, save: save) {
            SinglePdfGate(tool: "watermark", single: single) { entry in
                PageStrip(entry: entry, highlight: PageChoice.highlighted(pages, entry))
            }
        } side: {
            OptionGroup(title: model.t("watermark.kind")) {
                PillPicker(options: [PillOption(value: "text", title: model.t("watermark.kind.text"), icon: "textformat"),
                                     PillOption(value: "image", title: model.t("watermark.kind.image"), icon: "photo")],
                           selection: $kind)
            }
            if kind == "text" {
                OptionGroup(title: model.t("watermark.text")) {
                    TextField(model.t("watermark.textDefault"), text: $text).textFieldStyle(.roundedBorder)
                    ColorPicker(model.t("sign.color"), selection: $color)
                }
                OptionGroup(title: model.t("watermark.size")) {
                    Slider(value: $size, in: 16...160)
                }
            } else {
                OptionGroup(title: model.t("watermark.kind.image")) {
                    if let picture {
                        Text(picture.lastPathComponent).font(.callout).lineLimit(1).truncationMode(.middle)
                    }
                    Button(model.t("watermark.choosePicture")) {
                        picture = model.choose(pdf: false, images: true, multiple: false).first ?? picture
                    }
                    .buttonStyle(SoftButtonStyle(height: 30))
                }
                OptionGroup(title: model.t("watermark.size")) {
                    Slider(value: $size, in: 16...160)
                }
            }
            OptionGroup(title: model.t("watermark.opacity")) {
                Slider(value: $strength, in: 0.05...1)
            }
            OptionGroup(title: model.t("watermark.angle")) {
                PillPicker(options: [PillOption(value: true, title: model.t("watermark.angle.diagonal"), icon: "line.diagonal"),
                                     PillOption(value: false, title: model.t("watermark.angle.flat"), icon: "minus")],
                           selection: $diagonal)
            }
            OptionGroup(title: model.t("watermark.layout")) {
                VStack(spacing: 8) {
                    ChoiceTile(title: model.t("watermark.layout.center"), note: nil, selected: !tile) { tile = false }
                    ChoiceTile(title: model.t("watermark.layout.tile"), note: nil, selected: tile) { tile = true }
                }
            }
            PagesOption(text: $pages)
        }
    }

    private var words: String {
        let t = text.trimmingCharacters(in: .whitespaces)
        return t.isEmpty ? model.t("watermark.textDefault") : t
    }

    private var canSave: Bool {
        PageChoice.valid(pages, single.entry) && (kind == "text" || picture != nil)
    }

    private func save() {
        guard let e = single.entry else { return }
        var request: [String: Any] = ["op": "watermark", "opacity": strength, "angle": diagonal ? 45 : 0, "tile": tile]
        PageChoice.add(pages, to: &request)
        if kind == "text" {
            request["text"] = words
            request["fontSize"] = size
            request["color"] = color.hex
            // A picture of the same text, used when the PDF's built-in font can't show it (Tamil).
            if let png = TextPicture.png(words, height: size * 1.15, color: color) {
                let file = model.tempFile("png")
                guard (try? png.write(to: file)) != nil else { return }
                request["image"] = file.path
            }
        } else {
            guard let picture, let readable = Rendering.engineReadable(picture, workDir: model.workDir) else {
                model.show(Banner(text: model.t("error.unsupportedImage"), isError: true))
                return
            }
            request["image"] = readable.path
            // The slider's middle is about 40% of the page's width.
            request["imageWidth"] = size / 150
        }
        PageChoice.saveCopy(model: model, entry: e, tool: "watermark", request: request)
    }
}

struct PageNumbersTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var position = "bottomCenter"
    @State private var format = "{n}"
    @State private var custom = "Page {n}"
    @State private var start = 1
    @State private var size = 11.0
    @State private var pages = ""

    static let formats = ["{n}", "{n} / {total}", "- {n} -", "Page {n} of {total}", "custom"]
    static let positions = ["topLeft", "topCenter", "topRight", "bottomLeft", "bottomCenter", "bottomRight"]

    var body: some View {
        ToolPage(tool: "pageNumbers", saveTitle: model.t("pageNumbers.save"), canSave: canSave, save: save) {
            SinglePdfGate(tool: "pageNumbers", single: single) { entry in
                PageStrip(entry: entry, highlight: PageChoice.highlighted(pages, entry))
            }
        } side: {
            OptionGroup(title: model.t("pageNumbers.position")) {
                LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: 3), spacing: 6) {
                    ForEach(Self.positions, id: \.self) { p in
                        Button { position = p } label: {
                            Text(model.t("pageNumbers.position.\(p)"))
                                .font(.system(size: 11.5, weight: .medium))
                                .lineLimit(2)
                                .multilineTextAlignment(.center)
                                .frame(maxWidth: .infinity, minHeight: 36)
                                .background(RoundedRectangle(cornerRadius: 8, style: .continuous)
                                    .fill(position == p ? Brand.pink.opacity(0.14) : Color.primary.opacity(0.05)))
                                .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous)
                                    .strokeBorder(position == p ? Brand.pink : Color.primary.opacity(0.08)))
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
            OptionGroup(title: model.t("pageNumbers.format")) {
                Picker("", selection: $format) {
                    ForEach(Self.formats, id: \.self) { f in
                        Text(f == "custom" ? model.t("pageNumbers.custom") : example(f)).tag(f)
                    }
                }
                .labelsHidden()
                .pickerStyle(.radioGroup)
                if format == "custom" {
                    TextField("", text: $custom).textFieldStyle(.roundedBorder)
                    Text(model.t("pageNumbers.customHint")).font(.caption).foregroundStyle(.secondary)
                }
            }
            OptionGroup(title: model.t("pageNumbers.start")) {
                Stepper(value: $start, in: 0...99_999) { Text("\(start)").font(.title3.weight(.semibold)) }
            }
            OptionGroup(title: model.t("sign.size")) {
                Slider(value: $size, in: 6...28)
            }
            PagesOption(text: $pages, hint: model.t("pageNumbers.pagesHint"))
            if canSave { Text(model.t("pageNumbers.preview", ["text": example(chosen)])).font(.callout.weight(.medium)) }
        }
    }

    private var chosen: String { format == "custom" ? custom : format }

    /// What the first numbered page would show.
    private func example(_ f: String) -> String {
        let count = single.entry.map { PageChoice.highlighted(pages, $0).count } ?? 0
        let numbered = count > 0 ? count : (single.entry?.pages ?? 1)
        return f.replacingOccurrences(of: "{n}", with: "\(start)").replacingOccurrences(of: "{total}", with: "\(start + max(numbered, 1) - 1)")
    }

    /// Page numbers are written in the PDF's built-in Latin font.
    private var latin: Bool { chosen.unicodeScalars.allSatisfy { $0.value < 256 } }

    private var canSave: Bool {
        PageChoice.valid(pages, single.entry) && !chosen.trimmingCharacters(in: .whitespaces).isEmpty && latin
    }

    private func save() {
        guard let e = single.entry else { return }
        var request: [String: Any] = ["op": "pageNumbers", "position": position, "format": chosen, "start": start, "fontSize": size]
        PageChoice.add(pages, to: &request)
        PageChoice.saveCopy(model: model, entry: e, tool: "pageNumbers", request: request)
    }
}

struct CropTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var top = 10.0
    @State private var bottom = 10.0
    @State private var left = 10.0
    @State private var right = 10.0
    @State private var pages = ""

    private static let pointsPerMm = 72 / 25.4

    var body: some View {
        ToolPage(tool: "crop", saveTitle: model.t("crop.save"), canSave: canSave, save: save) {
            SinglePdfGate(tool: "crop", single: single) { entry in
                CropPreview(entry: entry, page: firstPage(entry), trim: trim)
            }
        } side: {
            OptionGroup(title: model.t("crop.margins")) {
                Grid(alignment: .leading, horizontalSpacing: 10, verticalSpacing: 8) {
                    GridRow {
                        side("crop.top", $top)
                        side("crop.bottom", $bottom)
                    }
                    GridRow {
                        side("crop.left", $left)
                        side("crop.right", $right)
                    }
                }
                Text(model.t("crop.unit")).font(.caption).foregroundStyle(.secondary)
            }
            PagesOption(text: $pages)
            Label(model.t("crop.note"), systemImage: "info.circle").font(.caption).foregroundStyle(.secondary)
        }
    }

    private func side(_ key: String, _ value: Binding<Double>) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(model.t(key)).font(.caption.weight(.medium))
            TextField("", value: value, format: .number.precision(.fractionLength(0...1)))
                .textFieldStyle(.roundedBorder)
                .frame(width: 120)
        }
    }

    /// Top, right, bottom and left, in points.
    private var trim: [Double] { [top, right, bottom, left].map { max($0, 0) * Self.pointsPerMm } }

    private func firstPage(_ e: FileEntry) -> Int {
        PageChoice.highlighted(pages, e).min() ?? 1
    }

    private var canSave: Bool {
        PageChoice.valid(pages, single.entry) && trim.contains { $0 > 0 }
    }

    private func save() {
        guard let e = single.entry else { return }
        let t = trim
        var request: [String: Any] = ["op": "crop", "top": t[0], "right": t[1], "bottom": t[2], "left": t[3]]
        PageChoice.add(pages, to: &request)
        PageChoice.saveCopy(model: model, entry: e, tool: "crop", request: request)
    }
}

/// One page with the part a crop would trim off shaded.
struct CropPreview: View {
    @ObservedObject var entry: FileEntry
    let page: Int
    /// Top, right, bottom and left, in points.
    let trim: [Double]
    @State private var image: NSImage?
    @State private var shown = CGSize(width: 595, height: 842)

    var body: some View {
        GeometryReader { geo in
            let scale = min(geo.size.width / max(shown.width, 1), geo.size.height / max(shown.height, 1))
            let size = CGSize(width: shown.width * scale, height: shown.height * scale)
            let keep = CGRect(x: trim[3] * scale, y: trim[0] * scale,
                              width: max(0, size.width - (trim[1] + trim[3]) * scale), height: max(0, size.height - (trim[0] + trim[2]) * scale))
            ZStack(alignment: .topLeading) {
                if let image {
                    Image(nsImage: image).resizable().frame(width: size.width, height: size.height)
                } else {
                    Rectangle().fill(.white).frame(width: size.width, height: size.height)
                }
                Path { p in
                    p.addRect(CGRect(origin: .zero, size: size))
                    p.addRect(keep)
                }
                .fill(Color.black.opacity(0.45), style: FillStyle(eoFill: true))
                Rectangle()
                    .strokeBorder(Brand.pink, style: StrokeStyle(lineWidth: 2, dash: [6, 4]))
                    .frame(width: keep.width, height: keep.height)
                    .offset(x: keep.minX, y: keep.minY)
            }
            .frame(width: size.width, height: size.height)
            .shadow(color: .black.opacity(0.2), radius: 6, y: 2)
            .frame(width: geo.size.width, height: geo.size.height)
        }
        .task(id: "\(entry.id)-\(page)") {
            let url = entry.url, password = entry.password, index = page - 1
            let result = await Task.detached { () -> (NSImage, CGSize)? in
                guard let doc = Rendering.document(url, password: password), let p = doc.page(at: index),
                      let cg = Rendering.image(p, scale: 1.5) else { return nil }
                let s = Rendering.shownSize(p)
                return (NSImage(cgImage: cg, size: s), s)
            }.value
            if let result {
                image = result.0
                shown = result.1
            }
        }
    }
}

struct ToWordTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var format = "docx"
    @State private var pages = ""

    var body: some View {
        ToolPage(tool: "toWord", saveTitle: model.t(format == "docx" ? "toWord.save" : "toWord.saveText"),
                 canSave: PageChoice.valid(pages, single.entry), save: save) {
            SinglePdfGate(tool: "toWord", single: single) { entry in
                PageStrip(entry: entry, highlight: PageChoice.highlighted(pages, entry))
            }
        } side: {
            OptionGroup(title: model.t("toImages.format")) {
                VStack(spacing: 8) {
                    ChoiceTile(title: model.t("toWord.docx"), note: nil, selected: format == "docx") { format = "docx" }
                    ChoiceTile(title: model.t("toWord.txt"), note: nil, selected: format == "txt") { format = "txt" }
                }
            }
            PagesOption(text: $pages)
            Label(model.t("toWord.note"), systemImage: "info.circle").font(.caption).foregroundStyle(.secondary)
        }
    }

    private func save() {
        guard let e = single.entry else { return }
        let type: UTType = format == "docx" ? (UTType(filenameExtension: "docx") ?? .data) : .plainText
        guard let out = model.saveLocation(suggest: Naming.stem(of: e.name) + "." + format, next: e.url, type: type) else { return }
        let all = pages.trimmingCharacters(in: .whitespaces).isEmpty ? Array(1...max(e.pages, 1)) : PageRanges.pages(pages, count: e.pages)
        // Scanned pages have no text of their own: they're read with text recognition first.
        let scanned = TextRecognition.pagesWithoutText(e.url, password: e.password, among: all)
        let typed = pages.trimmingCharacters(in: .whitespaces), format = format, temp = model.tempFile("pdf")
        Task {
            let read = await model.work { () async throws -> Bool in
                var source = e.url, password = e.password, recognised = false
                if !scanned.isEmpty {
                    do {
                        try await TextRecognition.searchableCopy(source, password: password, pages: scanned, output: temp)
                        source = temp
                        password = nil
                        recognised = true
                    } catch let error as EngineError where error.code == "noTextFound" {
                        // Blank pages, or pictures with no words: take what text there is.
                    }
                }
                var request: [String: Any] = ["op": "exportText", "path": source.path, "output": out.path, "format": format]
                if !typed.isEmpty { request["pages"] = typed }
                if let password { request["password"] = password }
                _ = try await Engine.runAsync(request)
                return recognised
            }
            guard let read else { return }
            if read {
                model.show(Banner(text: model.t("common.saved", ["name": out.lastPathComponent]), note: model.t("toWord.readScans"), reveal: [out]))
            } else {
                model.showSaved([out])
            }
        }
    }
}
