using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pdfmark;

/// <summary>`Pdfmark.exe --screenshots &lt;folder&gt;`: makes the sample files, opens each screen with them,
/// saves a PNG of the window for each, then quits. The GitHub build runs this to make the README pictures.</summary>
public static class Screenshots
{
    public static async Task<int> Run(AppState app, MainWindow window, string folder)
    {
        Directory.CreateDirectory(folder);
        var log = new StringBuilder();
        void Note(string s) { log.AppendLine(s); File.WriteAllText(Path.Combine(folder, "screenshots.log"), log.ToString()); }
        var work = Path.Combine(Path.GetTempPath(), "Pdfmark samples");
        try
        {
            window.Width = 1440;
            window.Height = 900;
            window.Left = 20;
            window.Top = 20;
            app.Language = "en";
            Theme(false);

            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            string report = Path.Combine(work, "Annual report.pdf"), scan = Path.Combine(work, "Scanned letter.pdf");
            string form = Path.Combine(work, "Application form.pdf"), photo = Path.Combine(work, "Holiday photo.jpg");
            var made = Samples.Report(report) && Samples.Scan(scan, work) && Samples.Form(form) && Samples.WriteJpeg(Samples.Photo(1600, 1200), photo);
            Note($"Samples: {made}");
            app.ClearRecent();
            foreach (var f in new[] { form, scan, report }) app.AddRecent(f);

            async Task Shot(string file, bool dark, int wait = 2000)
            {
                await Settle(window, wait);
                Save(window, Path.Combine(folder, file), dark);
                Note("Saved " + file);
            }

            app.Go("home");
            await Shot("windows-home.png", false);

            app.Open([report]);
            await Shot("windows-viewer.png", false, 3000);

            app.Go("merge", [report, scan, photo]);
            await Shot("windows-merge.png", false);

            app.Go("compress", [scan, report]);
            await Shot("windows-compress.png", false);

            app.Go("organise", [report]);
            await Shot("windows-organise.png", false, 3000);

            app.Go("sign", [report]);
            await Shot("windows-sign.png", false, 3000);

            app.Go("fill", [form]);
            await Shot("windows-fill.png", false, 3000);

            app.Go("split", [report]);
            await Shot("windows-split.png", false);

            app.Language = "ta";
            app.Go("home");
            await Shot("windows-tamil.png", false);
            app.Language = "en";

            Theme(true);
            app.Open([report]);
            await Shot("windows-dark.png", true, 3000);
            Theme(false);

            app.ClearRecent();
            Note("Done");
            return 0;
        }
        catch (Exception e)
        {
            Note("Failed: " + e);
            return 1;
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    static void Theme(bool dark) => Application.Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;

    static async Task Settle(Window window, int wait)
    {
        window.UpdateLayout();
        await Task.Delay(wait);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    static void Save(Window window, string file, bool dark)
    {
        var root = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(window);
        int w = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle(new SolidColorBrush(dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3)), null, size);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, size);
        }
        var bitmap = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        png.Save(stream);
    }
}
