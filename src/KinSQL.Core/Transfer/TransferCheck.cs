using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Transfer;

/// <summary>What was found in a column.</summary>
/// <param name="Values">The lines are numbers of rows, in the order in which they were read.</param>
/// <param name="Changed">The values that would be kept in another way.</param>
public sealed record TransferColumnReport(CsvColumnReport Values, long Changed, string ChangedExample);

/// <summary>What was found about a unique key of the destination.</summary>
/// <param name="IsComplete">All its columns get a value from the source. If not, nothing was looked for.</param>
/// <param name="Repeated">The rows with the same key as an earlier one. Null if it was not looked for.</param>
/// <param name="Rows">The first ones of them.</param>
/// <param name="Compared">How many keys were looked for in the destination.</param>
/// <param name="ComparedAll">They are all the keys of the rows that were read.</param>
/// <param name="Existing">How many rows of the destination have one of them.</param>
/// <param name="Example">The key of the first one.</param>
/// <param name="Error">Why they could not be looked for.</param>
public sealed record TransferKeyReport(TableKey Key, bool IsComplete, long? Repeated, IReadOnlyList<long> Rows, long Compared, bool ComparedAll, long Existing, string Example, Exception? Error = null);

/// <summary>What is known of a transfer without writing anything. It never says that it would go well.</summary>
/// <param name="Outcome">Only if it is complete were all the rows of the source read.</param>
/// <param name="Rows">The ones that were read.</param>
/// <param name="Wrong">The ones with some value that the destination does not admit.</param>
/// <param name="FirstWrong">The first one that would fail, as far as it is known, or 0.</param>
/// <param name="Columns">For each column of the source, or null if it is left out.</param>
/// <param name="IsTimedOut">It was stopped because of the limit of time.</param>
public sealed record TransferReport(QueryOutcome Outcome, long Rows, long Wrong, long FirstWrong, IReadOnlyList<TransferColumnReport?> Columns, IReadOnlyList<TransferKeyReport> Keys, bool IsTimedOut, Exception? Error)
{
    public bool IsWhole => Outcome == QueryOutcome.Complete;

    /// <summary>
    /// At least how many rows would fail. Of a key that the destination has, the first row fails and also the ones that repeat it. Of several keys,
    /// only the worst one counts, because they can be the same rows.
    /// </summary>
    public long Failing => Wrong + Keys.Select(key => (key.Repeated ?? 0) + key.Existing).DefaultIfEmpty().Max();
}

/// <summary>
/// Reads the rows of a transfer and says which ones the destination would not admit. Both sessions only read, and that is how the server keeps
/// them. The rows never stay in memory.
/// </summary>
public sealed class TransferCheck : IDisposable
{
    private const int Shown = 3;
    private const int LongestExample = 200;

    /// <summary>The most keys that are looked for in the destination, for each unique key.</summary>
    public const int MaxCompared = 100_000;

    private sealed class ColumnState(ValueCheck check)
    {
        public ValueCheck Check { get; } = check;
        public long Right { get; set; }
        public long Wrong { get; set; }
        public CsvProblem Problem { get; set; }
        public List<long> Rows { get; } = [];
        public string Example { get; set; } = "";
        public long Changed { get; set; }
        public string ChangedExample { get; set; } = "";

        public TransferColumnReport Report() => new(new(Right, Wrong, Problem, Rows, Example), Changed, ChangedExample);
    }

    private sealed class KeyState(TableKey key, int[]? columns) : IDisposable
    {
        public TableKey Key { get; } = key;
        /// <summary>Where each part is in the source, or null if some part comes from somewhere else.</summary>
        public int[]? Columns { get; } = columns;
        public RepeatedKeys? Repeated { get; } = columns == null ? null : new();
        public ResultStore Values { get; } = new([]);
        public long Count { get; set; }

        public void Dispose()
        {
            Repeated?.Dispose();
            Values.Dispose();
        }
    }

    private readonly TransferPlan _plan;
    private readonly int _maxCompared;
    private readonly ColumnState?[] _columns;
    private readonly KeyState[] _keys;
    private readonly IncrementalKey _key = new();
    private readonly RowWriter _values = new();
    private readonly int[] _ends;
    private long _rows;
    private long _compared;
    private long _wrong;
    private long _firstWrong;

    public TransferCheck(TransferPlan plan, int maxCompared = MaxCompared)
    {
        (_plan, _maxCompared) = (plan, maxCompared);
        _columns = [.. plan.Columns.Select((column, i) => column == null ? null : new ColumnState(new(plan.Types[i], plan.TypeOf(column), plan.Target.NeedsValue(column))))];
        _keys = [.. plan.Target.Table.Keys.Select(key => new KeyState(key, Places(key)))];
        _ends = new int[plan.Columns.Count + 1];

        int[]? Places(TableKey key)
        {
            var places = key.Columns.Select(name => plan.Columns.Index().Where(column => column.Item?.Name == name).Select(column => column.Index).DefaultIfEmpty(-1).First()).ToArray();
            return places.Contains(-1) ? null : places;
        }
    }

    /// <summary>The rows that were read until now. It can be asked from another thread, like the next one.</summary>
    public long Rows => Volatile.Read(ref _rows);

    /// <summary>The keys that were looked for in the destination until now.</summary>
    public long Compared => Volatile.Read(ref _compared);

    /// <param name="source">It only reads, and it is not doing anything else.</param>
    /// <param name="sql">What gives the rows, with the columns of the plan in their order.</param>
    /// <param name="target">Another one, that also only reads.</param>
    /// <param name="limit">How long the query can take, or null.</param>
    /// <exception cref="QueryRefusedException">The query could change something, or a session could.</exception>
    public async Task<TransferReport> RunAsync(SqlSession source, string sql, IReadOnlyList<ParameterValue>? values, SqlSession target, TimeSpan? limit, CancellationToken cancel)
    {
        if (target.CanWrite) throw new InvalidOperationException("The session of the destination has to be one that only reads");
        var run = source.Check(sql, this, values);
        var isTimedOut = false;
        using var timer = new Timer(_ =>
        {
            isTimedOut = true;
            run.Cancel();
        });
        if (limit is { } most) timer.Change(most, Timeout.InfiniteTimeSpan);
        QueryOutcome outcome;
        await using (cancel.Register(run.Cancel)) outcome = await run.Completion;
        timer.Change(Timeout.Infinite, Timeout.Infinite);
        return await Task.Run(async () =>
        {
            var keys = new List<TransferKeyReport>();
            foreach (var key in _keys) keys.Add(await ReportAsync(key, target, outcome == QueryOutcome.Complete, cancel));
            var first = keys.SelectMany(key => key.Rows).Append(_firstWrong).Where(row => row > 0).DefaultIfEmpty().Min();
            // Stopping in the second part also leaves something without looking at it.
            var isStopped = cancel.IsCancellationRequested && outcome == QueryOutcome.Complete;
            return new TransferReport(isStopped ? QueryOutcome.Canceled : outcome, _rows, _wrong, first, [.. _columns.Select(column => column?.Report())], keys, isTimedOut && outcome == QueryOutcome.Canceled, run.Error);
        }, CancellationToken.None);
    }

    internal void Start(IReadOnlyList<ResultColumn> columns)
    {
        // Somebody could have changed the table since the plan was made.
        if (columns.Count != _plan.Source.Count || columns.Zip(_plan.Source).Any(pair => pair.First.Name != pair.Second.Name))
            throw new InvalidOperationException("The source does not have the same columns as before");
    }

    internal void Add(ReadOnlySpan<byte> row)
    {
        var number = Volatile.Read(ref _rows) + 1;
        var cells = new CellReader(row);
        var isWrong = false;
        for (var i = 0; i < _columns.Length; i++)
        {
            cells.Next();
            _ends[i + 1] = cells.Position;
            if (_columns[i] is not { } column) continue;
            var (problem, changes) = column.Check.Check(cells);
            if (problem == CsvProblem.None)
            {
                column.Right++;
                if (changes && column.Changed++ == 0) column.ChangedExample = cells.Text(LongestExample);
                continue;
            }
            isWrong = true;
            if (column.Wrong++ == 0) (column.Problem, column.Example) = (problem, cells.IsNull ? "NULL" : cells.Text(LongestExample));
            if (column.Rows.Count < Shown) column.Rows.Add(number);
        }
        if (isWrong && _wrong++ == 0) _firstWrong = number;
        // A row that does not go in leaves its key free.
        if (!isWrong)
        {
            foreach (var key in _keys) AddKey(key, row, number);
        }
        Volatile.Write(ref _rows, number);
    }

    private void AddKey(KeyState key, ReadOnlySpan<byte> row, long number)
    {
        if (key.Columns is not { } columns) return;
        foreach (var i in columns)
        {
            // Two NULL are not equal, so they are never repeated.
            if (Cell(row, i).IsNull) return;
        }
        var isCompared = key.Values.RowCount < _maxCompared;
        _values.Clear();
        foreach (var i in columns)
        {
            var cell = Cell(row, i);
            _columns[i]!.Check.AddToKey(cell, _key);
            if (cell.IsBinary) _values.Bytes(cell.Value);
            else _values.Utf8(cell.Value);
        }
        key.Repeated!.Add(_key.Finish(), number);
        key.Count++;
        if (isCompared) key.Values.Add(_values);
    }

    private CellReader Cell(ReadOnlySpan<byte> row, int column)
    {
        var cell = new CellReader(row[_ends[column].._ends[column + 1]]);
        cell.Next();
        return cell;
    }

    private async Task<TransferKeyReport> ReportAsync(KeyState key, SqlSession target, bool isWhole, CancellationToken cancel)
    {
        if (key.Columns == null) return new(key.Key, false, null, [], 0, false, 0, "");
        long? repeated = null;
        IReadOnlyList<long> rows = [];
        var (compared, existing, example) = (0L, 0L, "");
        try
        {
            (repeated, rows) = key.Repeated!.Find(Shown, cancel);
            // If the source failed or was stopped, more waiting is not what was asked for.
            if (isWhole)
            {
                var columns = key.Key.Columns.Select(name => _plan.Target.Table.Columns.First(column => column.Name == name)).ToList();
                // A key that is repeated in the source can be looked for twice, and it is still one row of the destination.
                var known = new HashSet<UInt128>();
                while (compared < key.Values.RowCount)
                {
                    var (next, found) = await target.FindKeysAsync(_plan.Target.Item, columns, key.Values, compared, cancel);
                    if (found.Count > 0 && existing == 0) example = string.Join(", ", found[0]);
                    Volatile.Write(ref _compared, _compared + next - compared);
                    (compared, existing) = (next, existing + found.Count(row => known.Add(KeyOf(row))));
                }
            }
            return new(key.Key, true, repeated, rows, compared, compared == key.Count, existing, example);
        }
        catch (Exception error)
        {
            return new(key.Key, true, repeated, rows, compared, false, existing, example, cancel.IsCancellationRequested ? null : error);
        }
    }

    private UInt128 KeyOf(string?[] row)
    {
        foreach (var value in row) _key.Add(0, System.Text.Encoding.UTF8.GetBytes(value ?? ""), 0);
        return _key.Finish();
    }

    public void Dispose()
    {
        foreach (var key in _keys) key.Dispose();
        _key.Dispose();
    }
}
