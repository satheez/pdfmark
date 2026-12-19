using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>One page in the new order.</summary>
public sealed class OrgPage
{
    public Guid Id { get; } = Guid.NewGuid();
    public int? Source;
    public int Page;
    public int Rotate;
    public ImageSource? Thumb;
    public double Width = 595.28, Height = 841.89;
}

public sealed class OrganisePage : SinglePdfTool
{
    readonly List<FileEntry> sources = [];
    readonly List<OrgPage> pages = [];
    readonly HashSet<Guid> selection = [];
    readonly WrapPanel grid = new() { Margin = new Thickness(6) };
    readonly TextBlock count = Ui.Text("", 18, FontWeights.SemiBold);
    readonly TextBlock selected = new() { Foreground = Ui.Res("BrandPinkBrush") };
    readonly CheckBox replace;
    Guid? dragging;
    Point dragStart;

    public OrganisePage(AppState app) : base(app, "organise", app.T("organise.save"))
    {
        Side.Children.Add(Ui.Caption(app.T("organise.hint")));
        Side.Children.Add(new Border { Height = 12 });
        Side.Children.Add(count);
        Side.Children.Add(selected);
        replace = new CheckBox { Content = app.T("common.replaceOriginal"), Margin = new Thickness(0, 16, 0, 4) };
        var warning = new TextBlock { Text = app.T("common.replaceWarning"), FontSize = 12, Foreground = Ui.Res("BrandOrangeBrush"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        replace.Click += (_, _) => warning.Visibility = replace.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Side.Children.Add(replace);
        Side.Children.Add(warning);
        SaveButton.IsEnabled = false;
    }

    protected override UIElement Build(FileEntry e)
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        bar.Children.Add(Ui.Soft(App.T("organise.rotateLeft"), () => Rotate(-90), "\uE7AD"));
        bar.Children.Add(Ui.Soft(App.T("organise.rotateRight"), () => Rotate(90), "\uE7AD"));
        bar.Children.Add(Ui.Soft(App.T("organise.duplicate"), Duplicate, "\uE8C8"));
        bar.Children.Add(Ui.Soft(App.T("organise.delete"), Delete, "\uE74D"));
        bar.Children.Add(Ui.Soft(App.T("organise.blank"), AddBlank, "\uE710"));
        bar.Children.Add(Ui.Soft(App.T("organise.insert"), Insert, "\uE8A5"));
        bar.Children.Add(Ui.Soft(App.T("organise.selectAll"), () => { foreach (var p in pages) selection.Add(p.Id); Draw(); }));
        bar.Children.Add(Ui.Soft(App.T("organise.reset"), async () => await Reset()));
        foreach (var b in bar.Children.OfType<Button>()) b.Margin = new Thickness(0, 0, 6, 6);
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(new ScrollViewer { Content = Detach(grid), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return dock;
    }

    protected override async void Opened(FileEntry e)
    {
        sources.Clear();
        pages.Clear();
        selection.Clear();
        await AddSource(e);
    }

    async Task Reset()
    {
        var first = sources.FirstOrDefault();
        sources.Clear();
        pages.Clear();
        selection.Clear();
        if (first != null) await AddSource(first);
    }

    async Task AddSource(FileEntry e)
    {
        var index = sources.Count;
        sources.Add(e);
        try
        {
            var info = PdfInfo.Read(e.Path, e.Password);
            var doc = await PdfRender.Open(e.Path, e.Password);
            for (var i = 0; i < Math.Min(info.Pages, 1000); i++)
            {
                var (w, h, _) = i < info.Sizes.Count ? info.Sizes[i] : (595, 842, 0);
                pages.Add(new OrgPage { Source = index, Page = i + 1, Thumb = await PdfRender.Page(doc, i, 240), Width = w, Height = h });
            }
        }
        catch (Exception ex) { App.ShowError(ex); }
        Draw();
    }

    void Draw()
    {
        grid.Children.Clear();
        for (var i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            var isSel = selection.Contains(p.Id);
            UIElement picture;
            if (p.Source != null && p.Thumb != null)
            {
                picture = new Image
                {
                    Source = p.Thumb, Stretch = Stretch.Uniform, MaxWidth = 120, MaxHeight = 150,
                    LayoutTransform = new RotateTransform(p.Rotate),
                };
            }
            else
            {
                var ratio = p.Width / Math.Max(p.Height, 1);
                picture = new Border
                {
                    Background = Brushes.White, Width = ratio > 1 ? 120 : 150 * ratio, Height = ratio > 1 ? 120 / ratio : 150,
                    Child = new TextBlock { Text = App.T("organise.blankLabel"), Foreground = Brushes.Gray, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
            }
            var frame = new Border
            {
                Width = 140, Height = 170, Padding = new Thickness(6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2),
                BorderBrush = isSel ? Ui.Res("BrandPinkBrush") : Brushes.Transparent,
                Background = isSel ? Ui.Res("BrandSoftBrush") : Brushes.Transparent,
                Child = new Grid { Children = { picture } },
            };
            ((FrameworkElement)picture).HorizontalAlignment = HorizontalAlignment.Center;
            ((FrameworkElement)picture).VerticalAlignment = VerticalAlignment.Center;
            var cell = new StackPanel { Margin = new Thickness(6), Tag = p.Id, AllowDrop = true, Background = Brushes.Transparent };
            cell.Children.Add(frame);
            cell.Children.Add(new TextBlock { Text = (i + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12, Foreground = isSel ? Ui.Res("BrandPinkBrush") : null, Opacity = isSel ? 1 : 0.7 });
            var id = p.Id;
            cell.MouseLeftButtonDown += (_, e) => { dragging = id; dragStart = e.GetPosition(grid); };
            cell.MouseLeftButtonUp += (_, _) =>
            {
                if (dragging != id) return;
                dragging = null;
                if (Keys.Ctrl || selection.Contains(id)) { if (!selection.Remove(id)) selection.Add(id); }
                else { selection.Clear(); selection.Add(id); }
                Draw();
            };
            cell.MouseMove += (_, e) =>
            {
                if (dragging != id || e.LeftButton != MouseButtonState.Pressed) return;
                var d = e.GetPosition(grid) - dragStart;
                if (Math.Abs(d.X) < 8 && Math.Abs(d.Y) < 8) return;
                dragging = null;
                DragDrop.DoDragDrop(cell, new DataObject("pdfmark-page", id.ToString()), DragDropEffects.Move);
            };
            cell.Drop += (_, e) =>
            {
                if (e.Data.GetData("pdfmark-page") is string s && Guid.TryParse(s, out var from)) { Move(from, id); e.Handled = true; }
            };
            grid.Children.Add(cell);
        }
        count.Text = App.T("common.pages", ("count", pages.Count.ToString()));
        selected.Text = selection.Count > 0 ? App.T("organise.selected", ("count", selection.Count.ToString())) : "";
        SaveButton.IsEnabled = pages.Count > 0;
    }

    void Move(Guid id, Guid before)
    {
        if (id == before) return;
        var from = pages.FindIndex(p => p.Id == id);
        if (from < 0) return;
        var page = pages[from];
        pages.RemoveAt(from);
        var to = pages.FindIndex(p => p.Id == before);
        pages.Insert(to < 0 ? pages.Count : to, page);
        Draw();
    }

    void Rotate(int degrees)
    {
        foreach (var p in pages.Where(p => selection.Contains(p.Id))) p.Rotate = ((p.Rotate + degrees) % 360 + 360) % 360;
        Draw();
    }

    void Delete()
    {
        pages.RemoveAll(p => selection.Contains(p.Id));
        selection.Clear();
        Draw();
    }

    void Duplicate()
    {
        var copy = new List<OrgPage>();
        foreach (var p in pages)
        {
            copy.Add(p);
            if (selection.Contains(p.Id)) copy.Add(new OrgPage { Source = p.Source, Page = p.Page, Rotate = p.Rotate, Thumb = p.Thumb, Width = p.Width, Height = p.Height });
        }
        pages.Clear();
        pages.AddRange(copy);
        Draw();
    }

    void AddBlank()
    {
        var first = pages.FirstOrDefault();
        var blank = new OrgPage { Width = first?.Width ?? 595.28, Height = first?.Height ?? 841.89 };
        var last = pages.FindLastIndex(p => selection.Contains(p.Id));
        if (last >= 0) pages.Insert(last + 1, blank); else pages.Add(blank);
        Draw();
    }

    async void Insert()
    {
        var files = App.Choose(true, false, false);
        if (files.Count == 0) return;
        var e = FileEntry.Make(App, files[0], true, false);
        if (e != null) await AddSource(e);
    }

    protected override async void Save()
    {
        if (Entry is not { } e) return;
        var replaceOriginal = replace.IsChecked == true;
        var output = replaceOriginal ? e.Path : App.SaveAs(App.SuggestedName(e.Path, "organise"), e.Path);
        if (output == null) return;
        var list = new JsonArray();
        foreach (var p in pages)
        {
            list.Add(p.Source is { } s
                ? new JsonObject { ["source"] = s, ["page"] = p.Page, ["rotate"] = p.Rotate }
                : new JsonObject { ["blank"] = true, ["width"] = p.Width, ["height"] = p.Height });
        }
        var src = new JsonArray();
        foreach (var s in sources)
        {
            var o = new JsonObject { ["path"] = s.Path, ["kind"] = "pdf" };
            if (s.Password != null) o["password"] = s.Password;
            src.Add(o);
        }
        var a = await App.Work(() => Engine.RunAsync(new JsonObject
        {
            ["op"] = "organise", ["sources"] = src, ["pages"] = list, ["output"] = output, ["replaceOriginal"] = replaceOriginal,
        }));
        if (a != null) App.ShowSaved([output], a.Bool("passwordRemoved"));
    }
}
