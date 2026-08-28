using System.Globalization;

namespace _121GW
{
    public enum MeterMode
    {
        LowZ = 0, Dcv = 1, Acv = 2, DcMV = 3, AcMV = 4,
        Temp = 5, Hz = 6, Ms = 7, Duty = 8,
        Resistor = 9, Continuity = 10, Diode = 11, Capacitor = 12,
        AcUVA = 13, AcMVA = 14, AcVA = 15,
        AcUA = 16, DcUA = 17, AcMA = 18, DcMA = 19, AcA = 20, DcA = 21,
        DcUVA = 22, DcMVA = 23, DcVA = 24,
        TempC = 25, TempF = 26,
        Unknown = 255
    }

    public enum Coupling { None, Dc, Ac, Acdc }

    public enum MeasurementPosition
    {
        Voltage, MillivoltTemperature, Resistance, Frequency,
        Current, MicroCurrent, PowerCurrent, Unknown
    }

    public enum SetupItem
    {
        Temperature, Battery, AutoPowerOff, Buzzer, LcdContrast,
        Year, Date, Time, MeterID, LoggingInterval, ContinuityThreshold,
        BurdenVoltage, DiodeRange, FrequencyMode, Backlight, Unknown
    }

    public readonly record struct SetupDescriptor(SetupItem Item, string Title, string Reading);
    public readonly record struct SubPresentation(string Digits, string Unit, string Label);

    public struct UnitAnnunciators
    {
        public bool Nano, Micro, Milli, Kilo, Mega, Volt, Amp, Ohm, Farad, Hertz, Second, Percent, Celsius, Fahrenheit, Dbm;
    }

    public sealed class PacketV2
    {
        public const int Length = 19;
        public const byte StartByte = 0xF2;

        private readonly byte[] raw;
        public IReadOnlyList<byte> Raw => raw;
        public bool ChecksumOK { get; }

        private struct RangeSpec
        {
            public int[] Points;
            public char[] Notation;
            public RangeSpec(int[] points, string notation)
            {
                Points = points;
                Notation = notation.ToCharArray();
            }
        }

        private static readonly Dictionary<int, RangeSpec> Ranges = new()
        {
            [0] = new([4], " "),
            [1] = new([1, 2, 3, 4], "    "),
            [2] = new([1, 2, 3, 4], "    "),
            [3] = new([2, 3], "mm"),
            [4] = new([2, 3], "mm"),
            [5] = new([4], " "),
            [6] = new([2, 3, 1, 2, 3], "  kkk"),
            [7] = new([1, 2, 3], "   "),
            [8] = new([4], " "),
            [9] = new([2, 3, 1, 2, 3, 1, 2], "  kkkMM"),
            [10] = new([3], " "),
            [11] = new([1, 2], "  "),
            [12] = new([3, 4, 2, 3, 4, 5], "nnuuuu"),
            [13] = new([3, 4, 4, 5], "    "),
            [14] = new([2, 3, 3, 4], "mm  "),
            [15] = new([4, 5, 2, 3], "mm  "),
            [16] = new([2, 3], "  "),
            [17] = new([2, 3], "  "),
            [18] = new([1, 2], "mm"),
            [19] = new([1, 2], "mm"),
            [20] = new([3, 1, 2], "m  "),
            [21] = new([3, 1, 2], "m  "),
            [22] = new([3, 4, 4, 5], "    "),
            [23] = new([2, 3, 3, 4], "mm  "),
            [24] = new([4, 5, 2, 3], "mm  "),
            [25] = new([4], " "),
            [26] = new([4], " "),
        };

        public static PacketV2? TryParse(IReadOnlyList<byte> bytes)
        {
            if (bytes.Count < Length || bytes[0] != StartByte) return null;
            byte xor = 0;
            for (int i = 0; i < 18; i++) xor ^= bytes[i];
            if (xor != bytes[18]) return null;
            var raw = new byte[Length];
            for (int i = 0; i < Length; i++) raw[i] = bytes[i];
            return new PacketV2(raw);
        }

        private PacketV2(byte[] raw) { this.raw = raw; ChecksumOK = true; }

        private byte this[int i] => raw[i];
        private byte Nibble(int i, bool high) => high ? (byte)((raw[i] >> 4) & 0x0F) : (byte)(raw[i] & 0x0F);

        public int ModeRaw => raw[5] & 0x1F;
        public MeterMode Mode => Enum.IsDefined(typeof(MeterMode), ModeRaw) ? (MeterMode)ModeRaw : MeterMode.Unknown;

        public bool IsResistanceMode => Mode is MeterMode.Resistor or MeterMode.Continuity;
        public bool IsDiodeMode => Mode == MeterMode.Diode;
        public bool IsContinuityMode => Mode == MeterMode.Continuity;

        public bool IsACMilliVolt => ModeRaw == 4 || Mode == MeterMode.AcMV;
        public bool IsDCMilliVolt => ModeRaw == 3 || Mode == MeterMode.DcMV;
        public bool IsACVolt => ModeRaw == 2 || Mode == MeterMode.Acv;
        public bool IsDCVolt => ModeRaw == 1 || Mode == MeterMode.Dcv || ModeRaw == 0;

        public bool IsTemperature
        {
            get
            {
                if (IsACMilliVolt || IsACVolt) return false;
                if (IconAC || (IconDC && IconAC)) return false;
                if (AcdcCode is 2 or 3) return false;
                return ModeRaw is 5 or 25 or 26;
            }
        }

        public bool IsSetupSubMode => SubModeRaw is 100 or 101 or 105 or 110 or 120 or 125 or 130 or 135 or 140 or 150 or 160 or 170 or 175 or 180 or 190;

        public bool DualDisplayIsFrequency
        {
            get
            {
                if (IconDBM || IsSetupSubMode) return false;
                if (Icon1kHz || SubModeRaw == 6) return true;
                if ((IsACMilliVolt || IsACVolt) && SubModeRaw is 0 or 6) return true;
                return false;
            }
        }

        public bool IsPower => Mode is MeterMode.AcUVA or MeterMode.AcMVA or MeterMode.AcVA or MeterMode.DcUVA or MeterMode.DcMVA or MeterMode.DcVA;

        public bool IsMainOverflow => (Nibble(6, true) & 0x8) != 0;
        public bool IsMainNegative => (Nibble(6, true) & 0x4) != 0;
        public bool MainC => (Nibble(6, true) & 0x2) != 0;
        public bool MainF => (Nibble(6, true) & 0x1) != 0;
        public int MainRangeIndex => Nibble(6, false);

        public int MainIntValue
        {
            get
            {
                int hi = ((raw[5] >> 6) & 0x03) << 16;
                return hi | (raw[7] << 8) | raw[8];
            }
        }

        private RangeSpec Spec => Ranges.TryGetValue((int)Mode, out var s) ? s : new([3], " ");
        private int ClampedRangeIndex => Math.Min(Math.Max(0, MainRangeIndex), Math.Max(0, Spec.Points.Length - 1));

        public int MainRangeValue
        {
            get
            {
                var pts = Spec.Points;
                if (pts.Length == 0) return 3;
                int i = Math.Min(Math.Max(0, ClampedRangeIndex), pts.Length - 1);
                return pts[i];
            }
        }

        public char MainNotation
        {
            get
            {
                var n = Spec.Notation;
                if (n.Length == 0) return ' ';
                return n[Math.Min(Math.Max(0, ClampedRangeIndex), n.Length - 1)];
            }
        }

        public int MainDecimalPlaces => Math.Max(0, 5 - MainRangeValue);

        public double MainValue
        {
            get
            {
                if (IsMainOverflow) return double.NaN;
                double denom = Math.Pow(10.0, MainDecimalPlaces);
                double v = MainIntValue / denom;
                if (IsMainNegative) v = -v;
                return v;
            }
        }

        public double RangeMultiple => MainNotation switch
        {
            'n' => 1e-9,
            'u' => 1e-6,
            'm' => 1e-3,
            'k' or 'K' => 1e3,
            'M' => 1e6,
            _ => 1
        };

        public double SiValue
        {
            get
            {
                var v = MainValue;
                return double.IsFinite(v) ? v * RangeMultiple : v;
            }
        }

        public string FormattedMainValue
        {
            get
            {
                if (IsMainOverflow) return "OL";
                int n = Math.Abs(MainIntValue) % 100_000;
                var s = n.ToString("D5");
                int cut = Math.Min(Math.Max(MainRangeValue, 1), 5);
                if (cut < 5) s = s[..cut] + "." + s[cut..];
                if (s.Contains('.'))
                {
                    var chars = s.ToCharArray();
                    int i = 0;
                    while (i < chars.Length - 1 && chars[i] == '0' && chars[i + 1] != '.')
                    {
                        chars[i] = ' ';
                        i++;
                    }
                    return new string(chars);
                }
                return s;
            }
        }

        public string MainUnit
        {
            get
            {
                if (IsTemperature) return (ModeRaw == 26 || (MainF && !MainC)) ? "°F" : "°C";
                if (IsACMilliVolt || IsDCMilliVolt) return "mV";
                if ((Mode is MeterMode.Dcv or MeterMode.Acv or MeterMode.LowZ) && MainNotation == 'm') return "mV";
                return UnitString(Mode, MainNotation);
            }
        }

        public string DisplayString =>
            IsMainOverflow
                ? ("OL " + MainUnit).Trim()
                : (FormattedMainValue + " " + MainUnit).Trim();

        public string MeasureFingerprint => $"{ModeRaw}:{AcdcCode}";

        public bool BarIsUsed => (raw[13] & 0x10) == 0;
        public bool BarUses150Scale => (raw[13] & 0x08) != 0;
        public bool BarIsNegative => (raw[13] & 0x04) != 0;
        public int BarRangeIndex => raw[13] & 0x03;
        public double BarNominalScale => BarRangeIndex switch { 0 => 5, 1 => 50, 2 => 500, _ => 1000 };
        public int AnalogBarRaw => raw[14] & 0x1F;

        public int SubModeRaw => raw[9];
        public bool IsSubOverflow => (Nibble(10, true) & 0x8) != 0;
        public bool IsSubNegative => (Nibble(10, true) & 0x4) != 0;
        public int SubPoint => Nibble(10, false);
        public int SubIntValue => (raw[11] << 8) | raw[12];

        public double SubValue
        {
            get
            {
                if (IsSubOverflow) return double.NaN;
                int p = Math.Min(Math.Max(SubPoint, 0), 6);
                double v = SubIntValue / Math.Pow(10.0, p);
                if (IsSubNegative) v = -v;
                return v;
            }
        }

        public byte Icon1 => raw[15];
        public byte Icon2 => raw[16];
        public byte Icon3 => raw[17];

        public bool Icon1kHz => (Icon1 & 0x40) != 0;
        public bool Icon1ms => (Icon1 & 0x20) != 0;
        public bool IconAUTO => (Icon1 & 0x04) != 0;
        public bool IconAPO => (Icon1 & 0x02) != 0;
        public bool IconBAT => (Icon1 & 0x01) != 0;
        public bool IconBT => (Icon2 & 0x40) != 0;
        public bool IconREL => (Icon2 & 0x10) != 0;
        public bool IconDBM => (Icon2 & 0x08) != 0;
        public bool IconMinMax => (Icon2 & 0x07) != 0;
        public bool IconTEST => (Icon3 & 0x40) != 0;
        public bool IconMEM => (Icon3 & 0x30) != 0;
        public bool IconHOLD => ((Icon3 >> 2) & 0x3) != 0;
        public bool IconAC => (Icon3 & 0x02) != 0;
        public bool IconDC => (Icon3 & 0x01) != 0;
        public bool IconCONT => IsContinuityMode;
        public bool IconLowZ => Mode == MeterMode.LowZ;
        public int AcdcCode => (Icon1 >> 3) & 0x3;
        public bool IconACDC => AcdcCode == 3 || (IconDC && IconAC);

        public bool IsDCMode => Mode is MeterMode.LowZ or MeterMode.Dcv or MeterMode.DcMV or MeterMode.DcUA or MeterMode.DcMA or MeterMode.DcA or MeterMode.DcUVA or MeterMode.DcMVA or MeterMode.DcVA;
        public bool IsACMode => Mode is MeterMode.Acv or MeterMode.AcMV or MeterMode.AcUA or MeterMode.AcMA or MeterMode.AcA or MeterMode.AcUVA or MeterMode.AcMVA or MeterMode.AcVA;

        public Coupling Coupling
        {
            get
            {
                switch (AcdcCode)
                {
                    case 3: return Coupling.Acdc;
                    case 2: return Coupling.Ac;
                    case 1: return Coupling.Dc;
                }
                if (IconDC && IconAC) return Coupling.Acdc;
                if (IconAC) return Coupling.Ac;
                if (IconDC) return Coupling.Dc;
                if (IsACMode) return Coupling.Ac;
                if (IsDCMode) return Coupling.Dc;
                return Coupling.None;
            }
        }

        public bool SubIsTemperature
        {
            get
            {
                if (IsSetupSubMode) return SubModeRaw is 100 or 105;
                if (DualDisplayIsFrequency || IsACMilliVolt || IsACVolt) return false;
                return SubModeRaw is 5 or 25 or 26;
            }
        }

        public string SubUnit
        {
            get
            {
                if (IconDBM) return "dBm";
                if (DualDisplayIsFrequency) return (Icon1kHz || Math.Abs(SubValue) >= 1000) ? "kHz" : "Hz";
                var s = SetupSubPresentation();
                if (s != null) return string.IsNullOrEmpty(s.Value.Unit) ? s.Value.Label : s.Value.Unit;
                if (SubIsTemperature) return SubModeRaw is 26 or 105 ? "°F" : "°C";
                int sm = SubModeRaw;
                if (sm == 0) return "";
                if (sm < 25 && Enum.IsDefined(typeof(MeterMode), sm & 0x1F))
                    return UnitString((MeterMode)(sm & 0x1F), ' ');
                return "";
            }
        }

        public double? ContinuityBeeperOhms
        {
            get
            {
                if (!(IsContinuityMode || IsResistanceMode)) return null;
                switch (SubModeRaw)
                {
                    case 0 or 5 or 6 or 9 or 10 or 25 or 26 or 100 or 105 or 110 or 120 or 125 or 130 or 135 or 140 or 150 or 160 or 180 or 190:
                        return null;
                }
                int nSub = Math.Abs(SubIntValue);
                int nMain = Math.Abs(MainIntValue);
                if (nSub is 30 or 300) return nSub;
                if (nMain is 30 or 300) return nMain;
                return null;
            }
        }

        public SubPresentation? SetupSubPresentation()
        {
            if (IconDBM && !IsSetupSubMode)
            {
                double v = double.IsFinite(SubValue) ? SubValue : Math.Abs(SubIntValue) / 10.0;
                return new(v.ToString("0.0", CultureInfo.InvariantCulture), "dBm", "dBm");
            }
            if (SubModeRaw is 120 or 125)
            {
                switch (Mode)
                {
                    case MeterMode.Capacitor or MeterMode.Hz or MeterMode.Ms or MeterMode.Duty or MeterMode.Resistor
                        or MeterMode.Continuity or MeterMode.Diode
                        or MeterMode.AcUVA or MeterMode.AcMVA or MeterMode.AcVA
                        or MeterMode.DcUVA or MeterMode.DcMVA or MeterMode.DcVA:
                        return null;
                }
            }
            int nSub = Math.Abs(SubIntValue);
            int nMain = Math.Abs(MainIntValue);
            int n = nSub != 0 ? nSub : nMain;
            double vSub = SubValue;
            double vMain = MainValue;
            double v = (double.IsFinite(vSub) && Math.Abs(vSub) > 0) ? Math.Abs(vSub) : (double.IsFinite(vMain) ? Math.Abs(vMain) : n);

            switch (SubModeRaw)
            {
                case 5 or 25 or 100:
                    return new(v.ToString("0.0", CultureInfo.InvariantCulture), "°C", "Temperature");
                case 26:
                    if (IsACMilliVolt || IsACVolt) return FormatSubFrequency();
                    return new(v.ToString("0.0", CultureInfo.InvariantCulture), "°F", "Temperature");
                case 105:
                    return new(v.ToString("0.0", CultureInfo.InvariantCulture), "°F", "Temperature");
                case 110:
                    return new(v.ToString("0.0", CultureInfo.InvariantCulture), "V", "Battery");
                case 120: return new("on", "", "Auto Power OFF");
                case 125: return new("oFF", "", "Auto Power OFF");
                case 101: return new(n == 0 ? "oFF" : "on", "", "BEEP");
                case 130:
                    int y = n % 100_000;
                    if (y < 100) y += 2000;
                    if (y > 2099 && y <= 20_999) y /= 10;
                    if (y < 1990 || y > 2099) y = 2000 + (n % 100);
                    return new(y.ToString("D4"), "", "YEAR");
                case 135:
                    int mm = Math.Min(12, (n >> 8) & 0xFF);
                    int dd = Math.Min(31, n & 0xFF);
                    return new($"{mm:D2}-{dd:D2}", "", "DATE");
                case 140:
                    int hh = Math.Min(23, (n >> 8) & 0xFF);
                    int mi = Math.Min(59, n & 0xFF);
                    return new($"{hh:D2}-{mi:D2}", "", "TIME");
                case 150 when MeasurementPosition is MeasurementPosition.Current or MeasurementPosition.MicroCurrent:
                    if (SubPoint == 0 && n == 0) return new("bd.0FF", "", "BURDEN");
                    if (SubPoint == 0 && n == 1) return new("bd.0n", "", "BURDEN");
                    return new(v.ToString("0.0", CultureInfo.InvariantCulture), "mV", "BURDEN");
                case 160: return new($"{n % 10}", "", "LCD Contrast");
                case 170 or 175: return new((n % 100_000).ToString("D5"), "", "Calibration");
                case 180:
                    double dv = double.IsFinite(vSub) ? vSub : n / 10.0;
                    return new(dv.ToString("0.0", CultureInfo.InvariantCulture), "dBm", "dBm");
                case 190: return new((n % 100_000).ToString("D5"), "", "In");
                case 6: return FormatSubFrequency();
                default:
                    if (DualDisplayIsFrequency) return FormatSubFrequency();
                    if (ContinuityBeeperOhms is double t)
                        return new(t.ToString("0", CultureInfo.InvariantCulture), "Ω", "BEEP");
                    return null;
            }
        }

        private SubPresentation? FormatSubFrequency()
        {
            int rawN = Math.Abs(SubIntValue);
            double v = SubValue;
            if (!double.IsFinite(v)) v = rawN;
            int d = Math.Min(Math.Max(SubPoint, 0), 4);
            if (v == 0 && rawN == 0) return new("0", "Hz", "Hz");
            string fmt = "F" + d;
            if (Icon1kHz || Math.Abs(v) >= 1000)
            {
                double shown = Math.Abs(v) >= 1000 ? Math.Abs(v) / 1000.0 : Math.Abs(v);
                return new(shown.ToString(fmt, CultureInfo.InvariantCulture), "kHz", "Hz");
            }
            return new(Math.Abs(v).ToString(fmt, CultureInfo.InvariantCulture), "Hz", "Hz");
        }

        public string FormattedSubValue
        {
            get
            {
                var s = SetupSubPresentation();
                if (s != null) return string.IsNullOrEmpty(s.Value.Unit) ? s.Value.Digits : $"{s.Value.Digits} {s.Value.Unit}";
                if (IsSubOverflow) return "OL";
                var v = SubValue;
                if (double.IsNaN(v)) return "-";
                int d = Math.Min(Math.Max(SubPoint, 0), 4);
                string num = v.ToString("F" + d, CultureInfo.InvariantCulture);
                return string.IsNullOrEmpty(SubUnit) ? num : $"{num} {SubUnit}";
            }
        }

        public MeasurementPosition MeasurementPosition => Mode switch
        {
            MeterMode.LowZ or MeterMode.Dcv or MeterMode.Acv => MeasurementPosition.Voltage,
            MeterMode.DcMV or MeterMode.AcMV or MeterMode.Temp or MeterMode.TempC or MeterMode.TempF => MeasurementPosition.MillivoltTemperature,
            MeterMode.Resistor or MeterMode.Continuity or MeterMode.Diode or MeterMode.Capacitor => MeasurementPosition.Resistance,
            MeterMode.Hz or MeterMode.Ms or MeterMode.Duty => MeasurementPosition.Frequency,
            MeterMode.AcMA or MeterMode.DcMA or MeterMode.AcA or MeterMode.DcA => MeasurementPosition.Current,
            MeterMode.AcUA or MeterMode.DcUA or MeterMode.AcUVA or MeterMode.DcUVA => MeasurementPosition.MicroCurrent,
            MeterMode.AcMVA or MeterMode.DcMVA or MeterMode.AcVA or MeterMode.DcVA => MeasurementPosition.PowerCurrent,
            _ => MeasurementPosition.Unknown
        };

        public SetupDescriptor? SetupDescriptor()
        {
            switch (SubModeRaw)
            {
                case 100: return new(SetupItem.Temperature, "Temperature", "°C");
                case 105: return new(SetupItem.Temperature, "Temperature", "°F");
                case 101: return new(SetupItem.Buzzer, "Buzzer", Math.Abs(SubIntValue) == 0 ? "OFF" : "ON");
                case 110: return new(SetupItem.Battery, "Battery", FormattedBatterySetup());
                case 120: return new(SetupItem.AutoPowerOff, "Auto Power Off", "ON");
                case 125: return new(SetupItem.AutoPowerOff, "Auto Power Off", "OFF");
                case 130: return new(SetupItem.Year, "Year", FormattedYearSetup());
                case 135: return new(SetupItem.Date, "Date", FormattedDateSetup());
                case 140: return new(SetupItem.Time, "Time", FormattedTimeSetup());
                case 150 when Mode is MeterMode.AcMA or MeterMode.DcMA or MeterMode.AcA or MeterMode.DcA or MeterMode.AcUA or MeterMode.DcUA:
                    return new(SetupItem.BurdenVoltage, "Burden voltage", FormattedBurdenSetup());
                case 160: return new(SetupItem.LcdContrast, "LCD contrast", $"{Math.Abs(SubIntValue) % 10}");
                case 170 when IconTEST:
                case 175 when IconTEST:
                    return new(SetupItem.Unknown, "Calibration", (Math.Abs(SubIntValue) % 100_000).ToString("D5"));
                case 170 or 175:
                    return new(SetupItem.LoggingInterval, "Logging interval", $"In {Math.Abs(SubIntValue)}");
                case 190:
                    return new(SetupItem.MeterID, "Multimeter ID", (Math.Abs(SubIntValue) % 100_000).ToString("D5"));
            }
            if (Mode == MeterMode.Continuity && ContinuityBeeperOhms is double ohms)
                return new(SetupItem.ContinuityThreshold, "Continuity threshold", $"{ohms:0} Ω");
            if (IconDBM) return null;
            return null;
        }

        private string FormattedBatterySetup()
        {
            if (double.IsFinite(SubValue)) return $"{SubValue:0.00} V";
            if (double.IsFinite(MainValue)) return $"{MainValue:0.00} V";
            return "—";
        }
        private string FormattedYearSetup()
        {
            int n = Math.Abs(SubIntValue);
            int y = n % 100_000;
            if (y < 100) y += 2000;
            if (y < 1990 || y > 2099) y = 2000 + (n % 100);
            return y.ToString("D4");
        }
        private string FormattedDateSetup()
        {
            int n = Math.Abs(SubIntValue);
            return $"{Math.Min(12, (n >> 8) & 0xFF):D2}-{Math.Min(31, n & 0xFF):D2}";
        }
        private string FormattedTimeSetup()
        {
            int n = Math.Abs(SubIntValue);
            return $"{Math.Min(23, (n >> 8) & 0xFF):D2}:{Math.Min(59, n & 0xFF):D2}";
        }
        private string FormattedBurdenSetup()
        {
            int n = Math.Abs(SubIntValue);
            if (SubPoint == 0 && n == 0) return "OFF";
            if (SubPoint == 0 && n == 1) return "ON";
            double v = double.IsFinite(SubValue) ? SubValue : MainValue;
            return double.IsFinite(v) ? $"{v:0.0} mV" : "—";
        }

        public string GraphUnit => Mode switch
        {
            MeterMode.LowZ or MeterMode.Dcv or MeterMode.Acv or MeterMode.Diode => "V",
            MeterMode.DcMV or MeterMode.AcMV => "mV",
            MeterMode.Temp or MeterMode.TempC => "°C",
            MeterMode.TempF => "°F",
            MeterMode.Hz => "Hz",
            MeterMode.Ms => "ms",
            MeterMode.Duty => "%",
            MeterMode.Resistor or MeterMode.Continuity => "Ω",
            MeterMode.Capacitor => "µF",
            MeterMode.AcUA or MeterMode.DcUA => "µA",
            MeterMode.AcMA or MeterMode.DcMA => "mA",
            MeterMode.AcA or MeterMode.DcA => "A",
            MeterMode.AcUVA or MeterMode.DcUVA => "µVA",
            MeterMode.AcMVA or MeterMode.DcMVA => "mVA",
            MeterMode.AcVA or MeterMode.DcVA => "VA",
            _ => MainUnit
        };

        public double GraphValue
        {
            get
            {
                double v = MainValue;
                if (!double.IsFinite(v)) return double.NaN;
                return Mode switch
                {
                    MeterMode.LowZ or MeterMode.Dcv or MeterMode.Acv or MeterMode.Diode => SiValue,
                    MeterMode.DcMV or MeterMode.AcMV => SiValue * 1000.0,
                    MeterMode.Temp or MeterMode.TempC or MeterMode.TempF or MeterMode.Hz or MeterMode.Duty or MeterMode.Ms => v,
                    MeterMode.Resistor or MeterMode.Continuity => SiValue,
                    MeterMode.Capacitor => SiValue * 1_000_000.0,
                    MeterMode.AcUA or MeterMode.DcUA => MainValue,
                    MeterMode.AcMA or MeterMode.DcMA => SiValue * 1000.0,
                    MeterMode.AcA or MeterMode.DcA => SiValue,
                    MeterMode.AcUVA or MeterMode.DcUVA => MainValue,
                    MeterMode.AcMVA or MeterMode.DcMVA => SiValue * 1000.0,
                    MeterMode.AcVA or MeterMode.DcVA => SiValue,
                    _ => v
                };
            }
        }

        public double GraphFullScale
        {
            get
            {
                int i = Math.Max(0, MainRangeIndex);
                return Mode switch
                {
                    MeterMode.LowZ or MeterMode.Dcv or MeterMode.Acv => new[] { 5d, 50, 500, 1000 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.DcMV or MeterMode.AcMV => new[] { 50d, 500 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.Temp or MeterMode.TempC => 1350,
                    MeterMode.TempF => 2450,
                    MeterMode.Hz => new[] { 100d, 1000, 10_000, 100_000, 1_000_000 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.Ms => new[] { 10d, 100, 1000 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.Duty => 100,
                    MeterMode.Resistor => new[] { 50d, 500, 5_000, 50_000, 500_000, 5_000_000, 50_000_000 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.Continuity => 50,
                    MeterMode.Diode => new[] { 3d, 15 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.Capacitor => new[] { 0.01, 0.1, 1, 10, 100, 9999d }.SafeVal(i, FallbackFullScale()),
                    MeterMode.AcUA or MeterMode.DcUA => new[] { 50d, 500 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.AcMA or MeterMode.DcMA => new[] { 5d, 50 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.AcA or MeterMode.DcA => new[] { 0.5, 5.0, 10.0 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.AcUVA or MeterMode.DcUVA => new[] { 250d, 2500, 25_000 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.AcMVA or MeterMode.DcMVA => new[] { 25d, 250, 2500, 25_000 }.SafeVal(i, FallbackFullScale()),
                    MeterMode.AcVA or MeterMode.DcVA => new[] { 50d, 500 }.SafeVal(i, FallbackFullScale()),
                    _ => FallbackFullScale()
                };
            }
        }

        public double GraphLowerBound => Mode is MeterMode.Resistor or MeterMode.Continuity or MeterMode.Diode
            or MeterMode.Capacitor or MeterMode.Hz or MeterMode.Ms or MeterMode.Duty ? 0 : -GraphFullScale;

        private double FallbackFullScale()
        {
            double count = 50_000.0;
            int p = Math.Max(0, MainRangeValue);
            double display = count / Math.Pow(10.0, Math.Max(0, 5 - p));
            double scaled = display * RangeMultiple;
            return GraphUnit switch
            {
                "mV" or "mA" or "mVA" => Math.Max(Math.Abs(scaled * 1000), 1e-12),
                "µA" or "µVA" or "µF" => Math.Max(Math.Abs(scaled * 1_000_000), 1e-12),
                _ => Math.Max(Math.Abs(scaled), 1e-12)
            };
        }

        private static string UnitString(MeterMode mode, char notation)
        {
            string Prefixed(string bas) => notation switch
            {
                'n' => "n" + bas,
                'u' => "µ" + bas,
                'm' => "m" + bas,
                'k' or 'K' => "k" + bas,
                'M' => "M" + bas,
                _ => bas
            };
            return mode switch
            {
                MeterMode.LowZ or MeterMode.Dcv or MeterMode.Acv or MeterMode.Diode => Prefixed("V"),
                MeterMode.DcMV or MeterMode.AcMV => "mV",
                MeterMode.Temp or MeterMode.TempC => "°C",
                MeterMode.TempF => "°F",
                MeterMode.Hz => Prefixed("Hz"),
                MeterMode.Ms => "ms",
                MeterMode.Duty => "%",
                MeterMode.Resistor or MeterMode.Continuity => Prefixed("Ω"),
                MeterMode.Capacitor => Prefixed("F"),
                MeterMode.AcUA or MeterMode.DcUA => "µA",
                MeterMode.AcMA or MeterMode.DcMA => "mA",
                MeterMode.AcA or MeterMode.DcA => notation == 'm' ? "mA" : "A",
                MeterMode.AcUVA or MeterMode.DcUVA => notation == 'm' ? "mVA" : "µVA",
                MeterMode.AcMVA or MeterMode.DcMVA => notation == 'm' ? "mVA" : Prefixed("VA"),
                MeterMode.AcVA or MeterMode.DcVA => Prefixed("VA"),
                _ => ""
            };
        }
    }
}
