using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>Reads a PDF: pages down the side, search, zoom, dark pages, and a menu to open it in a tool.
/// Pages are drawn by Windows' own PDF engine as they come into view.</summary>
public sealed class ViewerPage : UserControl
{
    readonly AppState app;
    readonly string path;
    string? password;
    PdfInfo? info;
    Windows.Data.Pdf.PdfDocument? doc;
    readonly StackPanel pagesPanel = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
    readonly ScrollViewer scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly ListBox thumbs = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Width = 140 };
    readonly ListBox results = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly Border resultsCard;
    readonly TextBlock resultsTitle = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 6) };
    readonly TextBox search = new() { Width = 220, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
    readonly List<Image> pageImages = [];
    readonly Dictionary<int, double> drawnAt = [];
    double zoom = 1;
    bool dark;
    int generation;

    public ViewerPage(AppState app, string path)
    {
        this.app = app;
        this.path = path;
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var tools = Ui.Soft(app.T("viewer.tools"), () => { }, "\uE90F");
        var menu = new ContextMenu();
        foreach (var t in app.Files.Tools.Where(t => t.TakesPdf))
        {
            var item = new MenuItem { Header = app.T($"tool.{t.Id}.title") };
            var id = t.Id;
            item.Click += (_, _) => app.Go(id, [path]);
            menu.Items.Add(item);
        }
        tools.Click += (_, _) => { menu.PlacementTarget = tools; menu.IsOpen = true; };
        var right = Ui.Row(
            search,
            Ui.Icon("\uE721", app.T("viewer.search"), () => _ = Search()),
            Ui.Icon("\uE71F", app.T("viewer.zoomOut"), () => Zoom(zoom / 1.25)),
            Ui.Icon("\uE8A3", app.T("viewer.zoomIn"), () => Zoom(zoom * 1.25)),
            Ui.Icon("\uE9A6", app.T("viewer.fit"), () => Zoom(1)),
            Ui.Icon("\uE708", app.T("viewer.dark"), () => { dark = !dark; Redraw(); }),
            tools);
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Search(); };
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(new TextBlock { Text = Path.GetFileName(path), FontWeight = FontWeights.SemiBold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var thumbCard = Ui.Card(thumbs, 6);
        thumbCard.Margin = new Thickness(0, 0, 10, 0);
        grid.Children.Add(thumbCard);
        scroller.Content = pagesPanel;
        var main = Ui.Card(scroller, 0);
        Grid.SetColumn(main, 1);
        grid.Children.Add(main);
        var rp = new DockPanel { Width = 260 };
        DockPanel.SetDock(resultsTitle, Dock.Top);
        rp.Children.Add(resultsTitle);
        rp.Children.Add(results);
        resultsCard = Ui.Card(rp, 8);
        resultsCard.Margin = new Thickness(10, 0, 0, 0);
        resultsCard.Visibility = Visibility.Collapsed;
        Grid.SetColumn(resultsCard, 2);
        grid.Children.Add(resultsCard);

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(grid);
        Content = dock;

        thumbs.SelectionChanged += (_, _) => { if (thumbs.SelectedIndex >= 0) GoTo(thumbs.SelectedIndex); };
        results.SelectionChanged += (_, _) => { if (results.SelectedItem is ListBoxItem { Tag: int page }) GoTo(page - 1); };
        scroller.ScrollChanged += (_, _) => DrawVisible();
        SizeChanged += (_, _) => Layout();
        Loaded += async (_, _) => await Open();
    }

    async Task Open()
    {
        try
        {
            password = app.Password(path);
            info = PdfInfo.Read(path, password);
            doc = await PdfRender.Open(path, password);
            app.AddRecent(path);
        }
        catch (OperationCanceledException)
        {
            app.Go("home");
            return;
        }
        catch (Exception e)
        {
            app.ShowError(e);
            return;
        }
        for (var i = 0; i < info.Pages; i++)
        {
            var img = new Image { Stretch = Stretch.Fill, Margin = new Thickness(0, 0, 0, 14) };
            img.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.2 };
            pageImages.Add(img);
            pagesPanel.Children.Add(img);
            var t = new ListBoxItem { Content = Ui.Text((i + 1).ToString(), 12), HorizontalContentAlignment = HorizontalAlignment.Center };
            thumbs.Items.Add(t);
        }
        Layout();
        _ = DrawThumbs();
    }

    /// <summary>Page width on screen: fits the window's width at zoom 1.</summary>
    double PageWidth(int i)
    {
        var available = Math.Max(300, scroller.ActualWidth - 60);
        var widest = info!.Sizes.Count > 0 ? info.Sizes.Max(s => s.Width) : 595;
        var fit = Math.Min(available / widest, 1.6);
        return info.Sizes[i].Width * fit * zoom;
    }

    void Layout()
    {
        if (info == null || pageImages.Count == 0) return;
        for (var i = 0; i < pageImages.Count; i++)
        {
            var w = PageWidth(i);
            pageImages[i].Width = w;
            pageImages[i].Height = w * info.Sizes[i].Height / Math.Max(info.Sizes[i].Width, 1);
            if (pageImages[i].Source == null) pageImages[i].Source = Blank();
        }
        DrawVisible();
    }

    static ImageSource Blank()
    {
        var d = new DrawingImage(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 10, 14))));
        d.Freeze();
        return d;
    }

    void Zoom(double z)
    {
        zoom = Math.Clamp(z, 0.25, 5);
        drawnAt.Clear();
        Layout();
    }

    void Redraw()
    {
        drawnAt.Clear();
        DrawVisible();
    }

    /// <summary>Draws the pages that are on screen (and the next one), sharp for the current zoom.</summary>
    async void DrawVisible()
    {
        if (doc == null || info == null) return;
        var gen = ++generation;
        var top = scroller.VerticalOffset;
        var bottom = top + scroller.ViewportHeight;
        double y = 10;
        for (var i = 0; i < pageImages.Count; i++)
        {
            var h = pageImages[i].Height + 14;
            if (y + h >= top - 200 && y <= bottom + 600)
            {
                var px = pageImages[i].Width * VisualTreeHelper.GetDpi(this).DpiScaleX;
                if (!drawnAt.TryGetValue(i, out var at) || Math.Abs(at - px) > 1)
                {
                    drawnAt[i] = px;
                    try
                    {
                        var bmp = await PdfRender.Page(doc, i, px);
                        if (gen != generation && !drawnAt.ContainsKey(i)) return;
                        pageImages[i].Source = dark ? Invert(bmp) : bmp;
                    }
                    catch (Exception) { }
                }
            }
            y += h;
        }
    }

    async Task DrawThumbs()
    {
        if (doc == null) return;
        for (var i = 0; i < Math.Min(thumbs.Items.Count, 400); i++)
        {
            try
            {
                var bmp = await PdfRender.Page(doc, i, 180);
                var panel = new StackPanel();
                panel.Children.Add(new Image { Source = bmp, Width = 90, Stretch = Stretch.Uniform });
                panel.Children.Add(new TextBlock { Text = (i + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Opacity = 0.7 });
                ((ListBoxItem)thumbs.Items[i]).Content = panel;
            }
            catch (Exception) { }
        }
    }

    void GoTo(int page)
    {
        if (page < 0 || page >= pageImages.Count) return;
        var p = pageImages[page].TransformToAncestor(pagesPanel).Transform(new Point(0, 0));
        scroller.ScrollToVerticalOffset(p.Y);
    }

    /// <summary>Dark pages: colours inverted, so white paper turns dark.</summary>
    static BitmapSource Invert(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var p = new byte[stride * h];
        bgra.CopyPixels(p, stride, 0);
        for (var i = 0; i < p.Length; i += 4)
        {
            p[i] = (byte)(255 - p[i]);
            p[i + 1] = (byte)(255 - p[i + 1]);
            p[i + 2] = (byte)(255 - p[i + 2]);
        }
        var b = BitmapSource.Create(w, h, source.DpiX, source.DpiY, PixelFormats.Bgra32, null, p, stride);
        b.Freeze();
        return b;
    }

    async Task Search()
    {
        var q = search.Text.Trim();
        results.Items.Clear();
        if (q.Length < 2) { resultsCard.Visibility = Visibility.Collapsed; return; }
        var request = new JsonObject { ["op"] = "search", ["path"] = path, ["query"] = q };
        if (password != null) request["password"] = password;
        var a = await app.Work(() => Engine.RunAsync(request));
        if (a == null) return;
        var matches = a["matches"]!.AsArray().OfType<JsonObject>().ToList();
        resultsTitle.Text = matches.Count == 0 ? app.T("viewer.noMatches") : app.T("viewer.matches", ("count", matches.Sum(m => m["count"]?.GetValue<int>() ?? 1).ToString()));
        foreach (var m in matches)
        {
            var page = m["page"]!.GetValue<int>();
            var p = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            p.Children.Add(new TextBlock { Text = app.T("common.page", ("page", page.ToString())), FontWeight = FontWeights.SemiBold, FontSize = 12 });
            p.Children.Add(new TextBlock { Text = m.Str("snippet"), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
            results.Items.Add(new ListBoxItem { Content = p, Tag = page });
        }
        resultsCard.Visibility = Visibility.Visible;
        if (matches.Count > 0) GoTo(matches[0]["page"]!.GetValue<int>() - 1);
    }
}
