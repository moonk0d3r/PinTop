using System.Windows.Input;
using PinTop.Core;

namespace PinTop.Tests;

internal static class CoreTests
{
    private static WindowInfo Info(nint h, string title, string exe = @"C:\a\app.exe", string cls = "Main", uint pid = 7) => new(h, pid, exe, "App", title, cls, false);

    public static void Run(Check check)
    {
        Console.WriteLine("Core");
        check.That("shortcut text round-trips", HotkeyGesture.TryParse("Ctrl+Alt+T", out var g) && g.ToString() == "Ctrl+Alt+T" && g.Key == Key.T);
        check.That("digits read naturally", HotkeyGesture.TryParse("Win+Shift+5", out var d) && d.Key == Key.D5 && d.ToString() == "Win+Shift+5");
        check.That("invalid shortcuts are rejected", !HotkeyGesture.TryParse("T", out _) && !HotkeyGesture.TryParse("Shift+T", out _) && !HotkeyGesture.TryParse("Ctrl+Nope", out _) && !HotkeyGesture.TryParse("Ctrl+999", out _) && !HotkeyGesture.TryParse("", out _));

        string dir = Path.Combine(Path.GetTempPath(), "PinTopTests-" + Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(dir);
        check.That("missing settings give the specified defaults", store.Load() is { Theme: AppTheme.Midnight, RestorePins: false, Notifications: true, CloseToTray: true, ShowIndicator: false, Motion: MotionPreference.System });
        store.Save(new AppSettings { Theme = AppTheme.Daylight, RestorePins = true, Pins = [new("a.exe", "C", "T")] });
        check.That("settings round-trip", store.Load() is { Theme: AppTheme.Daylight, RestorePins: true, Pins: [{ Exe: "a.exe" }] });
        File.WriteAllText(store.FilePath, "{ not json");
        check.That("corrupt settings fall back to defaults and are kept aside", store.Load().Theme == AppTheme.Midnight && File.Exists(store.FilePath + ".bad"));
        string[] unsafeColors = ["ContextColor http://127.0.0.1/a.icc 1.0,0.1,0.2,0.3", "sc#1,0,0,0", "Red", "#FFF", "#FF112233", "# 12345", "#-12345", "#+12345", ""];
        check.That("only #RRGGBB is accepted as a color", AppSettings.TryParseColor("#b8ADff", out int rgb) && rgb == 0xB8ADFF && !unsafeColors.Any(c => AppSettings.TryParseColor(c, out _)) && !AppSettings.TryParseColor(null, out _));
        File.WriteAllText(store.FilePath, """{"RestorePins":true,"IndicatorColor":null,"OpenHotkey":null,"Theme":77,"Pins":[{"Exe":"a.exe","ClassName":"C","Title":"Secret plan"},null,{"Exe":null}]}""");
        var migrated = store.Load();
        check.That("titles saved by 1.0.0 are replaced in memory and on disk", migrated.Pins is [{ Title: null }] && migrated.Pins[0].TitleTag == SavedPin.Tag("Secret plan") && !File.ReadAllText(store.FilePath).Contains("Secret"));
        check.That("other damaged values fall back to defaults", migrated is { Theme: AppTheme.Midnight, IndicatorColor: "#B8ADFF", OpenHotkey: "" });
        File.WriteAllText(store.FilePath, "{\"RestorePins\":true,\"Pins\":[" + string.Join(',', Enumerable.Range(0, 5000).Select(i => $"{{\"Exe\":\"{i}.exe\",\"ClassName\":\"C\",\"TitleTag\":\"ABCD\"}}")) + "]}");
        check.That("the number of saved pins is limited", store.Load().Pins.Count == 100);
        File.WriteAllText(store.FilePath, new string(' ', 2 << 20));
        check.That("an oversized settings file is not read", store.Load().Pins.Count == 0 && !File.Exists(store.FilePath));
        store.Save(new AppSettings());
        File.WriteAllText(store.LogPath, "x");
        File.WriteAllText(Path.Combine(dir, "someone-elses.txt"), "x");
        store.DeleteAll();
        check.That("uninstall clean-up removes only PinTop's files", Directory.GetFiles(dir) is [var left] && left.EndsWith("someone-elses.txt"));
        Directory.Delete(dir, true);

        check.That("per-run class names are normalized",
            SavedPin.NormalizeClass("HwndWrapper[App;;1b2c]") == SavedPin.NormalizeClass("HwndWrapper[App;;ffff]")
            && SavedPin.NormalizeClass("WindowsForms10.Window.8.app.0.141b42a_r6_ad1") == SavedPin.NormalizeClass("WindowsForms10.Window.8.app.0.2bf8098_r3_ad1"));

        long now = 0;
        var restorer = new PinRestorer(() => now);
        restorer.AddFromLastSession([SavedPin.From(Info(1, "Two"))]);
        var matches = restorer.TakeMatches([Info(10, "One"), Info(11, "Two"), Info(12, "Two", @"C:\b\other.exe")], _ => false);
        check.That("restore prefers the exact title and pins one window", matches.Count == 1 && matches[0].Handle == 11 && !restorer.HasPending);
        restorer.AddFromLastSession([SavedPin.From(Info(1, "Old title"))]);
        check.That("restore accepts a changed title, not another app", restorer.TakeMatches([Info(12, "Old title", @"C:\b\other.exe")], _ => false).Count == 0
            && restorer.TakeMatches([Info(13, "New title")], _ => false).Count == 1);
        restorer.AddRecreated(Info(1, "Doc"));
        check.That("recreated window needs same process and title", restorer.TakeMatches([Info(14, "Doc", pid: 8), Info(15, "Else")], _ => false).Count == 0);
        now += 6000;
        check.That("recreated window is forgotten after a few seconds", restorer.TakeMatches([Info(16, "Doc")], _ => false).Count == 0 && !restorer.HasPending);
    }
}
