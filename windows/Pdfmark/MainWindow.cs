using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pdfmark;

/// <summary>The one window: a bar with the way back and the language, then the home screen, a tool or the
/// reader, with a busy bar and a message at the bottom.</summary>
public sealed class MainWindow : Window
{
    readonly AppState app;
    readonly ContentControl host = new();
    readonly ProgressBar busy = new() { IsIndeterminate = true, Height = 4, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top };
    readonly Border banner = new() { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 22) };
    readonly StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 10, 16, 0) };
    System.Windows.Threading.DispatcherTimer? bannerTimer;

    public MainWindow(AppState app)
    {
        this.app = app;
        app.Owner = this;
        Title = "Pdfmark";
        Width = 1280;
        Height = 840;
        MinWidth = 1000;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/AppIcon.png"));
        AllowDrop = true;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.Children.Add(bar);
        Grid.SetRow(host, 1);
        host.Margin = new Thickness(16, 10, 16, 16);
        root.Children.Add(host);
        Grid.SetRow(busy, 1);
        root.Children.Add(busy);
        Grid.SetRow(banner, 1);
        root.Children.Add(banner);
        Content = root;

        app.ScreenChanged += Show;
        app.BannerChanged += ShowBanner;
        app.BusyChanged += b => busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) app.Open(files.ToList());
        };
        Show();
    }

    void Show()
    {
        bar.Children.Clear();
        if (app.Screen != "home") bar.Children.Add(Ui.Soft(app.T("common.back"), () => app.Go("home"), "\uE72B"));
        var title = app.Screen switch
        {
            "home" => "Pdfmark",
            "viewer" => Path.GetFileName(app.ViewerFile ?? ""),
            _ => app.T($"tool.{app.Screen}.title"),
        };
        Title = app.Screen == "home" ? "Pdfmark" : title + " · Pdfmark";
        bar.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        var lang = new ComboBox { Width = 120, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        lang.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        lang.Items.Add(new ComboBoxItem { Content = "தமிழ்", Tag = "ta" });
        lang.SelectedIndex = app.Language == "ta" ? 1 : 0;
        lang.SelectionChanged += (_, _) =>
        {
            if (lang.SelectedItem is ComboBoxItem i && i.Tag is string code && code != app.Language) app.Language = code;
        };
        bar.Children.Add(new TextBlock { Text = "\uE774", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 6, 0), Opacity = 0.7 });
        lang.Margin = new Thickness(0);
        bar.Children.Add(lang);

        host.Content = app.Screen switch
        {
            "home" => new HomePage(app),
            "viewer" => new ViewerPage(app, app.ViewerFile ?? ""),
            "merge" => new MergePage(app),
            "split" => new SplitPage(app),
            "organise" => new OrganisePage(app),
            "compress" => new CompressPage(app),
            "sign" or "fill" or "annotate" or "redact" => new EditorPage(app, app.Screen),
            "watermark" => new WatermarkPage(app),
            "pageNumbers" => new PageNumbersPage(app),
            "crop" => new CropPage(app),
            "toWord" => new ToWordPage(app),
            "ocr" => new OcrPage(app),
            "imagesToPdf" => new ImagesPage(app),
            "pdfToImages" => new ToImagesPage(app),
            "protect" => new ProtectPage(app),
            "batch" => new BatchPage(app),
            _ => new HomePage(app),
        };
    }

    void ShowBanner(Banner? b)
    {
        bannerTimer?.Stop();
        if (b == null)
        {
            banner.Visibility = Visibility.Collapsed;
            return;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Glyph(b.IsError ? "\uE7BA" : "\uE930", 18, b.IsError ? Ui.Res("DangerBrush") : Ui.Res("SuccessBrush")));
        var texts = new StackPanel { Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520 };
        texts.Children.Add(new TextBlock { Text = b.Text, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (b.Note != null) texts.Children.Add(Ui.Caption(b.Note));
        row.Children.Add(texts);
        if (b.Reveal is { Count: > 0 } reveal)
        {
            if (reveal.Count == 1 && Pdfmark.Core.SharedFiles.IsPdf(reveal[0]))
                row.Children.Add(Ui.Soft(app.T("common.open"), () => app.Open([reveal[0]])));
            row.Children.Add(Ui.Soft(app.T("common.reveal"), () =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{reveal[0]}\"") { UseShellExecute = true });
                }
                catch (Exception) { }
            }));
        }
        row.Children.Add(Ui.Icon("\uE711", app.T("common.done"), () => banner.Visibility = Visibility.Collapsed));
        banner.Child = new Border
        {
            Style = Ui.Style("Card"),
            Padding = new Thickness(16, 10, 10, 10),
            CornerRadius = new CornerRadius(24),
            Margin = new Thickness(0),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.25 },
            Child = row,
        };
        banner.Visibility = Visibility.Visible;
        bannerTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(b.IsError ? 10 : 14) };
        bannerTimer.Tick += (_, _) => { banner.Visibility = Visibility.Collapsed; bannerTimer.Stop(); };
        bannerTimer.Start();
    }
}
