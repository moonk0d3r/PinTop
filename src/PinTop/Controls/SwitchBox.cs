using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PinTop.Controls;

/// <summary>A check box drawn as an animated switch.</summary>
public sealed class SwitchBox : CheckBox
{
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Update(animate: false);
    }

    protected override void OnChecked(RoutedEventArgs e) { base.OnChecked(e); Update(IsLoaded); }
    protected override void OnUnchecked(RoutedEventArgs e) { base.OnUnchecked(e); Update(IsLoaded); }

    private void Update(bool animate)
    {
        if (GetTemplateChild("PART_On") is not UIElement on || GetTemplateChild("PART_KnobOn") is not UIElement knobOn
            || GetTemplateChild("PART_Knob") is not UIElement knob) return;
        double value = IsChecked == true ? 1 : 0;
        int ms = animate ? 180 : 1;
        if (knob.RenderTransform is not TranslateTransform { IsFrozen: false } move) knob.RenderTransform = move = new TranslateTransform();
        Motion.To(on, OpacityProperty, value, ms);
        Motion.To(knobOn, OpacityProperty, value, ms);
        Motion.To(move, TranslateTransform.XProperty, value * 18, ms);
    }
}
