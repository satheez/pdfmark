import AppKit
import PDFKit
import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

/// Something put on a page: a signature picture, a line of text, a marking (highlight, shape,
/// black box), a pen drawing or a note. Its box is in points as the page is shown (top-left
/// origin), which is what the engine takes.
struct Placed: Identifiable, Equatable {
    enum Kind: Equatable {
        case image(Data)
        case text(String)
        /// highlight, underline, strikeout, rectangle, ellipse or redact.
        case mark(String)
        /// Pen strokes, in points from the box's top-left corner.
        case ink([[CGPoint]])
        case note(String)
    }

    let id = UUID()
    var page: Int
    var rect: CGRect
    var kind: Kind
    var color = Color(red: 0.05, green: 0.1, blue: 0.45)
    var lineWidth: CGFloat = 2

    var isText: Bool { if case .text = kind { return true } else { return false } }

    /// How its corner handle resizes it.
    enum Resize { case none, keepShape, free }
    var resize: Resize {
        switch kind {
        case .image: return .keepShape
        case .mark: return .free
        default: return .none
        }
    }

    /// What the engine calls it, for annotations.
    var annotationKind: String? {
        switch kind {
        case .mark(let k) where k != "redact": return k
        case .ink: return "ink"
        case .note: return "note"
        default: return nil
        }
    }
}

/// The colours offered for markings.
enum MarkColors {
    static let all: [Color] = [
        Color(red: 1, green: 0.83, blue: 0), Color(red: 0.13, green: 0.77, blue: 0.37), Color(red: 0.15, green: 0.39, blue: 0.92),
        Color(red: 0.86, green: 0.15, blue: 0.15), Color(red: 0.93, green: 0.28, blue: 0.6), .black,
    ]

    static func standard(_ tool: String) -> Color {
        switch tool {
        case "highlight", "note": return all[0]
        case "underline": return all[2]
        default: return all[3]
        }
    }
}

/// A form field the engine found.
struct FormField: Identifiable, Equatable {
    var id: String { name }
    let name: String
    let label: String
    let kind: String
    let options: [String]
    let readOnly: Bool
    let page: Int
    let multiline: Bool

    init(_ d: [String: Any]) {
        name = d["name"] as? String ?? ""
        label = d["label"] as? String ?? name
        kind = d["kind"] as? String ?? "text"
        options = d["options"] as? [String] ?? []
        readOnly = d["readOnly"] as? Bool ?? false
        page = (d["page"] as? NSNumber)?.intValue ?? 0
        multiline = d["multiline"] as? Bool ?? false
    }
}

@MainActor
final class PageEditor: ObservableObject {
    @Published var doc: PDFDocument?
    @Published var index = 0
    @Published var pageImage: NSImage?
    @Published var shown = CGSize(width: 595, height: 842)
    @Published var items: [Placed] = []
    @Published var selected: UUID?
    @Published var signatures: [Signature] = []
    @Published var fields: [FormField] = []
    @Published var values: [String: Any] = [:]
    /// Form values as text, for the text boxes.
    @Published var texts: [String: String] = [:]
    @Published var checks: [String: Bool] = [:]
    /// The marking tool in use: "select" to move things, or a kind to draw.
    @Published var drawTool = "select"
    @Published var drawColor = MarkColors.standard("highlight")
    @Published var drawWidth: CGFloat = 2
    /// What's being drawn right now.
    @Published var draft: Placed?

    var pageCount: Int { doc?.pageCount ?? 0 }

    func load(_ entry: FileEntry, forms: Bool) async {
        doc = Rendering.document(entry.url, password: entry.password)
        index = 0
        items = []
        selected = nil
        values = [:]
        texts = [:]
        checks = [:]
        fields = []
        render()
        signatures = SignatureStore.all()
        guard forms else { return }
        var request: [String: Any] = ["op": "formFields", "path": entry.url.path]
        if let p = entry.password { request["password"] = p }
        if let a = try? await Engine.runAsync(request) {
            fields = a.list("fields").map(FormField.init)
            for d in a.list("fields") {
                let name = d["name"] as? String ?? ""
                if let b = d["value"] as? Bool { checks[name] = b } else if let s = d["value"] as? String { texts[name] = s }
            }
        }
    }

    func render() {
        guard let page = doc?.page(at: index) else { pageImage = nil; return }
        shown = Rendering.shownSize(page)
        if let cg = Rendering.image(page, scale: 2) {
            pageImage = NSImage(cgImage: cg, size: shown)
        }
    }

    func go(_ delta: Int) {
        let next = index + delta
        guard next >= 0, next < pageCount else { return }
        index = next
        selected = nil
        render()
    }

    /// Puts a signature in the middle of the shown page, a third of its width.
    func place(_ sig: Signature) {
        guard let img = sig.image, img.size.width > 0 else { return }
        let w = shown.width / 3
        let h = w * img.size.height / img.size.width
        let item = Placed(page: index + 1, rect: CGRect(x: (shown.width - w) / 2, y: (shown.height - h) / 2, width: w, height: h),
                          kind: .image(sig.png))
        items.append(item)
        selected = item.id
    }

    func placeText(_ text: String, size: CGFloat = 14) {
        let h = size * 1.15
        let w = max(Self.width(of: text, height: h), 24)
        let item = Placed(page: index + 1, rect: CGRect(x: shown.width * 0.15, y: shown.height * 0.2, width: w, height: h), kind: .text(text))
        items.append(item)
        selected = item.id
    }

    /// The text's width in Helvetica for a box `height` tall (the engine's font size is height ÷ 1.15).
    static func width(of text: String, height: CGFloat) -> CGFloat {
        let font = NSFont(name: "Helvetica", size: height / 1.15) ?? .systemFont(ofSize: height / 1.15)
        return ceil((text as NSString).size(withAttributes: [.font: font]).width) + 2
    }

    func setText(_ id: UUID, _ text: String) {
        guard let i = items.firstIndex(where: { $0.id == id }) else { return }
        items[i].kind = .text(text)
        items[i].rect.size.width = max(Self.width(of: text, height: items[i].rect.height), 24)
    }

    func setTextSize(_ id: UUID, _ size: CGFloat) {
        guard let i = items.firstIndex(where: { $0.id == id }), case .text(let text) = items[i].kind else { return }
        items[i].rect.size.height = size * 1.15
        items[i].rect.size.width = max(Self.width(of: text, height: size * 1.15), 24)
    }

    func remove(_ id: UUID) {
        items.removeAll { $0.id == id }
        if selected == id { selected = nil }
    }

    func pick(_ tool: String) {
        drawTool = tool
        if tool != "select" && tool != "redact" { drawColor = MarkColors.standard(tool) }
        selected = nil
    }

    /// A drag on the page with a drawing tool, from `start` to `end` in shown points.
    func drawing(from start: CGPoint, to end: CGPoint) {
        let clamp = { (p: CGPoint) in CGPoint(x: min(max(p.x, 0), self.shown.width), y: min(max(p.y, 0), self.shown.height)) }
        let a = clamp(start), b = clamp(end)
        switch drawTool {
        case "ink":
            var strokes: [CGPoint] = []
            if case .ink(let s) = draft?.kind, let first = s.first, let origin = draft?.rect.origin {
                strokes = first.map { CGPoint(x: $0.x + origin.x, y: $0.y + origin.y) }
            }
            if strokes.isEmpty { strokes = [a] }
            strokes.append(b)
            draft = Self.inkItem([strokes], page: index + 1, color: drawColor, width: drawWidth)
        case "note":
            break
        default:
            let rect = CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
            var item = draft ?? Placed(page: index + 1, rect: rect, kind: .mark(drawTool))
            item.rect = rect
            item.color = drawTool == "redact" ? .black : drawColor
            item.lineWidth = drawWidth
            draft = item
        }
    }

    /// The drag ended at `end`: keep what was drawn, or put a note there.
    func finishDrawing(at end: CGPoint) {
        defer { draft = nil }
        if drawTool == "note" {
            let x = min(max(end.x, 0), max(shown.width - 22, 0)), y = min(max(end.y, 0), max(shown.height - 22, 0))
            let item = Placed(page: index + 1, rect: CGRect(x: x, y: y, width: 22, height: 22), kind: .note(""), color: drawColor)
            items.append(item)
            selected = item.id
            return
        }
        guard let item = draft else { return }
        if case .mark = item.kind, item.rect.width < 3 || item.rect.height < 3 { return }
        items.append(item)
    }

    /// A pen drawing from strokes in shown points: its box fits the strokes.
    static func inkItem(_ strokes: [[CGPoint]], page: Int, color: Color, width: CGFloat) -> Placed {
        let all = strokes.flatMap { $0 }
        let minX = (all.map(\.x).min() ?? 0) - width, minY = (all.map(\.y).min() ?? 0) - width
        let maxX = (all.map(\.x).max() ?? 0) + width, maxY = (all.map(\.y).max() ?? 0) + width
        let rect = CGRect(x: minX, y: minY, width: max(maxX - minX, 1), height: max(maxY - minY, 1))
        let local = strokes.map { $0.map { CGPoint(x: $0.x - minX, y: $0.y - minY) } }
        return Placed(page: page, rect: rect, kind: .ink(local), color: color, lineWidth: width)
    }

    func setNote(_ id: UUID, _ text: String) {
        guard let i = items.firstIndex(where: { $0.id == id }) else { return }
        items[i].kind = .note(text)
    }
}

struct PageEditorTool: View {
    enum Mode { case sign, fill, annotate, redact }

    @EnvironmentObject var model: AppModel
    let mode: Mode
    @StateObject private var single = SinglePdf()
    @StateObject private var editor = PageEditor()
    @State private var newSignature = false
    @State private var newText = ""

    private var tool: String {
        switch mode {
        case .sign: return "sign"
        case .fill: return "fill"
        case .annotate: return "annotate"
        case .redact: return "redact"
        }
    }

    var body: some View {
        ToolPage(tool: tool, saveTitle: model.t("\(tool).save"), canSave: canSave, save: save) {
            SinglePdfGate(tool: tool, single: single) { _ in
                VStack(spacing: 8) {
                    pager
                    PageCanvas(editor: editor)
                }
            }
            .onChange(of: single.entry?.id) { _, _ in
                if let e = single.entry { Task { await editor.load(e, forms: mode == .fill) } }
            }
            .onAppear { if mode == .redact { editor.pick("redact") } }
        } side: {
            if mode == .fill { fieldsPanel }
            if mode == .sign { signaturesPanel }
            if mode == .sign || mode == .fill { textPanel }
            if mode == .annotate { markingPanel }
            if mode == .redact { redactPanel }
            if let id = editor.selected, let item = editor.items.first(where: { $0.id == id }) { selectedPanel(item) }
            Text(editor.items.isEmpty ? model.t("sign.noItems") : model.t("sign.items", ["count": "\(editor.items.count)"]))
                .font(.caption)
                .foregroundStyle(.secondary)
        }
        .sheet(isPresented: $newSignature) {
            SignatureMaker { png in
                let sig = SignatureStore.add(png) ?? Signature(id: UUID().uuidString, png: png, added: Date())
                editor.signatures = SignatureStore.all()
                editor.place(sig)
            }
            .environmentObject(model)
        }
    }

    private static let markingTools: [(String, String)] = [
        ("select", "cursorarrow"), ("highlight", "highlighter"), ("underline", "underline"), ("strikeout", "strikethrough"),
        ("rectangle", "rectangle"), ("ellipse", "oval"), ("ink", "pencil.tip"), ("note", "note.text"),
    ]

    private var markingPanel: some View {
        VStack(alignment: .leading, spacing: 18) {
            OptionGroup(title: model.t("annotate.tools")) {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 132), spacing: 8)], spacing: 8) {
                    ForEach(Self.markingTools, id: \.0) { id, symbol in
                        Button { editor.pick(id) } label: {
                            Label(model.t("annotate.tool.\(id)"), systemImage: symbol)
                                .font(.system(size: 12.5, weight: .medium))
                                .lineLimit(1)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .padding(.horizontal, 10)
                                .frame(height: 32)
                                .background(RoundedRectangle(cornerRadius: 8, style: .continuous)
                                    .fill(editor.drawTool == id ? Brand.pink.opacity(0.14) : Color.primary.opacity(0.05)))
                                .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous)
                                    .strokeBorder(editor.drawTool == id ? Brand.pink : Color.primary.opacity(0.08)))
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                    }
                }
                Text(model.t("annotate.hint")).font(.caption).foregroundStyle(.secondary)
            }
            if editor.drawTool != "select" {
                OptionGroup(title: model.t("sign.color")) {
                    ColorRow(selection: $editor.drawColor)
                }
                if ["rectangle", "ellipse", "ink"].contains(editor.drawTool) {
                    OptionGroup(title: model.t("annotate.width")) {
                        Slider(value: $editor.drawWidth, in: 0.5...12)
                    }
                }
            }
            Text(model.t("annotate.kept")).font(.caption).foregroundStyle(.secondary)
        }
    }

    private var redactPanel: some View {
        VStack(alignment: .leading, spacing: 12) {
            OptionGroup(title: model.t("annotate.tools")) {
                PillPicker(options: [PillOption(value: "redact", title: model.t("tool.redact.title"), icon: "rectangle.fill"),
                                     PillOption(value: "select", title: model.t("annotate.tool.select"), icon: "cursorarrow")],
                           selection: Binding(get: { editor.drawTool }, set: { editor.pick($0) }))
                Text(model.t("redact.hint")).font(.caption).foregroundStyle(.secondary)
            }
            Label(model.t("redact.note"), systemImage: "eye.slash").font(.caption).foregroundStyle(.secondary)
        }
    }

    private var canSave: Bool {
        single.entry != nil && (!editor.items.isEmpty || !changedValues.isEmpty)
    }

    private var pager: some View {
        HStack {
            Button { editor.go(-1) } label: { Image(systemName: "chevron.left") }
                .buttonStyle(IconButtonStyle()).disabled(editor.index == 0).help(model.t("common.previous"))
            Text(model.t("common.pageOf", ["page": "\(editor.index + 1)", "count": "\(editor.pageCount)"]))
                .font(.callout.monospacedDigit())
            Button { editor.go(1) } label: { Image(systemName: "chevron.right") }
                .buttonStyle(IconButtonStyle()).disabled(editor.index + 1 >= editor.pageCount).help(model.t("common.next"))
            Spacer()
            Text(model.t(mode == .annotate ? "annotate.hint" : mode == .redact ? "redact.hint" : "sign.place"))
                .font(.caption).foregroundStyle(.secondary).lineLimit(1)
        }
    }

    private var signaturesPanel: some View {
        OptionGroup(title: model.t("sign.signatures")) {
            if editor.signatures.isEmpty {
                Text(model.t("sign.none")).font(.callout).foregroundStyle(.secondary)
            }
            ForEach(editor.signatures) { sig in
                HStack {
                    Button { editor.place(sig) } label: {
                        if let img = sig.image {
                            Image(nsImage: img).resizable().scaledToFit().frame(height: 46).frame(maxWidth: .infinity)
                        }
                    }
                    .buttonStyle(.plain)
                    .padding(6)
                    .background(RoundedRectangle(cornerRadius: 8).fill(Color.white))
                    .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(Color.primary.opacity(0.1)))
                    Button {
                        SignatureStore.delete(sig.id)
                        editor.signatures = SignatureStore.all()
                    } label: { Image(systemName: "trash") }
                        .buttonStyle(IconButtonStyle())
                        .help(model.t("sign.delete"))
                }
            }
            Button { newSignature = true } label: { Label(model.t("sign.new"), systemImage: "signature") }
                .buttonStyle(SoftButtonStyle(height: 32))
                .disabled(single.entry == nil)
            Text(model.t("sign.stored")).font(.caption).foregroundStyle(.secondary)
        }
    }

    private var textPanel: some View {
        OptionGroup(title: model.t("sign.addText")) {
            HStack {
                TextField(model.t("sign.text"), text: $newText).textFieldStyle(.roundedBorder).onSubmit(addText)
                Button(model.t("sign.addText"), action: addText).disabled(newText.trimmingCharacters(in: .whitespaces).isEmpty || single.entry == nil)
            }
            Button {
                editor.placeText(DateFormatter.localizedString(from: Date(), dateStyle: .medium, timeStyle: .none))
            } label: { Label(model.t("sign.addDate"), systemImage: "calendar") }
                .buttonStyle(SoftButtonStyle(height: 30))
                .disabled(single.entry == nil)
        }
    }

    private func addText() {
        let t = newText.trimmingCharacters(in: .whitespaces)
        guard !t.isEmpty else { return }
        editor.placeText(t)
        newText = ""
    }

    @ViewBuilder private func selectedPanel(_ item: Placed) -> some View {
        OptionGroup(title: selectedTitle(item)) {
            switch item.kind {
            case .text(let text):
                TextField("", text: Binding(get: { text }, set: { editor.setText(item.id, $0) })).textFieldStyle(.roundedBorder)
                HStack {
                    Text(model.t("sign.size"))
                    Slider(value: Binding(get: { item.rect.height / 1.15 }, set: { editor.setTextSize(item.id, $0) }), in: 6...48)
                }
                ColorPicker(model.t("sign.color"), selection: colorBinding(item))
            case .note(let text):
                TextField(model.t("annotate.noteHint"), text: Binding(get: { text }, set: { editor.setNote(item.id, $0) }), axis: .vertical)
                    .textFieldStyle(.roundedBorder)
                    .lineLimit(3...8)
                ColorRow(selection: colorBinding(item))
            case .mark(let kind) where kind != "redact":
                ColorRow(selection: colorBinding(item))
                if kind == "rectangle" || kind == "ellipse" { widthSlider(item) }
            case .ink:
                ColorRow(selection: colorBinding(item))
                widthSlider(item)
            default:
                EmptyView()
            }
            Button(role: .destructive) { editor.remove(item.id) } label: { Label(model.t("common.remove"), systemImage: "trash") }
                .buttonStyle(SoftButtonStyle(height: 30))
        }
    }

    private func selectedTitle(_ item: Placed) -> String {
        switch item.kind {
        case .text: return model.t("sign.text")
        case .image: return model.t("sign.signatures")
        case .note: return model.t("annotate.tool.note")
        case .ink: return model.t("annotate.tool.ink")
        case .mark(let k): return k == "redact" ? model.t("tool.redact.title") : model.t("annotate.tool.\(k)")
        }
    }

    private func colorBinding(_ item: Placed) -> Binding<Color> {
        Binding(get: { editor.items.first(where: { $0.id == item.id })?.color ?? item.color },
                set: { c in if let i = editor.items.firstIndex(where: { $0.id == item.id }) { editor.items[i].color = c } })
    }

    private func widthSlider(_ item: Placed) -> some View {
        HStack {
            Text(model.t("annotate.width"))
            Slider(value: Binding(get: { editor.items.first(where: { $0.id == item.id })?.lineWidth ?? item.lineWidth },
                                  set: { w in if let i = editor.items.firstIndex(where: { $0.id == item.id }) { editor.items[i].lineWidth = w } }),
                   in: 0.5...12)
        }
    }

    private var fieldsPanel: some View {
        OptionGroup(title: model.t("fill.fields")) {
            if editor.fields.isEmpty {
                Text(model.t("fill.noFields")).font(.callout).foregroundStyle(.secondary)
            }
            ForEach(editor.fields) { f in
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        Text(f.label).font(.callout.weight(.medium))
                        Spacer()
                        if f.page > 0 { Text(model.t("fill.pageOf", ["page": "\(f.page)"])).font(.caption2).foregroundStyle(.secondary) }
                    }
                    field(f).disabled(f.readOnly)
                    if f.readOnly { Text(model.t("fill.readOnly")).font(.caption2).foregroundStyle(.secondary) }
                }
            }
        }
    }

    @ViewBuilder private func field(_ f: FormField) -> some View {
        switch f.kind {
        case "checkbox":
            Toggle("", isOn: Binding(get: { editor.checks[f.name] ?? false }, set: { editor.checks[f.name] = $0; editor.values[f.name] = $0 }))
                .labelsHidden()
        case "radio", "choice":
            Picker("", selection: Binding(get: { editor.texts[f.name] ?? "" }, set: { editor.texts[f.name] = $0; editor.values[f.name] = $0 })) {
                Text(model.t("fill.choose")).tag("")
                ForEach(f.options, id: \.self) { Text($0).tag($0) }
            }
            .labelsHidden()
        case "signature":
            EmptyView()
        default:
            TextField("", text: Binding(get: { editor.texts[f.name] ?? "" }, set: { editor.texts[f.name] = $0; editor.values[f.name] = $0 }),
                      axis: f.multiline ? .vertical : .horizontal)
                .textFieldStyle(.roundedBorder)
                .lineLimit(f.multiline ? 3...6 : 1...1)
        }
    }

    private var changedValues: [String: Any] { editor.values }

    private func save() {
        if mode == .annotate { return saveAnnotations() }
        if mode == .redact { return saveRedacted() }
        guard let e = single.entry,
              let out = model.saveLocation(suggest: model.suggestedName(for: e.url, tool: tool), next: e.url) else { return }
        let items = editor.items
        let values = changedValues
        Task {
            let result = await model.work { () async throws -> Answer? in
                var source = e.url
                var password = e.password
                var last: Answer?
                if !values.isEmpty {
                    let target = items.isEmpty ? out : model.tempFile("pdf")
                    var request: [String: Any] = ["op": "fillForm", "path": source.path, "output": target.path, "values": values]
                    if let p = password { request["password"] = p }
                    last = try await Engine.runAsync(request)
                    source = target
                    password = nil
                }
                if !items.isEmpty {
                    var list: [[String: Any]] = []
                    for item in items {
                        var d: [String: Any] = ["page": item.page, "x": item.rect.minX, "y": item.rect.minY,
                                                "width": item.rect.width, "height": item.rect.height]
                        switch item.kind {
                        case .image(let png):
                            let file = model.tempFile("png")
                            try png.write(to: file)
                            d["image"] = file.path
                        case .mark, .ink, .note:
                            continue
                        case .text(let text):
                            d["text"] = text
                            d["color"] = item.color.hex
                            // A picture of the same text, used when the PDF's built-in font can't show it.
                            if let png = await TextPicture.png(text, height: item.rect.height, color: item.color) {
                                let file = model.tempFile("png")
                                try png.write(to: file)
                                d["image"] = file.path
                            }
                        }
                        list.append(d)
                    }
                    var request: [String: Any] = ["op": "stamp", "path": source.path, "output": out.path, "items": list]
                    if let p = password { request["password"] = p }
                    last = try await Engine.runAsync(request)
                }
                return last
            }
            if let result { model.showSaved([out], passwordRemoved: result?.bool("passwordRemoved") ?? false) }
        }
    }

    private func saveAnnotations() {
        guard let e = single.entry else { return }
        if editor.items.contains(where: { if case .note(let t) = $0.kind { return t.trimmingCharacters(in: .whitespaces).isEmpty } else { return false } }) {
            model.show(Banner(text: model.t("annotate.noteNeeded"), isError: true))
            return
        }
        guard let out = model.saveLocation(suggest: model.suggestedName(for: e.url, tool: tool), next: e.url) else { return }
        let list: [[String: Any]] = editor.items.compactMap { item in
            guard let kind = item.annotationKind else { return nil }
            var d: [String: Any] = ["page": item.page, "kind": kind, "x": item.rect.minX, "y": item.rect.minY,
                                    "width": item.rect.width, "height": item.rect.height, "color": item.color.hex,
                                    "lineWidth": item.lineWidth]
            switch item.kind {
            case .ink(let strokes):
                d["strokes"] = strokes.map { $0.map { [Double($0.x + item.rect.minX), Double($0.y + item.rect.minY)] } }
            case .note(let text):
                d["text"] = text
            default:
                break
            }
            return d
        }
        var request: [String: Any] = ["op": "annotate", "path": e.url.path, "output": out.path, "items": list]
        if let p = e.password { request["password"] = p }
        Task {
            if let a = await model.work({ try await Engine.runAsync(request) }) {
                model.showSaved([out], passwordRemoved: a.bool("passwordRemoved"))
            }
        }
    }

    /// Each page with black boxes is drawn with the boxes on it, and the engine swaps the page for
    /// that picture.
    private func saveRedacted() {
        guard let e = single.entry,
              let out = model.saveLocation(suggest: model.suggestedName(for: e.url, tool: tool), next: e.url) else { return }
        var boxes: [Int: [CGRect]] = [:]
        for item in editor.items { boxes[item.page, default: []].append(item.rect) }
        let url = e.url, password = e.password, workDir = model.workDir
        Task {
            let result = await model.work { () async throws -> Answer in
                let pages = try await Task.detached { () throws -> [[String: Any]] in
                    guard let doc = Rendering.document(url, password: password) else { throw EngineError("damaged") }
                    var list: [[String: Any]] = []
                    for (n, rects) in boxes.sorted(by: { $0.key < $1.key }) {
                        guard let page = doc.page(at: n - 1), let png = Redaction.png(page, boxes: rects) else { throw EngineError("encodeFailed") }
                        let file = workDir.appendingPathComponent(UUID().uuidString).appendingPathExtension("png")
                        try png.write(to: file)
                        list.append(["page": n, "image": file.path])
                    }
                    return list
                }.value
                var request: [String: Any] = ["op": "redact", "path": url.path, "output": out.path, "pages": pages]
                if let password { request["password"] = password }
                return try await Engine.runAsync(request)
            }
            if let result { model.showSaved([out], passwordRemoved: result.bool("passwordRemoved")) }
        }
    }
}

/// A page drawn with black boxes on it, for Redact.
enum Redaction {
    /// About 200 dots per inch: sharp enough to read and print.
    static let scale: CGFloat = 200 / 72

    static func png(_ page: PDFPage, boxes: [CGRect]) -> Data? {
        let shown = Rendering.shownSize(page)
        guard let img = Rendering.image(page, scale: scale),
              let ctx = CGContext(data: nil, width: img.width, height: img.height, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                  bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        let full = CGRect(x: 0, y: 0, width: img.width, height: img.height)
        ctx.draw(img, in: full)
        let kx = CGFloat(img.width) / max(shown.width, 1), ky = CGFloat(img.height) / max(shown.height, 1)
        ctx.setFillColor(.black)
        for b in boxes {
            // The boxes are measured from the top; the picture's rows start at the bottom.
            ctx.fill(CGRect(x: b.minX * kx, y: (shown.height - b.maxY) * ky, width: b.width * kx, height: b.height * ky).integral)
        }
        guard let done = ctx.makeImage() else { return nil }
        return Rendering.png(done)
    }
}

/// A row of colour dots to pick from.
struct ColorRow: View {
    @Binding var selection: Color

    var body: some View {
        HStack(spacing: 8) {
            ForEach(Array(MarkColors.all.enumerated()), id: \.offset) { _, c in
                Button { selection = c } label: {
                    Circle().fill(c).frame(width: 22, height: 22)
                        .overlay(Circle().strokeBorder(selection.hex == c.hex ? Brand.pink : Color.primary.opacity(0.15),
                                                       lineWidth: selection.hex == c.hex ? 2.5 : 1))
                }
                .buttonStyle(.plain)
            }
            ColorPicker("", selection: $selection).labelsHidden()
        }
    }
}

/// The page with what's been placed on it. Drag an item to move it; drag its corner to resize.
struct PageCanvas: View {
    @ObservedObject var editor: PageEditor

    var body: some View {
        GeometryReader { geo in
            let scale = min(geo.size.width / max(editor.shown.width, 1), geo.size.height / max(editor.shown.height, 1))
            let size = CGSize(width: editor.shown.width * scale, height: editor.shown.height * scale)
            ZStack(alignment: .topLeading) {
                if let img = editor.pageImage {
                    Image(nsImage: img).resizable().frame(width: size.width, height: size.height)
                } else {
                    Rectangle().fill(.white).frame(width: size.width, height: size.height)
                }
                ForEach(editor.items.filter { $0.page == editor.index + 1 }) { item in
                    PlacedView(item: item, scale: scale, selected: editor.selected == item.id, bounds: editor.shown) { rect in
                        if let i = editor.items.firstIndex(where: { $0.id == item.id }) { editor.items[i].rect = rect }
                    } select: {
                        editor.selected = item.id
                    }
                }
                if let draft = editor.draft {
                    PlacedView(item: draft, scale: scale, selected: false, bounds: editor.shown) { _ in } select: {}
                        .allowsHitTesting(false)
                }
                if editor.drawTool != "select" {
                    // Drawing tools: a drag on the page draws; a click places a note.
                    Color.clear
                        .frame(width: size.width, height: size.height)
                        .contentShape(Rectangle())
                        .gesture(DragGesture(minimumDistance: 0)
                            .onChanged { v in
                                let a = CGPoint(x: v.startLocation.x / scale, y: v.startLocation.y / scale)
                                let b = CGPoint(x: v.location.x / scale, y: v.location.y / scale)
                                editor.drawing(from: a, to: b)
                            }
                            .onEnded { v in editor.finishDrawing(at: CGPoint(x: v.location.x / scale, y: v.location.y / scale)) })
                        .onContinuousHover { phase in
                            if case .active = phase { NSCursor.crosshair.set() } else { NSCursor.arrow.set() }
                        }
                }
            }
            .frame(width: size.width, height: size.height)
            .clipped()
            .shadow(color: .black.opacity(0.2), radius: 6, y: 2)
            .contentShape(Rectangle())
            .onTapGesture { editor.selected = nil }
            .frame(width: geo.size.width, height: geo.size.height)
        }
    }
}

struct PlacedView: View {
    let item: Placed
    let scale: CGFloat
    let selected: Bool
    let bounds: CGSize
    let change: (CGRect) -> Void
    let select: () -> Void
    @State private var start: CGRect?

    var body: some View {
        let r = item.rect
        content
            .frame(width: r.width * scale, height: r.height * scale)
            .overlay(RoundedRectangle(cornerRadius: 2).strokeBorder(selected ? Brand.pink : Color.clear, style: StrokeStyle(lineWidth: 1.5, dash: [4, 3])))
            .overlay(alignment: .bottomTrailing) {
                if selected && item.resize != .none {
                    Circle().fill(Brand.pink).frame(width: 12, height: 12).offset(x: 6, y: 6)
                        .gesture(DragGesture().onChanged { v in
                            let s = start ?? r
                            if start == nil { start = r }
                            if item.resize == .free {
                                let w = min(max(4, s.width + v.translation.width / scale), bounds.width - s.minX)
                                let h = min(max(4, s.height + v.translation.height / scale), bounds.height - s.minY)
                                change(CGRect(x: s.minX, y: s.minY, width: w, height: h))
                            } else {
                                let w = max(20, s.width + v.translation.width / scale)
                                change(CGRect(x: s.minX, y: s.minY, width: w, height: w * s.height / max(s.width, 1)))
                            }
                        }.onEnded { _ in start = nil })
                }
            }
            .position(x: (r.minX + r.width / 2) * scale, y: (r.minY + r.height / 2) * scale)
            .gesture(DragGesture().onChanged { v in
                let s = start ?? r
                if start == nil { start = r; select() }
                let x = min(max(s.minX + v.translation.width / scale, 0), bounds.width - s.width)
                let y = min(max(s.minY + v.translation.height / scale, 0), bounds.height - s.height)
                change(CGRect(x: x, y: y, width: s.width, height: s.height))
            }.onEnded { _ in start = nil })
            .onTapGesture(perform: select)
    }

    @ViewBuilder private var content: some View {
        switch item.kind {
        case .image(let png):
            if let img = NSImage(data: png) { Image(nsImage: img).resizable() }
        case .text(let text):
            Text(text)
                .font(.custom("Helvetica", size: item.rect.height / 1.15 * scale))
                .foregroundStyle(item.color)
                .lineLimit(1)
                .fixedSize()
                .frame(maxWidth: .infinity, alignment: .leading)
        case .mark(let kind):
            mark(kind)
        case .ink(let strokes):
            Path { path in
                for stroke in strokes {
                    guard let first = stroke.first else { continue }
                    path.move(to: CGPoint(x: first.x * scale, y: first.y * scale))
                    if stroke.count == 1 { path.addLine(to: CGPoint(x: first.x * scale + 0.1, y: first.y * scale)) }
                    for p in stroke.dropFirst() { path.addLine(to: CGPoint(x: p.x * scale, y: p.y * scale)) }
                }
            }
            .stroke(item.color, style: StrokeStyle(lineWidth: item.lineWidth * scale, lineCap: .round, lineJoin: .round))
        case .note:
            Image(systemName: "note.text")
                .font(.system(size: 13 * max(scale, 0.6), weight: .semibold))
                .foregroundStyle(Color.black.opacity(0.75))
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(RoundedRectangle(cornerRadius: 3).fill(item.color))
                .overlay(RoundedRectangle(cornerRadius: 3).strokeBorder(Color.black.opacity(0.5), lineWidth: 0.75))
        }
    }

    @ViewBuilder private func mark(_ kind: String) -> some View {
        let thick = max(1, min(max(item.rect.height * 0.07, 0.75), 3) * scale)
        switch kind {
        case "highlight":
            Rectangle().fill(item.color.opacity(0.45))
        case "underline":
            VStack(spacing: 0) { Spacer(minLength: 0); Rectangle().fill(item.color).frame(height: thick) }
        case "strikeout":
            GeometryReader { g in
                Rectangle().fill(item.color).frame(height: thick).position(x: g.size.width / 2, y: g.size.height * 0.55)
            }
        case "rectangle":
            Rectangle().strokeBorder(item.color, lineWidth: max(0.5, item.lineWidth * scale))
        case "ellipse":
            Ellipse().strokeBorder(item.color, lineWidth: max(0.5, item.lineWidth * scale))
        default:
            Rectangle().fill(.black)
        }
    }
}

/// A transparent PNG of a line of text, for scripts the PDF's built-in Helvetica can't show.
enum TextPicture {
    @MainActor static func png(_ text: String, height: CGFloat, color: Color) -> Data? {
        let view = Text(text)
            .font(.system(size: height / 1.15))
            .foregroundStyle(color)
            .fixedSize()
            .padding(.horizontal, 1)
        let renderer = ImageRenderer(content: view)
        renderer.scale = 4
        renderer.isOpaque = false
        guard let cg = renderer.cgImage else { return nil }
        return Rendering.png(cg)
    }
}

extension Color {
    /// "#rrggbb" for the engine.
    var hex: String {
        let c = NSColor(self).usingColorSpace(.sRGB) ?? .black
        return String(format: "#%02x%02x%02x", Int(c.redComponent * 255), Int(c.greenComponent * 255), Int(c.blueComponent * 255))
    }
}
