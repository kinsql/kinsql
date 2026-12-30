namespace KinSQL.Core.Results;

/// <summary>
/// Holds the rows of a result with a fixed amount of memory, however many there
/// are. They are grouped in pages. Only the last ones used are kept in memory,
/// and all go to an encrypted temporary file.
/// One thread adds rows. Any other can read them at the same time.
/// </summary>
public sealed class ResultStore : IDisposable
{
    // Arrays of 85,000 bytes or more are only collected with the whole heap.
    private const int PageSize = 64 * 1024;
    private const int MaxCachedBytes = 8 * 1024 * 1024;

    private readonly Lock _lock = new();
    private readonly long _maxBytes;
    private readonly List<PageInfo> _pages = [];
    private readonly LinkedList<Page> _cache = [];
    private long _cachedBytes;
    private PageBuffer _tail = new(0, PageSize);
    private PageFile? _file;
    private bool _disposed;

    private readonly record struct PageInfo(long FirstRow, long Offset, int Length);

    /// <summary>A page that is complete. Its data never changes.</summary>
    private sealed record Page(long FirstRow, byte[] Data, int[] Starts)
    {
        public bool Has(long row) => row >= FirstRow && row < FirstRow + Starts.Length;

        public RowView Row(long row)
        {
            var i = (int)(row - FirstRow);
            var end = i + 1 < Starts.Length ? Starts[i + 1] : Data.Length;
            return new RowView(Data.AsMemory(Starts[i], end - Starts[i]));
        }
    }

    /// <summary>The page that is being filled.</summary>
    private sealed class PageBuffer(long firstRow, int size)
    {
        public readonly long FirstRow = firstRow;
        public readonly byte[] Data = new byte[size];
        public readonly List<int> Starts = [];
        public int Length;
    }

    public ResultStore(IReadOnlyList<ResultColumn> columns, long maxBytes = 4L * 1024 * 1024 * 1024)
    {
        Columns = columns;
        _maxBytes = maxBytes;
    }

    public IReadOnlyList<ResultColumn> Columns { get; }

    public long RowCount
    {
        get { lock (_lock) return _tail.FirstRow + _tail.Starts.Count; }
    }

    public long BytesOnDisk
    {
        get { lock (_lock) return _file?.Length ?? 0; }
    }

    internal long CachedBytes
    {
        get { lock (_lock) return _cachedBytes; }
    }

    /// <exception cref="ResultTooLargeException">There is no room for more rows. The earlier ones can still be read.</exception>
    public void Add(RowWriter row)
    {
        var data = row.Row;
        if (_tail.Starts.Count > 0 && _tail.Length + data.Length > _tail.Data.Length) Flush(data.Length);
        else if (data.Length > _tail.Data.Length)
        {
            var bigger = new PageBuffer(_tail.FirstRow, data.Length);
            lock (_lock) _tail = bigger;
        }
        lock (_lock)
        {
            data.CopyTo(_tail.Data.AsSpan(_tail.Length));
            _tail.Starts.Add(_tail.Length);
            _tail.Length += data.Length;
        }
    }

    /// <summary>Writes the last page to the file and starts another. Readers do not wait for the disk.</summary>
    private void Flush(int nextRow)
    {
        var full = _tail;
        _file ??= new PageFile();
        if (_file.Length + full.Length > _maxBytes) throw new ResultTooLargeException(_file.Length);
        var offset = _file.Write(full.Data.AsSpan(0, full.Length));
        var next = new PageBuffer(full.FirstRow + full.Starts.Count, Math.Max(PageSize, nextRow));
        lock (_lock)
        {
            _pages.Add(new PageInfo(full.FirstRow, offset, full.Length));
            _tail = next;
        }
    }

    public bool TryRead(long row, out RowView view)
    {
        view = default;
        PageInfo info;
        lock (_lock)
        {
            if (_disposed || row < 0 || row >= _tail.FirstRow + _tail.Starts.Count) return false;
            if (row >= _tail.FirstRow)
            {
                var i = (int)(row - _tail.FirstRow);
                var end = i + 1 < _tail.Starts.Count ? _tail.Starts[i + 1] : _tail.Length;
                view = new RowView(_tail.Data.AsMemory(_tail.Starts[i], end - _tail.Starts[i]));
                return true;
            }
            for (var node = _cache.First; node != null; node = node.Next)
            {
                if (!node.Value.Has(row)) continue;
                _cache.Remove(node);
                _cache.AddFirst(node);
                view = node.Value.Row(row);
                return true;
            }
            info = _pages[FindPage(row)];
        }

        var data = _file!.Read(info.Offset, info.Length);
        var starts = new List<int>();
        for (var at = 0; at < data.Length; at += RowView.Size(data.AsSpan(at), Columns.Count)) starts.Add(at);
        var page = new Page(info.FirstRow, data, [.. starts]);
        lock (_lock)
        {
            _cache.AddFirst(page);
            _cachedBytes += data.Length;
            while (_cachedBytes > MaxCachedBytes && _cache.Count > 1)
            {
                _cachedBytes -= _cache.Last!.Value.Data.Length;
                _cache.RemoveLast();
            }
        }
        view = page.Row(row);
        return true;
    }

    private int FindPage(long row)
    {
        int low = 0, high = _pages.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_pages[middle].FirstRow <= row) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    /// <summary>Deletes the temporary file. Nothing may be adding rows any more.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _cache.Clear();
            _cachedBytes = 0;
        }
        _file?.Dispose();
    }
}

public sealed class ResultTooLargeException(long bytes) : Exception("There is no room for more rows")
{
    public long Bytes { get; } = bytes;
}
