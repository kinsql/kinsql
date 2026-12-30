using System.Runtime.InteropServices;

namespace KinSQL.Desktop.Storage;

/// <summary>The store of GNOME, KDE and others, through libsecret. The library is part of the system, and may not be there.</summary>
internal sealed unsafe partial class LinuxSecretStore : SecretStore
{
    private const string LibSecret = "libsecret-1.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const int MaxAttributes = 32;

    // struct SecretSchema of libsecret/secret-schema.h
    [StructLayout(LayoutKind.Sequential)]
    private struct Schema
    {
        public IntPtr Name;
        public int Flags;
        public Attributes32 Attributes;
        public int Reserved;
        public IntPtr Reserved1, Reserved2, Reserved3, Reserved4, Reserved5, Reserved6, Reserved7;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Attribute
    {
        public IntPtr Name;
        public int Type;
    }

    [System.Runtime.CompilerServices.InlineArray(MaxAttributes)]
    private struct Attributes32
    {
        private Attribute _first;
    }

    private static readonly Schema* Layout = MakeSchema();
    private static readonly IntPtr NameKey = Marshal.StringToCoTaskMemUTF8("name");

    private static Schema* MakeSchema()
    {
        // It is used while the application is open, so it is never freed.
        var schema = (Schema*)NativeMemory.AllocZeroed((nuint)sizeof(Schema));
        schema->Name = Marshal.StringToCoTaskMemUTF8("com.kinsql.Password");
        schema->Attributes[0].Name = Marshal.StringToCoTaskMemUTF8("name");
        return schema;
    }

    public static bool Exists()
    {
        if (!NativeLibrary.TryLoad(LibSecret, out _) || !NativeLibrary.TryLoad(GLib, out _)) return false;
        // Without somebody that answers, each call would wait.
        return Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") is { Length: > 0 } || File.Exists($"/run/user/{getuid()}/bus");
    }

    public override string? Read(string name) => With(name, attributes =>
    {
        var error = IntPtr.Zero;
        var secret = Lookup(Layout, attributes, IntPtr.Zero, ref error);
        if (Failed(error) || secret == IntPtr.Zero) return null;
        var text = Marshal.PtrToStringUTF8(secret);
        FreePassword(secret);
        return text;
    });

    public override bool Save(string name, string secret) => With(name, attributes =>
    {
        var error = IntPtr.Zero;
        // Without a collection it uses the one by default.
        return Store(Layout, attributes, null, $"{Service}: {name}", secret, IntPtr.Zero, ref error) != 0 && !Failed(error) ? "" : null;
    }) != null;

    public override void Delete(string name) => With(name, attributes =>
    {
        var error = IntPtr.Zero;
        _ = Clear(Layout, attributes, IntPtr.Zero, ref error);
        Failed(error);
        return null;
    });

    private static string? With(string name, Func<IntPtr, string?> use)
    {
        var value = Marshal.StringToCoTaskMemUTF8(name);
        var glib = NativeLibrary.Load(GLib);
        var attributes = NewTable(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
        try
        {
            _ = Insert(attributes, NameKey, value);
            return use(attributes);
        }
        finally
        {
            FreeTable(attributes);
            Marshal.FreeCoTaskMem(value);
        }
    }

    private static bool Failed(IntPtr error)
    {
        if (error == IntPtr.Zero) return false;
        FreeError(error);
        return true;
    }

    [LibraryImport(LibSecret, EntryPoint = "secret_password_lookupv_sync")]
    private static partial IntPtr Lookup(Schema* schema, IntPtr attributes, IntPtr cancel, ref IntPtr error);

    [LibraryImport(LibSecret, EntryPoint = "secret_password_storev_sync", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Store(Schema* schema, IntPtr attributes, string? collection, string label, string password, IntPtr cancel, ref IntPtr error);

    [LibraryImport(LibSecret, EntryPoint = "secret_password_clearv_sync")]
    private static partial int Clear(Schema* schema, IntPtr attributes, IntPtr cancel, ref IntPtr error);

    [LibraryImport(LibSecret, EntryPoint = "secret_password_free")]
    private static partial void FreePassword(IntPtr password);

    [LibraryImport(GLib, EntryPoint = "g_hash_table_new")]
    private static partial IntPtr NewTable(IntPtr hash, IntPtr equal);

    [LibraryImport(GLib, EntryPoint = "g_hash_table_insert")]
    private static partial int Insert(IntPtr table, IntPtr key, IntPtr value);

    [LibraryImport(GLib, EntryPoint = "g_hash_table_unref")]
    private static partial void FreeTable(IntPtr table);

    [LibraryImport(GLib, EntryPoint = "g_error_free")]
    private static partial void FreeError(IntPtr error);

    [LibraryImport("libc")]
    private static partial uint getuid();
}
