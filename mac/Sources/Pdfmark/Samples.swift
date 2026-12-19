import AppKit
import CoreGraphics
import ImageIO
import PDFKit
import UniformTypeIdentifiers

/// Made-up files for the self-test and the README pictures: a report with text and charts, a scan
/// (one big photo on a page), a photo, and a form with fields.
enum Samples {
    static func text(_ s: String, size: CGFloat, weight: NSFont.Weight = .regular, color: NSColor = .black, at p: CGPoint, in ctx: CGContext) {
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
        (s as NSString).draw(at: p, withAttributes: [.font: NSFont.systemFont(ofSize: size, weight: weight), .foregroundColor: color])
        NSGraphicsContext.restoreGraphicsState()
    }

    /// A five-page report: a title page, then pages with headings, paragraphs and a bar chart.
    static func report(_ url: URL) -> Bool {
        var box = CGRect(x: 0, y: 0, width: 595, height: 842)
        guard let ctx = CGContext(url as CFURL, mediaBox: &box, [kCGPDFContextTitle: "Annual report 2026"] as CFDictionary) else { return false }
        let colors: [NSColor] = [.systemRed, .systemOrange, .systemTeal, .systemIndigo, .systemPink]
        for page in 1...5 {
            ctx.beginPDFPage(nil)
            ctx.setFillColor(colors[page - 1].withAlphaComponent(0.9).cgColor)
            ctx.fill(CGRect(x: 0, y: 782, width: 595, height: 60))
            text(page == 1 ? "Annual report 2026" : "Chapter \(page - 1)", size: 26, weight: .bold, color: .white, at: CGPoint(x: 40, y: 798), in: ctx)
            let lines = [
                "Every PDF tool. Free. Offline. No uploads.",
                "Merge, split, compress, sign and fill PDFs on your own computer.",
                "Nothing is uploaded: your documents stay with you.",
                "Page \(page) of 5",
            ]
            for (i, l) in lines.enumerated() { text(l, size: 14, at: CGPoint(x: 40, y: 720 - CGFloat(i) * 24), in: ctx) }
            for b in 0..<6 {
                let h = CGFloat(40 + ((b * 37 + page * 53) % 220))
                ctx.setFillColor(colors[(b + page) % colors.count].cgColor)
                ctx.fill(CGRect(x: 60 + CGFloat(b) * 80, y: 180, width: 50, height: h))
            }
            text("Results by quarter", size: 12, color: .darkGray, at: CGPoint(x: 60, y: 150), in: ctx)
            ctx.endPDFPage()
        }
        ctx.closePDF()
        return true
    }

    /// A noisy, photo-like picture.
    static func photo(width: Int, height: Int) -> CGImage? {
        let space = CGColorSpace(name: CGColorSpace.sRGB)!
        guard let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        let g = CGGradient(colorsSpace: space, colors: [CGColor(red: 0.95, green: 0.55, blue: 0.2, alpha: 1),
                                                        CGColor(red: 0.2, green: 0.3, blue: 0.7, alpha: 1)] as CFArray, locations: [0, 1])!
        ctx.drawLinearGradient(g, start: .zero, end: CGPoint(x: width, y: height), options: [])
        for i in 0..<14 {
            ctx.setFillColor(CGColor(red: Double(i % 3) / 2, green: Double(i % 5) / 4, blue: 0.6, alpha: 0.6))
            let r = Double(min(width, height)) / Double(5 + i)
            ctx.fillEllipse(in: CGRect(x: Double(i * width / 15), y: Double((i * 97) % height), width: r * 2, height: r * 2))
        }
        if let data = ctx.data {
            let p = data.bindMemory(to: UInt8.self, capacity: ctx.bytesPerRow * height)
            var seed: UInt32 = 12345
            for y in 0..<height {
                for x in 0..<width {
                    seed = seed &* 1103515245 &+ 12345
                    let n = Int((seed >> 16) % 15) - 7
                    let o = y * ctx.bytesPerRow + x * 4
                    for c in 0..<3 { p[o + c] = UInt8(max(0, min(255, Int(p[o + c]) + n))) }
                }
            }
        }
        return ctx.makeImage()
    }

    static func write(_ image: CGImage, _ type: UTType, to url: URL, quality: Double = 0.95) -> Bool {
        guard let dest = CGImageDestinationCreateWithURL(url as CFURL, type.identifier as CFString, 1, nil) else { return false }
        CGImageDestinationAddImage(dest, image, [kCGImageDestinationLossyCompressionQuality: quality] as CFDictionary)
        return CGImageDestinationFinalize(dest)
    }

    /// A one-page "scan": a big photo filling an A4 page, drawn without compression so it's large.
    static func scan(_ url: URL) -> Bool {
        guard let img = photo(width: 2480, height: 3508) else { return false }
        var box = CGRect(x: 0, y: 0, width: 595, height: 842)
        guard let ctx = CGContext(url as CFURL, mediaBox: &box, nil) else { return false }
        ctx.beginPDFPage(nil)
        ctx.draw(img, in: box)
        ctx.endPDFPage()
        ctx.closePDF()
        return true
    }

    /// A form with a name field and a checkbox, made with PDFKit like many real forms.
    static func form(_ url: URL) -> Bool {
        let tmp = url.deletingLastPathComponent().appendingPathComponent("form-blank-\(UUID().uuidString).pdf")
        var box = CGRect(x: 0, y: 0, width: 595, height: 842)
        guard let ctx = CGContext(tmp as CFURL, mediaBox: &box, nil) else { return false }
        ctx.beginPDFPage(nil)
        text("Application form", size: 24, weight: .bold, at: CGPoint(x: 60, y: 760), in: ctx)
        text("Full name", size: 13, at: CGPoint(x: 60, y: 700), in: ctx)
        text("I agree", size: 13, at: CGPoint(x: 90, y: 641), in: ctx)
        ctx.endPDFPage()
        ctx.closePDF()
        guard let doc = PDFDocument(url: tmp), let page = doc.page(at: 0) else { return false }
        let name = PDFAnnotation(bounds: CGRect(x: 150, y: 692, width: 300, height: 24), forType: .widget, withProperties: nil)
        name.widgetFieldType = .text
        name.fieldName = "fullName"
        name.font = NSFont.systemFont(ofSize: 12)
        page.addAnnotation(name)
        let agree = PDFAnnotation(bounds: CGRect(x: 60, y: 638, width: 18, height: 18), forType: .widget, withProperties: nil)
        agree.widgetFieldType = .button
        agree.widgetControlType = .checkBoxControl
        agree.fieldName = "agree"
        page.addAnnotation(agree)
        let ok = doc.write(to: url)
        try? FileManager.default.removeItem(at: tmp)
        return ok
    }
}
