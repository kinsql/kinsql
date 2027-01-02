using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using KinSQL.Core.Results;

namespace KinSQL.Core.Transfer;

/// <summary>Turns the values of a key into 16 bytes. Two different keys would need more rows than there are in the world to have the same ones.</summary>
internal sealed class IncrementalKey : IDisposable
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    /// <param name="kind">What kind of value it is, so that two of different kinds are never equal.</param>
    /// <param name="extra">Another number that is part of the value.</param>
    public void Add(byte kind, ReadOnlySpan<byte> value, long extra)
    {
        // With its length before it, ("ab", "c") is not ("a", "bc").
        Span<byte> start = stackalloc byte[17];
        start[0] = kind;
        BinaryPrimitives.WriteInt64LittleEndian(start[1..], value.Length);
        BinaryPrimitives.WriteInt64LittleEndian(start[9..], extra);
        _hash.AppendData(start);
        _hash.AppendData(value);
    }

    public UInt128 Finish()
    {
        Span<byte> hash = stackalloc byte[32];
        _hash.GetHashAndReset(hash);
        return BinaryPrimitives.ReadUInt128LittleEndian(hash);
    }

    public void Dispose() => _hash.Dispose();
}

/// <summary>
/// Finds the keys that are more than once, with a fixed amount of memory however many there are: they are sorted in parts that go to an encrypted
/// temporary file, and then all the parts are read at the same time.
/// </summary>
/// <param name="partSize">How many are sorted each time.</param>
internal sealed class RepeatedKeys(int partSize = 128 * 1024) : IDisposable
{
    private const int ChunkSize = 2048;

    private readonly Entry[] _part = new Entry[partSize];
    private readonly List<long[]> _chunks = [];
    private readonly List<int> _lengths = [];
    private PageFile? _file;
    private int _count;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Entry(UInt128 Key, long Row) : IComparable<Entry>
    {
        public int CompareTo(Entry other) => Key.CompareTo(other.Key) is not 0 and var order ? order : Row.CompareTo(other.Row);
    }

    /// <param name="row">Its number in the source.</param>
    public void Add(UInt128 key, long row)
    {
        if (_count == _part.Length) Save();
        _part[_count++] = new(key, row);
    }

    private void Save()
    {
        Array.Sort(_part, 0, _count);
        _file ??= new();
        var offsets = new long[(_count + ChunkSize - 1) / ChunkSize];
        for (var i = 0; i < offsets.Length; i++) offsets[i] = _file.Write(MemoryMarshal.AsBytes(_part.AsSpan(i * ChunkSize, Math.Min(ChunkSize, _count - (i * ChunkSize)))));
        _chunks.Add(offsets);
        _lengths.Add(_count);
        _count = 0;
    }

    /// <summary>After all of them were added. It is called once.</summary>
    /// <param name="shown">How many rows are given as an example.</param>
    /// <returns>How many rows have a key that an earlier one has, and the first ones of them.</returns>
    public (long Count, IReadOnlyList<long> Rows) Find(int shown, CancellationToken cancel)
    {
        Array.Sort(_part, 0, _count);
        var queue = new PriorityQueue<IEnumerator<Entry>, Entry>();
        for (var i = 0; i < _chunks.Count; i++) Next(Read(_chunks[i], _lengths[i]).GetEnumerator());
        Next(_part.Take(_count).GetEnumerator());
        // The greatest one is the first to leave.
        var rows = new PriorityQueue<long, long>();
        var (count, steps, last) = (0L, 0, default(Entry?));
        while (queue.TryDequeue(out var source, out var entry))
        {
            if (++steps % 8192 == 0) cancel.ThrowIfCancellationRequested();
            if (last is { } before && before.Key == entry.Key)
            {
                count++;
                if (rows.Count < shown) rows.Enqueue(entry.Row, -entry.Row);
                else if (shown > 0) rows.EnqueueDequeue(entry.Row, -entry.Row);
            }
            last = entry;
            Next(source);
        }
        return (count, [.. rows.UnorderedItems.Select(item => item.Element).Order()]);

        void Next(IEnumerator<Entry> source)
        {
            if (source.MoveNext()) queue.Enqueue(source, source.Current);
        }
    }

    private IEnumerable<Entry> Read(long[] offsets, int length)
    {
        for (var i = 0; i < offsets.Length; i++)
        {
            var chunk = MemoryMarshal.Cast<byte, Entry>(_file!.Read(offsets[i], Math.Min(ChunkSize, length - (i * ChunkSize)) * Unsafe.SizeOf<Entry>())).ToArray();
            foreach (var entry in chunk) yield return entry;
        }
    }

    public void Dispose() => _file?.Dispose();
}
