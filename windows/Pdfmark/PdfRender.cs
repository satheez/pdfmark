using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pdfmark.Core;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Pdfmark;

/// <summary>Draws PDF pages with Windows' own PDF engine (Windows.Data.Pdf): thumbnails, page pictures
/// for the editors and the reader, and PDF to pictures.</summary>
public static class PdfRender
{
    /// <summary>The app's own temporary folder, for unlocked copies to draw from.</summary>
    public static string? WorkDir { get; set; }

    public static async Task<PdfDocument> Open(string path, string? password)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(password)) return await PdfDocument.LoadFromFileAsync(file);
        try { return await PdfDocument.LoadFromFileAsync(file, password); }
        catch (Exception)
        {
            // Windows' reader doesn't open every kind of encryption (AES-256 among them), so the engine
            // makes an unlocked copy in the app's temporary folder, which is deleted when the app closes.
            var dir = WorkDir ?? Path.Combine(Path.GetTempPath(), "Pdfmark-render");
            Directory.CreateDirectory(dir);
            var copy = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".pdf");
            await Task.Run(() => Engine.Run(new System.Text.Json.Nodes.JsonObject
            {
                ["op"] = "unprotect", ["path"] = path, ["password"] = password, ["output"] = copy,
            }));
            return await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(copy));
        }
    }

    /// <summary>The page drawn upright, `width` pixels wide, on white.</summary>
    public static async Task<BitmapSource> Page(PdfDocument doc, int index, double width)
    {
        using var page = doc.GetPage((uint)index);
        using var stream = new InMemoryRandomAccessStream();
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(width)),
            BackgroundColor = global::Windows.UI.Color.FromArgb(255, 255, 255, 255),
        };
        await page.RenderToStreamAsync(stream, options);
        stream.Seek(0);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream.AsStream();
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    public static void Save(BitmapSource image, string path, bool jpeg, int dpi)
    {
        BitmapSource source = image;
        if (Math.Abs(image.DpiX - dpi) > 0.5)
        {
            var stride = image.PixelWidth * ((image.Format.BitsPerPixel + 7) / 8);
            var pixels = new byte[stride * image.PixelHeight];
            image.CopyPixels(pixels, stride, 0);
            source = BitmapSource.Create(image.PixelWidth, image.PixelHeight, dpi, dpi, image.Format, image.Palette, pixels, stride);
        }
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder { QualityLevel = 90 } : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var f = File.Create(path);
        encoder.Save(f);
    }

    public static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var m = new MemoryStream();
        encoder.Save(m);
        return m.ToArray();
    }

    /// <summary>Pictures the engine reads as they are; others Windows can decode (HEIC with the HEIF
    /// extension) become JPEG copies in workDir.</summary>
    public static string? EngineReadable(string path, string workDir)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (ext is "jpg" or "jpeg" or "png" or "webp" or "tif" or "tiff" or "bmp" or "gif") return path;
        try
        {
            var decoder = BitmapDecoder.Create(new Uri(Path.GetFullPath(path)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var outPath = Path.Combine(workDir, Guid.NewGuid().ToString("N") + ".jpg");
            var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
            encoder.Frames.Add(BitmapFrame.Create(decoder.Frames[0]));
            using var f = File.Create(outPath);
            encoder.Save(f);
            return outPath;
        }
        catch (Exception) { return null; }
    }

    /// <summary>A small picture of a file for lists: the first page of a PDF, or the picture itself.</summary>
    public static async Task<ImageSource?> Preview(string path, double width, string? password)
    {
        try
        {
            if (Pdfmark.Core.SharedFiles.IsPdf(path))
            {
                var doc = await Open(path, password);
                return await Page(doc, 0, width * 2);
            }
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = (int)(width * 2);
            b.UriSource = new Uri(Path.GetFullPath(path));
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception) { return null; }
    }
}
