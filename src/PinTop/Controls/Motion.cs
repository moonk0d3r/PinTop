using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PinTop.Core;

namespace PinTop.Controls;

/// <summary>
/// One place for all animation, so reduced motion applies everywhere. Every animation starts from the
/// current value, which makes rapid toggling retarget smoothly instead of queueing.
/// </summary>
public static class Motion
{
    public static MotionPreference Preference { get; set; }

    public static bool IsReduced => Preference switch
    {
        MotionPreference.Reduced => true,
        MotionPreference.Full => false,
        _ => !SystemParameters.ClientAreaAnimation
    };

    public static readonly IEasingFunction Out = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    public static readonly IEasingFunction In = Freeze(new CubicEase { EasingMode = EasingMode.EaseIn });

    private static IEasingFunction Freeze(EasingFunctionBase ease) { ease.Freeze(); return ease; }

    public static void To(IAnimatable target, DependencyProperty property, double to, int ms, IEasingFunction? ease = null, double? from = null, Action? done = null)
    {
        // Reduced motion still allows short fades; movement becomes immediate.
        if (IsReduced) ms = property == UIElement.OpacityProperty ? Math.Min(ms, 80) : 1;
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { From = from, EasingFunction = ease ?? Out };
        if (done is not null) animation.Completed += (_, _) => done();
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    // ---- Hover fade and press scale for templated buttons

    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.RegisterAttached(
        "Interactive", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnInteractiveChanged));

    public static void SetInteractive(DependencyObject o, bool value) => o.SetValue(InteractiveProperty, value);
    public static bool GetInteractive(DependencyObject o) => (bool)o.GetValue(InteractiveProperty);

    private static void OnInteractiveChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not ButtonBase button || e.NewValue is not true) return;
        button.MouseEnter += (s, _) => Hover((ButtonBase)s, true);
        button.MouseLeave += (s, _) => { Hover((ButtonBase)s, false); Press((ButtonBase)s, false); };
        button.PreviewMouseLeftButtonDown += (s, _) => Press((ButtonBase)s, true);
        button.PreviewMouseLeftButtonUp += (s, _) => Press((ButtonBase)s, false);
    }

    private static void Hover(ButtonBase button, bool on)
    {
        if (button.Template?.FindName("HoverLayer", button) is UIElement layer) To(layer, UIElement.OpacityProperty, on ? 1 : 0, 150);
    }

    private static void Press(ButtonBase button, bool down)
    {
        // "PressTarget" narrows the effect to part of a large control such as a list row.
        var target = button.Template?.FindName("PressTarget", button) as FrameworkElement
            ?? (VisualTreeHelper.GetChildrenCount(button) > 0 ? VisualTreeHelper.GetChild(button, 0) as FrameworkElement : null);
        if (target is null) return;
        if (target.RenderTransform is not ScaleTransform { IsFrozen: false } scale) target.RenderTransform = scale = new ScaleTransform(1, 1);
        double to = down ? 0.96 : 1;
        To(scale, ScaleTransform.ScaleXProperty, to, down ? 40 : 60);
        To(scale, ScaleTransform.ScaleYProperty, to, down ? 40 : 60);
    }
}
