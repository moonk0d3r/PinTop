using System.Runtime.InteropServices;
using System.Text;

namespace PinTop.Tests;

/// <summary>Keeps tests away from a PinTop the user has running.</summary>
internal static class Isolation
{
    private const string RealScope = @"Local\PinTop.8E1B6C0D.";
    private static readonly string[] Scopes = [RealScope, @"Local\PinTopTest.", @"Local\PinTopBaseline."];

    /// <summary>The single-instance name compiled into an (uncompressed) PinTop.exe.</summary>
    public static string ScopeOf(string exe)
    {
        ReadOnlySpan<byte> bytes = File.ReadAllBytes(exe);
        foreach (string scope in Scopes) if (bytes.IndexOf(Encoding.Unicode.GetBytes(scope)) >= 0) return scope;
        throw new InvalidOperationException("Unknown build of PinTop");
    }

    public static void Require(string exe)
    {
        if (ScopeOf(exe) == RealScope) throw new InvalidOperationException("Test a build made with -p:TestInstance=true; this one would talk to the user's own PinTop.");
        SetErrorMode(0x8003); // no crash or missing-file dialogs, inherited by child processes
    }

    [DllImport("kernel32.dll")] private static extern uint SetErrorMode(uint mode);
}
