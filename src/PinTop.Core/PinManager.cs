using System.Runtime.InteropServices;
using PinTop.Core.Interop;
using static PinTop.Core.Interop.NativeMethods;

namespace PinTop.Core;

public enum PinResult { Success, NotEligible, Protected, NotResponding, Failed }

public sealed class PinnedWindow(WindowInfo info, bool ownsTopmost)
{
    public WindowInfo Info { get; } = info;
    public nint Handle => Info.Handle;

    /// <summary>False when the application had already made itself topmost; we then leave that state alone.</summary>
    public bool OwnsTopmost { get; } = ownsTopmost;

    internal Queue<long> Reasserts { get; } = new();
}

/// <summary>
/// Owns the set of pinned windows. Single-threaded: call it from the thread that pumps window events.
/// </summary>
public sealed class PinManager
{
    private const uint Flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER;
    private const int MaxReasserts = 5;
    private const long ReassertPeriodMs = 3000;
    private const uint ResponseTimeoutMs = 1000;

    // Left on windows we made topmost, so that after a crash we still know the state is ours to undo.
    private const string Marker = "PinTop.Pinned";

    private readonly Dictionary<nint, PinnedWindow> _pins = [];

    public IReadOnlyCollection<PinnedWindow> Pins => _pins.Values;
    public int Count => _pins.Count;
    public bool IsPaused { get; private set; }

    /// <summary>The set of pins, or the paused state, changed.</summary>
    public event Action? Changed;
    /// <summary>A pinned window was closed by its application.</summary>
    public event Action<PinnedWindow>? Lost;

    public bool IsPinned(nint hwnd) => _pins.ContainsKey(hwnd);

    /// <summary>Pins a window. While paused the choice is only remembered, and applied on resume.</summary>
    public PinResult Pin(nint hwnd)
    {
        if (_pins.TryGetValue(hwnd, out var existing))
        {
            if (IsSameWindow(existing)) return PinResult.Success;
            _pins.Remove(hwnd); // the handle was recycled for another window
        }
        if (!WindowCatalog.IsEligible(hwnd) || WindowCatalog.Describe(hwnd) is not { } info) return PinResult.NotEligible;

        var pin = new PinnedWindow(info, ownsTopmost: !IsTopmost(hwnd) || GetProp(hwnd, Marker) != 0);
        if (IsPaused)
        {
            if (info.IsProtected) return PinResult.Protected;
        }
        else
        {
            var result = Raise(pin);
            if (result != PinResult.Success) return result;
        }
        _pins[hwnd] = pin;
        Changed?.Invoke();
        return PinResult.Success;
    }

    public PinResult Unpin(nint hwnd)
    {
        if (!_pins.TryGetValue(hwnd, out var pin)) return PinResult.Success;
        var result = Lower(pin);
        if (result != PinResult.Success) return result; // still on top, so keep showing it as pinned
        _pins.Remove(hwnd);
        Changed?.Invoke();
        return PinResult.Success;
    }

    /// <summary>Unpins everything it can and returns how many windows were released.</summary>
    public int UnpinAll()
    {
        int released = 0;
        foreach (var pin in _pins.Values.ToArray())
        {
            if (Lower(pin) != PinResult.Success) continue;
            _pins.Remove(pin.Handle);
            released++;
        }
        if (released > 0) Changed?.Invoke();
        return released;
    }

    /// <summary>Lowers pinned windows but remembers them. Returns those that could not be lowered.</summary>
    public List<PinnedWindow> Pause()
    {
        if (IsPaused) return [];
        IsPaused = true;
        var failed = _pins.Values.Where(p => Lower(p) != PinResult.Success).ToList();
        Changed?.Invoke();
        return failed;
    }

    /// <summary>Raises remembered windows again. Windows that can no longer be pinned are dropped and returned.</summary>
    public List<PinnedWindow> Resume()
    {
        if (!IsPaused) return [];
        IsPaused = false;
        var failed = _pins.Values.Where(p => !IsSameWindow(p) || Raise(p) != PinResult.Success).ToList();
        foreach (var pin in failed) _pins.Remove(pin.Handle);
        Changed?.Invoke();
        return failed;
    }

    /// <summary>Lowers windows that an earlier run left on top because it was killed or crashed.</summary>
    public void ReleaseLeftovers()
    {
        foreach (nint hwnd in WindowCatalog.GetTopLevelWindows())
            if (!_pins.ContainsKey(hwnd) && GetProp(hwnd, Marker) != 0 && Apply(hwnd, topmost: false) == PinResult.Success) RemoveProp(hwnd, Marker);
    }

    /// <summary>Puts windows back the way they were found. Used on exit; raises no events.</summary>
    public void Release()
    {
        foreach (var pin in _pins.Values) Lower(pin);
        _pins.Clear();
    }

    public void OnWindowDestroyed(nint hwnd)
    {
        if (!_pins.Remove(hwnd, out var pin)) return;
        Lost?.Invoke(pin);
        Changed?.Invoke();
    }

    /// <summary>
    /// Restores the topmost flag on pins that lost it. Windows that still have it are not touched,
    /// so the common case costs one style read per pin and cannot flicker.
    /// </summary>
    public void Verify()
    {
        foreach (var pin in _pins.Values.ToArray())
        {
            if (!IsSameWindow(pin)) { OnWindowDestroyed(pin.Handle); continue; }
            if (IsPaused || IsTopmost(pin.Handle)) continue;

            // Do not fight an application that insists on removing the flag.
            long now = Environment.TickCount64;
            while (pin.Reasserts.TryPeek(out long t) && now - t > ReassertPeriodMs) pin.Reasserts.Dequeue();
            if (pin.Reasserts.Count >= MaxReasserts) continue;
            pin.Reasserts.Enqueue(now);
            Raise(pin);
        }
    }

    // Windows reuses handles, also within one process, so compare what a window keeps for life.
    private static bool IsSameWindow(PinnedWindow pin) =>
        IsWindow(pin.Handle) && GetProcessId(pin.Handle) == pin.Info.ProcessId && GetClass(pin.Handle) == pin.Info.ClassName;

    private static PinResult Raise(PinnedWindow pin)
    {
        var result = Apply(pin.Handle, topmost: true);
        if (result == PinResult.Success && pin.OwnsTopmost) SetProp(pin.Handle, Marker, 1);
        return result == PinResult.Failed && pin.Info.IsProtected ? PinResult.Protected : result;
    }

    private static PinResult Lower(PinnedWindow pin)
    {
        if (!pin.OwnsTopmost || !IsSameWindow(pin)) return PinResult.Success;
        var result = Apply(pin.Handle, topmost: false);
        if (result == PinResult.Success) RemoveProp(pin.Handle, Marker);
        return result;
    }

    private static bool IsResponding(nint hwnd)
    {
        if (IsHungAppWindow(hwnd)) return false; // Windows only says so after five seconds
        if (SendMessageTimeout(hwnd, 0 /* WM_NULL */, 0, 0, SMTO_ABORTIFHUNG, ResponseTimeoutMs, out _) != 0) return true;
        return Marshal.GetLastWin32Error() is not (0 or ERROR_TIMEOUT); // other errors are for SetWindowPos to report
    }

    private static PinResult Apply(nint hwnd, bool topmost)
    {
        if (IsTopmost(hwnd) == topmost) return PinResult.Success;
        // SetWindowPos waits for the target, so a target that does not answer would freeze us too.
        if (!IsResponding(hwnd)) return PinResult.NotResponding;
        bool ok = SetWindowPos(hwnd, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, Flags);
        int error = ok ? 0 : Marshal.GetLastWin32Error();
        if (IsTopmost(hwnd) == topmost) return PinResult.Success;
        return error == ERROR_ACCESS_DENIED ? PinResult.Protected : PinResult.Failed;
    }
}
