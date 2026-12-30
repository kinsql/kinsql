namespace KinSQL.Desktop.Ssh;

public enum SshLogin { Key, Agent, Password }

/// <summary>A server that is on the way to the database. Its password or passphrase is never here.</summary>
public sealed record SshHop
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 22;
    public string User { get; init; } = "";
    public SshLogin Login { get; init; }
    public string KeyFile { get; init; } = "";

    public override string ToString() => $"{User}@{Host}:{Port}";
}
