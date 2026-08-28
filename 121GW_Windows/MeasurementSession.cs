using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _121GW
{
    public sealed class DataPoint
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public double Value { get; set; }
        public string Unit { get; set; } = "";
        public string Display { get; set; } = "";
        public double PlotValue { get; set; }
        public string PlotUnit { get; set; } = "";
        public double PlotFullScale { get; set; }
        public double PlotLowerBound { get; set; }
        public int ModeRaw { get; set; } = -1;
        public int RangeIndex { get; set; } = -1;
        public double? TemperatureValue { get; set; }
        public string? TemperatureUnit { get; set; }
    }

    public sealed class MeasurementSession
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = "Session";
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public List<DataPoint> Points { get; set; } = new();
        public string Notes { get; set; } = "";

        [JsonIgnore]
        public TimeSpan Duration =>
            Points.Count < 2 ? TimeSpan.Zero : Points[^1].Timestamp - Points[0].Timestamp;

        [JsonIgnore]
        public IEnumerable<double> FiniteValues => Points.Select(p => p.PlotValue).Where(double.IsFinite);

        [JsonIgnore]
        public string GraphUnit =>
            Points.LastOrDefault(p => !string.IsNullOrEmpty(p.PlotUnit))?.PlotUnit
            ?? Points.LastOrDefault()?.Unit ?? "";

        public double? MinValue
        {
            get
            {
                var v = FiniteValues.ToList();
                return v.Count == 0 ? null : v.Min();
            }
        }
        public double? MaxValue
        {
            get
            {
                var v = FiniteValues.ToList();
                return v.Count == 0 ? null : v.Max();
            }
        }
        public double? Average
        {
            get
            {
                var v = FiniteValues.ToList();
                return v.Count == 0 ? null : v.Average();
            }
        }
        public double? PeakToPeak => MinValue is double mn && MaxValue is double mx ? mx - mn : null;

        public List<DataPoint> SampledPoints(int maxPoints = 2000)
        {
            if (maxPoints <= 0 || Points.Count <= maxPoints) return Points.ToList();
            double stride = (Points.Count - 1) / (double)(maxPoints - 1);
            var result = new List<DataPoint>(maxPoints);
            for (int i = 0; i < maxPoints; i++)
            {
                int index = (int)Math.Round(i * stride);
                result.Add(Points[Math.Min(index, Points.Count - 1)]);
            }
            return result;
        }

        public string CsvString()
        {
            var sb = new StringBuilder();
            sb.AppendLine("timestamp,value,unit,display,plot_value,plot_unit,plot_full_scale,plot_lower_bound,mode,range");
            foreach (var p in Points)
            {
                string t = p.Timestamp.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                string display = p.Display.Replace("\"", "\"\"");
                sb.AppendLine($"{t},{p.Value},{p.Unit},\"{display}\",{p.PlotValue},{p.PlotUnit},{p.PlotFullScale},{p.PlotLowerBound},{p.ModeRaw},{p.RangeIndex}");
            }
            return sb.ToString();
        }
    }

    public sealed class SessionStore : ObservableObject
    {
        public ObservableCollection<MeasurementSession> Sessions { get; } = new();
        public ObservableCollection<DataPoint> CurrentPoints { get; } = new();

        private bool isLogging;
        public bool IsLogging { get => isLogging; set => Set(ref isLogging, value); }

        private double? liveMin, liveMax;
        public double? LiveMin { get => liveMin; set => Set(ref liveMin, value); }
        public double? LiveMax { get => liveMax; set => Set(ref liveMax, value); }

        public string? LogFingerprint { get; set; }

        private static readonly string SavePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "121GW", "sessions.json");

        public SessionStore() => Load();

        public void StartLogging()
        {
            CurrentPoints.Clear();
            LiveMin = LiveMax = null;
            LogFingerprint = null;
            IsLogging = true;
        }

        public void StopLogging() => IsLogging = false;

        public void DiscardCurrent()
        {
            CurrentPoints.Clear();
            LiveMin = LiveMax = null;
            LogFingerprint = null;
            IsLogging = false;
        }

        public bool Append(PacketV2 packet)
        {
            double v = packet.MainValue;
            if (!IsLogging || !double.IsFinite(v)) return true;
            string fp = packet.MeasureFingerprint;
            if (LogFingerprint != null && LogFingerprint != fp && CurrentPoints.Count > 0)
            {
                IsLogging = false;
                return false;
            }
            LogFingerprint ??= fp;
            var pt = new DataPoint
            {
                Value = v,
                Unit = packet.MainUnit,
                Display = packet.DisplayString,
                PlotValue = packet.GraphValue,
                PlotUnit = packet.GraphUnit,
                PlotFullScale = packet.GraphFullScale,
                PlotLowerBound = packet.GraphLowerBound,
                ModeRaw = packet.ModeRaw,
                RangeIndex = packet.MainRangeIndex,
                TemperatureValue = packet.SubIsTemperature && double.IsFinite(packet.SubValue) ? packet.SubValue : null,
                TemperatureUnit = packet.SubIsTemperature ? packet.SubUnit : null
            };
            CurrentPoints.Add(pt);
            if (double.IsFinite(pt.PlotValue))
            {
                if (LiveMin is null || pt.PlotValue < LiveMin) LiveMin = pt.PlotValue;
                if (LiveMax is null || pt.PlotValue > LiveMax) LiveMax = pt.PlotValue;
            }
            return true;
        }

        public void SaveCurrentSession(string name, string notes = "")
        {
            if (CurrentPoints.Count == 0) return;
            var session = new MeasurementSession
            {
                Name = name,
                Points = CurrentPoints.ToList(),
                Notes = notes
            };
            Sessions.Insert(0, session);
            Persist();
            CurrentPoints.Clear();
            LiveMin = LiveMax = null;
            LogFingerprint = null;
            IsLogging = false;
        }

        public void Delete(MeasurementSession session)
        {
            Sessions.Remove(session);
            Persist();
        }

        public void UpdateNotes(MeasurementSession session, string notes)
        {
            session.Notes = notes;
            Persist();
        }

        public void ClearAll()
        {
            Sessions.Clear();
            Persist();
        }

        public void Persist()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
                File.WriteAllText(SavePath, JsonSerializer.Serialize(Sessions.ToList(), new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* ignore persist errors */ }
        }

        public void Load()
        {
            try
            {
                if (!File.Exists(SavePath)) return;
                var list = JsonSerializer.Deserialize<List<MeasurementSession>>(File.ReadAllText(SavePath));
                if (list == null) return;
                Sessions.Clear();
                foreach (var s in list) Sessions.Add(s);
            }
            catch { }
        }

        public string? ExportCsv(MeasurementSession session)
        {
            try
            {
                string name = session.Name.Replace(' ', '_').Replace('/', '-');
                string path = Path.Combine(Path.GetTempPath(), name + ".csv");
                File.WriteAllText(path, session.CsvString(), Encoding.UTF8);
                return path;
            }
            catch { return null; }
        }
    }
}
