using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Pdfmark.Core;

namespace Pdfmark;

// Tools that change the pages of one PDF: Watermark, Page numbers and Crop; and PDF to Word.

/// <summary>A single-PDF tool with page pictures, a box for the pages to work on, and a save that runs
/// one engine request.</summary>
public abstract class PagesTool : SinglePdfTool
{
    protected readonly TextBox PagesBox = new() { Padding = new Thickness(4) };
    protected readonly PageStrip Strip = new();

    protected PagesTool(AppState app, string tool, string saveTitle) : base(app, tool, saveTitle)
    {
        PagesBox.TextChanged += (_, _) => Update();
        SaveButton.IsEnabled = false;
    }

    /// <summary>The group with the pages box, for the side panel.</summary>
    protected StackPanel PagesGroup(string? hint = null) =>
        Ui.Group(App.T("toImages.pages"), PagesBox, Ui.Caption(hint ?? App.T("toImages.pagesHint") + " · " + App.T("split.rangesHint")));

    protected override UIElement Build(FileEntry e) => Detach(Strip);

    protected override async void Opened(FileEntry e)
    {
        Update();
        await Strip.Load(e.Path, e.Password, e.Pages);
        Update();
    }

    protected bool AllPages => string.IsNullOrWhiteSpace(PagesBox.Text);

    protected bool PagesValid => Entry is { } e && (AllPages || PageRanges.Check(PagesBox.Text, e.Pages) != null);

    /// <summary>Checks the options and marks the chosen pages.</summary>
    protected virtual void Update()
    {
        if (Entry is { } e) Strip.Highlight(AllPages ? [] : PageRanges.Pages(PagesBox.Text, e.Pages).ToHashSet());
        SaveButton.IsEnabled = PagesValid && Ready;
    }

    /// <summary>Whether the tool's own options are complete.</summary>
    protected virtual bool Ready => true;

    /// <summary>Asks where to save, then runs the request, which writes a changed copy of the PDF.</summary>
    protected async void SaveCopy(JsonObject request)
    {
        if (Entry is not { } e) return;
        var output = App.SaveAs(App.SuggestedName(e.Path, ToolId), e.Path);
        if (output == null) return;
        request["path"] = e.Path;
        request["output"] = output;
        if (!AllPages) request["pages"] = PagesBox.Text.Trim();
        if (e.Password != null) request["password"] = e.Password;
        var a = await App.Work(() => Engine.RunAsync(request));
        if (a != null) App.ShowSaved([output], a.Bool("passwordRemoved"));
    }

    protected static Slider NewSlider(double min, double max, double value, Action<double> changed)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value };
        s.ValueChanged += (_, _) => changed(s.Value);
        return s;
    }
}

public sealed class WatermarkPage : PagesTool
{
    string kind = "text";
    readonly TextBox text = new() { Padding = new Thickness(4) };
    string? picture;
    readonly TextBlock pictureName = Ui.Caption("");
    double size = 60, strength = 0.25;
    bool diagonal = true, tile;
    Color color = Color.FromRgb(140, 148, 160);
    readonly StackPanel textGroup, pictureGroup;

    public WatermarkPage(AppState app) : base(app, "watermark", app.T("watermark.save"))
    {
        text.Text = app.T("watermark.textDefault");
        Side.Children.Add(Ui.Group(app.T("watermark.kind"), Ui.Choices(
            [("text", app.T("watermark.kind.text"), null), ("image", app.T("watermark.kind.image"), null)], kind, v => { kind = v; Update(); })));
        var colors = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var c in new[] { Color.FromRgb(140, 148, 160), Color.FromRgb(220, 38, 38), Color.FromRgb(37, 99, 235), Colors.Black })
        {
            var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 6, 0), Cursor = System.Windows.Input.Cursors.Hand };
            swatch.MouseLeftButtonUp += (_, _) => color = c;
            colors.Children.Add(swatch);
        }
        textGroup = Ui.Group(app.T("watermark.text"), text, Ui.Caption(app.T("sign.color")), colors);
        pictureGroup = Ui.Group(app.T("watermark.kind.image"), pictureName, Ui.Soft(app.T("watermark.choosePicture"), ChoosePicture, "\uE8B9"));
        Side.Children.Add(textGroup);
        Side.Children.Add(pictureGroup);
        Side.Children.Add(Ui.Group(app.T("watermark.size"), NewSlider(16, 160, size, v => size = v)));
        Side.Children.Add(Ui.Group(app.T("watermark.opacity"), NewSlider(0.05, 1, strength, v => strength = v)));
        Side.Children.Add(Ui.Group(app.T("watermark.angle"), Ui.Choices(
            [("diagonal", app.T("watermark.angle.diagonal"), null), ("flat", app.T("watermark.angle.flat"), null)], "diagonal", v => diagonal = v == "diagonal")));
        Side.Children.Add(Ui.Group(app.T("watermark.layout"), Ui.Choices(
            [("center", app.T("watermark.layout.center"), null), ("tile", app.T("watermark.layout.tile"), null)], "center", v => tile = v == "tile")));
        Side.Children.Add(PagesGroup());
        Update();
    }

    void ChoosePicture()
    {
        var files = App.Choose(false, true, false);
        if (files.Count == 0) return;
        picture = files[0];
        pictureName.Text = Path.GetFileName(picture);
        Update();
    }

    protected override bool Ready => kind == "text" || picture != null;

    protected override void Update()
    {
        if (textGroup == null) return;
        textGroup.Visibility = kind == "text" ? Visibility.Visible : Visibility.Collapsed;
        pictureGroup.Visibility = kind == "text" ? Visibility.Collapsed : Visibility.Visible;
        base.Update();
    }

    protected override void Save()
    {
        var request = new JsonObject { ["op"] = "watermark", ["opacity"] = strength, ["angle"] = diagonal ? 45 : 0, ["tile"] = tile };
        if (kind == "text")
        {
            var words = string.IsNullOrWhiteSpace(text.Text) ? App.T("watermark.textDefault") : text.Text.Trim();
            request["text"] = words;
            request["fontSize"] = size;
            request["color"] = $"#{color.R:x2}{color.G:x2}{color.B:x2}";
            // A picture of the same text, used when the PDF's built-in font can't show it (Tamil).
            var file = App.TempFile("png");
            File.WriteAllBytes(file, EditorPage.TextPicture(words, size * 1.15, color));
            request["image"] = file;
        }
        else
        {
            if (picture == null || PdfRender.EngineReadable(picture, App.WorkDir) is not { } readable)
            {
                App.Show(new Banner(App.T("error.unsupportedImage"), IsError: true));
                return;
            }
            request["image"] = readable;
            // The slider's middle is about 40% of the page's width.
            request["imageWidth"] = size / 150;
        }
        SaveCopy(request);
    }
}

public sealed class PageNumbersPage : PagesTool
{
    static readonly string[] Formats = ["{n}", "{n} / {total}", "- {n} -", "Page {n} of {total}", "custom"];
    static readonly string[] Positions = ["topLeft", "topCenter", "topRight", "bottomLeft", "bottomCenter", "bottomRight"];
    string position = "bottomCenter", format = "{n}";
    readonly TextBox custom = new() { Text = "Page {n}", Padding = new Thickness(4) };
    readonly TextBox start = new() { Text = "1", Width = 90, Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock preview = Ui.Text("", 13, FontWeights.SemiBold);
    readonly StackPanel customGroup;
    double size = 11;

    public PageNumbersPage(AppState app) : base(app, "pageNumbers", app.T("pageNumbers.save"))
    {
        var grid = new UniformGrid { Columns = 3 };
        foreach (var p in Positions)
        {
            var r = new RadioButton { GroupName = "position", Content = new TextBlock { Text = app.T($"pageNumbers.position.{p}"), TextWrapping = TextWrapping.Wrap }, IsChecked = p == position, Margin = new Thickness(0, 0, 6, 8) };
            r.Checked += (_, _) => position = p;
            grid.Children.Add(r);
        }
        Side.Children.Add(Ui.Group(app.T("pageNumbers.position"), grid));
        customGroup = new StackPanel { Children = { custom, Ui.Caption(app.T("pageNumbers.customHint")) } };
        Side.Children.Add(Ui.Group(app.T("pageNumbers.format"),
            Ui.Choices(Formats.Select(f => (f, f == "custom" ? app.T("pageNumbers.custom") : Example(f), (string?)null)), format, v => { format = v; Update(); }),
            customGroup));
        Side.Children.Add(Ui.Group(app.T("pageNumbers.start"), start));
        Side.Children.Add(Ui.Group(app.T("sign.size"), NewSlider(6, 28, size, v => size = v)));
        Side.Children.Add(PagesGroup(app.T("pageNumbers.pagesHint")));
        Side.Children.Add(preview);
        custom.TextChanged += (_, _) => Update();
        start.TextChanged += (_, _) => Update();
        Update();
    }

    int Start => int.TryParse(start.Text, out var n) && n >= 0 ? n : 1;

    string Chosen => format == "custom" ? custom.Text : format;

    string Example(string f)
    {
        var count = Entry is { } e ? (AllPages ? e.Pages : PageRanges.Pages(PagesBox.Text, e.Pages).Count) : 1;
        return f.Replace("{n}", Start.ToString()).Replace("{total}", (Start + Math.Max(count, 1) - 1).ToString());
    }

    /// <summary>Page numbers are written in the PDF's built-in Latin font.</summary>
    bool Latin => Chosen.All(c => c < 256);

    protected override bool Ready => !string.IsNullOrWhiteSpace(Chosen) && Latin && int.TryParse(start.Text, out var n) && n >= 0;

    protected override void Update()
    {
        if (customGroup == null) return;
        customGroup.Visibility = format == "custom" ? Visibility.Visible : Visibility.Collapsed;
        base.Update();
        preview.Text = SaveButton.IsEnabled ? App.T("pageNumbers.preview", ("text", Example(Chosen))) : "";
    }

    protected override void Save() =>
        SaveCopy(new JsonObject { ["op"] = "pageNumbers", ["position"] = position, ["format"] = Chosen, ["start"] = Start, ["fontSize"] = size });
}

public sealed class CropPage : PagesTool
{
    readonly TextBox top = Box(), bottom = Box(), left = Box(), right = Box();
    const double PointsPerMm = 72 / 25.4;

    static TextBox Box() => new() { Text = "10", Width = 110, Padding = new Thickness(4), Margin = new Thickness(0, 2, 10, 8) };

    public CropPage(AppState app) : base(app, "crop", app.T("crop.save"))
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var cells = new[] { ("crop.top", top), ("crop.bottom", bottom), ("crop.left", left), ("crop.right", right) };
        for (var i = 0; i < cells.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cell = new StackPanel { Children = { Ui.Caption(app.T(cells[i].Item1)), cells[i].Item2 } };
            Grid.SetColumn(cell, i % 2);
            Grid.SetRow(cell, i / 2);
            grid.Children.Add(cell);
            cells[i].Item2.TextChanged += (_, _) => Update();
        }
        Side.Children.Add(Ui.Group(app.T("crop.margins"), grid, Ui.Caption(app.T("crop.unit"))));
        Side.Children.Add(PagesGroup());
        Side.Children.Add(Ui.Caption(app.T("crop.note")));
        Update();
    }

    static double Mm(TextBox b) =>
        double.TryParse(b.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 0;

    protected override bool Ready => Mm(top) + Mm(bottom) + Mm(left) + Mm(right) > 0;

    protected override void Save() => SaveCopy(new JsonObject
    {
        ["op"] = "crop",
        ["top"] = Mm(top) * PointsPerMm, ["right"] = Mm(right) * PointsPerMm, ["bottom"] = Mm(bottom) * PointsPerMm, ["left"] = Mm(left) * PointsPerMm,
    });
}

public sealed class ToWordPage : PagesTool
{
    string format = "docx";

    public ToWordPage(AppState app) : base(app, "toWord", app.T("toWord.save"))
    {
        Side.Children.Add(Ui.Group(app.T("toImages.format"), Ui.Choices(
            [("docx", app.T("toWord.docx"), null), ("txt", app.T("toWord.txt"), null)], format, v =>
            {
                format = v;
                if (SaveButton.Content is StackPanel p && p.Children.OfType<TextBlock>().LastOrDefault() is { } label)
                    label.Text = App.T(v == "docx" ? "toWord.save" : "toWord.saveText");
            })));
        Side.Children.Add(PagesGroup());
        Side.Children.Add(Ui.Caption(App.T("toWord.note")));
        Update();
    }

    protected override async void Save()
    {
        if (Entry is not { } e) return;
        var output = App.SaveAs(Naming.Stem(e.Name) + "." + format, e.Path, format);
        if (output == null) return;
        var all = AllPages ? Enumerable.Range(1, Math.Max(e.Pages, 1)).ToList() : PageRanges.Pages(PagesBox.Text, e.Pages);
        // Scanned pages have no text of their own: they're read with text recognition first, where
        // Windows has it.
        List<int> scanned = TextRecognition.Recogniser() != null ? TextRecognition.PagesWithoutText(e.Path, e.Password, all) : [];
        var typed = PagesBox.Text.Trim();
        var temp = App.TempFile("pdf");
        var recognised = false;
        var a = await App.Work(async () =>
        {
            string source = e.Path;
            string? password = e.Password;
            if (scanned.Count > 0)
            {
                try
                {
                    await TextRecognition.SearchableCopy(source, password, scanned, temp);
                    source = temp;
                    password = null;
                    recognised = true;
                }
                catch (EngineException x) when (x.Code == "noTextFound")
                {
                    // Blank pages, or pictures with no words: take what text there is.
                }
            }
            var request = new JsonObject { ["op"] = "exportText", ["path"] = source, ["output"] = output, ["format"] = format };
            if (typed.Length > 0) request["pages"] = typed;
            if (password != null) request["password"] = password;
            return await Engine.RunAsync(request);
        });
        if (a == null) return;
        if (recognised) App.Show(new Banner(App.T("common.saved", ("name", Path.GetFileName(output))), App.T("toWord.readScans"), [output]));
        else App.ShowSaved([output]);
    }
}
