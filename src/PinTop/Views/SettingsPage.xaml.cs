using System.Windows;
using System.Windows.Controls;

namespace PinTop.Views;

public partial class SettingsPage : UserControl
{
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(SettingsPage));
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    public SettingsPage() => InitializeComponent();

    public event Action? BackRequested;

    public void FocusFirst()
    {
        Scroller.ScrollToTop();
        BackButton.Focus();
    }

    private void OnBack(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
}
