using PinTop.Core.Interop;

namespace PinTop.Core;

/// <summary>Colors the native window border of pinned windows. Windows 11 draws it, so there is no overlay.</summary>
public sealed class PinIndicator
{
    private const int BorderColorAttribute = 34;
    private const int DefaultColor = unchecked((int)0xFFFFFFFF);
    private readonly HashSet<nint> _marked = [];

    public static bool IsSupported { get; } = Environment.OSVersion.Version.Build >= 22000;

    /// <param name="windows">Windows that should be marked; every other marked window is reset.</param>
    /// <param name="rgb">Color as 0xRRGGBB.</param>
    public void Update(IEnumerable<nint> windows, int rgb)
    {
        if (!IsSupported) return;
        var wanted = windows.ToHashSet();
        foreach (nint hwnd in _marked.Where(h => !wanted.Contains(h)).ToArray())
        {
            Set(hwnd, DefaultColor);
            _marked.Remove(hwnd);
        }
        int colorRef = ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
        foreach (nint hwnd in wanted)
        {
            Set(hwnd, colorRef);
            _marked.Add(hwnd);
        }
    }

    private static void Set(nint hwnd, int color)
    {
        if (NativeMethods.IsWindow(hwnd)) NativeMethods.DwmSetWindowAttribute(hwnd, BorderColorAttribute, ref color, sizeof(int));
    }
}
