using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pdfmark.Core;

/// <summary>One tool on the home screen (shared/tools.json).</summary>
public sealed record Tool(string Id, List<string> Accepts, bool Multiple, string Suffix, string Color)
{
    public bool TakesPdf => Accepts.Contains("pdf");
    public bool TakesImages => Accepts.Contains("image");
}

sealed record ToolsFile(
    [property: JsonPropertyName("tools")] List<Tool> Tools,
    [property: JsonPropertyName("imageExtensions")] List<string> ImageExtensions,
    [property: JsonPropertyName("unlockedSuffix")] string UnlockedSuffix,
    [property: JsonPropertyName("mergedName")] string MergedName,
    [property: JsonPropertyName("dpiChoices")] List<int> DpiChoices,
    [property: JsonPropertyName("margins")] Dictionary<string, double> Margins);

/// <summary>The files in shared/ that both apps read.</summary>
public sealed class SharedFiles
{
    public static readonly string[] Languages = ["en", "ta"];

    public required string Directory { get; init; }
    public required List<Tool> Tools { get; init; }
    public required List<string> ImageExtensions { get; init; }
    public required string UnlockedSuffix { get; init; }
    public required string MergedName { get; init; }
    public required List<int> DpiChoices { get; init; }
    public required Dictionary<string, double> Margins { get; init; }
    public required Dictionary<string, Dictionary<string, string>> Strings { get; init; }

    public Tool? Find(string id) => Tools.FirstOrDefault(t => t.Id == id);

    public bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant());
    public static bool IsPdf(string path) => Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public static SharedFiles Load(string dir)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var file = JsonSerializer.Deserialize<ToolsFile>(File.ReadAllText(Path.Combine(dir, "tools.json")), options)!;
        var strings = new Dictionary<string, Dictionary<string, string>>();
        foreach (var lang in Languages)
        {
            strings[lang] = JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(Path.Combine(dir, "strings", lang + ".json"))) ?? new();
        }
        return new SharedFiles
        {
            Directory = dir,
            Tools = file.Tools,
            ImageExtensions = file.ImageExtensions.Select(e => e.ToLowerInvariant()).ToList(),
            UnlockedSuffix = file.UnlockedSuffix,
            MergedName = file.MergedName,
            DpiChoices = file.DpiChoices,
            Margins = file.Margins,
            Strings = strings,
        };
    }

    /// <summary>The shared folder next to the app, or the repository's while developing.</summary>
    public static string? Locate(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "shared");
            if (File.Exists(Path.Combine(candidate, "tools.json"))) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}

/// <summary>Looks up UI text in shared/strings/&lt;lang&gt;.json and fills in {placeholders}.</summary>
public sealed class Strings(Dictionary<string, Dictionary<string, string>> table, string language)
{
    public string Language { get; } = table.ContainsKey(language) ? language : "en";

    public string T(string key, params (string Name, string Value)[] values)
    {
        string? s = null;
        if (table.TryGetValue(Language, out var lang)) lang.TryGetValue(key, out s);
        if (s == null && table.TryGetValue("en", out var en)) en.TryGetValue(key, out s);
        s ??= key;
        foreach (var (name, value) in values) s = s.Replace("{" + name + "}", value);
        return s;
    }

    /// <summary>The sentence for a failure: the engine's code, or a general one.</summary>
    public string Error(Exception e) => e is EngineException ee ? T("error." + ee.Code) : T("error.internal");
}
