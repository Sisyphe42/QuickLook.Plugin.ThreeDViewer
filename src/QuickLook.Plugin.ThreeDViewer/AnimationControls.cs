using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using QuickLook.Common.Plugin;

namespace QuickLook.Plugin.ThreeDViewer
{
    internal sealed class AnimationControls : Border
    {
        private const string Previous = "M0,0 H2 V12 H0 Z M12,0 L3,6 12,12 Z";
        private const string Next = "M0,0 L9,6 0,12 Z M10,0 H12 V12 H10 Z";
        private const string Play = "M0,0 L10,6 0,12 Z";
        private const string Pause = "M0,0 H4 V12 H0 Z M7,0 H11 V12 H7 Z";

        private readonly AnimationPlayer _player;
        private readonly Button _toggle;
        private readonly TextBlock _name;
        private readonly TextBlock _index;

        internal AnimationControls(AnimationPlayer player, Themes theme)
        {
            _player = player;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Bottom;
            MaxWidth = player.AnimationCount > 1 ? 282 : 218;
            Height = 38;
            Padding = new Thickness(2);
            CornerRadius = new CornerRadius(6);
            Background = new SolidColorBrush(Theme.Background(theme)) { Opacity = 0.94 };
            var ink = new SolidColorBrush(Theme.Foreground(theme));
            BorderBrush = new SolidColorBrush(ink.Color) { Opacity = 0.18 };
            BorderThickness = new Thickness(1);

            var row = new DockPanel();
            Child = row;
            if (player.AnimationCount > 1)
                row.Children.Add(CreateButton(ink, Key.J, Previous, "PreviousAnimation"));
            _toggle = CreateButton(ink, Key.K, Pause, "PauseAnimation");
            row.Children.Add(_toggle);
            if (player.AnimationCount > 1)
            {
                row.Children.Add(CreateButton(ink, Key.L, Next, "NextAnimation"));
                _index = new TextBlock
                {
                    Margin = new Thickness(0, 0, 10, 0),
                    Foreground = ink,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(_index, Dock.Right);
                row.Children.Add(_index);
            }
            _name = new TextBlock
            {
                Margin = new Thickness(8, 0, 8, 0),
                Foreground = ink,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            row.Children.Add(_name);
            UpdateName();
        }

        protected override Size MeasureOverride(Size constraint)
        {
            // Reserve the same space for every clip name, even in a narrow viewport.
            var size = base.MeasureOverride(constraint);
            return new Size(constraint.Width, size.Height);
        }

        private Button CreateButton(Brush ink, Key key, string icon, string label)
        {
            var button = new Button
            {
                Width = 32,
                Height = 32,
                Content = new Path { Fill = ink },
            };
            button.SetResourceReference(StyleProperty, ToolBar.ButtonStyleKey);
            SetAction(button, key, icon, label);
            button.Click += (sender, e) => HandleKey(key, false);
            return button;
        }

        private static void SetAction(Button button, Key key, string icon, string label)
        {
            string action = LocalizedText.Get(label);
            ((Path)button.Content).Data = Geometry.Parse(icon);
            button.ToolTip = action + " (" + key + ")";
            AutomationProperties.SetName(button, action);
            AutomationProperties.SetAcceleratorKey(button, key.ToString());
        }

        private void UpdateName()
        {
            string name = _player.ClipName;
            if (_index != null) _index.Text = (_player.ClipIndex + 1) + "/" + _player.AnimationCount;
            _name.Text = string.IsNullOrWhiteSpace(name)
                ? LocalizedText.Format("UnnamedAnimation", _player.ClipIndex + 1)
                : name.Replace('\r', ' ').Replace('\n', ' ');
            _name.ToolTip = _name.Text;
        }

        internal bool HandleKey(Key key, bool repeat)
        {
            if (_player.AnimationCount == 0) return false;
            if (key == Key.K)
            {
                if (repeat) return true;
                _player.SetPlaying(!_player.IsPlaying);
                if (_player.IsPlaying) SetAction(_toggle, key, Pause, "PauseAnimation");
                else SetAction(_toggle, key, Play, "PlayAnimation");
            }
            else if (_player.AnimationCount > 1 && (key == Key.J || key == Key.L))
            {
                _player.ChangeClip(key == Key.J ? -1 : 1);
                UpdateName();
            }
            else return false;

            return true;
        }
    }
}
