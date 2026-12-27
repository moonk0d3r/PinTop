using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PinTop.Controls;

/// <summary>Three layered windows that illustrate stacking order.</summary>
public partial class StackGraphic : UserControl
{
    public StackGraphic() => InitializeComponent();

    public void Lift()
    {
        if (Motion.IsReduced || !IsVisible) return;
        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(450) };
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(-12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), Motion.Out));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(450)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        ((TranslateTransform)Front.RenderTransform).BeginAnimation(TranslateTransform.YProperty, animation);
    }

    /// <summary>Softens the picture while pinning is paused or nothing is pinned.</summary>
    public void SetProminence(double opacity) => Motion.To(Root, OpacityProperty, opacity, 220);
}
