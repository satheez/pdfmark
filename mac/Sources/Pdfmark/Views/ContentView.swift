import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

/// The one window: the home screen, a tool, or the reader.
struct ContentView: View {
    @EnvironmentObject var model: AppModel
    @State private var dropping = false

    var body: some View {
        ZStack(alignment: .bottom) {
            AmbientBackground()
            Group {
                switch model.screen {
                case .home: HomeView(dropping: dropping)
                case .viewer(let url): ViewerView(url: url).id(url)
                case .tool(let id): ToolView(id: id).id(id).environment(\.toolID, id)
                }
            }
            .padding(14)
            if model.busy {
                VStack {
                    GradientProgress().frame(maxWidth: .infinity).padding(.horizontal, 14)
                    Spacer()
                }
                .allowsHitTesting(false)
            }
            if let banner = model.banner {
                BannerView(banner: banner)
                    .padding(.bottom, 26)
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .animation(.snappy(duration: 0.25), value: model.banner)
        .onDrop(of: [.fileURL], isTargeted: $dropping) { providers in
            Drops.urls(providers) { model.open($0) }
            return true
        }
        .sheet(item: $model.passwordRequest) { request in
            PasswordSheet(request: request)
        }
        .task {
            if let folder = ScreenshotTour.folder { await ScreenshotTour.run(into: folder) }
        }
        .toolbar {
            ToolbarItem(placement: .navigation) {
                if model.screen != .home {
                    Button { model.go(.home) } label: { Label(model.t("common.back"), systemImage: "square.grid.2x2") }
                        .help(model.t("common.back"))
                }
            }
            ToolbarItem(placement: .primaryAction) {
                Menu {
                    Picker(model.t("common.language"), selection: $model.language) {
                        Text("English").tag("en")
                        Text("தமிழ்").tag("ta")
                    }
                    .pickerStyle(.inline)
                } label: {
                    Label(model.t("common.language"), systemImage: "globe")
                }
                .help(model.t("common.language"))
            }
        }
        .navigationTitle(title)
    }

    private var title: String {
        switch model.screen {
        case .home: return "Pdfmark"
        case .viewer(let url): return url.lastPathComponent
        case .tool(let id): return model.t("tool.\(id).title")
        }
    }
}

/// Reads file URLs out of a drop.
enum Drops {
    static func urls(_ providers: [NSItemProvider], then: @escaping @MainActor ([URL]) -> Void) {
        let group = DispatchGroup()
        let lock = NSLock()
        var found: [(Int, URL)] = []
        for (i, provider) in providers.enumerated() where provider.hasItemConformingToTypeIdentifier(UTType.fileURL.identifier) {
            group.enter()
            _ = provider.loadObject(ofClass: URL.self) { url, _ in
                if let url {
                    lock.lock(); found.append((i, url)); lock.unlock()
                }
                group.leave()
            }
        }
        group.notify(queue: .main) {
            let urls = found.sorted { $0.0 < $1.0 }.map(\.1)
            MainActor.assumeIsolated { then(urls) }
        }
    }
}

/// What was saved (with a button to show it), or what went wrong.
struct BannerView: View {
    @EnvironmentObject var model: AppModel
    let banner: Banner

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: banner.isError ? "exclamationmark.triangle.fill" : "checkmark.circle.fill")
                .font(.title3)
                .foregroundStyle(banner.isError ? Color.orange : Color.green)
            VStack(alignment: .leading, spacing: 2) {
                Text(banner.text).font(.system(size: 13, weight: .semibold))
                if let note = banner.note { Text(note).font(.caption).foregroundStyle(.secondary) }
            }
            if !banner.reveal.isEmpty {
                if banner.reveal.count == 1, banner.reveal[0].pathExtension.lowercased() == "pdf" {
                    Button(model.t("common.open")) { model.open([banner.reveal[0]]) }
                        .buttonStyle(SoftButtonStyle(height: 30))
                }
                Button(model.t("common.reveal")) { NSWorkspace.shared.activateFileViewerSelecting(banner.reveal) }
                    .buttonStyle(SoftButtonStyle(height: 30))
            }
            Button { withAnimation { model.banner = nil } } label: { Image(systemName: "xmark") }
                .buttonStyle(IconButtonStyle())
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .background(.regularMaterial, in: Capsule())
        .overlay(Capsule().strokeBorder(Color.primary.opacity(0.08)))
        .shadow(color: .black.opacity(0.15), radius: 16, y: 6)
        .frame(maxWidth: 760)
    }
}

/// Asks for a PDF's password. The password is only kept in memory while the app runs.
struct PasswordSheet: View {
    @EnvironmentObject var model: AppModel
    let request: PasswordRequest
    @State private var password = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Label(model.t("common.locked", ["name": request.url.lastPathComponent]), systemImage: "lock.fill")
                .font(.headline)
            Text(model.t("common.lockedHint")).font(.callout).foregroundStyle(.secondary)
            SecureField(model.t("common.password"), text: $password)
                .textFieldStyle(.roundedBorder)
                .onSubmit(submit)
            if request.wrong {
                Text(model.t("error.wrongPassword")).font(.callout).foregroundStyle(.red)
            }
            HStack {
                Spacer()
                Button(model.t("common.cancel")) { request.answer(nil) }
                    .keyboardShortcut(.cancelAction)
                Button(model.t("common.unlock"), action: submit)
                    .keyboardShortcut(.defaultAction)
                    .disabled(password.isEmpty)
            }
        }
        .padding(22)
        .frame(width: 420)
    }

    private func submit() {
        guard !password.isEmpty else { return }
        request.answer(password)
    }
}

/// SF Symbols for each tool.
enum ToolIcon {
    static func symbol(_ id: String) -> String {
        switch id {
        case "merge": return "square.stack.3d.down.right"
        case "split": return "scissors"
        case "organise": return "square.grid.3x2"
        case "compress": return "arrow.down.right.and.arrow.up.left"
        case "sign": return "signature"
        case "fill": return "character.cursor.ibeam"
        case "imagesToPdf": return "photo.on.rectangle.angled"
        case "pdfToImages": return "photo.stack"
        case "protect": return "lock.doc"
        case "batch": return "folder.badge.gearshape"
        default: return "doc"
        }
    }

    static func color(_ hex: String) -> Color {
        let h = hex.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        guard h.count == 6, let v = Int(h, radix: 16) else { return Brand.pink }
        return Color(red: Double((v >> 16) & 0xFF) / 255, green: Double((v >> 8) & 0xFF) / 255, blue: Double(v & 0xFF) / 255)
    }
}

/// The tool whose page a view is on, so a page that is leaving doesn't take the files meant for the next one.
private struct ToolIDKey: EnvironmentKey {
    static let defaultValue: String? = nil
}

extension EnvironmentValues {
    var toolID: String? {
        get { self[ToolIDKey.self] }
        set { self[ToolIDKey.self] = newValue }
    }
}
