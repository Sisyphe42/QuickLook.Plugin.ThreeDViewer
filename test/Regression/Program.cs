using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using HelixToolkit.Wpf;
using QuickLook.Common.Plugin;

internal static class Program
{
    [STAThread]
    private static int Main(string[] paths)
    {
        if (paths.Length == 3 && paths[0] == "--check-routing")
        {
            RoutingTests.CheckCase(paths[1], paths[2]);
            return 0;
        }

        string pluginDirectory;
        string samples;
        if (paths.Length == 4 && paths[0] == "--package")
        {
            pluginDirectory = Path.GetFullPath(paths[1]);
            samples = Path.GetFullPath(paths[2]);
            string architecture = Environment.Is64BitProcess ? "x64" : "x86";
            if (architecture != paths[3])
            {
                Console.Error.WriteLine("Expected " + paths[3] + " host, got " + architecture);
                return 1;
            }
            Console.WriteLine("Testing packaged plugin in an " + architecture + " process.");
            paths = new string[0];
        }
        else
        {
            string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\.."));
            pluginDirectory = Path.Combine(repo, "artefacts", "package");
            samples = Path.Combine(repo, "test", "models");
        }
        string scratch = Path.Combine(Path.GetTempPath(), "ThreeDViewer-regression-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            string pluginPath = Path.Combine(pluginDirectory, "QuickLook.Plugin.ThreeDViewer.dll");
            var entry = Assembly.LoadFrom(pluginPath).GetType("QuickLook.Plugin.ThreeDViewer.Plugin", true);
            ((IViewer)Activator.CreateInstance(entry)).Init();
            var plugin = (IViewer)Activator.CreateInstance(entry);
            RoutingTests.Run(pluginPath, scratch);
            string unicodeFbx = Path.Combine(samples, "fbx-unicode-path", "方块–球.FBX");
            string production = Path.Combine(samples, "production-assembly.3mf");
            string invalid = ProductionFixture.CopyWithoutCube(production, scratch);
            using (var source = new HwndSource(new HwndSourceParameters("ThreeDViewer regression") { Width = 820, Height = 720 }))
            {
                SetCulture("en-US");
                var models = RoutingTests.GetSamples(samples).Concat(paths.Select(Path.GetFullPath)).ToArray();
                foreach (string path in models)
                    Preview(plugin, source, path, "Building preview…", " faces ·", (panel, viewport, text) =>
                    {
                        if (Path.GetFileNameWithoutExtension(path).Equals("sample", StringComparison.OrdinalIgnoreCase))
                            CheckRendered(panel);
                    });
                Console.WriteLine("All " + models.Length + " sample previews loaded.");
                string unicodePly = Path.Combine(scratch, "网格 – sample.PLY");
                File.Copy(Path.Combine(samples, "sample.ply"), unicodePly);
                Preview(plugin, source, unicodePly, "Building preview…", "452 faces ·",
                    (panel, viewport, text) => CheckRendered(panel));
                CheckFaceBudget(plugin, source, scratch);

                foreach (string file in new[] { "sample.glb", @"gltf-with-textures\sample.gltf" })
                    Preview(plugin, source, Path.Combine(samples, file), "Building preview…", "732 faces ·",
                        (panel, viewport, text) => CheckCubeMotion(panel, viewport, file));

                Preview(plugin, source, Path.Combine(samples, "rich.glb"), "Building preview…", "2 animations",
                    (panel, viewport, text) => CheckPlayback(panel, viewport, source));
                FbxPathTests.Run(samples, scratch, path =>
                    Preview(plugin, source, path, "Building preview…", "732 faces ·", (panel, viewport, text) =>
                        Check(text.Contains("1 animation ·") && text.Contains("Textured") &&
                            PlaybackButton(panel, "K") == "Pause", path + ": " + text)));
                Preview(plugin, source, unicodeFbx, "Building preview…", " faces ·", (panel, viewport, text) =>
                {
                    Check(text.Contains("1 animation ·") && text.Contains("Textured"), text);
                    Check(PlaybackBar(panel).Children.OfType<Button>().Count() == 1, "Single clip controls");
                    Press(viewport, source, Key.J, false);
                    Press(viewport, source, Key.L, false);
                    CheckCubeMotion(panel, viewport, unicodeFbx);
                    CheckProjection(panel, viewport, source);
                });
                Preview(plugin, source, production, "Building preview…", "28 faces ·", (panel, viewport, text) =>
                {
                    Check(PlaybackBar(panel) == null, "Static preview has no playback bar");
                    Press(viewport, source, Key.K, false);
                    var camera = (OrthographicCamera)viewport.Camera;
                    Point3D target = camera.Position + camera.LookDirection;
                    Check((target - new Point3D(6, 1, -1)).Length < 1e-6, "3MF transforms and Z-up");
                    CheckRendered(panel);
                });
                Preview(plugin, source, invalid, "Building preview…", "Preview failed: Invalid 3MF model part reference");
                SetCulture("zh-CN");
                Preview(plugin, source, unicodeFbx, "正在构建预览…", " 面 ·", (panel, viewport, text) =>
                {
                    Check(text.Contains("1 个动画") && text.Contains("贴图") && PlaybackButton(panel, "K") == "暂停", text);
                    Press(viewport, source, Key.K);
                    Check(PlaybackButton(panel, "K") == "播放", "Localized play button");
                });
                Preview(plugin, source, invalid, "正在构建预览…", "预览失败：无效的 3MF 模型分件引用");
                SetCulture("fr-FR");
                Preview(plugin, source, production, "Building preview…", "28 faces ·");
            }
            Console.WriteLine("PASS: Unicode FBX, production 3MF, animation playback, camera controls, and localization.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            Directory.Delete(FbxPathTests.ExtendedPath(scratch), true);
        }
    }

    private static void Preview(IViewer plugin, HwndSource source, string path, string loading, string expected,
        Action<UserControl, HelixViewport3D, string> inspect = null)
    {
        var context = new ContextObject();
        plugin.Prepare(path, context);
        plugin.View(path, context);
        var panel = (UserControl)context.ViewerContent;
        try
        {
            source.RootVisual = panel;
            panel.Measure(new Size(820, 720));
            panel.Arrange(new Rect(0, 0, 820, 720));
            panel.UpdateLayout();
            var grid = (Grid)panel.Content;
            var status = grid.Children.OfType<TextBlock>().Single();
            var viewport = grid.Children.OfType<HelixViewport3D>().Single();
            Check(status.Text == loading, "Loading text for " + path + ": " + status.Text);
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (status.Text == loading && DateTime.UtcNow < deadline)
            {
                Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
                Thread.Sleep(5);
            }
            Check(status.Text.Contains(expected), path + ": " + status.Text);
            Check(viewport.Orthographic && viewport.Camera is OrthographicCamera, "Default projection");
            panel.UpdateLayout();
            inspect?.Invoke(panel, viewport, status.Text);
            Console.WriteLine(Path.GetFileName(path) + ": " + status.Text);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Preview regression for " + path, ex);
        }
        finally
        {
            source.RootVisual = null;
            (panel as IDisposable)?.Dispose();
            plugin.Cleanup();
        }
    }

    private static void CheckFaceBudget(IViewer plugin, HwndSource source, string scratch)
    {
        foreach (bool simplified in new[] { false, true })
        {
            string path = GridFixture.Write(scratch, simplified);
            Preview(plugin, source, path, "Building preview…", " faces ·", (panel, viewport, text) =>
            {
                int faces = viewport.Children.OfType<ModelVisual3D>().Sum(CountTriangles);
                var notice = ((Grid)panel.Content).Children.OfType<Border>().Single(b => b.Child is TextBlock);
                Check(simplified ? faces > 0 && faces <= 120000 : faces == 500000, "Rendered triangles: " + faces);
                Check(text.StartsWith(faces.ToString("N0") + " faces ·", StringComparison.Ordinal), text);
                Check((notice.Visibility == Visibility.Visible) == simplified, "Simplification notice visibility");
                if (simplified)
                {
                    string message = ((TextBlock)notice.Child).Text;
                    Check(message.Contains("500,001") && message.Contains("120,000"), message);
                }
            });
        }
        Console.WriteLine("PASS: 500,000 faces kept, 500,001 faces sampled with a notice.");
    }

    private static int CountTriangles(ModelVisual3D node)
    {
        var group = node.Content as Model3DGroup;
        int local = group == null ? 0 : group.Children.OfType<GeometryModel3D>()
            .Select(model => model.Geometry).OfType<MeshGeometry3D>().Sum(mesh => mesh.TriangleIndices.Count / 3);
        return local + node.Children.OfType<ModelVisual3D>().Sum(CountTriangles);
    }

    private static void CheckCubeMotion(UserControl panel, HelixViewport3D viewport, string file)
    {
        // The cube rises from 0.6 to 1.4 in the first half of a 2.5 s loop.
        var cube = viewport.Children.OfType<ModelVisual3D>().SelectMany(root => root.Children)
            .Single(node => node.Transform.Value.OffsetX < 0);
        WaitForPose(panel, () => cube.Transform.Value.OffsetY > 0.8, "Cube did not rise in " + file);
    }

    private static void WaitForPose(UserControl panel, Func<bool> reached, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!reached() && DateTime.UtcNow < deadline)
        {
            panel.InvalidateVisual();
            Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
            Thread.Sleep(16);
        }
        Check(reached(), message);
    }

    private static DockPanel PlaybackBar(UserControl panel)
    {
        return ((Grid)panel.Content).Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>().SingleOrDefault();
    }

    private static string PlaybackButton(UserControl panel, string key)
    {
        return AutomationProperties.GetName(PlaybackBar(panel).Children.OfType<Button>()
            .Single(b => AutomationProperties.GetAcceleratorKey(b) == key));
    }

    private static void CheckPlayback(UserControl panel, HelixViewport3D viewport, HwndSource source)
    {
        var bar = PlaybackBar(panel);
        var buttons = bar.Children.OfType<Button>().ToArray();
        var labels = bar.Children.OfType<TextBlock>();
        Check(buttons.Length == 3 && PlaybackButton(panel, "J") == "Previous animation" &&
            PlaybackButton(panel, "K") == "Pause" && PlaybackButton(panel, "L") == "Next animation", "Playback buttons");
        Check(labels.Any(t => t.Text == "SuzanneAction") && labels.Any(t => t.Text == "1/2"), "First clip");

        var parts = viewport.Children.OfType<ModelVisual3D>().Single(root => root.Children.Count == 3).Children;
        var suzanne = parts[1];
        var torus = parts[2];
        var torusRest = torus.Transform.Value;
        WaitForPose(panel, () => suzanne.Transform.Value.OffsetY > 1.15, "First clip moves Suzanne");
        var bounds = new Rect(bar.TranslatePoint(new Point(), panel), bar.RenderSize);
        buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var paused = suzanne.Transform.Value;
        CheckRendered(panel);
        Check(PlaybackButton(panel, "K") == "Play" && suzanne.Transform.Value == paused, "Pause at current pose");
        Press(viewport, source, Key.K);
        Check(suzanne.Transform.Value == paused, "Resume without rewinding");
        WaitForPose(panel, () => suzanne.Transform.Value != paused, "Playback resumes");
        Press(viewport, source, Key.K);
        Press(viewport, source, Key.L);
        Check(labels.Any(t => t.Text == "TorusAction") && labels.Any(t => t.Text == "2/2"), "Second clip");
        Check(Math.Abs(suzanne.Transform.Value.OffsetY - 1.1) < 1e-5 && torus.Transform.Value == torusRest,
            "Restore old pose and start the new clip at frame zero");
        CheckRendered(panel);
        Check(PlaybackButton(panel, "K") == "Play" && torus.Transform.Value == torusRest, "Switch while paused");
        Check(new Rect(bar.TranslatePoint(new Point(), panel), bar.RenderSize) == bounds, "Stable playback layout");

        buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForPose(panel, () => Math.Abs(torus.Transform.Value.M13) > 0.05, "Second clip rotates torus");
        buttons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(torus.Transform.Value == torusRest && labels.Any(t => t.Text == "1/2") &&
            PlaybackButton(panel, "K") == "Pause", "Wrap forward while playing");
        Press(viewport, source, Key.J);
        Check(labels.Any(t => t.Text == "2/2"), "Wrap backward");
        buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(labels.Any(t => t.Text == "1/2"), "Previous button");

        var buttonSize = buttons[0].RenderSize;
        panel.Width = 260;
        panel.UpdateLayout();
        double rightEdge = bar.TranslatePoint(new Point(bar.ActualWidth, 0), panel).X;
        Check(rightEdge <= panel.ActualWidth - viewport.ViewCubeWidth &&
            buttons.All(button => button.RenderSize == buttonSize), "Playback controls fit beside the ViewCube");
        panel.Width = 180;
        panel.UpdateLayout();
        double bottomEdge = bar.TranslatePoint(new Point(0, bar.ActualHeight), panel).Y;
        Check(bottomEdge <= panel.ActualHeight - viewport.ViewCubeHeight &&
            buttons.All(button => button.RenderSize == buttonSize), "Playback controls fit above the ViewCube");
    }

    private static void CheckProjection(UserControl panel, HelixViewport3D viewport, HwndSource source)
    {
        var orthographic = (OrthographicCamera)viewport.Camera;
        Point3D target = orthographic.Position + orthographic.LookDirection;
        double width = orthographic.Width;
        CheckRendered(panel);
        Press(viewport, source, Key.Up);
        Check(!viewport.Orthographic && ((PerspectiveCamera)viewport.Camera).FieldOfView == 15, "Enter perspective");
        for (var i = 0; i < 20; ++i) Press(viewport, source, Key.Up);
        var perspective = (PerspectiveCamera)viewport.Camera;
        Check(perspective.FieldOfView == 75, "Upper FOV limit");
        Check((perspective.Position + perspective.LookDirection - target).Length < 1e-6, "Orbit target");
        CheckRendered(panel);
        for (var i = 0; i < 12; ++i) Press(viewport, source, Key.Down);
        Check(perspective.FieldOfView == 15, "Lower FOV limit");
        Press(viewport, source, Key.Down);
        Check(viewport.Orthographic && Math.Abs(((OrthographicCamera)viewport.Camera).Width - width) < 1e-6,
            "Orthographic framing after perspective");
    }

    private static void Press(HelixViewport3D viewport, PresentationSource source, Key key, bool handled = true)
    {
        // The viewport reads the real keyboard modifiers even for routed test events.
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (Keyboard.Modifiers != ModifierKeys.None && DateTime.UtcNow < deadline)
        {
            Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
            Thread.Sleep(16);
        }
        Check(Keyboard.Modifiers == ModifierKeys.None, "Held modifier during " + key + ": " + Keyboard.Modifiers);
        Check(PresentationSource.FromVisual(viewport.CameraController) == source, "Camera input is disconnected");
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        viewport.CameraController.RaiseEvent(input);
        Check(input.Handled == handled, "Unexpected key handling for " + key + ", modifiers " + Keyboard.Modifiers);
    }

    private static void CheckRendered(UserControl panel)
    {
        Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
        var image = new RenderTargetBitmap(820, 720, 96, 96, PixelFormats.Pbgra32);
        image.Render(panel);
        var background = new int[1];
        image.CopyPixels(new Int32Rect(1, 1, 1, 1), background, 4, 0);
        var center = new int[660 * 500];
        image.CopyPixels(new Int32Rect(80, 100, 660, 500), center, 660 * 4, 0);
        Check(center.Count(pixel => pixel != background[0]) > 100, "Model visible in rendered image");
    }

    private static void SetCulture(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
