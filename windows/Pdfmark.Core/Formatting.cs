namespace Pdfmark.Core;

/// <summary>Sizes and percentages, the same way on Mac and Windows (shared/tests/formatting.json).
/// Sizes use decimal units (1 KB = 1,000 bytes), like the target size setting.</summary>
public static class Formatting
{
    public static string Bytes(long b)
    {
        if (b < 1000) return b == 1 ? "1 byte" : $"{Math.Max(b, 0)} bytes";
        (long unit, string name) = b >= 1_000_000_000 ? (1_000_000_000L, "GB") : b >= 1_000_000 ? (1_000_000L, "MB") : (1000L, "KB");
        if (b < 10 * unit)
        {
            var tenths = (b * 10 + unit / 2) / unit;
            return (tenths % 10 == 0 ? $"{tenths / 10}" : $"{tenths / 10}.{tenths % 10}") + " " + name;
        }
        return Grouped((b + unit / 2) / unit) + " " + name;
    }

    /// <summary>How the size changed: "−72%", "+10%", "−0.4%" or "0%".</summary>
    public static string Percent(long original, long output)
    {
        if (original <= 0) return "0%";
        var num = (output - original) * 1000;
        var mag = Math.Abs(num);
        var tenths = (mag + original / 2) / original;
        if (tenths == 0) return "0%";
        var sign = num < 0 ? "\u2212" : "+";
        if (tenths < 100) return sign + (tenths % 10 == 0 ? $"{tenths / 10}" : $"{tenths / 10}.{tenths % 10}") + "%";
        return sign + Grouped((mag + 5 * original) / (10 * original)) + "%";
    }

    /// <summary>The share saved, without a sign, for "{percent} smaller": "72%".</summary>
    public static string Saved(long original, long output)
    {
        var p = Percent(original, output);
        return p.StartsWith('\u2212') ? p[1..] : "0%";
    }

    static string Grouped(long v)
    {
        var digits = v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var parts = new List<string>();
        while (digits.Length > 3)
        {
            parts.Insert(0, digits[^3..]);
            digits = digits[..^3];
        }
        parts.Insert(0, digits);
        return string.Join(",", parts);
    }
}

public enum ExistingPolicy { Number, Replace, Skip }

/// <summary>Output file names (shared/tests/naming.json).</summary>
public static class Naming
{
    /// <summary>The file name without folders and without its last extension. ".hidden" keeps its dot.</summary>
    public static string Stem(string name)
    {
        var last = name.Split('/', '\\').LastOrDefault(s => s.Length > 0) ?? name;
        var dot = last.LastIndexOf('.');
        return dot > 0 ? last[..dot] : last;
    }

    /// <summary>Characters Windows or macOS don't allow in a file name become "_".</summary>
    public static string Safe(string s) =>
        new(s.Select(c => ":*?\"<>|/\\".Contains(c) || c < 32 ? '_' : c).ToArray());

    public static ExistingPolicy ParsePolicy(string s) => s switch
    {
        "replace" => ExistingPolicy.Replace,
        "skip" => ExistingPolicy.Skip,
        _ => ExistingPolicy.Number,
    };

    /// <summary>The name to save as, or null to skip because a file with that name exists.</summary>
    public static string? OutputName(string original, string suffix, string extension, IEnumerable<string> existing, ExistingPolicy policy)
    {
        var taken = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        var stem = Safe(Stem(original)) + Safe(suffix);
        var first = $"{stem}.{extension}";
        if (!taken.Contains(first)) return first;
        switch (policy)
        {
            case ExistingPolicy.Replace: return first;
            case ExistingPolicy.Skip: return null;
            default:
                var n = 2;
                while (taken.Contains($"{stem} {n}.{extension}")) n++;
                return $"{stem} {n}.{extension}";
        }
    }
}
