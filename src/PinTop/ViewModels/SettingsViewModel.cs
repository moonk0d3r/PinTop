using System.Windows.Media;
using PinTop.Controls;
using PinTop.Core;
using PinTop.Services;

namespace PinTop.ViewModels;

internal sealed class SettingsViewModel : ObservableObject
{
    private readonly AppController _app;
    private string _startupError = "";

    public SettingsViewModel(AppController app)
    {
        _app = app;
        Shortcuts =
        [
            new ShortcutViewModel(app, this, HotkeyAction.TogglePin, "Toggle active window"),
            new ShortcutViewModel(app, this, HotkeyAction.OpenPinTop, "Open PinTop"),
            new ShortcutViewModel(app, this, HotkeyAction.UnpinAll, "Unpin all")
        ];
        IndicatorColors = new[] { ("Lavender", "#B8ADFF"), ("Mint", "#80D9B2"), ("Sky", "#6CB8FF"), ("Amber", "#FFC36B"), ("Rose", "#FF8FA3"), ("White", "#FFFFFF") }
            .Select(c => new ColorChoice(this, c.Item1, c.Item2)).ToArray();
    }

    private AppSettings S => _app.Settings;
    public event Action? ShortcutsChanged;

    public ShortcutViewModel[] Shortcuts { get; }
    public ColorChoice[] IndicatorColors { get; }

    public bool IsMidnight { get => S.Theme == AppTheme.Midnight; set { if (value) SetTheme(AppTheme.Midnight); } }
    public bool IsDaylight { get => S.Theme == AppTheme.Daylight; set { if (value) SetTheme(AppTheme.Daylight); } }
    public bool IsSystemTheme { get => S.Theme == AppTheme.System; set { if (value) SetTheme(AppTheme.System); } }

    private void SetTheme(AppTheme theme)
    {
        if (S.Theme == theme) return;
        S.Theme = theme;
        _app.Theme.Apply(theme);
        Saved(nameof(IsMidnight), nameof(IsDaylight), nameof(IsSystemTheme));
    }

    public bool IsMotionSystem { get => S.Motion == MotionPreference.System; set { if (value) SetMotion(MotionPreference.System); } }
    public bool IsMotionReduced { get => S.Motion == MotionPreference.Reduced; set { if (value) SetMotion(MotionPreference.Reduced); } }
    public bool IsMotionFull { get => S.Motion == MotionPreference.Full; set { if (value) SetMotion(MotionPreference.Full); } }

    private void SetMotion(MotionPreference motion)
    {
        S.Motion = Motion.Preference = motion;
        Saved(nameof(IsMotionSystem), nameof(IsMotionReduced), nameof(IsMotionFull));
    }

    public bool LaunchAtStartup
    {
        get => StartupService.IsEnabled;
        set
        {
            StartupError = StartupService.Set(value) ? "" : "Windows did not allow this change.";
            Raise();
        }
    }
    public string StartupError { get => _startupError; private set => Set(ref _startupError, value); }

    public bool RestorePins { get => S.RestorePins; set { S.RestorePins = value; _app.Persist(); Saved(nameof(RestorePins)); } }
    public bool Notifications { get => S.Notifications; set { S.Notifications = value; Saved(nameof(Notifications)); } }
    public bool CloseToTray { get => S.CloseToTray; set { S.CloseToTray = value; Saved(nameof(CloseToTray)); } }

    public bool IsIndicatorSupported => PinIndicator.IsSupported;
    public string IndicatorHint => IsIndicatorSupported ? "Colors the border of pinned windows" : "Needs Windows 11";
    public bool ShowIndicator
    {
        get => S.ShowIndicator && IsIndicatorSupported;
        set { S.ShowIndicator = value; _app.UpdateIndicator(); Saved(nameof(ShowIndicator)); }
    }

    public string IndicatorColor
    {
        get => S.IndicatorColor;
        set
        {
            S.IndicatorColor = value;
            _app.UpdateIndicator();
            Saved();
            foreach (var choice in IndicatorColors) choice.Refresh();
        }
    }

    internal void OnShortcutsChanged()
    {
        foreach (var s in Shortcuts) s.Refresh();
        ShortcutsChanged?.Invoke();
    }

    private void Saved(params string[] names)
    {
        _app.SaveSettings();
        foreach (string name in names) Raise(name);
    }
}

internal sealed class ColorChoice(SettingsViewModel owner, string name, string hex) : ObservableObject
{
    public string Name => name;
    public Brush Brush { get; } = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    public bool IsSelected
    {
        get => owner.IndicatorColor.Equals(hex, StringComparison.OrdinalIgnoreCase);
        set { if (value && !IsSelected) owner.IndicatorColor = hex; }
    }
    public void Refresh() => Raise(nameof(IsSelected));
}

internal sealed class ShortcutViewModel(AppController app, SettingsViewModel owner, HotkeyAction action, string label) : ObservableObject, IShortcutRecorder
{
    private string _error = "";

    public string Label => label;
    public string Text => app.Hotkeys.Get(action)?.ToString().Replace("+", " + ") ?? "Off";
    public string AccessibleName => $"{label} shortcut, {Text}. Press to change";
    public string Error
    {
        get => _error.Length > 0 ? _error
            : app.Hotkeys.Get(action) is not null && !app.Hotkeys.IsActive(action) && !_recording ? "Used by another app. Choose a different shortcut." : "";
        private set { _error = value; Raise(); }
    }
    private bool _recording;

    public void BeginRecording()
    {
        _recording = true;
        Error = "";
        app.Hotkeys.Suspend(); // so the current shortcuts can be pressed without triggering them
    }

    public void EndRecording(HotkeyGesture? gesture, bool commit)
    {
        app.Hotkeys.Resume();
        _recording = false;
        string error = "";
        if (commit && gesture is { IsValid: false }) error = "Include Ctrl, Alt or Win.";
        else if (commit)
        {
            error = app.ChangeHotkey(action, gesture) switch
            {
                HotkeyStatus.InUseByAnotherApp => $"{gesture} is used by another app. Nothing changed.",
                HotkeyStatus.DuplicateInPinTop => $"{gesture} is already used by PinTop. Nothing changed.",
                _ => ""
            };
        }
        Error = error;
        owner.OnShortcutsChanged();
    }

    public void Refresh()
    {
        Raise(nameof(Text));
        Raise(nameof(AccessibleName));
        Raise(nameof(Error));
    }
}
