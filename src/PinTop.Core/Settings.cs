using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PinTop.Core;

public enum AppTheme { Midnight, Daylight, System }

public enum MotionPreference { System, Reduced, Full }

public sealed class AppSettings
{
    public AppTheme Theme { get; set; }
    public string TogglePinHotkey { get; set; } = "Ctrl+Alt+T";
    public string OpenHotkey { get; set; } = "Ctrl+Alt+P";
    public string UnpinAllHotkey { get; set; } = "Ctrl+Alt+U";
    public bool Notifications { get; set; } = true;
    public bool RestorePins { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool ShowIndicator { get; set; }
    public string IndicatorColor { get; set; } = DefaultIndicatorColor;
    public MotionPreference Motion { get; set; }
    public bool TrayHintShown { get; set; }
    public List<SavedPin> Pins { get; set; } = [];

    private const string DefaultIndicatorColor = "#B8ADFF";
    private const int MaxPins = 100, MaxText = 256;

    [JsonIgnore] public int IndicatorRgb => TryParseColor(IndicatorColor, out int rgb) ? rgb : 0xB8ADFF;

    /// <summary>Accepts #RRGGBB only. WPF's own color parser also takes "ContextColor" with an address, which it then opens.</summary>
    public static bool TryParseColor(string? text, out int rgb)
    {
        rgb = 0;
        return text is { Length: 7 } && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb);
    }

    /// <summary>The file can be edited by anyone who can write to it, so nothing in it is taken at face value.</summary>
    /// <returns>Whether titles saved by version 1.0.0 were removed.</returns>
    internal bool Normalize()
    {
        if (!Enum.IsDefined(Theme)) Theme = default;
        if (!Enum.IsDefined(Motion)) Motion = default;
        if (!TryParseColor(IndicatorColor, out _)) IndicatorColor = DefaultIndicatorColor;
        TogglePinHotkey = Shortcut(TogglePinHotkey);
        OpenHotkey = Shortcut(OpenHotkey);
        UnpinAllHotkey = Shortcut(UnpinAllHotkey);

        var saved = Pins?.Where(p => p is { Exe: { Length: > 0 and <= MaxText }, ClassName.Length: <= MaxText }).Take(MaxPins).ToList() ?? [];
        bool hadTitles = Pins?.Any(p => p?.Title is not null) == true;
        Pins = saved.Select(p => new SavedPin(p.Exe, p.ClassName, p.Title is { } title ? SavedPin.Tag(title) : p.TitleTag is { Length: 4 } tag ? tag : "")).Distinct().ToList();
        return hadTitles;

        static string Shortcut(string? text) => HotkeyGesture.TryParse(text, out var gesture) ? gesture.ToString() : "";
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>Loads and saves settings. Failing to do either never stops the app.</summary>
public sealed class SettingsStore(string directory)
{
    public const string PortableMarker = "PinTop.portable";
    private const long MaxFileSize = 1024 * 1024;

    public string FilePath { get; } = Path.Combine(directory, "settings.json");
    public string LogPath { get; } = Path.Combine(directory, "error.log");

    /// <summary>Beside the executable when the portable marker exists, otherwise in the user's local app data.</summary>
    public static SettingsStore CreateDefault(string folderName)
    {
        string exeDir = AppContext.BaseDirectory;
        return new SettingsStore(File.Exists(Path.Combine(exeDir, PortableMarker))
            ? exeDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), folderName));
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            if (new FileInfo(FilePath).Length > MaxFileSize) throw new JsonException("Too large to be a PinTop settings file");
            var settings = JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.AppSettings) ?? new AppSettings();
            if (settings.Normalize()) Save(settings);
            return settings;
        }
        catch (JsonException)
        {
            try { File.Move(FilePath, FilePath + ".bad", overwrite: true); } catch (Exception e) when (IsFileError(e)) { }
            return new AppSettings();
        }
        catch (Exception e) when (IsFileError(e)) { return new AppSettings(); }
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings));
            File.Move(temp, FilePath, overwrite: true); // never leaves a half-written file behind
            return true;
        }
        catch (Exception e) when (IsFileError(e)) { return false; }
    }

    /// <summary>Removes every file PinTop writes, and the folder if nothing else is in it. Used by the uninstaller.</summary>
    public void DeleteAll()
    {
        try
        {
            foreach (string file in (string[])[FilePath, FilePath + ".tmp", FilePath + ".bad", LogPath]) File.Delete(file);
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
        catch (Exception e) when (IsFileError(e)) { }
    }

    private static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException;
}
