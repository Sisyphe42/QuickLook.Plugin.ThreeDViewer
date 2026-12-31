using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Assimp;
using WpfVector3D = System.Windows.Media.Media3D.Vector3D;
using WpfQuaternion = System.Windows.Media.Media3D.Quaternion;
using AiQuaternion = Assimp.Quaternion;
using AiVector3D = Assimp.Vector3D;

namespace QuickLook.Plugin.ThreeDViewer
{
    /// <summary>
    /// Drives Assimp node animations on the WPF visual tree.
    ///
    /// Verified contract (AssimpNet 5.0.0-beta1):
    ///   Animation.DurationInTicks / TicksPerSecond / NodeAnimationChannels
    ///   NodeAnimationChannel.NodeName / PositionKeys / RotationKeys / ScalingKeys
    ///   VectorKey.Time(double) + Value(Vector3D); QuaternionKey.Value(Quaternion W/X/Y/Z)
    /// Uses CompositionTarget.Rendering (once per frame) rather than a DispatcherTimer
    /// so playback stays smooth and stops automatically when the control unloads.
    /// </summary>
    internal sealed class AnimationPlayer : IDisposable
    {
        private readonly List<Clip> _clips = new List<Clip>();
        private bool _disposed;
        private double _timeTicks;
        private int _lastTick;

        internal bool IsPlaying { get; private set; }
        internal int AnimationCount => _clips.Count;
        internal int ClipIndex { get; private set; }
        private Clip Current => _clips[ClipIndex];
        internal string ClipName => Current.Name;

        private sealed class Clip
        {
            internal string Name;
            internal double TicksPerSecond;
            internal double Duration;
            internal readonly List<ChannelBinding> Channels = new List<ChannelBinding>();
        }

        private sealed class ChannelBinding
        {
            internal ModelVisual3D Visual;
            internal Matrix3D Rest;
            internal NodeAnimationChannel Channel;
        }

        internal AnimationPlayer(BuiltScene built, Scene scene)
        {
            foreach (Animation animation in scene.Animations)
            {
                if (!animation.HasNodeAnimations) continue;
                double rate = animation.TicksPerSecond > 0 ? animation.TicksPerSecond : 25;
                var clip = new Clip
                {
                    Name = animation.Name,
                    TicksPerSecond = rate,
                    Duration = animation.DurationInTicks > 0 ? animation.DurationInTicks : rate,
                };
                foreach (NodeAnimationChannel ch in animation.NodeAnimationChannels)
                {
                    if (string.IsNullOrEmpty(ch.NodeName) ||
                        !built.Nodes.TryGetValue(ch.NodeName, out var visual) ||
                        !built.RestTransforms.TryGetValue(ch.NodeName, out var rest))
                        continue;
                    clip.Channels.Add(new ChannelBinding { Visual = visual, Rest = rest, Channel = ch });
                }
                if (clip.Channels.Count > 0) _clips.Add(clip);
            }

            if (_clips.Count == 0) return;
            ApplyPose();
            SetPlaying(true);
        }

        internal void SetPlaying(bool playing)
        {
            if (_disposed || _clips.Count == 0 || playing == IsPlaying) return;
            if (playing)
            {
                _lastTick = Environment.TickCount;
                CompositionTarget.Rendering += OnRendering;
            }
            else
                CompositionTarget.Rendering -= OnRendering;
            IsPlaying = playing;
        }

        internal void ChangeClip(int step)
        {
            if (_disposed || _clips.Count < 2) return;
            // The next clip may animate a different set of nodes.
            foreach (ChannelBinding binding in Current.Channels)
                binding.Visual.Transform = new MatrixTransform3D(binding.Rest);
            ClipIndex = (ClipIndex + step + _clips.Count) % _clips.Count;
            _timeTicks = 0;
            _lastTick = Environment.TickCount;
            ApplyPose();
        }

        private void OnRendering(object sender, EventArgs e)
        {
            if (!IsPlaying) return;
            int now = Environment.TickCount;
            double dt = unchecked(now - _lastTick) / 1000.0;
            _lastTick = now;
            if (dt < 0 || dt > 0.25) dt = 1.0 / 60.0; // clamp after stalls / first frame
            _timeTicks = (_timeTicks + dt * Current.TicksPerSecond) % Current.Duration;
            ApplyPose();
        }

        private void ApplyPose()
        {
            double timeTicks = _timeTicks;
            foreach (ChannelBinding b in Current.Channels)
            {
                var m = b.Rest;
                WpfVector3D pos = new WpfVector3D(m.OffsetX, m.OffsetY, m.OffsetZ);
                WpfVector3D scale = ExtractScale(ref m);
                Matrix3D rot = ExtractRotation(ref m);

                AiVector3D p;
                if (TryVector(b.Channel.PositionKeys, timeTicks, out p)) pos = new WpfVector3D(p.X, p.Y, p.Z);
                AiVector3D s;
                if (TryVector(b.Channel.ScalingKeys, timeTicks, out s)) scale = new WpfVector3D(s.X, s.Y, s.Z);

                AiQuaternion q;
                if (TryQuaternion(b.Channel.RotationKeys, timeTicks, out q))
                {
                    var rq = new WpfQuaternion(q.X, q.Y, q.Z, q.W);
                    rq.Normalize();
                    var rm = Matrix3D.Identity;
                    rm.Rotate(rq);
                    rot = rm;
                }

                // Compose: Scale * Rotation * Translation (row-vector convention).
                var compose = new Matrix3D(
                    rot.M11 * scale.X, rot.M12 * scale.X, rot.M13 * scale.X, 0,
                    rot.M21 * scale.Y, rot.M22 * scale.Y, rot.M23 * scale.Y, 0,
                    rot.M31 * scale.Z, rot.M32 * scale.Z, rot.M33 * scale.Z, 0,
                    pos.X, pos.Y, pos.Z, 1);
                b.Visual.Transform = new MatrixTransform3D(compose);
            }
        }

        private static WpfVector3D ExtractScale(ref Matrix3D m)
        {
            double sx = Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12 + m.M13 * m.M13);
            double sy = Math.Sqrt(m.M21 * m.M21 + m.M22 * m.M22 + m.M23 * m.M23);
            double sz = Math.Sqrt(m.M31 * m.M31 + m.M32 * m.M32 + m.M33 * m.M33);
            if (sx < 1e-6) sx = 1; if (sy < 1e-6) sy = 1; if (sz < 1e-6) sz = 1;
            return new WpfVector3D(sx, sy, sz);
        }

        private static Matrix3D ExtractRotation(ref Matrix3D m)
        {
            double sx = Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12 + m.M13 * m.M13);
            double sy = Math.Sqrt(m.M21 * m.M21 + m.M22 * m.M22 + m.M23 * m.M23);
            double sz = Math.Sqrt(m.M31 * m.M31 + m.M32 * m.M32 + m.M33 * m.M33);
            if (sx < 1e-6) sx = 1; if (sy < 1e-6) sy = 1; if (sz < 1e-6) sz = 1;
            var r = new Matrix3D(
                m.M11 / sx, m.M12 / sx, m.M13 / sx, 0,
                m.M21 / sy, m.M22 / sy, m.M23 / sy, 0,
                m.M31 / sz, m.M32 / sz, m.M33 / sz, 0,
                0, 0, 0, 1);
            if (r.HasInverse) return r;
            return Matrix3D.Identity;
        }

        private static bool TryVector(List<VectorKey> keys, double time, out AiVector3D value)
        {
            value = new AiVector3D();
            if (keys == null || keys.Count == 0) return false;
            if (time <= keys[0].Time) { value = ToVector(keys[0].Value); return true; }
            if (time >= keys[keys.Count - 1].Time) { value = ToVector(keys[keys.Count - 1].Value); return true; }
            int lo = 0, hi = keys.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (keys[mid].Time <= time) lo = mid; else hi = mid;
            }
            VectorKey a = keys[lo], b = keys[hi];
            double span = b.Time - a.Time;
            float t = span > 0 ? (float)((time - a.Time) / span) : 0f;
            AiVector3D va = ToVector(a.Value), vb = ToVector(b.Value);
            value = va + (vb - va) * t;
            return true;
        }

        private static bool TryQuaternion(List<QuaternionKey> keys, double time, out AiQuaternion value)
        {
            value = new AiQuaternion();
            if (keys == null || keys.Count == 0) return false;
            if (time <= keys[0].Time) { value = keys[0].Value; return true; }
            if (time >= keys[keys.Count - 1].Time) { value = keys[keys.Count - 1].Value; return true; }
            int lo = 0, hi = keys.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (keys[mid].Time <= time) lo = mid; else hi = mid;
            }
            QuaternionKey a = keys[lo], b = keys[hi];
            double span = b.Time - a.Time;
            float t = span > 0 ? (float)((time - a.Time) / span) : 0f;
            value = AiQuaternion.Slerp(a.Value, b.Value, t);
            return true;
        }

        private static AiVector3D ToVector(AiVector3D v) { return new AiVector3D(v.X, v.Y, v.Z); }

        public void Dispose()
        {
            if (_disposed) return;
            SetPlaying(false);
            _disposed = true;
            _clips.Clear();
        }
    }
}
