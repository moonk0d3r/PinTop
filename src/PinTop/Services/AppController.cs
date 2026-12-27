using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using PinTop.Controls;
using PinTop.Core;
using PinTop.Core.Interop;
using PinTop.ViewModels;
using PinTop.Views;

namespace PinTop.Services;

/// <summary>Connects window events, pins, shortcuts, tray and settings. Knows nothing about how the UI looks.</summary>
internal sealed class AppController : IDisposable
{
    private static readonly TimeSpan ClosedPinGrace = TimeSpan.FromSeconds(60);

    private readonly WindowEventMonitor _monitor = new();
    private readonly PinRestorer _restorer = new();
    private readonly PinIndicator _indicator = new();
    private readonly SettingsStore _store;
    private readonly TrayIcon _tray;
    internal TrayIcon Tray => _tray;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _graceTimer = new() { Interval = ClosedPinGrace + TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _recreateTimer = new() { Interval = PinRestorer.RecreateWindow + TimeSpan.FromSeconds(1) };

    // A window that has just appeared may still be too busy to answer, so restoring its pin is tried again.
    private readonly DispatcherTimer _busyTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly List<(WindowInfo Window, int TriesLeft)> _busy = [];

    // Windows closes apps one by one at sign-out, often before PinTop hears about it. Pins that closed
    // moments ago are therefore kept in the saved list for a little while.
    private readonly List<(SavedPin Pin, long ClosedAt)> _recentlyClosed = [];
    private MainWindow? _window;
    private bool _frozen;

    public AppController(SettingsStore store)
    {
        _store = store;
        Settings = store.Load();
        Motion.Preference = Settings.Motion;
        Theme.Apply(Settings.Theme);

        Pins.ReleaseLeftovers();
        Pins.Changed += OnPinsChanged;
        Pins.Lost += OnPinLost;
        // Back to normal error handling, outside the native callback.
        _monitor.Faulted += e => Application.Current.Dispatcher.BeginInvoke(() => ExceptionDispatchInfo.Throw(e));
        _monitor.Destroyed += Pins.OnWindowDestroyed;
        _monitor.ZOrderChanged += Pins.Verify;
        // Throttled, not debounced: a busy app cannot postpone the refresh forever.
        _monitor.ListChanged += () => { if (!_refreshTimer.IsEnabled) _refreshTimer.Start(); };
        _refreshTimer.Tick += (_, _) => { _refreshTimer.Stop(); Refresh(); };
        _busyTimer.Tick += (_, _) => RetryBusy();
        _graceTimer.Tick += (_, _) => { _graceTimer.Stop(); Persist(); };
        _recreateTimer.Tick += (_, _) => { _recreateTimer.Stop(); UpdateMonitor(); };
        Hotkeys.Pressed += OnHotkey;

        ViewModel = new MainViewModel(this);
        _tray = new TrayIcon(this);
        LoadHotkeys();

        if (Settings.RestorePins) _restorer.AddFromLastSession(Settings.Pins);
        Refresh();
        UpdateMonitor();
    }

    public AppSettings Settings { get; }
    public ThemeService Theme { get; } = new();
    public PinManager Pins { get; } = new();
    public HotkeyService Hotkeys { get; } = new();
    public MainViewModel ViewModel { get; }

    // ---- Pinning

    public void Toggle(nint hwnd)
    {
        bool pinned = Pins.IsPinned(hwnd);
        string name = (pinned ? Pins.Pins.First(p => p.Handle == hwnd).Info : WindowCatalog.Describe(hwnd))?.AppName ?? "Window";
        bool ownsTopmost = !pinned || Pins.Pins.First(p => p.Handle == hwnd).OwnsTopmost;
        var result = pinned ? Pins.Unpin(hwnd) : Pins.Pin(hwnd);
        switch (result)
        {
            case PinResult.Success when pinned:
                Say(ownsTopmost ? $"{name} unpinned" : $"{name} unpinned, but it keeps itself on top");
                break;
            case PinResult.Success:
                Say(Pins.IsPaused ? $"{name} will be pinned when you resume" : $"{name} pinned");
                break;
            default:
                Say(Explain(result, name, pinned), isError: true);
                break;
        }
    }

    public void UnpinAll()
    {
        _restorer.Clear();
        _busy.Clear();
        _recentlyClosed.Clear();
        if (Pins.Count == 0)
        {
            Persist();
            Say("Nothing is pinned");
            return;
        }
        Pins.UnpinAll();
        if (Pins.Count == 0) Say("All windows unpinned");
        else Say(Explain(PinResult.NotResponding, Pins.Pins.First().Info.AppName, unpinning: true), isError: true);
    }

    public void TogglePause()
    {
        if (Pins.IsPaused)
        {
            var dropped = Pins.Resume();
            if (dropped.Count == 0) Say("Pinning resumed");
            else Say($"Pinning resumed, but {dropped[0].Info.AppName} could not be pinned", isError: true);
        }
        else
        {
            var stuck = Pins.Pause();
            if (stuck.Count == 0) Say("Pinning paused");
            else Say($"Paused, but {stuck[0].Info.AppName} is not responding and stays on top", isError: true);
        }
    }

    private static string Explain(PinResult result, string name, bool unpinning) => result switch
    {
        PinResult.Protected => $"{name} runs as administrator, so Windows does not let PinTop change it",
        PinResult.NotResponding => $"{name} is not responding. Try again in a moment",
        PinResult.NotEligible => "This window can't be pinned",
        _ => $"Windows did not {(unpinning ? "unpin" : "pin")} {name}"
    };

    /// <summary>Feedback goes to the toast when PinTop is in front, otherwise to a desktop notification.</summary>
    private void Say(string message, bool isError = false)
    {
        if (_window is { IsVisible: true, IsActive: true })
        {
            if (Settings.Notifications || isError) ViewModel.ShowToast(message, isError);
        }
        else if (Settings.Notifications) _tray.Notify(message);
        else if (isError) System.Media.SystemSounds.Beep.Play();
    }

    private void OnPinsChanged()
    {
        Persist();
        UpdateIndicator();
        UpdateMonitor();
        _tray.Update();
        Refresh();
    }

    private void OnPinLost(PinnedWindow pin)
    {
        _restorer.AddRecreated(pin.Info);
        _recreateTimer.Stop();
        _recreateTimer.Start();
        if (!Settings.RestorePins) return;
        _recentlyClosed.Add((SavedPin.From(pin.Info), Environment.TickCount64));
        _graceTimer.Stop();
        _graceTimer.Start();
    }

    public void UpdateIndicator()
    {
        _indicator.Update(Settings.ShowIndicator && !Pins.IsPaused ? Pins.Pins.Select(p => p.Handle) : [], Settings.IndicatorRgb);
    }

    // ---- Window list

    private bool ListNeeded => _window is { IsVisible: true } || _restorer.HasPending;

    /// <summary>Hooks only what is needed right now; with no pins and no visible list that is nothing.</summary>
    private void UpdateMonitor() =>
        _monitor.SetMode(ListNeeded ? MonitorMode.Full : Pins.Count > 0 ? MonitorMode.Pins : MonitorMode.Idle);

    public void Refresh()
    {
        if (!ListNeeded) return;
        var windows = WindowCatalog.GetOpenWindows();
        if (_restorer.HasPending)
        {
            var matches = _restorer.TakeMatches(windows, Pins.IsPinned);
            if (matches.Count > 0)
            {
                foreach (var match in matches) Restore(match, triesLeft: 10); // each one refreshes the list
                UpdateMonitor();
                return;
            }
        }
        if (_window is { IsVisible: true }) ViewModel.Update(windows);
    }

    private void Restore(WindowInfo window, int triesLeft)
    {
        if (NativeMethods.GetProcessId(window.Handle) != window.ProcessId) return; // closed in the meantime
        if (Pins.Pin(window.Handle) != PinResult.NotResponding || triesLeft == 0) return;
        _busy.Add((window, triesLeft - 1));
        _busyTimer.Start();
    }

    private void RetryBusy()
    {
        _busyTimer.Stop();
        var waiting = _busy.ToArray();
        _busy.Clear();
        foreach (var (window, triesLeft) in waiting) Restore(window, triesLeft);
    }

    // ---- Shortcuts

    private void LoadHotkeys()
    {
        var failed = new List<string>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            string saved = HotkeyText(action);
            HotkeyGesture.TryParse(saved, out var gesture);
            if (Hotkeys.Load(action, gesture) == HotkeyStatus.InUseByAnotherApp) failed.Add(saved);
        }
        if (failed.Count > 0) _tray.Notify($"{string.Join(", ", failed)} is used by another app. Choose a different shortcut in Preferences.");
    }

    private string HotkeyText(HotkeyAction action) => action switch
    {
        HotkeyAction.TogglePin => Settings.TogglePinHotkey,
        HotkeyAction.OpenPinTop => Settings.OpenHotkey,
        _ => Settings.UnpinAllHotkey
    };

    public HotkeyStatus ChangeHotkey(HotkeyAction action, HotkeyGesture? gesture)
    {
        var status = Hotkeys.Change(action, gesture);
        if (status is HotkeyStatus.Active or HotkeyStatus.Disabled)
        {
            string text = gesture?.ToString() ?? "";
            if (action == HotkeyAction.TogglePin) Settings.TogglePinHotkey = text;
            else if (action == HotkeyAction.OpenPinTop) Settings.OpenHotkey = text;
            else Settings.UnpinAllHotkey = text;
            SaveSettings();
        }
        return status;
    }

    private void OnHotkey(HotkeyAction action)
    {
        if (action == HotkeyAction.OpenPinTop) ShowWindow();
        else if (action == HotkeyAction.UnpinAll) UnpinAll();
        else
        {
            nint target = WindowCatalog.ResolveTarget(NativeMethods.GetForegroundWindow());
            if (target != 0) Toggle(target);
            else Say("This window can't be pinned", isError: true);
        }
    }

    // ---- Settings

    public void SaveSettings()
    {
        if (!_frozen) _store.Save(Settings);
    }

    /// <summary>Writes the current pins, if the user asked for them to be remembered.</summary>
    public void Persist()
    {
        if (_frozen) return;
        long cutoff = Environment.TickCount64 - (long)ClosedPinGrace.TotalMilliseconds;
        _recentlyClosed.RemoveAll(c => c.ClosedAt < cutoff);
        List<SavedPin> pins = Settings.RestorePins
            ? [.. Pins.Pins.Select(p => SavedPin.From(p.Info with { Title = NativeMethods.GetText(p.Handle) is { Length: > 0 } t ? t : p.Info.Title })),
               .. _restorer.PendingFromLastSession, .. _recentlyClosed.Select(c => c.Pin)]
            : [];
        pins = pins.Distinct().ToList();
        if (pins.SequenceEqual(Settings.Pins)) return;
        Settings.Pins = pins;
        _store.Save(Settings);
    }

    // ---- Window and lifetime

    public void ShowWindow()
    {
        _window ??= new MainWindow(this);
        _window.Present();
        UpdateMonitor();
        Refresh();
    }

    public void ShowSettings()
    {
        ShowWindow();
        ViewModel.IsSettingsOpen = true;
    }

    public void OnWindowHidden()
    {
        UpdateMonitor();
        if (Settings.TrayHintShown) return;
        Settings.TrayHintShown = true;
        SaveSettings();
        if (Settings.Notifications) _tray.Notify("PinTop keeps running here. Right-click the icon to quit.");
    }

    public void OnSessionEnding()
    {
        Persist();
        _frozen = true;
    }

    public void Quit() => Application.Current.Shutdown();

    /// <summary>Best effort from any thread when the process is about to die.</summary>
    public void EmergencyRelease()
    {
        // The UI thread may be changing the pins right now. What is missed here, the next start releases.
        try { Pins.Release(); } catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        Persist();
        _frozen = true;
        _monitor.Dispose();
        _indicator.Update([], 0);
        Pins.Release();
        Hotkeys.Dispose();
        _tray.Dispose();
        Theme.Dispose();
    }
}
