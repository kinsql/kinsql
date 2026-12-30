using System.Text;

namespace KinSQL.Desktop.Transfer;

/// <summary>The rows that the server did not accept, in a file next to the one that is read, to correct and import them.</summary>
internal sealed class RejectedRows(string source, char separator) : IDisposable
{
    private StreamWriter? _file;

    /// <summary>It is empty if there are none.</summary>
    public string Path { get; private set; } = "";

    public void Add(long line, IReadOnlyList<string?> values, string reason)
    {
        _file ??= Create();
        for (var i = 0; i < values.Count; i++) _file.Write($"{Quote(values[i])}{separator}");
        _file.Write($"{Quote($"{line}: {reason}")}\r\n");
    }

    private StreamWriter Create()
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(source))!;
        var name = System.IO.Path.GetFileNameWithoutExtension(source);
        for (var i = 1; ; i++)
        {
            var path = System.IO.Path.Combine(folder, $"{name}.rejected{(i == 1 ? "" : $"-{i}")}.csv");
            // What was there is not replaced.
            if (File.Exists(path)) continue;
            Path = path;
            return new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
        }
    }

    // Nothing and an empty text are different.
    private static string Quote(string? value) => value == null ? "" : $"\"{value.Replace("\"", "\"\"")}\"";

    public void Dispose() => _file?.Dispose();
}
