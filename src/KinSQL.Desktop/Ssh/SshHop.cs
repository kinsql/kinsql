namespace KinSQL.Desktop.Ssh;

public enum SshLogin { Key, Agent, Password }

/// <summary>A server that is on the way to the database. Its password or passphrase is never here.</summary>
public sealed record SshHop
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public string User { get; set; } = "";
    public SshLogin Login { get; set; }
    public string KeyFile { get; set; } = "";

    public override string ToString() => $"{User}@{Host}:{Port}";
}
