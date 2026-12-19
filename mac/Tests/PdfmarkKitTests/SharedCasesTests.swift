import CoreGraphics
import XCTest
@testable import PdfmarkKit

/// Runs the cases in shared/tests. The Windows tests run the same files, so both apps behave alike.
final class SharedCasesTests: XCTestCase {
    static let repo = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    static let shared = repo.appendingPathComponent("shared")

    func cases(_ name: String) throws -> [String: Any] {
        let data = try Data(contentsOf: Self.shared.appendingPathComponent("tests/\(name)"))
        return try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
    }

    func testNaming() throws {
        for case let c as [String: Any] in try XCTUnwrap(cases("naming.json")["cases"] as? [Any]) {
            let got = Naming.outputName(original: c["name"] as! String,
                                        suffix: c["suffix"] as! String,
                                        extension: c["extension"] as! String,
                                        existing: Set(c["existing"] as! [String]),
                                        policy: ExistingPolicy(rawValue: c["policy"] as! String)!)
            XCTAssertEqual(got, c["expected"] as? String, "\(c)")
        }
    }

    func testFormatting() throws {
        let file = try cases("formatting.json")
        for case let c as [String: Any] in try XCTUnwrap(file["bytes"] as? [Any]) {
            let b = (c["bytes"] as! NSNumber).int64Value
            XCTAssertEqual(Formatting.bytes(b), c["expected"] as? String, "\(b)")
        }
        for case let c as [String: Any] in try XCTUnwrap(file["percent"] as? [Any]) {
            let o = (c["original"] as! NSNumber).int64Value, n = (c["output"] as! NSNumber).int64Value
            XCTAssertEqual(Formatting.percent(original: o, output: n), c["expected"] as? String, "\(o) → \(n)")
        }
    }

    func testStringsAndTools() throws {
        let files = try SharedFiles.load(from: Self.shared)
        let en = try XCTUnwrap(files.strings["en"])
        for lang in SharedFiles.languages {
            XCTAssertEqual(Set(try XCTUnwrap(files.strings[lang]).keys), Set(en.keys), lang)
        }
        XCTAssertEqual(files.tools.first?.id, "merge")
        for tool in files.tools {
            XCTAssertNotNil(en["tool.\(tool.id).title"], tool.id)
        }
        let ta = Strings(table: files.strings, language: "ta")
        XCTAssertNotEqual(ta.t("tool.merge.title"), "tool.merge.title")
        XCTAssertEqual(Strings(table: files.strings, language: "en").t("common.pages", ["count": "3"]), "3 pages")
        XCTAssertEqual(ta.error(EngineError("wrongPassword")), files.strings["ta"]?["error.wrongPassword"])
        XCTAssertTrue(files.isImage(URL(fileURLWithPath: "/a/b.HEIC")))
        XCTAssertTrue(files.isPdf(URL(fileURLWithPath: "/a/b.PDF")))
    }
}

/// The engine through the same calls the app makes.
final class EngineTests: XCTestCase {
    var dir: URL!

    override func setUpWithError() throws {
        dir = FileManager.default.temporaryDirectory.appendingPathComponent("pdfmark-tests-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    }

    override func tearDownWithError() throws {
        try? FileManager.default.removeItem(at: dir)
    }

    /// A PDF with `pages` A4 pages, each with a coloured box, made by Core Graphics.
    func makePdf(_ name: String, pages: Int) throws -> URL {
        let url = dir.appendingPathComponent(name)
        var box = CGRect(x: 0, y: 0, width: 595, height: 842)
        let ctx = try XCTUnwrap(CGContext(url as CFURL, mediaBox: &box, nil))
        for i in 0..<pages {
            ctx.beginPDFPage(nil)
            ctx.setFillColor(CGColor(red: Double(i) / Double(max(pages, 1)), green: 0.4, blue: 0.7, alpha: 1))
            ctx.fill(CGRect(x: 72, y: 72, width: 200, height: 300))
            ctx.endPDFPage()
        }
        ctx.closePDF()
        return url
    }

    func testInfoMergeSplitAndRanges() throws {
        let a = try makePdf("a.pdf", pages: 3)
        let b = try makePdf("b.pdf", pages: 2)
        let info = try PdfInfo.read(a)
        XCTAssertEqual(info.pages, 3)
        XCTAssertEqual(info.sizes.first?.width ?? 0, 595, accuracy: 0.5)

        let merged = dir.appendingPathComponent("merged.pdf")
        let m = try Engine.run(["op": "merge", "output": merged.path, "inputs": [["path": a.path], ["path": b.path, "pages": "2"]]])
        XCTAssertEqual(m.int("pages"), 4)

        let s = try Engine.run(["op": "split", "path": merged.path, "mode": "each", "outputDir": dir.path, "baseName": "Part"])
        XCTAssertEqual(s.list("outputs").count, 4)

        XCTAssertEqual(PageRanges.check("1-3, 8-", count: 10)?.pages, 6)
        XCTAssertNil(PageRanges.check("0", count: 10))
        XCTAssertEqual(PageRanges.pages("2-3", count: 5), [2, 3])
    }

    func testPasswordsAndErrors() throws {
        let a = try makePdf("a.pdf", pages: 1)
        let locked = dir.appendingPathComponent("locked.pdf")
        try Engine.run(["op": "protect", "path": a.path, "output": locked.path, "userPassword": "kural"])
        XCTAssertTrue(try PdfInfo.read(locked).needsPassword)
        XCTAssertThrowsError(try Engine.run(["op": "text", "path": locked.path, "password": "nope"])) { e in
            XCTAssertEqual((e as? EngineError)?.code, "wrongPassword")
        }
        XCTAssertEqual(try PdfInfo.read(locked, password: "kural").pages, 1)
        XCTAssertThrowsError(try Engine.run(["op": "merge", "output": a.path, "inputs": [["path": a.path]]])) { e in
            XCTAssertEqual((e as? EngineError)?.code, "sameAsOriginal")
        }
    }
}
