using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KinSQL.Desktop.Storage;

public enum ColorTheme { Light, Dark, System }
public enum Density { Compact, Normal, Wide }
public enum KeywordCase { Upper, Lower, AsWritten }
public enum NumberFormat { AsInTheServer, PointAndComma, CommaAndPoint, SpaceAndComma }

/// <summary>What the user chose. It is saved as JSON, and what is not in it keeps the value that is written here.</summary>
public sealed partial class Settings : ObservableObject
{
    /// <summary>The ones of this run.</summary>
    [JsonIgnore] public static Settings Current { get; internal set; } = new();

    // Appearance
    [ObservableProperty] public partial ColorTheme Theme { get; set; } = ColorTheme.System;
    /// <summary>es, en or nothing for the one of the system. It is used from the next start.</summary>
    [ObservableProperty] public partial string Language { get; set; } = "";
    [ObservableProperty] public partial int Scale { get; set; } = 100;
    [ObservableProperty] public partial Density Density { get; set; } = Density.Normal;
    [ObservableProperty] public partial bool ReduceMotion { get; set; }
    [ObservableProperty] public partial NumberFormat Numbers { get; set; }
    [ObservableProperty] public partial string NullText { get; set; } = "NULL";
    [ObservableProperty] public partial bool HidesSide { get; set; }
    /// <summary>The panel with the whole value of the selected cell.</summary>
    [ObservableProperty] public partial bool ShowsValue { get; set; }
    [ObservableProperty] public partial double ValueWidth { get; set; } = 360;

    // Editor and queries
    [ObservableProperty] public partial string EditorFont { get; set; } = "";
    [ObservableProperty] public partial int EditorSize { get; set; } = 13;
    [ObservableProperty] public partial int Indent { get; set; } = 2;
    [ObservableProperty] public partial KeywordCase Keywords { get; set; }
    [ObservableProperty] public partial bool Suggests { get; set; } = true;
    /// <summary>It asks for the value of what is written like :name.</summary>
    [ObservableProperty] public partial bool UsesParameters { get; set; } = true;
    /// <summary>In seconds. Zero is without a limit.</summary>
    [ObservableProperty] public partial int Timeout { get; set; }
    /// <summary>In production it is always asked.</summary>
    [ObservableProperty] public partial bool WarnsOfWholeTables { get; set; } = true;
    [ObservableProperty] public partial bool SavesEachStatement { get; set; } = true;

    // The last file that was exported
    [ObservableProperty] public partial Transfer.ExportFormat ExportFormat { get; set; }
    [ObservableProperty] public partial char ExportSeparator { get; set; } = ',';
    [ObservableProperty] public partial char ExportPoint { get; set; } = '.';
    [ObservableProperty] public partial bool ExportMark { get; set; }

    // Copies
    /// <summary>Where the last one was saved.</summary>
    [ObservableProperty] public partial string BackupFolder { get; set; } = "";
    /// <summary>Where the programs of the engines are, if they are not in the usual places.</summary>
    [ObservableProperty] public partial string ProgramFolder { get; set; } = "";

    // Privacy
    /// <summary>It is the only thing that connects without being asked each time, so it starts turned off.</summary>
    [ObservableProperty] public partial bool ChecksUpdates { get; set; }
    [ObservableProperty] public partial bool DownloadsUpdates { get; set; }
    /// <summary>Who starts with a preview is told of the next one.</summary>
    [ObservableProperty] public partial bool UsesPreviews { get; set; } = Shell.Updates.IsPreview;
    [ObservableProperty] public partial DateTimeOffset LastCheck { get; set; }
    /// <summary>Zero keeps no history.</summary>
    [ObservableProperty] public partial int HistoryDays { get; set; } = 90;
    [ObservableProperty] public partial bool KeepsTabs { get; set; } = true;

    /// <summary>The keys that are not the usual ones, by the name of what they do.</summary>
    [ObservableProperty] public partial Dictionary<string, string> Shortcuts { get; set; } = [];

    public string ToJson() => JsonSerializer.Serialize(this, SettingsJson.Default.Settings);

    /// <summary>If it cannot be read, the usual ones are used.</summary>
    public static Settings Read(string? json)
    {
        try
        {
            return json is { Length: > 0 } ? JsonSerializer.Deserialize(json, SettingsJson.Default.Settings) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
