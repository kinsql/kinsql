using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;

namespace KinSQL.Desktop.Editor;

public enum SuggestionKind { Column, Table, View, Schema, Alias, Function, Keyword, Snippet }

/// <param name="Text">What is written if it is chosen.</param>
/// <param name="Owner">The table of a column.</param>
/// <param name="Comment">What whoever made it wrote about it.</param>
public sealed record Suggestion(SuggestionKind Kind, string Name, string Text, string Detail = "", string Owner = "", string Comment = "");

/// <summary>What can be written where the caret is.</summary>
internal static class Suggestions
{
    private const int MaxTables = 10;
    // A longer statement is data, like an INSERT with many rows.
    private const int MaxStatement = 60_000;

    /// <summary>The text of the statement where the caret is, and where it starts.</summary>
    public static (string Text, int Start) StatementAt(SqlDocument sql, int caret)
    {
        var (start, end) = (caret, caret);
        if (sql.Outline.At(caret) is { } statement && statement.Start <= caret)
        {
            (start, end) = (statement.Start, Math.Max(statement.End, caret));
            if (caret > statement.End)
            {
                if (caret - statement.End > MaxStatement) return ("", caret);
                // After its separator another one starts.
                var separator = sql.Text.GetText(statement.End, caret - statement.End).LastIndexOf(';');
                if (separator >= 0) start = statement.End + separator + 1;
            }
        }
        return end - start > MaxStatement ? ("", caret) : (sql.Text.GetText(start, end - start), start);
    }

    /// <returns>Where the word starts in the statement, and what it can be.</returns>
    public static async Task<(int Start, string Prefix, List<Suggestion> Items)> FindAsync(string statement, int caret, SqlDialect dialect, Catalog? catalog, string schema, IEnumerable<Storage.Snippet>? snippets = null)
    {
        var context = SqlContext.Read(statement, caret, dialect.Syntax);
        var items = new List<Suggestion>();
        var current = schema.Length > 0 ? schema : catalog?.DefaultSchema ?? "";
        switch (context.Place)
        {
            case SqlPlace.Nothing:
                break;
            case SqlPlace.Table when catalog != null:
                await AddObjectsAsync(items, catalog, current, dialect);
                await AddSchemasAsync(items, catalog, dialect);
                break;
            case SqlPlace.Member when catalog != null:
                await AddMembersAsync(items, context, catalog, current, dialect);
                break;
            case SqlPlace.Expression:
                if (catalog != null)
                {
                    foreach (var table in context.Tables.Take(MaxTables)) await AddColumnsAsync(items, catalog, table, current, dialect);
                    foreach (var table in context.Tables)
                    {
                        var name = table.Alias.Length > 0 ? table.Alias : table.Name;
                        items.Add(new(SuggestionKind.Alias, name, dialect.Write(name), table.Alias.Length > 0 ? table.Name : ""));
                    }
                }
                items.AddRange(SqlWords.Functions.Concat(dialect.OwnFunctions).Select(name => new Suggestion(SuggestionKind.Function, name, name)));
                items.AddRange(SqlWords.Keywords.Concat(dialect.OwnKeywords).Distinct().Select(name => new Suggestion(SuggestionKind.Keyword, name, name)));
                items.AddRange((snippets ?? []).Select(snippet => new Suggestion(SuggestionKind.Snippet, snippet.Name, snippet.Text, Comment: SnippetText.OneLine(snippet.Text, 160))));
                break;
        }
        return (context.Start, context.Prefix, [.. items.DistinctBy(item => (item.Kind, item.Name))]);
    }

    private static async Task AddMembersAsync(List<Suggestion> items, SqlContext context, Catalog catalog, string current, SqlDialect dialect)
    {
        var last = context.Qualifier[^1];
        if (context.Qualifier.Count > 1)
        {
            await AddColumnsAsync(items, catalog, new(context.Qualifier[^2], last, ""), current, dialect);
            return;
        }
        var table = context.Tables.FirstOrDefault(t => Same(t.Alias, last)) ?? context.Tables.FirstOrDefault(t => t.Alias.Length == 0 && Same(t.Name, last));
        if (table != null) await AddColumnsAsync(items, catalog, table, current, dialect);
        if (items.Count > 0) return;
        if ((await catalog.SchemasAsync()).FirstOrDefault(name => Same(name, last)) is { } schema) await AddObjectsAsync(items, catalog, schema, dialect);
    }

    private static async Task AddColumnsAsync(List<Suggestion> items, Catalog catalog, TableReference table, string current, SqlDialect dialect)
    {
        var schema = table.Schema.Length > 0 ? table.Schema : current;
        // The server is only asked about what exists, and with the exact name.
        var objects = await catalog.ObjectsAsync(schema);
        var known = objects.FirstOrDefault(o => o.Name == table.Name) ?? objects.FirstOrDefault(o => Same(o.Name, table.Name));
        if (known == null) return;
        var info = await catalog.TableAsync(schema, known.Name);
        items.AddRange(info.Columns.Select(column => new Suggestion(SuggestionKind.Column, column.Name, dialect.Write(column.Name), column.Type, known.Name, column.Comment)));
    }

    private static async Task AddObjectsAsync(List<Suggestion> items, Catalog catalog, string schema, SqlDialect dialect)
    {
        if (schema.Length == 0) return;
        items.AddRange((await catalog.ObjectsAsync(schema)).Select(o =>
            new Suggestion(o.Kind == ObjectKind.View ? SuggestionKind.View : SuggestionKind.Table, o.Name, dialect.Write(o.Name), schema)));
    }

    private static async Task AddSchemasAsync(List<Suggestion> items, Catalog catalog, SqlDialect dialect) =>
        items.AddRange((await catalog.SchemasAsync()).Select(name => new Suggestion(SuggestionKind.Schema, name, dialect.Write(name))));

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
