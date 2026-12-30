using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Shell;

/// <summary>What is seen when nothing is open.</summary>
internal sealed class Welcome : UserControl
{
    private static readonly Texts T = Texts.Current;

    public Welcome(MainWindow window)
    {
        var model = window.Model;
        var isFirst = model.Connections.Count == 0;
        var title = new TextBlock { Text = isFirst ? T.WelcomeTitle : T.ReadyTitle, FontSize = 30, LineHeight = 42, LetterSpacing = -0.6, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, Margin = new(0, 32, 0, 5) };
        title[!TextBlock.FontFamilyProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("BrandFont");
        var address = new TextBox { Name = "AddressBox", PlaceholderText = T.AddressExample, InnerLeftContent = Ui.InnerIcon(IconKind.Link) }.With("mono").Named(T.ConnectionAddress);
        var problem = Ui.Text("", "small bad");
        problem.IsVisible = false;
        address.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter) return;
            e.Handled = true;
            Continue();
        };
        var buttons = isFirst
            ? Ui.Row(8, Ui.Button(T.NewConnection, () => model.NewConnectionCommand.Execute(null), IconKind.Plus, "primary"), Ui.Button(T.ImportConnectionsLong, () => _ = Connections.ConnectionsPage.ImportAsync(window), IconKind.FileText))
            : Ui.Row(8, Ui.Button(T.NewQuery, () => model.NewTabCommand.Execute(null), IconKind.CodeXml, "primary"), Ui.Button(T.NewConnection, () => model.NewConnectionCommand.Execute(null), IconKind.Plus));
        buttons.Margin = new(0, 24, 0, 34);
        var paste = new Grid { ColumnDefinitions = new("*,8,Auto"), Children = { address, Ui.Button(T.Continue, Continue).At(2) } };
        var shortcuts = new Grid { ColumnDefinitions = new("*,Auto"), MaxWidth = 300, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Width = 300, Margin = new(0, 16, 0, 0) };
        foreach (var id in (string[])["palette", "open-file", "shortcuts"])
        {
            var action = window.Actions.First(action => action.Id == id);
            var row = shortcuts.RowDefinitions.Count;
            shortcuts.RowDefinitions.Add(new(27, GridUnitType.Pixel));
            shortcuts.Children.AddRange([Ui.Line(action.Name, "ink2").At(0, row), Ui.Key(Shortcuts.Show(action.Gesture)).At(1, row)]);
        }
        var text = new TextBlock { Text = isFirst ? T.WelcomeText : T.ReadyText, FontSize = 14, LineHeight = 21, MaxWidth = 470, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap }.With("ink2");
        var column = Ui.Column(0, new Lockup(132), title, text, buttons, Ui.Field(T.PasteAddress, paste, T.PasteAddressText), problem,
            new Border { Height = 1, Width = 300, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Margin = new(0, 34, 0, 0) }.Paint(Border.BackgroundProperty, "Line"), shortcuts);
        column.MaxWidth = 534;
        column.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        var side = new Border { Width = 372, BorderThickness = new(1, 0, 0, 0), Child = new BrandPattern() }.Paint(Border.BorderBrushProperty, "Line").Paint(Border.BackgroundProperty, "SurfaceApp");
        Content = new Grid { ColumnDefinitions = new("*,Auto"), Children = { new ScrollViewer { Content = new Border { Padding = new(72, 96, 56, 40), Child = column } }, side.At(1) } };
        SizeChanged += (_, e) => side.IsVisible = e.NewSize.Width > 860;

        void Continue()
        {
            if (address.Text is not { Length: > 0 } written) return;
            var parsed = ConnectionAddress.Parse(written);
            problem.IsVisible = parsed == null;
            problem.Text = T.AddressNotValid;
            if (parsed == null) return;
            // It can have a password, so it does not stay on the screen.
            address.Text = "";
            _ = model.NewConnectionAsync(parsed);
        }
    }
}
