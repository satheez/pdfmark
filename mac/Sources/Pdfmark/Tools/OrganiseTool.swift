import PDFKit
import PdfmarkKit
import SwiftUI

/// One page in the new order.
struct OrgPage: Identifiable, Equatable {
    let id = UUID()
    /// Index into the sources, or nil for a blank page.
    var source: Int?
    var page: Int
    /// Extra quarter turns the person added, in degrees.
    var rotate = 0
    var thumb: NSImage?
    var size = CGSize(width: 595.28, height: 841.89)
}

@MainActor
final class Organiser: ObservableObject {
    @Published var sources: [FileEntry] = []
    @Published var pages: [OrgPage] = []
    @Published var selection: Set<UUID> = []

    func add(_ entry: FileEntry) async {
        let index = sources.count
        sources.append(entry)
        let url = entry.url, password = entry.password
        let made = await Task.detached { () -> [(NSImage, CGSize)] in
            guard let doc = Rendering.document(url, password: password) else { return [] }
            return (0..<min(doc.pageCount, 1000)).compactMap { i in
                guard let p = doc.page(at: i) else { return nil }
                return (Rendering.thumbnail(p, width: 120), Rendering.shownSize(p))
            }
        }.value
        pages += made.enumerated().map { OrgPage(source: index, page: $0.offset + 1, thumb: $0.element.0, size: $0.element.1) }
    }

    func reset() async {
        let first = sources.first
        sources = []
        pages = []
        selection = []
        if let first { await add(first) }
    }

    var targets: [UUID] { selection.isEmpty ? [] : pages.filter { selection.contains($0.id) }.map(\.id) }

    func rotate(_ degrees: Int) {
        for i in pages.indices where selection.contains(pages[i].id) {
            pages[i].rotate = ((pages[i].rotate + degrees) % 360 + 360) % 360
        }
    }

    func delete() {
        pages.removeAll { selection.contains($0.id) }
        selection = []
    }

    func duplicate() {
        var out: [OrgPage] = []
        for p in pages {
            out.append(p)
            if selection.contains(p.id) {
                var copy = OrgPage(source: p.source, page: p.page, rotate: p.rotate, thumb: p.thumb, size: p.size)
                copy.rotate = p.rotate
                out.append(copy)
            }
        }
        pages = out
    }

    func addBlank() {
        let size = pages.first?.size ?? CGSize(width: 595.28, height: 841.89)
        let blank = OrgPage(source: nil, page: 0, size: size)
        if let last = pages.lastIndex(where: { selection.contains($0.id) }) {
            pages.insert(blank, at: last + 1)
        } else {
            pages.append(blank)
        }
    }

    func move(_ id: UUID, before target: UUID) {
        guard id != target, let from = pages.firstIndex(where: { $0.id == id }) else { return }
        let page = pages.remove(at: from)
        let to = pages.firstIndex(where: { $0.id == target }) ?? pages.count
        pages.insert(page, at: to)
    }

    var request: [String: Any] {
        let list: [[String: Any]] = pages.map { p in
            if let s = p.source { return ["source": s, "page": p.page, "rotate": p.rotate] }
            return ["blank": true, "width": p.size.width, "height": p.size.height]
        }
        let src: [[String: Any]] = sources.map { e in
            var d: [String: Any] = ["path": e.url.path, "kind": "pdf"]
            if let p = e.password { d["password"] = p }
            return d
        }
        return ["op": "organise", "sources": src, "pages": list]
    }
}

struct OrganiseTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @StateObject private var org = Organiser()
    @State private var replace = false

    var body: some View {
        ToolPage(tool: "organise", saveTitle: model.t("organise.save"), canSave: !org.pages.isEmpty, save: save) {
            SinglePdfGate(tool: "organise", single: single) { _ in
                VStack(alignment: .leading, spacing: 8) {
                    actions
                    grid
                }
            }
            .onChange(of: single.entry?.id) { _, _ in
                Task {
                    org.sources = []
                    org.pages = []
                    org.selection = []
                    if let e = single.entry { await org.add(e) }
                }
            }
        } side: {
            Text(model.t("organise.hint")).font(.callout).foregroundStyle(.secondary)
            Text(model.t("common.pages", ["count": "\(org.pages.count)"])).font(.title3.weight(.semibold))
            if !org.selection.isEmpty {
                Text(model.t("organise.selected", ["count": "\(org.selection.count)"])).foregroundStyle(Brand.pink)
            }
            Toggle(model.t("common.replaceOriginal"), isOn: $replace)
            if replace { Text(model.t("common.replaceWarning")).font(.caption).foregroundStyle(.orange) }
        }
    }

    /// The buttons with their names, or only their icons (named on hover) when the window is narrow.
    private var actions: some View {
        ViewThatFits(in: .horizontal) {
            actionRow.labelStyle(.titleAndIcon)
            actionRow.labelStyle(.iconOnly)
        }
        .buttonStyle(SoftButtonStyle(height: 28))
        .disabled(model.busy)
    }

    private var actionRow: some View {
        HStack(spacing: 8) {
            Button { org.rotate(-90) } label: { Label(model.t("organise.rotateLeft"), systemImage: "rotate.left") }.help(model.t("organise.rotateLeft"))
            Button { org.rotate(90) } label: { Label(model.t("organise.rotateRight"), systemImage: "rotate.right") }.help(model.t("organise.rotateRight"))
            Button { org.duplicate() } label: { Label(model.t("organise.duplicate"), systemImage: "plus.square.on.square") }.help(model.t("organise.duplicate"))
            Button(role: .destructive) { org.delete() } label: { Label(model.t("organise.delete"), systemImage: "trash") }.help(model.t("organise.delete"))
            Divider().frame(height: 20)
            Button { org.addBlank() } label: { Label(model.t("organise.blank"), systemImage: "doc.badge.plus") }.help(model.t("organise.blank"))
            Button {
                let urls = model.choose(pdf: true, images: false, multiple: false)
                Task {
                    let extra = FileList()
                    await extra.add(urls, model: model, pdf: true, images: false)
                    if let e = extra.entries.first { await org.add(e) }
                }
            } label: { Label(model.t("organise.insert"), systemImage: "doc.on.doc") }.help(model.t("organise.insert"))
            Spacer()
            Button(model.t("organise.selectAll")) { org.selection = Set(org.pages.map(\.id)) }
            Button(model.t("organise.reset")) { Task { await org.reset() } }
        }
    }

    private var grid: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 132), spacing: 16)], spacing: 16) {
                ForEach(Array(org.pages.enumerated()), id: \.element.id) { i, p in
                    PageTile(page: p, number: i + 1, selected: org.selection.contains(p.id), blankLabel: model.t("organise.blankLabel"))
                        .onTapGesture {
                            if NSEvent.modifierFlags.contains(.command) || NSEvent.modifierFlags.contains(.shift) || org.selection.contains(p.id) {
                                if org.selection.contains(p.id) { org.selection.remove(p.id) } else { org.selection.insert(p.id) }
                            } else {
                                org.selection = [p.id]
                            }
                        }
                        .draggable(p.id.uuidString)
                        .dropDestination(for: String.self) { items, _ in
                            guard let s = items.first, let id = UUID(uuidString: s) else { return false }
                            withAnimation(.snappy(duration: 0.2)) { org.move(id, before: p.id) }
                            return true
                        }
                }
            }
            .padding(10)
        }
    }

    private func save() {
        guard let e = single.entry else { return }
        let out: URL
        if replace {
            out = e.url
        } else {
            guard let u = model.saveLocation(suggest: model.suggestedName(for: e.url, tool: "organise"), next: e.url) else { return }
            out = u
        }
        var request = org.request
        request["output"] = out.path
        request["replaceOriginal"] = replace
        Task {
            if let a = await model.work({ try await Engine.runAsync(request) }) {
                model.showSaved([out], passwordRemoved: a.bool("passwordRemoved"))
            }
        }
    }
}

struct PageTile: View {
    let page: OrgPage
    let number: Int
    let selected: Bool
    let blankLabel: String

    var body: some View {
        VStack(spacing: 6) {
            ZStack {
                if let thumb = page.thumb, page.source != nil {
                    Image(nsImage: thumb).resizable().scaledToFit()
                        .rotationEffect(.degrees(Double(page.rotate)))
                } else {
                    Rectangle().fill(.white)
                        .aspectRatio(page.size.width / max(page.size.height, 1), contentMode: .fit)
                        .overlay(Text(blankLabel).font(.caption).foregroundStyle(.secondary))
                }
            }
            .frame(width: 120, height: 150)
            .shadow(color: .black.opacity(0.15), radius: 3, y: 1)
            .padding(6)
            .background(RoundedRectangle(cornerRadius: 10).fill(selected ? Brand.pink.opacity(0.15) : .clear))
            .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(selected ? Brand.pink : .clear, lineWidth: 2))
            Text("\(number)").font(.caption.weight(.medium)).foregroundStyle(selected ? Brand.pink : .secondary)
        }
        .contentShape(Rectangle())
        .animation(.snappy(duration: 0.2), value: page.rotate)
    }
}
