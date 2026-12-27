using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace PinTop.Core;

/// <summary>What is written to disk about a pin. Titles can be private, so only a fragment of their hash is kept.</summary>
public sealed record SavedPin(string Exe, string ClassName, string TitleTag)
{
    /// <summary>Written by version 1.0.0. Read once, to be replaced by <see cref="TitleTag"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Title { get; init; }

    public static SavedPin From(WindowInfo info) => new(Path.GetFileName(info.ExePath), NormalizeClass(info.ClassName), Tag(info.Title));

    /// <summary>
    /// 16 bits: enough to tell an app's few windows apart, far too little to work out or confirm a title,
    /// because one in 65,536 of all possible titles has the same tag.
    /// </summary>
    public static string Tag(string title) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(title)), 0, 2);

    public bool IsSameApp(WindowInfo info) =>
        Exe.Length > 0
        && Exe.Equals(Path.GetFileName(info.ExePath), StringComparison.OrdinalIgnoreCase)
        && ClassName == NormalizeClass(info.ClassName);

    /// <summary>WPF, WinForms and MFC put per-run identifiers in class names; strip them.</summary>
    public static string NormalizeClass(string name)
    {
        if (name.StartsWith("HwndWrapper[", StringComparison.Ordinal)) return name.Split(';')[0];
        if (name.StartsWith("WindowsForms", StringComparison.Ordinal))
        {
            int i = name.IndexOf(".app.", StringComparison.Ordinal);
            return i > 0 ? name[..i] : name;
        }
        return name.StartsWith("Afx:", StringComparison.Ordinal) ? "Afx" : name;
    }
}

/// <summary>
/// Remembers windows that should be pinned again: from the previous session (any title, the exact title
/// preferred), or because an app just recreated its window (same process and title, for a few seconds).
/// </summary>
public sealed class PinRestorer
{
    public static readonly TimeSpan RecreateWindow = TimeSpan.FromSeconds(5);

    private sealed record Entry(SavedPin Pin, uint ProcessId, long ExpiresAt);

    private readonly List<Entry> _entries = [];
    private readonly Func<long> _clock;

    public PinRestorer(Func<long>? clock = null) => _clock = clock ?? (() => Environment.TickCount64);

    public bool HasPending { get { Expire(); return _entries.Count > 0; } }

    public IEnumerable<SavedPin> PendingFromLastSession => _entries.Where(e => e.ProcessId == 0).Select(e => e.Pin);

    public void AddFromLastSession(IEnumerable<SavedPin> pins) =>
        _entries.AddRange(pins.Select(p => new Entry(p, 0, long.MaxValue)));

    public void AddRecreated(WindowInfo closed) =>
        _entries.Add(new Entry(SavedPin.From(closed), closed.ProcessId, _clock() + (long)RecreateWindow.TotalMilliseconds));

    public void Clear() => _entries.Clear();

    /// <summary>Returns windows to pin now. Matched entries are consumed.</summary>
    public List<WindowInfo> TakeMatches(IEnumerable<WindowInfo> windows, Func<nint, bool> isPinned)
    {
        Expire();
        var matches = new List<WindowInfo>();
        if (_entries.Count == 0) return matches;
        var free = windows.Where(w => !w.IsProtected && !isPinned(w.Handle)).ToList();

        Match((e, w) => e.Pin.TitleTag == SavedPin.Tag(w.Title) && (e.ProcessId == 0 || e.ProcessId == w.ProcessId));
        Match((e, _) => e.ProcessId == 0);
        return matches;

        void Match(Func<Entry, WindowInfo, bool> rule)
        {
            foreach (var entry in _entries.ToArray())
            {
                var window = free.Find(w => entry.Pin.IsSameApp(w) && rule(entry, w));
                if (window is null) continue;
                free.Remove(window);
                _entries.Remove(entry);
                matches.Add(window);
            }
        }
    }

    private void Expire() => _entries.RemoveAll(e => e.ExpiresAt <= _clock());
}
