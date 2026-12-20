using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>Something put on a page: a signature picture, a line of text, a marking (highlight, shape,
/// black box), a pen drawing or a note. Its box is in points as the page is shown (top-left origin),
/// which is what the engine takes.</summary>
public sealed class Placed
{
    public Guid Id { get; } = Guid.NewGuid();
    public int Page;
    public Rect Rect;
    public byte[]? Png;
    public string? Text;
    /// <summary>highlight, underline, strikeout, rectangle, ellipse or redact.</summary>
    public string? Mark;
    /// <summary>Pen strokes, in points from the box's top-left corner.</summary>
    public List<List<Point>>? Strokes;
    public string? Note;
    public double LineWidth = 2;
    public Color Color = Color.FromRgb(13, 26, 115);

    /// <summary>What the engine calls it, for annotations.</summary>
    public string? AnnotationKind => Mark is { } m && m != "redact" ? m : Strokes != null ? "ink" : Note != null ? "note" : null;
}

/// <summary>The colours offered for markings.</summary>
public static class MarkColors
{
    public static readonly Color[] All =
    [
        Color.FromRgb(255, 212, 0), Color.FromRgb(34, 197, 94), Color.FromRgb(37, 99, 235),
        Color.FromRgb(220, 38, 38), Color.FromRgb(236, 72, 153), Colors.Black,
    ];

    public static Color Standard(string tool) => tool switch
    {
        "highlight" or "note" => All[0],
        "underline" => All[2],
        _ => All[3],
    };
}

/// <summary>Sign, Fill in, Annotate and Redact: the page with what's been placed on it, and the side
/// panel.</summary>
public sealed class EditorPage : SinglePdfTool
{
    readonly string mode;
    readonly bool fill;
    /// <summary>The marking tool in use: "select" to move things, or a kind to draw.</summary>
    string drawTool = "select";
    Color drawColor = MarkColors.Standard("highlight");
    double drawWidth = 2;
    Placed? draft;
    Point drawStart;
    readonly StackPanel markingOptions = new();
    readonly WrapPanel toolButtons = new();
    readonly List<Placed> items = [];
    Guid? selectedId;
    Windows.Data.Pdf.PdfDocument? doc;
    PdfInfo? info;
    int index;
    readonly Grid stage = new();
    readonly Image pageImage = new() { Stretch = Stretch.Fill };
    readonly Canvas overlay = new() { Background = Brushes.Transparent, ClipToBounds = true };
    readonly TextBlock pageLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
    readonly StackPanel signatures = new();
    readonly StackPanel fields = new();
    readonly StackPanel selectedPanel = new();
    readonly TextBox newText = new() { Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 6) };
    readonly TextBlock countText = new() { FontSize = 12, Opacity = 0.7 };
    readonly Dictionary<string, JsonNode?> values = [];
    double scale = 1;
    Point dragStart;
    Rect dragRect;
    bool resizing;

    static readonly (string Id, string Glyph)[] MarkingTools =
    [
        ("select", "\uE7C9"), ("highlight", "\uE7E6"), ("underline", "\uE8DC"), ("strikeout", "\uEDE0"),
        ("rectangle", "\uE739"), ("ellipse", "\uEA3A"), ("ink", "\uEE56"), ("note", "\uE90A"),
    ];

    public EditorPage(AppState app, string mode) : base(app, mode, app.T($"{mode}.save"))
    {
        this.mode = mode;
        fill = mode == "fill";
        if (fill) Side.Children.Add(Ui.Group(app.T("fill.fields"), fields));
        else if (mode == "sign")
        {
            Side.Children.Add(Ui.Group(app.T("sign.signatures"), signatures,
                Ui.Soft(app.T("sign.new"), NewSignature, "\uE70F"),
                new TextBlock { Text = app.T("sign.stored"), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }));
            LoadSignatures();
        }
        if (mode is "sign" or "fill")
        {
            newText.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddText(); };
            Side.Children.Add(Ui.Group(app.T("sign.addText"), newText,
                Ui.Row(Ui.Soft(app.T("sign.addText"), AddText, "\uE8D2"), Ui.Soft(app.T("sign.addDate"), () => PlaceText(DateTime.Now.ToString("d MMM yyyy")), "\uE787"))));
        }
        if (mode == "annotate")
        {
            Side.Children.Add(Ui.Group(app.T("annotate.tools"), toolButtons, Ui.Caption(app.T("annotate.hint"))));
            Side.Children.Add(markingOptions);
            Side.Children.Add(new TextBlock { Text = app.T("annotate.kept"), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
            ShowTools();
        }
        if (mode == "redact")
        {
            drawTool = "redact";
            Side.Children.Add(Ui.Group(app.T("annotate.tools"),
                Ui.Choices([("redact", app.T("tool.redact.title"), app.T("redact.hint")), ("select", app.T("annotate.tool.select"), null)], "redact", v => { drawTool = v; Select(null); }),
                new TextBlock { Text = app.T("redact.note"), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }));
        }
        Side.Children.Add(selectedPanel);
        Side.Children.Add(countText);
        SaveButton.IsEnabled = false;

        stage.Children.Add(pageImage);
        stage.Children.Add(overlay);
        overlay.MouseLeftButtonDown += (_, e) =>
        {
            if (drawTool != "select") { StartDrawing(e); return; }
            if (e.OriginalSource == overlay) Select(null);
        };
        overlay.MouseMove += (_, e) => Drawing(e);
        overlay.MouseLeftButtonUp += (_, e) => FinishDrawing(e);
    }

    /// <summary>The marking tools, with the one in use marked, and the options for drawing with it.</summary>
    void ShowTools()
    {
        toolButtons.Children.Clear();
        foreach (var (id, glyph) in MarkingTools)
        {
            var b = Ui.Soft(App.T($"annotate.tool.{id}"), () => { drawTool = id; if (id != "select") drawColor = MarkColors.Standard(id); Select(null); ShowTools(); }, glyph);
            b.Margin = new Thickness(0, 0, 6, 6);
            if (id == drawTool)
            {
                b.BorderBrush = Ui.Res("BrandPinkBrush");
                b.BorderThickness = new Thickness(2);
            }
            toolButtons.Children.Add(b);
        }
        markingOptions.Children.Clear();
        if (drawTool == "select") return;
        markingOptions.Children.Add(Ui.Group(App.T("sign.color"), Swatches(drawColor, c => { drawColor = c; ShowTools(); })));
        if (drawTool is "rectangle" or "ellipse" or "ink")
        {
            var width = new Slider { Minimum = 0.5, Maximum = 12, Value = drawWidth };
            width.ValueChanged += (_, _) => drawWidth = width.Value;
            markingOptions.Children.Add(Ui.Group(App.T("annotate.width"), width));
        }
    }

    WrapPanel Swatches(Color current, Action<Color> pick)
    {
        var colors = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        foreach (var c in MarkColors.All)
        {
            var swatch = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                BorderBrush = c == current ? Ui.Res("BrandPinkBrush") : new SolidColorBrush(Color.FromArgb(50, 0, 0, 0)), BorderThickness = new Thickness(c == current ? 2.5 : 1),
            };
            swatch.MouseLeftButtonUp += (_, _) => pick(c);
            colors.Children.Add(swatch);
        }
        return colors;
    }

    Point Clamp(Point p)
    {
        var (w, h) = Shown;
        return new Point(Math.Clamp(p.X / scale, 0, w), Math.Clamp(p.Y / scale, 0, h));
    }

    void StartDrawing(MouseButtonEventArgs e)
    {
        if (Entry == null) return;
        drawStart = Clamp(e.GetPosition(overlay));
        draft = null;
        if (drawTool == "note") { e.Handled = true; return; }
        overlay.CaptureMouse();
        Drawing(e);
        e.Handled = true;
    }

    void Drawing(MouseEventArgs e)
    {
        if (drawTool is "select" or "note" || !overlay.IsMouseCaptured) return;
        var p = Clamp(e.GetPosition(overlay));
        if (drawTool == "ink")
        {
            var last = draft;
            List<Point> points = last?.Strokes is [var first, ..] ? first.Select(q => new Point(q.X + last.Rect.X, q.Y + last.Rect.Y)).ToList() : [drawStart];
            points.Add(p);
            draft = InkItem(points, index + 1, drawColor, drawWidth);
        }
        else
        {
            draft ??= new Placed { Page = index + 1, Mark = drawTool };
            draft.Rect = new Rect(drawStart, p);
            draft.Color = drawTool == "redact" ? Colors.Black : drawColor;
            draft.LineWidth = drawWidth;
        }
        Draw();
    }

    void FinishDrawing(MouseButtonEventArgs e)
    {
        if (drawTool == "select") return;
        overlay.ReleaseMouseCapture();
        if (drawTool == "note")
        {
            var (w, h) = Shown;
            var p = Clamp(e.GetPosition(overlay));
            var note = new Placed { Page = index + 1, Note = "", Color = drawColor, Rect = new Rect(Math.Min(p.X, Math.Max(w - 22, 0)), Math.Min(p.Y, Math.Max(h - 22, 0)), 22, 22) };
            items.Add(note);
            Select(note.Id);
            Update();
            return;
        }
        var item = draft;
        draft = null;
        if (item != null && (item.Mark == null || (item.Rect.Width >= 3 && item.Rect.Height >= 3))) items.Add(item);
        Draw();
        Update();
    }

    /// <summary>A pen drawing from points as shown: its box fits the stroke.</summary>
    static Placed InkItem(List<Point> points, int page, Color color, double width)
    {
        double minX = points.Min(p => p.X) - width, minY = points.Min(p => p.Y) - width;
        double maxX = points.Max(p => p.X) + width, maxY = points.Max(p => p.Y) + width;
        return new Placed
        {
            Page = page, Color = color, LineWidth = width,
            Rect = new Rect(minX, minY, Math.Max(maxX - minX, 1), Math.Max(maxY - minY, 1)),
            Strokes = [points.Select(p => new Point(p.X - minX, p.Y - minY)).ToList()],
        };
    }

    protected override UIElement Build(FileEntry e)
    {
        var pager = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        pager.Children.Add(Ui.Icon("\uE76B", App.T("common.previous"), () => _ = Go(index - 1)));
        pager.Children.Add(pageLabel);
        pager.Children.Add(Ui.Icon("\uE76C", App.T("common.next"), () => _ = Go(index + 1)));
        pager.Children.Add(new TextBlock { Text = App.T(mode == "annotate" ? "annotate.hint" : mode == "redact" ? "redact.hint" : "sign.place"), FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        var holder = new Grid { Background = Brushes.Transparent };
        holder.Children.Add(Detach(stage));
        stage.HorizontalAlignment = HorizontalAlignment.Center;
        stage.VerticalAlignment = VerticalAlignment.Center;
        stage.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.25 };
        holder.SizeChanged += (_, _) => Fit(holder);
        var dock = new DockPanel();
        DockPanel.SetDock(pager, Dock.Top);
        dock.Children.Add(pager);
        dock.Children.Add(holder);
        return dock;
    }

    protected override async void Opened(FileEntry e)
    {
        items.Clear();
        values.Clear();
        selectedId = null;
        try
        {
            info = PdfInfo.Read(e.Path, e.Password);
            doc = await PdfRender.Open(e.Path, e.Password);
            await Go(0);
            if (fill) LoadFields(e);
        }
        catch (Exception ex) { App.ShowError(ex); }
        Update();
    }

    (double W, double H) Shown => info != null && index < info.Sizes.Count ? (info.Sizes[index].Width, info.Sizes[index].Height) : (595, 842);

    async Task Go(int i)
    {
        if (doc == null || info == null || i < 0 || i >= info.Pages) return;
        index = i;
        selectedId = null;
        pageLabel.Text = App.T("common.pageOf", ("page", (i + 1).ToString()), ("count", info.Pages.ToString()));
        pageImage.Source = await PdfRender.Page(doc, i, Shown.W * 2);
        if (stage.Parent is FrameworkElement holder) Fit(holder);
        Draw();
    }

    void Fit(FrameworkElement holder)
    {
        var (w, h) = Shown;
        if (holder.ActualWidth <= 0 || holder.ActualHeight <= 0) return;
        scale = Math.Min(holder.ActualWidth / w, holder.ActualHeight / h);
        stage.Width = w * scale;
        stage.Height = h * scale;
        Draw();
    }

    void Draw()
    {
        overlay.Children.Clear();
        var shown = items.Where(i => i.Page == index + 1).ToList();
        if (draft != null) shown.Add(draft);
        foreach (var item in shown)
        {
            var r = item.Rect;
            var isDraft = item == draft;
            var selectedNow = selectedId == item.Id;
            var box = new Border
            {
                Width = Math.Max(1, r.Width * scale), Height = Math.Max(1, r.Height * scale), Child = Content(item), Cursor = Cursors.SizeAll,
                BorderThickness = new Thickness(selectedNow ? 1.5 : 0), BorderBrush = Ui.Res("BrandPinkBrush"), Background = Brushes.Transparent,
                IsHitTestVisible = drawTool == "select" && !isDraft,
            };
            Canvas.SetLeft(box, r.X * scale);
            Canvas.SetTop(box, r.Y * scale);
            var id = item.Id;
            box.MouseLeftButtonDown += (_, e) => { Select(id); Begin(box, e, false); };
            box.MouseMove += (_, e) => Drag(item, e);
            box.MouseLeftButtonUp += (_, _) => { box.ReleaseMouseCapture(); resizing = false; Draw(); };
            overlay.Children.Add(box);
            if (selectedNow && (item.Png != null || item.Mark != null) && drawTool == "select")
            {
                var handle = new Ellipse { Width = 12, Height = 12, Fill = Ui.Res("BrandPinkBrush"), Cursor = Cursors.SizeNWSE };
                Canvas.SetLeft(handle, (r.X + r.Width) * scale - 6);
                Canvas.SetTop(handle, (r.Y + r.Height) * scale - 6);
                handle.MouseLeftButtonDown += (_, e) => Begin(handle, e, true);
                handle.MouseMove += (_, e) => Drag(item, e);
                handle.MouseLeftButtonUp += (_, _) => { handle.ReleaseMouseCapture(); resizing = false; Draw(); };
                overlay.Children.Add(handle);
            }
        }
        overlay.Cursor = drawTool == "select" ? null : Cursors.Cross;
        countText.Text = items.Count == 0 ? App.T("sign.noItems") : App.T("sign.items", ("count", items.Count.ToString()));
    }

    /// <summary>How an item looks on the page.</summary>
    UIElement Content(Placed item)
    {
        var r = item.Rect;
        var brush = new SolidColorBrush(item.Color);
        if (item.Png != null) return new Image { Source = Bitmap(item.Png), Stretch = Stretch.Fill };
        if (item.Text != null)
            return new TextBlock { Text = item.Text, FontFamily = new FontFamily("Arial"), FontSize = Math.Max(1, r.Height / 1.15 * scale), Foreground = brush };
        if (item.Note != null)
        {
            var icon = Ui.Glyph("\uE90A", Math.Max(8, 13 * scale), new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)));
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            return new Border { Background = brush, CornerRadius = new CornerRadius(3), BorderBrush = new SolidColorBrush(Color.FromArgb(128, 0, 0, 0)), BorderThickness = new Thickness(0.75), Child = icon };
        }
        if (item.Strokes != null)
        {
            var canvas = new Canvas();
            foreach (var stroke in item.Strokes)
            {
                var line = new Polyline { Stroke = brush, StrokeThickness = Math.Max(0.5, item.LineWidth * scale), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                foreach (var p in stroke) line.Points.Add(new Point(p.X * scale, p.Y * scale));
                if (stroke.Count == 1) line.Points.Add(new Point(stroke[0].X * scale + 0.1, stroke[0].Y * scale));
                canvas.Children.Add(line);
            }
            return canvas;
        }
        var thick = Math.Max(1, Math.Clamp(r.Height * 0.07, 0.75, 3) * scale);
        var stroke2 = Math.Max(0.5, item.LineWidth * scale);
        return item.Mark switch
        {
            "highlight" => new Border { Background = new SolidColorBrush(Color.FromArgb(115, item.Color.R, item.Color.G, item.Color.B)) },
            "underline" => new Rectangle { Fill = brush, Height = thick, VerticalAlignment = VerticalAlignment.Bottom },
            "strikeout" => new Rectangle { Fill = brush, Height = thick, VerticalAlignment = VerticalAlignment.Center },
            "rectangle" => new Rectangle { Stroke = brush, StrokeThickness = stroke2 },
            "ellipse" => new Ellipse { Stroke = brush, StrokeThickness = stroke2 },
            _ => new Border { Background = Brushes.Black },
        };
    }

    void Begin(UIElement element, MouseButtonEventArgs e, bool resize)
    {
        var item = items.FirstOrDefault(i => i.Id == selectedId);
        if (item == null) return;
        dragStart = e.GetPosition(overlay);
        dragRect = item.Rect;
        resizing = resize;
        element.CaptureMouse();
        e.Handled = true;
    }

    void Drag(Placed item, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || selectedId != item.Id || Mouse.Captured == null) return;
        var d = e.GetPosition(overlay) - dragStart;
        var (w, h) = Shown;
        if (resizing && item.Mark != null)
        {
            var nw = Math.Clamp(dragRect.Width + d.X / scale, 4, Math.Max(4, w - dragRect.X));
            var nh = Math.Clamp(dragRect.Height + d.Y / scale, 4, Math.Max(4, h - dragRect.Y));
            item.Rect = new Rect(dragRect.X, dragRect.Y, nw, nh);
        }
        else if (resizing)
        {
            var nw = Math.Max(20, dragRect.Width + d.X / scale);
            item.Rect = new Rect(dragRect.X, dragRect.Y, nw, nw * dragRect.Height / Math.Max(dragRect.Width, 1));
        }
        else
        {
            var x = Math.Clamp(dragRect.X + d.X / scale, 0, Math.Max(0, w - dragRect.Width));
            var y = Math.Clamp(dragRect.Y + d.Y / scale, 0, Math.Max(0, h - dragRect.Height));
            item.Rect = new Rect(x, y, dragRect.Width, dragRect.Height);
        }
        // Move the element without rebuilding, so the mouse capture stays.
        foreach (var child in overlay.Children.OfType<Border>())
        {
            if (child.IsMouseCaptured || resizing)
            {
                Canvas.SetLeft(child, item.Rect.X * scale);
                Canvas.SetTop(child, item.Rect.Y * scale);
                child.Width = item.Rect.Width * scale;
                child.Height = item.Rect.Height * scale;
                break;
            }
        }
    }

    void Select(Guid? id)
    {
        selectedId = id;
        selectedPanel.Children.Clear();
        var item = items.FirstOrDefault(i => i.Id == id);
        if (item != null)
        {
            var p = new StackPanel();
            if (item.Text != null)
            {
                var box = new TextBox { Text = item.Text, Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 6) };
                box.TextChanged += (_, _) => { item.Text = box.Text; item.Rect.Width = TextWidth(box.Text, item.Rect.Height); Draw(); };
                p.Children.Add(box);
                var size = new Slider { Minimum = 6, Maximum = 48, Value = item.Rect.Height / 1.15 };
                size.ValueChanged += (_, _) => { item.Rect.Height = size.Value * 1.15; item.Rect.Width = TextWidth(item.Text ?? "", item.Rect.Height); Draw(); };
                p.Children.Add(Ui.Caption(App.T("sign.size")));
                p.Children.Add(size);
                var colors = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
                foreach (var c in new[] { Color.FromRgb(13, 26, 115), Colors.Black, Color.FromRgb(185, 28, 28), Color.FromRgb(21, 128, 61) })
                {
                    var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand };
                    swatch.MouseLeftButtonUp += (_, _) => { item.Color = c; Draw(); };
                    colors.Children.Add(swatch);
                }
                p.Children.Add(Ui.Caption(App.T("sign.color")));
                p.Children.Add(colors);
            }
            if (item.Note != null)
            {
                var note = new TextBox { Text = item.Note, Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 6), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
                note.TextChanged += (_, _) => item.Note = note.Text;
                p.Children.Add(Ui.Caption(App.T("annotate.noteHint")));
                p.Children.Add(note);
                Dispatcher.InvokeAsync(() => note.Focus());
            }
            if (item.AnnotationKind != null)
            {
                p.Children.Add(Swatches(item.Color, c => { item.Color = c; Select(item.Id); }));
                if (item.Mark is "rectangle" or "ellipse" || item.Strokes != null)
                {
                    var width = new Slider { Minimum = 0.5, Maximum = 12, Value = item.LineWidth };
                    width.ValueChanged += (_, _) => { item.LineWidth = width.Value; Draw(); };
                    p.Children.Add(Ui.Caption(App.T("annotate.width")));
                    p.Children.Add(width);
                }
            }
            p.Children.Add(Ui.Soft(App.T("common.remove"), () => { items.Remove(item); Select(null); Update(); }, "\uE74D"));
            selectedPanel.Children.Add(Ui.Group(ItemTitle(item), p));
        }
        Draw();
    }

    string ItemTitle(Placed item) =>
        item.Text != null ? App.T("sign.text")
        : item.Png != null ? App.T("sign.signatures")
        : item.Note != null ? App.T("annotate.tool.note")
        : item.Strokes != null ? App.T("annotate.tool.ink")
        : item.Mark == "redact" ? App.T("tool.redact.title")
        : App.T($"annotate.tool.{item.Mark}");

    static double TextWidth(string text, double height)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Arial"), height / 1.15, Brushes.Black, 1.0);
        return Math.Max(24, Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + 2);
    }

    void AddText()
    {
        var t = newText.Text.Trim();
        if (t.Length == 0 || Entry == null) return;
        PlaceText(t);
        newText.Text = "";
    }

    void PlaceText(string text)
    {
        if (Entry == null) return;
        var (w, h) = Shown;
        var height = 14 * 1.15;
        var item = new Placed { Page = index + 1, Text = text, Rect = new Rect(w * 0.15, h * 0.2, TextWidth(text, height), height) };
        items.Add(item);
        Select(item.Id);
        Update();
    }

    void Place(byte[] png)
    {
        if (Entry == null) return;
        var bmp = Bitmap(png);
        var (w, h) = Shown;
        var width = w / 3;
        var height = width * bmp.PixelHeight / Math.Max(bmp.PixelWidth, 1);
        var item = new Placed { Page = index + 1, Png = png, Rect = new Rect((w - width) / 2, (h - height) / 2, width, height) };
        items.Add(item);
        Select(item.Id);
        Update();
    }

    static BitmapImage Bitmap(byte[] png)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.StreamSource = new MemoryStream(png);
        b.EndInit();
        b.Freeze();
        return b;
    }

    void LoadSignatures()
    {
        signatures.Children.Clear();
        var all = SignatureStore.All();
        if (all.Count == 0) signatures.Children.Add(Ui.Caption(App.T("sign.none")));
        foreach (var sig in all)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var delete = Ui.Icon("\uE74D", App.T("sign.delete"), () => { SignatureStore.Delete(sig.Id); LoadSignatures(); });
            DockPanel.SetDock(delete, Dock.Right);
            row.Children.Add(delete);
            var pic = new Border
            {
                Background = Brushes.White, CornerRadius = new CornerRadius(8), Padding = new Thickness(6), Cursor = Cursors.Hand, Height = 58,
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), BorderThickness = new Thickness(1),
                Child = new Image { Source = Bitmap(sig.Png), Stretch = Stretch.Uniform },
            };
            pic.MouseLeftButtonUp += (_, _) => Place(sig.Png);
            row.Children.Add(pic);
            signatures.Children.Add(row);
        }
    }

    void NewSignature()
    {
        var dialog = new SignatureDialog(App) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Png == null) return;
        SignatureStore.Add(dialog.Png);
        LoadSignatures();
        Place(dialog.Png);
    }

    async void LoadFields(FileEntry e)
    {
        fields.Children.Clear();
        var request = new JsonObject { ["op"] = "formFields", ["path"] = e.Path };
        if (e.Password != null) request["password"] = e.Password;
        try
        {
            var a = await Engine.RunAsync(request);
            var list = a["fields"]!.AsArray().OfType<JsonObject>().ToList();
            if (list.Count == 0) fields.Children.Add(Ui.Caption(App.T("fill.noFields")));
            foreach (var f in list)
            {
                var name = f.Str("name");
                var kind = f.Str("kind");
                if (kind == "signature") continue;
                var label = new DockPanel { Margin = new Thickness(0, 6, 0, 3) };
                var page = f["page"]?.GetValue<int>() ?? 0;
                if (page > 0)
                {
                    var where = Ui.Caption(App.T("fill.pageOf", ("page", page.ToString())));
                    DockPanel.SetDock(where, Dock.Right);
                    label.Children.Add(where);
                }
                label.Children.Add(new TextBlock { Text = f.Str("label"), FontWeight = FontWeights.SemiBold });
                fields.Children.Add(label);
                var readOnly = f.Bool("readOnly");
                UIElement control;
                switch (kind)
                {
                    case "checkbox":
                        var check = new CheckBox { IsChecked = f["value"]?.GetValue<bool>() == true, IsEnabled = !readOnly };
                        check.Click += (_, _) => { values[name] = check.IsChecked == true; Update(); };
                        control = check;
                        break;
                    case "radio":
                    case "choice":
                        var combo = new ComboBox { IsEnabled = !readOnly };
                        combo.Items.Add(App.T("fill.choose"));
                        foreach (var o in f["options"]!.AsArray()) combo.Items.Add(o!.GetValue<string>());
                        var current = f["value"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                        combo.SelectedIndex = current != null && combo.Items.Contains(current) ? combo.Items.IndexOf(current) : 0;
                        combo.SelectionChanged += (_, _) => { values[name] = combo.SelectedIndex > 0 ? (string)combo.SelectedItem : ""; Update(); };
                        control = combo;
                        break;
                    default:
                        var multiline = f.Bool("multiline");
                        var text = new TextBox
                        {
                            Text = f["value"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : "", IsReadOnly = readOnly, Padding = new Thickness(4),
                            AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 60 : 0,
                        };
                        text.TextChanged += (_, _) => { values[name] = text.Text; Update(); };
                        control = text;
                        break;
                }
                fields.Children.Add(control);
                if (readOnly) fields.Children.Add(Ui.Caption(App.T("fill.readOnly")));
            }
        }
        catch (Exception ex) { App.ShowError(ex); }
    }

    void Update() => SaveButton.IsEnabled = Entry != null && (items.Count > 0 || values.Count > 0);

    /// <summary>A transparent PNG of a line of text, for scripts the PDF's built-in Helvetica can't show.</summary>
    internal static byte[] TextPicture(string text, double height, Color color)
    {
        var tb = new TextBlock { Text = text, FontSize = height / 1.15 * 4, Foreground = new SolidColorBrush(color), FontFamily = new FontFamily("Nirmala UI, Segoe UI") };
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        tb.Arrange(new Rect(tb.DesiredSize));
        var bmp = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(tb.DesiredSize.Width)), Math.Max(1, (int)Math.Ceiling(tb.DesiredSize.Height)), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(tb);
        return PdfRender.Png(bmp);
    }

    protected override async void Save()
    {
        if (mode == "annotate") { SaveAnnotations(); return; }
        if (mode == "redact") { SaveRedacted(); return; }
        if (Entry is not { } e) return;
        var output = App.SaveAs(App.SuggestedName(e.Path, fill ? "fill" : "sign"), e.Path);
        if (output == null) return;
        var placed = items.ToList();
        var filled = new JsonObject();
        foreach (var (k, v) in values) filled[k] = v?.DeepClone();
        var list = new JsonArray();
        foreach (var item in placed)
        {
            var d = new JsonObject { ["page"] = item.Page, ["x"] = item.Rect.X, ["y"] = item.Rect.Y, ["width"] = item.Rect.Width, ["height"] = item.Rect.Height };
            var file = App.TempFile("png");
            if (item.Png != null)
            {
                File.WriteAllBytes(file, item.Png);
                d["image"] = file;
            }
            else
            {
                d["text"] = item.Text;
                d["color"] = $"#{item.Color.R:x2}{item.Color.G:x2}{item.Color.B:x2}";
                // A picture of the same text, used when the PDF's built-in font can't show it.
                File.WriteAllBytes(file, TextPicture(item.Text ?? "", item.Rect.Height, item.Color));
                d["image"] = file;
            }
            list.Add(d);
        }
        var a = await App.Work(async () =>
        {
            var source = e.Path;
            var password = e.Password;
            JsonObject? last = null;
            if (filled.Count > 0)
            {
                var target = placed.Count == 0 ? output : App.TempFile("pdf");
                var request = new JsonObject { ["op"] = "fillForm", ["path"] = source, ["output"] = target, ["values"] = filled };
                if (password != null) request["password"] = password;
                last = await Engine.RunAsync(request);
                source = target;
                password = null;
            }
            if (placed.Count > 0)
            {
                var request = new JsonObject { ["op"] = "stamp", ["path"] = source, ["output"] = output, ["items"] = list };
                if (password != null) request["password"] = password;
                last = await Engine.RunAsync(request);
            }
            return last;
        });
        if (a != null) App.ShowSaved([output], a.Bool("passwordRemoved"));
    }

    async void SaveAnnotations()
    {
        if (Entry is not { } e) return;
        if (items.Any(i => i.Note != null && string.IsNullOrWhiteSpace(i.Note)))
        {
            App.Show(new Banner(App.T("annotate.noteNeeded"), IsError: true));
            return;
        }
        var output = App.SaveAs(App.SuggestedName(e.Path, "annotate"), e.Path);
        if (output == null) return;
        var list = new JsonArray();
        foreach (var item in items)
        {
            if (item.AnnotationKind is not { } kind) continue;
            var d = new JsonObject
            {
                ["page"] = item.Page, ["kind"] = kind, ["x"] = item.Rect.X, ["y"] = item.Rect.Y, ["width"] = item.Rect.Width, ["height"] = item.Rect.Height,
                ["color"] = $"#{item.Color.R:x2}{item.Color.G:x2}{item.Color.B:x2}", ["lineWidth"] = item.LineWidth,
            };
            if (item.Strokes != null)
            {
                var strokes = new JsonArray();
                foreach (var stroke in item.Strokes)
                    strokes.Add(new JsonArray(stroke.Select(p => (JsonNode)new JsonArray(p.X + item.Rect.X, p.Y + item.Rect.Y)).ToArray()));
                d["strokes"] = strokes;
            }
            if (item.Note != null) d["text"] = item.Note;
            list.Add(d);
        }
        var request = new JsonObject { ["op"] = "annotate", ["path"] = e.Path, ["output"] = output, ["items"] = list };
        if (e.Password != null) request["password"] = e.Password;
        var a = await App.Work(() => Engine.RunAsync(request));
        if (a != null) App.ShowSaved([output], a.Bool("passwordRemoved"));
    }

    /// <summary>Each page with black boxes is drawn with the boxes on it, and the engine swaps the page
    /// for that picture.</summary>
    async void SaveRedacted()
    {
        if (Entry is not { } e || doc == null || info == null) return;
        var output = App.SaveAs(App.SuggestedName(e.Path, "redact"), e.Path);
        if (output == null) return;
        var pages = items.GroupBy(i => i.Page).OrderBy(g => g.Key).ToList();
        var a = await App.Work(async () =>
        {
            var list = new JsonArray();
            foreach (var group in pages)
            {
                var size = info.Sizes[group.Key - 1];
                var png = await RedactedPng(doc, group.Key - 1, (size.Width, size.Height), group.Select(i => i.Rect));
                var file = App.TempFile("png");
                File.WriteAllBytes(file, png);
                list.Add(new JsonObject { ["page"] = group.Key, ["image"] = file });
            }
            var request = new JsonObject { ["op"] = "redact", ["path"] = e.Path, ["output"] = output, ["pages"] = list };
            if (e.Password != null) request["password"] = e.Password;
            return await Engine.RunAsync(request);
        });
        if (a != null) App.ShowSaved([output], a.Bool("passwordRemoved"));
    }

    /// <summary>A page drawn at about 200 dots per inch with black boxes on it, as a PNG.</summary>
    internal static async Task<byte[]> RedactedPng(Windows.Data.Pdf.PdfDocument doc, int index, (double Width, double Height) shown, IEnumerable<Rect> boxes)
    {
        var page = await PdfRender.Page(doc, index, shown.Width * 200 / 72.0);
        int w = page.PixelWidth, h = page.PixelHeight;
        double kx = w / Math.Max(shown.Width, 1), ky = h / Math.Max(shown.Height, 1);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(page, new Rect(0, 0, w, h));
            foreach (var b in boxes)
                dc.DrawRectangle(Brushes.Black, null, new Rect(Math.Floor(b.X * kx), Math.Floor(b.Y * ky), Math.Ceiling(b.Width * kx) + 1, Math.Ceiling(b.Height * ky) + 1));
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        return PdfRender.Png(bmp);
    }
}
