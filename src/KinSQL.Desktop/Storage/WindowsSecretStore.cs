using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace KinSQL.Desktop.Storage;

/// <summary>The Credential Manager of Windows, which encrypts with the session of the user.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsSecretStore : SecretStore
{
    private const uint Generic = 1;
    // Only in this computer, not in the others of a company.
    private const uint LocalMachine = 2;
    private const int MaxBytes = 5 * 512;

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public long LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    public override unsafe string? Read(string name)
    {
        if (!CredRead($"{Service}/{name}", Generic, 0, out var found)) return null;
        try
        {
            var credential = (Credential*)found;
            return Encoding.UTF8.GetString((byte*)credential->Blob, (int)credential->BlobSize);
        }
        finally
        {
            CredFree(found);
        }
    }

    public override unsafe bool Save(string name, string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        if (bytes.Length > MaxBytes) return false;
        fixed (char* target = $"{Service}/{name}", user = Service)
        fixed (byte* blob = bytes)
        {
            var credential = new Credential
            {
                Type = Generic,
                TargetName = (IntPtr)target,
                UserName = (IntPtr)user,
                Blob = (IntPtr)blob,
                BlobSize = (uint)bytes.Length,
                Persist = LocalMachine,
            };
            return CredWrite(&credential, 0);
        }
    }

    public override void Delete(string name) => CredDelete($"{Service}/{name}", Generic, 0);

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredWrite(Credential* credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string target, uint type, uint flags);

    [LibraryImport("advapi32.dll")]
    private static partial void CredFree(IntPtr buffer);
}
