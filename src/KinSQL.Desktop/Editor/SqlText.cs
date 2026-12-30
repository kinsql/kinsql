using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Design;

namespace KinSQL.Desktop.Editor;

/// <summary>Shows SQL with its colors. It can be selected, and not changed.</summary>
internal sealed class SqlText : SelectableTextBlock
{
    /// <summary>With more, the colors would make the window wait.</summary>
    private const int MaxColored = 40_000;

    private readonly SqlDialect _dialect;
    private string _sql;

    public SqlText(SqlDialect dialect, string sql = "")
    {
        (_dialect, _sql) = (dialect, sql);
        TextWrapping = TextWrapping.Wrap;
        this.With("mono");
        this.Named("SQL");
        ActualThemeVariantChanged += (_, _) => Show();
        AttachedToVisualTree += (_, _) => Show();
    }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public string Sql
    {
        get => _sql;
        set
        {
            if (_sql == value) return;
            _sql = value;
            Show();
        }
    }

    private void Show()
    {
        Inlines?.Clear();
        if (_sql.Length > MaxColored)
        {
            Text = _sql;
            return;
        }
        var palette = SqlPalette.For(this);
        var scanner = new SqlScanner(_sql, _dialect.Syntax);
        var runs = new InlineCollection();
        while (scanner.Next())
        {
            var run = new Run(scanner.Text.ToString());
            if (SqlColorizer.BrushOf(_dialect, scanner.Kind, scanner.Text, _sql.AsSpan(scanner.End), palette) is { } brush) run.Foreground = brush;
            runs.Add(run);
        }
        Inlines = runs;
    }
}
