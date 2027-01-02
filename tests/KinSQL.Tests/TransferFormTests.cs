using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KinSQL.Tests;

/// <summary>The window that plans a transfer and checks it. Whatever is done in it, the destination is the same at the end.</summary>
[Collection("window")]
public sealed class TransferFormTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kinsql-test-{Guid.NewGuid():N}");
    private readonly string _source;
    private readonly string _target;

    public TransferFormTests()
    {
        Directory.CreateDirectory(_folder);
        (_source, _target) = (Path.Combine(_folder, "tienda.db"), Path.Combine(_folder, "archivo.db"));
        Execute(_source, """
            CREATE TABLE clientes (id INTEGER PRIMARY KEY, nombre TEXT, saldo REAL, nota TEXT);
            INSERT INTO clientes VALUES (1, 'Lucía Torres', 10.5, '007'), (2, NULL, 3, 'b'), (3, 'Mateo Ruiz', 4.25, 'c'), (4, 'Ana Gil', 7, 'd');
            """);
        Execute(_target, """
            CREATE TABLE clientes (id INTEGER PRIMARY KEY, nombre TEXT NOT NULL, saldo REAL, nota INTEGER, alta TEXT DEFAULT CURRENT_TIMESTAMP);
            CREATE TABLE registro (texto TEXT);
            CREATE TRIGGER anota AFTER INSERT ON clientes BEGIN INSERT INTO registro VALUES (NEW.nombre); END;
            INSERT INTO clientes (id, nombre) VALUES (3, 'Ya estaba');
            DELETE FROM registro;
            """);
        using var data = new LocalData(Path.Combine(_folder, "data"));
        data.Save(new Profile { Id = "shop", Name = "Tienda", Provider = "sqlite", Database = _source, Environment = DatabaseEnvironment.Development });
        data.Save(new Profile { Id = "file", Name = "Archivo", Provider = "sqlite", Database = _target, Environment = DatabaseEnvironment.Production });
    }

    public void Dispose() => Finding.Delete(_folder);

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private Task InWindow(Func<MainWindow, Connection, Connection, Task> use) => HeadlessApp.Ui.Dispatch(async () =>
    {
        var window = new MainWindow(Path.Combine(_folder, "data"), [], new FakeSecrets());
        window.Show();
        window.Model.Settings.Theme = ColorTheme.Light;
        try
        {
            var model = window.Model;
            foreach (var row in model.Explorer.Rows.Where(row => row.IsConnection).ToList()) await model.Explorer.ExpandAsync(row);
            var (shop, file) = (model.Connections.Single(one => one.Name == "Tienda"), model.Connections.Single(one => one.Name == "Archivo"));
            await use(window, shop, file);
        }
        finally
        {
            await window.Model.CloseAsync();
            Settings.Current = new();
        }
        return true;
    }, TestContext.Current.CancellationToken);

    private static readonly SchemaObject Clients = new("main", "clientes", ObjectKind.Table);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 1000; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            await Task.Delay(10);
        }
        Assert.Fail("It did not happen in time");
    }

    private static T Find<T>(Control inside, string name) where T : Control => inside.GetControl<T>().Single(control => control.Name == name);
    private static Button Accept(Control dialog) => Find<Button>(dialog, "AcceptButton");
    private static string TextOf(Control inside) => string.Join('\n', inside.GetControl<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text));

    private static string Said(Control dialog) => string.Join('\n', dialog.GetControl<SelectableTextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text));

    private static void Click(Control inside, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var button = Find<Button>(inside, name);
        Assert.True(button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Shoot(MainWindow window, string name)
    {
        MainWindowTests.Shoot(window, name);
        window.Model.Settings.Theme = ColorTheme.Dark;
        MainWindowTests.Shoot(window, $"{name}-dark");
        window.Model.Settings.Theme = ColorTheme.Light;
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<Dialog> OpenAsync(MainWindow window, Func<Task> open)
    {
        _ = open();
        await Until(() => window.Asking != null);
        return window.Asking!;
    }

    private static async Task ChooseAsync(Dialog dialog, string connection, string table)
    {
        var box = Find<ComboBox>(dialog, "TransferConnectionBox");
        box.SelectedIndex = box.Items.ToList().IndexOf(connection);
        var tables = Find<ComboBox>(dialog, "TransferTableBox");
        await Until(() => tables.Items.Contains(table));
        tables.SelectedIndex = tables.Items.ToList().IndexOf(table);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task SaysBothEndsTheLossesAndWhatWouldFail() => InWindow(async (window, shop, file) =>
    {
        file.CanWrite = true;
        var before = File.ReadAllBytes(_target);
        var dialog = await OpenAsync(window, () => window.Model.CheckTransferAsync(shop, Clients));
        // Nothing is chosen for the user when there are several.
        Assert.False(Accept(dialog).IsEnabled);
        await ChooseAsync(dialog, "Archivo", "clientes");
        await Until(() => Accept(dialog).IsEnabled);
        var ends = TextOf(dialog);
        foreach (var fact in (string[])["Tienda", "Archivo", _source, _target, "tienda.db", "archivo.db", "main", "Producción", "El destino, Archivo, es una base de datos de producción"]) Assert.Contains(fact, ends);
        Assert.Contains(Texts.Current.TransferOnlyChecks, ends);
        Shoot(window, "transfer-ends");

        Click(dialog, "AcceptButton");
        Assert.Contains("Disparadores que se ejecutarían: anota", TextOf(dialog));
        Shoot(window, "transfer-columns");
        // What loses something needs a decision.
        Click(dialog, "AcceptButton");
        Assert.Contains("nota puede perder datos", Said(dialog));
        Find<CheckBox>(dialog, "TransferAccept3").IsChecked = true;
        Click(dialog, "AcceptButton");
        Assert.Equal(Texts.Current.TransferRunCheck, Accept(dialog).Content);

        Click(dialog, "AcceptButton");
        await Until(() => Accept(dialog).Content is string text && text == Texts.Current.TransferRunAgain);
        var result = TextOf(dialog);
        // A name that is missing and a key that is there.
        Assert.Contains("Al menos 2 filas fallarían", result);
        Assert.Contains("se detendría en la fila 2 o antes", result);
        Assert.Contains(Texts.Current.TransferUnknownText, result);
        Assert.Contains("nota: 1 valor cambiaría", result);
        Shoot(window, "transfer-result");

        // The report follows what is chosen.
        Find<RadioButton>(dialog, "GoodBox").IsChecked = true;
        Find<TextBox>(dialog, "TransferMostBox").Text = "1";
        await Until(() => TextOf(dialog).Contains("Son más de las 1"));
        Find<TextBox>(dialog, "TransferMostBox").Text = "x";
        Click(dialog, "AcceptButton");
        Assert.Contains(Texts.Current.TransferMostIsWrong, Said(dialog));

        Click(dialog, "GoBackButton");
        Assert.Null(window.Asking);
        Assert.Equal(before, File.ReadAllBytes(_target));
    });

    [Fact]
    public Task RefusesAConnectionThatOnlyReadsAndTheSameTable() => InWindow(async (window, shop, file) =>
    {
        var dialog = await OpenAsync(window, () => window.Model.CheckTransferAsync(shop, Clients));
        await ChooseAsync(dialog, "Archivo", "clientes");
        await Until(() => TextOf(dialog).Contains("Archivo es de solo lectura"));
        Assert.False(Accept(dialog).IsEnabled);

        shop.CanWrite = true;
        await ChooseAsync(dialog, "Tienda", "clientes");
        await Until(() => TextOf(dialog).Contains(Texts.Current.TransferSameTable));
        Assert.False(Accept(dialog).IsEnabled);
        Shoot(window, "transfer-refused");
        dialog.Close(false);
    });

    [Fact]
    public Task TakesTheRowsOfAQueryWithItsValues() => InWindow(async (window, shop, file) =>
    {
        file.CanWrite = true;
        var model = window.Model;
        Assert.False(model.CanCheckTransfer);
        const string sql = "SELECT id + 100 AS id, nombre FROM clientes WHERE id <> 2";
        await model.Open(shop, "", sql, "Con nombre").RunAsync(0, sql);
        await Until(() => model.CanCheckTransfer);
        var dialog = await OpenAsync(window, () => model.CheckTransferAsync());
        Assert.Contains("SELECT id + 100", string.Join('\n', dialog.GetControl<SelectableTextBlock>().Select(text => text.Text)));
        await ChooseAsync(dialog, "Archivo", "clientes");
        await Until(() => Accept(dialog).IsEnabled);
        Click(dialog, "AcceptButton");
        Click(dialog, "AcceptButton");
        Click(dialog, "AcceptButton");
        await Until(() => Accept(dialog).Content is string text && text == Texts.Current.TransferRunAgain);
        // It does not say that it will go well.
        Assert.Contains(Texts.Current.TransferNothingFound, TextOf(dialog));
        Assert.Contains("Se leyeron todas las filas del origen: 3", TextOf(dialog));
        Shoot(window, "transfer-clean");
        dialog.Close(false);
    });

    [Fact]
    public Task ACheckThatIsStoppedSaysThatItIsPartial() => InWindow(async (window, shop, file) =>
    {
        file.CanWrite = true;
        var request = new TransferRequest(shop, "", "Sin fin")
        {
            Sql = "WITH RECURSIVE n(id) AS (SELECT 10 UNION ALL SELECT id + 1 FROM n) SELECT id, 'x' AS nombre FROM n",
            Masked = "WITH RECURSIVE n(id) AS (SELECT 10 UNION ALL SELECT id + 1 FROM n) SELECT id, 'x' AS nombre FROM n",
            Columns = [new("id", "INTEGER"), new("nombre", "TEXT")],
        };
        var dialog = await OpenAsync(window, () => window.CheckTransferAsync(request));
        await ChooseAsync(dialog, "Archivo", "clientes");
        await Until(() => Accept(dialog).IsEnabled);
        for (var i = 0; i < 3; i++) Click(dialog, "AcceptButton");
        Assert.False(Accept(dialog).IsEnabled);
        // The window goes on, and says how many.
        await Until(() => Find<TextBlock>(dialog, "TransferProgress").Text is { } text && text != Texts.Current.TransferChecking(0, 0));
        Click(dialog, "TransferStopButton");
        await Until(() => Accept(dialog).IsEnabled);
        Assert.Contains(Texts.Current.TransferPartial, TextOf(dialog));
        Assert.Contains(Texts.Current.TransferWasStopped, TextOf(dialog));
        Assert.Contains(Texts.Current.TransferRepeatedNotLooked("PRIMARY"), TextOf(dialog));
        Shoot(window, "transfer-partial");
        dialog.Close(false);
    });
}
