using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pdfmark;

/// <summary>The start: a drop zone, a tile for each tool, and recent files.</summary>
public sealed class HomePage : UserControl
{
    public HomePage(AppState app)
    {
        var p = new StackPanel { MaxWidth = 1180, Margin = new Thickness(10, 4, 10, 20) };

        // Name, line, privacy.
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/AppIcon.png")), Width = 56, Height = 56, Margin = new Thickness(0, 0, 14, 0) };
        head.Children.Add(logo);
        var privacy = Ui.Row(Ui.Glyph("\uE72E", 14), new TextBlock { Text = app.T("app.privacy"), Opacity = 0.7, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        privacy.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(privacy, Dock.Right);
        head.Children.Add(privacy);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text("Pdfmark", 30, FontWeights.Bold));
        names.Children.Add(Ui.Text(app.T("app.tagline"), 14, secondary: true));
        head.Children.Add(names);
        p.Children.Add(head);

        // Drop zone.
        var drop = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 24) };
        drop.Children.Add(Ui.Glyph("\uE896", 36, Ui.Res("BrandPinkBrush")));
        ((TextBlock)drop.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
        drop.Children.Add(new TextBlock { Text = app.T("home.drop"), FontSize = 19, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 4) });
        drop.Children.Add(new TextBlock { Text = app.T("home.dropHint"), Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        var open = Ui.Primary(app.T("home.open"), () =>
        {
            var files = app.Choose(true, false, false);
            if (files.Count > 0) app.Open(files);
        });
        open.HorizontalAlignment = HorizontalAlignment.Center;
        open.Margin = new Thickness(0, 14, 0, 0);
        drop.Children.Add(open);
        p.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128)),
            Background = new SolidColorBrush(Color.FromArgb(10, 128, 128, 128)),
            Child = drop,
            Margin = new Thickness(0, 0, 0, 22),
        });

        p.Children.Add(Ui.Text(app.T("home.title"), 20, FontWeights.SemiBold));
        var tiles = new WrapPanel { Margin = new Thickness(0, 12, 0, 12) };
        foreach (var tool in app.Files.Tools)
        {
            var t = new StackPanel();
            var icon = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Background = Ui.Hex(tool.Color),
                HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Glyph(Ui.ToolGlyph(tool.Id), 18, Brushes.White),
            };
            ((TextBlock)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;
            t.Children.Add(icon);
            t.Children.Add(new TextBlock { Text = app.T($"tool.{tool.Id}.title"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) });
            t.Children.Add(Ui.Text(app.T($"tool.{tool.Id}.about"), 13, secondary: true));
            var card = new Border { Style = Ui.Style("Card"), Width = 214, Height = 140, Margin = new Thickness(0, 0, 14, 14), Padding = new Thickness(16), Child = t, Cursor = Cursors.Hand };
            var id = tool.Id;
            card.MouseLeftButtonUp += (_, _) => app.Go(id);
            card.MouseEnter += (_, _) => card.BorderBrush = Ui.Res("BrandPinkBrush");
            card.MouseLeave += (_, _) => card.BorderBrush = (Brush)Application.Current.FindResource("CardStrokeColorDefaultBrush");
            tiles.Children.Add(card);
        }
        p.Children.Add(tiles);

        // Recent files.
        var recent = new StackPanel();
        var rhead = new DockPanel();
        if (app.Recent.Count > 0)
        {
            var clear = Ui.Soft(app.T("home.clearRecent"), () => { app.ClearRecent(); app.Go("home"); });
            DockPanel.SetDock(clear, Dock.Right);
            rhead.Children.Add(clear);
        }
        rhead.Children.Add(Ui.Text(app.T("home.recent"), 15, FontWeights.SemiBold));
        recent.Children.Add(rhead);
        if (app.Recent.Count == 0) recent.Children.Add(Ui.Text(app.T("home.noRecent"), 13, secondary: true));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var path in app.Recent)
        {
            var item = new StackPanel { Width = 112, Margin = new Thickness(0, 0, 12, 0), Cursor = Cursors.Hand, ToolTip = path };
            var thumb = new Image { Height = 124, Stretch = Stretch.Uniform };
            item.Children.Add(new Border { Height = 128, Background = new SolidColorBrush(Color.FromArgb(14, 128, 128, 128)), CornerRadius = new CornerRadius(6), Child = thumb });
            item.Children.Add(new TextBlock { Text = Path.GetFileName(path), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) });
            var file = path;
            item.MouseLeftButtonUp += (_, _) => app.Open([file]);
            row.Children.Add(item);
            _ = Load(thumb, file, app.KnownPassword(file));
        }
        recent.Children.Add(new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        p.Children.Add(Ui.Card(recent));

        var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var version = Ui.Caption(app.T("common.version", ("version", Pdfmark.Core.Engine.Version)));
        version.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(version, Dock.Right);
        foot.Children.Add(version);
        foot.Children.Add(Ui.Soft(app.T("home.makeDefault"), () =>
        {
            // Windows only lets people choose their default apps themselves, in Settings.
            try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
            catch (Exception) { app.Show(new Banner(app.T("home.defaultFailed"), IsError: true)); }
        }));
        ((Button)foot.Children[1]).HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(foot);

        Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    static async Task Load(Image target, string path, string? password)
    {
        target.Source = await PdfRender.Preview(path, 96, password);
    }
}
