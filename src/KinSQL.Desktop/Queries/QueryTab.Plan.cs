using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>How the server runs a statement, instead of its rows.</summary>
public sealed partial class QueryTab
{
    /// <summary>The plan is seen, and not the results.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRun), nameof(ShowsAnalyze))]
    public partial bool IsPlan { get; set; }

    [ObservableProperty] public partial QueryPlan? Plan { get; private set; }
    [ObservableProperty] public partial string PlanProblem { get; private set; } = "";

    /// <summary>Whether the server can run the query to measure it. It is not known until it is asked.</summary>
    [ObservableProperty] public partial bool CanMeasure { get; private set; } = true;

    /// <summary>What the user chose. Before that, in production nothing runs only to be measured.</summary>
    public bool Measures
    {
        get => field && _chose || !_chose && Connection?.Profile.Environment != DatabaseEnvironment.Production;
        set => (field, _chose) = (value, true);
    }

    private bool _chose;

    public bool ShowsRun => IsIdle && !IsPlan;
    public bool ShowsAnalyze => IsIdle && IsPlan;

    /// <summary>Analyzes the statement where the caret is, or what is selected.</summary>
    public async Task AnalyzeAsync(int caret, string selection)
    {
        if (IsRunning) return;
        IsPlan = true;
        if (Connection is not { } connection)
        {
            Status = T.ChooseConnection;
            return;
        }
        await BusyAsync(async () =>
        {
            (Plan, PlanProblem) = (null, "");
            IReadOnlyList<ParameterValue>? values = null;
            try
            {
                var text = selection;
                var statements = selection.Trim().Length > 0 ? SqlScript.Split(selection, Document.Dialect.Syntax) : await Document.StatementsAsync();
                if (selection.Trim().Length == 0) text = Document.Text.Text;
                else if (statements.Count != 1) throw new InvalidOperationException(T.AnalyzeOne);
                if (SqlScript.At(statements, selection.Trim().Length > 0 ? 0 : caret) is not { } one) throw new QueryRefusedException(new(RefusalReason.Empty));
                var sql = one.In(text);
                var marks = (await FindParametersAsync([sql]))[0];
                if (await AskValuesAsync([(sql, marks)], connection, T.Analyze) is not { } all) throw new OperationCanceledException();
                values = all[0];
                if (!connection.IsConnected && !await _host.ConnectAsync(connection)) throw new InvalidOperationException(T.NotConnectedYet);
                Status = T.Analyzing;
                var session = await SessionAsync(connection);
                if (session.Transaction != TransactionState.None) throw new InvalidOperationException(T.PlanInTransaction);
                CanMeasure = session.CanMeasurePlans;
                var isRead = Document.Dialect.RefuseToRead(SqlParameters.Mask(sql, marks)) == null;
                var measures = Measures && CanMeasure && isRead;
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(_waiting!.Token);
                if (_host.Limit is { } most) stop.CancelAfter(most);
                Plan = await Task.Run(async () => ParameterTexts.Hide(await session.PlanAsync(sql, measures, stop.Token, values), values));
                Status = measures ? T.PlanMeasured : Measures && CanMeasure && !isRead ? T.PlanNotMeasured : T.PlanEstimated;
            }
            catch (OperationCanceledException)
            {
                PlanProblem = Status = T.CanceledTitle;
            }
            catch (Exception error)
            {
                PlanProblem = Status = ParameterTexts.Hide(Errors.Describe(error), values);
            }
        });
    }
}
