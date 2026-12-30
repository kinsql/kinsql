using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace KinSQL.Desktop.Storage;

/// <summary>
/// The login keychain of macOS. Apple prefers other functions, but these ones do the same and do not need
/// the objects of Core Foundation.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed partial class MacSecretStore : SecretStore
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private static readonly byte[] ServiceBytes = Encoding.UTF8.GetBytes(Service);

    public override unsafe string? Read(string name)
    {
        var account = Encoding.UTF8.GetBytes(name);
        if (Find(IntPtr.Zero, ServiceBytes.Length, ServiceBytes, account.Length, account, out var length, out var data, out var item) != 0) return null;
        try
        {
            return Encoding.UTF8.GetString((byte*)data, (int)length);
        }
        finally
        {
            _ = FreeContent(IntPtr.Zero, data);
            Release(item);
        }
    }

    public override bool Save(string name, string secret)
    {
        // It cannot be added twice.
        Delete(name);
        var account = Encoding.UTF8.GetBytes(name);
        var bytes = Encoding.UTF8.GetBytes(secret);
        return Add(IntPtr.Zero, ServiceBytes.Length, ServiceBytes, account.Length, account, bytes.Length, bytes, IntPtr.Zero) == 0;
    }

    public override void Delete(string name)
    {
        var account = Encoding.UTF8.GetBytes(name);
        if (Find(IntPtr.Zero, ServiceBytes.Length, ServiceBytes, account.Length, account, out _, out var data, out var item) != 0) return;
        _ = FreeContent(IntPtr.Zero, data);
        _ = DeleteItem(item);
        Release(item);
    }

    [LibraryImport(Security, EntryPoint = "SecKeychainFindGenericPassword")]
    private static partial int Find(IntPtr keychain, int serviceLength, byte[] service, int accountLength, byte[] account, out uint length, out IntPtr data, out IntPtr item);

    [LibraryImport(Security, EntryPoint = "SecKeychainAddGenericPassword")]
    private static partial int Add(IntPtr keychain, int serviceLength, byte[] service, int accountLength, byte[] account, int length, byte[] data, IntPtr item);

    [LibraryImport(Security, EntryPoint = "SecKeychainItemFreeContent")]
    private static partial int FreeContent(IntPtr attributes, IntPtr data);

    [LibraryImport(Security, EntryPoint = "SecKeychainItemDelete")]
    private static partial int DeleteItem(IntPtr item);

    [LibraryImport(CoreFoundation, EntryPoint = "CFRelease")]
    private static partial void Release(IntPtr item);
}
