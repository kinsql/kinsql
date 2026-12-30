using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace KinSQL.Core.Results;

/// <summary>
/// A temporary file with rows of the user's databases. It is encrypted with a
/// key that only exists in memory. The system deletes it when the process ends,
/// however it ends.
/// </summary>
internal sealed class PageFile : IDisposable
{
    private const int TagSize = 16;
    private const long MinFreeSpace = 1L * 1024 * 1024 * 1024;
    /// <summary>For all the results that are open.</summary>
    internal const long MaxTotal = 8L * 1024 * 1024 * 1024;
    private static long s_total;

    private const long CheckEvery = 64L * 1024 * 1024;

    private readonly FileStream _stream;
    private readonly SafeFileHandle _handle;
    // One for each side, because they are not made to be shared between threads.
    private readonly AesGcm _writer;
    private readonly AesGcm _reader;
    private readonly Lock _reading = new();
    private byte[] _writeBuffer = [];
    private long _length;
    private long _nextCheck;

    public PageFile()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"kinsql-{Guid.NewGuid():N}.rows");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            BufferSize = 0,
            Options = FileOptions.RandomAccess | (OperatingSystem.IsWindows() ? FileOptions.DeleteOnClose : FileOptions.None),
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        _stream = new FileStream(Path, options);
        // Here the data lives on without a name until it is closed. In Windows the option above does it.
        if (!OperatingSystem.IsWindows()) File.Delete(Path);
        _handle = _stream.SafeFileHandle;
        Span<byte> key = stackalloc byte[32];
        RandomNumberGenerator.Fill(key);
        _writer = new AesGcm(key, TagSize);
        _reader = new AesGcm(key, TagSize);
        CryptographicOperations.ZeroMemory(key);
    }

    internal string Path { get; }

    /// <summary>What anybody that opened the file would find.</summary>
    internal string RawText()
    {
        var bytes = new byte[_length];
        RandomAccess.Read(_handle, bytes, 0);
        return System.Text.Encoding.Latin1.GetString(bytes);
    }

    public long Length => Interlocked.Read(ref _length);

    public long Write(ReadOnlySpan<byte> data)
    {
        var offset = _length;
        if (Interlocked.Read(ref s_total) + data.Length > MaxTotal) throw new ResultTooLargeException(offset);
        if (offset >= _nextCheck)
        {
            _nextCheck = offset + CheckEvery;
            if (new DriveInfo(System.IO.Path.GetTempPath()).AvailableFreeSpace < MinFreeSpace) throw new ResultTooLargeException(offset);
        }
        var size = data.Length + TagSize;
        if (_writeBuffer.Length < size) _writeBuffer = new byte[size];
        var output = _writeBuffer.AsSpan(0, size);
        _writer.Encrypt(Nonce(stackalloc byte[12], offset), data, output[..data.Length], output[data.Length..]);
        RandomAccess.Write(_handle, output, offset);
        Interlocked.Add(ref _length, size);
        Interlocked.Add(ref s_total, size);
        if (_writeBuffer.Length > 1024 * 1024) _writeBuffer = [];
        return offset;
    }

    public byte[] Read(long offset, int length)
    {
        var input = new byte[length + TagSize];
        for (var done = 0; done < input.Length;)
        {
            var read = RandomAccess.Read(_handle, input.AsSpan(done), offset + done);
            if (read == 0) throw new EndOfStreamException("The temporary file is incomplete");
            done += read;
        }
        var data = new byte[length];
        lock (_reading) _reader.Decrypt(Nonce(stackalloc byte[12], offset), input.AsSpan(0, length), input.AsSpan(length), data);
        return data;
    }

    /// <summary>The place in the file, which is never written twice with the same key.</summary>
    private static ReadOnlySpan<byte> Nonce(Span<byte> nonce, long offset)
    {
        nonce.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(nonce, offset);
        return nonce;
    }

    public void Dispose()
    {
        if (_handle.IsClosed) return;
        _stream.Dispose();
        Interlocked.Add(ref s_total, -_length);
        _writer.Dispose();
        _reader.Dispose();
    }
}
