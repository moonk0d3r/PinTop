using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PinTop.Core;
using PinTop.Services;
using PinTop.Views;

namespace PinTop.Tests;

/// <summary>Renders the real interface to PNG files without painting to a screen.</summary>
internal static class Visuals
{
    public static void Render(string folder, Check check)
    {
        Directory.CreateDirectory(folder);
        string settings = Path.Combine(Path.GetTempPath(), "PinTopVisuals-" + Guid.NewGuid().ToString("N"));
        new SettingsStore(settings).Save(new AppSettings { TrayHintShown = true, Notifications = false, ShowIndicator = true, Motion = MotionPreference.Reduced });
        // Not App itself: constructing it would also run its startup code.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (string name in (string[])["Midnight", "Controls"])
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/PinTop;component/Themes/{name}.xaml") });
        using var a = new TestWindow("Project conversation", 60, 60);
        using var b = new TestWindow("Quarterly report with a very long window title that has to be shortened somewhere.docx", 120, 100);
        using var c = new TestWindow("Documents", 160, 140);
        using var controller = new AppController(new SettingsStore(settings));
        controller.ShowWindow();
        var window = app.Windows.OfType<MainWindow>().Single();
        var vm = controller.ViewModel;

        Shot("01-empty");
        controller.Toggle(a.Handle); controller.Toggle(b.Handle);
        vm.ShowToast("PinTop.Tests pinned", false);
        Shot("02-pinned");
        controller.TogglePause(); Shot("03-paused"); controller.TogglePause();
        vm.Search = "zzz"; Shot("04-no-match"); vm.Search = "";
        vm.PinnedOnly = true; Shot("05-pinned-only"); vm.PinnedOnly = false;
        vm.IsSettingsOpen = true; Shot("06-preferences");
        vm.Settings.IsDaylight = true; Shot("07-preferences-daylight");
        Scroll(1); Shot("08-preferences-end");
        window.Width = 360; Scroll(0); Shot("09-preferences-narrow");
        Scroll(1); Shot("10-preferences-narrow-end");
        vm.IsSettingsOpen = false; Shot("11-daylight-narrow");
        window.Width = 660; vm.ShowToast("Studio runs as administrator, so Windows does not let PinTop change it", true); Shot("12-daylight");
        vm.Settings.IsMidnight = true;
        Shot("13-midnight-200pct", 192);
        InterfaceTests.Shortcuts(check, controller, new SettingsStore(settings));
        InterfaceTests.TrayMenu(check, controller, a.Handle, window, folder);
        Directory.Delete(settings, true);

        void Shot(string name, double dpi = 96)
        {
            Pump.For(700);
            var root = (FrameworkElement)window.Content;
            var image = new RenderTargetBitmap((int)(root.ActualWidth * dpi / 96), (int)(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        }

        void Scroll(double part)
        {
            var viewer = Find(window.SettingsPage);
            viewer?.ScrollToVerticalOffset(viewer.ScrollableHeight * part);
        }

        static ScrollViewer? Find(DependencyObject o)
        {
            if (o is ScrollViewer s) return s;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                if (Find(VisualTreeHelper.GetChild(o, i)) is { } found) return found;
            return null;
        }
    }
}
