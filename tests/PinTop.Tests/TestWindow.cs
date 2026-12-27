using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using PinTop.Core.Interop;
using Forms = System.Windows.Forms;

namespace PinTop.Tests;

/// <summary>A real window in a separate process, driven over stdin. Tests never touch the user's own windows.</summary>
internal sealed class TestWindow : IDisposable
{
    private readonly Process _process;
    public nint Handle { get; private set; }

    public TestWindow(string title, int x, int y)
    {
        _process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--window", title, x.ToString(), y.ToString()])
        { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        Handle = nint.Parse(_process.StandardOutput.ReadLine()!);
        Pump.For(150);
    }

    public string Send(string command)
    {
        _process.StandardInput.WriteLine(command);
        string reply = _process.StandardOutput.ReadLine() ?? "";
        if (command == "recreate") Handle = nint.Parse(reply);
        Pump.For(250);
        return reply;
    }

    /// <summary>Returns whether the window really became the foreground window.</summary>
    public bool Focus()
    {
        keybd_event(0x87, 0, 0, 0); keybd_event(0x87, 0, 2, 0); // F24: counts as recent input, which Windows requires
        NativeMethods.SetForegroundWindow(Handle);
        Pump.For(250);
        return NativeMethods.GetForegroundWindow() == Handle;
    }

    public void Dispose()
    {
        if (!_process.HasExited) { _process.Kill(); _process.WaitForExit(); }
        _process.Dispose();
    }

    /// <summary>Opens and closes many windows in one short-lived process.</summary>
    public static void Churn(int count)
    {
        using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--churn", count.ToString()]) { UseShellExecute = false })!;
        if (!Pump.Until(() => p.HasExited, 60_000)) { p.Kill(); throw new TimeoutException("The window churn did not finish"); }
        Pump.For(500);
    }

    public static void RunChurn(int count)
    {
        for (int i = 0; i < count; i++)
        {
            using var form = new QuietForm { Text = "PinTop Churn " + i, Size = new System.Drawing.Size(300, 200) };
            form.Show();
            Forms.Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);

    public static void Run(string title, int x, int y)
    {
        Forms.Form Create() => new HostileForm
        {
            Text = title, StartPosition = Forms.FormStartPosition.Manual,
            Location = new System.Drawing.Point(x, y), Size = new System.Drawing.Size(420, 300)
        };
        var form = Create();
        var context = new Forms.ApplicationContext();
        form.Shown += (_, _) =>
        {
            Console.WriteLine(form.Handle);
            new Thread(() =>
            {
                while (Console.ReadLine() is { } line)
                {
                    if (line == "stall") { form.BeginInvoke(() => Thread.Sleep(4000)); Console.WriteLine("ok"); continue; }
                    if (line == "hang") { form.BeginInvoke(() => Thread.Sleep(9000)); Console.WriteLine("ok"); continue; }
                    string reply = "ok";
                    form.Invoke(() =>
                    {
                        switch (line)
                        {
                            case "max": form.WindowState = Forms.FormWindowState.Maximized; break;
                            case "min": form.WindowState = Forms.FormWindowState.Minimized; break;
                            case "restore": form.WindowState = Forms.FormWindowState.Normal; break;
                            case "move": form.SetBounds(form.Left + 40, form.Top + 30, 500, 340); break;
                            case "drop-topmost": NativeMethods.SetWindowPos(form.Handle, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, 0x13); break;
                            case "bad-icon": ((HostileForm)form).BadIcon = true; break;
                            case "huge-title": form.Text += new string('W', 30_000); break;
                            case "self-topmost": form.TopMost = true; break;
                        }
                    });
                    if (line == "recreate")
                        form.Invoke(() => { var old = form; form = Create(); old.Dispose(); form.Show(); reply = form.Handle.ToString(); });
                    Console.WriteLine(reply);
                }
            }) { IsBackground = true }.Start();
        };
        form.Show();
        Forms.Application.Run(context);
    }
}

/// <summary>Does not take focus when shown; focusing can hang on a desktop that has no keyboard.</summary>
internal sealed class QuietForm : Forms.Form { protected override bool ShowWithoutActivation => true; }

internal sealed class HostileForm : Forms.Form
{
    public bool BadIcon;
    protected override void WndProc(ref Forms.Message m)
    {
        if (BadIcon && m.Msg == 0x7F) { m.Result = 0x1234567; return; }
        base.WndProc(ref m);
    }
}

internal static class Pump
{
    public static void For(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    public static bool Until(Func<bool> condition, int timeoutMs = 4000)
    {
        for (int waited = 0; waited < timeoutMs; waited += 50)
        {
            if (condition()) return true;
            For(50);
        }
        return condition();
    }
}
