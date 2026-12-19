import Foundation

/// One tool on the home screen (shared/tools.json).
public struct Tool: Codable, Identifiable, Sendable, Equatable {
    public let id: String
    public let accepts: [String]
    public let multiple: Bool
    public let suffix: String
    public let color: String

    public var takesPdf: Bool { accepts.contains("pdf") }
    public var takesImages: Bool { accepts.contains("image") }
}

private struct ToolsFile: Codable {
    let tools: [Tool]
    let imageExtensions: [String]
    let unlockedSuffix: String
    let mergedName: String
    let dpiChoices: [Int]
    let margins: [String: Double]
}

/// Everything in shared/, loaded once.
public struct SharedFiles: Sendable {
    public let directory: URL
    public let tools: [Tool]
    public let imageExtensions: [String]
    public let unlockedSuffix: String
    public let mergedName: String
    public let dpiChoices: [Int]
    public let margins: [String: Double]
    public let strings: [String: [String: String]]
    public static let languages = ["en", "ta"]

    public func tool(_ id: String) -> Tool? { tools.first { $0.id == id } }

    public func isImage(_ url: URL) -> Bool { imageExtensions.contains(url.pathExtension.lowercased()) }
    public func isPdf(_ url: URL) -> Bool { url.pathExtension.lowercased() == "pdf" }

    public static func load(from dir: URL) throws -> SharedFiles {
        let file = try JSONDecoder().decode(ToolsFile.self, from: Data(contentsOf: dir.appendingPathComponent("tools.json")))
        var strings: [String: [String: String]] = [:]
        for lang in languages {
            strings[lang] = try JSONDecoder().decode([String: String].self,
                                                     from: Data(contentsOf: dir.appendingPathComponent("strings/\(lang).json")))
        }
        return SharedFiles(directory: dir, tools: file.tools, imageExtensions: file.imageExtensions.map { $0.lowercased() },
                           unlockedSuffix: file.unlockedSuffix, mergedName: file.mergedName, dpiChoices: file.dpiChoices,
                           margins: file.margins, strings: strings)
    }

    /// The shared/ folder: inside the app bundle, or (when run from the repo) the repo's own shared/.
    public static func locate(bundle: Bundle = .main) -> URL? {
        let fm = FileManager.default
        if let res = bundle.resourceURL?.appendingPathComponent("shared"),
           fm.fileExists(atPath: res.appendingPathComponent("tools.json").path) {
            return res
        }
        var starts = [URL(fileURLWithPath: fm.currentDirectoryPath)]
        if let exe = bundle.executableURL { starts.append(exe.deletingLastPathComponent()) }
        for start in starts {
            var dir = start
            for _ in 0..<8 {
                let candidate = dir.appendingPathComponent("shared")
                if fm.fileExists(atPath: candidate.appendingPathComponent("tools.json").path) { return candidate }
                dir.deleteLastPathComponent()
            }
        }
        return nil
    }
}

/// Looks up UI text in shared/strings/<lang>.json and fills in {placeholders}.
public struct Strings: Sendable {
    public let table: [String: [String: String]]
    public var language: String

    public init(table: [String: [String: String]], language: String) {
        self.table = table
        self.language = table[language] == nil ? "en" : language
    }

    public func t(_ key: String, _ values: [String: String] = [:]) -> String {
        var s = table[language]?[key] ?? table["en"]?[key] ?? key
        for (name, value) in values { s = s.replacingOccurrences(of: "{\(name)}", with: value) }
        return s
    }

    /// The sentence for an engine error code.
    public func error(_ e: Error) -> String {
        if let e = e as? EngineError { return t("error.\(e.code)") }
        return t("error.internal")
    }
}
