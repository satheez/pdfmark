import AppKit
import Foundation
import Security

/// A saved signature: a transparent PNG.
struct Signature: Identifiable, Equatable {
    let id: String
    let png: Data
    let added: Date

    var image: NSImage? { NSImage(data: png) }
}

/// Saved signatures live in the login keychain, encrypted by macOS, one item each.
enum SignatureStore {
    static let service = "dev.satheez.pdfmark.signature"

    static func all() -> [Signature] {
        let query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: service,
            kSecReturnAttributes: true,
            kSecReturnData: true,
            kSecMatchLimit: kSecMatchLimitAll,
        ]
        var result: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess,
              let items = result as? [[CFString: Any]] else { return [] }
        return items.compactMap { item in
            guard let id = item[kSecAttrAccount] as? String, let data = item[kSecValueData] as? Data else { return nil }
            let added = item[kSecAttrCreationDate] as? Date ?? .distantPast
            return Signature(id: id, png: data, added: added)
        }
        .sorted { $0.added > $1.added }
    }

    @discardableResult
    static func add(_ png: Data) -> Signature? {
        let id = UUID().uuidString
        let item: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: service,
            kSecAttrAccount: id,
            kSecAttrLabel: "Pdfmark signature",
            kSecValueData: png,
        ]
        guard SecItemAdd(item as CFDictionary, nil) == errSecSuccess else { return nil }
        return Signature(id: id, png: png, added: Date())
    }

    static func delete(_ id: String) {
        let query: [CFString: Any] = [kSecClass: kSecClassGenericPassword, kSecAttrService: service, kSecAttrAccount: id]
        SecItemDelete(query as CFDictionary)
    }
}

/// Turns near-white pixels transparent, for a signature photographed or scanned on paper.
enum Ink {
    static func removeWhite(_ image: CGImage, threshold: Double = 0.82) -> CGImage? {
        let w = image.width, h = image.height
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                                  space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
              let data = ctx.data else { return nil }
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        let p = data.bindMemory(to: UInt8.self, capacity: w * h * 4)
        for i in 0..<(w * h) {
            let o = i * 4
            let a = Double(p[o + 3]) / 255
            guard a > 0 else { continue }
            let lum = (0.299 * Double(p[o]) + 0.587 * Double(p[o + 1]) + 0.114 * Double(p[o + 2])) / 255 / a
            if lum >= threshold {
                p[o] = 0; p[o + 1] = 0; p[o + 2] = 0; p[o + 3] = 0
            }
        }
        return ctx.makeImage()
    }

    /// Crops away transparent space around the ink, keeping a small margin.
    static func trim(_ image: CGImage) -> CGImage {
        let w = image.width, h = image.height
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                                  space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
              let data = ctx.data else { return image }
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        let p = data.bindMemory(to: UInt8.self, capacity: w * h * 4)
        var minX = w, minY = h, maxX = -1, maxY = -1
        for y in 0..<h {
            for x in 0..<w where p[(y * w + x) * 4 + 3] > 8 {
                minX = min(minX, x); maxX = max(maxX, x); minY = min(minY, y); maxY = max(maxY, y)
            }
        }
        guard maxX >= minX, maxY >= minY else { return image }
        let pad = 6
        // The bitmap's rows start at the top in memory, as cropping expects.
        let rect = CGRect(x: max(0, minX - pad), y: max(0, minY - pad),
                          width: min(w, maxX + pad + 1) - max(0, minX - pad), height: min(h, maxY + pad + 1) - max(0, minY - pad))
        return ctx.makeImage()?.cropping(to: rect) ?? image
    }
}
