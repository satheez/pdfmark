using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pdfmark.Core;
using Xunit;

namespace Pdfmark.Tests;

/// <summary>Runs the cases in shared/tests. The Mac tests run the same files, so both apps behave alike.</summary>
public class SharedCasesTests
{
    public static string SharedDir([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "shared"));

    readonly SharedFiles files = SharedFiles.Load(SharedDir());

    static JsonElement Cases(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(SharedDir(), "tests", name))).RootElement;

    [Fact]
    public void Naming_()
    {
        foreach (var c in Cases("naming.json").GetProperty("cases").EnumerateArray())
        {
            var got = Naming.OutputName(c.GetProperty("name").GetString()!, c.GetProperty("suffix").GetString()!,
                c.GetProperty("extension").GetString()!,
                c.GetProperty("existing").EnumerateArray().Select(e => e.GetString()!),
                Naming.ParsePolicy(c.GetProperty("policy").GetString()!));
            var expected = c.GetProperty("expected");
            Assert.Equal(expected.ValueKind == JsonValueKind.Null ? null : expected.GetString(), got);
        }
    }

    [Fact]
    public void Formatting_()
    {
        var file = Cases("formatting.json");
        foreach (var c in file.GetProperty("bytes").EnumerateArray())
            Assert.Equal(c.GetProperty("expected").GetString(), Formatting.Bytes(c.GetProperty("bytes").GetInt64()));
        foreach (var c in file.GetProperty("percent").EnumerateArray())
            Assert.Equal(c.GetProperty("expected").GetString(),
                Formatting.Percent(c.GetProperty("original").GetInt64(), c.GetProperty("output").GetInt64()));
    }

    [Fact]
    public void StringsAndTools()
    {
        var en = files.Strings["en"].Keys.ToHashSet();
        foreach (var lang in SharedFiles.Languages) Assert.True(en.SetEquals(files.Strings[lang].Keys), lang);
        Assert.Equal("merge", files.Tools[0].Id);
        foreach (var t in files.Tools) Assert.Contains($"tool.{t.Id}.title", en);
        var ta = new Strings(files.Strings, "ta");
        Assert.NotEqual("tool.merge.title", ta.T("tool.merge.title"));
        Assert.Equal("3 pages", new Strings(files.Strings, "en").T("common.pages", ("count", "3")));
        Assert.Equal(files.Strings["ta"]["error.wrongPassword"], ta.Error(new EngineException("wrongPassword")));
        Assert.True(files.IsImage(@"C:\a\b.HEIC"));
        Assert.True(SharedFiles.IsPdf(@"C:\a\b.PDF"));
    }
}

/// <summary>The engine through the same calls the app makes.</summary>
public sealed class EngineTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "pdfmark-tests-" + Guid.NewGuid().ToString("N"));

    public EngineTests() => Directory.CreateDirectory(dir);
    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    /// <summary>A small, valid PDF with one line of text on each page, written by hand.</summary>
    string MakePdf(string name, int pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{4 + i * 2} 0 R")) + $"] /Count {pages} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        for (var i = 0; i < pages; i++)
        {
            var text = $"BT /F1 24 Tf 72 700 Td (Page {i + 1}) Tj ET";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + i * 2} 0 R >>");
            objects.Add($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
        }
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
        return path;
    }

    [Fact]
    public void InfoMergeSplitAndRanges()
    {
        var a = MakePdf("a.pdf", 3);
        var b = MakePdf("b.pdf", 2);
        var info = PdfInfo.Read(a);
        Assert.Equal(3, info.Pages);
        Assert.Equal(595, info.Sizes[0].Width, 1);

        var merged = Path.Combine(dir, "merged.pdf");
        var m = Engine.Run(new JsonObject
        {
            ["op"] = "merge", ["output"] = merged,
            ["inputs"] = new JsonArray(new JsonObject { ["path"] = a }, new JsonObject { ["path"] = b, ["pages"] = "2" }),
        });
        Assert.Equal(4, m["pages"]!.GetValue<int>());

        var s = Engine.Run(new JsonObject { ["op"] = "split", ["path"] = merged, ["mode"] = "each", ["outputDir"] = dir, ["baseName"] = "Part" });
        Assert.Equal(4, s["outputs"]!.AsArray().Count);

        Assert.Equal(6, PageRanges.Check("1-3, 8-", 10)?.Pages);
        Assert.Null(PageRanges.Check("0", 10));
        Assert.Equal(new[] { 2, 3 }, PageRanges.Pages("2-3", 5));
    }

    [Fact]
    public void PasswordsAndErrors()
    {
        var a = MakePdf("a.pdf", 1);
        var locked = Path.Combine(dir, "locked.pdf");
        Engine.Run(new JsonObject { ["op"] = "protect", ["path"] = a, ["output"] = locked, ["userPassword"] = "kural" });
        Assert.True(PdfInfo.Read(locked).NeedsPassword);
        var wrong = Assert.Throws<EngineException>(() => Engine.Run(new JsonObject { ["op"] = "text", ["path"] = locked, ["password"] = "nope" }));
        Assert.Equal("wrongPassword", wrong.Code);
        Assert.Equal(1, PdfInfo.Read(locked, "kural").Pages);
        var same = Assert.Throws<EngineException>(() => Engine.Run(new JsonObject
        {
            ["op"] = "merge", ["output"] = a, ["inputs"] = new JsonArray(new JsonObject { ["path"] = a }),
        }));
        Assert.Equal("sameAsOriginal", same.Code);
    }
}
