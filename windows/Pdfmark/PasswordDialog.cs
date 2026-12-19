using System.Windows;
using System.Windows.Controls;

namespace Pdfmark;

/// <summary>Asks for a PDF's password. The password is only kept in memory while the app runs.</summary>
public sealed class PasswordDialog : Window
{
    readonly PasswordBox box = new() { Margin = new Thickness(0, 12, 0, 8), Padding = new Thickness(6) };

    public string Password => box.Password;

    public PasswordDialog(AppState app, string name, bool wrong)
    {
        Title = "Pdfmark";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeMode = ThemeMode.System;
        var p = new StackPanel { Margin = new Thickness(22) };
        p.Children.Add(Ui.Row(Ui.Glyph("\uE72E", 18, Ui.Res("BrandPinkBrush")),
            new TextBlock { Text = app.T("common.locked", ("name", name)), FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(10, 0, 0, 0), TextWrapping = TextWrapping.Wrap }));
        p.Children.Add(new TextBlock { Text = app.T("common.lockedHint"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        p.Children.Add(box);
        if (wrong) p.Children.Add(new TextBlock { Text = app.T("error.wrongPassword"), Foreground = Ui.Res("DangerBrush") });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = app.T("common.cancel"), IsCancel = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = app.T("common.unlock"), IsDefault = true, Padding = new Thickness(16, 6, 16, 6) };
        ok.Click += (_, _) => { if (box.Password.Length > 0) DialogResult = true; };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        p.Children.Add(buttons);
        Content = p;
        Loaded += (_, _) => box.Focus();
    }
}
