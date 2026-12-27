using System.Diagnostics.CodeAnalysis;
using System.Windows.Input;
using System.Windows.Interop;
using PinTop.Core.Interop;
using static PinTop.Core.Interop.NativeMethods;

namespace PinTop.Core;

public enum HotkeyAction { TogglePin = 1, OpenPinTop = 2, UnpinAll = 3 }

public sealed record HotkeyGesture(ModifierKeys Modifiers, Key Key)
{
    /// <summary>Shift alone is not enough: it would hijack normal typing.</summary>
    public bool IsValid => (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0 && !IsModifier(Key) && Key != Key.None;

    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed;

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(Key is >= Key.D0 and <= Key.D9 ? ((char)('0' + (Key - Key.D0))).ToString() : Key.ToString());
        return string.Join("+", parts);
    }

    public static bool TryParse(string? text, [NotNullWhen(true)] out HotkeyGesture? gesture)
    {
        gesture = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ModifierKeys.None;
        foreach (string part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "win": modifiers |= ModifierKeys.Windows; break;
                case "ctrl": modifiers |= ModifierKeys.Control; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                default: return false;
            }
        }
        string name = parts[^1];
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        if (!Enum.TryParse(name, true, out Key key) || !Enum.IsDefined(key)) return false;
        var result = new HotkeyGesture(modifiers, key);
        if (!result.IsValid) return false;
        gesture = result;
        return true;
    }
}

public enum HotkeyStatus { Active, Disabled, InUseByAnotherApp, DuplicateInPinTop }

/// <summary>Registers global shortcuts on a hidden message-only window.</summary>
public sealed class HotkeyService : IDisposable
{
    private const string WindowName = "PinTop.Hotkeys";
    private static readonly nint HwndMessage = -3;
    private readonly HwndSource _source;
    private readonly Dictionary<HotkeyAction, HotkeyGesture?> _gestures = [];
    private readonly HashSet<HotkeyAction> _registered = [];
    private bool _suspended;

    public HotkeyService()
    {
        _source = new HwndSource(new HwndSourceParameters(WindowName) { ParentWindow = HwndMessage, WindowStyle = 0 });
        _source.AddHook(WndProc);
    }

    /// <summary>Process id of the copy of PinTop that is already running, or 0.</summary>
    public static uint FindRunningInstance() => FindWindowEx(HwndMessage, 0, null, WindowName) is var hwnd and not 0 ? GetProcessId(hwnd) : 0;

    public event Action<HotkeyAction>? Pressed;

    public HotkeyGesture? Get(HotkeyAction action) => _gestures.GetValueOrDefault(action);
    public bool IsActive(HotkeyAction action) => _registered.Contains(action);

    /// <summary>Applies a saved shortcut. The gesture is kept even if another app currently owns it.</summary>
    public HotkeyStatus Load(HotkeyAction action, HotkeyGesture? gesture)
    {
        Release(action);
        _gestures[action] = gesture;
        if (gesture is null) return HotkeyStatus.Disabled;
        return Register(action) ? HotkeyStatus.Active : HotkeyStatus.InUseByAnotherApp;
    }

    /// <summary>Changes a shortcut. On any conflict the previous one stays in place.</summary>
    public HotkeyStatus Change(HotkeyAction action, HotkeyGesture? gesture)
    {
        if (gesture is not null && _gestures.Any(g => g.Key != action && g.Value == gesture)) return HotkeyStatus.DuplicateInPinTop;
        var previous = Get(action);
        var status = Load(action, gesture);
        if (status == HotkeyStatus.InUseByAnotherApp) Load(action, previous);
        return status;
    }

    /// <summary>Lets the settings page receive key presses that are currently global shortcuts.</summary>
    public void Suspend()
    {
        _suspended = true;
        foreach (var action in _gestures.Keys) Release(action);
    }

    public void Resume()
    {
        if (!_suspended) return;
        _suspended = false;
        foreach (var (action, gesture) in _gestures)
            if (gesture is not null) Register(action);
    }

    private bool Register(HotkeyAction action)
    {
        if (_registered.Contains(action)) return true;
        var gesture = _gestures[action]!;
        uint modifiers = MOD_NOREPEAT;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= MOD_ALT;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= MOD_CONTROL;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= MOD_SHIFT;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Windows)) modifiers |= MOD_WIN;
        if (!RegisterHotKey(_source.Handle, (int)action, modifiers, (uint)KeyInterop.VirtualKeyFromKey(gesture.Key))) return false;
        _registered.Add(action);
        return true;
    }

    private void Release(HotkeyAction action)
    {
        if (_registered.Remove(action)) UnregisterHotKey(_source.Handle, (int)action);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            handled = true;
            var action = (HotkeyAction)(int)wParam;
            if (_registered.Contains(action)) Pressed?.Invoke(action); // any program can post this message
        }
        return 0;
    }

    public void Dispose()
    {
        foreach (var action in _registered.ToArray()) Release(action);
        _source.Dispose();
    }
}
