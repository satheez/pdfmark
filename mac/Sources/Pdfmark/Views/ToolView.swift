import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

/// Opens the right tool.
struct ToolView: View {
    let id: String

    var body: some View {
        switch id {
        case "merge": MergeTool()
        case "split": SplitTool()
        case "organise": OrganiseTool()
        case "compress": CompressTool()
        case "sign": PageEditorTool(mode: .sign)
        case "fill": PageEditorTool(mode: .fill)
        case "annotate": PageEditorTool(mode: .annotate)
        case "redact": PageEditorTool(mode: .redact)
        case "watermark": WatermarkTool()
        case "pageNumbers": PageNumbersTool()
        case "crop": CropTool()
        case "toWord": ToWordTool()
        case "ocr": OcrTool()
        case "imagesToPdf": ImagesTool()
        case "pdfToImages": ToImagesTool()
        case "protect": ProtectTool()
        case "batch": BatchTool()
        default: Text(id)
        }
    }
}

/// The layout every tool shares: its name, the work area, and options with one Save button.
struct ToolPage<Main: View, Side: View>: View {
    @EnvironmentObject var model: AppModel
    let tool: String
    let saveTitle: String
    let canSave: Bool
    let save: () -> Void
    @ViewBuilder let main: () -> Main
    @ViewBuilder let side: () -> Side

    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 12) {
                    Image(systemName: ToolIcon.symbol(tool))
                        .font(.system(size: 17, weight: .semibold))
                        .foregroundStyle(.white)
                        .frame(width: 34, height: 34)
                        .background(RoundedRectangle(cornerRadius: 9, style: .continuous)
                            .fill(ToolIcon.color(model.files.tool(tool)?.color ?? "").gradient))
                    VStack(alignment: .leading, spacing: 1) {
                        Text(model.t("tool.\(tool).title")).font(.title2.weight(.semibold))
                        Text(model.t("tool.\(tool).about")).foregroundStyle(.secondary)
                    }
                }
                main()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .card(padding: 12)
            }
            VStack(alignment: .leading, spacing: 16) {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) { side() }
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                Button(action: save) {
                    Text(saveTitle).frame(maxWidth: .infinity)
                }
                .buttonStyle(GradientButtonStyle(height: 42))
                .disabled(!canSave || model.busy)
                .keyboardShortcut("s", modifiers: .command)
            }
            .frame(width: 320)
            .card()
        }
    }
}

/// A file in a tool's list.
@MainActor
final class FileEntry: ObservableObject, Identifiable {
    let id = UUID()
    let url: URL
    let isImage: Bool
    @Published var pages = 0
    @Published var bytes: Int64 = 0
    @Published var password: String?
    @Published var thumb: NSImage?
    /// Pages to use, as typed ("1-3, 5"); empty for all.
    @Published var range = ""
    @Published var result: String?
    @Published var failed = false

    init(url: URL, isImage: Bool) {
        self.url = url
        self.isImage = isImage
    }

    var name: String { url.lastPathComponent }
}

/// Files a tool works on, with what it accepts.
@MainActor
final class FileList: ObservableObject {
    @Published var entries: [FileEntry] = []

    /// Adds files the tool can use, asking for passwords where needed. Returns false if some were
    /// the wrong kind.
    @discardableResult
    func add(_ urls: [URL], model: AppModel, pdf: Bool, images: Bool, single: Bool = false) async -> Bool {
        var allFit = true
        for url in urls {
            let isPdf = model.files.isPdf(url), isImage = model.files.isImage(url)
            guard (pdf && isPdf) || (images && isImage) else { allFit = false; continue }
            if entries.contains(where: { $0.url.standardizedFileURL == url.standardizedFileURL }) { continue }
            let entry = FileEntry(url: url, isImage: isImage)
            if isPdf {
                let password: String?
                do { password = try await model.password(for: url) } catch {
                    if !(error is CancellationError) { model.showError(error) }
                    continue
                }
                entry.password = password
                if let info = try? PdfInfo.read(url, password: password) {
                    entry.pages = info.pages
                    entry.bytes = info.bytes
                }
            } else {
                entry.pages = 1
                entry.bytes = Int64((try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize ?? 0)
            }
            if single { entries = [entry] } else { entries.append(entry) }
            let pw = entry.password
            Task {
                let t = await Task.detached { Rendering.preview(url, width: 48, password: pw) }.value
                entry.thumb = t
            }
            if single { break }
        }
        if !allFit {
            model.show(Banner(text: model.t(pdf && !images ? "common.needsPdf" : "common.needsImages"), isError: true))
        }
        return allFit
    }

    func move(from: IndexSet, to: Int) { entries.move(fromOffsets: from, toOffset: to) }
    func remove(_ entry: FileEntry) { entries.removeAll { $0.id == entry.id } }
}

/// The list of files, reorderable by dragging, with a row of buttons to add and clear.
struct FileListView: View {
    @EnvironmentObject var model: AppModel
    let tool: String
    @ObservedObject var list: FileList
    var pdf = true
    var images = false
    var showRanges = false
    var hint: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if list.entries.isEmpty {
                EmptyFiles(pdf: pdf, images: images) { urls in
                    Task { await list.add(urls, model: model, pdf: pdf, images: images) }
                }
            } else {
                List {
                    ForEach(list.entries) { entry in
                        FileRow(entry: entry, showRange: showRanges && !entry.isImage) { list.remove(entry) }
                    }
                    .onMove { list.move(from: $0, to: $1) }
                }
                .scrollContentBackground(.hidden)
                .listStyle(.plain)
            }
            HStack {
                if let hint, !list.entries.isEmpty { Text(hint).font(.caption).foregroundStyle(.secondary) }
                Spacer()
                if !list.entries.isEmpty {
                    Button(model.t("common.clear")) { list.entries = [] }.buttonStyle(SoftButtonStyle(height: 30))
                }
                Button(model.t("common.add")) {
                    let urls = model.choose(pdf: pdf, images: images, multiple: true)
                    Task { await list.add(urls, model: model, pdf: pdf, images: images) }
                }
                .buttonStyle(SoftButtonStyle(height: 30))
            }
        }
        .onAppear { take() }
        // SwiftUI can keep this view when one tool's page replaces another of the same shape.
        .task(id: tool) { take() }
        .onChange(of: model.pending[tool] ?? []) { _, _ in take() }
    }

    /// Takes files handed over from the home screen or dropped on the window.
    private func take() {
        let urls = model.take(for: tool)
        guard !urls.isEmpty else { return }
        Task { await list.add(urls, model: model, pdf: pdf, images: images) }
    }
}

struct FileRow: View {
    @EnvironmentObject var model: AppModel
    @ObservedObject var entry: FileEntry
    var showRange = false
    let remove: () -> Void

    var body: some View {
        HStack(spacing: 12) {
            ZStack {
                RoundedRectangle(cornerRadius: 4).fill(Color.primary.opacity(0.06))
                if let thumb = entry.thumb {
                    Image(nsImage: thumb).resizable().scaledToFit()
                } else {
                    Image(systemName: entry.isImage ? "photo" : "doc.richtext").foregroundStyle(.secondary)
                }
            }
            .frame(width: 40, height: 52)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(entry.name).lineLimit(1).truncationMode(.middle).font(.system(size: 13, weight: .medium))
                    if entry.password != nil { Image(systemName: "lock.open.fill").font(.caption).foregroundStyle(.secondary) }
                }
                HStack(spacing: 8) {
                    if !entry.isImage {
                        Text(entry.pages == 1 ? model.t("common.onePage") : model.t("common.pages", ["count": "\(entry.pages)"]))
                    }
                    Text(Formatting.bytes(entry.bytes))
                    if let r = entry.result { Text(r).foregroundStyle(entry.failed ? Color.red : Color.green).fontWeight(.medium) }
                }
                .font(.caption)
                .foregroundStyle(.secondary)
            }
            Spacer()
            if showRange {
                TextField(model.t("merge.pagesHint"), text: $entry.range)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 110)
                    .help(model.t("split.rangesHint"))
            }
            Button(action: remove) { Image(systemName: "xmark") }
                .buttonStyle(IconButtonStyle())
                .help(model.t("common.remove"))
        }
        .padding(.vertical, 4)
    }
}

/// Shown before any file is added.
struct EmptyFiles: View {
    @EnvironmentObject var model: AppModel
    var pdf: Bool
    var images: Bool
    let add: ([URL]) -> Void

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: images && !pdf ? "photo.on.rectangle.angled" : "doc.on.doc")
                .font(.system(size: 42, weight: .light))
                .foregroundStyle(Brand.gradient)
            Text(model.t("common.empty")).foregroundStyle(.secondary)
            Button(pdf && !images ? model.t("common.choosePdf") : model.t("common.add")) {
                add(model.choose(pdf: pdf, images: images, multiple: true))
            }
            .buttonStyle(GradientButtonStyle())
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

/// One PDF that a tool works on, with a button to pick another.
struct SinglePdfHeader: View {
    @EnvironmentObject var model: AppModel
    @ObservedObject var entry: FileEntry
    let change: () -> Void

    var body: some View {
        HStack(spacing: 10) {
            Image(systemName: "doc.richtext").foregroundStyle(Brand.pink)
            Text(entry.name).font(.headline).lineLimit(1).truncationMode(.middle)
            Text(entry.pages == 1 ? model.t("common.onePage") : model.t("common.pages", ["count": "\(entry.pages)"]))
                .foregroundStyle(.secondary)
            Spacer()
            Button(model.t("common.change"), action: change).buttonStyle(SoftButtonStyle(height: 28))
        }
    }
}

/// Holds the one PDF a single-file tool works on.
@MainActor
final class SinglePdf: ObservableObject {
    @Published var entry: FileEntry?
    let list = FileList()

    func load(_ urls: [URL], model: AppModel) async {
        await list.add(urls, model: model, pdf: true, images: false, single: true)
        entry = list.entries.first
    }

    func choose(model: AppModel) async {
        let urls = model.choose(pdf: true, images: false, multiple: false)
        if !urls.isEmpty { await load(urls, model: model) }
    }
}

/// The start of a single-file tool: a big Choose button, and the hand-over from the home screen.
struct SinglePdfGate<Content: View>: View {
    @EnvironmentObject var model: AppModel
    let tool: String
    @ObservedObject var single: SinglePdf
    @ViewBuilder let content: (FileEntry) -> Content

    var body: some View {
        Group {
            if let entry = single.entry {
                VStack(alignment: .leading, spacing: 10) {
                    SinglePdfHeader(entry: entry) { Task { await single.choose(model: model) } }
                    content(entry)
                }
            } else {
                EmptyFiles(pdf: true, images: false) { urls in Task { await single.load(urls, model: model) } }
            }
        }
        .onAppear { take() }
        // SwiftUI can keep this view when one tool's page replaces another of the same shape.
        .task(id: tool) { take() }
        .onChange(of: model.pending[tool] ?? []) { _, _ in take() }
    }

    private func take() {
        let urls = model.take(for: tool).filter(model.files.isPdf)
        guard !urls.isEmpty else { return }
        Task { await single.load(urls, model: model) }
    }
}

/// A labelled group of options in the side panel.
struct OptionGroup<Content: View>: View {
    let title: String
    @ViewBuilder let content: () -> Content

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            FieldTitle(text: title)
            content()
        }
    }
}
