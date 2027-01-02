using System.Text;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Transfer;

public enum ImportPolicy
{
    /// <summary>An error undoes everything.</summary>
    AllOrNothing,
    /// <summary>
    /// What went well is saved on the way. A script stops at the first error. Of a list of rows, the wrong ones are left out.
    /// </summary>
    KeepGood,
}

public enum ImportOutcome
{
    Complete,
    /// <summary>It was asked to stop, and it is known what was saved.</summary>
    Canceled,
    Failed,
    /// <summary>The connection was lost while something was being saved.</summary>
    Unknown,
}

/// <param name="Saved">The statements or rows that are saved for sure.</param>
/// <param name="Doubtful">The ones after them of which it is not known.</param>
/// <param name="Line">Where in the file it stopped, or 0.</param>
public sealed record ImportResult(ImportOutcome Outcome, long Saved, long Doubtful = 0, long Line = 0, Exception? Error = null);

/// <summary>How far it is. It can be read from another thread.</summary>
public sealed class ImportProgress
{
    private long _done;
    private long _rejected;

    /// <summary>The statements or rows that the server accepted. With all or nothing, they are not saved until the end.</summary>
    public long Done { get => Volatile.Read(ref _done); set => Volatile.Write(ref _done, value); }

    /// <summary>The rows that the server did not accept.</summary>
    public long Rejected { get => Volatile.Read(ref _rejected); set => Volatile.Write(ref _rejected, value); }
}

/// <summary>What a script has, to tell the user before running it.</summary>
/// <param name="Committing">Statements that the server saves at once, so everything cannot be undone.</param>
public sealed record ScriptSummary(long Statements, long Broad, long Committing)
{
    /// <summary>The first parameter, like :name, and the line of its statement. It is empty if there is none.</summary>
    public (string Name, long Line) Parameter { get; init; } = ("", 0);

    /// <summary>Reads the whole file without running anything.</summary>
    /// <exception cref="ScriptException">There is something that cannot run.</exception>
    public static ScriptSummary Read(ScriptReader script, SqlDialect dialect, CancellationToken cancel)
    {
        long statements = 0, broad = 0, committing = 0;
        (string Name, long Line) parameter = ("", 0);
        while (script.Read())
        {
            cancel.ThrowIfCancellationRequested();
            var step = ScriptStep.Of(script, dialect);
            if (step.Kind == ScriptStepKind.Skip) continue;
            statements++;
            if (step.Info.IsBroad) broad++;
            if (step.Info.Commits) committing++;
            if (parameter.Line == 0 && SqlParameters.Find(script.Text, dialect.Syntax) is [var mark, ..]) parameter = (mark.Name(script.Text), script.Line);
            if (step.Kind == ScriptStepKind.Copy) ScriptStep.SkipRows(script);
        }
        return new(statements, broad, committing) { Parameter = parameter };
    }
}

internal enum ScriptStepKind { Run, Copy, Begin, Commit, Rollback, Skip }

internal readonly record struct ScriptStep(ScriptStepKind Kind, StatementInfo Info)
{
    /// <exception cref="ScriptException">It cannot run.</exception>
    public static ScriptStep Of(ScriptReader script, SqlDialect dialect)
    {
        if (script.IsClientCommand)
        {
            var command = script.Text.Split(' ')[0];
            // They only protect psql from the text of the file.
            if (command is @"\restrict" or @"\unrestrict") return new(ScriptStepKind.Skip, new(StatementKind.Read));
            throw new ScriptException(script.Line, $"{command} is an order for psql, not SQL");
        }
        if (dialect.ChangesHowTextsAreRead(script.Text)) throw new ScriptException(script.Line, "The file changes how the server reads the texts between quotes, and they could be read wrong");
        // A comment that the server runs says what it does inside.
        var info = dialect.Classify(dialect.WithoutComment(script.Text));
        if (info.Kind is not (StatementKind.Read or StatementKind.Write) && dialect.WithoutComment(script.Text) != script.Text)
            throw new ScriptException(script.Line, "A comment that the server runs controls a transaction");
        if (info.Kind is not (StatementKind.Read or StatementKind.Write))
            return new(info.Kind switch { StatementKind.Begin => ScriptStepKind.Begin, StatementKind.Commit => ScriptStepKind.Commit, _ => ScriptStepKind.Rollback }, info);
        if (info.Refusal is not { } refusal) return new(ScriptStepKind.Run, info);
        if (dialect.IsCopyFromFile(script.Text)) return new(ScriptStepKind.Copy, info);
        // An import decides by itself when it saves, and nobody else has to be kept waiting.
        if (dialect.IsSkippedInScripts(refusal)) return new(ScriptStepKind.Skip, info);
        throw new ScriptException(script.Line, $"{refusal.Reason} {refusal.Word}".TrimEnd());
    }

    /// <summary>The rows end with a line that only has \.</summary>
    public static void SkipRows(ScriptReader script)
    {
        while (NextRow(script, script.Line) != null) { }
    }

    public static string? NextRow(ScriptReader script, long line) =>
        script.ReadLine() switch { @"\." => null, null => throw new ScriptException(line, "The rows of COPY do not end"), var row => row };
}

/// <summary>Writes the INSERT statements for the rows of a file.</summary>
/// <param name="columns">For each value of a row, where it goes, or null if it is left out.</param>
/// <param name="emptyIsNull">A value without anything, not even quotes, is NULL. If not, it is an empty text.</param>
/// <param name="style">How the file writes dates and numbers. Without it, the values are sent as they are.</param>
public sealed class RowInserter(SqlDialect dialect, string schema, string table, IReadOnlyList<TableColumn?> columns, bool canUndo, bool emptyIsNull = true, ValueStyle? style = null)
{
    private readonly string _start =
        $"INSERT INTO {dialect.Write(schema)}.{dialect.Write(table)} ({string.Join(", ", columns.OfType<TableColumn>().Select(column => dialect.Write(column.Name)))}) VALUES ";

    // Without undoing, half of a statement could stay.
    internal int MaxRows => canUndo ? 500 : 1;
    internal static int MaxLength => 512 * 1024;
    internal bool CanUndo => canUndo;

    /// <exception cref="FormatException">The row does not fit in the table.</exception>
    internal string Row(IReadOnlyList<string?> values)
    {
        if (values.Count != columns.Count) throw new FormatException($"The row has {values.Count} values and not {columns.Count}");
        var text = new StringBuilder("(");
        for (var i = 0; i < values.Count; i++)
        {
            if (columns[i] is not { } column) continue;
            if (text.Length > 1) text.Append(", ");
            var value = values[i] ?? (emptyIsNull ? null : "");
            if (style != null && CsvValues.Read(value, column, style, emptyIsNull) is var read)
            {
                if (read.Problem != CsvProblem.None) throw new FormatException($"{column.Name} ({column.Type}) does not admit \"{value}\"");
                value = read.Value;
            }
            text.Append(value == null ? "NULL" : dialect.Literal(value, dialect.IsBinary(column.Type, value), column.Type));
        }
        return text.Append(')').ToString();
    }

    /// <summary>What is going to run, for a few rows. The ones that do not fit are left out.</summary>
    public string Preview(IEnumerable<IReadOnlyList<string?>> rows)
    {
        var texts = new List<string>();
        foreach (var row in rows)
        {
            try
            {
                texts.Add(Row(row));
            }
            catch (FormatException)
            {
            }
        }
        return Statement(texts);
    }

    internal string Statement(IEnumerable<string> rows) => _start + string.Join(",\n", rows);
}
