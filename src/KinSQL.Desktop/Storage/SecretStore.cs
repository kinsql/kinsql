namespace KinSQL.Desktop.Storage;

/// <summary>Where the system keeps passwords. They are never written anywhere else.</summary>
public abstract class SecretStore
{
    protected const string Service = "KinSQL";

    /// <summary>The store of this system. If there is none, passwords are asked for each time.</summary>
    public static SecretStore ForThisSystem() =>
        OperatingSystem.IsWindows() ? new WindowsSecretStore()
        : OperatingSystem.IsMacOS() ? new MacSecretStore()
        : LinuxSecretStore.Exists() ? new LinuxSecretStore() : new NoSecretStore();

    public virtual bool IsAvailable => true;

    /// <returns>Null if there is none, or if the store does not answer.</returns>
    public abstract string? Read(string name);

    /// <returns>Whether it was saved.</returns>
    public abstract bool Save(string name, string secret);

    public abstract void Delete(string name);
}

internal sealed class NoSecretStore : SecretStore
{
    public override bool IsAvailable => false;
    public override string? Read(string name) => null;
    public override bool Save(string name, string secret) => false;
    public override void Delete(string name) { }
}
