using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace CaiDesktop
{
    internal enum VoiceStage { Off, Preparing, Listening, Transcribing, Thinking, Speaking, Unavailable }

    public sealed class VoiceMotion : FrameworkElement
    {
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(34) };
        readonly Stopwatch phase = new Stopwatch();
        VoiceStage stage;
        double target, level;

        public VoiceMotion()
        {
            IsHitTestVisible = false;
            clock.Tick += (s, e) =>
            {
                level += (target - level) * .32;
                InvalidateVisual();
            };
            IsVisibleChanged += (s, e) => UpdateClock();
            Unloaded += (s, e) => clock.Stop();
        }

        internal void SetStage(VoiceStage next)
        {
            if (stage != next)
            {
                stage = next;
                target = level = 0;
                phase.Restart();
            }
            UpdateClock();
            InvalidateVisual();
        }

        internal void SetLevel(int value)
        {
            target = Math.Sqrt(Math.Min(100, Math.Max(0, value)) / 100d);
            if (!clock.IsEnabled)
            {
                level = target;
                InvalidateVisual();
            }
        }

        void UpdateClock()
        {
            if (IsVisible && SystemParameters.ClientAreaAnimation &&
                stage != VoiceStage.Off && stage != VoiceStage.Unavailable)
                clock.Start();
            else clock.Stop();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (stage == VoiceStage.Off) return;
            var time = clock.IsEnabled ? phase.Elapsed.TotalSeconds : 0;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            var scale = Math.Min(ActualHeight / 52, ActualWidth / 70);
            dc.PushTransform(new ScaleTransform(scale, scale, center.X, center.Y));
            dc.DrawEllipse(Desk.Brush("SurfaceTint"), null, center, 27, 24);
            dc.DrawEllipse(null, new Pen(Desk.Brush("BorderSubtle"), 1), center, 22, 22);
            if (stage == VoiceStage.Preparing || stage == VoiceStage.Transcribing || stage == VoiceStage.Thinking)
            {
                var arc = new StreamGeometry();
                var theta = time * 5;
                using (var path = arc.Open())
                {
                    path.BeginFigure(AtAngle(center, theta), false, false);
                    path.ArcTo(AtAngle(center, theta + 1.95), new Size(22, 22), 0, false, SweepDirection.Clockwise, true, false);
                }
                var edge = new Pen(Desk.Brush("TextAccent"), 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, edge, arc);
            }
            for (var i = 0; i < 7; i++)
            {
                var envelope = 1 - Math.Abs(3 - i) * .16;
                var rhythm = .38 + .62 * Math.Abs(Math.Sin(time * 6 - i * .78));
                double height;
                switch (stage)
                {
                    case VoiceStage.Listening: height = 4 + envelope * rhythm * (9 + 24 * level); break;
                    case VoiceStage.Speaking: height = 4 + envelope * rhythm * 22; break;
                    case VoiceStage.Preparing:
                    case VoiceStage.Transcribing:
                    case VoiceStage.Thinking: height = 3 + envelope * rhythm * 6; break;
                    default: height = 3 + envelope * 3; break;
                }
                var brush = Desk.Brush(i == 3 ? "TextAccent" : "IconNeutral");
                dc.DrawRoundedRectangle(brush, null, new Rect(center.X + (i - 3) * 5.2 - 1.2, center.Y - height / 2, 2.4, height), 1.2, 1.2);
            }
            dc.Pop();
        }

        static Point AtAngle(Point center, double angle) =>
            new Point(center.X + 22 * Math.Cos(angle), center.Y + 22 * Math.Sin(angle));
    }
}
