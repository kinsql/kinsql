using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Transfer;

/// <summary>Plans how rows would go to a table that exists, and checks it. Nothing here writes, and its sessions only read.</summary>
internal sealed class TransferForm : StackPanel, IDisposable
{
    private const int UsualMost = 100;
    private static readonly Texts T = Texts.Current;

    private readonly TransferRequest _request;
    private readonly IReadOnlyList<Connection> _connections;
    private readonly CancellationTokenSource _closed = new();
    private readonly ContentControl _steps = new();
    private readonly ContentControl _page = new();

    private readonly ComboBox _connection;
    private readonly ComboBox _schema = new() { Name = "TransferSchemaBox" };
    private readonly ComboBox _table = new() { Name = "TransferTableBox" };
    private readonly ContentControl _sourceFacts = new();
    private readonly ContentControl _targetFacts = new();
    private readonly StackPanel _endNotes = Ui.Column(8);
    private readonly Control _ends;

    private readonly ColumnMap _map;
    private readonly StackPanel _aboutTarget = Ui.Column(4);
    private readonly Control _columns;
    private TableColumn?[] _chosen = [];
    private bool[] _accepted = [];

    private readonly TextBox _most = new TextBox { Name = "TransferMostBox", Text = $"{UsualMost}", Width = 110, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left }.Named(T.TransferMost);
    private readonly ContentControl _result = new();
    private readonly Button _stop;
    private PolicyBox? _policy;

    private int _step;
    private string? _problem;
    private ServerPlace? _sourcePlace;
    private IReadOnlyList<TransferColumn>? _source;
    private TransferTarget? _target;
    private TransferPlan? _plan;
    private TransferReport? _report;
    private IReadOnlyList<SchemaObject> _tables = [];
    private CancellationTokenSource? _reading;
    private CancellationTokenSource? _checking;
    private bool _isFilling;

    public TransferForm(TransferRequest request, IEnumerable<Connection> open)
    {
        _request = request;
        _source = request.Columns;
        // The types of MySQL and MariaDB have the same names, and they are not the same.
        _connections = [.. open.Where(connection => connection.IsConnected && connection.Provider.Id == request.Source.Provider.Id && EngineOf(connection) == EngineOf(request.Source))];
        Spacing = 14;

        _connection = Ui.Choice([.. _connections.Select(connection => connection.Name)], -1);
        _connection.Name = "TransferConnectionBox";
        foreach (var box in (ComboBox[])[_connection, _schema, _table]) box.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var pickers = new Grid { ColumnDefinitions = new("*,12,*,12,*"), Children = { Ui.Field(T.Connection, _connection, T.TransferOpenOnes), Ui.Field(T.Schema, _schema).At(2), Ui.Field(T.TableWord, _table).At(4) } };
        var cards = new Grid
        {
            ColumnDefinitions = new("*,12,*"),
            Children = { Ui.Card(Ui.Column(8, Ui.Text(T.TransferSource, "bold"), _sourceFacts), 14), Ui.Card(Ui.Column(8, Ui.Text(T.Destination, "bold"), _targetFacts), 14).At(2) },
        };
        _ends = Ui.Column(14, Ui.Column(6, Ui.Text(T.Destination, "bold"), pickers), cards, _endNotes);
        AutomationProperties.SetLiveSetting(_endNotes, AutomationLiveSetting.Polite);

        _map = new(T.TransferSource, T.Type, T.Destination, "150,130,180,*");
        _columns = Ui.Column(14, _map, Ui.Card(Ui.Column(8, Ui.Text(T.TransferAboutTarget, "bold"), _aboutTarget), 14));

        _stop = Ui.Button(T.Stop, () => _checking?.Cancel(), IconKind.CircleStop, name: "TransferStopButton");
        Back = Ui.Button(T.StepBack, () => GoTo(_step - 1), IconKind.ChevronLeft, "ghost", "StepBackButton");
        Children.AddRange([_steps, _page]);

        _connection.SelectionChanged += (_, _) => _ = FillSchemasAsync();
        _schema.SelectionChanged += (_, _) => _ = FillTablesAsync();
        _table.SelectionChanged += (_, _) => ReadTarget();
        _most.TextChanged += (_, _) => ShowReport();
        GoTo(0);
        ShowEnds();
        _ = ReadSourceAsync();
        // With several, the user says which one: a wrong place would be easy to miss.
        if (_connections.Count == 1) _connection.SelectedIndex = 0;
    }

    /// <summary>Something that the dialog shows is different.</summary>
    public Action? Changed { get; set; }

    public Button Back { get; }
    public string Accept => _step < 2 ? T.Continue : _report == null ? T.TransferRunCheck : T.TransferRunAgain;
    public bool CanAccept => _step switch { 0 => _source != null && _target != null && _problem == null, 1 => true, _ => _checking == null };

    private Connection? Target => _connection.SelectedIndex >= 0 ? _connections[_connection.SelectedIndex] : null;
    private SchemaObject? Table => _table.SelectedIndex >= 0 ? _tables[_table.SelectedIndex] : null;

    private static string EngineOf(Connection connection) => connection.ServerVersion.Split(' ')[0];

    /// <summary>What the dialog does when it is accepted: a text is a problem, and an empty one stays. It never ends by itself, because nothing is done after it.</summary>
    public string Next()
    {
        switch (_step)
        {
            case 0:
                if (_plan == null) FillColumns();
                GoTo(1);
                return "";
            case 1:
                var (problem, column) = _plan!.FindProblem();
                if (problem != PlanProblem.None) return Describe(problem, column);
                GoTo(2);
                return "";
            default:
                if (_policy!.Policy == ImportPolicy.KeepGood && Most == null) return T.TransferMostIsWrong;
                _ = CheckAsync();
                return "";
        }
    }

    public void Dispose()
    {
        _closed.Cancel();
        _checking?.Cancel();
    }

    private static string Describe(PlanProblem problem, string column) => problem switch
    {
        PlanProblem.NoColumns => T.NoColumns,
        PlanProblem.ColumnTwice => T.ColumnTwice(column),
        PlanProblem.ColumnIsClosed => T.TransferColumnIsClosed(column),
        PlanProblem.CannotConvert => T.TransferColumnCannotConvert(column),
        _ => T.TransferLossNotAccepted(column),
    };

    private void GoTo(int step)
    {
        _checking?.Cancel();
        _step = step;
        Back.IsVisible = step > 0;
        _steps.Content = new Border { MinHeight = 33, Child = StepBar.Make([T.TransferEnds, T.Columns, T.TransferCheckStep], step) };
        if (step == 2) _report = null;
        _page.Content = step switch { 0 => _ends, 1 => _columns, _ => CheckPage() };
        Changed?.Invoke();
    }

    // The two ends

    private async Task ReadSourceAsync()
    {
        try
        {
            var (place, columns) = await Task.Run(async () =>
            {
                await using var session = await _request.Source.OpenReadingAsync(_request.Schema, _closed.Token);
                var place = await session.ReadPlaceAsync(_closed.Token);
                return (place, _request.Table is { } table ? (await session.DescribeAsync(table.Schema, table.Name, _closed.Token)).Columns : null);
            }, _closed.Token);
            _sourcePlace = place;
            if (columns != null) _source = [.. columns.Select(TransferColumn.Of)];
        }
        catch (Exception error)
        {
            if (_closed.IsCancellationRequested) return;
            _problem = Errors.Describe(error);
        }
        ShowEnds();
    }

    private async Task FillSchemasAsync()
    {
        if (Target is not { Catalog: { } catalog } target) return;
        ForgetTarget();
        var reading = _reading!.Token;
        Fill(_schema, [], -1);
        Fill(_table, [], -1);
        try
        {
            var schemas = await catalog.SchemasAsync();
            if (reading.IsCancellationRequested) return;
            var usual = _request.Table?.Schema ?? _request.Schema;
            var at = schemas.ToList().IndexOf(usual.Length > 0 && schemas.Contains(usual) ? usual : catalog.DefaultSchema);
            Fill(_schema, schemas, at);
            await FillTablesAsync();
        }
        catch (Exception error)
        {
            Fail(error, reading);
        }
    }

    private async Task FillTablesAsync()
    {
        if (_isFilling || Target is not { Catalog: { } catalog } target || _schema.SelectedItem is not string schema) return;
        ForgetTarget();
        var reading = _reading!.Token;
        Fill(_table, [], -1);
        try
        {
            var objects = await catalog.ObjectsAsync(schema);
            if (reading.IsCancellationRequested) return;
            _tables = [.. objects.Where(item => item.Kind == ObjectKind.Table)];
            // The same name in another place is what is usually wanted, and it is seen.
            var at = _tables.ToList().FindIndex(item => item.Name == _request.Table?.Name && (target != _request.Source || schema != _request.Table.Schema));
            Fill(_table, [.. _tables.Select(item => item.Name)], at);
            ReadTarget();
        }
        catch (Exception error)
        {
            Fail(error, reading);
        }
    }

    private void Fill(ComboBox box, IReadOnlyList<string> items, int selected)
    {
        _isFilling = true;
        (box.ItemsSource, box.SelectedIndex) = (items, selected);
        _isFilling = false;
    }

    /// <summary>What was being read is for another choice.</summary>
    private void ForgetTarget()
    {
        _reading?.Cancel();
        _reading = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        (_target, _plan, _problem) = (null, null, null);
        ShowEnds();
    }

    private void Fail(Exception error, CancellationToken reading)
    {
        if (reading.IsCancellationRequested) return;
        _problem = Errors.Describe(error);
        ShowEnds();
    }

    private void ReadTarget()
    {
        if (_isFilling) return;
        ForgetTarget();
        if (Target is { } target && Table is { } table) _ = ReadAsync(target, table, _reading!.Token);

        async Task ReadAsync(Connection connection, SchemaObject item, CancellationToken reading)
        {
            try
            {
                var found = await Task.Run(async () =>
                {
                    await using var session = await connection.OpenReadingAsync(item.Schema, reading);
                    return await session.InspectTargetAsync(item, reading);
                }, reading);
                if (reading.IsCancellationRequested) return;
                _target = found;
                ShowEnds();
            }
            catch (Exception error)
            {
                Fail(error, reading);
            }
        }
    }

    private void ShowEnds()
    {
        var source = _request.Source;
        var dialect = source.Provider.Dialect;
        _sourceFacts.Content = _request.Table is { } table
            ? Facts(source, table.Schema, T.TableWord, table.Name, _sourcePlace)
            : Ui.Column(8, Facts(source, _request.Schema.Length > 0 ? _request.Schema : source.Catalog?.DefaultSchema ?? "", T.Query, _request.Name, _sourcePlace),
                new Border { MaxHeight = 110, Child = Ui.Scroll(new SelectableTextBlock { Text = ParameterTexts.WithValues(_request.Sql, _request.Values ?? []), TextWrapping = Avalonia.Media.TextWrapping.Wrap }.With("mono small")) }.With("code"));
        _targetFacts.Content = Target is { } target ? Facts(target, _schema.SelectedItem as string ?? "", T.TableWord, Table?.Name ?? "", _target?.Place) : Ui.Text(T.TransferChooseTable, "ink2");

        _endNotes.Children.Clear();
        if (Target is { } chosen && chosen.Profile.Environment == DatabaseEnvironment.Production)
            _endNotes.Children.Add(Ui.Note("bad", IconKind.TriangleAlert, T.TransferToProduction(chosen.Name), T.TransferToProductionText));
        if (_problem != null) _endNotes.Children.Add(Ui.Note("bad", IconKind.CircleAlert, "", _problem));
        else if (_target == null && Table != null) _endNotes.Children.Add(Ui.Text(T.TransferReading, "ink2"));
        else if (_target is { } found && Target is { } place && _sourcePlace is { } from)
        {
            var refusal = !place.CanWrite ? T.TransferReadOnly(place.Name)
                : found.Problem != TargetProblem.None ? T.TransferProblem(found.Problem)
                : from.IsSame(found.Place) && ReadsOnly(found.Item, dialect) ? T.TransferSameTable
                : null;
            if (refusal != null)
            {
                _endNotes.Children.Add(Ui.Note("bad", IconKind.Lock, T.TransferNotPossible, refusal));
                // It is not a target, so nothing can go on with it.
                _target = null;
            }
            else if (from.IsSame(found.Place) && MayRead(found.Item, dialect)) _endNotes.Children.Add(Ui.Note("warn", IconKind.TriangleAlert, T.TransferReadsTarget, T.TransferReadsTargetText));
        }
        Changed?.Invoke();
    }

    private static StackPanel Facts(Connection connection, string schema, string kind, string name, ServerPlace? place)
    {
        var isFile = connection.Provider.IsFile;
        // In MySQL and MariaDB a schema is a database.
        var database = isFile ? connection.DatabaseName : connection.Profile.Database.Length > 0 && connection.Provider.Id != "mysql" ? connection.Profile.Database : place?.Database is { Length: > 0 } known ? known : schema;
        var environment = T.Name(connection.Profile.Environment);
        var facts = Ui.Details(
            (T.Connection, connection.Name),
            (T.Host, isFile ? connection.ServerVersion : $"{connection.Address} · {connection.ServerVersion}"),
            (T.Database, database),
            (T.Schema, schema),
            (kind, name),
            (T.Environment, environment),
            (T.TransferAccount, isFile ? "—" : place?.Account is { Length: > 0 } account ? account : connection.Profile.User));
        // The end of a path is what tells it from another one, so it is not cut.
        return isFile ? Ui.Column(4, facts, Ui.Text(connection.Profile.Database, "mono small ink2")) : Ui.Column(4, facts);
    }

    /// <summary>The source is this table and nothing else.</summary>
    private bool ReadsOnly(SchemaObject table, SqlDialect dialect)
    {
        if (_request.Table is { } source) return (source.Schema, source.Name) == (table.Schema, table.Name);
        var name = EditableTable.NameIn(_request.Masked, dialect);
        return name == $"{dialect.Write(table.Schema)}.{dialect.Write(table.Name)}" || (name == dialect.Write(table.Name) && UsualSchema == table.Schema);
    }

    /// <summary>The query names a table like this one. A view can hide it, and that is not known.</summary>
    private bool MayRead(SchemaObject table, SqlDialect dialect) => _request.Table == null && SqlContext.Read(_request.Masked, 0, dialect.Syntax).Tables.Any(named =>
        named.Name.Equals(table.Name, StringComparison.OrdinalIgnoreCase) && (named.Schema.Length > 0 ? named.Schema : UsualSchema).Equals(table.Schema, StringComparison.OrdinalIgnoreCase));

    private string UsualSchema => _request.Schema.Length > 0 ? _request.Schema : _request.Source.Catalog?.DefaultSchema ?? "";

    // The columns

    private void FillColumns()
    {
        var (source, target) = (_source!, _target!);
        _chosen = [.. TransferPlan.Match(source, target)];
        _accepted = new bool[source.Count];
        _map.Clear();
        string[] names = [.. target.Table.Columns.Select(column => column.Name)];
        var all = target.Table.Columns.ToList();
        for (var i = 0; i < source.Count; i++) _map.Add(source[i].Name, source[i].Type, T.TransferLeaveOut, names, _chosen[i] is { } column ? all.IndexOf(column) : -1, ChooseColumns);
        Plan();
        for (var i = 0; i < source.Count; i++) ShowFit(i);
        ShowTarget(target);
    }

    private void Plan()
    {
        _plan = new(_request.Source.Provider.Dialect, _source!, _target!, _chosen, _accepted);
        _map.ShowOthers(_plan.Others);
    }

    private void ChooseColumns()
    {
        var changed = new List<int>();
        for (var i = 0; i < _map.Count; i++)
        {
            var column = _map.TargetOf(i) is >= 0 and var at ? _target!.Table.Columns[at] : null;
            if (column == _chosen[i]) continue;
            // What was accepted was for the other one.
            (_chosen[i], _accepted[i]) = (column, false);
            changed.Add(i);
        }
        Plan();
        changed.ForEach(ShowFit);
    }

    private void ShowFit(int i)
    {
        var fit = _plan!.Fits[i];
        var reasons = fit == null ? "" : string.Join(", ", fit.Reasons.Select(T.TransferReason));
        _map.Show(i, (_chosen[i], fit) switch
        {
            (null, _) or (_, null) => Ui.Line(T.IsLeftOut, "muted"),
            ({ } column, _) when !_target!.CanTake(column) => Ui.Text(T.TransferColumnIsClosed(column.Name), "bad small"),
            (_, { Kind: FitKind.Impossible }) => Ui.Text(T.TransferCannotConvert, "bad small"),
            (_, { Kind: FitKind.Loses }) => Accepting(),
            (_, { Kind: FitKind.MayFail }) => Ui.Text(T.TransferMayFail(reasons), "warn small"),
            _ => Ui.Line(T.TransferFits, "ok"),
        });

        CheckBox Accepting()
        {
            var box = Ui.Check("", _accepted[i], isOn => _accepted[i] = isOn).Named($"{_source![i].Name}: {T.TransferAccept(reasons)}");
            box.Name = $"TransferAccept{i}";
            box.Content = Ui.Text(T.TransferAccept(reasons), "warn small");
            box.Margin = new(0, 4);
            return box;
        }
    }

    private void ShowTarget(TransferTarget target)
    {
        _aboutTarget.Children.Clear();
        var constraints = target.Details.Constraints;
        Say(target.Table.Keys.Select(key => $"{key.Name} ({string.Join(", ", key.Columns)})").Concat(OtherUnique(target)), T.TransferUniqueKeys);
        Say(constraints.Where(one => one.Kind == ConstraintKind.Foreign).Select(one => $"{one.Name} ({string.Join(", ", one.Columns)}) → {one.Target?.Table}"), T.TransferForeignKeys);
        Say(constraints.Where(one => one.Kind is ConstraintKind.Check or ConstraintKind.Other).Select(one => $"{one.Name} {one.Definition}".Trim()), T.TransferRules);
        if (target.Triggers.Count == 0) _aboutTarget.Children.Add(Ui.Text(T.TransferNoTriggers, "ink2"));
        else Say(target.Triggers, T.TransferTriggers, "warn");
        if (target.CounterStays && target.Table.Columns.FirstOrDefault(column => column.IsAuto) is { } counter) _aboutTarget.Children.Add(Ui.Text(T.TransferCounterStays(counter.Name), "warn"));
        if (target.HasRowPolicies) _aboutTarget.Children.Add(Ui.Text(T.TransferRowPolicies, "warn"));

        void Say(IEnumerable<string> names, Func<string, string> text, string classes = "")
        {
            if (string.Join(", ", names) is { Length: > 0 } list) _aboutTarget.Children.Add(Ui.Text(text(list), classes));
        }
    }

    /// <summary>The unique indexes that are not a key of some columns, like the ones with a condition. They are not checked.</summary>
    internal static IEnumerable<string> OtherUnique(TransferTarget target) => target.Details.Indexes
        .Where(index => index.IsUnique && !target.Table.Keys.Any(key => index.Condition.Length == 0 && key.Columns.SequenceEqual(index.Parts.Select(part => part.Text))))
        .Select(index => index.Name);

    // The check

    private long? Most => long.TryParse(_most.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var most) ? most : null;

    private StackPanel CheckPage()
    {
        _policy = new(isScript: false, _target!.Table.CanUndo, T.TransferSkipsWrong) { Changed = ChoosePolicy };
        (_most.Parent as Panel)?.Children.Remove(_most);
        _result.Content = null;
        ChoosePolicy();
        var ends = Ui.Text($"{_request.Source.Name} · {(_request.Table is { } table ? $"{table.Schema}.{table.Name}" : _request.Name)}  →  {Target!.Name} · {_target.Item.Schema}.{_target.Item.Name}", "mono");
        ends.Name = "TransferEnds";
        var page = Ui.Column(14, ends);
        if (Target.Profile.Environment == DatabaseEnvironment.Production) page.Children.Add(Ui.Note("bad", IconKind.TriangleAlert, T.TransferToProduction(Target.Name), T.TransferToProductionText));
        page.Children.AddRange([_policy, Ui.Field(T.TransferMost, _most, T.TransferExistingFail), _result]);
        return page;
    }

    private void ChoosePolicy()
    {
        _most.IsEnabled = _policy!.Policy == ImportPolicy.KeepGood;
        ShowReport();
    }

    private async Task CheckAsync()
    {
        var (plan, source, target, place) = (_plan!, _request.Source, Target!, _target!.Item);
        var sql = _request.Table is { } table ? plan.Select(table) : _request.Sql;
        using var checking = _checking = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        var cancel = checking.Token;
        _report = null;
        using var check = new TransferCheck(plan);
        var words = Ui.Text(T.TransferChecking(0, 0), "ink2");
        words.Name = "TransferProgress";
        _result.Content = Ui.Spread(words, _stop);
        Changed?.Invoke();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => words.Text = T.TransferChecking(check.Rows, check.Compared));
        timer.Start();
        TransferReport? report = null;
        Exception? problem = null;
        try
        {
            report = await Task.Run(async () =>
            {
                await using var from = await source.OpenReadingAsync(_request.Schema, cancel);
                await using var to = await target.OpenReadingAsync(place.Schema, cancel);
                return await check.RunAsync(from, sql, _request.Values, to, _request.Limit, cancel);
            }, CancellationToken.None);
        }
        catch (Exception error)
        {
            problem = error;
        }
        timer.Stop();
        _checking = null;
        // Somebody went back, or closed it.
        if (_step != 2 || _closed.IsCancellationRequested) return;
        _report = report;
        if (report != null) ShowReport();
        else _result.Content = cancel.IsCancellationRequested ? Ui.Note("warn", IconKind.TriangleAlert, T.TransferPartial, T.TransferWasStopped) : Ui.Note("bad", IconKind.CircleAlert, "", ParameterTexts.Hide(Errors.Describe(problem!), _request.Values));
        Changed?.Invoke();
        // What was found can be under what is seen.
        Dispatcher.UIThread.Post(_result.BringIntoView, DispatcherPriority.Loaded);
    }

    private void ShowReport()
    {
        if (_report is { } report) _result.Content = new TransferResult(_plan!, report, _policy!.Policy, Most ?? 0, _request.Limit, _request.Values);
    }
}
