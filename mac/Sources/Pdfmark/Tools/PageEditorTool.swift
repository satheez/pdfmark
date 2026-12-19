import AppKit
import PDFKit
import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

/// Something put on a page: a signature picture or a line of text. Its box is in points as the
/// page is shown (top-left origin), which is what the engine takes.
struct Placed: Identifiable, Equatable {
    enum Kind: Equatable {
        case image(Data)
        case text(String)
    }

    let id = UUID()
    var page: Int
    var rect: CGRect
    var kind: Kind
    var color = Color(red: 0.05, green: 0.1, blue: 0.45)

    var isText: Bool { if case .text = kind { return true } else { return false } }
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
}

struct PageEditorTool: View {
    enum Mode { case sign, fill }

    @EnvironmentObject var model: AppModel
    let mode: Mode
    @StateObject private var single = SinglePdf()
    @StateObject private var editor = PageEditor()
    @State private var newSignature = false
    @State private var newText = ""

    private var tool: String { mode == .sign ? "sign" : "fill" }

    var body: some View {
        ToolPage(tool: tool, saveTitle: model.t(mode == .sign ? "sign.save" : "fill.save"), canSave: canSave, save: save) {
            SinglePdfGate(tool: tool, single: single) { _ in
                VStack(spacing: 8) {
                    pager
                    PageCanvas(editor: editor)
                }
            }
            .onChange(of: single.entry?.id) { _, _ in
                if let e = single.entry { Task { await editor.load(e, forms: mode == .fill) } }
            }
        } side: {
            if mode == .fill { fieldsPanel }
            if mode == .sign { signaturesPanel }
            textPanel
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
            Text(model.t("sign.place")).font(.caption).foregroundStyle(.secondary).lineLimit(1)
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
        OptionGroup(title: item.isText ? model.t("sign.text") : model.t("sign.signatures")) {
            if case .text(let text) = item.kind {
                TextField("", text: Binding(get: { text }, set: { editor.setText(item.id, $0) })).textFieldStyle(.roundedBorder)
                HStack {
                    Text(model.t("sign.size"))
                    Slider(value: Binding(get: { item.rect.height / 1.15 }, set: { editor.setTextSize(item.id, $0) }), in: 6...48)
                }
                ColorPicker(model.t("sign.color"), selection: Binding(
                    get: { item.color },
                    set: { c in if let i = editor.items.firstIndex(where: { $0.id == item.id }) { editor.items[i].color = c } }))
            }
            Button(role: .destructive) { editor.remove(item.id) } label: { Label(model.t("common.remove"), systemImage: "trash") }
                .buttonStyle(SoftButtonStyle(height: 30))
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
                if selected && !item.isText {
                    Circle().fill(Brand.pink).frame(width: 12, height: 12).offset(x: 6, y: 6)
                        .gesture(DragGesture().onChanged { v in
                            let s = start ?? r
                            if start == nil { start = r }
                            let w = max(20, s.width + v.translation.width / scale)
                            change(CGRect(x: s.minX, y: s.minY, width: w, height: w * s.height / max(s.width, 1)))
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
