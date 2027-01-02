using Avalonia.Input;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Shell;

public enum ActionGroup { Queries, Navigation, Tables }

/// <param name="Id">Written in the preferences, so it never changes.</param>
/// <param name="Keys">The usual ones, like Ctrl+Shift+F.</param>
/// <param name="Run">It is null if another control listens to its keys.</param>
public sealed record AppAction(string Id, ActionGroup Group, string Name, string Keys, Action? Run = null, Func<bool>? CanRun = null)
{
    /// <summary>The ones that are used, that may be others than the usual ones. It is null if it has none, or if the user gave them to something else.</summary>
    public KeyGesture? Gesture => Settings.Current.Shortcuts.TryGetValue(Id, out var chosen) ? Shortcuts.Parse(chosen) : Settings.Current.Shortcuts.ContainsValue(Keys) ? null : Shortcuts.Parse(Keys);
}

/// <summary>Reads, compares and writes combinations of keys.</summary>
public static class Shortcuts
{
    /// <summary>On a Mac, what is Ctrl for the others is the command key.</summary>
    private static readonly KeyModifiers Main = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public static KeyGesture? Parse(string keys)
    {
        var modifiers = KeyModifiers.None;
        var key = Key.None;
        foreach (var part in keys.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part)
            {
                case "Ctrl": modifiers |= Main; break;
                case "Shift": modifiers |= KeyModifiers.Shift; break;
                case "Alt": modifiers |= KeyModifiers.Alt; break;
                default:
                    if (!Enum.TryParse(part, out key)) return null;
                    break;
            }
        }
        return key == Key.None ? null : new(key, modifiers);
    }

    /// <summary>What was pressed, as it is saved. It is null while there are only modifiers.</summary>
    public static string? Read(KeyEventArgs e)
    {
        if (e.Key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.DeadCharProcessed or Key.ImeProcessed) return null;
        return (e.KeyModifiers.HasFlag(Main) ? "Ctrl+" : "") + (e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") + e.Key;
    }

    /// <summary>Whether it can be a shortcut: a letter alone would not let anybody write it.</summary>
    public static bool IsUsable(KeyGesture gesture) => (gesture.KeyModifiers & ~KeyModifiers.Shift) != 0 || gesture.Key is >= Key.F1 and <= Key.F24;

    public static bool Matches(KeyGesture? gesture, KeyEventArgs e) => gesture != null && gesture.Key == e.Key && gesture.KeyModifiers == e.KeyModifiers;

    /// <summary>Each key as it is written on it.</summary>
    public static IReadOnlyList<string> Parts(KeyGesture? gesture)
    {
        if (gesture == null) return [];
        var parts = new List<string>();
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Meta)) parts.Add("⌘");
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Shift)) parts.Add(Texts.Current.ShiftKey);
        parts.Add(gesture.Key switch
        {
            Key.Enter => "↵",
            Key.OemPeriod => ".",
            Key.OemComma => ",",
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.Escape => "Esc",
            Key.Space => Texts.Current.SpaceKey,
            Key.Left => "←",
            Key.Right => "→",
            >= Key.D0 and <= Key.D9 => ((char)('0' + (gesture.Key - Key.D0))).ToString(),
            _ => gesture.Key.ToString(),
        });
        return parts;
    }

    public static string Show(KeyGesture? gesture) => string.Join(' ', Parts(gesture));
}
