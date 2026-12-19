using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>Sample files for the self-test and the screenshots: a five-page report, a form, a photo and a
/// scanned letter. The PDFs are written by hand, so nothing outside the app is needed.</summary>
public static class Samples
{
    /// <summary>Writes a PDF from its objects (numbered from 1; the first is the catalog).</summary>
    static void WritePdf(string path, IReadOnlyList<string> objects, string? info = null)
    {
        var all = objects.ToList();
        if (info != null) all.Add(info);
        var sb = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < all.Count; i++)
        {
            offsets.Add(Encoding.Latin1.GetByteCount(sb.ToString()));
            sb.Append($"{i + 1} 0 obj\n{all[i]}\nendobj\n");
        }
        var xref = Encoding.Latin1.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {all.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        var infoRef = info != null ? $" /Info {all.Count} 0 R" : "";
        sb.Append($"trailer\n<< /Size {all.Count + 1} /Root 1 0 R{infoRef} >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(sb.ToString()));
    }

    static string Stream(string content, string dict = "") => $"<< {dict}/Length {Encoding.Latin1.GetByteCount(content)} >>\nstream\n{content}\nendstream";

    static string Escape(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    /// <summary>"Annual report 2026": five A4 pages with a heading, paragraphs and a coloured chart.</summary>
    public static bool Report(string path)
    {
        try
        {
            const int pages = 5;
            var objects = new List<string>
            {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [" + string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{5 + i * 2} 0 R")) + $"] /Count {pages} >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
            };
            string[] headings = ["Annual report 2026", "Our year in numbers", "Customers", "Looking ahead", "Thank you"];
            const string body = "Pdfmark keeps every file on your computer. This sample page shows text, a chart and a footer so each tool has something real to work on.";
            for (var i = 0; i < pages; i++)
            {
                var c = new StringBuilder();
                c.Append($"0.75 0.07 0.24 rg 0 800 595 42 re f\n");
                c.Append($"BT /F2 26 Tf 0.1 0.1 0.12 rg 60 740 Td ({Escape(headings[i])}) Tj ET\n");
                var y = 700;
                foreach (var line in Wrap(body, 80))
                {
                    c.Append($"BT /F1 12 Tf 0.25 0.25 0.3 rg 60 {y} Td ({Escape(line)}) Tj ET\n");
                    y -= 18;
                }
                for (var b = 0; b < 6; b++)
                {
                    var h = 60 + ((b * 37 + i * 23) % 140);
                    var (r, g, bl) = b % 2 == 0 ? (0.75, 0.07, 0.24) : (0.96, 0.62, 0.04);
                    c.Append($"{r} {g} {bl} rg {80 + b * 70} 380 46 {h} re f\n");
                }
                c.Append($"BT /F1 10 Tf 0.5 0.5 0.55 rg 60 40 Td (Page {i + 1} of {pages}) Tj ET\n");
                objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {6 + i * 2} 0 R >>");
                objects.Add(Stream(c.ToString()));
            }
            WritePdf(path, objects, "<< /Title (Annual report 2026) /Author (Pdfmark) >>");
            return true;
        }
        catch (Exception) { return false; }
    }

    static IEnumerable<string> Wrap(string text, int width)
    {
        var line = "";
        foreach (var word in text.Split(' '))
        {
            if (line.Length + word.Length + 1 > width) { yield return line; line = word; }
            else line = line.Length == 0 ? word : line + " " + word;
        }
        if (line.Length > 0) yield return line;
    }

    /// <summary>"Application form": a text field (fullName) and a check box (agree).</summary>
    public static bool Form(string path)
    {
        try
        {
            var labels = "BT /F1 20 Tf 60 760 Td (Application form) Tj ET\n" +
                         "BT /F1 12 Tf 60 680 Td (Full name) Tj ET\n" +
                         "0.6 g 60 640 300 26 re S\n" +
                         "BT /F1 12 Tf 90 605 Td (I agree to the terms) Tj ET\n";
            var objects = new List<string>
            {
                "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [5 0 R 6 0 R] /DA (/Helv 0 Tf 0 g) /DR << /Font << /Helv 3 0 R >> >> >> >>",
                "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents 7 0 R /Annots [5 0 R 6 0 R] >>",
                "<< /Type /Annot /Subtype /Widget /FT /Tx /T (fullName) /Rect [60 640 360 666] /P 4 0 R /F 4 /DA (/Helv 12 Tf 0 g) /MK << /BC [0.6 0.6 0.6] >> >>",
                "<< /Type /Annot /Subtype /Widget /FT /Btn /T (agree) /Rect [60 600 78 618] /P 4 0 R /F 4 /V /Off /AS /Off /MK << /BC [0.6 0.6 0.6] >> /AP << /N << /Yes 8 0 R /Off 9 0 R >> >> >>",
                Stream(labels),
                Stream("0 g 1 0 0 1 3 3 cm 0 0 m 4 -2 l 12 10 l 4 0 l f", "/Type /XObject /Subtype /Form /BBox [0 0 18 18] "),
                Stream("", "/Type /XObject /Subtype /Form /BBox [0 0 18 18] "),
            };
            WritePdf(path, objects);
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>A photo-like picture: a warm gradient, soft circles and fine grain.</summary>
    public static BitmapSource Photo(int width, int height, int seed = 7)
    {
        var pixels = new byte[width * height * 4];
        var rnd = new Random(seed);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var o = (y * width + x) * 4;
                var t = (x / (double)width + y / (double)height) / 2;
                double r = 0.95 - 0.45 * t, g = 0.55 + 0.2 * t, b = 0.3 + 0.55 * t;
                for (var i = 0; i < 6; i++)
                {
                    var radius = Math.Min(width, height) / (4.0 + i);
                    var cx = (i * 0.17 + 0.1) * width;
                    var cy = ((i * 0.29) % 1 + 0.1) * height * 0.8;
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius) { r = r * 0.6 + 0.4; g *= 0.9; }
                }
                var n = (rnd.NextDouble() - 0.5) * 0.08;
                pixels[o] = Byte(b + n);
                pixels[o + 1] = Byte(g + n);
                pixels[o + 2] = Byte(r + n);
                pixels[o + 3] = 255;
            }
        }
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bmp.Freeze();
        return bmp;
    }

    static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);

    public static bool WriteJpeg(BitmapSource image, string path, int quality = 92)
    {
        try
        {
            var e = new JpegBitmapEncoder { QualityLevel = quality };
            e.Frames.Add(BitmapFrame.Create(image));
            using var s = File.Create(path);
            e.Save(s);
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>A letter "scanned" at 300 dpi: an off-white page with grain and lines of grey "text",
    /// saved as a big JPEG and put on an A4 page, the way a scanner app makes one.</summary>
    public static bool Scan(string path, string workDir)
    {
        try
        {
            const int w = 2480, h = 3508;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF1, 0xEA)), null, new Rect(0, 0, w, h));
                var ink = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x4C));
                var rnd = new Random(3);
                for (var line = 0; line < 60; line++)
                {
                    var x = 240.0;
                    var y = 400 + line * 48;
                    while (x < w - 300)
                    {
                        var word = 40 + rnd.Next(160);
                        dc.DrawRoundedRectangle(ink, null, new Rect(x, y, word, 18), 6, 6);
                        x += word + 26;
                    }
                }
            }
            var rendered = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rendered.Render(visual);
            var pixels = new byte[w * h * 4];
            rendered.CopyPixels(pixels, w * 4, 0);
            var noise = new Random(11);
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var n = noise.Next(-14, 15);
                for (var k = 0; k < 3; k++) pixels[i + k] = (byte)Math.Clamp(pixels[i + k] + n, 0, 255);
            }
            var bmp = BitmapSource.Create(w, h, 300, 300, PixelFormats.Pbgra32, null, pixels, w * 4);
            var jpg = Path.Combine(workDir, "scan-page-" + Guid.NewGuid().ToString("N") + ".jpg");
            if (!WriteJpeg(bmp, jpg, 95)) return false;
            Engine.Run(new System.Text.Json.Nodes.JsonObject
            {
                ["op"] = "imagesToPdf",
                ["images"] = new System.Text.Json.Nodes.JsonArray(jpg),
                ["output"] = path,
                ["layout"] = new System.Text.Json.Nodes.JsonObject { ["pageSize"] = "a4", ["orientation"] = "portrait", ["margin"] = 0 },
            });
            File.Delete(jpg);
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>A pen-like signature on a transparent background, as PNG bytes.</summary>
    public static byte[] Signature()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(10, 70), false, false);
                c.BezierTo(new Point(40, 0), new Point(70, 110), new Point(100, 50), true, true);
                c.BezierTo(new Point(130, 0), new Point(150, 100), new Point(190, 40), true, true);
                c.BezierTo(new Point(220, 10), new Point(250, 90), new Point(290, 30), true, true);
            }
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A)), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        var bmp = new RenderTargetBitmap(300, 100, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        return PdfRender.Png(bmp);
    }
}
