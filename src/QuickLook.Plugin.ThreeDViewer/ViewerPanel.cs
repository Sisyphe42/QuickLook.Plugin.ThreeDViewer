using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using QuickLook.Common.Plugin;

namespace QuickLook.Plugin.ThreeDViewer
{
    /// <summary>
    /// The WPF UserControl returned via ContextObject.ViewerContent.
    ///
    /// Design: ViewerContent must be set synchronously inside Plugin.View() (the host
    /// calls it on the Dispatcher at Input priority and shows a busy overlay until
    /// IsBusy=false). So we create the HelixViewport3D + a themed background +
    /// placeholder immediately, then build the model on a background thread and
    /// attach the resulting ModelVisual3D on the UI thread. That yields a real
    /// first frame in a few milliseconds even for large files.
    /// </summary>
    internal sealed class ViewerPanel : UserControl, IDisposable
    {
        private const double MinimumFieldOfView = 15;
        private const double MaximumFieldOfView = 75;
        private const double FieldOfViewStep = 5;

        private readonly Themes _theme;
        private readonly Grid _root;
        private readonly HelixViewport3D _viewport;
        private readonly TextBlock _status;
        private readonly Border _notice;
        private readonly TextBlock _noticeText;
        private AnimationPlayer _animator;
        private AnimationControls _controls;
        private double _framingRadius;
        private bool _disposed;

        /// <summary>
        /// Synchronous constructor: creates only the themed shell + placeholder.
        /// Model import and geometry building run on the thread pool (see Start).
        /// </summary>
        internal ViewerPanel(Themes theme)
        {
            _theme = theme;
            Background = new SolidColorBrush(Theme.Background(theme));
            Foreground = new SolidColorBrush(Theme.Foreground(theme));

            _root = new Grid();
            Content = _root;

            _viewport = CreateViewport(theme);
            _root.Children.Add(_viewport);

            _status = new TextBlock
            {
                Margin = new Thickness(14, 0, _viewport.ViewCubeWidth, 10),
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Left,
                FontSize = 12,
                Foreground = new SolidColorBrush(Theme.Foreground(theme)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Text = LocalizedText.Get("Loading"),
                IsHitTestVisible = false,
            };
            _root.Children.Add(_status);

            _noticeText = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = new SolidColorBrush(Theme.Foreground(theme)),
            };
            _notice = new Border
            {
                Margin = new Thickness(14, 12, 14, 0),
                Padding = new Thickness(10, 6, 10, 6),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Theme.IsDark(theme)
                    ? Color.FromArgb(210, 0x7A, 0x52, 0x0A)
                    : Color.FromArgb(220, 0xFF, 0xE7, 0xB0)),
                Child = _noticeText,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            _root.Children.Add(_notice);

            PreviewKeyDown += OnPreviewKeyDown;
            Unloaded += OnUnloaded;
        }

        /// <summary>Kicks off asynchronous import + build for the given file.</summary>
        internal void Start(string path)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ => LoadAndBuild(path));
        }

        private void LoadAndBuild(string path)
        {
            LoadedModel model = null;
            BuiltScene built = null;
            Exception error = null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                NativeLibrary.EnsureInitialized();
                model = ModelLoader.Load(path);
                built = SceneBuilder.Build(model, _theme);
            }
            catch (Exception ex)
            {
                error = ex;
                Diagnostics.LogException("LoadAndBuild", ex);
            }
            sw.Stop();
            LoadedModel m = model;
            BuiltScene b = built;
            Exception err = error;
            long ms = sw.ElapsedMilliseconds;
            try
            {
                Dispatcher.BeginInvoke(new Action(() => Apply(b, err, m, ms)),
                    System.Windows.Threading.DispatcherPriority.Send);
            }
            catch { }
        }

        /// <summary>
        /// Used by Warmup: builds a tiny already-loaded model synchronously, forcing
        /// the geometry + material code paths to JIT without touching the UI shell.
        /// </summary>
        internal static void WarmBuild(LoadedModel model, Themes theme)
        {
            try { var b = SceneBuilder.Build(model, theme); if (b != null) b.Root = null; }
            catch (Exception ex) { Diagnostics.Log("WarmBuild: " + ex.Message); }
        }

        private HelixViewport3D CreateViewport(Themes theme)
        {
            var foreground = new SolidColorBrush(Theme.Foreground(theme));
            var vp = new HelixViewport3D
            {
                Background = new SolidColorBrush(Theme.Background(theme)),
                ShowCoordinateSystem = false,
                ShowViewCube = true,
                ShowCameraInfo = false,
                ShowFrameRate = false,
                IsRotationEnabled = true,
                IsPanEnabled = true,
                IsZoomEnabled = true,
                Orthographic = true,
                ZoomExtentsWhenLoaded = false,
                IsInertiaEnabled = true,
                RotationSensitivity = 0.9,
                ZoomSensitivity = 0.9,
                ClipToBounds = true,
                // HelixToolkit's DEFAULT rotate gesture is RIGHT-click, not left.
                // The old HelixViewer overrode this in XAML; we must do it in code,
                // otherwise "mouse rotate" would be right-drag only.
                RotateGesture = new MouseGesture(MouseAction.LeftClick),
                PanGesture = new MouseGesture(MouseAction.RightClick),
                PanGesture2 = new MouseGesture(MouseAction.MiddleClick),
                // Assimp / glTF are Y-up; HelixToolkit's default is Z-up. Without
                // this, models appear lying on their side.
                ModelUpDirection = new Vector3D(0, 1, 0),
                // ViewCube / info text defaults are black-on-white; make them
                // legible in dark theme too.
                TextBrush = foreground,
                InfoForeground = foreground,
                CoordinateSystemLabelForeground = foreground,
            };
            return vp;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_animator == null || Keyboard.Modifiers != ModifierKeys.None) return;
            if (_controls != null && _controls.HandleKey(e.Key, e.IsRepeat))
            {
                e.Handled = true;
                return;
            }
            if (e.Key != Key.Up && e.Key != Key.Down) return;

            e.Handled = true;
            var camera = _viewport.Camera;
            var perspective = camera as PerspectiveCamera;
            double currentDistance = camera.LookDirection.Length;
            // Preserve the projected size of the model's bounding sphere. A
            // target-plane calculation alone can crop near corners at wide FOVs.
            double sphereDistance = perspective == null ? 0 : Math.Min(_framingRadius, currentDistance * 0.95);
            double width = perspective == null
                ? ((OrthographicCamera)camera).Width
                : 2 * Math.Sqrt(currentDistance * currentDistance - sphereDistance * sphereDistance) *
                    Math.Tan(perspective.FieldOfView * Math.PI / 360);
            if (e.Key == Key.Down && (perspective == null || perspective.FieldOfView <= MinimumFieldOfView))
            {
                if (perspective == null) return;
                _viewport.Orthographic = true;
                var orthographic = (OrthographicCamera)_viewport.Camera;
                orthographic.Width = width;
                orthographic.NearPlaneDistance = camera.NearPlaneDistance;
                orthographic.FarPlaneDistance = camera.FarPlaneDistance;
                return;
            }

            double fieldOfView = perspective == null
                ? MinimumFieldOfView
                : Math.Max(MinimumFieldOfView, Math.Min(MaximumFieldOfView,
                    perspective.FieldOfView + (e.Key == Key.Up ? FieldOfViewStep : -FieldOfViewStep)));
            Point3D target = camera.Position + camera.LookDirection;
            Vector3D direction = camera.LookDirection;
            direction.Normalize();
            double planeDistance = width / (2 * Math.Tan(fieldOfView * Math.PI / 360));
            double radius = perspective == null ? _framingRadius : sphereDistance;
            double distance = Math.Sqrt(planeDistance * planeDistance + radius * radius);

            _viewport.Orthographic = false;
            perspective = (PerspectiveCamera)_viewport.Camera;
            perspective.FieldOfView = fieldOfView;
            perspective.LookDirection = direction * distance;
            perspective.Position = target - perspective.LookDirection;
            perspective.NearPlaneDistance = camera.NearPlaneDistance;
            perspective.FarPlaneDistance = Math.Max(camera.FarPlaneDistance, distance * 2);
        }

        private void Apply(BuiltScene built, Exception error, LoadedModel model, long buildMs)
        {
            if (_disposed) { if (built != null) DisposeBuilt(built); return; }

            if (error != null || built == null)
            {
                _status.Text = LocalizedText.Format("PreviewFailed", error?.Message ?? LocalizedText.Get("UnknownError"));
                _status.Foreground = new SolidColorBrush(Theme.Accent(_theme));
                return;
            }
            if (model == null) return;

            try
            {
                built.Attach();
                _viewport.Children.Add(built.Root);
                FitCamera(built.Bounds);
                _animator = new AnimationPlayer(built, model.Scene);
                int count = _animator.AnimationCount;
                if (count > 0)
                {
                    _controls = new AnimationControls(_animator, _theme);
                    PositionPlaybackControls();
                    _viewport.SizeChanged += (sender, args) => PositionPlaybackControls();
                    _root.Children.Add(_controls);
                }
                string animation = count == 0 ? LocalizedText.Get("NoAnimation")
                    : count == 1 ? LocalizedText.Get("AnimationOne")
                    : LocalizedText.Format("AnimationMany", count);
                _status.Text = LocalizedText.Format("PreviewStatus", built.RenderedFaceCount, animation);
                if (built.HasTextures) _status.Text += LocalizedText.Get("Textured");
                if (built.Degraded)
                {
                    _noticeText.Text = model.Notice ?? string.Empty;
                    _notice.Visibility = Visibility.Visible;
                }
                Diagnostics.Log("First frame ready, build " + buildMs + "ms, faces " + built.RenderedFaceCount);
            }
            catch (Exception ex)
            {
                Diagnostics.LogException("ViewerPanel.Apply", ex);
                _status.Text = LocalizedText.Format("PreviewFailed", ex.Message);
            }
        }

        private void PositionPlaybackControls()
        {
            // Stack the controls above the cube if the buttons and counter cannot fit beside it.
            _controls.Margin = _viewport.ActualWidth - _viewport.ViewCubeWidth < 160
                ? new Thickness(14, 0, 14, _viewport.ViewCubeHeight)
                : new Thickness(14, 0, _viewport.ViewCubeWidth, 34);
        }

        private void FitCamera(Rect3D bounds)
        {
            Point3D center = new Point3D(
                bounds.X + bounds.SizeX / 2,
                bounds.Y + bounds.SizeY / 2,
                bounds.Z + bounds.SizeZ / 2);
            var size = new Vector3D(bounds.SizeX, bounds.SizeY, bounds.SizeZ);
            double radius = Math.Max(size.Length / 2, 1e-6);
            _framingRadius = radius;
            double aspect = _viewport.ActualHeight > 0
                ? Math.Max(1, _viewport.ActualWidth / _viewport.ActualHeight)
                : 1;
            double width = radius * 2.3 * aspect;
            double distance = radius * 3;

            var camera = _viewport.Camera;
            if (camera is OrthographicCamera orthographic)
                orthographic.Width = width;
            else if (camera is PerspectiveCamera perspective)
                distance += width / (2 * Math.Tan(perspective.FieldOfView * Math.PI / 360));

            var direction = new Vector3D(-0.6, -0.45, -0.75);
            direction.Normalize();
            camera.LookDirection = direction * distance;
            camera.Position = center - camera.LookDirection;
            camera.UpDirection = new Vector3D(0, 1, 0);
            camera.NearPlaneDistance = radius / 1000;
            camera.FarPlaneDistance = distance + radius * 100;
        }

        private static void DisposeBuilt(BuiltScene built)
        {
            // Nothing unmanaged to release; just drop references so GC can collect.
            if (built != null) built.Root = null;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_animator != null) _animator.Dispose();
                _animator = null;
                _viewport.Children.Clear();
            }
            catch (Exception ex)
            {
                Diagnostics.Log("ViewerPanel.Dispose: " + ex.Message);
            }
        }
    }
}
