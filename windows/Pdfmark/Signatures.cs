using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pdfmark;

public sealed record Signature(string Id, byte[] Png, DateTime Added);

/// <summary>Saved signatures: PNG files in %LOCALAPPDATA%\Pdfmark\signatures, each encrypted with
/// Windows' own protection for the signed-in account (DPAPI), so other accounts can't read them.</summary>
public static class SignatureStore
{
    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pdfmark", "signatures");
    static readonly byte[] Entropy = "Pdfmark signature"u8.ToArray();

    public static List<Signature> All()
    {
        var list = new List<Signature>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var file in Directory.GetFiles(Dir, "*.sig"))
        {
            try
            {
                var png = ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy, DataProtectionScope.CurrentUser);
                list.Add(new Signature(Path.GetFileNameWithoutExtension(file), png, File.GetCreationTimeUtc(file)));
            }
            catch (Exception) { }
        }
        return list.OrderByDescending(s => s.Added).ToList();
    }

    public static void Add(byte[] png)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(Path.Combine(Dir, Guid.NewGuid().ToString("N") + ".sig"),
                ProtectedData.Protect(png, Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception) { }
    }

    public static void Delete(string id)
    {
        try { File.Delete(Path.Combine(Dir, id + ".sig")); } catch (Exception) { }
    }
}

/// <summary>Pixels near white become transparent, and empty space around the ink is cut away.</summary>
public static class InkCleaner
{
    public static BitmapSource Clean(BitmapSource source, bool removeWhite, double threshold = 0.82)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var p = new byte[stride * h];
        bgra.CopyPixels(p, stride, 0);
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var o = y * stride + x * 4;
                if (removeWhite && p[o + 3] > 0)
                {
                    var lum = (0.114 * p[o] + 0.587 * p[o + 1] + 0.299 * p[o + 2]) / 255.0;
                    if (lum >= threshold) p[o] = p[o + 1] = p[o + 2] = p[o + 3] = 0;
                }
                if (p[o + 3] > 8)
                {
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
            }
        }
        var full = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, p, stride);
        if (maxX < minX) return full;
        const int pad = 6;
        var rect = new Int32Rect(Math.Max(0, minX - pad), Math.Max(0, minY - pad), 0, 0);
        rect.Width = Math.Min(w, maxX + pad + 1) - rect.X;
        rect.Height = Math.Min(h, maxY + pad + 1) - rect.Y;
        return new CroppedBitmap(full, rect);
    }
}

/// <summary>Makes a new signature: drawn with the mouse, pen or finger, typed in a handwriting font,
/// or from a picture of a signature on paper.</summary>
public sealed class SignatureDialog : Window
{
    readonly AppState app;
    readonly InkCanvas canvas = new() { Background = Brushes.White, Width = 520, Height = 190 };
    readonly TextBox name = new() { Padding = new Thickness(4), Width = 300 };
    readonly TextBlock typed = new() { FontSize = 54, FontFamily = new FontFamily("Segoe Script"), Margin = new Thickness(12, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
    readonly Image picture = new() { Stretch = Stretch.Uniform, Margin = new Thickness(10) };
    readonly CheckBox removeWhite;
    readonly ContentControl area = new() { Width = 520, Height = 190 };
    BitmapSource? imported;
    string tab = "draw";
    public byte[]? Png { get; private set; }

    public SignatureDialog(AppState app)
    {
        this.app = app;
        Title = app.T("sign.new");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeMode = ThemeMode.System;
        canvas.DefaultDrawingAttributes = new DrawingAttributes { Color = Color.FromRgb(13, 26, 115), Width = 3, Height = 3, FitToCurve = true };
        removeWhite = new CheckBox { Content = app.T("sign.removeWhite"), IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
        removeWhite.Click += (_, _) => ShowPicture();
        name.TextChanged += (_, _) => typed.Text = name.Text;

        var p = new StackPanel { Margin = new Thickness(22) };
        p.Children.Add(Ui.Text(app.T("sign.new"), 17, FontWeights.SemiBold));
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 12) };
        foreach (var (id, key) in new[] { ("draw", "sign.draw"), ("type", "sign.type"), ("picture", "sign.import") })
        {
            var r = new RadioButton { Content = app.T(key), GroupName = "tab", IsChecked = id == "draw", Style = Ui.Style("Segment") };
            r.Checked += (_, _) => { tab = id; ShowTab(); };
            tabs.Children.Add(r);
        }
        p.Children.Add(new Border { Style = Ui.Style("SegmentBar"), Child = tabs, Margin = new Thickness(0, 12, 0, 12) });
        p.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(50, 0, 0, 0)), Background = Brushes.White, Child = area });
        var extra = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        p.Children.Add(extra);
        var buttons = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var keep = new Button { Content = app.T("sign.keep"), IsDefault = true, Padding = new Thickness(16, 6, 16, 6) };
        keep.Click += (_, _) => { Png = Make(); if (Png != null) DialogResult = true; };
        var cancel = new Button { Content = app.T("common.cancel"), IsCancel = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(keep, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(keep);
        buttons.Children.Add(cancel);
        buttons.Children.Add(new TextBlock());
        p.Children.Add(buttons);
        Content = p;
        Tag = extra;
        ShowTab();
    }

    void ShowTab()
    {
        var extra = (StackPanel)Tag;
        extra.Children.Clear();
        switch (tab)
        {
            case "type":
                area.Content = new Viewbox { Child = typed, StretchDirection = StretchDirection.DownOnly };
                extra.Children.Add(Ui.Caption(app.T("sign.typeHere")));
                extra.Children.Add(name);
                break;
            case "picture":
                area.Content = picture;
                extra.Children.Add(Ui.Soft(app.T("sign.importChoose"), () =>
                {
                    var files = app.Choose(false, true, false);
                    if (files.Count == 0) return;
                    try
                    {
                        var b = new BitmapImage();
                        b.BeginInit();
                        b.CacheOption = BitmapCacheOption.OnLoad;
                        b.UriSource = new Uri(files[0]);
                        b.EndInit();
                        imported = b;
                        ShowPicture();
                    }
                    catch (Exception) { }
                }));
                extra.Children.Add(removeWhite);
                break;
            default:
                area.Content = canvas;
                extra.Children.Add(Ui.Row(Ui.Caption(app.T("sign.drawHint")), Ui.Soft(app.T("sign.clear"), () => canvas.Strokes.Clear())));
                break;
        }
    }

    void ShowPicture()
    {
        if (imported != null) picture.Source = InkCleaner.Clean(imported, removeWhite.IsChecked == true);
    }

    byte[]? Make()
    {
        BitmapSource? image = null;
        switch (tab)
        {
            case "type":
                if (string.IsNullOrWhiteSpace(name.Text)) return null;
                var tb = new TextBlock { Text = name.Text, FontSize = 72 * 3, FontFamily = typed.FontFamily, Foreground = new SolidColorBrush(Color.FromRgb(13, 26, 115)) };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                tb.Arrange(new Rect(tb.DesiredSize));
                var rt = new RenderTargetBitmap((int)Math.Ceiling(tb.DesiredSize.Width), (int)Math.Ceiling(tb.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
                rt.Render(tb);
                image = InkCleaner.Clean(rt, false);
                break;
            case "picture":
                if (imported == null) return null;
                image = InkCleaner.Clean(imported, removeWhite.IsChecked == true);
                break;
            default:
                if (canvas.Strokes.Count == 0) return null;
                var bounds = canvas.Strokes.GetBounds();
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.PushTransform(new ScaleTransform(3, 3));
                    dc.PushTransform(new TranslateTransform(-bounds.X + 4, -bounds.Y + 4));
                    canvas.Strokes.Draw(dc);
                }
                var bmp = new RenderTargetBitmap((int)Math.Ceiling((bounds.Width + 8) * 3), (int)Math.Ceiling((bounds.Height + 8) * 3), 96, 96, PixelFormats.Pbgra32);
                bmp.Render(visual);
                image = bmp;
                break;
        }
        return image == null ? null : PdfRender.Png(image);
    }
}
