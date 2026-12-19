using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Media;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>Pdfmark.exe --self-test &lt;folder&gt;: makes sample files, runs every tool the way the app does,
/// checks each result with Windows' own PDF reader and writes self-test.log into the folder.
/// Exits 0 when everything worked.</summary>
public static class SelfTest
{
    static readonly StringBuilder Log = new();
    static string folder = Path.GetTempPath();
    static bool ok = true;

    static void Note(string s)
    {
        Console.WriteLine(s);
        Log.AppendLine(s);
        try { File.WriteAllText(Path.Combine(folder, "self-test.log"), Log.ToString()); } catch (Exception) { }
    }

    static void Check(string label, bool good, string detail = "")
    {
        Note((good ? "✓ " : "✗ ") + label + (detail.Length == 0 ? "" : ": " + detail));
        if (!good) ok = false;
    }

    /// <summary>Pages as Windows reads them: -1 if it can't open the file, -2 if it needs a password.</summary>
    static async Task<int> Pages(string path, string? password = null)
    {
        try { return (int)(await PdfRender.Open(path, password)).PageCount; }
        catch (Exception e) when (password == null && e.HResult == unchecked((int)0x8007052B)) { return -2; }
        catch (Exception) { return password == null && PdfInfo.Read(path).NeedsPassword ? -2 : -1; }
    }

    static JsonObject? Run(string label, JsonObject request)
    {
        try { return Engine.Run(request); }
        catch (Exception e)
        {
            Check(label, false, e.Message);
            return null;
        }
    }

    public static async Task<int> Run(SharedFiles files, string target)
    {
        folder = target;
        Directory.CreateDirectory(folder);
        try
        {
            Note($"Engine {Engine.Version}, {files.Tools.Count} tools");
            string F(string name) => Path.Combine(folder, name);
            string report = F("report.pdf"), scan = F("scan.pdf"), form = F("form.pdf"), jpg = F("photo.jpg");
            if (!(Samples.Report(report) && Samples.Form(form) && Samples.WriteJpeg(Samples.Photo(1600, 1200), jpg) && Samples.Scan(scan, folder)))
            {
                Note("✗ couldn't make the sample files");
                return 1;
            }

            // Info and ranges.
            var info = PdfInfo.Read(report);
            Check("info", info.Pages == 5 && info.Title == "Annual report 2026", $"{info.Pages} pages, “{info.Title}”");
            Check("ranges", PageRanges.Check("1-2, 4-", 5)?.Pages == 4);

            // Merge: two PDFs (one with a page range) and a picture.
            var inputs = new JsonArray(new JsonObject { ["path"] = report, ["pages"] = "1-2" }, new JsonObject { ["path"] = scan }, new JsonObject { ["path"] = jpg });
            if (Run("merge", new JsonObject { ["op"] = "merge", ["inputs"] = inputs, ["output"] = F("merged.pdf") }) != null)
            {
                var n = await Pages(F("merged.pdf"));
                Check("merge", n == 4, $"{n} pages");
            }

            // Split.
            if (Run("split", new JsonObject { ["op"] = "split", ["path"] = report, ["mode"] = "every", ["every"] = 2, ["outputDir"] = folder, ["baseName"] = "Report" }) is { } split)
            {
                var outs = split["outputs"]!.AsArray().Select(o => o!["path"]!.GetValue<string>()).ToList();
                var counts = new List<int>();
                foreach (var o in outs) counts.Add(await Pages(o));
                Check("split", outs.Count == 3 && counts.All(c => c > 0), string.Join(", ", outs.Select(Path.GetFileName)));
            }

            // Organise: turn, reorder, blank page.
            var organise = new JsonObject
            {
                ["op"] = "organise", ["output"] = F("organised.pdf"),
                ["sources"] = new JsonArray(new JsonObject { ["path"] = report }),
                ["pages"] = new JsonArray(
                    new JsonObject { ["source"] = 0, ["page"] = 3, ["rotate"] = 90 },
                    new JsonObject { ["blank"] = true },
                    new JsonObject { ["source"] = 0, ["page"] = 1 }),
            };
            if (Run("organise", organise) != null)
            {
                var o = PdfInfo.Read(F("organised.pdf"));
                Check("organise", await Pages(F("organised.pdf")) == 3 && o.Sizes[0].Rotation == 90, $"rotation {o.Sizes[0].Rotation}");
            }

            // Compress, at a preset and to a target size.
            if (Run("compress", new JsonObject { ["op"] = "compress", ["path"] = scan, ["output"] = F("scan-compressed.pdf"), ["preset"] = "medium" }) is { } c)
            {
                long before = c.Long("inputBytes"), after = c.Long("bytes");
                Check("compress", after < before / 2 && await Pages(F("scan-compressed.pdf")) == 1, $"{Formatting.Bytes(before)} → {Formatting.Bytes(after)}");
            }
            if (Run("compress-target", new JsonObject { ["op"] = "compress", ["path"] = scan, ["output"] = F("scan-small.pdf"), ["preset"] = "high", ["targetBytes"] = 300_000 }) is { } t)
                Check("compress to 300 KB", t.Bool("fits") && t.Long("bytes") <= 300_000, Formatting.Bytes(t.Long("bytes")));

            // Sign: a signature picture and typed text, Latin and Tamil.
            var sig = F("signature.png");
            var tamil = F("tamil.png");
            File.WriteAllBytes(sig, Samples.Signature());
            File.WriteAllBytes(tamil, EditorPage.TextPicture("ஒப்புதல்", 20, Colors.Black));
            var items = new JsonArray(
                new JsonObject { ["page"] = 1, ["x"] = 300, ["y"] = 600, ["width"] = 180, ["height"] = 60, ["image"] = sig },
                new JsonObject { ["page"] = 1, ["x"] = 60, ["y"] = 560, ["width"] = 200, ["height"] = 18, ["text"] = "Signed by Satheez" },
                new JsonObject { ["page"] = 2, ["x"] = 60, ["y"] = 560, ["width"] = 120, ["height"] = 20, ["text"] = "ஒப்புதல்", ["image"] = tamil });
            if (Run("sign", new JsonObject { ["op"] = "stamp", ["path"] = report, ["output"] = F("signed.pdf"), ["items"] = items }) != null)
            {
                var text = Engine.Run(new JsonObject { ["op"] = "text", ["path"] = F("signed.pdf"), ["pages"] = new JsonArray(1) });
                Check("sign", text.ToJsonString().Contains("Signed by Satheez") && await Pages(F("signed.pdf")) == 5, "page 1 text has the typed line");
            }

            // Fill the form, then read the values back.
            if (Run("form fields", new JsonObject { ["op"] = "formFields", ["path"] = form }) is { } fields)
            {
                var names = fields["fields"]!.AsArray().Select(f => f!["name"]!.GetValue<string>()).ToList();
                Check("form fields", names.Contains("fullName") && names.Contains("agree"), string.Join(", ", names));
                var values = new JsonObject { ["fullName"] = "Satheez", ["agree"] = true };
                if (Run("fill", new JsonObject { ["op"] = "fillForm", ["path"] = form, ["output"] = F("form-filled.pdf"), ["values"] = values }) != null)
                {
                    var back = Engine.Run(new JsonObject { ["op"] = "formFields", ["path"] = F("form-filled.pdf") })["fields"]!.AsArray()
                        .FirstOrDefault(f => f!["name"]!.GetValue<string>() == "fullName");
                    var value = back?["value"]?.ToString() ?? "no field";
                    Check("fill", value == "Satheez" && await Pages(F("form-filled.pdf")) == 1, value);
                }
            }

            // Pictures to PDF and back.
            var layout = new JsonObject { ["pageSize"] = "a4", ["orientation"] = "auto", ["margin"] = 24 };
            if (Run("pictures to pdf", new JsonObject { ["op"] = "imagesToPdf", ["images"] = new JsonArray(jpg), ["output"] = F("photo.pdf"), ["layout"] = layout }) != null)
                Check("pictures to pdf", await Pages(F("photo.pdf")) == 1);
            var doc = await PdfRender.Open(report, null);
            var picture = await PdfRender.Page(doc, 0, 595 * 150 / 72.0);
            var png = F("report page 1.png");
            PdfRender.Save(picture, png, false, 150);
            Check("pdf to pictures", File.Exists(png) && picture.PixelWidth == (int)Math.Round(595 * 150 / 72.0), $"{picture.PixelWidth}×{picture.PixelHeight}");

            // Passwords.
            if (Run("protect", new JsonObject { ["op"] = "protect", ["path"] = report, ["output"] = F("locked.pdf"), ["userPassword"] = "kural 1330" }) != null)
            {
                int without = await Pages(F("locked.pdf")), with = await Pages(F("locked.pdf"), "kural 1330");
                Check("protect", without == -2 && with == 5 && PdfInfo.Read(F("locked.pdf"), "kural 1330").Pages == 5, $"without the password {without}, with it {with}");
                if (Run("unprotect", new JsonObject { ["op"] = "unprotect", ["path"] = F("locked.pdf"), ["password"] = "kural 1330", ["output"] = F("unlocked.pdf") }) != null)
                    Check("unprotect", await Pages(F("unlocked.pdf")) == 5);
            }

            // Errors come back as codes the app can show.
            try
            {
                Engine.Run(new JsonObject { ["op"] = "merge", ["inputs"] = new JsonArray(new JsonObject { ["path"] = report }), ["output"] = report });
                Check("refuses to overwrite", false);
            }
            catch (EngineException e)
            {
                Check("refuses to overwrite", e.Code == "sameAsOriginal");
            }
            var name = Naming.OutputName("Report.pdf", "-signed", "pdf", ["Report-signed.pdf"], ExistingPolicy.Number);
            Check("naming", name == "Report-signed 2.pdf", name ?? "null");
        }
        catch (Exception e)
        {
            Check("self-test", false, e.ToString());
        }
        // Let Windows' PDF objects go while the app is still running, not as it closes.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Note(ok ? "✓ self-test passed" : "✗ self-test failed");
        return ok ? 0 : 1;
    }
}
