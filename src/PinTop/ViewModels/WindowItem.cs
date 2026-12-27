using System.Windows.Media;
using PinTop.Core;

namespace PinTop.ViewModels;

/// <summary>One row in the list. Lives as long as the window it describes, so rows never flicker.</summary>
public sealed class WindowItem(WindowInfo info, Action<WindowItem> toggle) : ObservableObject
{
    private WindowInfo _info = info;
    private ImageSource? _icon;
    private bool _isPinned;

    public WindowInfo Info => _info;
    public string AppName => _info.AppName;
    public string Title => _info.Title;
    public string Caption => _info.IsProtected ? $"Runs as administrator · {Title}" : Title;
    public bool IsProtected => _info.IsProtected;

    public string ToolTip => _info.IsProtected
        ? $"{Title}\nThis app runs as administrator, so Windows does not let PinTop change it."
        : Title;

    public string AccessibleName => _info.IsProtected
        ? $"{AppName}, {Title}, unavailable, runs as administrator"
        : $"{AppName}, {Title}, {(IsPinned ? "pinned" : "not pinned")}";

    public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }

    /// <summary>When the pin state last changed, so a re-created row can still animate it.</summary>
    public long ToggledAt { get; private set; } = long.MinValue / 2;

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value) return;
            _isPinned = value;
            ToggledAt = Environment.TickCount64;
            Raise();
            Raise(nameof(AccessibleName));
        }
    }

    /// <summary>First appearance: set the state without animating it.</summary>
    public void InitializePinned(bool pinned) => _isPinned = pinned;

    public void Update(WindowInfo info)
    {
        if (info == _info) return;
        _info = info;
        Raise(null); // everything derived from the info
    }

    public void RequestToggle() => toggle(this);
}

public sealed class GroupHeader : ObservableObject
{
    private string _label = "";
    private bool _showUnpinAll;

    public string Label { get => _label; set => Set(ref _label, value); }
    public bool ShowUnpinAll { get => _showUnpinAll; set => Set(ref _showUnpinAll, value); }
    public required RelayCommand UnpinAll { get; init; }
}
