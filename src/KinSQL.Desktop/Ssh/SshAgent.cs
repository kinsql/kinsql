using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Security;

namespace KinSQL.Desktop.Ssh;

/// <summary>
/// The program that has the keys of the user open and signs with them, so nobody else has to read
/// them. It speaks the protocol of OpenSSH: draft-ietf-sshm-ssh-agent.
/// </summary>
internal static class SshAgent
{
    private const byte RequestIdentities = 11, IdentitiesAnswer = 12, SignRequest = 13, SignResponse = 14;
    private const int MaxMessage = 256 * 1024;
    private const int Timeout = 5000;
    // Somebody may have to accept the signature, or touch a key.
    private const int SignTimeout = 60_000;

    private static Stream Connect()
    {
        if (Environment.GetEnvironmentVariable("SSH_AUTH_SOCK") is { Length: > 0 } path && !path.StartsWith(@"\\", StringComparison.Ordinal) && (!OperatingSystem.IsWindows() || File.Exists(path)))
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Connect(new UnixDomainSocketEndPoint(path));
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("There is no SSH agent: SSH_AUTH_SOCK is empty");
        var pipe = new NamedPipeClientStream(".", "openssh-ssh-agent", PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            pipe.Connect(Timeout);
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    /// <summary>The keys that the agent has. Each one signs by asking it.</summary>
    public static IPrivateKeySource[] Keys()
    {
        var answer = new Reader(Ask([RequestIdentities], IdentitiesAnswer, Timeout));
        var count = answer.Number();
        var keys = new List<IPrivateKeySource>();
        for (var i = 0; i < count; i++)
        {
            var key = answer.Bytes();
            answer.Bytes();
            var type = Encoding.ASCII.GetString(new Reader(key).Bytes());
            // Certificates are not used.
            if (!type.Contains("-cert-")) keys.Add(new AgentKey(type, key));
        }
        return keys.Count > 0 ? [.. keys] : throw new InvalidOperationException("The SSH agent has no keys");
    }

    private static byte[] Sign(byte[] key, byte[] data, int flags)
    {
        var message = new MemoryStream();
        message.WriteByte(SignRequest);
        Write(message, key);
        Write(message, data);
        WriteNumber(message, flags);
        return new Reader(Ask(message.ToArray(), SignResponse, SignTimeout)).Bytes();
    }

    private static byte[] Ask(byte[] message, byte expected, int timeout)
    {
        var asking = Task.Run(() =>
        {
            using var stream = Connect();
            var request = new MemoryStream();
            Write(request, message);
            stream.Write(request.ToArray());
            stream.Flush();
            var header = new byte[4];
            stream.ReadExactly(header);
            var length = BinaryPrimitives.ReadInt32BigEndian(header);
            if (length is < 1 or > MaxMessage) throw new InvalidDataException("The SSH agent gave a wrong answer");
            var answer = new byte[length];
            stream.ReadExactly(answer);
            return answer;
        });
        if (!asking.Wait(timeout)) throw new TimeoutException("The SSH agent did not answer");
        var result = asking.Result;
        return result[0] == expected ? result[1..] : throw new InvalidOperationException("The SSH agent refused the request");
    }

    private static void Write(Stream stream, byte[] bytes)
    {
        WriteNumber(stream, bytes.Length);
        stream.Write(bytes);
    }

    private static void WriteNumber(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private sealed class Reader(byte[] data)
    {
        private int _at;

        public int Number()
        {
            var value = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(_at));
            _at += 4;
            return value;
        }

        public byte[] Bytes()
        {
            var length = Number();
            if (length < 0 || length > data.Length - _at) throw new InvalidDataException("The SSH agent gave a wrong answer");
            _at += length;
            return data[(_at - length).._at];
        }
    }

    private sealed class AgentKey(string type, byte[] key) : IPrivateKeySource
    {
        // An RSA key signs in the way that is asked for. The old one, with SHA-1, is not used.
        public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms { get; } = type == "ssh-rsa"
            ? [new AgentAlgorithm("rsa-sha2-512", key, 4), new AgentAlgorithm("rsa-sha2-256", key, 2)]
            : [new AgentAlgorithm(type, key, 0)];
    }

    private sealed class AgentAlgorithm(string name, byte[] key, int flags) : HostAlgorithm(name)
    {
        public override byte[] Data => key;
        public override byte[] Sign(byte[] data) => SshAgent.Sign(key, data, flags);
        public override bool VerifySignature(byte[] data, byte[] signature) => throw new NotSupportedException("The agent only signs");
    }
}
