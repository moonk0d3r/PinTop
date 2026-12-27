using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PinTop.ViewModels;

namespace PinTop.Controls;

/// <summary>
/// A whole list row as one toggle button. The pin on the right is part of it rather than a nested button,
/// so there is a single tab stop and a click can never be handled twice.
/// </summary>
public sealed class WindowRow : ToggleButton
{
    // Long enough to cover the row being re-created when it moves to the other group.
    private const int FreshToggleMs = 250;
    private const double PinnedAngle = -33;

    /// <summary>The checked state mirrors the real pin state, so a click only makes a request.</summary>
    protected override void OnToggle() => (DataContext as WindowItem)?.RequestToggle();

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        bool pinned = IsChecked == true;
        bool fresh = DataContext is WindowItem item && Environment.TickCount64 - item.ToggledAt < FreshToggleMs;
        if (fresh) Apply(!pinned, 1);
        Apply(pinned, fresh ? 200 : 1);
    }

    protected override void OnChecked(RoutedEventArgs e) { base.OnChecked(e); Apply(true, IsLoaded ? 200 : 1); }
    protected override void OnUnchecked(RoutedEventArgs e) { base.OnUnchecked(e); Apply(false, IsLoaded ? 240 : 1); }

    private void Apply(bool pinned, int ms)
    {
        if (GetTemplateChild("PART_Fill") is not UIElement fill || GetTemplateChild("PART_PinOn") is not UIElement pinOn
            || GetTemplateChild("PART_PinOff") is not UIElement pinOff || GetTemplateChild("PART_Tint") is not UIElement tint
            || GetTemplateChild("PART_Pin") is not UIElement pin) return;
        if (pin.RenderTransform is not RotateTransform { IsFrozen: false } rotate) pin.RenderTransform = rotate = new RotateTransform();
        double value = pinned ? 1 : 0;
        // A 1 ms animation from an explicit value sets the start point without waiting for a frame.
        double? from = ms == 1 ? value : null;
        Motion.To(fill, OpacityProperty, value, ms, from: from);
        Motion.To(tint, OpacityProperty, value, ms, from: from);
        Motion.To(pinOn, OpacityProperty, value, ms, from: from);
        Motion.To(pinOff, OpacityProperty, 1 - value, ms, from: ms == 1 ? 1 - value : null);
        Motion.To(rotate, RotateTransform.AngleProperty, pinned ? PinnedAngle : 0, ms, from: ms == 1 ? (pinned ? PinnedAngle : 0) : null);
    }
}
