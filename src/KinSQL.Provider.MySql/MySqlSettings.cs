namespace KinSQL.Provider.MySql;

public enum Encryption
{
    /// <summary>Encrypts and checks that the certificate belongs to the server.</summary>
    Verified,
    /// <summary>Encrypts, without checking who answers.</summary>
    Required,
    /// <summary>Encrypts if the server can.</summary>
    Preferred,
}

public sealed record MySqlSettings(string Host, uint Port, string User, string Password, string Database, Encryption Encryption);
