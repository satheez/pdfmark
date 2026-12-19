import PDFKit
import PdfmarkKit
import SwiftUI

// The tools that work on one PDF: Split, PDF to pictures and Password.

struct SplitTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var mode = "ranges"
    @State private var ranges = ""
    @State private var every = 2

    var body: some View {
        ToolPage(tool: "split", saveTitle: model.t("split.save"), canSave: preview != nil, save: save) {
            SinglePdfGate(tool: "split", single: single) { entry in
                PageStrip(entry: entry, highlight: highlighted(entry))
            }
        } side: {
            OptionGroup(title: model.t("split.mode")) {
                VStack(spacing: 8) {
                    ForEach(["ranges", "every", "each", "extract"], id: \.self) { m in
                        ChoiceTile(title: model.t("split.mode.\(m)"), note: nil, selected: mode == m) { mode = m }
                    }
                }
            }
            if mode == "ranges" || mode == "extract" {
                OptionGroup(title: model.t("split.ranges")) {
                    TextField(model.t("split.rangesHint"), text: $ranges).textFieldStyle(.roundedBorder)
                }
            }
            if mode == "every" {
                OptionGroup(title: model.t("split.every")) {
                    Stepper(value: $every, in: 1...999) { Text("\(every)").font(.title3.weight(.semibold)) }
                }
            }
            if let preview { Text(preview).font(.callout.weight(.medium)) }
            Text(model.t("split.folder")).font(.caption).foregroundStyle(.secondary)
        }
    }

    private func highlighted(_ entry: FileEntry) -> Set<Int> {
        guard mode == "ranges" || mode == "extract" else { return [] }
        return Set(PageRanges.pages(ranges, count: entry.pages))
    }

    private var preview: String? {
        guard let e = single.entry, e.pages > 0 else { return nil }
        switch mode {
        case "ranges":
            let r = PageRanges.ranges(ranges, count: e.pages)
            return r.isEmpty ? nil : model.t("split.preview", ["count": "\(r.count)"])
        case "extract":
            guard let c = PageRanges.check(ranges, count: e.pages) else { return nil }
            return model.t("split.previewOne", ["pages": "\(c.pages)"])
        case "every":
            return model.t("split.preview", ["count": "\((e.pages + every - 1) / every)"])
        default:
            return model.t("split.preview", ["count": "\(e.pages)"])
        }
    }

    private func save() {
        guard let e = single.entry else { return }
        var request: [String: Any] = ["op": "split", "path": e.url.path, "mode": mode, "ranges": ranges, "every": every,
                                      "baseName": Naming.stem(of: e.name)]
        if let p = e.password { request["password"] = p }
        if mode == "extract" {
            guard let out = model.saveLocation(suggest: Naming.stem(of: e.name) + "-pages.pdf", next: e.url) else { return }
            request["output"] = out.path
            request["outputDir"] = out.deletingLastPathComponent().path
        } else {
            guard let dir = model.chooseFolder(startingAt: e.url.deletingLastPathComponent()) else { return }
            request["outputDir"] = dir.path
        }
        Task {
            if let a = await model.work({ try await Engine.runAsync(request) }) {
                let urls = a.list("outputs").compactMap { $0["path"] as? String }.map { URL(fileURLWithPath: $0) }
                model.showSaved(urls, passwordRemoved: a.bool("passwordRemoved"))
            }
        }
    }
}

/// Small pictures of every page, with chosen ones marked.
struct PageStrip: View {
    @EnvironmentObject var model: AppModel
    @ObservedObject var entry: FileEntry
    var highlight: Set<Int> = []
    @State private var thumbs: [NSImage] = []

    var body: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 110), spacing: 14)], spacing: 14) {
                ForEach(Array(thumbs.enumerated()), id: \.offset) { i, img in
                    VStack(spacing: 4) {
                        Image(nsImage: img).resizable().scaledToFit()
                            .frame(height: 140)
                            .shadow(color: .black.opacity(0.15), radius: 3, y: 1)
                            .overlay(RoundedRectangle(cornerRadius: 3)
                                .strokeBorder(highlight.contains(i + 1) ? Brand.pink : .clear, lineWidth: 3))
                        Text("\(i + 1)").font(.caption).foregroundStyle(highlight.contains(i + 1) ? Brand.pink : .secondary)
                    }
                }
            }
            .padding(8)
        }
        .task(id: entry.id) {
            let url = entry.url, password = entry.password
            thumbs = await Task.detached { () -> [NSImage] in
                guard let doc = Rendering.document(url, password: password) else { return [] }
                return (0..<min(doc.pageCount, 500)).compactMap { doc.page(at: $0).map { Rendering.thumbnail($0, width: 100) } }
            }.value
        }
    }
}

struct ToImagesTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var jpeg = false
    @State private var dpi = 150
    @State private var pages = ""

    var body: some View {
        ToolPage(tool: "pdfToImages", saveTitle: model.t("toImages.save"), canSave: valid, save: save) {
            SinglePdfGate(tool: "pdfToImages", single: single) { entry in
                PageStrip(entry: entry, highlight: Set(PageRanges.pages(pages, count: entry.pages)))
            }
        } side: {
            OptionGroup(title: model.t("toImages.format")) {
                Picker("", selection: $jpeg) {
                    Text(model.t("toImages.png")).tag(false)
                    Text(model.t("toImages.jpeg")).tag(true)
                }
                .labelsHidden()
                .pickerStyle(.radioGroup)
            }
            OptionGroup(title: model.t("toImages.dpi")) {
                Picker("", selection: $dpi) {
                    ForEach(model.files.dpiChoices, id: \.self) { Text(model.t("toImages.dpiValue", ["dpi": "\($0)"])).tag($0) }
                }
                .labelsHidden()
                .pickerStyle(.segmented)
            }
            OptionGroup(title: model.t("toImages.pages")) {
                TextField(model.t("toImages.pagesHint"), text: $pages).textFieldStyle(.roundedBorder)
                Text(model.t("split.rangesHint")).font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private var valid: Bool {
        guard let e = single.entry else { return false }
        return pages.trimmingCharacters(in: .whitespaces).isEmpty || PageRanges.check(pages, count: e.pages) != nil
    }

    private func save() {
        guard let e = single.entry, let dir = model.chooseFolder(startingAt: e.url.deletingLastPathComponent()) else { return }
        let numbers = pages.trimmingCharacters(in: .whitespaces).isEmpty ? Array(1...max(e.pages, 1)) : PageRanges.pages(pages, count: e.pages)
        let url = e.url, password = e.password, jpeg = jpeg, dpi = dpi, stem = Naming.stem(of: e.name)
        Task {
            let saved = await model.work { () async throws -> [URL] in
                try await Task.detached { () throws -> [URL] in
                    guard let doc = Rendering.document(url, password: password) else { throw EngineError("damaged") }
                    var out: [URL] = []
                    var existing = Set((try? FileManager.default.contentsOfDirectory(atPath: dir.path)) ?? [])
                    for n in numbers {
                        guard let page = doc.page(at: n - 1), let img = Rendering.image(page, scale: CGFloat(dpi) / 72) else { continue }
                        guard let name = Naming.outputName(original: stem + ".pdf", suffix: " page \(n)", extension: jpeg ? "jpg" : "png",
                                                           existing: existing, policy: .number) else { continue }
                        existing.insert(name)
                        let file = dir.appendingPathComponent(name)
                        if Rendering.write(img, to: file, jpeg: jpeg, dpi: dpi) { out.append(file) } else { throw EngineError("writeFailed") }
                    }
                    return out
                }.value
            }
            if let saved { model.showSaved(saved) }
        }
    }
}

struct ProtectTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var single = SinglePdf()
    @State private var password = ""
    @State private var again = ""

    var body: some View {
        ToolPage(tool: "protect", saveTitle: model.t(locked ? "protect.saveUnlocked" : "protect.save"), canSave: canSave, save: save) {
            SinglePdfGate(tool: "protect", single: single) { entry in
                PageStrip(entry: entry)
            }
        } side: {
            if locked {
                OptionGroup(title: model.t("protect.remove")) {
                    Label(model.t("common.locked", ["name": single.entry?.name ?? ""]), systemImage: "lock.open")
                        .font(.callout)
                }
            } else {
                OptionGroup(title: model.t("protect.add")) {
                    SecureField(model.t("protect.new"), text: $password).textFieldStyle(.roundedBorder)
                    SecureField(model.t("protect.confirm"), text: $again).textFieldStyle(.roundedBorder)
                    if !again.isEmpty && again != password {
                        Text(model.t("protect.mismatch")).font(.caption).foregroundStyle(.red)
                    }
                }
                Label(model.t("protect.warning"), systemImage: "exclamationmark.triangle")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
    }

    /// A file opened with a password gets unlocked; any other gets locked.
    private var locked: Bool { single.entry?.password != nil }
    private var canSave: Bool {
        guard single.entry != nil else { return false }
        return locked || (!password.isEmpty && password == again)
    }

    private func save() {
        guard let e = single.entry else { return }
        let suffix = locked ? model.files.unlockedSuffix : (model.files.tool("protect")?.suffix ?? "-locked")
        guard let out = model.saveLocation(suggest: Naming.stem(of: e.name) + suffix + ".pdf", next: e.url) else { return }
        var request: [String: Any] = ["path": e.url.path, "output": out.path]
        if locked {
            request["op"] = "unprotect"
            request["password"] = e.password ?? ""
        } else {
            request["op"] = "protect"
            request["userPassword"] = password
        }
        Task {
            if await model.work({ try await Engine.runAsync(request) }) != nil {
                password = ""
                again = ""
                model.showSaved([out])
            }
        }
    }
}

struct BatchTool: View {
    @EnvironmentObject var model: AppModel
    @State private var folder: URL?
    @State private var subfolders = false
    @State private var action = "compress"
    @State private var preset = "medium"
    @State private var password = ""
    @State private var found: [URL] = []
    @State private var results: [(String, String, Bool)] = []

    var body: some View {
        ToolPage(tool: "batch", saveTitle: model.t("batch.run"), canSave: canRun, save: run) {
            VStack(alignment: .leading, spacing: 12) {
                HStack {
                    Image(systemName: "folder").foregroundStyle(Brand.pink)
                    Text(folder?.path ?? model.t("batch.choose")).lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Button(model.t("batch.choose")) {
                        if let f = model.chooseFolder() { folder = f; scan() }
                    }
                    .buttonStyle(SoftButtonStyle(height: 30))
                }
                Toggle(model.t("batch.subfolders"), isOn: $subfolders).onChange(of: subfolders) { _, _ in scan() }
                if folder != nil { Text(model.t("batch.found", ["count": "\(found.count)"])).font(.headline) }
                List {
                    ForEach(Array(results.enumerated()), id: \.offset) { _, r in
                        HStack {
                            Text(r.0).lineLimit(1).truncationMode(.middle)
                            Spacer()
                            Text(r.1).foregroundStyle(r.2 ? Color.green : Color.red).font(.caption)
                        }
                    }
                }
                .scrollContentBackground(.hidden)
            }
        } side: {
            OptionGroup(title: model.t("batch.action")) {
                Picker("", selection: $action) {
                    Text(model.t("tool.compress.title")).tag("compress")
                    Text(model.t("protect.add")).tag("protect")
                    Text(model.t("tool.pdfToImages.title")).tag("toImages")
                }
                .labelsHidden()
                .pickerStyle(.radioGroup)
            }
            if action == "compress" {
                Picker("", selection: $preset) {
                    ForEach(["high", "medium", "small"], id: \.self) { Text(model.t("compress.\($0)")).tag($0) }
                }
                .labelsHidden()
                .pickerStyle(.segmented)
            }
            if action == "protect" {
                SecureField(model.t("protect.new"), text: $password).textFieldStyle(.roundedBorder)
                Text(model.t("protect.warning")).font(.caption).foregroundStyle(.secondary)
            }
            Text(model.t("batch.output", ["folder": model.t("batch.outputFolder")])).font(.caption).foregroundStyle(.secondary)
        }
    }

    private var canRun: Bool { !found.isEmpty && (action != "protect" || !password.isEmpty) }

    private func scan() {
        guard let folder else { return }
        let fm = FileManager.default
        let skip = model.t("batch.outputFolder")
        var list: [URL] = []
        if subfolders, let e = fm.enumerator(at: folder, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles]) {
            for case let url as URL in e where url.pathExtension.lowercased() == "pdf" && !url.path.contains("/\(skip)/") { list.append(url) }
        } else {
            list = ((try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles])) ?? [])
                .filter { $0.pathExtension.lowercased() == "pdf" }
        }
        found = list.sorted { $0.path < $1.path }
        results = []
    }

    private func run() {
        guard let folder else { return }
        let outDir = folder.appendingPathComponent(model.t("batch.outputFolder"), isDirectory: true)
        try? FileManager.default.createDirectory(at: outDir, withIntermediateDirectories: true)
        let files = found, action = action, preset = preset, password = password
        results = []
        Task {
            var ok = 0, failed = 0
            await model.work {
                for url in files {
                    let name = url.lastPathComponent
                    do {
                        let info = try PdfInfo.read(url)
                        if info.needsPassword { results.append((name, model.t("batch.skippedLocked"), false)); failed += 1; continue }
                        let existing = Set((try? FileManager.default.contentsOfDirectory(atPath: outDir.path)) ?? [])
                        switch action {
                        case "toImages":
                            guard let doc = Rendering.document(url, password: nil) else { throw EngineError("damaged") }
                            var names = existing
                            for i in 0..<doc.pageCount {
                                guard let page = doc.page(at: i), let img = Rendering.image(page, scale: 150 / 72),
                                      let n = Naming.outputName(original: name, suffix: " page \(i + 1)", extension: "png", existing: names, policy: .number) else { continue }
                                names.insert(n)
                                Rendering.write(img, to: outDir.appendingPathComponent(n), jpeg: false, dpi: 150)
                            }
                            results.append((name, model.t("common.pages", ["count": "\(doc.pageCount)"]), true))
                        default:
                            let suffix = model.files.tool(action == "compress" ? "compress" : "protect")?.suffix ?? ""
                            guard let n = Naming.outputName(original: name, suffix: suffix, extension: "pdf", existing: existing, policy: .number) else { continue }
                            let out = outDir.appendingPathComponent(n)
                            var request: [String: Any] = ["op": action, "path": url.path, "output": out.path]
                            if action == "compress" { request["preset"] = preset } else { request["userPassword"] = password }
                            let a = try await Engine.runAsync(request)
                            let line = action == "compress"
                                ? model.t("compress.result", ["before": Formatting.bytes(a.int64("inputBytes")), "after": Formatting.bytes(a.int64("bytes"))])
                                : model.t("common.done")
                            results.append((name, line, true))
                        }
                        ok += 1
                    } catch {
                        results.append((name, model.strings.error(error), false))
                        failed += 1
                    }
                }
            }
            model.show(Banner(text: model.t("batch.done", ["ok": "\(ok)", "failed": "\(failed)"]), reveal: [outDir], isError: failed > 0 && ok == 0))
        }
    }
}
