using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PinTop.Controls;
using PinTop.Core.Interop;
using PinTop.Services;
using PinTop.ViewModels;

namespace PinTop.Views;

/// <summary>View-only concerns: transitions, chrome, focus and narrow layouts.</summary>
public partial class MainWindow : Window
{
    private const uint RaiseFlags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(MainWindow));
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    private readonly AppController _app;
    private readonly MainViewModel _vm;

    internal MainWindow(AppController app)
    {
        _app = app;
        _vm = app.ViewModel;
        InitializeComponent();
        app.Theme.Attach(this);
        DataContext = _vm;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 16);

        _vm.AnimateRows = List.AnimateChange;
        _vm.Pinned += Graphic.Lift;
        _vm.PropertyChanged += OnViewModelChanged;
        _app.Pins.Changed += () => { if (IsActive) StayReachable(); };
        SettingsPage.BackRequested += () => _vm.IsSettingsOpen = false;
        UpdateGraphic();
    }

    // ---- Showing and hiding

    public void Present()
    {
        bool opening = !IsVisible;
        if (opening)
        {
            Content_.BeginAnimation(OpacityProperty, null);
            Content_.Opacity = 0;
            Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!opening) return;
        Motion.To(Content_, OpacityProperty, 1, 240, from: 0);
        Motion.To(OpenScale, ScaleTransform.ScaleXProperty, 1, 240, from: 0.97);
        Motion.To(OpenScale, ScaleTransform.ScaleYProperty, 1, 240, from: 0.97);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_app.Settings.CloseToTray)
        {
            Dispatcher.BeginInvoke(_app.Quit);
            return;
        }
        e.Cancel = true; // ignored by WPF when the whole app is shutting down
        Hide();
        _vm.IsSettingsOpen = false;
        _app.OnWindowHidden();
    }

    // ---- Being reachable while other windows are pinned above everything

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        StayReachable();
    }

    /// <summary>While active, PinTop joins the topmost band so a pinned window cannot cover its own controls.</summary>
    private void StayReachable()
    {
        if (_app.Pins.Count > 0) NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, RaiseFlags);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (IsActive || !NativeMethods.IsTopmost(Handle)) return;
            // Step down to just behind the window the user moved to, rather than on top of it.
            nint next = NativeMethods.GetForegroundWindow();
            bool usable = next != 0 && next != Handle && !NativeMethods.IsTopmost(next);
            NativeMethods.SetWindowPos(Handle, usable ? next : NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, RaiseFlags);
        });
    }

    private nint Handle => new WindowInteropHelper(this).Handle;

    // ---- Reacting to the view model

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsSettingsOpen): SwitchPage(_vm.IsSettingsOpen); break;
            case nameof(MainViewModel.IsToastVisible): ShowToast(_vm.IsToastVisible); break;
            case nameof(MainViewModel.Toast): UIElementAutomationPeer.FromElement(ToastText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); break;
            case nameof(MainViewModel.IsPaused) or nameof(MainViewModel.HasPins): UpdateGraphic(); break;
        }
    }

    private void UpdateGraphic() => Graphic.SetProminence(_vm.IsPaused ? 0.35 : _vm.HasPins ? 1 : 0.6);

    private void ShowToast(bool show)
    {
        Motion.To(ToastBox, OpacityProperty, show ? 1 : 0, show ? 250 : 150, show ? Motion.Out : Motion.In);
        Motion.To(ToastBox.RenderTransform, TranslateTransform.YProperty, show ? 0 : 6, show ? 250 : 150, show ? Motion.Out : Motion.In, from: show && ToastBox.Opacity < 0.05 ? 10 : null);
    }

    private void SwitchPage(bool toSettings)
    {
        FrameworkElement show = toSettings ? SettingsPage : MainPage, hide = toSettings ? MainPage : SettingsPage;
        show.Visibility = Visibility.Visible;
        hide.IsHitTestVisible = false;
        show.IsHitTestVisible = true;
        GearButton.Visibility = toSettings ? Visibility.Collapsed : Visibility.Visible;
        Motion.To(hide, OpacityProperty, 0, 110, Motion.In, done: () =>
        {
            if (_vm.IsSettingsOpen == toSettings) hide.Visibility = Visibility.Collapsed; // not if switched back meanwhile
        });
        Motion.To(show, OpacityProperty, 1, 220, from: 0);
        Motion.To(show.RenderTransform, TranslateTransform.XProperty, 0, 220, from: toSettings ? 10 : -10);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (toSettings) SettingsPage.FocusFirst();
            else SearchBox.Focus();
        });
    }

    // ---- Keyboard

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        // By character, not key code: "/" sits elsewhere on many keyboard layouts.
        if (e.Text != "/" || _vm.IsSettingsOpen || SearchBox.IsKeyboardFocused) return;
        SearchBox.Focus();
        SearchBox.SelectAll();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape)
        {
            if (_vm.IsSettingsOpen) _vm.IsSettingsOpen = false;
            else if (_vm.Search.Length > 0) _vm.Search = "";
            else return;
            e.Handled = true;
        }
        else if (e.Key == Key.Down && SearchBox.IsKeyboardFocused)
        {
            List.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            e.Handled = true;
        }
    }

    // ---- Chrome and layout

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        bool maximized = WindowState == WindowState.Maximized;
        // A maximized window extends past the screen edge by its resize border.
        Root.Margin = maximized ? new Thickness(8) : default;
        MaximizeGlyph.Text = maximized ? "\uE923" : "\uE922";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        double width = sizeInfo.NewSize.Width;
        IsNarrow = width < 520;
        Graphic.Visibility = IsNarrow ? Visibility.Collapsed : Visibility.Visible;
        FooterCaption.Visibility = width < 430 ? Visibility.Collapsed : Visibility.Visible;
    }
}
