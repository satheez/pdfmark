import AppKit
import ImageIO
import PDFKit
import UniformTypeIdentifiers

/// Drawing PDF pages with macOS's own PDF engine (PDFKit): thumbnails, page pictures for the
/// editors, and PDF to pictures. Also turns pictures the engine can't read (HEIC) into JPEGs.
enum Rendering {
    /// Opens a PDF for drawing, unlocking it with the password if it has one.
    static func document(_ url: URL, password: String?) -> PDFDocument? {
        guard let doc = PDFDocument(url: url) else { return nil }
        if doc.isLocked, let password { doc.unlock(withPassword: password) }
        return doc.isLocked ? nil : doc
    }

    /// The page's size as shown (after its rotation), in points.
    static func shownSize(_ page: PDFPage) -> CGSize {
        let b = page.bounds(for: .cropBox)
        return page.rotation % 180 == 0 ? b.size : CGSize(width: b.height, height: b.width)
    }

    /// The page drawn upright at `scale` pixels per point, on white.
    static func image(_ page: PDFPage, scale: CGFloat) -> CGImage? {
        let size = shownSize(page)
        let w = max(1, Int((size.width * scale).rounded())), h = max(1, Int((size.height * scale).rounded()))
        guard w * h < 200_000_000,
              let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        ctx.setFillColor(.white)
        ctx.fill(CGRect(x: 0, y: 0, width: w, height: h))
        ctx.interpolationQuality = .high
        ctx.scaleBy(x: CGFloat(w) / size.width, y: CGFloat(h) / size.height)
        // draw(with:to:) applies the page's rotation and box origin.
        page.draw(with: .cropBox, to: ctx)
        return ctx.makeImage()
    }

    static func thumbnail(_ page: PDFPage, width: CGFloat) -> NSImage {
        let size = shownSize(page)
        let scale = (width * 2) / max(size.width, 1)
        guard let cg = image(page, scale: scale) else { return NSImage(size: NSSize(width: width, height: width * 1.4)) }
        return NSImage(cgImage: cg, size: NSSize(width: width, height: width * size.height / max(size.width, 1)))
    }

    /// Writes a picture as PNG or JPEG.
    @discardableResult
    static func write(_ image: CGImage, to url: URL, jpeg: Bool, dpi: Int? = nil) -> Bool {
        let type = jpeg ? UTType.jpeg : UTType.png
        guard let dest = CGImageDestinationCreateWithURL(url as CFURL, type.identifier as CFString, 1, nil) else { return false }
        var props: [CFString: Any] = [kCGImageDestinationLossyCompressionQuality: 0.9]
        if let dpi {
            props[kCGImagePropertyDPIWidth] = dpi
            props[kCGImagePropertyDPIHeight] = dpi
        }
        CGImageDestinationAddImage(dest, image, props as CFDictionary)
        return CGImageDestinationFinalize(dest)
    }

    static func png(_ image: CGImage) -> Data? {
        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(dest, image, nil)
        return CGImageDestinationFinalize(dest) ? data as Data : nil
    }

    /// Pictures the engine reads as they are; HEIC and HEIF become JPEG copies in `workDir`
    /// (keeping the photo's orientation tag, which the engine applies).
    static func engineReadable(_ url: URL, workDir: URL) -> URL? {
        let ext = url.pathExtension.lowercased()
        if ["jpg", "jpeg", "png", "webp", "tif", "tiff", "bmp", "gif"].contains(ext) { return url }
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        let out = workDir.appendingPathComponent(UUID().uuidString + ".jpg")
        guard let dest = CGImageDestinationCreateWithURL(out as CFURL, UTType.jpeg.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImageFromSource(dest, src, 0, [kCGImageDestinationLossyCompressionQuality: 0.92] as CFDictionary)
        return CGImageDestinationFinalize(dest) ? out : nil
    }

    /// A small picture of a file for lists: the first page of a PDF, or the picture itself.
    static func preview(_ url: URL, width: CGFloat, password: String?) -> NSImage? {
        if url.pathExtension.lowercased() == "pdf" {
            guard let doc = document(url, password: password), let page = doc.page(at: 0) else { return nil }
            return thumbnail(page, width: width)
        }
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil),
              let cg = CGImageSourceCreateThumbnailAtIndex(src, 0, [
                  kCGImageSourceCreateThumbnailFromImageAlways: true,
                  kCGImageSourceCreateThumbnailWithTransform: true,
                  kCGImageSourceThumbnailMaxPixelSize: width * 2,
              ] as CFDictionary) else { return nil }
        return NSImage(cgImage: cg, size: NSSize(width: width, height: width * CGFloat(cg.height) / CGFloat(max(cg.width, 1))))
    }
}
