using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PinTop.Core;
using PinTop.Core.Interop;

namespace PinTop.Services;

/// <summary>Finds the icon a window shows in the taskbar. Runs off the UI thread and never waits on a hung app.</summary>
internal static partial class IconLoader
{
    private const uint WM_GETICON = 0x7F;

    // PackageFamilyName!AppId. The id is set by the window's own program, so nothing else may reach the shell's path parser.
    [GeneratedRegex(@"^[\w.-]{1,128}![\w.-]{1,128}\z", RegexOptions.CultureInvariant)] private static partial Regex StoreAppId();

    public static Task<ImageSource?> LoadAsync(WindowInfo window) => Task.Run(() =>
    {
        try
        {
            return (window.ClassName == WindowCatalog.UwpFrameClass ? FromStoreApp(window.Handle) : null)
                ?? FromWindow(window.Handle) ?? FromFile(window.ExePath);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidCastException or ExternalException) { return null; }
    });

    private static ImageSource? FromWindow(nint hwnd)
    {
        foreach (int kind in (ReadOnlySpan<int>)[1, 2, 0]) // big, small2, small
            if (NativeMethods.SendMessageTimeout(hwnd, WM_GETICON, kind, 0, NativeMethods.SMTO_ABORTIFHUNG, 100, out nint icon) != 0 && icon != 0)
                return FromHandle(icon);
        foreach (int index in (ReadOnlySpan<int>)[-14, -34]) // GCLP_HICON, GCLP_HICONSM
            if (NativeMethods.GetClassLongPtr(hwnd, index) is var icon and not 0)
                return FromHandle(icon);
        return null;
    }

    private static ImageSource? FromFile(string path)
    {
        if (path.Length == 0) return null;
        var info = new SHFILEINFO();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100) == 0 || info.hIcon == 0) return null;
        try { return FromHandle(info.hIcon); }
        finally { NativeMethods.DestroyIcon(info.hIcon); }
    }

    private static ImageSource FromHandle(nint icon)
    {
        var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        image.Freeze();
        return image;
    }

    /// <summary>Store apps have no window icon; the shell knows it by application id.</summary>
    private static ImageSource? FromStoreApp(nint hwnd)
    {
        var storeId = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref storeId, out var store) != 0) return null;
        var key = new PROPERTYKEY { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
        string? appId;
        try
        {
            if (store.GetValue(ref key, out var value) != 0) return null;
            try { appId = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
        if (appId is null || !StoreAppId().IsMatch(appId)) return null;

        var factoryId = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + appId, 0, ref factoryId, out var factory) != 0) return null;
        nint bitmap;
        try { if (factory.GetImage(new SIZE { Width = 48, Height = 48 }, 0x4 /* icon only */, out bitmap) != 0) return null; }
        finally { Marshal.ReleaseComObject(factory); }
        try
        {
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { NativeMethods.DeleteObject(bitmap); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public nint hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PROPERTYKEY { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PROPVARIANT { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Pointer; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int Width, Height; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint hwnd, ref Guid iid, out IPropertyStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string name, nint context, ref Guid iid, out IShellItemImageFactory factory);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);
}
