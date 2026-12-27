using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using PinTop.Core;
using PinTop.Core.Interop;

namespace PinTop.Tests;

/// <summary>Drives the built application through UI Automation and real key presses.</summary>
internal static class AppTests
{
    public static void Run(Check check, string source)
    {
        Console.WriteLine("\nApplication");
        Isolation.Require(source);
        // Portable copy, so the user's own settings are never touched.
        string dir = Path.Combine(Path.GetTempPath(), "PinTopApp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(source))!)) File.Copy(file, Path.Combine(dir, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(dir, SettingsStore.PortableMarker), "");
        string exe = Path.Combine(dir, "PinTop.exe"), shots = Path.Combine(Environment.CurrentDirectory, "artifacts", "screenshots");
        Directory.CreateDirectory(shots);
        var store = new SettingsStore(dir);
        var initial = TestSettings();
        initial.RestorePins = true;
        store.Save(initial);

        using var a = new TestWindow("PinTop Test Alpha", 60, 60);
        using var b = new TestWindow("PinTop Test Beta", 120, 100);
        Process app = Process.Start(exe);
        try
        {
            var ui = new Ui(app);
            check.That("window opens", ui.Window is not null);
            if (ui.Window is null) return;
            ui.SetSearch("PinTop Test");
            check.That("search narrows the list to matching windows", Pump.Until(() => ui.Rows().Count == 2), $"{ui.Rows().Count} rows");
            ui.Shot(shots, "1-empty");

            ui.Row("Alpha")!.Toggle();
            check.That("row click pins the real window", Pump.Until(() => NativeMethods.IsTopmost(a.Handle)));
            check.That("row, headline and accessibility state agree", Pump.Until(() => ui.Row("Alpha")?.Current.ToggleState == ToggleState.On && ui.Has("1 window pinned") && ui.Has("PINNED · 1")));
            check.That("search text is kept while pinning", ui.Search == "PinTop Test");
            Pump.For(500);
            ui.Shot(shots, "2-pinned");
            check.When(b.Focus(), "pin holds with the app running", () => Z.Above(a.Handle, b.Handle));

            ui.Press("Pause pinning");
            check.That("pause lowers the window and updates the UI", Pump.Until(() => !NativeMethods.IsTopmost(a.Handle) && ui.Has("Paused")));
            Pump.For(400);
            ui.Shot(shots, "3-paused");
            ui.Press("Resume pinning");
            check.That("resume raises it", Pump.Until(() => NativeMethods.IsTopmost(a.Handle) && ui.Has("Active")));

            check.When(b.Focus() && NativeMethods.GetForegroundWindow() == b.Handle, "toggle shortcut pins the focused window", () => { Keys(ToggleKey); return Pump.Until(() => NativeMethods.IsTopmost(b.Handle)); });
            check.When(b.Focus() && NativeMethods.GetForegroundWindow() == b.Handle, "toggle shortcut again unpins it", () => { Keys(ToggleKey); return Pump.Until(() => !NativeMethods.IsTopmost(b.Handle)); });
            check.That("shortcut is really registered system-wide", !TryRegister(ToggleKey) && !TryRegister(OpenKey) && !TryRegister(UnpinKey));

            ui.Select("Pinned");
            check.That("Pinned filter shows only pins", Pump.Until(() => ui.Rows().Count == 1), string.Join(" | ", ui.Rows().Select(r => r.Current.Name)));
            ui.Shot(shots, "4a-pinned-filter");
            ui.SetSearch("zzz-no-such-window");
            check.That("empty search message", Pump.Until(() => ui.Has("No matching windows.")));
            Pump.For(300);
            ui.Shot(shots, "4-no-matches");
            ui.Select("All");
            ui.SetSearch("PinTop Test");

            ui.Press("Preferences");
            check.That("preferences open", Pump.Until(() => ui.Has("Back to windows")));
            Pump.For(400);
            ui.Shot(shots, "5-preferences");
            ui.Select("Appearance: Daylight");
            check.That("theme is saved", Pump.Until(() => store.Load().Theme == AppTheme.Daylight));
            Pump.For(500);
            ui.Shot(shots, "6-preferences-daylight");
            ui.ScrollToEnd();
            Pump.For(300);
            ui.Shot(shots, "7-preferences-shortcuts");
            ui.Press("Back to windows");
            Pump.For(500);
            ui.Shot(shots, "8-daylight");
            ui.Resize(360, 600);
            Pump.For(400);
            ui.Shot(shots, "9-narrow");
            ui.Press("Preferences");
            Pump.For(500);
            ui.Shot(shots, "10-narrow-preferences");
            ui.Press("Back to windows");
            ui.Resize(660, 600);

            ui.Press("Close");
            check.That("close hides to the tray and the pin survives", Pump.Until(() => !NativeMethods.IsWindowVisible(ui.Handle)) && !app.HasExited && NativeMethods.IsTopmost(a.Handle));
            check.When(b.Focus(), "pin holds with the interface closed", () => Z.Above(a.Handle, b.Handle));
            app.Refresh();
            var cpu = app.TotalProcessorTime;
            Pump.For(5000);
            app.Refresh();
            double used = (app.TotalProcessorTime - cpu).TotalMilliseconds;
            check.That("idle in the tray uses almost no CPU", used < 100, $"{used:0} ms over 5 s");
            Console.WriteLine($"        idle: {used:0} ms CPU over 5 s, {app.PrivateMemorySize64 / 1048576} MB private, {app.WorkingSet64 / 1048576} MB working set");

            Keys(OpenKey);
            check.That("open shortcut opens the interface", Pump.Until(() => NativeMethods.IsWindowVisible(ui.Handle)));
            using (var second = Process.Start(exe)) check.That("a second copy hands over and exits", second.WaitForExit(8000) && !app.HasExited);

            Quit(exe);
            check.That("quitting releases the window", app.WaitForExit(8000) && !NativeMethods.IsTopmost(a.Handle));
            check.That("pins are remembered when enabled", store.Load().Pins is [{ Exe: "PinTop.Tests.exe" } saved] && saved.TitleTag == SavedPin.Tag("PinTop Test Alpha"));

            app.Dispose();
            app = Process.Start(new ProcessStartInfo(exe, "--minimized"))!;
            check.That("a fresh start restores the pin by app and title", Pump.Until(() => NativeMethods.IsTopmost(a.Handle), 10000));
            a.Send("recreate");
            check.That("a recreated window is pinned again", Pump.Until(() => NativeMethods.IsTopmost(a.Handle), 4000));
            Keys(UnpinKey);
            check.That("unpin-all shortcut unpins everything", Pump.Until(() => !NativeMethods.IsTopmost(a.Handle)));
            Quit(exe);
            app.WaitForExit(8000);

            RegisterHotKey(0, 99, 7, ToggleKey);
            app.Dispose();
            app = Process.Start(exe);
            ui = new Ui(app);
            ui.Press("Preferences");
            check.That("a taken shortcut is reported in preferences", Pump.Until(() => ui.Has("Used by another app. Choose a different shortcut.")));
            UnregisterHotKey(0, 99);
            Quit(exe);
            app.WaitForExit(8000);
            string log = Path.Combine(dir, "error.log");
            check.That("no unexpected errors were logged", !File.Exists(log), File.Exists(log) ? File.ReadAllText(log)[..Math.Min(1500, (int)new FileInfo(log).Length)] : "");
        }
        finally
        {
            if (!app.HasExited) { app.Kill(); app.WaitForExit(); }
            app.Dispose();
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void Quit(string exe) { using var p = Process.Start(exe, "--exit"); p.WaitForExit(10000); }

    private static bool TryRegister(int key)
    {
        bool ok = RegisterHotKey(0, 98, 7, (uint)key);
        if (ok) UnregisterHotKey(0, 98);
        return ok;
    }

    // Uncommon shortcuts, so a PinTop the user has running is never involved.
    private const int ToggleKey = 0x74, OpenKey = 0x75, UnpinKey = 0x76; // F5, F6, F7
    public static AppSettings TestSettings() => new()
    {
        TogglePinHotkey = "Ctrl+Alt+Shift+F5", OpenHotkey = "Ctrl+Alt+Shift+F6", UnpinAllHotkey = "Ctrl+Alt+Shift+F7", TrayHintShown = true
    };

    /// <summary>Delivers the message Windows sends for a registered shortcut to one specific process.</summary>
    public static void Hotkey(int id, int processId = 0)
    {
        for (nint w = 0; (w = FindWindowEx(-3, w, null, "PinTop.Hotkeys")) != 0;)
            if (processId == 0 || NativeMethods.GetProcessId(w) == processId) { PostMessage(w, NativeMethods.WM_HOTKEY, id, 0); return; }
    }

    private static void Keys(int key)
    {
        int[] keys = [0x11, 0x12, 0x10, key];
        foreach (int k in keys) keybd_event((byte)k, 0, 0, 0);
        foreach (int k in keys.Reverse()) keybd_event((byte)k, 0, 2, 0);
        Pump.For(300);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? cls, string title);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, int msg, nint w, nint l);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}

internal sealed class Ui
{
    public AutomationElement? Window { get; }
    public nint Handle { get; }

    public Ui(Process app)
    {
        AutomationElement? found = null;
        Pump.Until(() => (found = AutomationElement.RootElement.FindFirst(TreeScope.Children, new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, app.Id), new PropertyCondition(AutomationElement.NameProperty, "PinTop")))) is not null, 15000);
        Window = found;
        Handle = found?.Current.NativeWindowHandle ?? 0;
        Pump.For(600);
    }

    private AutomationElement? Find(string name) => Window!.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
    public bool Has(string text) => Find(text) is not null;

    public List<AutomationElement> Rows() => Window!.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "WindowRow")).Cast<AutomationElement>()
        .Concat(Window!.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true)).Cast<AutomationElement>())
        .Where(e => e.Current.Name.Contains("pinned") && e.Current.Name.Contains(',')).DistinctBy(e => e.Current.Name).ToList();

    public TogglePattern? Row(string title) => Rows().Find(r => r.Current.Name.Contains(title)) is { } row ? (TogglePattern)row.GetCurrentPattern(TogglePattern.Pattern) : null;
    public void Press(string name) { ((InvokePattern)Button(name).GetCurrentPattern(InvokePattern.Pattern)).Invoke(); Pump.For(250); }
    private AutomationElement Button(string name) => Window!.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
        ?? throw new InvalidOperationException($"No button named {name}");
    public void Select(string name) { ((SelectionItemPattern)Window!.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton))).GetCurrentPattern(SelectionItemPattern.Pattern)).Select(); Pump.For(150); }
    private ValuePattern SearchBox => (ValuePattern)Window!.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).GetCurrentPattern(ValuePattern.Pattern);
    public string Search => SearchBox.Current.Value;
    public void SetSearch(string text) { SearchBox.SetValue(text); Pump.For(200); }
    public void Resize(int w, int h)
    {
        double scale = GetDpiForWindow(Handle) / 96.0;
        NativeMethods.SetWindowPos(Handle, 0, 0, 0, (int)(w * scale), (int)(h * scale), 0x16);
    }
    public void ScrollToEnd()
    {
        foreach (AutomationElement e in Window!.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)))
            if (e.GetCurrentPattern(ScrollPattern.Pattern) is ScrollPattern { Current.VerticallyScrollable: true } s) s.SetScrollPercent(-1, 100);
    }

    /// <summary>Captures only PinTop's own window.</summary>
    public void Shot(string folder, string name)
    {
        NativeMethods.GetWindowRect(Handle, out var r);
        using var bitmap = new Bitmap(r.Right - r.Left, r.Bottom - r.Top);
        using (var g = Graphics.FromImage(bitmap))
        {
            nint dc = g.GetHdc();
            PrintWindow(Handle, dc, 2);
            g.ReleaseHdc(dc);
        }
        bitmap.Save(Path.Combine(folder, name + ".png"));
    }

    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
}
