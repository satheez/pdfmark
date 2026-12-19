import CPdfmark
import Foundation

/// A job the engine couldn't do. `code` picks the sentence in shared/strings (error.<code>).
public struct EngineError: Error, Equatable, Sendable {
    public let code: String
    public let detail: String
    public init(_ code: String, _ detail: String = "") {
        self.code = code
        self.detail = detail
    }
}

/// The engine's answer to one request, as JSON values.
public struct Answer: @unchecked Sendable {
    public let json: [String: Any]

    public subscript(key: String) -> Any? { json[key] }
    public func int(_ key: String) -> Int { (json[key] as? NSNumber)?.intValue ?? 0 }
    public func int64(_ key: String) -> Int64 { (json[key] as? NSNumber)?.int64Value ?? 0 }
    public func bool(_ key: String) -> Bool { (json[key] as? Bool) ?? ((json[key] as? NSNumber)?.boolValue ?? false) }
    public func string(_ key: String) -> String { json[key] as? String ?? "" }
    public func list(_ key: String) -> [[String: Any]] { json[key] as? [[String: Any]] ?? [] }
}

/// Calls into the Rust engine through its C interface (core/include/pdfmark.h). Thread-safe, so
/// jobs can run off the main thread.
public enum Engine {
    private static func take(_ p: UnsafeMutablePointer<CChar>?) -> Data {
        guard let p else { return Data(#"{"ok":false,"error":"internal","detail":"no answer"}"#.utf8) }
        defer { pdfmark_free(p) }
        return Data(String(cString: p).utf8)
    }

    public static var version: String {
        let data = take(pdfmark_version())
        let o = (try? JSONSerialization.jsonObject(with: data) as? [String: Any]) ?? [:]
        return o["version"] as? String ?? "?"
    }

    /// Runs one request ({"op": …}). Throws EngineError when the answer has "ok": false.
    @discardableResult
    public static func run(_ request: [String: Any]) throws -> Answer {
        guard JSONSerialization.isValidJSONObject(request),
              let body = try? JSONSerialization.data(withJSONObject: request),
              let text = String(data: body, encoding: .utf8) else {
            throw EngineError("badRequest", "not JSON")
        }
        let data = text.withCString { take(pdfmark_run($0)) }
        guard let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw EngineError("internal", String(decoding: data, as: UTF8.self))
        }
        if json["ok"] as? Bool != true {
            throw EngineError(json["error"] as? String ?? "internal", json["detail"] as? String ?? "")
        }
        return Answer(json: json)
    }

    /// Runs a request on a background thread.
    public static func runAsync(_ request: [String: Any]) async throws -> Answer {
        let box = RequestBox(request)
        return try await Task.detached(priority: .userInitiated) { try run(box.value) }.value
    }
}

private struct RequestBox: @unchecked Sendable {
    let value: [String: Any]
    init(_ v: [String: Any]) { value = v }
}

/// What the engine says about a PDF.
public struct PdfInfo: Sendable, Equatable {
    public var needsPassword: Bool
    public var pages: Int
    /// Shown width and height in points, and rotation, per page.
    public var sizes: [CGSizeAndRotation]
    public var title: String
    public var formFields: Int
    public var bytes: Int64

    public static func read(_ url: URL, password: String? = nil) throws -> PdfInfo {
        var request: [String: Any] = ["op": "info", "path": url.path]
        if let password, !password.isEmpty { request["password"] = password }
        let a = try Engine.run(request)
        var sizes: [CGSizeAndRotation] = []
        for entry in a["pageSizes"] as? [[Double]] ?? [] where entry.count >= 3 {
            sizes.append(CGSizeAndRotation(width: entry[0], height: entry[1], rotation: Int(entry[2])))
        }
        return PdfInfo(needsPassword: a.bool("needsPassword"), pages: a.int("pages"), sizes: sizes,
                       title: a.string("title"), formFields: a.int("formFields"), bytes: a.int64("bytes"))
    }
}

public struct CGSizeAndRotation: Sendable, Equatable {
    public var width: Double
    public var height: Double
    public var rotation: Int
}

/// Checks typed page ranges ("1-3, 5, 8-") against a page count.
public enum PageRanges {
    /// The number of pages the text names and how it reads back, or nil if it doesn't make sense.
    public static func check(_ text: String, count: Int) -> (pages: Int, described: String)? {
        guard count > 0, let a = try? Engine.run(["op": "parseRanges", "text": text, "count": count]) else { return nil }
        return (a.int("pages"), a.string("described"))
    }

    /// The ranges as pairs of first and last page.
    public static func ranges(_ text: String, count: Int) -> [(Int, Int)] {
        guard count > 0, let a = try? Engine.run(["op": "parseRanges", "text": text, "count": count]),
              let list = a["ranges"] as? [[Int]] else { return [] }
        return list.compactMap { $0.count == 2 ? ($0[0], $0[1]) : nil }
    }

    /// Every page number the text names, in order.
    public static func pages(_ text: String, count: Int) -> [Int] {
        ranges(text, count: count).flatMap { Array($0.0...$0.1) }
    }
}
