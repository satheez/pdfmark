using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Pdfmark.Core;

/// <summary>A job the engine couldn't do. Code picks the sentence in shared/strings (error.&lt;code&gt;).</summary>
public sealed class EngineException(string code, string detail = "") : Exception($"{code}: {detail}")
{
    public string Code { get; } = code;
    public string Detail { get; } = detail;
}

/// <summary>Calls into the Rust engine (pdfmark_core.dll, next to the app). Thread-safe, so jobs can
/// run off the UI thread.</summary>
public static class Engine
{
    const string Lib = "pdfmark_core";

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr pdfmark_version();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr pdfmark_run([MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    static extern void pdfmark_free(IntPtr s);

    static string Take(IntPtr p)
    {
        if (p == IntPtr.Zero) return """{"ok":false,"error":"internal","detail":"no answer"}""";
        try { return Marshal.PtrToStringUTF8(p) ?? "{}"; }
        finally { pdfmark_free(p); }
    }

    public static string Version
    {
        get
        {
            try { return JsonNode.Parse(Take(pdfmark_version()))?["version"]?.GetValue<string>() ?? "?"; }
            catch (Exception) { return "?"; }
        }
    }

    /// <summary>Runs one request ({"op": …}). Throws EngineException when the answer has "ok": false.</summary>
    public static JsonObject Run(JsonObject request)
    {
        var text = Take(pdfmark_run(request.ToJsonString()));
        JsonObject? answer;
        try { answer = JsonNode.Parse(text) as JsonObject; }
        catch (Exception) { throw new EngineException("internal", text); }
        if (answer == null) throw new EngineException("internal", text);
        if (answer["ok"]?.GetValue<bool>() != true)
            throw new EngineException(answer["error"]?.GetValue<string>() ?? "internal", answer["detail"]?.GetValue<string>() ?? "");
        return answer;
    }

    public static Task<JsonObject> RunAsync(JsonObject request) => Task.Run(() => Run(request));
}

/// <summary>What the engine says about a PDF.</summary>
public sealed record PdfInfo(bool NeedsPassword, int Pages, IReadOnlyList<(double Width, double Height, int Rotation)> Sizes,
    string Title, int FormFields, long Bytes)
{
    public static PdfInfo Read(string path, string? password = null)
    {
        var request = new JsonObject { ["op"] = "info", ["path"] = path };
        if (!string.IsNullOrEmpty(password)) request["password"] = password;
        var a = Engine.Run(request);
        var sizes = new List<(double, double, int)>();
        if (a["pageSizes"] is JsonArray list)
        {
            foreach (var s in list.OfType<JsonArray>())
                sizes.Add((s[0]?.GetValue<double>() ?? 0, s[1]?.GetValue<double>() ?? 0, (int)(s[2]?.GetValue<double>() ?? 0)));
        }
        return new PdfInfo(a["needsPassword"]?.GetValue<bool>() ?? false, a["pages"]?.GetValue<int>() ?? 0, sizes,
            a["title"]?.GetValue<string>() ?? "", a["formFields"]?.GetValue<int>() ?? 0, a["bytes"]?.GetValue<long>() ?? 0);
    }
}

/// <summary>Checks typed page ranges ("1-3, 5, 8-") against a page count.</summary>
public static class PageRanges
{
    static JsonObject? Parse(string text, int count)
    {
        if (count <= 0) return null;
        try { return Engine.Run(new JsonObject { ["op"] = "parseRanges", ["text"] = text, ["count"] = count }); }
        catch (EngineException) { return null; }
    }

    /// <summary>The number of pages the text names and how it reads back, or null if it doesn't make sense.</summary>
    public static (int Pages, string Described)? Check(string text, int count)
    {
        var a = Parse(text, count);
        return a == null ? null : (a["pages"]!.GetValue<int>(), a["described"]!.GetValue<string>());
    }

    public static List<(int First, int Last)> Ranges(string text, int count)
    {
        var a = Parse(text, count);
        var list = new List<(int, int)>();
        if (a?["ranges"] is JsonArray r)
            foreach (var pair in r.OfType<JsonArray>()) list.Add((pair[0]!.GetValue<int>(), pair[1]!.GetValue<int>()));
        return list;
    }

    public static List<int> Pages(string text, int count) =>
        Ranges(text, count).SelectMany(r => Enumerable.Range(r.First, r.Last - r.First + 1)).ToList();
}

public static class JsonExtensions
{
    public static long Long(this JsonObject o, string key) => o[key]?.GetValue<long>() ?? 0;
    public static bool Bool(this JsonObject o, string key) => o[key]?.GetValue<bool>() ?? false;
    public static string Str(this JsonObject o, string key) => o[key]?.GetValue<string>() ?? "";
}
