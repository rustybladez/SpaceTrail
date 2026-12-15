using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceTrail.Core;

namespace SpaceTrail.Controls
{
    /// <summary>
    /// The "trail": free space over time drawn as a glowing line, with snapshots as markers.
    /// Hover to read exact values.
    /// </summary>
    public sealed class TimelineChart : FrameworkElement
    {
        public sealed class Marker
        {
            public DateTime TimeUtc;
            public long Free;
            public bool IsTripwire;
        }

        private List<Sample> _samples = new();
        private List<Marker> _markers = new();
        private DateTime _fromUtc = DateTime.UtcNow.AddDays(-1);
        private DateTime _toUtc = DateTime.UtcNow;
        private Point? _mouse;

        private static readonly Brush TextBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0x93, 0xB8)));
        private static readonly Brush LabelBg = Frozen(new SolidColorBrush(Color.FromArgb(0xEE, 0x1A, 0x22, 0x46)));
        private static readonly Pen GridPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0x26, 0x30, 0x63)), 1));
        private static readonly Pen GlowPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x4F, 0xD1, 0xFF)), 7) { LineJoin = PenLineJoin.Round });
        private static readonly Pen LinePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x4F, 0xD1, 0xFF)), 2) { LineJoin = PenLineJoin.Round });
        private static readonly Pen CrossPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x88, 0xE6, 0xEB, 0xFF)), 1) { DashStyle = DashStyles.Dash });
        private static readonly Brush SnapBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x9B, 0x7B, 0xFF)));
        private static readonly Brush TripBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47)));
        private static readonly Brush DotBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xE6, 0xEB, 0xFF)));
        private static readonly Brush AreaBrush = Frozen(new LinearGradientBrush(
            Color.FromArgb(0x55, 0x4F, 0xD1, 0xFF), Color.FromArgb(0x00, 0x4F, 0xD1, 0xFF), 90));

        private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

        public TimelineChart()
        {
            ClipToBounds = true;
            Cursor = Cursors.Cross;
        }

        public void SetData(IEnumerable<Sample> samples, IEnumerable<Marker> markers, DateTime fromUtc, DateTime toUtc)
        {
            _samples = samples.OrderBy(s => s.TimeUtc).ToList();
            _markers = markers.ToList();
            _fromUtc = fromUtc;
            _toUtc = toUtc > fromUtc ? toUtc : fromUtc.AddMinutes(1);
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e) { _mouse = e.GetPosition(this); InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { _mouse = null; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // hit-testable
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            const double left = 62, right = 14, top = 12, bottom = 26;
            var plot = new Rect(left, top, Math.Max(10, w - left - right), Math.Max(10, h - top - bottom));

            if (_samples.Count < 2)
            {
                var t = Text("Collecting the first readings... The trail appears after a few minutes.", 13, TextBrush, dpi);
                dc.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
                return;
            }

            double minGb = _samples.Min(s => Format.ToGB(s.Free));
            double maxGb = _samples.Max(s => Format.ToGB(s.Free));
            foreach (var m in _markers) { minGb = Math.Min(minGb, Format.ToGB(m.Free)); maxGb = Math.Max(maxGb, Format.ToGB(m.Free)); }
            double span = Math.Max(0.5, maxGb - minGb);
            minGb = Math.Max(0, minGb - span * 0.15);
            maxGb += span * 0.15;

            double X(DateTime t) => plot.Left + (t - _fromUtc).TotalSeconds / (_toUtc - _fromUtc).TotalSeconds * plot.Width;
            double Y(long free) => plot.Bottom - (Format.ToGB(free) - minGb) / (maxGb - minGb) * plot.Height;

            // Horizontal grid with GB labels
            for (int i = 0; i <= 4; i++)
            {
                double gb = minGb + (maxGb - minGb) * i / 4;
                double y = plot.Bottom - plot.Height * i / 4;
                dc.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                var t = Text(gb.ToString(maxGb - minGb < 3 ? "0.0" : "0", CultureInfo.CurrentCulture) + " GB", 11, TextBrush, dpi);
                dc.DrawText(t, new Point(plot.Left - t.Width - 8, y - t.Height / 2));
            }

            // Time labels
            var range = _toUtc - _fromUtc;
            string fmt = range.TotalHours <= 36 ? "HH:mm" : "MMM d";
            for (int i = 0; i <= 4; i++)
            {
                var tm = _fromUtc + TimeSpan.FromTicks(range.Ticks * i / 4);
                var t = Text(tm.ToLocalTime().ToString(fmt, CultureInfo.CurrentCulture), 11, TextBrush, dpi);
                double x = plot.Left + plot.Width * i / 4 - t.Width / 2;
                x = Math.Clamp(x, plot.Left - 10, plot.Right - t.Width);
                dc.DrawText(t, new Point(x, plot.Bottom + 6));
            }

            // Downsample to roughly one point per pixel
            var pts = Downsample(_samples, (int)plot.Width).Select(s => new Point(X(s.TimeUtc), Y(s.Free))).ToList();

            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(pts[0], false, false);
                g.PolyLineTo(pts.Skip(1).ToList(), true, true);
            }
            line.Freeze();

            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(pts[0].X, plot.Bottom), true, true);
                g.LineTo(pts[0], false, false);
                g.PolyLineTo(pts.Skip(1).ToList(), false, true);
                g.LineTo(new Point(pts[^1].X, plot.Bottom), false, false);
            }
            area.Freeze();

            dc.PushClip(new RectangleGeometry(plot));
            dc.DrawGeometry(AreaBrush, null, area);
            dc.DrawGeometry(null, GlowPen, line);
            dc.DrawGeometry(null, LinePen, line);

            // Snapshot markers ("waypoints")
            foreach (var m in _markers)
            {
                var p = new Point(X(m.TimeUtc), Y(m.Free));
                dc.DrawEllipse(m.IsTripwire ? TripBrush : SnapBrush, new Pen(Brushes.Black, 1.5), p, 5.5, 5.5);
            }
            // Current position: the craft at the head of the trail
            dc.DrawEllipse(DotBrush, null, pts[^1], 3.5, 3.5);
            dc.Pop();

            // Hover readout
            if (_mouse is Point mp && plot.Contains(mp))
            {
                var near = _samples.OrderBy(s => Math.Abs(X(s.TimeUtc) - mp.X)).First();
                var p = new Point(X(near.TimeUtc), Y(near.Free));
                dc.DrawLine(CrossPen, new Point(p.X, plot.Top), new Point(p.X, plot.Bottom));
                dc.DrawEllipse(DotBrush, null, p, 4, 4);
                var t = Text($"{Format.Bytes(near.Free)} free\n{near.TimeUtc.ToLocalTime():ddd HH:mm}", 12, Brushes.White, dpi);
                double bx = p.X + 12 + t.Width + 16 > plot.Right ? p.X - t.Width - 28 : p.X + 12;
                var box = new Rect(bx, Math.Max(plot.Top, p.Y - t.Height - 18), t.Width + 16, t.Height + 10);
                dc.DrawRoundedRectangle(LabelBg, new Pen(SnapBrush, 1), box, 6, 6);
                dc.DrawText(t, new Point(box.X + 8, box.Y + 5));
            }
        }

        private static IEnumerable<Sample> Downsample(List<Sample> s, int buckets)
        {
            if (s.Count <= buckets * 2 || buckets < 2) return s;
            int per = (int)Math.Ceiling(s.Count / (double)buckets);
            var outList = new List<Sample>();
            for (int i = 0; i < s.Count; i += per)
            {
                // Keep the lowest point in each bucket so drops are never smoothed away.
                var chunk = s.Skip(i).Take(per);
                outList.Add(chunk.OrderBy(x => x.Free).First());
            }
            outList.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
            if (outList[^1] != s[^1]) outList.Add(s[^1]);
            return outList;
        }

        private static FormattedText Text(string s, double size, Brush brush, double dpi) =>
            new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                size, brush, dpi);
    }
}
