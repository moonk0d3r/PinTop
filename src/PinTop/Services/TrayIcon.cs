using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using PinTop.Core;
using PinTop.Core.Interop;
using Forms = System.Windows.Forms;

namespace PinTop.Services;

internal sealed class TrayIcon : IDisposable
{
    private readonly AppController _app;
    private readonly Forms.NotifyIcon _icon;
    private ContextMenu? _menu;

    public TrayIcon(AppController app)
    {
        _app = app;
        using var stream = Application.GetResourceStream(new Uri("/PinTop;component/Assets/PinTop.ico", UriKind.Relative)).Stream;
        _icon = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize), Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _app.ShowWindow();
            else if (e.Button == Forms.MouseButtons.Right) ShowMenu();
        };
        _icon.BalloonTipClicked += (_, _) => _app.ShowWindow();
        Update();
    }

    public void Update() => _icon.Text = _app.Pins.IsPaused ? "PinTop — paused"
        : _app.Pins.Count == 0 ? "PinTop" : $"PinTop — {_app.Pins.Count} pinned";

    public void Notify(string message) => _icon.ShowBalloonTip(3000, "PinTop", message, Forms.ToolTipIcon.None);

    private void ShowMenu()
    {
        if (_menu is { IsOpen: true }) _menu.IsOpen = false;
        _menu = BuildMenu();
        _menu.IsOpen = true;
        // Without foreground activation the menu would not close when the user clicks elsewhere.
        if (PresentationSource.FromVisual(_menu) is HwndSource source) NativeMethods.SetForegroundWindow(source.Handle);
    }

    internal ContextMenu BuildMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        Add("Open PinTop", "\uE8A7", _app.ShowWindow, _app.Hotkeys.Get(HotkeyAction.OpenPinTop)?.ToString());
        if (_app.Pins.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (var pin in _app.Pins.Pins.OrderBy(p => p.Info.AppName, StringComparer.CurrentCultureIgnoreCase).Take(12))
            {
                nint hwnd = pin.Handle;
                var item = Add(pin.Info.AppName, "\uE73E", () => _app.Toggle(hwnd), "Unpin");
                item.ToolTip = NativeMethods.GetText(hwnd);
            }
        }
        menu.Items.Add(new Separator());
        Add(_app.Pins.IsPaused ? "Resume pinning" : "Pause pinning", _app.Pins.IsPaused ? "\uE768" : "\uE769", _app.TogglePause);
        Add("Unpin all", "\uE894", _app.UnpinAll, _app.Hotkeys.Get(HotkeyAction.UnpinAll)?.ToString()).IsEnabled = _app.Pins.Count > 0;
        menu.Items.Add(new Separator());
        Add("Preferences", "\uE713", _app.ShowSettings);
        Add("Quit PinTop", "\uE7E8", _app.Quit);
        return menu;

        MenuItem Add(string text, string glyph, Action action, string? hint = null)
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
                Icon = glyph,
                InputGestureText = hint ?? ""
            };
            System.Windows.Automation.AutomationProperties.SetName(item, text);
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
