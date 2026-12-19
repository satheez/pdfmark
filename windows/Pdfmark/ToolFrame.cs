using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>The layout every tool shares: its name, the work area, and options with one Save button.</summary>
public class ToolFrame : UserControl
{
    protected readonly AppState App;
    protected readonly string ToolId;
    readonly ContentControl main = new();
    protected readonly StackPanel Side = new();
    protected readonly Button SaveButton;

    protected ToolFrame(AppState app, string tool, string saveTitle)
    {
        App = app;
        ToolId = tool;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

        var left = new DockPanel { Margin = new Thickness(0, 0, 14, 0) };
        var info = app.Files.Find(tool);
        var icon = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(9), Background = Ui.Hex(info?.Color ?? "#E11D48"),
            Child = Ui.Glyph(Ui.ToolGlyph(tool), 16, Brushes.White), Margin = new Thickness(0, 0, 12, 0),
        };
        ((TextBlock)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;
        var names = new StackPanel();
        names.Children.Add(Ui.Text(app.T($"tool.{tool}.title"), 20, FontWeights.SemiBold));
        names.Children.Add(Ui.Text(app.T($"tool.{tool}.about"), 13, secondary: true));
        var head = Ui.Row(icon, names);
        head.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(head, Dock.Top);
        left.Children.Add(head);
        left.Children.Add(Ui.Card(main, 12));
        grid.Children.Add(left);

        var right = new DockPanel();
        SaveButton = Ui.Primary(saveTitle, () => { if (!App.Busy) Save(); });
        SaveButton.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(SaveButton, Dock.Bottom);
        right.Children.Add(SaveButton);
        right.Children.Add(new ScrollViewer { Content = Side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var card = Ui.Card(right);
        Grid.SetColumn(card, 1);
        grid.Children.Add(card);
        Content = grid;
    }

    protected UIElement? Main
    {
        get => main.Content as UIElement;
        set => main.Content = value;
    }

    protected virtual void Save() { }

    /// <summary>Takes the files handed over from the home screen or dropped on the window.</summary>
    protected List<string> TakeIncoming()
    {
        var files = App.Incoming;
        App.Incoming = [];
        return files;
    }
}

/// <summary>A file in a tool's list.</summary>
public sealed class FileEntry : INotifyPropertyChanged
{
    public required string Path { get; init; }
    public bool IsImage { get; init; }
    public int Pages { get; set; }
    public long Bytes { get; set; }
    public string? Password { get; set; }
    public string Name => System.IO.Path.GetFileName(Path);
    string range = "";
    public string Range { get => range; set { range = value; Changed(nameof(Range)); } }
    string? result;
    public string? Result { get => result; set { result = value; Changed(nameof(Result)); } }
    public bool Failed { get; set; }
    ImageSource? thumb;
    public ImageSource? Thumb { get => thumb; set { thumb = value; Changed(nameof(Thumb)); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Makes an entry for a file the tool can use, asking for its password if it has one.
    /// Returns null for the wrong kind of file, or when the person cancels.</summary>
    public static FileEntry? Make(AppState app, string path, bool pdf, bool images)
    {
        var isPdf = SharedFiles.IsPdf(path);
        var isImage = app.Files.IsImage(path);
        if (!((pdf && isPdf) || (images && isImage))) return null;
        var e = new FileEntry { Path = path, IsImage = isImage };
        if (isPdf)
        {
            try
            {
                e.Password = app.Password(path);
                var info = PdfInfo.Read(path, e.Password);
                e.Pages = info.Pages;
                e.Bytes = info.Bytes;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex)
            {
                app.ShowError(ex);
                return null;
            }
        }
        else
        {
            e.Pages = 1;
            e.Bytes = new FileInfo(path).Length;
        }
        _ = LoadThumb(e);
        return e;
    }

    static async Task LoadThumb(FileEntry e) => e.Thumb = await PdfRender.Preview(e.Path, 48, e.Password);
}

/// <summary>The list of files, reorderable with up and down buttons, with buttons to add and clear.</summary>
public sealed class FileListPanel : DockPanel
{
    readonly AppState app;
    readonly bool pdf, images, ranges;
    public ObservableCollection<FileEntry> Entries { get; } = [];
    readonly ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly StackPanel empty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    public event Action? Changed;

    public FileListPanel(AppState app, bool pdf, bool images, bool ranges = false, string? hint = null)
    {
        this.app = app;
        this.pdf = pdf;
        this.images = images;
        this.ranges = ranges;
        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var add = Ui.Soft(app.T("common.add"), () => Add(app.Choose(pdf, images, true)), "\uE710");
        DockPanel.SetDock(add, Dock.Right);
        buttons.Children.Add(add);
        var clear = Ui.Soft(app.T("common.clear"), () => { Entries.Clear(); Changed?.Invoke(); });
        DockPanel.SetDock(clear, Dock.Right);
        buttons.Children.Add(clear);
        if (hint != null) buttons.Children.Add(new TextBlock { Text = hint, FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        DockPanel.SetDock(buttons, Dock.Bottom);
        Children.Add(buttons);

        empty.Children.Add(Ui.Glyph(images && !pdf ? "\uE8B9" : "\uE8A5", 40, Ui.Res("BrandPinkBrush")));
        ((TextBlock)empty.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(new TextBlock { Text = app.T("common.empty"), Opacity = 0.7, Margin = new Thickness(0, 10, 0, 12) });
        var choose = Ui.Primary(pdf && !images ? app.T("common.choosePdf") : app.T("common.add"), () => Add(app.Choose(pdf, images, true)));
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(choose);

        var grid = new Grid();
        grid.Children.Add(list);
        grid.Children.Add(empty);
        Children.Add(grid);
        Entries.CollectionChanged += (_, _) => Refresh();
        Refresh();
    }

    void Refresh()
    {
        empty.Visibility = Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        list.Items.Clear();
        foreach (var e in Entries) list.Items.Add(Row(e));
    }

    UIElement Row(FileEntry e)
    {
        var row = new DockPanel { Margin = new Thickness(2, 4, 2, 4) };
        var thumb = new Image { Width = 40, Height = 52, Stretch = Stretch.Uniform, Source = e.Thumb, Margin = new Thickness(0, 0, 12, 0) };
        e.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(FileEntry.Thumb)) thumb.Source = e.Thumb; };
        row.Children.Add(thumb);
        var actions = Ui.Row(
            Ui.Icon("\uE70E", "↑", () => Move(e, -1)),
            Ui.Icon("\uE70D", "↓", () => Move(e, 1)),
            Ui.Icon("\uE711", app.T("common.remove"), () => { Entries.Remove(e); Changed?.Invoke(); }));
        actions.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        if (ranges && !e.IsImage)
        {
            var box = new TextBox { Width = 110, Text = e.Range, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), ToolTip = app.T("split.rangesHint") };
            box.TextChanged += (_, _) => { e.Range = box.Text; Changed?.Invoke(); };
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
        }
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = e.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var details = (e.IsImage ? "" : (e.Pages == 1 ? app.T("common.onePage") : app.T("common.pages", ("count", e.Pages.ToString()))) + "  ·  ") + Formatting.Bytes(e.Bytes);
        if (e.Password != null) details += "  ·  🔓";
        names.Children.Add(Ui.Caption(details));
        var result = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Text = e.Result ?? "" };
        result.Foreground = e.Failed ? Ui.Res("DangerBrush") : Ui.Res("SuccessBrush");
        e.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName != nameof(FileEntry.Result)) return;
            result.Text = e.Result ?? "";
            result.Foreground = e.Failed ? Ui.Res("DangerBrush") : Ui.Res("SuccessBrush");
        };
        names.Children.Add(result);
        row.Children.Add(names);
        return row;
    }

    void Move(FileEntry e, int by)
    {
        var i = Entries.IndexOf(e);
        var j = i + by;
        if (i < 0 || j < 0 || j >= Entries.Count) return;
        Entries.Move(i, j);
        Changed?.Invoke();
    }

    public void Add(IEnumerable<string> paths, bool single = false)
    {
        var wrong = false;
        foreach (var path in paths)
        {
            if (Entries.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            if (!(SharedFiles.IsPdf(path) && pdf) && !(app.Files.IsImage(path) && images)) { wrong = true; continue; }
            var e = FileEntry.Make(app, path, pdf, images);
            if (e == null) continue;
            if (single) Entries.Clear();
            Entries.Add(e);
            if (single) break;
        }
        if (wrong) app.Show(new Banner(app.T(pdf && !images ? "common.needsPdf" : "common.needsImages"), IsError: true));
        Changed?.Invoke();
    }
}

/// <summary>Small pictures of every page, with chosen pages marked and clicks reported.</summary>
public sealed class PageStrip : ScrollViewer
{
    readonly WrapPanel panel = new() { Margin = new Thickness(6) };
    readonly List<Border> frames = [];

    public PageStrip()
    {
        Content = panel;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
    }

    public async Task Load(string path, string? password, int pages)
    {
        panel.Children.Clear();
        frames.Clear();
        try
        {
            var doc = await PdfRender.Open(path, password);
            for (var i = 0; i < Math.Min((int)doc.PageCount, 500); i++)
            {
                var img = new Image { Height = 140, Stretch = Stretch.Uniform, Source = await PdfRender.Page(doc, i, 200) };
                var frame = new Border { BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Child = img, CornerRadius = new CornerRadius(3) };
                var cell = new StackPanel { Margin = new Thickness(7) };
                cell.Children.Add(frame);
                cell.Children.Add(new TextBlock { Text = (i + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12, Opacity = 0.7 });
                frames.Add(frame);
                panel.Children.Add(cell);
            }
        }
        catch (Exception) { }
    }

    public void Highlight(ICollection<int> pages)
    {
        for (var i = 0; i < frames.Count; i++)
            frames[i].BorderBrush = pages.Contains(i + 1) ? Ui.Res("BrandPinkBrush") : Brushes.Transparent;
    }
}

/// <summary>One PDF a single-file tool works on, with a button to pick another.</summary>
public abstract class SinglePdfTool : ToolFrame
{
    protected FileEntry? Entry;
    readonly ContentControl body = new();

    protected SinglePdfTool(AppState app, string tool, string saveTitle) : base(app, tool, saveTitle)
    {
        Main = body;
        Loaded += (_, _) =>
        {
            var incoming = TakeIncoming().Where(SharedFiles.IsPdf).ToList();
            if (incoming.Count > 0) Pick(incoming[0]); else ShowEmpty();
        };
    }

    void ShowEmpty()
    {
        var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        empty.Children.Add(Ui.Glyph("\uE8A5", 40, Ui.Res("BrandPinkBrush")));
        ((TextBlock)empty.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(new TextBlock { Text = App.T("common.empty"), Opacity = 0.7, Margin = new Thickness(0, 10, 0, 12) });
        var choose = Ui.Primary(App.T("common.choosePdf"), Choose);
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(choose);
        body.Content = empty;
        AllowDrop = true;
    }

    void Choose()
    {
        var files = App.Choose(true, false, false);
        if (files.Count > 0) Pick(files[0]);
    }

    void Pick(string path)
    {
        var e = FileEntry.Make(App, path, true, false);
        if (e == null) { if (Entry == null) ShowEmpty(); return; }
        Entry = e;
        var dock = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var change = Ui.Soft(App.T("common.change"), Choose);
        DockPanel.SetDock(change, Dock.Right);
        head.Children.Add(change);
        head.Children.Add(Ui.Row(Ui.Glyph("\uE8A5", 16, Ui.Res("BrandPinkBrush")),
            new TextBlock { Text = "  " + e.Name, FontWeight = FontWeights.SemiBold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = "   " + (e.Pages == 1 ? App.T("common.onePage") : App.T("common.pages", ("count", e.Pages.ToString()))), Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center }));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(Build(e));
        body.Content = dock;
        Opened(e);
    }

    /// <summary>The tool's work area for this file.</summary>
    protected abstract UIElement Build(FileEntry e);

    /// <summary>Takes an element out of its old parent, so a tool can show it again for another file.</summary>
    protected static T Detach<T>(T element) where T : FrameworkElement
    {
        switch (element.Parent)
        {
            case Panel p: p.Children.Remove(element); break;
            case ContentControl c: c.Content = null; break;
            case Decorator d: d.Child = null; break;
        }
        return element;
    }
    protected virtual void Opened(FileEntry e) { }
}

public static class Keys
{
    public static bool Ctrl => Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
}
