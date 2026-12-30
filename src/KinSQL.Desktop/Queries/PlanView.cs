using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using KinSQL.Core.Admin;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Queries;

/// <summary>The steps of a query, what each one takes and what it does.</summary>
internal sealed class PlanView : UserControl
{
    private static readonly Texts T = Texts.Current;

    private sealed record Step(PlanNode Node, int Level);

    private readonly Panel _badge = new();
    private readonly ComboBox _choice;
    private readonly Button _copy;
    private readonly ContentControl _body = new();
    private readonly HashSet<PlanNode> _closed = new(ReferenceEqualityComparer.Instance);
    private DataList<Step>? _steps;
    private Border _aside = new();
    private QueryTab? _tab;
    private bool _changing;

    public PlanView()
    {
        this.Paint(BackgroundProperty, "Surface");
        _choice = Ui.Choice(["EXPLAIN ANALYZE", "EXPLAIN"], 0, chosen => { if (!_changing && _tab is { } tab) tab.Measures = chosen == 0; }, "mono").Named(T.PlanChoice);
        (_choice.Name, _choice.Width) = ("PlanChoice", 170);
        _copy = Ui.Button(T.CopyPlan, () => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(_tab?.Plan?.Text ?? ""), IconKind.Copy, name: "CopyPlanButton");
        var back = Ui.Button(T.BackToResults, () => { if (_tab is { } tab) tab.IsPlan = false; }, IconKind.X, "ghost small", "ClosePlanButton");
        Content = new DockPanel { Children = { new Border { Child = Ui.Spread(Ui.Row(8, Ui.Line(T.PlanTitle, "section"), _badge), _choice, _copy, back) }.With("bar").Docked(Dock.Top), _body } };
    }

    /// <summary>What analyzes it from the keyboard.</summary>
    public string Keys { get; set; } = "";

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_tab != null) _tab.PropertyChanged -= OnChanged;
        _tab = DataContext as QueryTab;
        if (_tab != null) _tab.PropertyChanged += OnChanged;
        Show();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QueryTab.IsPlan) or nameof(QueryTab.IsRunning) or nameof(QueryTab.Connection)) Show();
    }

    private void Show()
    {
        if (_tab is not { IsPlan: true } tab) return;
        _changing = true;
        _choice.SelectedIndex = tab.Measures ? 0 : 1;
        _choice.IsVisible = tab.CanMeasure && tab.Connection is not { Provider.IsFile: true };
        _choice.IsEnabled = tab.IsIdle;
        _changing = false;
        _badge.Children.Clear();
        _copy.IsVisible = tab.Plan != null;
        if (tab.Plan is not { } plan)
        {
            _body.Content = tab.IsRunning ? Ui.Empty(T.Analyzing) : tab.PlanProblem.Length > 0 ? Ui.Empty(T.PlanFailed, tab.PlanProblem) : Ui.Empty(T.NoPlanYet, T.NoPlanYetText(Keys));
            return;
        }
        _badge.Children.Add(Ui.Badge(plan.IsMeasured ? T.RealFigures : T.OnlyEstimates, plan.IsMeasured ? "info" : ""));
        _closed.Clear();
        var nodes = plan.Roots.SelectMany(root => root.All()).ToList();
        _steps = MakeList(plan, nodes);
        _aside = new Border { Width = 332 }.With("aside").Paint(Border.BackgroundProperty, "SurfaceSubtle");
        var page = new DockPanel();
        if (Figures(plan) is { } figures) page.Children.Add(figures.Docked(Dock.Top));
        page.Children.Add(_aside.Docked(Dock.Right));
        var note = Ui.Row(7, Ui.Icon(IconKind.Info, "ink2"), Ui.Text(plan.IsMeasured ? T.PlanTimesNote : T.PlanEstimatesNote, "small ink2"));
        note.Margin = new(14, 10);
        page.Children.Add(note.Docked(Dock.Bottom));
        page.Children.Add(_steps);
        _body.Content = page;
        ShowSteps(plan);
        // What takes the longest by itself is what is looked for.
        var slowest = plan.IsMeasured ? nodes.MaxBy(node => (node.Time ?? 0) * (node.Loops ?? 1) - node.Children.Sum(child => (child.Time ?? 0) * (child.Loops ?? 1))) : nodes.FirstOrDefault(node => node.Kind == PlanKind.Scan);
        _steps.Selected = _steps.List.Items.OfType<Step>().FirstOrDefault(step => ReferenceEquals(step.Node, slowest)) ?? _steps.List.Items.OfType<Step>().FirstOrDefault();
        ShowDetail(_steps.Selected);
    }

    private static Border? Figures(QueryPlan plan)
    {
        var root = plan.Roots.Count > 0 ? plan.Roots[0] : null;
        var figures = new List<(string, string)>();
        if (plan.Planning is { } planning) figures.Add((T.PlanningTime, T.Milliseconds(planning)));
        if (plan.Execution is { } execution) figures.Add((T.ExecutionTime, T.Milliseconds(execution)));
        if (plan.IsMeasured && root?.Rows is { } rows) figures.Add((T.RealRows, Rows(rows)));
        if (root?.EstimatedRows is { } estimated) figures.Add((T.EstimatedRows, Rows(estimated)));
        if (!plan.IsMeasured && root?.Cost is { } cost) figures.Add((T.EstimatedCost, T.Decimal(cost, 2)));
        if (figures.Count == 0) return null;
        var grid = new Grid();
        foreach (var (name, value) in figures)
        {
            var at = grid.ColumnDefinitions.Count;
            grid.ColumnDefinitions.Add(new(GridLength.Star));
            var figure = Ui.Line(value, "mono");
            (figure.FontSize, figure.LineHeight) = (17, 25);
            grid.Children.Add(new Border { Padding = new(16, 10), BorderThickness = new(at == 0 ? 0 : 1, 0, 0, 0), Child = Ui.Column(0, Ui.Line(name, "small ink2"), figure) }.Paint(Border.BorderBrushProperty, "Line").At(at));
        }
        return new Border { Child = grid, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BorderBrushProperty, "Line");
    }

    private static string Rows(double rows) => rows == Math.Floor(rows) || rows >= 100 ? T.Count((long)Math.Round(rows)) : T.Decimal(rows, 2);

    private DataList<Step> MakeList(QueryPlan plan, List<PlanNode> nodes)
    {
        List<ListColumn<Step>> columns = [new(T.Operation, "*", step => StepOf(plan, step))];
        if (plan.IsMeasured)
        {
            columns.Add(new(T.TimeMs, "105", step => Ui.Line(step.Node.Time is { } time ? T.Decimal(time, 3) : "–", "mono")));
            columns.Add(new(T.RowsWord, "90", step => Ui.Line(step.Node.Rows is { } rows ? Rows(rows) : "–", "mono")));
            columns.Add(new(T.LoopsWord, "78", step => Ui.Line(step.Node.Loops is { } loops ? Rows(loops) : "–", "mono")));
        }
        else
        {
            if (nodes.Any(node => node.EstimatedRows != null)) columns.Add(new(T.EstimatedRows, "130", step => Ui.Line(step.Node.EstimatedRows is { } rows ? Rows(rows) : "–", "mono")));
            if (nodes.Any(node => node.Cost != null)) columns.Add(new(T.CostWord, "105", step => Ui.Line(step.Node.Cost is { } cost ? T.Decimal(cost, 2) : "–", "mono")));
        }
        return new(T.PlanTitle, columns, "tall") { Name = "PlanSteps", Chosen = ShowDetail, Opened = step => Toggle(plan, step.Node) };
    }

    private DockPanel StepOf(QueryPlan plan, Step step)
    {
        var node = step.Node;
        Control arrow = new Panel { Width = 18 };
        if (node.Children.Count > 0)
        {
            var button = Ui.Button(T.ExpandStep, () => Toggle(plan, node), _closed.Contains(node) ? IconKind.ChevronRight : IconKind.ChevronDown, "ghost small");
            (button.Width, button.Height, button.MinWidth, button.MinHeight, button.Padding) = (18, 24, 18, 24, new(0));
            arrow = button;
        }
        var detail = node.Detail.Length > 0 ? node.Detail : T.Name(node.Kind);
        var words = Ui.Column(0, Ui.Line(node.Operation, "bold"));
        if (detail.Length > 0) words.Children.Add(Ui.Line(detail, "small mono ink2"));
        words.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var signs = Ui.Row(8, arrow, Ui.Icon(IconOf(node.Kind), "ink2"));
        signs.Margin = new(step.Level * 19, 0, 9, 0);
        return new DockPanel { Children = { signs.Docked(Dock.Left), words } };
    }

    private static IconKind IconOf(PlanKind kind) => kind switch
    {
        PlanKind.Scan => IconKind.PanelsTopLeft,
        PlanKind.IndexScan => IconKind.Key,
        PlanKind.Join => IconKind.Link,
        PlanKind.Sort => IconKind.ArrowDownWideNarrow,
        PlanKind.Group => IconKind.Layers,
        PlanKind.Filter => IconKind.Filter,
        PlanKind.Limit => IconKind.AlignLeft,
        _ => IconKind.ListTree,
    };

    private void Toggle(QueryPlan plan, PlanNode node)
    {
        if (node.Children.Count == 0) return;
        if (!_closed.Remove(node)) _closed.Add(node);
        ShowSteps(plan);
    }

    private void ShowSteps(QueryPlan plan)
    {
        var steps = new List<Step>();
        foreach (var root in plan.Roots) Add(root, 0);
        _steps!.Show(steps, step => step.Node);

        void Add(PlanNode node, int level)
        {
            steps.Add(new(node, level));
            if (_closed.Contains(node)) return;
            foreach (var child in node.Children) Add(child, level + 1);
        }
    }

    private void ShowDetail(Step? step)
    {
        if (step == null || _tab?.Connection is not { } connection) return;
        var node = step.Node;
        var details = new List<(string, string)>();
        if (node.Table.Length > 0) details.Add((T.Relation, node.Table));
        if (node.Index.Length > 0) details.Add((T.IndexWord, node.Index));
        if (node.EstimatedRows is { } estimated) details.Add((T.EstimatedRows, Rows(estimated)));
        if (node.Rows is { } rows) details.Add((T.ReturnedRows, Rows(rows)));
        if (node.Discarded is { } discarded) details.Add((T.DiscardedRows, Rows(discarded)));
        if (node.Cost is { } cost) details.Add((T.EstimatedCost, T.Decimal(cost, 2)));
        var content = Ui.Column(10, Ui.Row(9, Ui.Icon(IconOf(node.Kind), "accent"), Ui.Line(node.Operation, "section")));
        if (details.Count > 0) content.Children.Add(Ui.Details([.. details]));
        else if (node.Detail.Length > 0) content.Children.Add(Ui.Text(node.Detail, "mono ink2"));
        if (node.Match.Length > 0) content.Children.AddRange([Ui.Text(T.MatchApplied, "bold"), Code(node.Match)]);
        if (node.Filter.Length > 0) content.Children.AddRange([Ui.Text(T.FilterApplied, "bold"), Code(node.Filter)]);
        _aside.Child = Ui.Scroll(content, 15);

        Border Code(string sql) => new Border { Child = new SqlText(connection.Provider.Dialect, sql) }.With("code");
    }
}
