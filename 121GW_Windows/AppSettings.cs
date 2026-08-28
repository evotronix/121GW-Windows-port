using System.Media;
using Microsoft.Win32;

namespace _121GW
{
    public sealed class AppSettings : ObservableObject
    {
        private bool sound = true, vibration = true;
        private double onT = 25, offT = 400;

        public bool ContinuitySoundEnabled
        {
            get => sound;
            set { if (Set(ref sound, value)) Save("cont_sound", value); }
        }
        public bool ContinuityVibrationEnabled
        {
            get => vibration;
            set { if (Set(ref vibration, value)) Save("cont_vibration", value); }
        }
        public double ContinuityOnThreshold
        {
            get => onT;
            set { if (Set(ref onT, value)) Save("cont_on_threshold", value); }
        }
        public double ContinuityOffThreshold
        {
            get => offT;
            set { if (Set(ref offT, value)) Save("cont_off_threshold", value); }
        }

        public AppSettings()
        {
            sound = ReadBool("cont_sound", true);
            vibration = ReadBool("cont_vibration", true);
            onT = ReadDouble("cont_on_threshold", 25);
            offT = ReadDouble("cont_off_threshold", 400);
            NormalizeThresholds();
        }

        public void NormalizeThresholds()
        {
            if (!double.IsFinite(onT) || onT < 0) ContinuityOnThreshold = 0;
            if (!double.IsFinite(offT)) ContinuityOffThreshold = ContinuityOnThreshold + 1;
            if (offT < onT + 1) ContinuityOffThreshold = ContinuityOnThreshold + 1;
        }

        public static double? ParseOhms(string text)
        {
            text = text.Replace(',', '.').Trim();
            if (double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
                return v;
            return null;
        }

        private static RegistryKey Key() =>
            Registry.CurrentUser.CreateSubKey(@"Software\121GW")!;

        private static void Save(string name, object value) => Key().SetValue(name, value);
        private static bool ReadBool(string name, bool def)
        {
            var v = Key().GetValue(name);
            return v is int i ? i != 0 : v is string s && bool.TryParse(s, out var b) ? b : def;
        }
        private static double ReadDouble(string name, double def)
        {
            var v = Key().GetValue(name);
            return v == null ? def : Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public sealed class ContinuityEngine : ObservableObject
    {
        public AppSettings Settings { get; }
        private bool isClosed;
        public bool IsClosed { get => isClosed; set => Set(ref isClosed, value); }
        private DateTime lastBeep = DateTime.MinValue;
        private static readonly TimeSpan MinBeep = TimeSpan.FromSeconds(0.45);

        public ContinuityEngine(AppSettings settings) => Settings = settings;

        public void Evaluate(PacketV2 packet)
        {
            if (packet.IsContinuityMode || packet.IsResistanceMode)
            {
                EvaluateOhms(packet.SiValue);
                return;
            }
            if (packet.IsDiodeMode)
            {
                EvaluateDiode(packet);
                return;
            }
            if (IsClosed) IsClosed = false;
        }

        private void EvaluateOhms(double ohms)
        {
            if (!double.IsFinite(ohms) || ohms < 0)
            {
                if (IsClosed) IsClosed = false;
                return;
            }
            double onT = Settings.ContinuityOnThreshold;
            double offT = Math.Max(Settings.ContinuityOffThreshold, onT + 1);
            if (IsClosed)
            {
                if (ohms > offT) IsClosed = false;
                else Trigger(false);
            }
            else if (ohms < onT)
            {
                IsClosed = true;
                Trigger(true);
            }
        }

        private void EvaluateDiode(PacketV2 packet)
        {
            if (packet.IsMainOverflow || !double.IsFinite(packet.MainValue))
            {
                if (IsClosed) IsClosed = false;
                return;
            }
            if (!IsClosed)
            {
                IsClosed = true;
                Trigger(true);
            }
            else Trigger(false);
        }

        public void Reset() => IsClosed = false;

        private void Trigger(bool force)
        {
            var now = DateTime.Now;
            if (!force && now - lastBeep < MinBeep) return;
            lastBeep = now;
            if (Settings.ContinuitySoundEnabled)
                SystemSounds.Beep.Play();
        }
    }
}
