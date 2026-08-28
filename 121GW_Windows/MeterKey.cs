namespace _121GW
{
    public enum MeterKey
    {
        Hold = 0x02, Mode = 0x05, Rel = 0x03, Range = 0x01,
        MinMax = 0x06, Mem = 0x07, Peak = 0x04, Setup = 0x08
    }

    public static class MeterKeys
    {
        public static string Title(this MeterKey k) => k switch
        {
            MeterKey.Hold => "HOLD",
            MeterKey.Mode => "MODE",
            MeterKey.Rel => "REL",
            MeterKey.Range => "RANGE",
            MeterKey.MinMax => "MIN/MAX",
            MeterKey.Mem => "MEM",
            MeterKey.Peak => "PEAK",
            MeterKey.Setup => "SETUP",
            _ => k.ToString()
        };

        public static string? SetupArrow(this MeterKey k) => k switch
        {
            MeterKey.Rel => "▲",
            MeterKey.Peak => "▼",
            _ => null
        };

        public static TimeSpan LongPressDuration(this MeterKey k)
            => k == MeterKey.Mode ? TimeSpan.FromSeconds(1.0) : TimeSpan.FromSeconds(0.6);

        public static byte[] Payload(this MeterKey k, bool longPress)
        {
            byte code = k switch
            {
                MeterKey.Range => 0x31,
                MeterKey.Hold => 0x32,
                MeterKey.Rel => 0x33,
                MeterKey.Peak => 0x34,
                MeterKey.Mode => 0x35,
                MeterKey.MinMax => 0x36,
                MeterKey.Mem => 0x37,
                MeterKey.Setup => 0x38,
                _ => 0x30
            };
            byte kind = longPress ? (byte)0x38 : (byte)0x30;
            return [0xF4, kind, code, kind, code];
        }
    }

    public sealed class DiscoveredMeter : ObservableObject
    {
        public ulong Address { get; }
        private string name;
        public string Name { get => name; set => Set(ref name, value); }
        public DiscoveredMeter(ulong address, string name)
        {
            Address = address;
            this.name = name;
        }
    }
}
