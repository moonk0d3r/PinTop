using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using PinTop.Core;
using PinTop.Core.Interop;
using PinTop.Tests;

/// <summary>Loaded by .NET through DOTNET_STARTUP_HOOKS if the target application allows it.</summary>
internal static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("PINTOP_HOOK_PROOF") is { } path) File.WriteAllText(path, "code ran");
    }
}

namespace PinTop.Tests
{
    /// <summary>Black-box attacks and load against a built PinTop.exe. Needs an isolated build (see build.ps1).</summary>
    internal static class SecurityTests
    {
        private static readonly string System32 = Environment.SystemDirectory;

        public static void Run(Check check, string source, string? only = null)
        {
            Console.WriteLine("\nSecurity");
            Isolation.Require(source);
            string dir = Path.Combine(Path.GetTempPath(), "PinTopSec-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(source))!)) File.Copy(file, Path.Combine(dir, Path.GetFileName(file)));
            File.WriteAllText(Path.Combine(dir, SettingsStore.PortableMarker), "");
            string exe = Path.Combine(dir, "PinTop.exe");
            try
            {
                foreach (var section in (Action<Check, string, string>[])[Startup, Configuration, Network, StartupHooks, Names, HostileWindows, Load, Unmatched, Libraries])
                {
                    // Libraries takes many minutes and documents a limit of .NET rather than testing PinTop, so it has to be asked for.
                    if (section.Method.Name != (only ?? section.Method.Name) || (only is null && section == Libraries)) continue;
                    foreach (string old in (string[])["error.log", "settings.json", "settings.json.bad"]) File.Delete(Path.Combine(dir, old));
                    // One failure must not hide the results of the other sections.
                    try { section(check, dir, exe); }
                    catch (Exception e) { check.That($"section {section.Method.Name} ran to the end", false, e.ToString()); }
                }
            }
            finally
            {
                Pump.For(500);
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static void Defaults(string dir) => new SettingsStore(dir).Save(AppTests.TestSettings());

        // ---- Settings file as an attack vector

        private static void Configuration(Check check, string dir, string exe)
        {
            // The color is only used once something is pinned, so have a window restored at startup.
            using var pinned = new TestWindow("PinTop Test Config", 80, 80);
            const string pin = "\"Pins\":[{\"Exe\":\"PinTop.Tests.exe\",\"ClassName\":\"WindowsForms10.Window.8\",\"Title\":\"PinTop Test Config\"}],\"RestorePins\":true";
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var settings = AppTests.TestSettings();
            settings.ShowIndicator = true;
            settings.IndicatorColor = $"ContextColor http://127.0.0.1:{port}/profile.icc 1.0,0.1,0.2,0.3";
            new SettingsStore(dir).Save(settings);
            string file = Path.Combine(dir, "settings.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
            json["RestorePins"] = true;
            json["Pins"] = System.Text.Json.Nodes.JsonNode.Parse("{" + pin + "}")!["Pins"]!.DeepClone();
            File.WriteAllText(file, json.ToJsonString());
            using (var app = new Session(exe))
            {
                app.Opened();
                check.That("control: the window in the settings file is pinned", Pump.Until(() => NativeMethods.IsTopmost(pinned.Handle)));
                Pump.For(1500);
                check.That("a color in the settings file cannot trigger a network request", !listener.Pending());
            }
            listener.Stop();

            string good = File.ReadAllText(file);
            var hostile = new Dictionary<string, string>
            {
                ["empty file"] = "", ["wrong root type"] = "[]", ["null document"] = "null",
                ["null strings"] = "{\"IndicatorColor\":null,\"TogglePinHotkey\":null,\"OpenHotkey\":null,\"UnpinAllHotkey\":null,\"ShowIndicator\":true," + pin + "}",
                ["unknown enum numbers"] = """{"Theme":99,"Motion":-5}""",
                ["wrong types"] = """{"Theme":{},"Pins":"x"}""",
                ["bad color"] = "{\"IndicatorColor\":\"sc#1,2\",\"ShowIndicator\":true," + pin + "}",
                ["deep nesting"] = string.Concat(Enumerable.Repeat("[", 5000)),
                ["binary data"] = new string('\0', 4096),
                ["20,000 pins"] = "{\"RestorePins\":true,\"Pins\":[" + string.Join(',', Enumerable.Repeat("""{"Exe":"a.exe","ClassName":"c","Title":"t"}""", 20000)) + "]}"
            };
            foreach (var (name, content) in hostile)
            {
                File.WriteAllText(file, content);
                string log = Path.Combine(dir, "error.log");
                File.Delete(log);
                using var app = new Session(exe);
                bool ok = app.Opened();
                // Where the file asks for a pin, make sure the test really got as far as using the settings.
                if (content.Contains("PinTop Test Config")) check.That($"control: pin restored with bad settings: {name}", Pump.Until(() => NativeMethods.IsTopmost(pinned.Handle)));
                if (ok) try { new Ui(app.Process).Press("Preferences"); } catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException) { ok = false; }
                Pump.For(400);
                ok &= !app.Process.HasExited;
                string detail = File.Exists(log) ? File.ReadLines(log).First() : "did not open";
                check.That($"starts normally with bad settings: {name}", ok && !File.Exists(log), detail);
            }
            File.WriteAllText(file, good);
        }

        private static void Startup(Check check, string dir, string exe)
        {
            Defaults(dir);
            var times = new List<long>();
            for (int i = 0; i < 7; i++)
            {
                var clock = Stopwatch.StartNew();
                using var app = new Session(exe);
                while (!app.Process.HasExited && clock.ElapsedMilliseconds < 12000) { app.Process.Refresh(); if (app.Process.MainWindowHandle != 0) break; Thread.Sleep(5); }
                times.Add(clock.ElapsedMilliseconds);
            }
            times.Sort();
            Console.WriteLine($"        start to visible window, 7 starts: median {times[3]} ms, {times[0]} to {times[^1]} ms");
        }

        private static void Network(Check check, string dir, string exe)
        {
            Defaults(dir);
            using var app = new Session(exe);
            app.Opened();
            var rows = Netstat(app.Process.Id);
            check.That("opens no network connections or ports", rows.Count == 0, string.Join("; ", rows));
        }

        // ---- DLL planting

        private static void Libraries(Check check, string dir, string exe)
        {
            Defaults(dir);
            List<string> systemModules;
            using (var app = new Session(exe))
            {
                app.Opened();
                systemModules = app.Modules().Where(m => m.StartsWith(System32, StringComparison.OrdinalIgnoreCase) && m.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Select(m => Path.GetFileName(m)!).ToList();
            }
            // Genuine copies are enough to show whose copy gets loaded.
            var names = systemModules.Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(n => !File.Exists(Path.Combine(dir, n)) && File.Exists(Path.Combine(System32, n))).ToList(); // graphics drivers live elsewhere
            var hijacked = Plant(names, out bool opened);
            // Copies can disturb each other, so on any oddity find out which ones matter on their own.
            if (!opened || hijacked.Count > 0)
            {
                var blocked = new List<string>();
                hijacked = [];
                foreach (string name in names)
                {
                    var one = Plant([name], out bool ok);
                    if (one.Count > 0) hijacked.Add(name); else if (!ok) blocked.Add(name);
                }
                Console.WriteLine($"        together: opened={opened}. One at a time, did not open without loading the copy: {(blocked.Count == 0 ? "none" : string.Join(", ", blocked))}");
            }
            Console.WriteLine($"        loaded from beside the exe instead of System32 ({names.Count} tried): {string.Join(", ", hijacked)}");

            List<string> Plant(List<string> files, out bool opened)
            {
                // A folder of its own each time, so that no run can influence the next.
                string folder = dir + "-dll";
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { folder = dir + "-dll" + Guid.NewGuid().ToString("N"); }
                Directory.CreateDirectory(folder);
                foreach (string file in Directory.GetFiles(dir)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
                foreach (string name in files)
                {
                    File.Copy(Path.Combine(System32, name), Path.Combine(folder, name));
                    File.SetAttributes(Path.Combine(folder, name), FileAttributes.Normal);
                }
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var app = new Session(Path.Combine(folder, "PinTop.exe")))
                {
                    opened = Pump.Until(() => { foreach (string m in app.Modules()) seen.Add(m); app.Process.Refresh(); return app.Process.HasExited || app.Process.MainWindowHandle != 0; }, 10000) && !app.Process.HasExited;
                    foreach (string m in app.Modules()) seen.Add(m);
                    if (!opened) { if (!app.Process.HasExited) app.Process.Kill(); app.Process.WaitForExit(); }
                }
                try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"        (left behind: {e.Message})"); }
                return seen.Where(m => Path.GetDirectoryName(m)!.Equals(folder, StringComparison.OrdinalIgnoreCase)).Select(m => Path.GetFileName(m)!)
                    .Where(m => files.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
            }
        }

        private static void StartupHooks(Check check, string dir, string exe)
        {
            string proof = Path.Combine(dir, "proof.txt");
            using (var app = new Session(exe, i =>
            {
                i.Environment["DOTNET_STARTUP_HOOKS"] = typeof(StartupHook).Assembly.Location;
                i.Environment["PINTOP_HOOK_PROOF"] = proof;
            })) app.Opened();
            check.That("environment variables cannot inject managed code", !File.Exists(proof));
        }

        // ---- Single-instance names taken by something else

        private static void Names(Check check, string dir, string exe)
        {
            Defaults(dir);
            string name = Isolation.ScopeOf(exe) + "Instance";
            using (new EventWaitHandle(false, EventResetMode.ManualReset, name)) Expect("of another kind");
            var rules = new System.Security.AccessControl.MutexSecurity();
            rules.AddAccessRule(new(System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.MutexRights.FullControl, System.Security.AccessControl.AccessControlType.Deny));
            using (MutexAcl.Create(false, name, out _, rules)) Expect("it may not open, as after an elevated start");

            void Expect(string kind)
            {
                using var app = new Session(exe);
                bool exited = app.Process.WaitForExit(10000);
                check.That($"exits cleanly when its instance name belongs to an object {kind}", exited && app.Process.ExitCode == 0, exited ? $"exit code 0x{app.Process.ExitCode:X8}" : "still running");
                if (!exited) app.Process.Kill();
            }
        }

        // ---- Windows that misbehave

        private static void HostileWindows(Check check, string dir, string exe)
        {
            Defaults(dir);
            using var window = new TestWindow("PinTop Test Hostile", 80, 80);
            window.Send("bad-icon");
            window.Send("huge-title");
            string log = Path.Combine(dir, "error.log");
            using var app = new Session(exe);
            app.Opened();
            var ui = new Ui(app.Process);
            ui.SetSearch("PinTop Test");
            check.That("a window with a 30,000 character title and an invalid icon is listed", Pump.Until(() => ui.Rows().Count == 1));
            string listed = ui.Rows().FirstOrDefault()?.Current.Name ?? "";
            check.That("its title is cut to a sane length", listed.Length < 4000, $"{listed.Length:N0} characters");
            ui.Row("Hostile")?.Toggle();
            check.That("and can be pinned", Pump.Until(() => NativeMethods.IsTopmost(window.Handle)));
            using (var frozen = new TestWindow("Frozen", 160, 160))
            {
                frozen.Send("stall"); // 4 s: too short for Windows to call it hung
                var time = Stopwatch.StartNew();
                var result = new PinManager().Pin(frozen.Handle);
                check.That("a frozen window cannot hold PinTop up for more than 1.5 s", result == PinResult.NotResponding && time.ElapsedMilliseconds < 1500, $"{result} after {time.ElapsedMilliseconds} ms");
            }
            check.That("hostile windows cause no errors", !File.Exists(log), File.Exists(log) ? File.ReadLines(log).First() : "");
        }

        // ---- A remembered window that never comes back

        private static void Unmatched(Check check, string dir, string exe)
        {
            Defaults(dir);
            string file = Path.Combine(dir, "settings.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
            json["RestorePins"] = true;
            json["Pins"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"Exe":"not-installed.exe","ClassName":"X","Title":"PinTop private title"}]""");
            File.WriteAllText(file, json.ToJsonString());
            using var app = new Session(exe, i => i.ArgumentList.Add("--minimized"));
            Pump.For(4000);
            var cpu = app.Cpu();
            Pump.For(5000);
            double idle = (app.Cpu() - cpu).TotalMilliseconds;
            cpu = app.Cpu();
            TestWindow.Churn(300);
            Console.WriteLine($"        waiting for a remembered window: {idle:0} ms CPU over 5 s idle, {(app.Cpu() - cpu).TotalMilliseconds:0} ms for 300 windows opened and closed");
            check.That("the settings file holds no readable window titles", !File.ReadAllText(file).Contains("private title"));
        }

        // ---- Endurance and resources

        private static void Load(Check check, string dir, string exe)
        {
            Defaults(dir);
            Console.WriteLine("\nLoad and recovery");
            var clock = Stopwatch.StartNew();
            using var app = new Session(exe);
            app.Opened();
            Console.WriteLine($"        start to visible window: {clock.ElapsedMilliseconds} ms");
            using var a = new TestWindow("PinTop Test Load", 80, 80);
            var ui = new Ui(app.Process);
            ui.SetSearch("PinTop Test");
            Pump.Until(() => ui.Rows().Count == 1);

            ui.Row("Load")!.Toggle();
            Pump.Until(() => NativeMethods.IsTopmost(a.Handle));
            Cycle(20);
            var before = app.Usage();
            Cycle(200);
            var after = app.Usage();
            Console.WriteLine($"        before: {before}\n        after 200 open/close cycles: {after}");
            check.That("200 open/close cycles leak no handles, GDI or USER objects", after.Handles - before.Handles < 60 && after.Gdi - before.Gdi < 20 && after.User - before.User < 20);
            check.That("and no significant memory", after.PrivateMb - before.PrivateMb < 25);

            NativeMethods.SetWindowPos(ui.Handle, 0, 0, 0, 0, 0, 0x17);
            Show();
            int toggles = 0;
            for (int i = 0; i < 150; i++)
            {
                if (ui.Row("Load") is not { } row) { Pump.For(20); continue; }
                try { row.Toggle(); toggles++; } catch (ElementNotAvailableException) { }
            }
            Pump.For(1500);
            check.That($"rapid toggling ends with screen and Windows in agreement ({toggles} toggles)",
                !app.Process.HasExited && Pump.Until(() => ui.Row("Load") is { } r && (r.Current.ToggleState == ToggleState.On) == NativeMethods.IsTopmost(a.Handle)));
            if (!NativeMethods.IsTopmost(a.Handle)) { ui.Row("Load")!.Toggle(); Pump.Until(() => NativeMethods.IsTopmost(a.Handle)); }

            Hide();
            Pump.For(1000);
            var cpu = app.Cpu();
            Pump.For(10000);
            Console.WriteLine($"        idle with one pin: {(app.Cpu() - cpu).TotalMilliseconds:0} ms CPU over 10 s; {app.Usage()}");
            cpu = app.Cpu();
            TestWindow.Churn(300);
            double hidden = (app.Cpu() - cpu).TotalMilliseconds;
            Show();
            Pump.For(500);
            cpu = app.Cpu();
            TestWindow.Churn(300);
            Console.WriteLine($"        300 windows opened and closed: {hidden:0} ms CPU while hidden, {(app.Cpu() - cpu).TotalMilliseconds:0} ms while the list is showing");
            check.That("the pin survived all of it", NativeMethods.IsTopmost(a.Handle));

            // Sudden death must not leave a window stuck.
            app.Process.Kill();
            app.Process.WaitForExit();
            check.That("control: a killed PinTop leaves the window topmost", NativeMethods.IsTopmost(a.Handle));
            using var next = new Session(exe);
            next.Opened();
            check.That("the next start releases windows left on top by a crash", Pump.Until(() => !NativeMethods.IsTopmost(a.Handle)));
            string log = Path.Combine(dir, "error.log");
            check.That("no errors were logged", !File.Exists(log), File.Exists(log) ? File.ReadLines(log).First() : "");

            void Show() { AppTests.Hotkey(2, app.Process.Id); Pump.Until(() => NativeMethods.IsWindowVisible(ui.Handle)); }
            void Hide() { PostMessage(ui.Handle, 0x10, 0, 0); Pump.Until(() => !NativeMethods.IsWindowVisible(ui.Handle)); }
            void Cycle(int n) { for (int i = 0; i < n; i++) { Hide(); Show(); } Hide(); Pump.For(1500); }
        }

        private static List<string> Netstat(int pid)
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(System32, "netstat.exe"), "-ano") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            return p.StandardOutput.ReadToEnd().Split('\n').Select(l => l.Trim()).Where(l => l.EndsWith(" " + pid)).ToList();
        }

        internal sealed record Resources(long PrivateMb, long WorkingSetMb, int Handles, int Gdi, int User)
        {
            public override string ToString() => $"{PrivateMb} MB private, {WorkingSetMb} MB working set, {Handles} handles, {Gdi} GDI, {User} USER";
        }

        private sealed class Session : IDisposable
        {
            private readonly string _exe;
            public Process Process { get; }

            public Session(string exe, Action<ProcessStartInfo>? configure = null)
            {
                _exe = exe;
                var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
                configure?.Invoke(info);
                Process = Process.Start(info)!;
            }

            public bool Opened() => Pump.Until(() => { Process.Refresh(); return Process.HasExited || Process.MainWindowHandle != 0; }, 12000) && !Process.HasExited;
            public TimeSpan Cpu() { Process.Refresh(); return Process.TotalProcessorTime; }

            public Resources Usage()
            {
                Process.Refresh();
                return new(Process.PrivateMemorySize64 >> 20, Process.WorkingSet64 >> 20, Process.HandleCount, GetGuiResources(Process.Handle, 0), GetGuiResources(Process.Handle, 1));
            }

            public List<string> Modules()
            {
                Process.Refresh();
                try { return Process.HasExited ? [] : Process.Modules.Cast<ProcessModule>().Select(m => m.FileName!).ToList(); }
                catch (Win32Exception) { return []; }
            }

            public void Dispose()
            {
                if (!Process.HasExited)
                {
                    using (var quit = Process.Start(_exe, "--exit")) if (!quit.WaitForExit(10000)) quit.Kill();
                    if (!Process.WaitForExit(8000)) { Process.Kill(); Process.WaitForExit(); }
                }
                Process.Dispose();
            }
        }

        [DllImport("user32.dll")] private static extern int GetGuiResources(nint process, int kind);
        [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, int msg, nint w, nint l);
    }
}
