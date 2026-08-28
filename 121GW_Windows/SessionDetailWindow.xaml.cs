using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace _121GW
{
    public partial class SessionDetailWindow : Window
    {
        private readonly MeasurementSession session;
        private readonly SessionStore store;
        private bool showTemperature = true;
        private bool editing;

        public SessionDetailWindow(MeasurementSession session, SessionStore store)
        {
            this.session = session;
            this.store = store;
            InitializeComponent();
            Title = session.Name;
            Chart.Points = session.Points;
            Chart.Unit = session.GraphUnit;
            Chart.ShowTemperature = true;
            NotesView.Text = string.IsNullOrEmpty(session.Notes) ? "No notes" : session.Notes;
            NotesView.Foreground = string.IsNullOrEmpty(session.Notes) ? Brushes.Gray : Brushes.Black;

            if (session.Points.Any(p => p.TemperatureValue is double t && double.IsFinite(t)))
            {
                TempToggle.Visibility = Visibility.Visible;
                UpdateTempLabel();
            }

            AddStat("Samples", session.Points.Count.ToString());
            AddStat("Duration", FormatDuration(session.Duration.TotalSeconds));
            string u = session.GraphUnit;
            if (session.MinValue is double mn) AddStat("Min", $"{mn:G5} {u}".Trim());
            if (session.MaxValue is double mx) AddStat("Max", $"{mx:G5} {u}".Trim());
            if (session.Average is double avg) AddStat("Average", $"{avg:G5} {u}".Trim());
            if (session.PeakToPeak is double pp) AddStat("Peak-Peak", $"{pp:G5} {u}".Trim());
        }

        private void AddStat(string title, string value)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = Brushes.Gray });
            panel.Children.Add(new TextBlock { Text = value, FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.Medium });
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Child = panel,
                Margin = new Thickness(4)
            };
            StatsGrid.Children.Add(border);
        }

        private static string FormatDuration(double t)
        {
            if (t < 60) return $"{t:0.0}s";
            if (t < 3600) return $"{t / 60:0.0} min";
            return $"{t / 3600:0.0} h";
        }

        private void TempToggle_Click(object sender, RoutedEventArgs e)
        {
            showTemperature = !showTemperature;
            Chart.ShowTemperature = showTemperature;
            UpdateTempLabel();
        }

        private void UpdateTempLabel()
        {
            string u = session.Points.Select(p => p.TemperatureUnit).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "°C";
            TempToggle.Content = showTemperature ? $"Temperature monitoring: {u}" : "Temperature monitoring: hidden";
            TempToggle.Foreground = showTemperature ? Theme.Orange : Brushes.Gray;
        }

        private void EditNotes_Click(object sender, RoutedEventArgs e)
        {
            if (!editing)
            {
                NotesEdit.Text = session.Notes;
                NotesEdit.Visibility = Visibility.Visible;
                NotesView.Visibility = Visibility.Collapsed;
                EditNotes.Content = "Done";
                editing = true;
            }
            else
            {
                store.UpdateNotes(session, NotesEdit.Text ?? "");
                NotesView.Text = string.IsNullOrEmpty(session.Notes) ? "No notes" : session.Notes;
                NotesView.Foreground = string.IsNullOrEmpty(session.Notes) ? Brushes.Gray : Brushes.Black;
                NotesEdit.Visibility = Visibility.Collapsed;
                NotesView.Visibility = Visibility.Visible;
                EditNotes.Content = "Edit";
                editing = false;
            }
        }

        private void Csv_Click(object sender, RoutedEventArgs e)
        {
            var path = store.ExportCsv(session);
            if (path == null) return;
            MessageBox.Show("Saved:\n" + path, "CSV");
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }

        private void Graph_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int width = 900, height = 520;
                var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                    var values = session.Points.Select(p => p.PlotValue).Where(double.IsFinite).ToList();
                    if (values.Count < 2) return;
                    double? full = session.Points.Select(p => p.PlotFullScale).Where(v => double.IsFinite(v) && v > 0).DefaultIfEmpty().Max();
                    if (full == 0) full = null;
                    double minV = session.Points.Select(p => p.PlotLowerBound).Where(double.IsFinite).DefaultIfEmpty(values.Min()).Min();
                    double maxV = full ?? values.Max();
                    if (full == null)
                    {
                        double pad = Math.Max((values.Max() - values.Min()) * 0.05, 1e-9);
                        minV = values.Min() - pad;
                        maxV = values.Max() + pad;
                    }
                    if (!double.IsFinite(minV) || !double.IsFinite(maxV) || maxV <= minV)
                    {
                        minV = values.Min();
                        maxV = Math.Max(minV + 1, values.Max());
                    }
                    double left = 90, right = 24, top = 34, bottom = 54;
                    double plotW = width - left - right;
                    double plotH = height - top - bottom;
                    var grid = new Pen(Brushes.LightGray, 1);
                    for (int i = 0; i <= 4; i++)
                    {
                        double y = top + plotH * i / 4;
                        dc.DrawLine(grid, new Point(left, y), new Point(width - right, y));
                    }
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        for (int i = 0; i < session.Points.Count; i++)
                        {
                            double v = double.IsFinite(session.Points[i].PlotValue) ? session.Points[i].PlotValue : minV;
                            double x = left + plotW * i / Math.Max(1, session.Points.Count - 1);
                            double y = top + plotH - (v - minV) / (maxV - minV) * plotH;
                            if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                            else ctx.LineTo(new Point(x, y), true, true);
                        }
                    }
                    dc.DrawGeometry(null, new Pen(Theme.Accent, 2.5), geo);
                    var type = new Typeface("Consolas");
                    for (int i = 0; i <= 4; i++)
                    {
                        double value = maxV - (maxV - minV) * i / 4.0;
                        var ft = new FormattedText($"{value:G5} {session.GraphUnit}".Trim(),
                            CultureInfo.InvariantCulture, FlowDirection.LeftToRight, type, 14, Brushes.Gray, 1.25);
                        dc.DrawText(ft, new Point(8, top + plotH * i / 4 - 9));
                    }
                    var title = new FormattedText($"{session.Name} · {session.GraphUnit}",
                        CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 18, Brushes.Black, 1.25);
                    dc.DrawText(title, new Point(left, 8));
                }
                rtb.Render(dv);
                string name = session.Name.Replace(' ', '_');
                string path = Path.Combine(Path.GetTempPath(), name + ".jpg");
                var enc = new JpegBitmapEncoder { QualityLevel = 90 };
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(path);
                enc.Save(fs);
                MessageBox.Show("Saved:\n" + path, "Graph");
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }
    }
}
