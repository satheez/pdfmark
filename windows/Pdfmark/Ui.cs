using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pdfmark;

/// <summary>Small builders for the pages, which are made in code so the compiler checks them.</summary>
public static class Ui
{
    public static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock Text(string s, double size = 14, FontWeight? weight = null, bool secondary = false, bool wrap = true)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (weight != null) t.FontWeight = weight.Value;
        if (secondary) t.Opacity = 0.7;
        if (!wrap) t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    public static TextBlock Caption(string s) => Text(s, 12, secondary: true);

    public static TextBlock Overline(string s) =>
        new() { Text = s.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.6, Margin = new Thickness(2, 0, 0, 7) };

    public static TextBlock Glyph(string code, double size = 16, Brush? color = null)
    {
        var t = new TextBlock { Text = code, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center };
        if (color != null) t.Foreground = color;
        return t;
    }

    public static Border Card(UIElement child, double padding = 18) => new()
    {
        Style = Style("Card"),
        Padding = new Thickness(padding),
        Margin = new Thickness(0),
        Child = child,
    };

    static StackPanel Content(string text, string? glyph)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph != null) p.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        p.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return p;
    }

    public static Button Primary(string text, Action click)
    {
        var b = new Button { Content = Content(text, null), Style = Style("GradientButton"), HorizontalAlignment = HorizontalAlignment.Stretch };
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Soft(string text, Action click, string? glyph = null)
    {
        var b = new Button { Content = Content(text, glyph), Style = Style("SoftButton"), Margin = new Thickness(0, 0, 6, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Icon(string glyph, string tip, Action click)
    {
        var b = new Button { Content = Glyph(glyph, 13), Style = Style("IconButton"), ToolTip = tip, Margin = new Thickness(2, 0, 2, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A labelled group of options in the side panel.</summary>
    public static StackPanel Group(string title, params UIElement[] children)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        p.Children.Add(Overline(title));
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    /// <summary>Radio choices; the picked value goes to `pick`.</summary>
    public static StackPanel Choices(IEnumerable<(string Value, string Title, string? Note)> options, string selected, Action<string> pick)
    {
        var group = Guid.NewGuid().ToString("N");
        var p = new StackPanel();
        foreach (var (value, title, note) in options)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
            if (note != null) content.Children.Add(new TextBlock { Text = note, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
            var r = new RadioButton { GroupName = group, Content = content, IsChecked = value == selected, Margin = new Thickness(0, 0, 0, 8) };
            r.Checked += (_, _) => pick(value);
            p.Children.Add(r);
        }
        return p;
    }

    public static Brush Hex(string hex)
    {
        try { return (Brush)new BrushConverter().ConvertFromString(hex)!; }
        catch (Exception) { return Res("BrandPinkBrush"); }
    }

    public static string ToolGlyph(string id) => id switch
    {
        "merge" => "\uE8A9",
        "split" => "\uE8C6",
        "organise" => "\uE7C4",
        "compress" => "\uE7B8",
        "sign" => "\uE70F",
        "fill" => "\uE8D2",
        "imagesToPdf" => "\uE8B9",
        "pdfToImages" => "\uE91B",
        "protect" => "\uE72E",
        "batch" => "\uE8B7",
        "annotate" => "\uE7E6",
        "redact" => "\uED1A",
        "watermark" => "\uEB42",
        "pageNumbers" => "\uE8EF",
        "crop" => "\uE7A8",
        "toWord" => "\uE8A5",
        "ocr" => "\uE8D3",
        _ => "\uE8A5",
    };
}
