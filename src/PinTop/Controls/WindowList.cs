using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PinTop.Controls;

/// <summary>A virtualized list whose rows glide to their new positions when the order changes.</summary>
public sealed class WindowList : ItemsControl
{
    protected override DependencyObject GetContainerForItemOverride() => new ContentPresenter();

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>ItemsControl does not tell assistive technology when its rows change, so do it here.</summary>
    protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(e);
        if (_peerRefreshPending || UIElementAutomationPeer.FromElement(this) is not Peer peer) return;
        _peerRefreshPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _peerRefreshPending = false;
            peer.Refresh();
        });
    }

    private bool _peerRefreshPending;

    private sealed class Peer(WindowList owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
        protected override string GetClassNameCore() => nameof(WindowList);

        public void Refresh()
        {
            ResetChildrenCache();
            InvalidatePeer();
            RaiseAutomationEvent(AutomationEvents.StructureChanged);
        }
    }

    /// <summary>Runs a change to the items and animates realized rows from where they were on screen.</summary>
    public void AnimateChange(Action change)
    {
        object? focused = Keyboard.FocusedElement is FrameworkElement f && IsAncestorOf(f) ? f.DataContext : null;
        bool animate = IsVisible && !Motion.IsReduced;
        var before = new Dictionary<object, double>(ReferenceEqualityComparer.Instance);
        if (animate)
            foreach (var (item, row) in RealizedRows())
                before[item] = row.TranslatePoint(new Point(), this).Y; // includes a running animation

        change();
        UpdateLayout();

        if (animate)
        {
            foreach (var (item, row) in RealizedRows())
            {
                row.RenderTransform = null;
                double now = row.TranslatePoint(new Point(), this).Y;
                if (before.TryGetValue(item, out double was))
                {
                    if (Math.Abs(was - now) < 0.5) continue;
                    var move = new TranslateTransform(0, was - now);
                    row.RenderTransform = move;
                    Motion.To(move, TranslateTransform.YProperty, 0, 280, from: was - now);
                }
                else Motion.To(row, OpacityProperty, 1, 200, from: 0);
            }
        }
        if (focused is not null) RestoreFocus(focused);
    }

    private IEnumerable<(object Item, FrameworkElement Row)> RealizedRows()
    {
        for (int i = 0; i < Items.Count; i++)
            if (ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { IsLoaded: true } row) yield return (Items[i], row);
            else if (ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { IsVisible: true } fresh) yield return (Items[i], fresh);
    }

    private void RestoreFocus(object item)
    {
        if (Keyboard.FocusedElement is FrameworkElement f && IsAncestorOf(f) && f.DataContext == item) return;
        int index = Items.IndexOf(item);
        if (index < 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (ItemContainerGenerator.ContainerFromItem(item) is not ContentPresenter row) return;
            if (VisualTreeHelper.GetChildrenCount(row) > 0 && VisualTreeHelper.GetChild(row, 0) is UIElement child) child.Focus();
        });
    }
}
