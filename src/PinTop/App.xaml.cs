using System.Windows;
using System.Windows.Threading;
using PinTop.Core;
using PinTop.Services;

// Never look for system libraries beside the executable, where another program may have put its own copy.
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace PinTop;

public partial class App : Application
{
#if TEST_INSTANCE // lets tests run beside the user's own PinTop, and leaves its settings alone
    private const string Scope = @"Local\PinTopTest.", DataFolder = "PinTopTest";
#else
    private const string Scope = @"Local\PinTop.8E1B6C0D.", DataFolder = "PinTop";
#endif
    private Mutex? _instance;
    private EventWaitHandle? _showSignal, _quitSignal;
    private AppController? _controller;
    private string _logPath = "";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool isFirst;
        try
        {
            _instance = new Mutex(true, Scope + "Instance", out isFirst);
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Scope + "Show");
            _quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Scope + "Quit");
        }
        catch (Exception error) when (error is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            // A copy running as administrator owns these names, or another program took them.
            Shutdown();
            return;
        }

        // Both are used by the installer: files must not be in use, and an uninstall leaves nothing behind.
        bool uninstall = e.Args.Contains("--uninstall");
        if (uninstall || e.Args.Contains("--exit"))
        {
            if (!isFirst)
            {
                _quitSignal.Set();
                try { _instance.WaitOne(TimeSpan.FromSeconds(8)); } catch (AbandonedMutexException) { }
            }
            if (uninstall)
            {
                StartupService.Remove();
                SettingsStore.CreateDefault(DataFolder).DeleteAll();
            }
            Shutdown();
            return;
        }
        if (!isFirst)
        {
            // Let the running copy, and only that, come to the front.
            if (HotkeyService.FindRunningInstance() is var running and not 0) AllowSetForegroundWindow(running);
            _showSignal.Set();
            Shutdown();
            return;
        }

        var store = SettingsStore.CreateDefault(DataFolder);
        _logPath = store.LogPath;
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log(args.ExceptionObject);
            _controller?.EmergencyRelease();
        };

        _controller = new AppController(store);
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(() => _controller?.ShowWindow()), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_quitSignal, (_, _) => Dispatcher.BeginInvoke(() => Shutdown()), null, -1, true);
        SessionEnding += (_, _) => _controller?.OnSessionEnding();

        if (!e.Args.Contains("--minimized")) _controller.ShowWindow();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _controller = null;
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        // Before the app is up there is nothing worth keeping alive.
        e.Handled = _controller is not null;
    }

    private void Log(object error)
    {
        try
        {
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 256 * 1024) File.Delete(_logPath);
            File.AppendAllText(_logPath, $"{DateTime.Now:s} {error}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint processId);
}
