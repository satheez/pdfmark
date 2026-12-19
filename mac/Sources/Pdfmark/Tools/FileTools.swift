import PdfmarkKit
import SwiftUI

// The tools that work on a list of files: Merge, Compress and Pictures to PDF.

struct MergeTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var list = FileList()
    @State private var layout = ImageLayout()

    var body: some View {
        ToolPage(tool: "merge", saveTitle: model.t("merge.save"), canSave: !list.entries.isEmpty, save: save) {
            FileListView(tool: "merge", list: list, pdf: true, images: true, showRanges: true, hint: model.t("merge.hint"))
        } side: {
            OptionGroup(title: model.t("merge.pages")) {
                Text(model.t("merge.total", ["count": "\(totalPages)"])).font(.title3.weight(.semibold))
                Text(model.t("split.rangesHint")).font(.caption).foregroundStyle(.secondary)
            }
            if list.entries.contains(where: \.isImage) {
                ImageLayoutOptions(layout: $layout)
            }
        }
    }

    private var totalPages: Int {
        list.entries.reduce(0) { sum, e in
            if e.isImage || e.range.trimmingCharacters(in: .whitespaces).isEmpty { return sum + e.pages }
            return sum + (PageRanges.check(e.range, count: e.pages)?.pages ?? 0)
        }
    }

    private func save() {
        let entries = list.entries
        for e in entries where !e.isImage && !e.range.trimmingCharacters(in: .whitespaces).isEmpty {
            if PageRanges.check(e.range, count: e.pages) == nil {
                model.show(Banner(text: model.t("error.badPages") + " (" + e.name + ")", isError: true))
                return
            }
        }
        guard let first = entries.first,
              let out = model.saveLocation(suggest: model.files.mergedName + ".pdf", next: first.url) else { return }
        Task {
            let result = await model.work { () async throws -> Answer in
                var inputs: [[String: Any]] = []
                for e in entries {
                    if e.isImage {
                        guard let readable = Rendering.engineReadable(e.url, workDir: model.workDir) else {
                            throw EngineError("unsupportedImage", e.name)
                        }
                        inputs.append(["path": readable.path, "kind": "image"])
                    } else {
                        var input: [String: Any] = ["path": e.url.path, "kind": "pdf"]
                        if let p = e.password { input["password"] = p }
                        if !e.range.trimmingCharacters(in: .whitespaces).isEmpty { input["pages"] = e.range }
                        inputs.append(input)
                    }
                }
                return try await Engine.runAsync(["op": "merge", "inputs": inputs, "output": out.path, "layout": layout.json])
            }
            if let result { model.showSaved([out], passwordRemoved: result.bool("passwordRemoved")) }
        }
    }
}

/// Page size, orientation and margin for pictures turned into pages.
struct ImageLayout: Equatable {
    var pageSize = "a4"
    var orientation = "auto"
    var margin = "small"

    var json: [String: Any] {
        let points: [String: Double] = ["none": 0, "small": 24, "large": 54]
        return ["pageSize": pageSize, "orientation": orientation, "margin": points[margin] ?? 24]
    }
}

struct ImageLayoutOptions: View {
    @EnvironmentObject var model: AppModel
    @Binding var layout: ImageLayout

    var body: some View {
        OptionGroup(title: model.t("images.pageSize")) {
            Picker("", selection: $layout.pageSize) {
                Text(model.t("images.a4")).tag("a4")
                Text(model.t("images.letter")).tag("letter")
                Text(model.t("images.fit")).tag("fit")
            }
            .labelsHidden()
            .pickerStyle(.radioGroup)
        }
        if layout.pageSize != "fit" {
            OptionGroup(title: model.t("images.orientation")) {
                Picker("", selection: $layout.orientation) {
                    Text(model.t("images.auto")).tag("auto")
                    Text(model.t("images.portrait")).tag("portrait")
                    Text(model.t("images.landscape")).tag("landscape")
                }
                .labelsHidden()
                .pickerStyle(.segmented)
            }
        }
        OptionGroup(title: model.t("images.margin")) {
            Picker("", selection: $layout.margin) {
                Text(model.t("images.margin.none")).tag("none")
                Text(model.t("images.margin.small")).tag("small")
                Text(model.t("images.margin.large")).tag("large")
            }
            .labelsHidden()
            .pickerStyle(.segmented)
        }
    }
}

struct ImagesTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var list = FileList()
    @State private var layout = ImageLayout()

    var body: some View {
        ToolPage(tool: "imagesToPdf", saveTitle: model.t("images.save"), canSave: !list.entries.isEmpty, save: save) {
            FileListView(tool: "imagesToPdf", list: list, pdf: false, images: true, hint: model.t("images.hint"))
        } side: {
            ImageLayoutOptions(layout: $layout)
        }
    }

    private func save() {
        let entries = list.entries
        guard let first = entries.first,
              let out = model.saveLocation(suggest: Naming.stem(of: first.name) + ".pdf", next: first.url) else { return }
        Task {
            let result = await model.work { () async throws -> Answer in
                var paths: [String] = []
                for e in entries {
                    guard let readable = Rendering.engineReadable(e.url, workDir: model.workDir) else {
                        throw EngineError("unsupportedImage", e.name)
                    }
                    paths.append(readable.path)
                }
                return try await Engine.runAsync(["op": "imagesToPdf", "images": paths, "output": out.path, "layout": layout.json])
            }
            if result != nil { model.showSaved([out]) }
        }
    }
}

struct CompressTool: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var list = FileList()
    @State private var preset = "medium"
    @State private var useTarget = false
    @State private var targetMb = 2.0

    var body: some View {
        ToolPage(tool: "compress", saveTitle: model.t("compress.save"), canSave: !list.entries.isEmpty, save: save) {
            FileListView(tool: "compress", list: list, pdf: true, images: false)
        } side: {
            OptionGroup(title: model.t("compress.level")) {
                VStack(spacing: 8) {
                    ForEach(["high", "medium", "small"], id: \.self) { p in
                        ChoiceTile(title: model.t("compress.\(p)"), note: model.t("compress.\(p)Hint"), selected: preset == p) { preset = p }
                    }
                }
            }
            OptionGroup(title: model.t("compress.target")) {
                Toggle(isOn: $useTarget) {
                    HStack(spacing: 6) {
                        TextField("", value: $targetMb, format: .number.precision(.fractionLength(0...1)))
                            .textFieldStyle(.roundedBorder)
                            .frame(width: 70)
                            .disabled(!useTarget)
                        Text(model.t("compress.targetMb"))
                    }
                }
                Text(model.t("compress.targetHint")).font(.caption).foregroundStyle(.secondary)
            }
            Text(model.t("compress.textOnly")).font(.caption).foregroundStyle(.secondary)
        }
    }

    /// Saves each file next to its original as "Name-compressed.pdf" (numbered if that exists).
    private func save() {
        let entries = list.entries
        let target: Int64? = useTarget && targetMb > 0 ? Int64(targetMb * 1_000_000) : nil
        Task {
            var saved: [URL] = []
            var unlocked = false
            await model.work {
                for e in entries {
                    let dir = e.url.deletingLastPathComponent()
                    let existing = Set((try? FileManager.default.contentsOfDirectory(atPath: dir.path)) ?? [])
                    guard let name = Naming.outputName(original: e.name, suffix: model.files.tool("compress")?.suffix ?? "-compressed",
                                                       extension: "pdf", existing: existing, policy: .number) else { continue }
                    let out = dir.appendingPathComponent(name)
                    var request: [String: Any] = ["op": "compress", "path": e.url.path, "output": out.path, "preset": preset]
                    if let p = e.password { request["password"] = p }
                    if let target { request["targetBytes"] = target }
                    do {
                        let a = try await Engine.runAsync(request)
                        let before = a.int64("inputBytes"), after = a.int64("bytes")
                        var line = model.t("compress.result", ["before": Formatting.bytes(before), "after": Formatting.bytes(after)])
                        if after < before { line += " · " + model.t("compress.saved", ["percent": Formatting.saved(original: before, output: after)]) }
                        else { line = model.t("compress.notSmaller") }
                        if let target, !a.bool("fits") {
                            line = model.t("compress.missedTarget", ["target": Formatting.bytes(target), "size": Formatting.bytes(after)])
                        }
                        e.result = line
                        e.failed = target != nil && !a.bool("fits")
                        unlocked = unlocked || a.bool("passwordRemoved")
                        saved.append(out)
                    } catch {
                        e.result = model.strings.error(error)
                        e.failed = true
                    }
                }
            }
            model.showSaved(saved, passwordRemoved: unlocked)
        }
    }
}
