using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace _121GW
{
    public partial class MainWindow : Window
    {
        private readonly BleManager ble = new();
        private readonly SessionStore store = new();
        private readonly AppSettings settings = new();
        private readonly ContinuityEngine continuity;
        private bool showTemperature = true;
        private double? lastSyncedBeepOhms;
        private MeterKey? pendingKey;
        private DispatcherTimer? longTimer;
        private bool longFired;
        private static readonly Brush LcdInk = new SolidColorBrush(Color.FromRgb(0x1F, 0x24, 0x1F));
        private static readonly Brush LcdDim = new SolidColorBrush(Color.FromArgb(0x47, 0x1F, 0x24, 0x1F));
        private static readonly Brush LcdBg = new SolidColorBrush(Color.FromRgb(0xB8, 0xC7, 0xB2));

        public MainWindow()
        {
            continuity = new ContinuityEngine(settings);
            InitializeComponent();
            LcdInk.Freeze(); LcdDim.Freeze(); LcdBg.Freeze();

            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/AppIcon.ico"));
            Title = "121GW";

            AutoReconnectBox.IsChecked = ble.AutoReconnect;
            SoundBox.IsChecked = settings.ContinuitySoundEnabled;
            VibBox.IsChecked = settings.ContinuityVibrationEnabled;
            OnThreshold.Text = FormatOhms(settings.ContinuityOnThreshold);
            OffThreshold.Text = FormatOhms(settings.ContinuityOffThreshold);

            ble.PacketReceived += OnPacket;
            ble.PropertyChanged += (_, e) => Dispatcher.Invoke(RefreshHeader);
            store.CurrentPoints.CollectionChanged += CurrentPoints_Changed;
            store.Sessions.CollectionChanged += (_, _) => RefreshSessions();
            store.PropertyChanged += (_, _) => RefreshLogUi();

            RefreshHeader();
            RefreshSessions();
            RefreshLogUi();
            RefreshDevices();
            ble.Discovered.CollectionChanged += (_, _) => Dispatcher.Invoke(RefreshDevices);
            Loaded += (_, _) => ble.StartAutoIfNeeded();
            Closed += (_, _) => ble.Dispose();
        }

        private void CurrentPoints_Changed(object? sender, NotifyCollectionChangedEventArgs e)
        {
            var pts = store.CurrentPoints.Count > 25000
                ? store.CurrentPoints.Skip(store.CurrentPoints.Count - 25000).ToList()
                : store.CurrentPoints.ToList();
            LiveChart.Points = pts;
            LiveChart.Unit = store.CurrentPoints.LastOrDefault()?.Unit ?? ble.LiveUnit;
            LiveChart.ShowTemperature = showTemperature;
            RefreshLogUi();
        }

        private void OnPacket(PacketV2 pkt)
        {
            if (!store.Append(pkt))
            {
                var result = MessageBox.Show(
                    "Trend logging stopped because the meter measurement function changed. Range changes are kept in the same log and normalized for the graph.\n\nSave the current log?",
                    "Measurement function changed",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (result == MessageBoxResult.Yes)
                    PromptSave(resume: true);
                else
                {
                    store.DiscardCurrent();
                    store.StartLogging();
                }
            }
            continuity.Evaluate(pkt);
            SyncContinuityThreshold(pkt);
            RefreshLcd(pkt);
            RefreshHeader();
        }

        private void SyncContinuityThreshold(PacketV2 pkt)
        {
            if (pkt.ContinuityBeeperOhms is not double t) return;
            if (lastSyncedBeepOhms == t && Math.Abs(settings.ContinuityOnThreshold - t) < 0.5) return;
            lastSyncedBeepOhms = t;
            settings.ContinuityOnThreshold = t;
            if (settings.ContinuityOffThreshold < t + 1)
                settings.ContinuityOffThreshold = Math.Max(400, t + 50);
            settings.NormalizeThresholds();
            OnThreshold.Text = FormatOhms(settings.ContinuityOnThreshold);
            OffThreshold.Text = FormatOhms(settings.ContinuityOffThreshold);
            MessageBox.Show($"ON below set to {t:0} Ω from the meter’s continuity beeper.", "Continuity");
        }

        private void RefreshHeader()
        {
            if (ble.IsConnected && ble.Rssi != 0)
                RssiLabel.Text = $"BT  {ble.Rssi} dBm";
            else
                RssiLabel.Text = ble.IsConnected ? "BT" : "BT off";
            RssiLabel.Foreground = ble.IsConnected ? Brushes.Black : Brushes.Gray;

            if (ble.BatteryVoltage is double v)
            {
                BatteryLabel.Text = $"{v:0.00}V";
                BatteryLabel.Foreground = ble.BatteryLow ? Brushes.Red : Brushes.Black;
            }
            else BatteryLabel.Text = "";
            MeterTimeLabel.Text = ble.MeterTime ?? "";

            if (ble.CommunicationLost)
            {
                WarnBanner.Visibility = Visibility.Visible;
                WarnBanner.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0x00, 0x00));
                WarnText.Foreground = Brushes.Red;
                WarnText.Text = "121GW communication lost";
            }
            else if (ble.BatteryNearPowerOff)
            {
                WarnBanner.Visibility = Visibility.Visible;
                WarnBanner.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0x00, 0x00));
                WarnText.Foreground = Brushes.Red;
                WarnText.Text = ble.BatteryVoltage is double bv
                    ? $"Meter battery low: {bv:0.00} V — near power-off"
                    : "Meter battery low — near power-off";
            }
            else if (ble.BatteryLow)
            {
                WarnBanner.Visibility = Visibility.Visible;
                WarnBanner.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0x95, 0x00));
                WarnText.Foreground = Brushes.OrangeRed;
                WarnText.Text = ble.BatteryVoltage is double bv
                    ? $"Meter battery low: {bv:0.00} V"
                    : "Meter battery low";
            }
            else WarnBanner.Visibility = Visibility.Collapsed;

            ConnState.Text = ble.IsConnected ? "Connected" : "Disconnected";
            ScanButton.Content = ble.IsScanning ? "Stop Scan" : "Scan for 121GW";
            ScanButton.IsEnabled = !ble.IsConnected;
            StatusLine.Text = ble.StatusText;
            if (ble.LatestPacket != null) RefreshLcd(ble.LatestPacket);
            else
            {
                MainDigits.Text = string.IsNullOrEmpty(ble.LiveDisplay) ? "---.---" : ble.LiveDisplay;
                MainUnit.Text = ble.LiveUnit;
            }
        }

        private void RefreshLcd(PacketV2 p)
        {
            SetIcon(IcoBT, p.IconBT);
            SetIcon(IcoAUTO, p.IconAUTO);
            SetIcon(Ico1kHz, p.Icon1kHz);
            SetIcon(Ico1ms, p.Icon1ms);
            SetIcon(IcoLowZ, p.IconLowZ);
            SetIcon(IcoBAT, p.IconBAT);
            SetIcon(IcoAPO, p.IconAPO);
            SetIcon(IcoREL, p.IconREL);
            SetIcon(IcoHOLD, p.IconHOLD);
            SetIcon(IcoMinMax, p.IconMinMax);
            SetIcon(IcoMEM, p.IconMEM);
            SetIcon(IcoDBM, p.IconDBM);
            SetIcon(IcoTEST, p.IconTEST);

            MainSign.Text = p.IsMainOverflow ? " " : (p.IsMainNegative ? "-" : " ");
            MainSign.Foreground = p.IsMainNegative ? LcdInk : LcdDim;
            MainDigits.Text = p.FormattedMainValue == "OL" ? "  OL  " : p.FormattedMainValue;
            MainUnit.Text = p.MainUnit;

            SetTag(TagDC, TagDCText, p.Coupling == Coupling.Dc);
            SetTag(TagAC, TagACText, p.Coupling == Coupling.Ac);
            SetTag(TagACDC, TagACDCText, p.Coupling == Coupling.Acdc);
            SetTag(TagDiode, TagDiodeText, p.IsDiodeMode);
            SetTag(TagCont, TagContText, p.IconCONT);

            if (ble.InSetupMenu && p.SetupDescriptor() is SetupDescriptor s)
            {
                SubTitle.Text = "SETUP · " + s.Title;
                SubReading.Text = s.Reading;
            }
            else
            {
                SubTitle.Text = p.IconTEST ? "Calibration" : (p.SetupSubPresentation()?.Label ?? p.SubUnit);
                SubReading.Text = p.FormattedSubValue;
            }

            TempToggle.Visibility = p.SubIsTemperature ? Visibility.Visible : Visibility.Collapsed;
            TempToggle.Content = showTemperature
                ? $"Temperature monitoring: {p.SubUnit}"
                : "Temperature monitoring: hidden";
            TempToggle.Foreground = showTemperature ? Theme.Orange : Brushes.Gray;
        }

        private static void SetIcon(TextBlock tb, bool on) => tb.Foreground = on ? LcdInk : LcdDim;

        private static void SetTag(Border border, TextBlock text, bool on)
        {
            if (on)
            {
                border.Background = LcdInk;
                text.Foreground = LcdBg;
            }
            else
            {
                border.Background = Brushes.Transparent;
                text.Foreground = LcdDim;
            }
        }

        private void RefreshLogUi()
        {
            LogButton.Content = store.IsLogging ? "Stop & Save" : "Start Log";
            LogButton.Background = store.IsLogging
                ? new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30))
                : new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF));
            LogButton.IsEnabled = ble.IsConnected || store.IsLogging;
            SampleCount.Text = store.IsLogging ? $"{store.CurrentPoints.Count} samples" : "";
            if (store.IsLogging && store.LiveMin is double mn && store.LiveMax is double mx)
            {
                string u = store.CurrentPoints.LastOrDefault()?.PlotUnit ?? ble.LiveUnit;
                TrendStats.Text = $"min {mn:G4}  max {mx:G4} {u}";
            }
            else TrendStats.Text = "";
        }

        private void RefreshSessions()
        {
            EmptySessions.Visibility = store.Sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SessionList.Items.Clear();
            foreach (var s in store.Sessions)
            {
                var item = new ListBoxItem
                {
                    Content = $"{s.Name}\n{s.Points.Count} pts · {s.CreatedAt:g}" +
                              (s.Average is double a ? $" · avg {a:G4} {s.GraphUnit}" : ""),
                    Tag = s,
                    Padding = new Thickness(12, 8, 12, 8)
                };
                var menu = new ContextMenu();
                var del = new MenuItem { Header = "Delete" };
                del.Click += (_, _) => store.Delete(s);
                var csv = new MenuItem { Header = "Export CSV" };
                csv.Click += (_, _) => ExportCsv(s);
                menu.Items.Add(csv);
                menu.Items.Add(del);
                item.ContextMenu = menu;
                SessionList.Items.Add(item);
            }
        }

        private void RefreshDevices()
        {
            NoDevices.Visibility = ble.Discovered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            DeviceList.Items.Clear();
            foreach (var d in ble.Discovered)
            {
                var row = new Button
                {
                    Content = d.Name + (ble.ConnectedMeter?.Address == d.Address && ble.IsConnected ? "   ✓" : ""),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(8, 8, 8, 8),
                    Tag = d
                };
                row.Click += (_, _) => ble.Connect(d);
                DeviceList.Items.Add(row);
            }
        }

        private void LogButton_Click(object sender, RoutedEventArgs e)
        {
            if (store.IsLogging)
            {
                store.StopLogging();
                if (store.CurrentPoints.Count > 0) PromptSave(false);
            }
            else store.StartLogging();
            RefreshLogUi();
        }

        private void PromptSave(bool resume)
        {
            var dlg = new NameSessionWindow("Session " + DateTime.Now.ToString("yyyy-MM-dd HH:mm")) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                string name = string.IsNullOrWhiteSpace(dlg.SessionName)
                    ? "Session " + DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                    : dlg.SessionName;
                store.SaveCurrentSession(name);
                if (resume) store.StartLogging();
                RefreshSessions();
            }
            else if (resume)
            {
                store.DiscardCurrent();
                store.StartLogging();
            }
            RefreshLogUi();
        }

        private void TempToggle_Click(object sender, RoutedEventArgs e)
        {
            showTemperature = !showTemperature;
            LiveChart.ShowTemperature = showTemperature;
            if (ble.LatestPacket != null) RefreshLcd(ble.LatestPacket);
        }

        private void SessionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SessionList.SelectedItem is not ListBoxItem item || item.Tag is not MeasurementSession s) return;
            var win = new SessionDetailWindow(s, store) { Owner = this };
            win.ShowDialog();
            SessionList.SelectedItem = null;
            RefreshSessions();
        }

        private void ClearSessions_Click(object sender, RoutedEventArgs e)
        {
            if (store.Sessions.Count == 0) return;
            if (MessageBox.Show("Delete all sessions?", "Delete all sessions?", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                store.ClearAll();
        }

        private void ExportCsv(MeasurementSession s)
        {
            var path = store.ExportCsv(s);
            if (path == null) return;
            MessageBox.Show("Saved:\n" + path, "CSV");
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }

        private void Scan_Click(object sender, RoutedEventArgs e)
        {
            if (ble.IsScanning) ble.StopScan(); else ble.StartScan();
        }
        private void Disconnect_Click(object sender, RoutedEventArgs e) => ble.Disconnect();
        private void AutoReconnect_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) ble.AutoReconnect = AutoReconnectBox.IsChecked == true;
        }
        private void Sound_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) settings.ContinuitySoundEnabled = SoundBox.IsChecked == true;
        }
        private void Vib_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) settings.ContinuityVibrationEnabled = VibBox.IsChecked == true;
        }
        private void Thresholds_Commit(object sender, RoutedEventArgs e)
        {
            if (AppSettings.ParseOhms(OnThreshold.Text) is double on) settings.ContinuityOnThreshold = on;
            if (AppSettings.ParseOhms(OffThreshold.Text) is double off) settings.ContinuityOffThreshold = off;
            settings.NormalizeThresholds();
            OnThreshold.Text = FormatOhms(settings.ContinuityOnThreshold);
            OffThreshold.Text = FormatOhms(settings.ContinuityOffThreshold);
        }

        private static string FormatOhms(double v) =>
            v == Math.Round(v) ? v.ToString("0", CultureInfo.InvariantCulture) : v.ToString("G", CultureInfo.InvariantCulture);

        private void KeyDownHold(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.Hold);
        private void KeyDownMode(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.Mode);
        private void KeyDownRel(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.Rel);
        private void KeyDownRange(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.Range);
        private void KeyDownMinMax(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.MinMax);
        private void KeyDownMem(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.Mem);
        private void KeyDownPeak(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.Peak);
        private void KeyDownSetup(object s, MouseButtonEventArgs e) => BeginKey(MeterKey.Setup);

        private void BeginKey(MeterKey key)
        {
            pendingKey = key;
            longFired = false;
            longTimer?.Stop();
            longTimer = new DispatcherTimer { Interval = key.LongPressDuration() };
            longTimer.Tick += (_, _) =>
            {
                longTimer.Stop();
                longFired = true;
                ble.SendKey(key, true);
            };
            longTimer.Start();
        }

        private void KeyUp(object sender, MouseButtonEventArgs e)
        {
            longTimer?.Stop();
            if (pendingKey is MeterKey k && !longFired)
                ble.SendKey(k, false);
            pendingKey = null;
            longFired = false;
        }
    }
}
