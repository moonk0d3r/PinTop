using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PinTop.Core;

namespace PinTop.Controls;

/// <summary>Click, then press a key combination. Escape cancels, Backspace or Delete turns the shortcut off.</summary>
public sealed class ShortcutBox : Button
{
    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register(nameof(Shortcut), typeof(string), typeof(ShortcutBox));
    public static readonly DependencyProperty RecorderProperty = DependencyProperty.Register(nameof(Recorder), typeof(IShortcutRecorder), typeof(ShortcutBox));
    private static readonly DependencyPropertyKey IsRecordingKey = DependencyProperty.RegisterReadOnly(nameof(IsRecording), typeof(bool), typeof(ShortcutBox), new PropertyMetadata(false));
    public static readonly DependencyProperty IsRecordingProperty = IsRecordingKey.DependencyProperty;

    public string? Shortcut { get => (string?)GetValue(ShortcutProperty); set => SetValue(ShortcutProperty, value); }
    public IShortcutRecorder? Recorder { get => (IShortcutRecorder?)GetValue(RecorderProperty); set => SetValue(RecorderProperty, value); }
    public bool IsRecording => (bool)GetValue(IsRecordingProperty);

    protected override void OnClick()
    {
        base.OnClick();
        if (IsRecording || Recorder is null) return;
        Focus();
        SetValue(IsRecordingKey, true);
        Recorder.BeginRecording();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!IsRecording) { base.OnPreviewKeyDown(e); return; }
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= ModifierKeys.Windows;

        // Tab still moves focus, which cancels recording.
        if (key == Key.Tab && (modifiers & ~ModifierKeys.Shift) == 0) return;
        e.Handled = true;
        if (HotkeyGesture.IsModifier(key)) return;

        if (modifiers == ModifierKeys.None && key == Key.Escape) Stop(null, commit: false);
        else if (modifiers == ModifierKeys.None && key is Key.Back or Key.Delete && modifiers == ModifierKeys.None) Stop(null, commit: true);
        else Stop(new HotkeyGesture(modifiers, key), commit: true);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (IsRecording) Stop(null, commit: false);
    }

    private void Stop(HotkeyGesture? gesture, bool commit)
    {
        SetValue(IsRecordingKey, false);
        Recorder?.EndRecording(gesture, commit);
    }
}

public interface IShortcutRecorder
{
    void BeginRecording();
    void EndRecording(HotkeyGesture? gesture, bool commit);
}
