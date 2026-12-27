using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PinTop.Core;
using PinTop.Services;
using PinTop.ViewModels;
using PinTop.Views;
using Path = System.IO.Path;

namespace PinTop.Tests;

/// <summary>
/// Makes the README pictures: PinTop.Tests.exe --screenshots docs\images
/// PinTop's interface is the real one. The apps in its list are made-up examples, so no private window can end up in a picture.
/// </summary>
internal static class Screenshots
{
    private sealed record Example(string App, string Title, string Glyph, string Color);
    private static readonly Example[] Examples =
    [
        new("Browser", "Weekend trip ideas", "\uE774", "#3E8EDE"),
        new("Chat", "Family group", "\uE8BD", "#2FA36B"),
        new("Notes", "Shopping list", "\uE70B", "#D98A1F"),
        new("Video Player", "How to bake sourdough bread", "\uE714", "#DD4B55")
    ];

    public static void Render(string folder)
    {
        Directory.CreateDirectory(folder);
        string settings = Path.Combine(Path.GetTempPath(), "PinTopShots-" + Guid.NewGuid().ToString("N"));
        new SettingsStore(settings).Save(new AppSettings { TrayHintShown = true, Notifications = false, Motion = MotionPreference.Reduced });
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (string name in (string[])["Midnight", "Controls"])
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/PinTop;component/Themes/{name}.xaml") });

        var windows = Examples.Select((e, i) => new TestWindow(e.Title, 60 + i * 40, 60 + i * 30)).ToArray();
        try
        {
            using var controller = new AppController(new SettingsStore(settings));
            controller.ShowWindow();
            var window = app.Windows.OfType<MainWindow>().Single();
            var vm = controller.ViewModel;
            Pump.For(800);

            var none = Capture();
            controller.Toggle(windows[3].Handle);
            var one = Capture();
            controller.Toggle(windows[2].Handle);
            var two = Capture();
            var tray = CaptureTray();
            vm.IsSettingsOpen = true;
            vm.Settings.Notifications = vm.Settings.IsMotionSystem = true; // the defaults
            var preferences = Capture();
            vm.IsSettingsOpen = vm.Settings.Notifications = false;
            vm.Settings.IsMotionReduced = true;
            vm.Settings.IsDaylight = true;
            var daylight = Capture();
            vm.Settings.IsMidnight = true;
            Pump.For(300);

            Save(Hero(two), 2, "hero.png");
            Save(Pair(two, daylight), 1.5, "themes.png");
            Save(Scene(860, 640, At(Shot(preferences, 1), 100, 20)), 1.5, "preferences.png");
            Save(Scene(420, 380, At(Shot(tray, 1.15, framed: false), 86, 40)), 1.5, "tray.png");
            Demo(none, one);

            BitmapSource Capture()
            {
                Pump.For(700);
                for (int attempt = 0; ; attempt++)
                {
                    vm.Update(Examples.Select((e, i) => new WindowInfo(windows[i].Handle, (uint)0, "", e.App, e.Title, "", false)).ToList());
                    foreach (var row in vm.Rows.OfType<WindowItem>()) row.Icon = Icon(Examples.First(e => e.App == row.AppName));
                    Pump.For(60);
                    if (vm.Rows.OfType<WindowItem>().All(r => r.Icon is DrawingImage && Examples.Any(e => e.App == r.AppName))) break;
                    if (attempt == 20) throw new InvalidOperationException("The example names did not stay");
                }
                var root = (FrameworkElement)window.Content;
                System.Windows.Input.Keyboard.ClearFocus();
                root.UpdateLayout();
                Pump.For(300);
                return Bitmap(root, root.ActualWidth, root.ActualHeight, 2);
            }

            BitmapSource CaptureTray()
            {
                var menu = controller.Tray.BuildMenu();
                string[] names = ["Notes", "Video Player"];
                int next = 0;
                foreach (var item in menu.Items.OfType<MenuItem>().Where(i => i.InputGestureText == "Unpin")) ((TextBlock)item.Header).Text = names[next++];
                menu.IsOpen = true;
                Pump.For(500);
                var image = Bitmap(menu, menu.ActualWidth, menu.ActualHeight, 2);
                menu.IsOpen = false;
                return image;
            }
        }
        finally
        {
            foreach (var w in windows) w.Dispose();
            Directory.Delete(settings, true);
        }

        void Save(FrameworkElement scene, double scale, string name) => Write(Bitmap(scene, scene.Width, scene.Height, scale), Path.Combine(folder, name));

        void Demo(BitmapSource before, BitmapSource after)
        {
            string frames = Path.Combine(Path.GetTempPath(), "PinTopFrames-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(frames);
            const int rate = 15;
            for (int i = 0; i < 11 * rate; i++)
                Write(Bitmap(DemoFrame(i / (double)rate, before, after), 1080, 608, 1), Path.Combine(frames, $"{i:000}.png"));
            using var ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg",
                ["-y", "-loglevel", "error", "-framerate", $"{rate}", "-i", Path.Combine(frames, "%03d.png"),
                 "-filter_complex", "split[a][b];[a]palettegen=max_colors=200[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle",
                 Path.Combine(folder, "demo.gif")]) { UseShellExecute = false, CreateNoWindow = true })!;
            ffmpeg.WaitForExit();
            Directory.Delete(frames, true);
            if (ffmpeg.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed");
        }
    }

    // ---- The animation: one drawn desktop, with PinTop's real interface on it ----

    private static FrameworkElement DemoFrame(double t, BitmapSource before, BitmapSource after)
    {
        const double click1 = 2.0, click2 = 5.0, click3 = 8.0;
        bool videoInFront = t < click1 || t >= click2, pinned = t >= click2;
        string step = t < click1 ? "You are following a video while you browse" : t < click2 - 1.4 ? "Click the browser, and the video slips behind it"
            : t < click3 - 1.4 ? "Click the video in PinTop to pin it" : "Now it stays on top while you work";

        // Row centers inside PinTop: 660 x 600 shown at 0.7, at (592, 112).
        Point browser = new(330, 230), row = new(592 + 300 * 0.7, 112 + VideoRow * 0.7), start = new(470, 560);
        var cursor = t < click1 ? Glide(start, browser, (t - 0.9) / 0.9) : t < click2 ? Glide(browser, row, (t - 3.4) / 1.3) : Glide(row, browser, (t - 6.4) / 1.3);
        double sinceClick = new[] { click1, click2, click3 }.Where(c => t >= c).Select(c => t - c).DefaultIfEmpty(9).Last();

        var scene = Scene(1080, 608);
        scene.Children.Add(Caption(step));
        var page = At(BrowserWindow(t >= click3 ? 60 * Math.Min(1, (t - click3) / 1.2) : 0), 40, 112);
        var video = At(VideoWindow(pinned, t), 210, 356);
        scene.Children.Add(videoInFront ? page : video);
        scene.Children.Add(videoInFront ? video : page);
        scene.Children.Add(At(Shot(pinned ? after : before, 0.7), 592, 112));
        if (sinceClick < 0.4)
            scene.Children.Add(At(new Ellipse { Width = 44, Height = 44, Stroke = Brush("#B8ADFF"), StrokeThickness = 3, Opacity = 1 - sinceClick / 0.4 }, cursor.X - 22, cursor.Y - 22));
        scene.Children.Add(At(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L0,21 L5,16.5 L8.5,24 L12,22.5 L8.6,15.2 L15,15 Z"), Fill = Brushes.White, Stroke = Brush("#14141C"), StrokeThickness = 1.4
        }, cursor.X, cursor.Y));
        return scene;
    }

    /// <summary>Vertical center of the last row while nothing is pinned: list top, group header, three rows above it.</summary>
    private const double VideoRow = 290 + 32 + 3 * 58 + 27;

    private static Point Glide(Point a, Point b, double part)
    {
        part = Math.Clamp(part, 0, 1);
        part = part * part * (3 - 2 * part);
        return a + (b - a) * part;
    }

    private static Border Caption(string text) => (Border)At(new Border
    {
        Width = 1080, Child = Text(text, 25, "#F4F3FC", FontWeights.SemiBold, center: true)
    }, 0, 40);

    private static Border Frame(double width, double height, string title, string background, UIElement content, bool pinned = false)
    {
        var body = new Canvas { Width = width, Height = height, Clip = new RectangleGeometry(new Rect(0, 0, width, height), 9, 9) };
        body.Children.Add(At(Text(title, 12, background == "#101018" ? "#D8D6E8" : "#4B4860", FontWeights.SemiBold), 14, 9));
        body.Children.Add(At(Text("\uE921     \uE922     \uE8BB", 9, background == "#101018" ? "#D8D6E8" : "#4B4860", icon: true), width - 78, 12));
        body.Children.Add(At((FrameworkElement)content, 0, 34));
        return new Border
        {
            CornerRadius = new(10), Background = Brush(background), Child = body, BorderThickness = new(pinned ? 3 : 1),
            BorderBrush = Brush(pinned ? "#B8ADFF" : "#40404F"), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = 0.45 }
        };
    }

    private static Border BrowserWindow(double scroll)
    {
        var page = new Canvas { Width = 520, Height = 386, ClipToBounds = true, Background = Brushes.White };
        var inner = (Canvas)At(new Canvas(), 0, -scroll);
        inner.Children.Add(At(Text("Weekend trip ideas", 24, "#252239", FontWeights.SemiBold), 28, 64));
        string[] colors = ["#9CC7F5", "#F6C98F", "#A9DDBF", "#D7B8F0"];
        for (int i = 0; i < 4; i++)
        {
            double y = 116 + i * 100;
            inner.Children.Add(At(new Border { Width = 130, Height = 80, CornerRadius = new(8), Background = Brush(colors[i]) }, 28, y));
            double[] lines = [220, 300, 265];
            for (int l = 0; l < 3; l++)
                inner.Children.Add(At(new Border { Width = lines[l], Height = l == 0 ? 12 : 8, CornerRadius = new(4), Background = Brush(l == 0 ? "#8B87A3" : "#DEDBE9") }, 176, y + 10 + l * 22));
        }
        page.Children.Add(inner);
        page.Children.Add(new Border { Width = 520, Height = 44, Background = Brush("#F3F2F8") });
        page.Children.Add(At(new Border { Width = 464, Height = 26, CornerRadius = new(13), Background = Brushes.White, BorderBrush = Brush("#DEDBE9"), BorderThickness = new(1) }, 28, 9));
        return Frame(520, 420, "Browser", "#EDEBF6", page);
    }

    private static Border VideoWindow(bool pinned, double t)
    {
        var picture = new Canvas { Width = 330, Height = 182, Background = new LinearGradientBrush(Color.FromRgb(0xF2, 0xB2, 0x70), Color.FromRgb(0xB4, 0x55, 0x4C), 60) };
        picture.Children.Add(At(new Ellipse { Width = 130, Height = 74, Fill = Brush("#E3B778"), Stroke = Brush("#8E5426"), StrokeThickness = 5 }, 100, 48));
        for (int i = 0; i < 3; i++)
            picture.Children.Add(At(new Line { X2 = 16, Y2 = 26, Stroke = Brush("#8E5426"), StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }, 130 + i * 28, 70));
        picture.Children.Add(At(new Border { Width = 300, Height = 4, CornerRadius = new(2), Background = Brush("#66FFFFFF") }, 15, 162));
        picture.Children.Add(At(new Border { Width = 90 + t * 9, Height = 4, CornerRadius = new(2), Background = Brushes.White }, 15, 162));
        return Frame(330, 216, "Video Player", "#101018", picture, pinned);
    }

    // ---- Still pictures ----

    private static Canvas Hero(BitmapSource shot)
    {
        var scene = Scene(1280, 640);
        var mark = new Control { Template = (ControlTemplate)Application.Current.FindResource("AppMark"), Width = 28, Height = 28, LayoutTransform = new ScaleTransform(2.6, 2.6) };
        scene.Children.Add(At(mark, 80, 170));
        scene.Children.Add(At(Text("PinTop", 68, "#F4F3FC", FontWeights.SemiBold), 78, 256));
        scene.Children.Add(At(Text("Keep any window on top.", 30, "#D9D3FF"), 80, 352));
        scene.Children.Add(At(Text("For Windows 10 and 11", 20, "#A19FB3"), 82, 406));
        scene.Children.Add(At(Shot(shot, 0.92), 596, 44));
        return scene;
    }

    private static Canvas Pair(BitmapSource left, BitmapSource right) =>
        Scene(1280, 600, At(Shot(left, 0.88), 40, 36), At(Shot(right, 0.88), 659, 36));

    private static Canvas Scene(double width, double height, params UIElement[] items)
    {
        var scene = new Canvas { Width = width, Height = height, ClipToBounds = true, Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x24, 0x4F), Color.FromRgb(0x17, 0x16, 0x24), 50) };
        foreach (var item in items) scene.Children.Add(item);
        return scene;
    }

    private static Border Shot(BitmapSource image, double scale, bool framed = true)
    {
        var fill = new ImageBrush(image) { Stretch = Stretch.Fill };
        var shot = new Border
        {
            Width = image.PixelWidth / 2.0 * scale, Height = image.PixelHeight / 2.0 * scale, CornerRadius = new(10 * scale), Background = fill
        };
        RenderOptions.SetBitmapScalingMode(shot, BitmapScalingMode.HighQuality);
        if (!framed) return shot;
        shot.BorderThickness = new(1);
        shot.BorderBrush = Brush("#55507A");
        shot.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Direction = 270, Opacity = 0.5 };
        return shot;
    }

    private static TextBlock Text(string text, double size, string color, FontWeight? weight = null, bool center = false, bool icon = false) => new()
    {
        Text = text, FontSize = size, Foreground = Brush(color), FontWeight = weight ?? FontWeights.Normal, TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
        FontFamily = (FontFamily)Application.Current.FindResource(icon ? "Font.Icon" : "Font.Text")
    };

    private static DrawingImage Icon(Example e)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawRoundedRectangle(Brush(e.Color), null, new Rect(0, 0, 44, 44), 10, 10);
            var glyph = new FormattedText(e.Glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe Fluent Icons, Segoe MDL2 Assets"), 25, Brushes.White, 1);
            dc.DrawText(glyph, new Point(22 - glyph.Width / 2, 22 - glyph.Height / 2));
        }
        return new DrawingImage(drawing);
    }

    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));

    private static FrameworkElement At(FrameworkElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        return element;
    }

    private static RenderTargetBitmap Bitmap(FrameworkElement element, double width, double height, double scale)
    {
        if (PresentationSource.FromVisual(element) is null)
        {
            element.Measure(new Size(width, height));
            element.Arrange(new Rect(0, 0, width, height));
            element.UpdateLayout();
        }
        var image = new RenderTargetBitmap((int)Math.Round(width * scale), (int)Math.Round(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(element);
        return image;
    }

    private static void Write(BitmapSource image, string path)
    {
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var file = File.Create(path);
        png.Save(file);
    }
}
