import AppKit
import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

/// Which page the window shows.
enum Screen: Equatable {
    case home
    case tool(String)
    case viewer(URL)
}

/// A message at the bottom of the window: what was saved, or what went wrong.
struct Banner: Identifiable, Equatable {
    let id = UUID()
    var text: String
    var note: String?
    var reveal: [URL] = []
    var isError = false
}

/// The password sheet, waiting for the person's answer.
struct PasswordRequest: Identifiable {
    let id = UUID()
    let url: URL
    var wrong = false
    let answer: (String?) -> Void
}

@MainActor
final class AppModel: ObservableObject {
    static let shared = AppModel()

    let files: SharedFiles
    let workDir: URL
    @Published var strings: Strings
    @Published var screen: Screen = .home
    @Published var language: String {
        didSet {
            UserDefaults.standard.set(language, forKey: "language")
            strings.language = Self.language(language)
        }
    }
    @Published var recents: [URL] = []
    @Published var banner: Banner?
    @Published var busy = false
    @Published var passwordRequest: PasswordRequest?
    /// Files waiting for the tool that is about to open.
    /// Files handed to a tool's page, by tool, until that page takes them.
    @Published var pending: [String: [URL]] = [:]

    /// Passwords typed this session, by file path, so a file is only unlocked once.
    private var passwords: [String: String] = [:]
    private var bannerTimer: Task<Void, Never>?

    init(files: SharedFiles? = nil) {
        guard let files = files ?? SharedFiles.locate().flatMap({ try? SharedFiles.load(from: $0) }) else {
            fatalError("Pdfmark's shared files are missing from the app.")
        }
        self.files = files
        let lang = UserDefaults.standard.string(forKey: "language") ?? "system"
        language = lang
        strings = Strings(table: files.strings, language: Self.language(lang))
        workDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("Pdfmark-\(ProcessInfo.processInfo.processIdentifier)", isDirectory: true)
        try? FileManager.default.createDirectory(at: workDir, withIntermediateDirectories: true)
        recents = (UserDefaults.standard.stringArray(forKey: "recents") ?? [])
            .map { URL(fileURLWithPath: $0) }
            .filter { FileManager.default.fileExists(atPath: $0.path) }
    }

    static func language(_ choice: String) -> String {
        if SharedFiles.languages.contains(choice) { return choice }
        let preferred = Locale.preferredLanguages.first ?? "en"
        return preferred.hasPrefix("ta") ? "ta" : "en"
    }

    func t(_ key: String, _ values: [String: String] = [:]) -> String { strings.t(key, values) }

    func cleanUp() { try? FileManager.default.removeItem(at: workDir) }

    /// A new, empty working file name inside the app's temporary folder.
    func tempFile(_ ext: String) -> URL {
        workDir.appendingPathComponent(UUID().uuidString).appendingPathExtension(ext)
    }

    // MARK: - Moving around

    func go(_ screen: Screen, with urls: [URL] = []) {
        banner = nil
        if case .tool(let id) = screen, !urls.isEmpty { pending[id] = urls }
        withAnimation(.snappy(duration: 0.25)) { self.screen = screen }
    }

    /// The files waiting for a tool's page; each page takes only its own, so a page that is
    /// leaving can't take the files meant for the next one.
    func take(for tool: String) -> [URL] {
        guard let urls = pending[tool], !urls.isEmpty else { return [] }
        pending[tool] = nil
        return urls
    }

    /// Files dropped or opened anywhere: one PDF opens to read; pictures go to Pictures to PDF;
    /// several PDFs go to Merge. On a tool's page the tool takes them instead.
    func open(_ urls: [URL]) {
        let pdfs = urls.filter(files.isPdf)
        let images = urls.filter(files.isImage)
        if case .tool(let id) = screen { pending[id] = urls; return }
        if pdfs.count == 1 && images.isEmpty {
            addRecent(pdfs[0])
            go(.viewer(pdfs[0]))
        } else if pdfs.isEmpty && !images.isEmpty {
            go(.tool("imagesToPdf"), with: images)
        } else if !pdfs.isEmpty {
            go(.tool("merge"), with: pdfs + images)
        }
    }

    func addRecent(_ url: URL) {
        var list = recents.filter { $0.standardizedFileURL != url.standardizedFileURL }
        list.insert(url, at: 0)
        recents = Array(list.prefix(8))
        UserDefaults.standard.set(recents.map(\.path), forKey: "recents")
    }

    func clearRecents() {
        recents = []
        UserDefaults.standard.removeObject(forKey: "recents")
    }

    // MARK: - Panels

    func choose(pdf: Bool, images: Bool, multiple: Bool) -> [URL] {
        let panel = NSOpenPanel()
        var types: [UTType] = []
        if pdf { types.append(.pdf) }
        if images { types += files.imageExtensions.compactMap { UTType(filenameExtension: $0) } }
        panel.allowedContentTypes = types
        panel.allowsMultipleSelection = multiple
        panel.canChooseDirectories = false
        return panel.runModal() == .OK ? panel.urls : []
    }

    func chooseFolder(startingAt dir: URL? = nil) -> URL? {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.directoryURL = dir
        return panel.runModal() == .OK ? panel.url : nil
    }

    /// Asks where to save, suggesting a name that doesn't overwrite anything.
    func saveLocation(suggest name: String, next original: URL?, type: UTType = .pdf) -> URL? {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [type]
        panel.canCreateDirectories = true
        let dir = original?.deletingLastPathComponent()
        panel.directoryURL = dir
        let existing = Set((try? FileManager.default.contentsOfDirectory(atPath: dir?.path ?? "")) ?? [])
        panel.nameFieldStringValue = Naming.outputName(original: name, suffix: "", extension: type.preferredFilenameExtension ?? "pdf",
                                                       existing: existing, policy: .number) ?? name
        return panel.runModal() == .OK ? panel.url : nil
    }

    /// The suggested output name for a tool's result: "Report-signed.pdf".
    func suggestedName(for original: URL, tool: String) -> String {
        let suffix = files.tool(tool)?.suffix ?? ""
        return Naming.stem(of: original.lastPathComponent) + suffix + ".pdf"
    }

    // MARK: - Passwords

    /// The password that opens the file: nil for files without one, or after the person typed it.
    /// Throws when they cancel.
    func password(for url: URL) async throws -> String? {
        let info = try PdfInfo.read(url, password: passwords[url.path])
        if !info.needsPassword { return passwords[url.path] }
        var wrong = false
        while true {
            let typed: String? = await withCheckedContinuation { done in
                passwordRequest = PasswordRequest(url: url, wrong: wrong) { done.resume(returning: $0) }
            }
            passwordRequest = nil
            guard let typed else { throw CancellationError() }
            if let i = try? PdfInfo.read(url, password: typed), !i.needsPassword {
                passwords[url.path] = typed
                return typed
            }
            wrong = true
        }
    }

    func knownPassword(_ url: URL) -> String? { passwords[url.path] }

    // MARK: - Messages

    func show(_ banner: Banner) {
        withAnimation(.snappy(duration: 0.25)) { self.banner = banner }
        bannerTimer?.cancel()
        bannerTimer = Task { [weak self] in
            try? await Task.sleep(for: .seconds(banner.isError ? 10 : 14))
            guard !Task.isCancelled else { return }
            await MainActor.run { withAnimation { if self?.banner?.id == banner.id { self?.banner = nil } } }
        }
    }

    func showError(_ e: Error) {
        if e is CancellationError { return }
        show(Banner(text: strings.error(e), isError: true))
    }

    func showSaved(_ urls: [URL], passwordRemoved: Bool = false) {
        guard !urls.isEmpty else { return }
        let text = urls.count == 1 ? t("common.saved", ["name": urls[0].lastPathComponent]) : t("common.savedMany", ["count": "\(urls.count)"])
        for url in urls where url.pathExtension.lowercased() == "pdf" { addRecent(url) }
        show(Banner(text: text, note: passwordRemoved ? t("common.passwordRemovedNote") : nil, reveal: urls))
    }

    /// Runs a job with the busy bar showing; errors become a banner.
    @discardableResult
    func work<T>(_ job: () async throws -> T) async -> T? {
        busy = true
        defer { busy = false }
        do {
            return try await job()
        } catch {
            showError(error)
            return nil
        }
    }

    // MARK: - Default PDF app

    func makeDefault() {
        Task {
            do {
                try await NSWorkspace.shared.setDefaultApplication(at: Bundle.main.bundleURL, toOpen: .pdf)
                show(Banner(text: t("home.defaultSet")))
            } catch {
                show(Banner(text: t("home.defaultFailed"), isError: true))
            }
        }
    }
}
