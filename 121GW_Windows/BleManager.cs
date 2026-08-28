using System.Collections.ObjectModel;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
using Microsoft.Win32;

namespace _121GW
{
    public sealed class BleManager : ObservableObject, IDisposable
    {
        public static readonly Guid CharacteristicUuid = Guid.Parse("E7ADD780-B042-4876-AAE1-112855353CC1");

        private readonly BluetoothLEAdvertisementWatcher watcher = new();
        private BluetoothLEDevice? device;
        private GattCharacteristic? dataChar;
        private GattCharacteristic? writeChar;
        private readonly List<byte> buffer = new();
        private readonly System.Windows.Threading.DispatcherTimer watchdog = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly System.Windows.Threading.DispatcherTimer rssiTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private DateTime? lastPacketDate;
        private bool connecting;
        private ulong? lastAddress;

        public ObservableCollection<DiscoveredMeter> Discovered { get; } = new();

        private bool isScanning, isConnected, communicationLost, inSetupMenu, autoReconnect;
        private string statusText = "Ready";
        private PacketV2? latest;
        private double liveValue;
        private string liveUnit = "", liveDisplay = "—";
        private int rssi;
        private ulong packetsReceived;
        private double? batteryVoltage;
        private string? meterTime;
        private SetupItem? setupItem;
        private DiscoveredMeter? connectedMeter;

        public bool IsScanning { get => isScanning; set => Set(ref isScanning, value); }
        public bool IsConnected { get => isConnected; set => Set(ref isConnected, value); }
        public string StatusText { get => statusText; set => Set(ref statusText, value); }
        public PacketV2? LatestPacket { get => latest; set => Set(ref latest, value); }
        public double LiveValue { get => liveValue; set => Set(ref liveValue, value); }
        public string LiveUnit { get => liveUnit; set => Set(ref liveUnit, value); }
        public string LiveDisplay { get => liveDisplay; set => Set(ref liveDisplay, value); }
        public int Rssi { get => rssi; set => Set(ref rssi, value); }
        public ulong PacketsReceived { get => packetsReceived; set => Set(ref packetsReceived, value); }
        public double? BatteryVoltage { get => batteryVoltage; set { if (Set(ref batteryVoltage, value)) { Raise(nameof(BatteryLow)); Raise(nameof(BatteryNearPowerOff)); } } }
        public string? MeterTime { get => meterTime; set => Set(ref meterTime, value); }
        public bool CommunicationLost { get => communicationLost; set => Set(ref communicationLost, value); }
        public bool InSetupMenu { get => inSetupMenu; set => Set(ref inSetupMenu, value); }
        public SetupItem? SetupItem { get => setupItem; set => Set(ref setupItem, value); }
        public DiscoveredMeter? ConnectedMeter { get => connectedMeter; set => Set(ref connectedMeter, value); }
        public bool BatteryLow => BatteryVoltage is double v ? v <= 4.5 : LatestPacket?.IconBAT == true;
        public bool BatteryNearPowerOff => BatteryVoltage is double v && v <= 4.2;

        public bool AutoReconnect
        {
            get => autoReconnect;
            set
            {
                if (!Set(ref autoReconnect, value)) return;
                Registry.CurrentUser.CreateSubKey(@"Software\121GW")!.SetValue("autoReconnect", value ? 1 : 0);
                if (value && !IsConnected) _ = WatchForMeterAsync();
            }
        }

        public event Action<PacketV2>? PacketReceived;

        public BleManager()
        {
            var key = Registry.CurrentUser.CreateSubKey(@"Software\121GW")!;
            autoReconnect = (key.GetValue("autoReconnect") as int? ?? 1) != 0;
            if (key.GetValue("lastPeripheral") is string s && ulong.TryParse(s, out var addr))
                lastAddress = addr;

            watcher.ScanningMode = BluetoothLEScanningMode.Active;
            watcher.Received += OnAdvertisement;
            watcher.Stopped += (_, _) => Dispatch(() => IsScanning = false);

            watchdog.Tick += (_, _) =>
            {
                if (!IsConnected) { CommunicationLost = true; return; }
                CommunicationLost = lastPacketDate is DateTime d && DateTime.Now - d > TimeSpan.FromSeconds(5);
            };
            rssiTimer.Tick += (_, _) => { /* RSSI updated from advertisements while connected */ };
        }

        public void StartScan()
        {
            if (IsConnected) return;
            try
            {
                IsScanning = true;
                if (!IsConnected) StatusText = "Scanning for 121GW…";
                watcher.Start();
            }
            catch
            {
                StatusText = "Bluetooth not ready";
                IsScanning = false;
            }
        }

        public void StopScan()
        {
            try { watcher.Stop(); } catch { }
            IsScanning = false;
            if (!IsConnected) StatusText = "Scan stopped";
        }

        public async void Connect(DiscoveredMeter meter) => await ConnectAsync(meter.Address, meter.Name);

        public async Task ConnectAsync(ulong address, string? name = null)
        {
            if (connecting) return;
            connecting = true;
            StopScan();
            StatusText = "Connecting…";
            lastAddress = address;
            Registry.CurrentUser.CreateSubKey(@"Software\121GW")!.SetValue("lastPeripheral", address.ToString());
            try
            {
                device?.Dispose();
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
                if (device == null)
                {
                    StatusText = "Connect failed – retrying";
                    connecting = false;
                    if (AutoReconnect) _ = WatchForMeterAsync();
                    return;
                }
                device.ConnectionStatusChanged += OnConnectionStatus;
                var result = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached);
                if (result.Status != GattCommunicationStatus.Success)
                {
                    StatusText = "Connect failed – retrying";
                    connecting = false;
                    if (AutoReconnect) _ = WatchForMeterAsync();
                    return;
                }

                dataChar = writeChar = null;
                foreach (var svc in result.Services)
                {
                    string id = svc.Uuid.ToString("D").ToUpperInvariant();
                    if (id.StartsWith("00001800") || id.StartsWith("00001801") || id.StartsWith("0000180A") || id.StartsWith("0000180F"))
                        continue;
                    var chars = await svc.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                    if (chars.Status != GattCommunicationStatus.Success) continue;
                    foreach (var c in chars.Characteristics)
                    {
                        bool canWrite = c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write)
                                     || c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);
                        bool canListen = c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify)
                                      || c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Indicate);
                        if (c.Uuid == CharacteristicUuid)
                        {
                            if (canListen) dataChar = c;
                            if (canWrite) writeChar = c;
                            if (canListen) await EnableNotify(c);
                            StatusText = "Streaming data…";
                            continue;
                        }
                        if (writeChar == null && canWrite) writeChar = c;
                        if (dataChar == null && canListen)
                        {
                            dataChar = c;
                            await EnableNotify(c);
                            StatusText = "Streaming data…";
                        }
                    }
                }

                IsConnected = true;
                CommunicationLost = false;
                lastPacketDate = null;
                buffer.Clear();
                connectedMeter = new DiscoveredMeter(address, name ?? device.Name ?? "121GW");
                Raise(nameof(ConnectedMeter));
                StatusText = dataChar != null ? "Live" : "Connected – discovering services";
                watchdog.Start();
                rssiTimer.Start();
            }
            catch (Exception ex)
            {
                StatusText = "Connect failed – retrying";
                if (AutoReconnect) _ = WatchForMeterAsync();
                System.Diagnostics.Debug.WriteLine(ex);
            }
            finally { connecting = false; }
        }

        private async Task EnableNotify(GattCharacteristic c)
        {
            c.ValueChanged -= OnValueChanged;
            c.ValueChanged += OnValueChanged;
            await c.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify);
        }

        public async void Disconnect()
        {
            AutoReconnect = false;
            connecting = false;
            watchdog.Stop();
            rssiTimer.Stop();
            if (dataChar != null) dataChar.ValueChanged -= OnValueChanged;
            dataChar = writeChar = null;
            if (device != null)
            {
                device.ConnectionStatusChanged -= OnConnectionStatus;
                device.Dispose();
                device = null;
            }
            IsConnected = false;
            StatusText = "Disconnected";
            LatestPacket = null;
            buffer.Clear();
            InSetupMenu = false;
            SetupItem = null;
            ConnectedMeter = null;
            await Task.CompletedTask;
        }

        public async void SendKey(MeterKey key, bool longPress = false)
        {
            if (!IsConnected)
            {
                StatusText = "Not connected";
                return;
            }
            if (key == MeterKey.Setup) InSetupMenu = true;
            else if (key is not (MeterKey.Rel or MeterKey.Peak))
            {
                InSetupMenu = false;
                SetupItem = null;
            }
            var ch = writeChar ?? dataChar;
            if (ch == null)
            {
                StatusText = "No write characteristic";
                return;
            }
            var payload = key.Payload(longPress);
            var writer = new DataWriter();
            writer.WriteBytes(payload);
            var buf = writer.DetachBuffer();
            var props = ch.CharacteristicProperties;
            var option = props.HasFlag(GattCharacteristicProperties.Write)
                ? GattWriteOption.WriteWithResponse
                : GattWriteOption.WriteWithoutResponse;
            try
            {
                await ch.WriteValueAsync(buf, option);
                StatusText = longPress && key == MeterKey.Mode
                    ? "Backlight"
                    : (longPress ? $"Hold {key.Title()}" : $"Sent {key.Title()}");
            }
            catch (Exception ex)
            {
                StatusText = "Write failed: " + ex.Message;
            }
        }

        private async Task WatchForMeterAsync()
        {
            if (!AutoReconnect || IsConnected) return;
            connecting = false;
            StatusText = "Waiting for 121GW…";
            if (lastAddress is ulong addr)
            {
                try
                {
                    var known = await BluetoothLEDevice.FromBluetoothAddressAsync(addr);
                    if (known != null)
                    {
                        await ConnectAsync(addr, known.Name);
                        return;
                    }
                }
                catch { }
            }
            StartScan();
        }

        private void OnAdvertisement(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            string name = args.Advertisement.LocalName ?? "";
            if (string.IsNullOrEmpty(name) || name.IndexOf("121GW", StringComparison.OrdinalIgnoreCase) < 0)
                return;
            Dispatch(() =>
            {
                Rssi = args.RawSignalStrengthInDBm;
                if (!Discovered.Any(d => d.Address == args.BluetoothAddress))
                    Discovered.Add(new DiscoveredMeter(args.BluetoothAddress, name));
                if (!AutoReconnect || IsConnected || connecting) return;
                if (lastAddress is null || lastAddress == args.BluetoothAddress || Discovered.Count == 1)
                    _ = ConnectAsync(args.BluetoothAddress, name);
            });
        }

        private void OnConnectionStatus(BluetoothLEDevice sender, object args)
        {
            Dispatch(() =>
            {
                if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
                {
                    IsConnected = false;
                    CommunicationLost = true;
                    connecting = false;
                    watchdog.Stop();
                    rssiTimer.Stop();
                    dataChar = writeChar = null;
                    buffer.Clear();
                    if (AutoReconnect)
                    {
                        StatusText = "Lost – waiting for 121GW…";
                        _ = WatchForMeterAsync();
                    }
                    else StatusText = "Disconnected";
                }
            });
        }

        private void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
        {
            var reader = DataReader.FromBuffer(args.CharacteristicValue);
            var data = new byte[reader.UnconsumedBufferLength];
            reader.ReadBytes(data);
            Dispatch(() => ProcessIncoming(data));
        }

        private void ProcessIncoming(byte[] data)
        {
            if (data.Length == 0) return;
            buffer.AddRange(data);
            if (buffer.Count > 1024) buffer.RemoveRange(0, buffer.Count - 256);

            int offset = 0;
            PacketV2? lastGood = null;
            while (offset + PacketV2.Length <= buffer.Count)
            {
                if (buffer[offset] != PacketV2.StartByte) { offset++; continue; }
                var frame = buffer.GetRange(offset, PacketV2.Length);
                var pkt = PacketV2.TryParse(frame);
                if (pkt != null && pkt.ChecksumOK)
                {
                    lastGood = pkt;
                    offset += PacketV2.Length;
                }
                else offset++;
            }
            if (offset > 0) buffer.RemoveRange(0, Math.Min(offset, buffer.Count));
            if (lastGood == null) return;
            Publish(lastGood);
        }

        private void Publish(PacketV2 pkt)
        {
            LatestPacket = pkt;
            lastPacketDate = DateTime.Now;
            CommunicationLost = false;
            double v = pkt.MainValue;
            LiveValue = double.IsFinite(v) ? v : 0;
            LiveUnit = pkt.MainUnit;
            LiveDisplay = pkt.DisplayString;
            PacketsReceived++;
            switch (pkt.SubModeRaw)
            {
                case 110:
                    if (double.IsFinite(pkt.SubValue)) BatteryVoltage = Math.Abs(pkt.SubValue);
                    break;
                case 140:
                    int n = Math.Abs(pkt.SubIntValue);
                    MeterTime = $"{Math.Min(23, (n >> 8) & 0xFF):D2}:{Math.Min(59, n & 0xFF):D2}";
                    break;
            }
            PacketReceived?.Invoke(pkt);
        }

        private static void Dispatch(Action a)
        {
            var d = System.Windows.Application.Current?.Dispatcher;
            if (d == null || d.CheckAccess()) a();
            else d.Invoke(a);
        }

        public void Dispose()
        {
            watchdog.Stop();
            rssiTimer.Stop();
            try { watcher.Stop(); } catch { }
            device?.Dispose();
        }

        public void StartAutoIfNeeded()
        {
            if (AutoReconnect) _ = WatchForMeterAsync();
            else StatusText = "Bluetooth ready";
        }
    }
}
