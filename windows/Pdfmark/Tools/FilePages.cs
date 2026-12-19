using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Pdfmark.Core;

namespace Pdfmark;

// The tools that work on a list of files: Merge, Compress and Pictures to PDF.

/// <summary>Page size, orientation and margin for pictures turned into pages.</summary>
public sealed class ImageLayout
{
    public string PageSize = "a4", Orientation = "auto", Margin = "small";

    public JsonObject Json(AppState app) => new()
    {
        ["pageSize"] = PageSize,
        ["orientation"] = Orientation,
        ["margin"] = app.Files.Margins.TryGetValue(Margin, out var m) ? m : 24,
    };

    public IEnumerable<UIElement> Options(AppState app)
    {
        yield return Ui.Group(app.T("images.pageSize"), Ui.Choices(
            [("a4", app.T("images.a4"), null), ("letter", app.T("images.letter"), null), ("fit", app.T("images.fit"), null)],
            PageSize, v => PageSize = v));
        yield return Ui.Group(app.T("images.orientation"), Ui.Choices(
            [("auto", app.T("images.auto"), null), ("portrait", app.T("images.portrait"), null), ("landscape", app.T("images.landscape"), null)],
            Orientation, v => Orientation = v));
        yield return Ui.Group(app.T("images.margin"), Ui.Choices(
            [("none", app.T("images.margin.none"), null), ("small", app.T("images.margin.small"), null), ("large", app.T("images.margin.large"), null)],
            Margin, v => Margin = v));
    }
}

public sealed class MergePage : ToolFrame
{
    readonly FileListPanel list;
    readonly ImageLayout layout = new();
    readonly TextBlock total = Ui.Text("", 18, FontWeights.SemiBold);

    public MergePage(AppState app) : base(app, "merge", app.T("merge.save"))
    {
        list = new FileListPanel(app, true, true, ranges: true, hint: app.T("merge.hint"));
        Main = list;
        Side.Children.Add(Ui.Group(app.T("merge.pages"), total, Ui.Caption(app.T("split.rangesHint"))));
        foreach (var o in layout.Options(app)) Side.Children.Add(o);
        list.Changed += Update;
        Loaded += (_, _) => list.Add(TakeIncoming());
        Update();
    }

    void Update()
    {
        var count = list.Entries.Sum(e => e.IsImage || string.IsNullOrWhiteSpace(e.Range) ? e.Pages : PageRanges.Check(e.Range, e.Pages)?.Pages ?? 0);
        total.Text = App.T("merge.total", ("count", count.ToString()));
        SaveButton.IsEnabled = list.Entries.Count > 0;
    }

    protected override async void Save()
    {
        var entries = list.Entries.ToList();
        foreach (var e in entries.Where(e => !e.IsImage && !string.IsNullOrWhiteSpace(e.Range)))
        {
            if (PageRanges.Check(e.Range, e.Pages) == null)
            {
                App.Show(new Banner(App.T("error.badPages") + " (" + e.Name + ")", IsError: true));
                return;
            }
        }
        if (entries.Count == 0) return;
        var output = App.SaveAs(App.Files.MergedName + ".pdf", entries[0].Path);
        if (output == null) return;
        var inputs = new JsonArray();
        foreach (var e in entries)
        {
            if (e.IsImage)
            {
                var readable = PdfRender.EngineReadable(e.Path, App.WorkDir);
                if (readable == null) { App.Show(new Banner(App.T("error.unsupportedImage") + " (" + e.Name + ")", IsError: true)); return; }
                inputs.Add(new JsonObject { ["path"] = readable, ["kind"] = "image" });
            }
            else
            {
                var input = new JsonObject { ["path"] = e.Path, ["kind"] = "pdf" };
                if (e.Password != null) input["password"] = e.Password;
                if (!string.IsNullOrWhiteSpace(e.Range)) input["pages"] = e.Range;
                inputs.Add(input);
            }
        }
        var a = await App.Work(() => Engine.RunAsync(new JsonObject { ["op"] = "merge", ["inputs"] = inputs, ["output"] = output, ["layout"] = layout.Json(App) }));
        if (a != null) App.ShowSaved([output], a.Bool("passwordRemoved"));
    }
}

public sealed class ImagesPage : ToolFrame
{
    readonly FileListPanel list;
    readonly ImageLayout layout = new();

    public ImagesPage(AppState app) : base(app, "imagesToPdf", app.T("images.save"))
    {
        list = new FileListPanel(app, false, true, hint: app.T("images.hint"));
        Main = list;
        foreach (var o in layout.Options(app)) Side.Children.Add(o);
        list.Changed += () => SaveButton.IsEnabled = list.Entries.Count > 0;
        SaveButton.IsEnabled = false;
        Loaded += (_, _) => list.Add(TakeIncoming());
    }

    protected override async void Save()
    {
        var entries = list.Entries.ToList();
        if (entries.Count == 0) return;
        var output = App.SaveAs(Naming.Stem(entries[0].Name) + ".pdf", entries[0].Path);
        if (output == null) return;
        var paths = new JsonArray();
        foreach (var e in entries)
        {
            var readable = PdfRender.EngineReadable(e.Path, App.WorkDir);
            if (readable == null) { App.Show(new Banner(App.T("error.unsupportedImage") + " (" + e.Name + ")", IsError: true)); return; }
            paths.Add(readable);
        }
        var a = await App.Work(() => Engine.RunAsync(new JsonObject { ["op"] = "imagesToPdf", ["images"] = paths, ["output"] = output, ["layout"] = layout.Json(App) }));
        if (a != null) App.ShowSaved([output]);
    }
}

public sealed class CompressPage : ToolFrame
{
    readonly FileListPanel list;
    string preset = "medium";
    readonly CheckBox useTarget;
    readonly TextBox targetMb = new() { Text = "2", Width = 70, Margin = new Thickness(0, 0, 6, 0) };

    public CompressPage(AppState app) : base(app, "compress", app.T("compress.save"))
    {
        list = new FileListPanel(app, true, false);
        Main = list;
        Side.Children.Add(Ui.Group(app.T("compress.level"), Ui.Choices(
            new[] { "high", "medium", "small" }.Select(p => (p, app.T($"compress.{p}"), (string?)app.T($"compress.{p}Hint"))), preset, v => preset = v)));
        useTarget = new CheckBox { Content = Ui.Row(targetMb, new TextBlock { Text = app.T("compress.targetMb"), VerticalAlignment = VerticalAlignment.Center }) };
        Side.Children.Add(Ui.Group(app.T("compress.target"), useTarget, Ui.Caption(app.T("compress.targetHint"))));
        Side.Children.Add(Ui.Caption(app.T("compress.textOnly")));
        list.Changed += () => SaveButton.IsEnabled = list.Entries.Count > 0;
        SaveButton.IsEnabled = false;
        Loaded += (_, _) => list.Add(TakeIncoming());
    }

    /// <summary>Saves each file next to its original as "Name-compressed.pdf" (numbered if that exists).</summary>
    protected override async void Save()
    {
        long? target = null;
        if (useTarget.IsChecked == true && double.TryParse(targetMb.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var mb) && mb > 0)
            target = (long)(mb * 1_000_000);
        var saved = new List<string>();
        var unlocked = false;
        await App.Work(async () =>
        {
            foreach (var e in list.Entries.ToList())
            {
                var dir = Path.GetDirectoryName(e.Path)!;
                var name = Naming.OutputName(e.Name, App.Files.Find("compress")?.Suffix ?? "-compressed", "pdf",
                    Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>(), ExistingPolicy.Number);
                if (name == null) continue;
                var output = Path.Combine(dir, name);
                var request = new JsonObject { ["op"] = "compress", ["path"] = e.Path, ["output"] = output, ["preset"] = preset };
                if (e.Password != null) request["password"] = e.Password;
                if (target != null) request["targetBytes"] = target.Value;
                try
                {
                    var a = await Engine.RunAsync(request);
                    long before = a.Long("inputBytes"), after = a.Long("bytes");
                    var line = after < before
                        ? App.T("compress.result", ("before", Formatting.Bytes(before)), ("after", Formatting.Bytes(after))) + " · " + App.T("compress.saved", ("percent", Formatting.Saved(before, after)))
                        : App.T("compress.notSmaller");
                    var fits = a.Bool("fits");
                    if (target != null && !fits) line = App.T("compress.missedTarget", ("target", Formatting.Bytes(target.Value)), ("size", Formatting.Bytes(after)));
                    e.Failed = target != null && !fits;
                    e.Result = line;
                    unlocked |= a.Bool("passwordRemoved");
                    saved.Add(output);
                }
                catch (Exception ex)
                {
                    e.Failed = true;
                    e.Result = App.Strings.Error(ex);
                }
            }
            return true;
        });
        App.ShowSaved(saved, unlocked);
    }
}
