using PinTop.Core.Interop;
using static PinTop.Core.Interop.NativeMethods;

namespace PinTop.Core;

public sealed record WindowInfo(nint Handle, uint ProcessId, string ExePath, string AppName, string Title, string ClassName, bool IsProtected);

/// <summary>Decides which windows a user would think of as "open windows", and describes them.</summary>
public static class WindowCatalog
{
    public const string UwpFrameClass = "ApplicationFrameWindow";

    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "TaskListThumbnailWnd",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"
    };

    public static List<WindowInfo> GetOpenWindows()
    {
        var result = new List<WindowInfo>();
        foreach (nint hwnd in GetTopLevelWindows())
            if (IsEligible(hwnd) && Describe(hwnd) is { } info) result.Add(info);
        return result;
    }

    /// <summary>Only collects handles inside the native callback, because an exception must not cross it.</summary>
    internal static List<nint> GetTopLevelWindows()
    {
        var handles = new List<nint>();
        EnumWindows((hwnd, _) => { handles.Add(hwnd); return true; }, 0);
        return handles;
    }

    public static bool IsEligible(nint hwnd)
    {
        if (!IsWindow(hwnd) || !IsWindowVisible(hwnd) || hwnd == GetShellWindow()) return false;

        bool appWindow = HasExStyle(hwnd, WS_EX_APPWINDOW);
        if (!appWindow)
        {
            if (HasExStyle(hwnd, WS_EX_TOOLWINDOW) || HasExStyle(hwnd, WS_EX_NOACTIVATE)) return false;
            // Dialogs follow their owner. Some frameworks use an invisible owner, which does not count.
            nint owner = GetWindow(hwnd, GW_OWNER);
            if (owner != 0 && IsWindowVisible(owner)) return false;
        }

        if (GetProcessId(hwnd) == (uint)Environment.ProcessId) return false;
        if (IsCloaked(hwnd)) return false; // suspended Store apps, other virtual desktops
        if (string.IsNullOrWhiteSpace(GetText(hwnd))) return false;
        if (ShellClasses.Contains(GetClass(hwnd))) return false;
        return IsIconic(hwnd) || (GetWindowRect(hwnd, out var r) && r.Right > r.Left && r.Bottom > r.Top);
    }

    /// <summary>Maps the focused window (possibly a dialog) to the window that should be pinned.</summary>
    public static nint ResolveTarget(nint hwnd)
    {
        if (hwnd == 0) return 0;
        nint root = GetAncestor(hwnd, GA_ROOT);
        if (IsEligible(root)) return root;
        nint owner = GetAncestor(hwnd, GA_ROOTOWNER);
        return IsEligible(owner) ? owner : 0;
    }

    public static WindowInfo? Describe(nint hwnd)
    {
        uint pid = GetProcessId(hwnd);
        if (pid == 0) return null;
        string className = GetClass(hwnd);
        var (path, isProtected) = ProcessInspector.Inspect(pid);

        // Store apps live inside a frame owned by ApplicationFrameHost; show the real app instead.
        if (className == UwpFrameClass)
        {
            uint contentPid = 0;
            EnumChildWindows(hwnd, (child, _) =>
            {
                uint childPid = GetProcessId(child);
                if (childPid == pid || GetClass(child) != "Windows.UI.Core.CoreWindow") return true;
                contentPid = childPid;
                return false;
            }, 0);
            if (contentPid != 0 && ProcessInspector.Inspect(contentPid).Path is { Length: > 0 } appPath) path = appPath;
        }

        string title = GetText(hwnd);
        string name = className == UwpFrameClass ? title : ProcessInspector.GetFriendlyName(path);
        return new WindowInfo(hwnd, pid, path, name.Length > 0 ? name : title, title, className, isProtected);
    }
}
