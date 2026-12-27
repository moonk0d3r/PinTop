using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using PinTop.Controls;
using PinTop.Core;

namespace PinTop.Services;

/// <summary>
/// Swaps the color dictionary for the whole app (tray menu included). Brushes in application resources are
/// frozen by WPF, so the main window gets its own live copies, which can fade between themes.
/// </summary>
internal sealed class ThemeService : IDisposable
{
    private readonly ResourceDictionary _liveBrushes = [];
    private AppTheme _theme;

    public ThemeService()
    {
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
    }

    public bool IsDark { get; private set; } = true;
    public event Action? Changed;

    public void Apply(AppTheme theme)
    {
        _theme = theme;
        IsDark = theme switch { AppTheme.Midnight => true, AppTheme.Daylight => false, _ => SystemUsesDark() };
        var palette = SystemParameters.HighContrast
            ? HighContrastPalette()
            : new ResourceDictionary { Source = new Uri($"/PinTop;component/Themes/{(IsDark ? "Midnight" : "Daylight")}.xaml", UriKind.Relative) };
        Application.Current.Resources.MergedDictionaries[0] = palette;

        foreach (object key in palette.Keys)
        {
            var target = ((SolidColorBrush)palette[key]).Color;
            // WPF freezes shared brushes once styles use them, so each change fades in on a new brush.
            // A brush with an animation attached cannot be frozen.
            var from = (_liveBrushes[key] as SolidColorBrush)?.Color ?? target;
            var brush = new SolidColorBrush(from);
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, target, TimeSpan.FromMilliseconds(Motion.IsReduced ? 1 : 300)));
            _liveBrushes[key] = brush;
        }
        Changed?.Invoke();
    }

    /// <summary>Gives a window the fading brushes and matching native frame.</summary>
    public void Attach(Window window)
    {
        window.Resources.MergedDictionaries.Add(_liveBrushes);
        window.SourceInitialized += (_, _) => UpdateFrame(window);
        Changed += () => UpdateFrame(window);
    }

    private void UpdateFrame(Window window)
    {
        nint hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return;
        int dark = IsDark ? 1 : 0, round = 2;
        // Both are ignored by Windows versions that do not know them.
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
        // Resizing must never flash white.
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = ((SolidColorBrush)Application.Current.Resources["Brush.Window"]).Color;
    }

    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception e) when (e is IOException or System.Security.SecurityException or UnauthorizedAccessException) { return true; }
    }

    private static ResourceDictionary HighContrastPalette()
    {
        static SolidColorBrush B(Color c) => new(c);
        return new ResourceDictionary
        {
            ["Brush.Window"] = B(SystemColors.WindowColor), ["Brush.Panel"] = B(SystemColors.WindowColor),
            ["Brush.Elevated"] = B(SystemColors.WindowColor), ["Brush.Hover"] = B(SystemColors.WindowColor),
            ["Brush.Selected"] = B(SystemColors.WindowColor), ["Brush.Border"] = B(SystemColors.WindowTextColor),
            ["Brush.Text"] = B(SystemColors.WindowTextColor), ["Brush.TextMuted"] = B(SystemColors.WindowTextColor),
            ["Brush.Accent"] = B(SystemColors.HighlightColor), ["Brush.OnAccent"] = B(SystemColors.HighlightTextColor),
            ["Brush.Active"] = B(SystemColors.WindowTextColor), ["Brush.Danger"] = B(SystemColors.WindowTextColor)
        };
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _theme == AppTheme.System)
            Application.Current?.Dispatcher.BeginInvoke(() => { if (_theme == AppTheme.System && SystemUsesDark() != IsDark) Apply(_theme); });
    }

    private void OnSystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) Application.Current?.Dispatcher.BeginInvoke(() => Apply(_theme));
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
