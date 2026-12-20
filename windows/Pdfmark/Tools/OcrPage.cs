using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Pdfmark.Core;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Pdfmark;

/// <summary>Text recognition with Windows' own engine (Windows.Media.Ocr). Each page is drawn, its words
/// are found with their boxes, and the engine puts them on the page as invisible text, so scans can be
/// searched, copied and turned into Word documents. Nothing leaves the computer.</summary>
public static class TextRecognition
{
    /// <summary>About 220 dots per inch: small print is still readable.</summary>
    const double Dpi = 220;

    /// <summary>Windows' engine for the languages in the person's settings, or null when none of them
    /// has text recognition installed.</summary>
    public static OcrEngine? Recogniser() => OcrEngine.TryCreateFromUserProfileLanguages();

    /// <summary>The words on a page, with their boxes in points as the page is shown.</summary>
    public static async Task<JsonArray> Words(OcrEngine ocr, global::Windows.Data.Pdf.PdfDocument doc, int index, (double Width, double Height) shown)
    {
        var width = Math.Min(shown.Width * Dpi / 72, OcrEngine.MaxImageDimension);
        if (shown.Height * width / shown.Width > OcrEngine.MaxImageDimension) width = OcrEngine.MaxImageDimension * shown.Width / shown.Height;
        using var page = doc.GetPage((uint)index);
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new global::Windows.Data.Pdf.PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(width)),
            BackgroundColor = global::Windows.UI.Color.FromArgb(255, 255, 255, 255),
        });
        stream.Seek(0);
        var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var result = await ocr.RecognizeAsync(bitmap);
        double kx = shown.Width / bitmap.PixelWidth, ky = shown.Height / bitmap.PixelHeight;
        var words = new JsonArray();
        foreach (var line in result.Lines)
            foreach (var w in line.Words)
                words.Add(new JsonObject
                {
                    ["text"] = w.Text, ["x"] = w.BoundingRect.X * kx, ["y"] = w.BoundingRect.Y * ky,
                    ["width"] = w.BoundingRect.Width * kx, ["height"] = w.BoundingRect.Height * ky,
                });
        return words;
    }

    /// <summary>The pages (from 1) that have no text of their own yet.</summary>
    public static List<int> PagesWithoutText(string path, string? password, List<int> pages)
    {
        var request = new JsonObject { ["op"] = "text", ["path"] = path, ["pages"] = new JsonArray(pages.Select(p => (JsonNode)p).ToArray()) };
        if (password != null) request["password"] = password;
        try
        {
            var withText = Engine.Run(request)["pages"]!.AsArray()
                .Where(p => !string.IsNullOrWhiteSpace(p!["text"]?.GetValue<string>()))
                .Select(p => p!["page"]!.GetValue<int>()).ToHashSet();
            return pages.Where(p => !withText.Contains(p)).ToList();
        }
        catch (Exception) { return pages; }
    }

    /// <summary>Recognises the pages and saves a searchable copy at `output`. Throws noTextFound when no
    /// page had any words, and noOcr when Windows has no text recognition.</summary>
    public static async Task<JsonObject> SearchableCopy(string path, string? password, List<int> pages, string output)
    {
        var ocr = Recogniser() ?? throw new EngineException("noOcr");
        var info = PdfInfo.Read(path, password);
        var doc = await PdfRender.Open(path, password);
        var list = new JsonArray();
        foreach (var n in pages)
        {
            if (n < 1 || n > info.Sizes.Count) continue;
            var size = info.Sizes[n - 1];
            list.Add(new JsonObject { ["page"] = n, ["words"] = await Words(ocr, doc, n - 1, (size.Width, size.Height)) });
        }
        var request = new JsonObject { ["op"] = "addTextLayer", ["path"] = path, ["output"] = output, ["pages"] = list };
        if (password != null) request["password"] = password;
        return await Engine.RunAsync(request);
    }
}

public sealed class OcrPage : PagesTool
{
    readonly CheckBox skip;

    public OcrPage(AppState app) : base(app, "ocr", app.T("ocr.save"))
    {
        Side.Children.Add(PagesGroup());
        skip = new CheckBox { Content = app.T("ocr.skip"), IsChecked = true, Margin = new Thickness(0, 0, 0, 12) };
        Side.Children.Add(skip);
        Side.Children.Add(Ui.Caption(app.T("ocr.note")));
        Update();
    }

    protected override async void Save()
    {
        if (Entry is not { } e) return;
        if (TextRecognition.Recogniser() == null)
        {
            App.Show(new Banner(App.T("error.noOcr"), IsError: true));
            return;
        }
        var all = AllPages ? Enumerable.Range(1, Math.Max(e.Pages, 1)).ToList() : PageRanges.Pages(PagesBox.Text, e.Pages);
        var chosen = skip.IsChecked == true ? TextRecognition.PagesWithoutText(e.Path, e.Password, all) : all;
        if (chosen.Count == 0)
        {
            App.Show(new Banner(App.T("ocr.allHaveText"), IsError: true));
            return;
        }
        var output = App.SaveAs(App.SuggestedName(e.Path, "ocr"), e.Path);
        if (output == null) return;
        var a = await App.Work(() => TextRecognition.SearchableCopy(e.Path, e.Password, chosen, output));
        if (a != null) App.ShowSaved([output], a.Bool("passwordRemoved"));
    }
}
