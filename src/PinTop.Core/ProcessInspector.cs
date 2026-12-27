using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PinTop.Core.Interop;

namespace PinTop.Core;

/// <summary>Reads process facts using the least access rights possible.</summary>
public static class ProcessInspector
{
    private const uint QueryLimited = 0x1000, TokenQuery = 0x8;
    private const int TokenIntegrityLevel = 25;
    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly int OwnIntegrity = ReadIntegrity(NativeMethods.GetCurrentProcess()) ?? 0x2000;

    /// <summary>Returns the executable path, and whether Windows (UIPI) will stop us from managing its windows.</summary>
    public static (string Path, bool IsProtected) Inspect(uint pid)
    {
        nint process = NativeMethods.OpenProcess(QueryLimited, false, pid);
        if (process == 0) return ("", true);
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            string path = NativeMethods.QueryFullProcessImageName(process, 0, sb, ref size) ? sb.ToString() : "";
            // A token we may not even query belongs to a more privileged process.
            int? integrity = ReadIntegrity(process);
            return (path, integrity is null || integrity > OwnIntegrity);
        }
        finally { NativeMethods.CloseHandle(process); }
    }

    public static string GetFriendlyName(string path)
    {
        if (path.Length == 0) return "";
        return Names.GetOrAdd(path, static p =>
        {
            try
            {
                string? description = FileVersionInfo.GetVersionInfo(p).FileDescription?.Trim();
                if (!string.IsNullOrEmpty(description)) return description;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return Path.GetFileNameWithoutExtension(p);
        });
    }

    private static int? ReadIntegrity(nint process)
    {
        if (!NativeMethods.OpenProcessToken(process, TokenQuery, out nint token)) return null;
        nint buffer = 0;
        try
        {
            NativeMethods.GetTokenInformation(token, TokenIntegrityLevel, 0, 0, out int needed);
            if (needed == 0) return null;
            buffer = Marshal.AllocHGlobal(needed);
            if (!NativeMethods.GetTokenInformation(token, TokenIntegrityLevel, buffer, needed, out _)) return null;
            nint sid = Marshal.ReadIntPtr(buffer);
            byte count = Marshal.ReadByte(NativeMethods.GetSidSubAuthorityCount(sid));
            return Marshal.ReadInt32(NativeMethods.GetSidSubAuthority(sid, (uint)(count - 1)));
        }
        finally
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            NativeMethods.CloseHandle(token);
        }
    }
}
