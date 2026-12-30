using Avalonia.Controls;
using KinSQL.Core.Connections;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Tables;

/// <summary>What the forms of a table share: they show the SQL while it is made, and that same SQL is what runs.</summary>
internal static class ChangeForm
{
    private static readonly Texts T = Texts.Current;

    /// <param name="make">The statements, or null if something is missing.</param>
    public static async Task<bool> AskAsync(MainWindow window, TableTab tab, string title, IconKind icon, Control form, string action, Func<List<string>?> make, Action<Action> listen)
    {
        var connection = tab.Connection!;
        var sql = new SqlText(connection.Provider.Dialect) { Name = "FormSql" };
        var code = new Border { Child = sql }.With("code");
        var content = Ui.Column(15, form, code);
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        if (isProduction) content.Children.Add(Ui.Note("warn", IconKind.TriangleAlert, T.IsProductionTitle(connection.Name), T.IsProductionText));
        var dialog = new Dialog(title, content, action, width: 560) { Icon = icon, Subtitle = tab.FullName, NeedsClick = isProduction };
        listen(Show);
        Show();
        // What was read when the button was pressed is what was seen.
        return await window.ShowAsync(dialog) && make() is { } statements && await tab.RunSeenAsync(statements);

        void Show()
        {
            var statements = make();
            dialog.CanAccept = statements != null;
            code.IsVisible = statements != null;
            sql.Sql = statements == null ? "" : string.Join("\n", statements.Select(statement => statement + ";"));
        }
    }

    /// <summary>A name that says what it is, short enough for all the engines.</summary>
    public static string NameFor(string table, IEnumerable<string> columns, string end)
    {
        const int Longest = 60;
        var name = $"{table}_{string.Join('_', columns)}";
        return $"{(name.Length + end.Length + 1 > Longest ? name[..(Longest - end.Length - 1)] : name)}_{end}";
    }

    /// <summary>A field for the name, that proposes one until the user writes another.</summary>
    public static (TextBox Box, Action<string> Propose) NameBox(string id, Func<Action> changed)
    {
        var box = new TextBox { Name = id }.With("mono");
        var proposed = "";
        box.TextChanged += (_, _) => changed()();
        return (box, name =>
        {
            if ((box.Text ?? "") != proposed) return;
            proposed = name;
            box.Text = name;
        }
        );
    }
}

internal static class IndexForm
{
    private static readonly Texts T = Texts.Current;

    public static Task<bool> AskAsync(MainWindow window, TableTab tab)
    {
        var writer = tab.Connection!.Provider.Tables;
        Action changed = () => { };
        var (name, propose) = ChangeForm.NameBox("IndexName", () => changed);
        ColumnsBox columns = null!;
        columns = new([.. tab.Details!.Columns.Select(column => column.Name)], () =>
        {
            propose(Proposed());
            changed();
        }, hasOrder: writer.OrdersIndexes(tab.Connection.ServerVersion));
        var unique = Ui.Check(T.UniqueIndex, changed: _ => changed());
        var online = Ui.Check(T.WithoutLocking, writer.HasIndexesWithoutLocking, _ => changed());
        ToolTip.SetTip(online, T.WithoutLockingHelp);
        var method = Ui.Choice(writer.IndexMethods, 0, _ => changed(), "mono");
        method.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var form = Ui.Column(14, Ui.Field(T.Columns, columns), Ui.Field(T.NameLabel, name));
        if (writer.IndexMethods.Count > 0) form.Children.Add(Ui.Field(T.Method, method));
        form.Children.Add(unique);
        if (writer.HasIndexesWithoutLocking) form.Children.Add(Ui.Column(0, online, Ui.Text(T.WithoutLockingHelp, "small muted")));
        return ChangeForm.AskAsync(window, tab, T.NewIndex, IconKind.ListTree, form, T.CreateIndexAction, Make, show => changed = show);

        string Proposed() => columns.Chosen is { Count: > 0 } chosen ? ChangeForm.NameFor(tab.Item.Name, chosen.Select(part => part.Column), "idx") : "";

        List<string>? Make()
        {
            var parts = columns.Chosen.Select(part => new IndexPart(part.Column, false, part.IsDescending)).ToList();
            var text = (name.Text ?? "").Trim();
            if (parts.Count == 0 || text.Length == 0) return null;
            var chosen = method.SelectedIndex > 0 ? writer.IndexMethods[method.SelectedIndex] : "";
            return [writer.CreateIndex(tab.Item.Schema, tab.Item.Name, new(text, parts, unique.IsChecked == true, chosen, writer.HasIndexesWithoutLocking && online.IsChecked == true))];
        }
    }
}

internal static class ConstraintForm
{
    private static readonly Texts T = Texts.Current;

    public static Task<bool> AskAsync(MainWindow window, TableTab tab)
    {
        var connection = tab.Connection!;
        var writer = connection.Provider.Tables;
        var names = tab.Details!.Columns.Select(column => column.Name).ToList();
        var hasPrimary = tab.Details.Constraints.Any(constraint => constraint.Kind == ConstraintKind.Primary);
        List<ConstraintKind> kinds = [ConstraintKind.Foreign, ConstraintKind.Unique];
        if (!hasPrimary) kinds.Insert(0, ConstraintKind.Primary);
        if (writer.AppliesChecks(connection.ServerVersion)) kinds.Add(ConstraintKind.Check);
        var kind = kinds[0];
        Action changed = () => { };
        var (name, propose) = ChangeForm.NameBox("ConstraintName", () => changed);
        ColumnsBox columns = null!, pairs = null!;
        columns = new(names, Changed);
        pairs = new(names, Changed, hasTargets: true);
        var condition = new TextBox { Name = "CheckCondition", PlaceholderText = "total >= 0" }.With("mono");
        condition.TextChanged += (_, _) => Changed();
        var target = Ui.Choice([], -1, classes: "mono");
        target.Name = "TargetTable";
        target.SelectionChanged += (_, _) => _ = ShowTargetsAsync();
        var onUpdate = Ui.Choice(TableWriter.Actions, 0, _ => Changed(), "mono");
        var onDelete = Ui.Choice(TableWriter.Actions, 0, _ => Changed(), "mono");
        target.HorizontalAlignment = onUpdate.HorizontalAlignment = onDelete.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var index = Ui.Check(T.AlsoIndex, true, _ => Changed());
        var plain = Ui.Field(T.Columns, columns);
        var foreign = Ui.Column(14,
            Ui.Field(T.ReferencedTable, target),
            Ui.Field(T.Columns, pairs),
            new Grid { ColumnDefinitions = new("*,12,*"), Children = { Ui.Field(T.OnUpdate, onUpdate), Ui.Field(T.OnDelete, onDelete).At(2) } });
        if (!writer.IndexesForeignKeys) foreign.Children.Add(Ui.Column(0, index, Ui.Text(T.ForeignNotIndexed(connection.Provider.Name), "small muted")));
        var check = Ui.Field(T.Condition, condition, T.ConditionHelp);
        var named = Ui.Field(T.NameLabel, name);
        var chooser = Ui.Choice([.. kinds.Select(T.Name)], 0, chosen =>
        {
            kind = kinds[chosen];
            Show();
        });
        chooser.Name = "ConstraintKind";
        chooser.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var form = Ui.Column(14, Ui.Field(T.Type, chooser), plain, foreign, check, named);
        Show();
        _ = ReadTablesAsync();
        return ChangeForm.AskAsync(window, tab, T.NewConstraint, IconKind.Link, form, T.CreateConstraintAction, Make, show => changed = show);

        void Show()
        {
            plain.IsVisible = kind is ConstraintKind.Primary or ConstraintKind.Unique;
            foreign.IsVisible = kind == ConstraintKind.Foreign;
            check.IsVisible = kind == ConstraintKind.Check;
            // A primary key gets the name that the server gives to all of them.
            named.IsVisible = kind != ConstraintKind.Primary;
            Changed();
        }

        void Changed()
        {
            var chosen = (kind == ConstraintKind.Foreign ? pairs : columns).Chosen.Select(part => part.Column).ToList();
            propose(kind switch
            {
                ConstraintKind.Check => ChangeForm.NameFor(tab.Item.Name, [], "check").Replace("__", "_", StringComparison.Ordinal),
                _ when chosen.Count == 0 => "",
                ConstraintKind.Foreign => ChangeForm.NameFor(tab.Item.Name, chosen, "fkey"),
                _ => ChangeForm.NameFor(tab.Item.Name, chosen, "key"),
            });
            changed();
        }

        async Task ReadTablesAsync()
        {
            try
            {
                if (connection.Catalog is { } catalog) target.ItemsSource = (await catalog.ObjectsAsync(tab.Item.Schema)).Where(item => item.Kind == ObjectKind.Table).Select(item => item.Name).ToList();
            }
            catch (Exception error)
            {
                window.Asking?.Say(Errors.Describe(error));
            }
        }

        async Task ShowTargetsAsync()
        {
            if (target.SelectedItem is not string table || connection.Catalog is not { } catalog) return;
            try
            {
                var info = await catalog.TableAsync(tab.Item.Schema, table);
                if (target.SelectedItem as string == table) pairs.ShowTargets([.. info.Columns.Select(column => column.Name)], info.Keys.FirstOrDefault(key => key.IsPrimary)?.Columns[0] ?? "");
                Changed();
            }
            catch (Exception error)
            {
                window.Asking?.Say(Errors.Describe(error));
            }
        }

        List<string>? Make()
        {
            var (schema, table) = (tab.Item.Schema, tab.Item.Name);
            var text = (name.Text ?? "").Trim();
            var chosen = columns.Chosen.Select(part => part.Column).ToList();
            switch (kind)
            {
                case ConstraintKind.Primary: return chosen.Count == 0 ? null : [writer.AddPrimary(schema, table, chosen)];
                case ConstraintKind.Unique: return chosen.Count == 0 || text.Length == 0 ? null : [writer.AddUnique(schema, table, text, chosen)];
                case ConstraintKind.Check: return string.IsNullOrWhiteSpace(condition.Text) || text.Length == 0 ? null : [writer.AddCheck(schema, table, text, condition.Text.Trim())];
            }
            var links = pairs.Chosen;
            if (links.Count == 0 || links.Any(link => link.Target.Length == 0) || target.SelectedItem is not string other || text.Length == 0) return null;
            var own = links.Select(link => link.Column).ToList();
            var key = new ForeignKeyDraft(text, own, new(schema, other, [.. links.Select(link => link.Target)], (string)onUpdate.SelectedItem!, (string)onDelete.SelectedItem!));
            List<string> statements = [writer.AddForeignKey(schema, table, key)];
            if (!writer.IndexesForeignKeys && index.IsChecked == true) statements.Add(writer.CreateIndex(schema, table, new(ChangeForm.NameFor(table, own, "idx"), [.. own.Select(column => new IndexPart(column))])));
            return statements;
        }
    }
}

/// <summary>Asks before dropping a table or a view. It says what else is lost, and its name has to be written.</summary>
internal static class DropForm
{
    private static readonly Texts T = Texts.Current;

    /// <param name="tab">Where it is seen. If it is null, one is made for it.</param>
    public static async Task AskAsync(MainWindow window, Connection connection, SchemaObject item, TableTab? tab = null)
    {
        if (!connection.CanWrite || connection.Catalog is not { } catalog) return;
        TableDetails details;
        long? rows = null;
        try
        {
            // What depends on it could have changed since it was read.
            catalog.Forget();
            details = await catalog.InspectAsync(item);
            if (item.Kind == ObjectKind.Table) rows = await catalog.EstimateRowsAsync(item.Schema, item.Name);
        }
        catch (Exception error)
        {
            await window.ShowAsync(new Dialog(T.CouldNotRead(item.Name), Ui.Text(Errors.Describe(error)), T.Close) { IsNotice = true });
            return;
        }
        var writer = connection.Provider.Tables;
        var isView = item.Kind == ObjectKind.View;
        var hasChoice = writer.TracksViews && details.Dependents.Count + details.ReferencedBy.Count > 0;
        var withDependents = false;
        Dialog dialog = null!;
        var code = new SqlText(connection.Provider.Dialect) { Name = "DropSql" };
        var name = new TextBox { Name = "DropName" }.With("mono");
        var content = Ui.Column(15);
        if (details.Dependents.Count > 0) content.Children.Add(Note(T.ViewsDepend(details.Dependents.Count, isView), details.Dependents));
        if (details.ReferencedBy.Count > 0) content.Children.Add(Note(T.TablesReference(details.ReferencedBy.Count), details.ReferencedBy));
        if (hasChoice)
        {
            content.Children.Add(Ui.Column(8,
                Ui.Option(T.StopIfUsed, T.StopIfUsedText(connection.Provider.Name), true, () => Choose(false)),
                Ui.Option(details.Dependents.Count > 0 ? T.DropDependents(details.Dependents.Count) : T.DropReferences, details.Dependents.Count > 0 ? T.DropDependentsText(string.Join(", ", details.Dependents.Select(view => view.Name)), details.ReferencedBy.Count > 0) : T.DropReferencesText, false, () => Choose(true))));
        }
        else if (details.Dependents.Count > 0) content.Children.Add(Ui.Text(T.ViewsWillFail, "ink2"));
        content.Children.Add(new Border { Child = code }.With("code"));
        if (connection.Profile.Environment == DatabaseEnvironment.Production) content.Children.Add(Ui.Note("bad", IconKind.TriangleAlert, T.IsProductionTitle(connection.Name), T.IsProductionText));
        content.Children.Add(Ui.Field(T.WriteToConfirm(item.Name), name));
        dialog = new(isView ? T.DropViewTitle(item.Name) : T.DropTableTitle(item.Name), content, "", width: 540)
        {
            IsDanger = true,
            Icon = IconKind.Trash2,
            Subtitle = isView ? T.DropViewText : T.DropTableText(rows, details.Indexes.Count),
            CanAccept = false,
        };
        var wantsCopy = false;
        if (!isView)
        {
            var copy = Ui.Button(T.CopyFirst, () =>
            {
                wantsCopy = true;
                dialog.Close(false);
            }, IconKind.Archive, "ghost", "CopyFirstButton");
            dialog.Extra = [copy];
        }
        name.TextChanged += (_, _) => dialog.CanAccept = name.Text == item.Name;
        Choose(false);
        if (!await window.ShowAsync(dialog))
        {
            if (wantsCopy) window.Model.OpenPage(PageKind.Backups, connection, connection.Provider.Id == "mysql" ? item.Schema : "", item.Schema + "\0" + item.Name);
            return;
        }

        var opened = window.Model.Tabs.OfType<TableTab>().FirstOrDefault(open => open.Connection == connection && open.Item == item);
        tab = tab ?? opened ?? window.Model.ShowTable(connection, item);
        if (!await tab.DropAsync(Sql())) return;
        await window.Model.ForgetTableAsync(tab);

        string Sql() => writer.Drop(item.Schema, item.Name, isView, details.IsMaterialized, withDependents);

        void Choose(bool all)
        {
            withDependents = all;
            code.Sql = Sql() + ";";
            dialog.Accept = isView ? T.DropViewAction : !all || details.Dependents.Count == 0 ? T.DropTableAction : T.DropTableAndViews(details.Dependents.Count);
        }
    }

    private static Border Note(string title, IReadOnlyList<SchemaObject> items)
    {
        const int Most = 8;
        var names = string.Join("\n", items.Take(Most).Select(item => item.Schema.Length > 0 ? $"{item.Schema}.{item.Name}" : item.Name));
        return Ui.Note("warn", IconKind.TriangleAlert, title, items.Count > Most ? $"{names}\n…" : names);
    }
}
