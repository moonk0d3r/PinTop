using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PinTop.Core;
using PinTop.Core.Interop;
using PinTop.Services;
using PinTop.Views;

namespace PinTop.Tests;

/// <summary>Shortcut changes and the tray menu, checked inside the process that also renders the visuals.</summary>
internal static class InterfaceTests
{
    public static void Shortcuts(Check check, AppController controller, SettingsStore store)
    {
        Console.WriteLine("Changing shortcuts");
        const ModifierKeys mods = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift;
        var row = controller.ViewModel.Settings.Shortcuts[0];
        void Record(HotkeyGesture? g, bool commit = true) { row.BeginRecording(); row.EndRecording(g, commit); }

        row.BeginRecording();
        check.That("shortcuts are released while recording", Free('T', 3));
        row.EndRecording(null, false);
        check.That("cancel keeps the shortcut", !Free('T', 3) && row.Text == "Ctrl + Alt + T" && row.Error == "");
        Record(new(mods, Key.F11));
        check.That("a new shortcut replaces the old one and is saved", !Free(0x7A, 7) && Free('T', 3) && store.Load().TogglePinHotkey == "Ctrl+Alt+Shift+F11" && row.Error == "", row.Error);
        bool taken = RegisterHotKey(0, 90, 7, 0x79);
        Record(new(mods, Key.F10));
        check.When(taken, "one that is already taken is refused and the old one stays", () => row.Error.Contains("another app") && !Free(0x7A, 7) && store.Load().TogglePinHotkey.EndsWith("F11"));
        UnregisterHotKey(0, 90);
        Record(new(ModifierKeys.Control | ModifierKeys.Alt, Key.P));
        check.That("one PinTop already uses is refused", row.Error.Contains("already used by PinTop") && !Free(0x7A, 7), row.Error);
        Record(new(ModifierKeys.Shift, Key.A));
        check.That("one without Ctrl, Alt or Win is refused", row.Error.StartsWith("Include"), row.Error);
        Record(null);
        check.That("a shortcut can be turned off", row.Text == "Off" && Free(0x7A, 7) && store.Load().TogglePinHotkey == "");
        Record(new(ModifierKeys.Control | ModifierKeys.Alt, Key.T));
        check.That("and back on", !Free('T', 3) && row.Error == "", row.Error);
    }

    public static void TrayMenu(Check check, AppController controller, nint window, MainWindow main, string folder)
    {
        Console.WriteLine("Tray menu");
        var menu = controller.Tray.BuildMenu();
        menu.IsOpen = true;
        Pump.For(500);
        var image = new RenderTargetBitmap((int)menu.ActualWidth, (int)menu.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(menu);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using (var file = File.Create(Path.Combine(folder, "14-tray-menu.png"))) png.Save(file);
        menu.IsOpen = false;

        Click("Pause pinning");
        check.That("pause", controller.Pins.IsPaused && !NativeMethods.IsTopmost(window));
        Click("Resume pinning");
        check.That("resume", !controller.Pins.IsPaused && NativeMethods.IsTopmost(window));
        int count = controller.Pins.Count;
        Click(controller.Pins.Pins.First().Info.AppName);
        check.That("a pinned window can be unpinned", controller.Pins.Count == count - 1);
        Click("Unpin all");
        check.That("unpin all", controller.Pins.Count == 0 && !NativeMethods.IsTopmost(window));
        main.Close();
        Pump.For(200);
        check.That("closing the window only hides it", !main.IsVisible);
        Click("Open PinTop");
        check.That("open", main.IsVisible);
        Click("Preferences");
        check.That("preferences", controller.ViewModel.IsSettingsOpen);

        void Click(string name)
        {
            controller.Tray.BuildMenu().Items.OfType<MenuItem>().First(i => ((TextBlock)i.Header).Text == name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump.For(150);
        }
    }

    private static bool Free(int key, uint modifiers)
    {
        bool ok = RegisterHotKey(0, 91, modifiers, (uint)key);
        if (ok) UnregisterHotKey(0, 91);
        return ok;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}
