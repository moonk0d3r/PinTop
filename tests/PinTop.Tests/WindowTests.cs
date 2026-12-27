using PinTop.Core;
using PinTop.Core.Interop;

namespace PinTop.Tests;

/// <summary>The pinning engine against real windows and the real z-order.</summary>
internal static class WindowTests
{
    public static void Run(Check check)
    {
        Console.WriteLine("\nPinning engine");
        using var a = new TestWindow("PinTop Test A", 200, 200);
        using var b = new TestWindow("PinTop Test B", 300, 260);
        using var c = new TestWindow("PinTop Test C", 380, 320);
        using var monitor = new WindowEventMonitor();
        var pins = new PinManager();
        int lists = 0;
        monitor.Destroyed += pins.OnWindowDestroyed;
        monitor.ZOrderChanged += pins.Verify;
        monitor.ListChanged += () => lists++;
        monitor.SetMode(MonitorMode.Full);

        var open = WindowCatalog.GetOpenWindows();
        check.That("lists open windows with name and title", open.Any(w => w.Handle == a.Handle && w.Title == "PinTop Test A" && w.AppName.Length > 0));
        check.That("does not list the desktop or taskbar", open.All(w => w.ClassName is not ("Progman" or "Shell_TrayWnd")));

        bool control = b.Focus() && Z.Above(b.Handle, a.Handle);
        check.That("control: a focused window covers an unpinned one", control);

        nint foreground = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowRect(a.Handle, out var before);
        check.That("pin succeeds", pins.Pin(a.Handle) == PinResult.Success && NativeMethods.IsTopmost(a.Handle));
        NativeMethods.GetWindowRect(a.Handle, out var after);
        check.That("pinning does not move the window or take focus", before.Equals(after) && NativeMethods.GetForegroundWindow() == foreground);

        check.When(b.Focus(), "stays above when another app is focused", () => Z.Above(a.Handle, b.Handle));
        b.Send("max");
        check.When(b.Focus(), "stays above a maximized app", () => Z.Above(a.Handle, b.Handle));
        using (var d = new TestWindow("PinTop Test D", 220, 220))
            check.When(d.Focus(), "stays above a newly opened window", () => Z.Above(a.Handle, d.Handle));
        a.Send("move");
        check.When(b.Focus(), "stays above after being moved and resized", () => Z.Above(a.Handle, b.Handle));
        a.Send("min"); a.Send("restore");
        check.When(b.Focus(), "stays above after minimize and restore", () => Z.Above(a.Handle, b.Handle));
        a.Send("drop-topmost");
        check.That("topmost is restored when something removes it", Pump.Until(() => NativeMethods.IsTopmost(a.Handle), 1500));

        pins.Verify();
        check.That("a lost topmost state is found and restored by the check behind those events", NativeMethods.IsTopmost(a.Handle));
        check.That("two windows can be pinned", pins.Pin(c.Handle) == PinResult.Success && pins.Count == 2);
        check.When(b.Focus(), "both stay above", () => Z.Above(a.Handle, b.Handle) && Z.Above(c.Handle, b.Handle));

        check.That("pause lowers every pin and keeps the selection", pins.Pause().Count == 0 && pins.Count == 2 && !NativeMethods.IsTopmost(a.Handle) && !NativeMethods.IsTopmost(c.Handle));
        check.When(b.Focus(), "paused pins can be covered, and stay lowered", () => Z.Above(b.Handle, a.Handle) && !NativeMethods.IsTopmost(a.Handle));
        check.That("resume raises them again", pins.Resume().Count == 0 && NativeMethods.IsTopmost(a.Handle) && NativeMethods.IsTopmost(c.Handle));

        check.That("unpin returns the window to normal", pins.Unpin(a.Handle) == PinResult.Success && !NativeMethods.IsTopmost(a.Handle));
        pins.Pin(a.Handle);
        check.That("unpin all", pins.UnpinAll() == 2 && pins.Count == 0 && !NativeMethods.IsTopmost(a.Handle) && !NativeMethods.IsTopmost(c.Handle));

        b.Send("self-topmost");
        pins.Pin(b.Handle); pins.Unpin(b.Handle);
        check.That("an app's own topmost state is left alone", NativeMethods.IsTopmost(b.Handle));

        // As if a previous PinTop had crashed: a new manager must still be able to undo the pin.
        new PinManager().Pin(a.Handle);
        var next = new PinManager(); next.Pin(a.Handle); next.Unpin(a.Handle);
        check.That("a pin left behind by a crash can be undone", !NativeMethods.IsTopmost(a.Handle));

        pins.Pin(c.Handle);
        PinnedWindow? lost = null;
        pins.Lost += p => lost = p;
        var restorer = new PinRestorer();
        c.Send("recreate");
        check.That("a destroyed window is dropped", Pump.Until(() => lost is not null && pins.Count == 0, 1500));
        if (lost is not null) restorer.AddRecreated(lost.Info);
        check.That("the recreated window is recognized", restorer.TakeMatches(WindowCatalog.GetOpenWindows(), pins.IsPinned) is [var m] && m.Handle == c.Handle);
        check.That("events were received", lists > 0);

        a.Send("hang");
        check.When(Pump.Until(() => NativeMethods.IsHungAppWindow(a.Handle), 8000), "a hung app is reported without blocking", () =>
        {
            long start = Environment.TickCount64;
            return pins.Pin(a.Handle) == PinResult.NotResponding && Environment.TickCount64 - start < 300;
        });
    }
}
