using System;
using System.Windows;
using System.Windows.Media;

namespace SpaceTrail.Controls
{
    /// <summary>A quiet starfield behind everything. Same stars every time (fixed seed).</summary>
    public sealed class Starfield : FrameworkElement
    {
        public Starfield()
        {
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            var bg = new RadialGradientBrush(Color.FromRgb(0x14, 0x19, 0x38), Color.FromRgb(0x0A, 0x0E, 0x1C))
            {
                Center = new Point(0.8, 0.1),
                GradientOrigin = new Point(0.8, 0.1),
                RadiusX = 0.9,
                RadiusY = 0.9
            };
            bg.Freeze();
            dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));

            var rnd = new Random(42);
            int count = (int)(w * h / 3500);
            for (int i = 0; i < count; i++)
            {
                double x = rnd.NextDouble() * w, y = rnd.NextDouble() * h;
                double r = rnd.NextDouble() < 0.92 ? 0.6 + rnd.NextDouble() * 0.5 : 1.2 + rnd.NextDouble() * 0.6;
                byte a = (byte)(40 + rnd.Next(110));
                var c = rnd.NextDouble() < 0.15 ? Color.FromArgb(a, 0x9B, 0xC8, 0xFF) : Color.FromArgb(a, 0xFF, 0xFF, 0xFF);
                var b = new SolidColorBrush(c);
                b.Freeze();
                dc.DrawEllipse(b, null, new Point(x, y), r, r);
            }
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            InvalidateVisual();
        }
    }
}
