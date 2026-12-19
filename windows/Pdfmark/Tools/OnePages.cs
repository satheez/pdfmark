using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Pdfmark.Core;

namespace Pdfmark;

// The tools that work on one PDF: Split, PDF to pictures and Password; and Batch.

public sealed class SplitPage : SinglePdfTool
{
    string mode = "ranges";
    readonly TextBox ranges = new() { Padding = new Thickness(4) };
    readonly TextBox every = new() { Text = "2", Width = 80, Padding = new Thickness(4) };
    readonly TextBlock preview = Ui.Text("", 14, FontWeights.SemiBold);
    readonly PageStrip strip = new();
    readonly StackPanel rangeGroup, everyGroup;

    public SplitPage(AppState app) : base(app, "split", app.T("split.save"))
    {
        Side.Children.Add(Ui.Group(app.T("split.mode"), Ui.Choices(
            new[] { "ranges", "every", "each", "extract" }.Select(m => (m, app.T($"split.mode.{m}"), (string?)null)), mode, v => { mode = v; Update(); })));
        rangeGroup = Ui.Group(app.T("split.ranges"), ranges, Ui.Caption(app.T("split.rangesHint")));
        everyGroup = Ui.Group(app.T("split.every"), every);
        Side.Children.Add(rangeGroup);
        Side.Children.Add(everyGroup);
        Side.Children.Add(preview);
        Side.Children.Add(Ui.Caption(app.T("split.folder")));
        ranges.TextChanged += (_, _) => Update();
        every.TextChanged += (_, _) => Update();
        Update();
    }

    protected override UIElement Build(FileEntry e) => Detach(strip);

    protected override async void Opened(FileEntry e)
    {
        Update();
        await strip.Load(e.Path, e.Password, e.Pages);
        Update();
    }

    int Every => int.TryParse(every.Text, out var n) && n > 0 ? n : 0;

    void Update()
    {
        rangeGroup.Visibility = mode is "ranges" or "extract" ? Visibility.Visible : Visibility.Collapsed;
        everyGroup.Visibility = mode == "every" ? Visibility.Visible : Visibility.Collapsed;
        string? text = null;
        if (Entry is { } e)
        {
            switch (mode)
            {
                case "ranges":
                    var r = PageRanges.Ranges(ranges.Text, e.Pages);
                    if (r.Count > 0) text = App.T("split.preview", ("count", r.Count.ToString()));
                    break;
                case "extract":
                    if (PageRanges.Check(ranges.Text, e.Pages) is { } c) text = App.T("split.previewOne", ("pages", c.Pages.ToString()));
                    break;
                case "every":
                    if (Every > 0) text = App.T("split.preview", ("count", ((e.Pages + Every - 1) / Every).ToString()));
                    break;
                default:
                    text = App.T("split.preview", ("count", e.Pages.ToString()));
                    break;
            }
            strip.Highlight(mode is "ranges" or "extract" ? PageRanges.Pages(ranges.Text, e.Pages).ToHashSet() : []);
        }
        preview.Text = text ?? "";
        SaveButton.IsEnabled = text != null;
    }

    protected override async void Save()
    {
        if (Entry is not { } e) return;
        var request = new JsonObject
        {
            ["op"] = "split", ["path"] = e.Path, ["mode"] = mode, ["ranges"] = ranges.Text, ["every"] = Math.Max(Every, 1),
            ["baseName"] = Naming.Stem(e.Name),
        };
        if (e.Password != null) request["password"] = e.Password;
        if (mode == "extract")
        {
            var output = App.SaveAs(Naming.Stem(e.Name) + "-pages.pdf", e.Path);
            if (output == null) return;
            request["output"] = output;
            request["outputDir"] = Path.GetDirectoryName(output);
        }
        else
        {
            var dir = App.ChooseFolder(Path.GetDirectoryName(e.Path));
            if (dir == null) return;
            request["outputDir"] = dir;
        }
        var a = await App.Work(() => Engine.RunAsync(request));
        if (a == null) return;
        var paths = a["outputs"]!.AsArray().Select(o => o!["path"]!.GetValue<string>()).ToList();
        App.ShowSaved(paths, a.Bool("passwordRemoved"));
    }
}

public sealed class ToImagesPage : SinglePdfTool
{
    bool jpeg;
    int dpi = 150;
    readonly TextBox pages = new() { Padding = new Thickness(4) };
    readonly PageStrip strip = new();

    public ToImagesPage(AppState app) : base(app, "pdfToImages", app.T("toImages.save"))
    {
        Side.Children.Add(Ui.Group(app.T("toImages.format"), Ui.Choices(
            [("png", app.T("toImages.png"), null), ("jpeg", app.T("toImages.jpeg"), null)], "png", v => jpeg = v == "jpeg")));
        Side.Children.Add(Ui.Group(app.T("toImages.dpi"), Ui.Choices(
            app.Files.DpiChoices.Select(d => (d.ToString(), app.T("toImages.dpiValue", ("dpi", d.ToString())), (string?)null)), "150", v => dpi = int.Parse(v))));
        Side.Children.Add(Ui.Group(app.T("toImages.pages"), pages, Ui.Caption(app.T("split.rangesHint"))));
        pages.TextChanged += (_, _) => Update();
        SaveButton.IsEnabled = false;
    }

    protected override UIElement Build(FileEntry e) => Detach(strip);

    protected override async void Opened(FileEntry e)
    {
        Update();
        await strip.Load(e.Path, e.Password, e.Pages);
        Update();
    }

    List<int> Chosen(FileEntry e) =>
        string.IsNullOrWhiteSpace(pages.Text) ? Enumerable.Range(1, Math.Max(e.Pages, 1)).ToList() : PageRanges.Pages(pages.Text, e.Pages);

    void Update()
    {
        if (Entry is not { } e) { SaveButton.IsEnabled = false; return; }
        var chosen = Chosen(e);
        strip.Highlight(string.IsNullOrWhiteSpace(pages.Text) ? [] : chosen.ToHashSet());
        SaveButton.IsEnabled = chosen.Count > 0;
    }

    protected override async void Save()
    {
        if (Entry is not { } e) return;
        var dir = App.ChooseFolder(Path.GetDirectoryName(e.Path));
        if (dir == null) return;
        var numbers = Chosen(e);
        var saved = await App.Work(async () =>
        {
            var doc = await PdfRender.Open(e.Path, e.Password);
            var info = PdfInfo.Read(e.Path, e.Password);
            var existing = Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var output = new List<string>();
            foreach (var n in numbers)
            {
                var widthPt = n - 1 < info.Sizes.Count ? info.Sizes[n - 1].Width : 595;
                var img = await PdfRender.Page(doc, n - 1, widthPt * dpi / 72.0);
                var name = Naming.OutputName(e.Name, $" page {n}", jpeg ? "jpg" : "png", existing, ExistingPolicy.Number);
                if (name == null) continue;
                existing.Add(name);
                var path = Path.Combine(dir, name);
                PdfRender.Save(img, path, jpeg, dpi);
                output.Add(path);
            }
            return output;
        });
        if (saved != null) App.ShowSaved(saved);
    }
}

public sealed class ProtectPage : SinglePdfTool
{
    readonly PasswordBox password = new() { Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 8) };
    readonly PasswordBox again = new() { Padding = new Thickness(4) };
    readonly TextBlock mismatch;
    readonly StackPanel addGroup, removeGroup;
    readonly PageStrip strip = new();

    public ProtectPage(AppState app) : base(app, "protect", app.T("protect.save"))
    {
        mismatch = new TextBlock { Text = app.T("protect.mismatch"), Foreground = Ui.Res("DangerBrush"), FontSize = 12, Visibility = Visibility.Collapsed };
        addGroup = Ui.Group(app.T("protect.add"), Ui.Caption(app.T("protect.new")), password, Ui.Caption(app.T("protect.confirm")), again, mismatch,
            new TextBlock { Text = app.T("protect.warning"), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        removeGroup = Ui.Group(app.T("protect.remove"));
        Side.Children.Add(addGroup);
        Side.Children.Add(removeGroup);
        password.PasswordChanged += (_, _) => Update();
        again.PasswordChanged += (_, _) => Update();
        Update();
    }

    bool Locked => Entry?.Password != null;

    protected override UIElement Build(FileEntry e) => Detach(strip);

    protected override async void Opened(FileEntry e)
    {
        Update();
        await strip.Load(e.Path, e.Password, e.Pages);
    }

    void Update()
    {
        addGroup.Visibility = Locked ? Visibility.Collapsed : Visibility.Visible;
        removeGroup.Visibility = Locked ? Visibility.Visible : Visibility.Collapsed;
        if (removeGroup.Children.Count == 1 && Entry != null)
            removeGroup.Children.Add(Ui.Text(App.T("common.locked", ("name", Entry.Name)), 13));
        mismatch.Visibility = again.Password.Length > 0 && again.Password != password.Password ? Visibility.Visible : Visibility.Collapsed;
        ((StackPanel)SaveButton.Content).Children.OfType<TextBlock>().Last().Text = App.T(Locked ? "protect.saveUnlocked" : "protect.save");
        SaveButton.IsEnabled = Entry != null && (Locked || (password.Password.Length > 0 && password.Password == again.Password));
    }

    protected override async void Save()
    {
        if (Entry is not { } e) return;
        var suffix = Locked ? App.Files.UnlockedSuffix : App.Files.Find("protect")?.Suffix ?? "-locked";
        var output = App.SaveAs(Naming.Stem(e.Name) + suffix + ".pdf", e.Path);
        if (output == null) return;
        var request = new JsonObject { ["path"] = e.Path, ["output"] = output };
        if (Locked)
        {
            request["op"] = "unprotect";
            request["password"] = e.Password;
        }
        else
        {
            request["op"] = "protect";
            request["userPassword"] = password.Password;
        }
        var a = await App.Work(() => Engine.RunAsync(request));
        if (a == null) return;
        password.Password = "";
        again.Password = "";
        App.ShowSaved([output]);
    }
}

public sealed class BatchPage : ToolFrame
{
    string? folder;
    string action = "compress", preset = "medium";
    readonly CheckBox subfolders;
    readonly PasswordBox password = new() { Padding = new Thickness(4) };
    readonly TextBlock folderText = Ui.Text("", 14, wrap: false);
    readonly TextBlock found = Ui.Text("", 16, FontWeights.SemiBold);
    readonly ListBox results = new() { BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly StackPanel presetGroup, passwordGroup;
    List<string> files = [];

    public BatchPage(AppState app) : base(app, "batch", app.T("batch.run"))
    {
        subfolders = new CheckBox { Content = app.T("batch.subfolders"), Margin = new Thickness(0, 10, 0, 10) };
        subfolders.Click += (_, _) => Scan();
        var choose = Ui.Soft(app.T("batch.choose"), () => { folder = App.ChooseFolder(); Scan(); }, "\uE8B7");
        var top = new DockPanel();
        DockPanel.SetDock(choose, Dock.Right);
        top.Children.Add(choose);
        folderText.Text = app.T("batch.choose");
        folderText.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(folderText);
        var main = new DockPanel();
        var head = new StackPanel();
        head.Children.Add(top);
        head.Children.Add(subfolders);
        head.Children.Add(found);
        DockPanel.SetDock(head, Dock.Top);
        main.Children.Add(head);
        main.Children.Add(results);
        Main = main;

        Side.Children.Add(Ui.Group(app.T("batch.action"), Ui.Choices(
            [("compress", app.T("tool.compress.title"), null), ("protect", app.T("protect.add"), null), ("toImages", app.T("tool.pdfToImages.title"), null)],
            action, v => { action = v; Update(); })));
        presetGroup = Ui.Group(app.T("compress.level"), Ui.Choices(new[] { "high", "medium", "small" }.Select(p => (p, app.T($"compress.{p}"), (string?)null)), preset, v => preset = v));
        passwordGroup = Ui.Group(app.T("protect.new"), password, Ui.Caption(app.T("protect.warning")));
        Side.Children.Add(presetGroup);
        Side.Children.Add(passwordGroup);
        Side.Children.Add(Ui.Caption(app.T("batch.output", ("folder", app.T("batch.outputFolder")))));
        password.PasswordChanged += (_, _) => Update();
        Update();
    }

    void Scan()
    {
        if (folder == null) return;
        folderText.Text = folder;
        var skip = Path.DirectorySeparatorChar + App.T("batch.outputFolder") + Path.DirectorySeparatorChar;
        files = Directory.EnumerateFiles(folder, "*.pdf", subfolders.IsChecked == true ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(f => !f.Contains(skip, StringComparison.OrdinalIgnoreCase)).Order().ToList();
        found.Text = App.T("batch.found", ("count", files.Count.ToString()));
        results.Items.Clear();
        Update();
    }

    void Update()
    {
        presetGroup.Visibility = action == "compress" ? Visibility.Visible : Visibility.Collapsed;
        passwordGroup.Visibility = action == "protect" ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = files.Count > 0 && (action != "protect" || password.Password.Length > 0);
    }

    void Result(string name, string text, bool ok)
    {
        var row = new DockPanel { Margin = new Thickness(2) };
        var r = new TextBlock { Text = text, FontSize = 12, Foreground = ok ? Ui.Res("SuccessBrush") : Ui.Res("DangerBrush") };
        DockPanel.SetDock(r, Dock.Right);
        row.Children.Add(r);
        row.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        results.Items.Add(row);
    }

    protected override async void Save()
    {
        if (folder == null) return;
        var outDir = Path.Combine(folder, App.T("batch.outputFolder"));
        Directory.CreateDirectory(outDir);
        results.Items.Clear();
        int ok = 0, failed = 0;
        var pw = password.Password;
        await App.Work(async () =>
        {
            foreach (var file in files)
            {
                var name = Path.GetFileName(file);
                try
                {
                    var info = PdfInfo.Read(file);
                    if (info.NeedsPassword) { Result(name, App.T("batch.skippedLocked"), false); failed++; continue; }
                    var existing = Directory.GetFiles(outDir).Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (action == "toImages")
                    {
                        var doc = await PdfRender.Open(file, null);
                        for (var i = 0; i < info.Pages; i++)
                        {
                            var img = await PdfRender.Page(doc, i, info.Sizes[i].Width * 150 / 72.0);
                            var n = Naming.OutputName(name, $" page {i + 1}", "png", existing, ExistingPolicy.Number);
                            if (n == null) continue;
                            existing.Add(n);
                            PdfRender.Save(img, Path.Combine(outDir, n), false, 150);
                        }
                        Result(name, App.T("common.pages", ("count", info.Pages.ToString())), true);
                    }
                    else
                    {
                        var suffix = App.Files.Find(action == "compress" ? "compress" : "protect")?.Suffix ?? "";
                        var n = Naming.OutputName(name, suffix, "pdf", existing, ExistingPolicy.Number);
                        if (n == null) continue;
                        var request = new JsonObject { ["op"] = action, ["path"] = file, ["output"] = Path.Combine(outDir, n) };
                        if (action == "compress") request["preset"] = preset; else request["userPassword"] = pw;
                        var a = await Engine.RunAsync(request);
                        Result(name, action == "compress"
                            ? App.T("compress.result", ("before", Formatting.Bytes(a.Long("inputBytes"))), ("after", Formatting.Bytes(a.Long("bytes"))))
                            : App.T("common.done"), true);
                    }
                    ok++;
                }
                catch (Exception ex)
                {
                    Result(name, App.Strings.Error(ex), false);
                    failed++;
                }
            }
            return true;
        });
        App.Show(new Banner(App.T("batch.done", ("ok", ok.ToString()), ("failed", failed.ToString())), Reveal: [outDir], IsError: failed > 0 && ok == 0));
    }
}
