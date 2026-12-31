using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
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

        string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\.."));
        string pluginPath = Path.Combine(repo, "artefacts", "package", "QuickLook.Plugin.ThreeDViewer.dll");
        var entry = Assembly.LoadFrom(pluginPath).GetType("QuickLook.Plugin.ThreeDViewer.Plugin", true);
        ((IViewer)Activator.CreateInstance(entry)).Init();
        var plugin = (IViewer)Activator.CreateInstance(entry);
        string samples = Path.Combine(repo, "test", "models");
        string scratch = Path.Combine(Path.GetTempPath(), "ThreeDViewer-regression-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            RoutingTests.Run(pluginPath, scratch);
            string unicodeFbx = Path.Combine(samples, "fbx-unicode-path", "方块–球.FBX");
            string production = Path.Combine(samples, "production-assembly.3mf");
            string invalid = ProductionFixture.CopyWithoutCube(production, scratch);
            using (var source = new HwndSource(new HwndSourceParameters("ThreeDViewer regression") { Width = 820, Height = 720 }))
            {
                SetCulture("en-US");
                var models = Directory.EnumerateFiles(samples, "*", SearchOption.AllDirectories)
                    .Where(RoutingTests.IsSampleModel).Concat(paths.Select(Path.GetFullPath)).ToArray();
                foreach (string path in models)
                    Preview(plugin, source, path, "Building preview…", " faces ·");
                Console.WriteLine("All " + models.Length + " sample previews loaded.");

                foreach (string file in new[] { "sample.glb", @"gltf-with-textures\sample.gltf" })
                    Preview(plugin, source, Path.Combine(samples, file), "Building preview…", "732 faces ·",
                        (panel, viewport, text) => CheckCubeMotion(panel, viewport, file));

                FbxPathTests.Run(samples, scratch, path =>
                    Preview(plugin, source, path, "Building preview…", "732 faces ·", (panel, viewport, text) =>
                        Check(text.Contains("1 animation · Autoplay") && text.Contains("Textured"), path + ": " + text)));
                Preview(plugin, source, unicodeFbx, "Building preview…", " faces ·", (panel, viewport, text) =>
                {
                    Check(text.Contains("1 animation · Autoplay") && text.Contains("Textured"), text);
                    CheckCubeMotion(panel, viewport, unicodeFbx);
                    CheckProjection(panel, viewport, source);
                });
                Preview(plugin, source, production, "Building preview…", "28 faces ·", (panel, viewport, text) =>
                {
                    var camera = (OrthographicCamera)viewport.Camera;
                    Point3D target = camera.Position + camera.LookDirection;
                    Check((target - new Point3D(6, 1, -1)).Length < 1e-6, "3MF transforms and Z-up");
                    CheckRendered(panel);
                });
                Preview(plugin, source, invalid, "Building preview…", "Preview failed: Invalid 3MF model part reference");
                SetCulture("zh-CN");
                Preview(plugin, source, unicodeFbx, "正在构建预览…", " 面 ·", (panel, viewport, text) =>
                    Check(text.Contains("自动播放") && text.Contains("贴图"), text));
                Preview(plugin, source, invalid, "正在构建预览…", "预览失败：无效的 3MF 模型分件引用");
                SetCulture("fr-FR");
                Preview(plugin, source, production, "Building preview…", "28 faces ·");
            }
            Console.WriteLine("PASS: Unicode FBX, production 3MF, camera controls, and localization.");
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
            inspect?.Invoke(panel, viewport, status.Text);
            Console.WriteLine(Path.GetFileName(path) + ": " + status.Text);
        }
        finally
        {
            source.RootVisual = null;
            (panel as IDisposable)?.Dispose();
            plugin.Cleanup();
        }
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

    private static void Press(HelixViewport3D viewport, PresentationSource source, Key key)
    {
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        viewport.CameraController.RaiseEvent(input);
        Check(input.Handled, "Handled " + key);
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
