using Avalonia.Threading;
using AvaloniaEdit.Document;
using KinSQL.Core.Sql;

namespace KinSQL.Desktop.Editor;

/// <summary>A text and what is known of its statements. Long texts are read in the background.</summary>
public sealed class SqlDocument
{
    private const int ShortText = 40_000;

    private readonly DispatcherTimer _timer;
    private SqlDialect _dialect;
    private ITextSourceVersion? _read;

    public SqlDocument(SqlDialect dialect, string text = "")
    {
        _dialect = dialect;
        _timer = new(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { _timer!.Stop(); _ = ReadAsync(); });
        _timer.Stop();
        Text = new TextDocument(text);
        Text.Changed += OnChanged;
        Refresh();
    }

    public TextDocument Text { get; }
    public SqlOutline Outline { get; private set; } = SqlOutline.Empty;

    public SqlDialect Dialect
    {
        get => _dialect;
        set
        {
            if (_dialect == value) return;
            _dialect = value;
            _read = null;
            Refresh();
        }
    }

    /// <summary>The colors of the text can be different.</summary>
    public event Action? OutlineChanged;

    private void OnChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (Text.TextLength > ShortText) Outline.Move(e.Offset, e.RemovalLength, e.InsertionLength);
        Refresh();
    }

    private void Refresh()
    {
        _timer.Stop();
        if (Text.TextLength > ShortText) _timer.Start();
        else Use(SqlOutline.Read(Text.Text, _dialect.Syntax), Text.Version);
    }

    private void Use(SqlOutline outline, ITextSourceVersion version)
    {
        (Outline, _read) = (outline, version);
        OutlineChanged?.Invoke();
    }

    private async Task ReadAsync()
    {
        var (snapshot, dialect) = (Text.CreateSnapshot(), _dialect);
        var outline = await Task.Run(() => SqlOutline.Read(snapshot.Text, dialect.Syntax));
        // If it changed, it will be read again.
        if (IsCurrent(snapshot.Version) && dialect == _dialect) Use(outline, snapshot.Version);
    }

    private bool IsCurrent(ITextSourceVersion? version) => version != null && version.BelongsToSameDocumentAs(Text.Version) && version.CompareAge(Text.Version) == 0;

    /// <summary>The statements of the text as it is now.</summary>
    public async Task<IReadOnlyList<Statement>> StatementsAsync()
    {
        while (!IsCurrent(_read)) await ReadAsync();
        return Outline.Statements;
    }
}
