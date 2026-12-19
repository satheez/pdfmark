import Foundation

/// Sizes and percentages, the same way on Mac and Windows (shared/tests/formatting.json).
/// Sizes use decimal units (1 KB = 1,000 bytes), like Finder and the target size setting.
public enum Formatting {
    public static func bytes(_ b: Int64) -> String {
        if b < 1000 { return b == 1 ? "1 byte" : "\(max(b, 0)) bytes" }
        let units: [(Int64, String)] = [(1_000_000_000, "GB"), (1_000_000, "MB"), (1000, "KB")]
        let (unit, name) = units.first { b >= $0.0 }!
        if b < 10 * unit {
            let tenths = (b * 10 + unit / 2) / unit
            return (tenths % 10 == 0 ? "\(tenths / 10)" : "\(tenths / 10).\(tenths % 10)") + " " + name
        }
        return grouped((b + unit / 2) / unit) + " " + name
    }

    /// How the size changed: "−72%", "+10%", "−0.4%" or "0%".
    public static func percent(original o: Int64, output n: Int64) -> String {
        guard o > 0 else { return "0%" }
        let num = (n - o) * 1000
        let mag = abs(num)
        let tenths = (mag + o / 2) / o
        if tenths == 0 { return "0%" }
        let sign = num < 0 ? "\u{2212}" : "+"
        if tenths < 100 {
            return sign + (tenths % 10 == 0 ? "\(tenths / 10)" : "\(tenths / 10).\(tenths % 10)") + "%"
        }
        return sign + grouped((mag + 5 * o) / (10 * o)) + "%"
    }

    /// The share saved, without a sign, for "{percent} smaller": "72%".
    public static func saved(original o: Int64, output n: Int64) -> String {
        let p = percent(original: o, output: n)
        return p.hasPrefix("\u{2212}") ? String(p.dropFirst()) : "0%"
    }

    static func grouped(_ v: Int64) -> String {
        var digits = String(v)
        var out = ""
        while digits.count > 3 {
            out = "," + digits.suffix(3) + out
            digits = String(digits.dropLast(3))
        }
        return digits + out
    }
}

public enum ExistingPolicy: String, Codable, CaseIterable, Sendable {
    case number, replace, skip
}

/// Output file names (shared/tests/naming.json).
public enum Naming {
    /// The file name without folders and without its last extension. ".hidden" keeps its dot.
    public static func stem(of name: String) -> String {
        let last = name.split(whereSeparator: { $0 == "/" || $0 == "\\" }).last.map(String.init) ?? name
        if let dot = last.lastIndex(of: "."), dot != last.startIndex { return String(last[..<dot]) }
        return last
    }

    /// Characters Windows or macOS don't allow in a file name become "_".
    public static func safe(_ s: String) -> String {
        String(s.map { c -> Character in
            if ":*?\"<>|/\\".contains(c) { return "_" }
            if let a = c.asciiValue, a < 32 { return "_" }
            return c
        })
    }

    /// The name to save as, or nil to skip because a file with that name exists.
    public static func outputName(original: String, suffix: String, extension ext: String,
                                  existing: Set<String>, policy: ExistingPolicy) -> String? {
        let taken = Set(existing.map { $0.lowercased() })
        let base = safe(stem(of: original)) + safe(suffix)
        let first = base + "." + ext
        guard taken.contains(first.lowercased()) else { return first }
        switch policy {
        case .replace: return first
        case .skip: return nil
        case .number:
            var n = 2
            while taken.contains("\(base) \(n).\(ext)".lowercased()) { n += 1 }
            return "\(base) \(n).\(ext)"
        }
    }
}
