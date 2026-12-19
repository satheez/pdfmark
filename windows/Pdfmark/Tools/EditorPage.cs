using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>Something put on a page: a signature picture or a line of text. Its box is in points as the
/// page is shown (top-left origin), which is what the engine takes.</summary>
public sealed class Placed
{
    public Guid Id { get; } = Guid.NewGuid();
    public int Page;
    public Rect Rect;
    public byte[]? Png;
    public string? Text;
    public Color Color = Color.FromRgb(13, 26, 115);
}

/// <summary>Sign and Fill in: the page with what's been placed on it, and the side panel.</summary>
public sealed class EditorPage : SinglePdfTool
{
    readonly bool fill;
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

    public EditorPage(AppState app, bool fill) : base(app, fill ? "fill" : "sign", app.T(fill ? "fill.save" : "sign.save"))
    {
        this.fill = fill;
        if (fill) Side.Children.Add(Ui.Group(app.T("fill.fields"), fields));
        else
        {
            Side.Children.Add(Ui.Group(app.T("sign.signatures"), signatures,
                Ui.Soft(app.T("sign.new"), NewSignature, "\uE70F"),
                new TextBlock { Text = app.T("sign.stored"), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) }));
            LoadSignatures();
        }
        newText.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddText(); };
        Side.Children.Add(Ui.Group(app.T("sign.addText"), newText,
            Ui.Row(Ui.Soft(app.T("sign.addText"), AddText, "\uE8D2"), Ui.Soft(app.T("sign.addDate"), () => PlaceText(DateTime.Now.ToString("d MMM yyyy")), "\uE787"))));
        Side.Children.Add(selectedPanel);
        Side.Children.Add(countText);
        SaveButton.IsEnabled = false;

        stage.Children.Add(pageImage);
        stage.Children.Add(overlay);
        overlay.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == overlay) Select(null); };
    }

    protected override UIElement Build(FileEntry e)
    {
        var pager = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        pager.Children.Add(Ui.Icon("\uE76B", App.T("common.previous"), () => _ = Go(index - 1)));
        pager.Children.Add(pageLabel);
        pager.Children.Add(Ui.Icon("\uE76C", App.T("common.next"), () => _ = Go(index + 1)));
        pager.Children.Add(new TextBlock { Text = App.T("sign.place"), FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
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
        foreach (var item in items.Where(i => i.Page == index + 1))
        {
            var r = item.Rect;
            UIElement content = item.Png != null
                ? new Image { Source = Bitmap(item.Png), Stretch = Stretch.Fill }
                : new TextBlock { Text = item.Text, FontFamily = new FontFamily("Arial"), FontSize = Math.Max(1, r.Height / 1.15 * scale), Foreground = new SolidColorBrush(item.Color) };
            var selectedNow = selectedId == item.Id;
            var box = new Border
            {
                Width = r.Width * scale, Height = r.Height * scale, Child = content, Cursor = Cursors.SizeAll,
                BorderThickness = new Thickness(selectedNow ? 1.5 : 0), BorderBrush = Ui.Res("BrandPinkBrush"), Background = Brushes.Transparent,
            };
            Canvas.SetLeft(box, r.X * scale);
            Canvas.SetTop(box, r.Y * scale);
            var id = item.Id;
            box.MouseLeftButtonDown += (_, e) => { Select(id); Begin(box, e, false); };
            box.MouseMove += (_, e) => Drag(item, e);
            box.MouseLeftButtonUp += (_, _) => { box.ReleaseMouseCapture(); resizing = false; Draw(); };
            overlay.Children.Add(box);
            if (selectedNow && item.Png != null)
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
        countText.Text = items.Count == 0 ? App.T("sign.noItems") : App.T("sign.items", ("count", items.Count.ToString()));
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
        if (resizing)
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
            p.Children.Add(Ui.Soft(App.T("common.remove"), () => { items.Remove(item); Select(null); Update(); }, "\uE74D"));
            selectedPanel.Children.Add(Ui.Group(item.Text != null ? App.T("sign.text") : App.T("sign.signatures"), p));
        }
        Draw();
    }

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
}
