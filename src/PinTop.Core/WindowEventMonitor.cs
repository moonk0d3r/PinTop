using PinTop.Core.Interop;
using static PinTop.Core.Interop.NativeMethods;

namespace PinTop.Core;

public enum MonitorMode
{
    /// <summary>No hooks at all.</summary>
    Idle,
    /// <summary>Only what is needed to keep pinned windows on top.</summary>
    Pins,
    /// <summary>Also track titles and visibility for the window list.</summary>
    Full
}

/// <summary>Out-of-context WinEvent hooks. Callbacks arrive on the thread that set the mode.</summary>
public sealed class WindowEventMonitor : IDisposable
{
    private readonly WinEventProc _callback; // held in a field so it is not collected while hooked
    private readonly List<nint> _hooks = [];

    public WindowEventMonitor() => _callback = (_, type, hwnd, idObject, idChild, _, _) =>
    {
        // An exception must not cross the native code that calls us.
        try { OnEvent(type, hwnd, idObject, idChild); }
        catch (Exception e) { Faulted?.Invoke(e); }
    };

    public MonitorMode Mode { get; private set; }

    public event Action<Exception>? Faulted;
    public event Action<nint>? Destroyed;
    /// <summary>Something that can affect z-order happened.</summary>
    public event Action? ZOrderChanged;
    /// <summary>The list of windows, or one of their titles, may be out of date.</summary>
    public event Action? ListChanged;

    public void SetMode(MonitorMode mode)
    {
        if (mode == Mode) return;
        Unhook();
        Mode = mode;
        if (mode == MonitorMode.Idle) return;

        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MINIMIZEEND, EVENT_SYSTEM_MINIMIZEEND);
        Hook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_REORDER);
        if (mode == MonitorMode.Full)
        {
            Hook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE);
            Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED);
        }
    }

    private void Hook(uint min, uint max)
    {
        nint hook = SetWinEventHook(min, max, 0, _callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (hook != 0) _hooks.Add(hook);
    }

    private void OnEvent(uint type, nint hwnd, int idObject, int idChild)
    {
        if (type == EVENT_OBJECT_REORDER)
        {
            // Top-level z-order changes are reported against the desktop window.
            if (hwnd == GetDesktopWindow()) ZOrderChanged?.Invoke();
            return;
        }
        if (idObject != 0 || idChild != 0 || hwnd == 0) return;

        if (type == EVENT_OBJECT_DESTROY)
        {
            Destroyed?.Invoke(hwnd);
            // The window is already gone, so its ancestry can no longer be checked.
            if (Mode == MonitorMode.Full) ListChanged?.Invoke();
            return;
        }
        if (GetAncestor(hwnd, GA_ROOT) != hwnd) return;

        if (type is EVENT_SYSTEM_FOREGROUND or EVENT_SYSTEM_MINIMIZEEND or EVENT_OBJECT_SHOW) ZOrderChanged?.Invoke();
        if (Mode == MonitorMode.Full) ListChanged?.Invoke();
    }

    private void Unhook()
    {
        foreach (nint hook in _hooks) UnhookWinEvent(hook);
        _hooks.Clear();
    }

    public void Dispose()
    {
        Unhook();
        Mode = MonitorMode.Idle;
    }
}
