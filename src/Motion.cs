using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Cobalt
{
    internal static class Motion
    {
        // Windows Settings › Accessibility › Visual effects › Animation effects
        internal static bool Allowed { get { return SystemParameters.ClientAreaAnimation; } }

        internal static double Clamp(double t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
        internal static double Out(double t) { t = 1 - Clamp(t); return 1 - t * t * t; }
        internal static double InOut(double t) { t = Clamp(t); return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2; }
        internal static double Mix(double a, double b, double t) { return a + (b - a) * t; }

        static DoubleAnimation To(double from, double to, double seconds)
        {
            return new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(seconds))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        }

        // New content fades in and rises into place.
        internal static void Rise(UIElement el, double distance, double seconds)
        {
            el.BeginAnimation(UIElement.OpacityProperty, To(0, 1, seconds));
            if (distance <= 0) return;
            var move = new TranslateTransform();
            el.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, To(distance, 0, seconds));
        }

        internal static void Grow(UIElement el, double from, double seconds)
        {
            var scale = new ScaleTransform(from, from);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = scale;
            el.BeginAnimation(UIElement.OpacityProperty, To(0, 1, seconds));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, To(from, 1, seconds));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, To(from, 1, seconds));
        }

        internal static void FadeOut(UIElement el, double seconds, Action after)
        {
            var fade = To(el.Opacity, 0, seconds);
            fade.Completed += delegate { after(); };
            el.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        // The small accent bar next to the selected navigation item slides to the new one.
        internal static void Glide(FrameworkElement bar, FrameworkElement item, bool vertical, double seconds)
        {
            var area = VisualTreeHelper.GetParent(bar) as UIElement;
            if (area == null || item == null || item.ActualHeight < 1 || !item.IsVisible) return;
            Point at = item.TranslatePoint(new Point(0, 0), area);
            double to = vertical ? at.Y + (item.ActualHeight - bar.Height) / 2 : at.X + (item.ActualWidth - bar.Width) / 2;
            var move = bar.RenderTransform as TranslateTransform;
            bool first = move == null || move.IsFrozen;
            if (first) bar.RenderTransform = move = new TranslateTransform();
            var axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
            double from = vertical ? move.Y : move.X;
            bar.Visibility = Visibility.Visible;
            if (first || seconds <= 0) { move.BeginAnimation(axis, null); move.SetValue(axis, to); }
            else if (Math.Abs(from - to) > 0.1) move.BeginAnimation(axis, To(from, to, seconds));
        }
    }

    // Setup opens with the Cobalt mark: single frames run into the play triangle, then the mark moves to its place on the page.
    internal sealed class OpeningMark : FrameworkElement
    {
        internal const double Length = 4.5, PageFrom = 3.5;
        const int Frames = 6;
        internal Rect Home;
        internal Brush Tile = Brushes.RoyalBlue;
        internal double Time;

        static readonly Geometry Shape = Geometry.Parse("M56,0 H200 A56,56 0 0 1 256,56 V200 A56,56 0 0 1 200,256 H56 A56,56 0 0 1 0,200 V56 A56,56 0 0 1 56,0 Z");
        static readonly Geometry Play = Geometry.Parse("M134,72 L212,128 L134,184 Z");
        // left edge, width, height and opacity of a frame: outside, first bar, second bar, behind the triangle
        static readonly double[][] Stops = { new[] { -34.0, 24, 52, 0 }, new[] { 46.0, 30, 72, 0.35 }, new[] { 82.0, 32, 92, 0.6 }, new[] { 132.0, 26, 100, 0 } };

        internal static double HintOpacity(double t) { return Math.Min(Motion.Clamp((t - 0.48) / 0.47), 1 - Motion.Clamp((t - 2.85) / 0.65)); }

        protected override void OnRender(DrawingContext dc)
        {
            if (Home.Width < 1) return;
            double t = Time, go = Motion.InOut((t - 2.15) / 1.86);
            double size = Motion.Mix(144 * Motion.Mix(0.86, 1, Motion.Out(t / 0.85)), Home.Width, go);
            double x = Motion.Mix(ActualWidth / 2, Home.X + Home.Width / 2, go), y = Motion.Mix(ActualHeight / 2, Home.Y + Home.Height / 2, go);
            double run = Frames * Motion.InOut((t - 0.48) / 1.77);
            dc.PushOpacity(Motion.Clamp(t / 0.35));
            dc.PushTransform(new MatrixTransform(size / 256, 0, 0, size / 256, x - size / 2, y - size / 2));
            dc.DrawGeometry(Tile, null, Shape);
            dc.PushClip(Shape);
            for (int i = 0; i < Frames; i++)
            {
                double at = run - i;           // 0 outside, 1 first bar, 2 second bar, 3 behind the triangle
                if (at <= 0 || at >= 3) continue;
                double[] a = Stops[(int)at], b = Stops[(int)at + 1];
                double f = at - (int)at, h = Motion.Mix(a[2], b[2], f);
                var ink = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * Motion.Mix(a[3], b[3], f)), 255, 255, 255));
                dc.DrawRoundedRectangle(ink, null, new Rect(Motion.Mix(a[0], b[0], f), 128 - h / 2, Motion.Mix(a[1], b[1], f), h), 4, 4);
            }
            dc.Pop();
            double beat = run > 2 ? 0.045 * Math.Sin(Math.PI * (run - Math.Floor(run))) : 0;
            dc.PushTransform(new ScaleTransform(1 + beat, 1 + beat, 160, 128));
            dc.DrawGeometry(Brushes.White, null, Play);
            dc.Pop(); dc.Pop(); dc.Pop();
        }
    }

    // Confetti over the whole screen after an install or update. Clicks go through it.
    internal sealed class Confetti : FrameworkElement
    {
        struct Piece { public double X, Y, Vx, Vy, Delay, Life, Angle, Spin, Size; public int Ink; public bool Dot; }
        const double Gravity = 900, Drag = 1.5, Fall = Gravity / Drag;
        internal const double Length = 3.4;
        static readonly Brush[] Inks = MakeInks("#1E5EFF", "#4FB3FF", "#FF5C8A", "#FFC83D", "#3DD6A0", "#A06BFF");
        Piece[] _pieces;
        internal double Time;
        internal int Drawn;

        static Brush[] MakeInks(params string[] colors)
        {
            var list = new List<Brush>();
            foreach (string c in colors) list.Add(Themes.Solid(c));
            return list.ToArray();
        }

        internal void Prepare(double width, double height, int seed)
        {
            var r = new Random(seed);
            Func<double, double, double> pick = (a, b) => a + (b - a) * r.NextDouble();
            _pieces = new Piece[300];
            for (int i = 0; i < _pieces.Length; i++)
            {
                var p = new Piece { Life = pick(2.4, 3.1), Angle = pick(0, 360), Spin = pick(-540, 540), Size = pick(7, 13), Ink = r.Next(Inks.Length), Dot = r.NextDouble() < 0.3 };
                if (i % 30 < 19)
                {
                    bool left = i % 2 == 0;
                    double angle = pick(48, 82) * Math.PI / 180, speed = height * pick(0.9, 2.3);
                    p.X = left ? -8 : width + 8; p.Y = height + 8;
                    p.Vx = Math.Cos(angle) * speed * (left ? 1 : -1); p.Vy = -Math.Sin(angle) * speed;
                    p.Delay = pick(0, 0.12);
                }
                else { p.X = pick(0, width); p.Y = pick(-height * 0.25, -12); p.Vx = pick(-60, 60); p.Vy = pick(60, 320); p.Delay = pick(0, 0.3); }
                _pieces[i] = p;
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_pieces == null) return;
            Drawn++;
            foreach (Piece p in _pieces)
            {
                double age = Time - p.Delay;
                if (age < 0 || age > p.Life) continue;
                double e = (1 - Math.Exp(-Drag * age)) / Drag;
                double x = p.X + p.Vx * e, y = p.Y + Fall * age + (p.Vy - Fall) * e;
                if (y < -20 || y > ActualHeight + 20) continue;
                double alpha = Motion.Clamp((p.Life - age) / 0.5);
                if (alpha < 1) dc.PushOpacity(alpha);
                if (p.Dot) dc.DrawEllipse(Inks[p.Ink], null, new Point(x, y), p.Size * 0.36, p.Size * 0.36);
                else
                {
                    double turn = (p.Angle + p.Spin * age) * Math.PI / 180, h = p.Size * (0.35 + 0.65 * Math.Abs(Math.Cos(3 * age + p.Angle * Math.PI / 180)));
                    double c = Math.Cos(turn), s = Math.Sin(turn);
                    dc.PushTransform(new MatrixTransform(c, s, -s, c, x, y));
                    dc.DrawRectangle(Inks[p.Ink], null, new Rect(-p.Size / 2, -h / 2, p.Size, h));
                    dc.Pop();
                }
                if (alpha < 1) dc.Pop();
            }
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);

        internal static void Show(Window over)
        {
            if (!Motion.Allowed || SystemParameters.HighContrast) return;
            var source = PresentationSource.FromVisual(over);
            if (source == null) return;
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(over).Handle).Bounds;
            Matrix toUnits = source.CompositionTarget.TransformFromDevice;
            Point from = toUnits.Transform(new Point(screen.Left, screen.Top)), to = toUnits.Transform(new Point(screen.Right, screen.Bottom));
            Play(over, new Rect(from, to), null);
        }

        internal static void Play(Window over, Rect area, Action<int> done)
        {
            var layer = new Confetti { IsHitTestVisible = false };
            layer.Prepare(area.Width, area.Height, Environment.TickCount);
            var w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, IsHitTestVisible = false, Title = "",
                WindowStartupLocation = WindowStartupLocation.Manual, Left = area.Left, Top = area.Top, Width = area.Width, Height = area.Height, Content = layer };
            if (over != null) w.Owner = over;
            // click-through, never activated, not in Alt+Tab
            w.SourceInitialized += delegate { IntPtr h = new WindowInteropHelper(w).Handle; SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000); };
            var clock = Stopwatch.StartNew();
            EventHandler tick = null;
            tick = delegate
            {
                layer.Time = clock.Elapsed.TotalSeconds;
                if (layer.Time < Length) { layer.InvalidateVisual(); return; }
                CompositionTarget.Rendering -= tick;
                w.Close();
                if (done != null) done(layer.Drawn);
            };
            w.Closed += delegate { CompositionTarget.Rendering -= tick; };
            w.Show();
            clock.Restart();
            CompositionTarget.Rendering += tick;
        }
    }
}
