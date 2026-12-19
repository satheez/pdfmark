import AppKit
import CoreImage
import PDFKit
import PdfmarkKit
import SwiftUI

/// Holds the PDFKit views, so the toolbar can zoom, search and turn pages.
@MainActor
final class ViewerController: ObservableObject {
    let pdfView = PDFView()
    let thumbs = PDFThumbnailView()
    @Published var results: [PDFSelection] = []
    @Published var searched = false
    @Published var dark = false {
        didSet { applyDark() }
    }

    init() {
        pdfView.autoScales = true
        pdfView.displayMode = .singlePageContinuous
        pdfView.displaysPageBreaks = true
        pdfView.backgroundColor = .clear
        thumbs.pdfView = pdfView
        thumbs.thumbnailSize = CGSize(width: 96, height: 128)
        thumbs.backgroundColor = .clear
        thumbs.allowsDragging = false
    }

    func show(_ doc: PDFDocument) {
        pdfView.document = doc
        // PDFKit can keep a scroll position from before the view was laid out: start at the top of page 1.
        for delay in [0.0, 0.3] {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in self?.top() }
        }
    }

    private func top() {
        guard let page = pdfView.document?.page(at: 0) else { return }
        let height = page.bounds(for: pdfView.displayBox).height
        pdfView.go(to: PDFDestination(page: page, at: NSPoint(x: 0, y: height)))
    }

    func search(_ text: String) {
        pdfView.highlightedSelections = nil
        guard let doc = pdfView.document, text.trimmingCharacters(in: .whitespaces).count >= 2 else {
            results = []
            searched = false
            return
        }
        results = doc.findString(text, withOptions: [.caseInsensitive, .diacriticInsensitive])
        searched = true
        pdfView.highlightedSelections = results
        if let first = results.first { go(first) }
    }

    func go(_ selection: PDFSelection) {
        pdfView.setCurrentSelection(selection, animate: true)
        pdfView.go(to: selection)
    }

    /// Dark pages: colours inverted and hues turned back, so photos keep their colours roughly.
    private func applyDark() {
        pdfView.wantsLayer = true
        pdfView.layerUsesCoreImageFilters = true
        if dark, let invert = CIFilter(name: "CIColorInvert"), let hue = CIFilter(name: "CIHueAdjust") {
            hue.setValue(Double.pi, forKey: kCIInputAngleKey)
            pdfView.contentFilters = [invert, hue]
        } else {
            pdfView.contentFilters = []
        }
    }
}

struct PDFKitView: NSViewRepresentable {
    let view: NSView
    func makeNSView(context: Context) -> NSView { view }
    func updateNSView(_ nsView: NSView, context: Context) {}
}

/// Reads a PDF: pages down the side, search, zoom, dark pages, and a menu to open it in a tool.
struct ViewerView: View {
    @EnvironmentObject var model: AppModel
    let url: URL
    @StateObject private var controller = ViewerController()
    @State private var query = ""
    @State private var showPages = true
    @State private var failed = false

    var body: some View {
        VStack(spacing: 10) {
            bar
            HStack(spacing: 10) {
                if showPages {
                    PDFKitView(view: controller.thumbs).frame(width: 130).card(padding: 6)
                }
                ZStack {
                    PDFKitView(view: controller.pdfView)
                    if failed {
                        Label(model.t("error.damaged"), systemImage: "exclamationmark.triangle").foregroundStyle(.secondary)
                    }
                }
                .card(padding: 0)
                if controller.searched {
                    results.frame(width: 260).card(padding: 8)
                }
            }
        }
        .task(id: url) { await load() }
    }

    private var bar: some View {
        HStack(spacing: 8) {
            Button { showPages.toggle() } label: { Image(systemName: "sidebar.left") }
                .buttonStyle(IconButtonStyle()).help(model.t("viewer.pages"))
            Text(url.lastPathComponent).font(.headline).lineLimit(1).truncationMode(.middle)
            Spacer()
            TextField(model.t("viewer.search"), text: $query)
                .textFieldStyle(.roundedBorder)
                .frame(width: 220)
                .onSubmit { controller.search(query) }
            Button { controller.pdfView.zoomOut(nil) } label: { Image(systemName: "minus.magnifyingglass") }
                .buttonStyle(IconButtonStyle()).help(model.t("viewer.zoomOut"))
            Button { controller.pdfView.zoomIn(nil) } label: { Image(systemName: "plus.magnifyingglass") }
                .buttonStyle(IconButtonStyle()).help(model.t("viewer.zoomIn"))
            Button { controller.pdfView.autoScales = true } label: { Image(systemName: "arrow.left.and.right") }
                .buttonStyle(IconButtonStyle()).help(model.t("viewer.fit"))
            Toggle(isOn: $controller.dark) { Image(systemName: "moon") }
                .toggleStyle(.button)
                .help(model.t("viewer.dark"))
            Button { controller.pdfView.print(with: NSPrintInfo.shared, autoRotate: true) } label: { Image(systemName: "printer") }
                .buttonStyle(IconButtonStyle()).help(model.t("viewer.print"))
            Menu {
                ForEach(model.files.tools.filter(\.takesPdf)) { tool in
                    Button { model.go(.tool(tool.id), with: [url]) } label: {
                        Label(model.t("tool.\(tool.id).title"), systemImage: ToolIcon.symbol(tool.id))
                    }
                }
            } label: {
                Label(model.t("viewer.tools"), systemImage: "wrench.and.screwdriver")
            }
            .fixedSize()
        }
    }

    private var results: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(controller.results.isEmpty ? model.t("viewer.noMatches") : model.t("viewer.matches", ["count": "\(controller.results.count)"]))
                .font(.headline)
            List {
                ForEach(Array(controller.results.enumerated()), id: \.offset) { _, sel in
                    Button { controller.go(sel) } label: {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(model.t("common.page", ["page": sel.pages.first?.label ?? "?"])).font(.caption.weight(.semibold))
                            Text(context(sel)).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                        }
                    }
                    .buttonStyle(.plain)
                }
            }
            .scrollContentBackground(.hidden)
        }
    }

    private func context(_ sel: PDFSelection) -> String {
        guard let copy = sel.copy() as? PDFSelection else { return sel.string ?? "" }
        copy.extendForLineBoundaries()
        return copy.string?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
    }

    private func load() async {
        do {
            let password = try await model.password(for: url)
            if let doc = Rendering.document(url, password: password) {
                controller.show(doc)
                model.addRecent(url)
            } else {
                failed = true
            }
        } catch is CancellationError {
            model.go(.home)
        } catch {
            failed = true
            model.showError(error)
        }
    }
}
