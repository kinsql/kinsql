using Avalonia.Automation;
using Avalonia.Controls;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Transfer;

/// <summary>What a check found, what it means for what was chosen, and what is not known. It never says that it will go well.</summary>
internal sealed class TransferResult : StackPanel
{
    private const int LongestExample = 60;
    private static readonly Texts T = Texts.Current;

    /// <param name="most">How many rows can be left out.</param>
    public TransferResult(TransferPlan plan, TransferReport report, ImportPolicy policy, long most, TimeSpan? limit, IReadOnlyList<ParameterValue>? values)
    {
        Name = "TransferResult";
        Spacing = 12;
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        var complete = report.Keys.Where(key => key.IsComplete).ToList();
        var facts = new Grid { ColumnDefinitions = new("*,12,*,12,*,12,*") };
        facts.Children.AddRange([
            Fact(T.TransferRowsRead, T.Count(report.Rows)),
            Fact(T.TransferWrongValues, T.Count(report.Wrong)).At(2),
            Fact(T.TransferRepeated, complete.Any(key => key.Repeated != null) ? T.Count(complete.Sum(key => key.Repeated ?? 0)) : "—").At(4),
            Fact(T.TransferExisting, complete.Any(key => key.Compared > 0) ? T.Count(complete.Sum(key => key.Existing)) : "—").At(6)]);
        Children.Add(facts);

        if (!report.IsWhole)
        {
            var reason = report.Error != null ? ParameterTexts.Hide(Errors.Describe(report.Error), values) : report.IsTimedOut && limit is { } time ? T.LimitReached(time) : T.TransferWasStopped;
            Children.Add(Ui.Note(report.Outcome == QueryOutcome.Canceled ? "warn" : "bad", IconKind.TriangleAlert, T.TransferPartial, T.TransferPartialText(report.Rows, reason)));
        }
        var read = report.IsWhole ? T.TransferAllRead(report.Rows) : "";
        if (report.Failing == 0) Children.Add(Ui.Note("info", IconKind.Info, T.TransferNothingFound, read));
        else Children.Add(Ui.Note("bad", IconKind.CircleAlert, T.TransferWouldFail(report.Failing), read));
        Children.Add(Ui.Text(policy == ImportPolicy.AllOrNothing ? T.TransferUndoesAll(report.FirstWrong) : report.Failing > most ? T.TransferGoesOverMost(most) : T.TransferLeavesOut(most)));

        var found = Ui.Column(8);
        for (var i = 0; i < report.Columns.Count; i++)
        {
            if (report.Columns[i] is not { } column) continue;
            var name = plan.Columns[i]!.Name;
            if (column.Values.Wrong > 0) Add(found, "bad", T.RowsWithProblem(column.Values.Wrong, name, column.Values.Problem), T.TransferRowsAndExample(column.Values.Lines, OneLine(column.Values.Example)));
            if (column.Changed > 0) Add(found, "warn", T.TransferChanged(name, column.Changed), T.TransferExampleOnly(OneLine(column.ChangedExample)));
        }
        foreach (var key in complete)
        {
            if (key.Repeated > 0) Add(found, "bad", T.TransferRepeatedKey(key.Key.Name, key.Repeated.Value), T.TransferRowsAndExample(key.Rows, ""));
            if (key.Existing > 0) Add(found, "bad", T.TransferExistingKey(key.Key.Name, key.Existing), T.TransferExampleOnly(OneLine(key.Example)));
        }
        if (found.Children.Count > 0) Children.Add(found);

        var unknown = Ui.Column(4, Ui.Text(T.TransferUnknown, "bold"), Ui.Text(T.TransferUnknownText));
        foreach (var line in Unknown(plan, report)) unknown.Children.Add(Ui.Text(line, "ink2"));
        Children.Add(Ui.Card(unknown, 14));
    }

    private static IEnumerable<string> Unknown(TransferPlan plan, TransferReport report)
    {
        var target = plan.Target;
        foreach (var key in report.Keys)
        {
            var name = key.Key.Name;
            if (!key.IsComplete)
            {
                yield return T.TransferKeyNotWhole(name);
                continue;
            }
            if (key.Repeated == null) yield return T.TransferRepeatedNotLooked(name);
            if (key.Error != null) yield return T.TransferKeyNotFound(name, Errors.Describe(key.Error));
            else if (!key.ComparedAll) yield return key.Compared == 0 ? T.TransferKeyNotCompared(name) : T.TransferKeysCompared(name, key.Compared);
            if (key.Key.Columns.Any(target.LooseColumns.Contains)) yield return T.TransferKeyIsLoose(name);
            if (report.Columns.Index().Any(column => column.Item is { Changed: > 0 } && key.Key.Columns.Contains(plan.Columns[column.Index]!.Name))) yield return T.TransferKeyChanges(name);
        }
        foreach (var index in TransferForm.OtherUnique(target)) yield return T.TransferIndexNotChecked(index);
        var hidden = plan.Fits.Index().Where(fit => fit.Item is { CanCheck: false }).Select(fit => plan.Columns[fit.Index]!.Name);
        if (string.Join(", ", hidden) is { Length: > 0 } columns) yield return T.TransferColumnsNotChecked(columns);
    }

    private static Border Fact(string name, string value) => Ui.Card(Ui.Column(2, Ui.Text(name, "small muted"), Ui.Line(value, "metric")), 12);

    private static void Add(StackPanel list, string tone, string title, string text) => list.Children.Add(Ui.Column(0, Ui.Text(title, $"bold {tone}"), Ui.Text(text, "small ink2")));

    private static string OneLine(string text) => (text.Length > LongestExample ? text[..LongestExample] + "…" : text).ReplaceLineEndings(" ");
}
