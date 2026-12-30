using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace KinSQL.Desktop.Localization;

/// <summary>
/// The language of the system. .NET does not know it here, because the
/// application is built without the data of all the cultures.
/// </summary>
internal static partial class SystemLanguage
{
    private const int PrimaryLanguageMask = 0x3ff;
    private const int Spanish = 0x0a;

    public static bool IsSpanish()
    {
        if (Storage.Settings.Current.Language is { Length: > 0 } wanted) return StartsWithSpanish(wanted);
        if (Environment.GetEnvironmentVariable("KINSQL_LANGUAGE") is { Length: > 0 } chosen) return StartsWithSpanish(chosen);
        if (OperatingSystem.IsWindows()) return (GetUserDefaultUILanguage() & PrimaryLanguageMask) == Spanish;
        // The order in which the C library looks at them. An application opened
        // from the Finder does not have them, so it is in English there.
        foreach (var name in (ReadOnlySpan<string>)["LC_ALL", "LC_MESSAGES", "LANG"])
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) return StartsWithSpanish(value);
        }
        return false;
    }

    private static bool StartsWithSpanish(string name) =>
        name.StartsWith("es", StringComparison.OrdinalIgnoreCase) && (name.Length == 2 || !char.IsLetter(name[2]));

    [LibraryImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static partial ushort GetUserDefaultUILanguage();
}
