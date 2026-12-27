using System.Diagnostics;
using PinTop.Core;
using PinTop.Core.Interop;
using PinTop.Tests;

if (args is ["--window", var title, var x, var y])
{
    var ui = new Thread(() => TestWindow.Run(title, int.Parse(x), int.Parse(y)));
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ui.Join();
    return 0;
}

if (args is ["--churn", var amount])
{
    var churn = new Thread(() => TestWindow.RunChurn(int.Parse(amount)));
    churn.SetApartmentState(ApartmentState.STA);
    churn.Start();
    churn.Join();
    return 0;
}

int failures = 0;
var main = new Thread(() =>
{
    if (args is ["--visuals", var folder]) { try { var c = new Check(); Visuals.Render(folder, c); failures = c.Failed; } catch (Exception e) { Console.WriteLine(e); failures = 1; } return; }
    if (args is ["--screenshots", var images]) { try { Screenshots.Render(images); } catch (Exception e) { Console.WriteLine(e); failures = 1; } return; }
    var check = new Check();
    if (args is ["--security", var target, .. var section])
    {
        try { SecurityTests.Run(check, target, section.FirstOrDefault()); }
        catch (Exception e) { check.That("security tests ran to the end", false, e.ToString()); }
        Console.WriteLine($"\n{check.Passed} passed, {check.Failed} failed, {check.Skipped} skipped");
        failures = check.Failed;
        return;
    }
    CoreTests.Run(check);
    WindowTests.Run(check);
    if (args is [var appPath])
    {
        try { AppTests.Run(check, appPath); }
        catch (Exception e) { check.That("application tests ran to the end", false, e.ToString()); }
    }
    else Console.WriteLine("\n(App tests skipped: pass the path of PinTop.exe to run them.)");
    Console.WriteLine($"\n{check.Passed} passed, {check.Failed} failed, {check.Skipped} skipped");
    failures = check.Failed;
});
main.SetApartmentState(ApartmentState.STA);
main.Start();
main.Join();
return failures;

internal sealed class Check
{
    public int Passed, Failed, Skipped;
    public void That(string name, bool ok, string detail = "")
    {
        if (ok) Passed++; else Failed++;
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {name}{(ok || detail.Length == 0 ? "" : " -- " + detail)}");
    }
    /// <summary>A failed precondition makes the check meaningless, so it is skipped rather than passed.</summary>
    public void When(bool precondition, string name, Func<bool> test)
    {
        if (precondition) { That(name, test()); return; }
        Skipped++;
        Console.WriteLine($"  SKIP  {name} -- precondition not met");
    }
}

internal static class Z
{
    /// <summary>True when a is in front of b in the real z-order.</summary>
    public static bool Above(nint a, nint b)
    {
        for (nint w = NativeMethods.GetTopWindow(0); w != 0; w = NativeMethods.GetWindow(w, NativeMethods.GW_HWNDNEXT))
        {
            if (w == a) return true;
            if (w == b) return false;
        }
        return false;
    }
}
