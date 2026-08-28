using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace _121GW
{
    public sealed class TrendChart : FrameworkElement
    {
        public static readonly DependencyProperty PointsProperty =
            DependencyProperty.Register(nameof(Points), typeof(IList<DataPoint>), typeof(TrendChart),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ShowTemperatureProperty =
            DependencyProperty.Register(nameof(ShowTemperature), typeof(bool), typeof(TrendChart),
                new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty UnitProperty =
            DependencyProperty.Register(nameof(Unit), typeof(string), typeof(TrendChart),
                new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

        public IList<DataPoint>? Points
        {
            get => (IList<DataPoint>?)GetValue(PointsProperty);
            set => SetValue(PointsProperty, value);
        }
        public bool ShowTemperature
        {
            get => (bool)GetValue(ShowTemperatureProperty);
            set => SetValue(ShowTemperatureProperty, value);
        }
        public string Unit
        {
            get => (string)GetValue(UnitProperty);
            set => SetValue(UnitProperty, value);
        }

        private double span = 1, startFrac;
        private Point? dragOrigin;
        private double dragStartFrac;

        public TrendChart()
        {
            ClipToBounds = true;
            Focusable = true;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (Points == null || Points.Count < 2) return;
            double factor = e.Delta > 0 ? 0.85 : 1.18;
            double old = span;
            double ns = Math.Min(1, Math.Max(0.04, old * factor));
            double center = startFrac + old / 2;
            span = ns;
            startFrac = Math.Min(Math.Max(0, center - ns / 2), Math.Max(0, 1 - ns));
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                span = 1; startFrac = 0; InvalidateVisual(); e.Handled = true; return;
            }
            dragOrigin = e.GetPosition(this);
            dragStartFrac = startFrac;
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragOrigin is not Point o || !IsMouseCaptured) return;
            var p = e.GetPosition(this);
            double vis = Math.Min(1, Math.Max(0.04, span));
            double delta = (p.X - o.X) / Math.Max(1, ActualWidth) * vis;
            startFrac = Math.Min(Math.Max(0, dragStartFrac - delta), Math.Max(0, 1 - vis));
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            dragOrigin = null;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var points = Points;
            var w = ActualWidth;
            var h = ActualHeight;
            if (w < 8 || h < 8) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

            var typeface = new Typeface("Consolas");
            var muted = new SolidColorBrush(Color.FromRgb(0x6C, 0x6C, 0x70));
            muted.Freeze();

            if (points == null || points.Count == 0)
            {
                var ft = FormText("No samples yet", 12, muted);
                dc.DrawText(ft, new Point((w - ft.Width) / 2, (h - ft.Height) / 2));
                return;
            }

            int n = points.Count;
            double visSpan = Math.Min(1, Math.Max(0.04, span));
            double maxStart = Math.Max(0, 1 - visSpan);
            double start = Math.Min(Math.Max(0, startFrac), maxStart);
            int last = n - 1;
            int i0 = Math.Min(last, Math.Max(0, (int)Math.Floor(start * last)));
            int i1 = Math.Min(last, Math.Max(i0, (int)Math.Ceiling((start + visSpan) * last)));
            var slice = new List<DataPoint>(i1 - i0 + 1);
            for (int i = i0; i <= i1; i++) slice.Add(points[i]);

            string yUnit = slice.AsEnumerable().Reverse().FirstOrDefault(p => !string.IsNullOrEmpty(p.PlotUnit))?.PlotUnit ?? Unit;
            var finite = slice.Select(p => p.PlotValue).Where(double.IsFinite).ToList();
            double? scaleMax = slice.Select(p => p.PlotFullScale).Where(v => double.IsFinite(v) && v > 0).DefaultIfEmpty().Max();
            if (scaleMax == 0) scaleMax = null;
            double? scaleMin = slice.Select(p => p.PlotLowerBound).Where(double.IsFinite).DefaultIfEmpty().Min();

            double yLo = scaleMin ?? finite.DefaultIfEmpty(0).Min();
            double yHi = scaleMax ?? finite.DefaultIfEmpty(1).Max();
            if (scaleMax == null)
            {
                double dMin = finite.DefaultIfEmpty(0).Min();
                double dMax = finite.DefaultIfEmpty(1).Max();
                double pad = dMin == dMax ? Math.Max(Math.Abs(dMin) * 0.05, 1e-9) : (dMax - dMin) * 0.05;
                yLo = dMin - pad;
                yHi = dMax + pad;
            }
            if (!double.IsFinite(yLo) || !double.IsFinite(yHi) || yHi <= yLo)
            {
                yLo = finite.DefaultIfEmpty(0).Min();
                yHi = Math.Max(yLo + 1, finite.DefaultIfEmpty(1).Max());
            }

            double padL = string.IsNullOrEmpty(yUnit) ? 44 : 64;
            double padB = 24;
            double plotW = Math.Max(1, w - padL);
            double plotH = Math.Max(1, h - padB);

            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x38, 0x6C, 0x6C, 0x70)), 1);
            gridPen.Freeze();
            for (int i = 0; i <= 4; i++)
            {
                double y = plotH * i / 4.0;
                dc.DrawLine(gridPen, new Point(padL, y), new Point(w, y));
            }

            if (slice.Count > 1)
            {
                var pts = new Point[slice.Count];
                for (int i = 0; i < slice.Count; i++)
                {
                    double value = double.IsFinite(slice[i].PlotValue) ? slice[i].PlotValue : yLo;
                    double t = Math.Min(1, Math.Max(0, (value - yLo) / (yHi - yLo)));
                    double x = padL + i / (double)(slice.Count - 1) * plotW;
                    double y = plotH - t * plotH * 0.92 - plotH * 0.04;
                    pts[i] = new Point(x, y);
                }
                var fill = new StreamGeometry();
                using (var ctx = fill.Open())
                {
                    ctx.BeginFigure(new Point(pts[0].X, plotH), true, true);
                    foreach (var pt in pts) ctx.LineTo(pt, true, false);
                    ctx.LineTo(new Point(pts[^1].X, plotH), true, false);
                }
                fill.Freeze();
                var fillBrush = new SolidColorBrush(Color.FromArgb(0x24, 0x00, 0x7A, 0xFF));
                fillBrush.Freeze();
                dc.DrawGeometry(fillBrush, null, fill);

                var line = new StreamGeometry();
                using (var ctx = line.Open())
                {
                    ctx.BeginFigure(pts[0], false, false);
                    for (int i = 1; i < pts.Length; i++) ctx.LineTo(pts[i], true, true);
                }
                line.Freeze();
                var linePen = new Pen(Theme.Accent, 2) { LineJoin = PenLineJoin.Round };
                linePen.Freeze();
                dc.DrawGeometry(null, linePen, line);

                if (ShowTemperature)
                {
                    var temps = new List<Point>();
                    var rawTemps = new List<double>();
                    string tempUnit = "°C";
                    for (int i = 0; i < slice.Count; i++)
                    {
                        if (slice[i].TemperatureValue is double tv && double.IsFinite(tv))
                        {
                            rawTemps.Add(tv);
                            tempUnit = slice[i].TemperatureUnit ?? "°C";
                        }
                    }
                    if (rawTemps.Count > 0)
                    {
                        double measuredMin = rawTemps.Min(), measuredMax = rawTemps.Max();
                        double tLo = Math.Min(tempUnit == "°F" ? 0 : -20, measuredMin);
                        double tHi = Math.Max(tempUnit == "°F" ? 212 : 100, measuredMax);
                        for (int i = 0; i < slice.Count; i++)
                        {
                            if (slice[i].TemperatureValue is not double tv || !double.IsFinite(tv)) continue;
                            double norm = Math.Min(1, Math.Max(0, (tv - tLo) / Math.Max(1e-9, tHi - tLo)));
                            double x = padL + i / (double)Math.Max(1, slice.Count - 1) * plotW;
                            double y = plotH - norm * plotH * 0.92 - plotH * 0.04;
                            temps.Add(new Point(x, y));
                        }
                        if (temps.Count > 1)
                        {
                            var tg = new StreamGeometry();
                            using (var ctx = tg.Open())
                            {
                                ctx.BeginFigure(temps[0], false, false);
                                for (int i = 1; i < temps.Count; i++) ctx.LineTo(temps[i], true, true);
                            }
                            tg.Freeze();
                            var dash = new Pen(Theme.Orange, 1.5) { DashStyle = new DashStyle(new double[] { 5, 3 }, 0) };
                            dash.Freeze();
                            dc.DrawGeometry(null, dash, tg);
                        }
                    }
                }
            }

            void DrawLabel(string text, Point origin, Brush brush, double size = 10)
            {
                var ft = FormText(text, size, brush);
                dc.DrawText(ft, origin);
            }

            DrawLabel(yUnit, new Point(4, 2), Brushes.Black, 11);
            DrawLabel(FmtY(yHi), new Point(4, 16), muted, 9);
            DrawLabel(FmtY((yHi + yLo) / 2), new Point(4, plotH / 2 - 6), muted, 9);
            DrawLabel(FmtY(yLo), new Point(4, plotH - 14), muted, 9);

            for (int k = 0; k < 5; k++)
            {
                int sample = i0 + Math.Max(1, i1 - i0) * k / 4;
                var ft = FormText(sample.ToString(), 9, muted);
                double x = padL + plotW * k / 4.0 - ft.Width / 2;
                dc.DrawText(ft, new Point(x, plotH + 4));
            }
        }

        private static FormattedText FormText(string text, double size, Brush brush) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Consolas"), size, brush, 1.25);

        private static string FmtY(double v)
        {
            if (Math.Abs(v) >= 1000 || (Math.Abs(v) > 0 && Math.Abs(v) < 0.01))
                return v.ToString("G4", CultureInfo.InvariantCulture);
            return v.ToString("G5", CultureInfo.InvariantCulture);
        }
    }
}
