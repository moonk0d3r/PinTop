using System.Collections.ObjectModel;
using System.Windows.Threading;
using PinTop.Core;
using PinTop.Services;

namespace PinTop.ViewModels;

internal sealed class MainViewModel : ObservableObject
{
    private readonly AppController _app;
    private readonly Dictionary<nint, WindowItem> _items = [];
    private readonly GroupHeader _pinnedHeader, _openHeader;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.2) };
    private string _search = "", _toast = "";
    private bool _pinnedOnly, _isSettingsOpen, _isToastVisible, _isToastError;

    public MainViewModel(AppController app)
    {
        _app = app;
        TogglePause = new RelayCommand(app.TogglePause);
        UnpinAll = new RelayCommand(app.UnpinAll);
        OpenSettings = new RelayCommand(() => IsSettingsOpen = true);
        CloseSettings = new RelayCommand(() => IsSettingsOpen = false);
        ClearSearch = new RelayCommand(() => Search = "");
        _pinnedHeader = new GroupHeader { UnpinAll = UnpinAll };
        _openHeader = new GroupHeader { UnpinAll = UnpinAll };
        Settings = new SettingsViewModel(app);
        Settings.ShortcutsChanged += () => Raise(nameof(ToggleKeys));
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); IsToastVisible = false; };
    }

    public ObservableCollection<object> Rows { get; } = [];
    public SettingsViewModel Settings { get; }
    public RelayCommand TogglePause { get; }
    public RelayCommand UnpinAll { get; }
    public RelayCommand OpenSettings { get; }
    public RelayCommand CloseSettings { get; }
    public RelayCommand ClearSearch { get; }

    /// <summary>Set by the view: runs a list change while animating rows to their new places.</summary>
    public Action<Action>? AnimateRows { get; set; }
    /// <summary>A window was just pinned while the interface is showing.</summary>
    public event Action? Pinned;

    public bool IsPaused => _app.Pins.IsPaused;
    public bool HasPins => _app.Pins.Count > 0;
    public string StatusText => IsPaused ? "Paused" : "Active";
    public string PauseText => IsPaused ? "Resume pinning" : "Pause pinning";
    public string PauseGlyph => IsPaused ? "\uE768" : "\uE769";

    public string Headline => _app.Pins.Count switch
    {
        0 => "No windows pinned",
        1 => "1 window pinned",
        var n => $"{n} windows pinned"
    };

    public string Subline => IsPaused ? "Pinning is paused. Your selections are saved."
        : HasPins ? "Always visible, even as you switch apps."
        : "Choose an open window to keep it on top.";

    public string[] ToggleKeys => _app.Hotkeys.Get(HotkeyAction.TogglePin)?.ToString().Split('+') ?? [];

    public string EmptyText { get; private set; } = "";
    public bool IsEmpty => Rows.Count == 0;

    public string Search { get => _search; set { if (Set(ref _search, value)) Rebuild(animate: false); } }

    public bool PinnedOnly
    {
        get => _pinnedOnly;
        set { if (Set(ref _pinnedOnly, value)) { Raise(nameof(ShowAll)); Rebuild(animate: true); } }
    }
    public bool ShowAll { get => !PinnedOnly; set => PinnedOnly = !value; }

    public bool IsSettingsOpen { get => _isSettingsOpen; set => Set(ref _isSettingsOpen, value); }

    public string Toast { get => _toast; private set => Set(ref _toast, value); }
    public bool IsToastError { get => _isToastError; private set => Set(ref _isToastError, value); }
    public bool IsToastVisible { get => _isToastVisible; private set => Set(ref _isToastVisible, value); }

    public void ShowToast(string message, bool isError)
    {
        Toast = message;
        IsToastError = isError;
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(isError ? 4 : 2.2);
        _toastTimer.Start();
    }

    /// <summary>Brings the rows in line with what Windows reports.</summary>
    public void Update(List<WindowInfo> windows)
    {
        // Pinned windows stay listed even while hidden, minimized to a tray or on another desktop.
        var listed = windows.Select(w => w.Handle).ToHashSet();
        foreach (var pin in _app.Pins.Pins)
            if (!listed.Contains(pin.Handle))
                windows.Add(WindowCatalog.Describe(pin.Handle) is { Title.Length: > 0 } info ? info : pin.Info);

        var alive = windows.Select(w => w.Handle).ToHashSet();
        foreach (nint gone in _items.Keys.Where(h => !alive.Contains(h)).ToArray()) _items.Remove(gone);

        bool pinnedNow = false;
        foreach (var info in windows)
        {
            bool pinned = _app.Pins.IsPinned(info.Handle);
            if (_items.TryGetValue(info.Handle, out var item) && item.Info.ProcessId == info.ProcessId)
            {
                item.Update(info);
                pinnedNow |= pinned && !item.IsPinned;
                item.IsPinned = pinned;
            }
            else
            {
                item = new WindowItem(info, i => _app.Toggle(i.Info.Handle));
                item.InitializePinned(pinned);
                _items[info.Handle] = item;
                LoadIcon(item);
            }
        }
        foreach (string name in (ReadOnlySpan<string>)[nameof(IsPaused), nameof(HasPins), nameof(StatusText), nameof(PauseText), nameof(PauseGlyph), nameof(Headline), nameof(Subline)])
            Raise(name);
        Rebuild(animate: true);
        if (pinnedNow && !IsPaused) Pinned?.Invoke();
    }

    private static async void LoadIcon(WindowItem item) => item.Icon = await IconLoader.LoadAsync(item.Info);

    private void Rebuild(bool animate)
    {
        string query = Search.Trim();
        var matches = _items.Values
            .Where(i => query.Length == 0 || i.AppName.Contains(query, StringComparison.CurrentCultureIgnoreCase) || i.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(i => i.AppName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => i.Info.Handle) // not by title: titles change constantly and rows would jump
            .ToList();
        var pinned = matches.Where(i => i.IsPinned).ToList();
        var open = PinnedOnly ? [] : matches.Where(i => !i.IsPinned).ToList();

        var rows = new List<object>(matches.Count + 2);
        if (pinned.Count > 0)
        {
            _pinnedHeader.Label = $"PINNED · {pinned.Count}";
            _pinnedHeader.ShowUnpinAll = true;
            rows.Add(_pinnedHeader);
            rows.AddRange(pinned);
        }
        if (open.Count > 0)
        {
            _openHeader.Label = $"OPEN WINDOWS · {open.Count}";
            rows.Add(_openHeader);
            rows.AddRange(open);
        }

        if (!rows.SequenceEqual(Rows, ReferenceEqualityComparer.Instance))
        {
            if (animate && AnimateRows is not null) AnimateRows(() => Sync(rows));
            else Sync(rows);
        }
        EmptyText = query.Length > 0 ? "No matching windows." : PinnedOnly ? "No pinned windows yet." : "No open windows.";
        Raise(nameof(EmptyText));
        Raise(nameof(IsEmpty));
    }

    /// <summary>Applies the smallest set of changes, so untouched rows keep their containers.</summary>
    private void Sync(List<object> target)
    {
        var keep = new HashSet<object>(target, ReferenceEqualityComparer.Instance);
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!keep.Contains(Rows[i])) Rows.RemoveAt(i);
        for (int i = 0; i < target.Count; i++)
        {
            if (i < Rows.Count && ReferenceEquals(Rows[i], target[i])) continue;
            int at = Rows.IndexOf(target[i]);
            if (at >= 0) Rows.Move(at, i);
            else Rows.Insert(i, target[i]);
        }
    }
}
