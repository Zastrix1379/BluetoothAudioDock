using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BatteryBar
{
    internal struct HistoryPoint
    {
        internal readonly DateTime Time;
        internal readonly int Level;
        internal readonly bool Charging;

        internal HistoryPoint(DateTime time, int level, bool charging)
        {
            Time = time;
            Level = level;
            Charging = charging;
        }
    }

    internal struct ActiveChartPoint
    {
        internal readonly double Hour;
        internal readonly int Level;
        internal readonly bool Charging;
        internal readonly bool Jump;

        internal ActiveChartPoint(double hour, int level, bool charging, bool jump)
        {
            Hour = hour;
            Level = level;
            Charging = charging;
            Jump = jump;
        }
    }

    // 电量历史：每次刷新向 %LOCALAPPDATA%\BatteryBarDeviceEdition\history.csv 追加一行，保留 7 天。
    // 行格式：时间,电量,充电(0/1),设备ID（ID 放最后，避免其中的特殊字符影响解析）
    internal sealed class History
    {
        private static readonly TimeSpan Keep = TimeSpan.FromDays(7);
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss";
        private readonly bool demo;
        private readonly string file;
        private readonly Dictionary<string, List<HistoryPoint>> points =
            new Dictionary<string, List<HistoryPoint>>(StringComparer.OrdinalIgnoreCase);
        private readonly object sync = new object();

        internal History(bool demo)
        {
            this.demo = demo;
            file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BatteryBarDeviceEdition", "history.csv");
            if (demo) Seed();
            else Load();
        }

        internal string FilePath { get { return file; } }

        private void Load()
        {
            try
            {
                if (!File.Exists(file)) return;
                DateTime cutoff = DateTime.Now - Keep;
                bool trimmed = false;
                foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    string[] parts = line.Split(new[] { ',' }, 4);
                    DateTime time;
                    int level;
                    if (parts.Length != 4 || parts[3].Length == 0 ||
                        !DateTime.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time) ||
                        !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out level) || level < 0 || level > 100)
                    {
                        trimmed = true;
                        continue;
                    }
                    if (time < cutoff) { trimmed = true; continue; }
                    Add(parts[3], new HistoryPoint(time, level, parts[2] == "1"));
                }
                if (trimmed) Rewrite();
            }
            catch (Exception) { }
        }

        private void Rewrite()
        {
            var lines = new List<string>();
            foreach (var pair in points)
                foreach (HistoryPoint point in pair.Value)
                    lines.Add(Format(pair.Key, point));
            lines.Sort(StringComparer.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, lines, new UTF8Encoding(false));
        }

        private static string Format(string id, HistoryPoint point)
        {
            return point.Time.ToString(TimeFormat, CultureInfo.InvariantCulture) + "," +
                point.Level.ToString(CultureInfo.InvariantCulture) + "," + (point.Charging ? "1" : "0") + "," + id;
        }

        private void Add(string id, HistoryPoint point)
        {
            List<HistoryPoint> list;
            if (!points.TryGetValue(id, out list))
            {
                list = new List<HistoryPoint>();
                points.Add(id, list);
            }
            list.Add(point);
        }

        internal void Record(IEnumerable<Reading> readings)
        {
            if (demo) return;
            DateTime now = DateTime.Now;
            DateTime cutoff = now - Keep;
            var lines = new List<string>();
            lock (sync)
            {
                foreach (Reading reading in readings)
                {
                    if (!reading.Level.HasValue || string.IsNullOrEmpty(reading.Id) || !reading.Updated.HasValue) continue;
                    var point = new HistoryPoint(now, reading.Level.Value, reading.Charging);
                    Add(reading.Id, point);
                    lines.Add(Format(reading.Id, point));
                }
                foreach (List<HistoryPoint> list in points.Values) list.RemoveAll(p => p.Time < cutoff);
            }
            if (lines.Count == 0) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.AppendAllLines(file, lines, new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        internal List<HistoryPoint> Points(string id, TimeSpan span)
        {
            lock (sync)
            {
                List<HistoryPoint> list;
                if (id == null || !points.TryGetValue(id, out list)) return new List<HistoryPoint>();
                DateTime cutoff = DateTime.Now - span;
                return list.Where(p => p.Time >= cutoff).ToList();
            }
        }

        // 根据最近 7 天内的“实际在线掉电段”估算剩余使用小时数：
        // - 跳过充电段，以及间隔超过 40 分钟的离线/休眠空白（不把关机过夜算进使用时间）
        // - 合并多次在线使用区间并按时间远近加权（近期权重更高）
        // - 累计在线掉电不足 3% 或在线时长不足 0.5 小时时不估算
        internal static double? HoursLeft(IList<HistoryPoint> list)
        {
            if (list == null || list.Count < 2) return null;
            HistoryPoint latest = list[list.Count - 1];
            if (latest.Charging) return null;

            double weightedHours = 0, weightedDrop = 0, totalHours = 0;
            int totalDrop = 0;
            int segStart = -1;

            for (int i = 0; i < list.Count; i++)
            {
                HistoryPoint cur = list[i];
                bool split = cur.Charging;
                if (!split && segStart >= 0)
                {
                    HistoryPoint prev = list[i - 1];
                    double gapMin = (cur.Time - prev.Time).TotalMinutes;
                    if (gapMin <= 0 || gapMin > 40 || cur.Level > prev.Level + 1)
                        split = true;
                }

                if (split)
                {
                    if (segStart >= 0)
                        AddSegment(list, segStart, i - 1, latest.Time, ref weightedHours, ref weightedDrop, ref totalHours, ref totalDrop);
                    segStart = cur.Charging ? -1 : i;
                }
                else if (segStart < 0)
                {
                    segStart = i;
                }
            }
            if (segStart >= 0)
                AddSegment(list, segStart, list.Count - 1, latest.Time, ref weightedHours, ref weightedDrop, ref totalHours, ref totalDrop);

            if (totalHours < 0.5 || totalDrop < 3 || weightedDrop <= 0 || weightedHours <= 0) return null;
            return latest.Level / (weightedDrop / weightedHours);
        }

        private static void AddSegment(IList<HistoryPoint> list, int start, int end, DateTime reference,
            ref double weightedHours, ref double weightedDrop, ref double totalHours, ref int totalDrop)
        {
            if (end <= start) return;
            HistoryPoint first = list[start], last = list[end];
            double hours = (last.Time - first.Time).TotalHours;
            if (hours <= 0) return;
            int drop = Math.Max(0, first.Level - last.Level);
            double ageDays = Math.Max(0, (reference - last.Time).TotalDays);
            double weight = Math.Exp(-ageDays / 2.0);
            weightedHours += hours * weight;
            weightedDrop += drop * weight;
            totalHours += hours;
            totalDrop += drop;
        }

        internal string Estimate(string id)
        {
            List<HistoryPoint> list = Points(id, Keep);
            if (list.Count > 0 && list[list.Count - 1].Charging) return "充电中";
            double? hours = HoursLeft(list);
            if (!hours.HasValue) return "预计剩余  数据不足";
            if (hours.Value < 1) return "预计剩余  不到 1 小时";
            return "预计剩余  约 " + Math.Round(hours.Value) + " 小时";
        }

        // 计算最近 24 小时“实际运行时间”（不含充电与离线/休眠空白）内的耗电量。
        internal static bool ActiveDrain(IList<HistoryPoint> list, double targetHours, out double usedHours, out double usedDrop)
        {
            usedHours = 0;
            usedDrop = 0;
            if (list == null || list.Count < 2) return false;

            var segments = new List<KeyValuePair<int, int>>();
            int segStart = -1;
            for (int i = 0; i < list.Count; i++)
            {
                HistoryPoint cur = list[i];
                bool split = cur.Charging;
                if (!split && segStart >= 0)
                {
                    HistoryPoint prev = list[i - 1];
                    double gapMin = (cur.Time - prev.Time).TotalMinutes;
                    if (gapMin <= 0 || gapMin > 40 || cur.Level > prev.Level + 1)
                        split = true;
                }

                if (split)
                {
                    if (segStart >= 0 && i - 1 > segStart) segments.Add(new KeyValuePair<int, int>(segStart, i - 1));
                    segStart = cur.Charging ? -1 : i;
                }
                else if (segStart < 0)
                {
                    segStart = i;
                }
            }
            if (segStart >= 0 && list.Count - 1 > segStart)
                segments.Add(new KeyValuePair<int, int>(segStart, list.Count - 1));

            for (int s = segments.Count - 1; s >= 0 && usedHours < targetHours; s--)
            {
                int start = segments[s].Key, end = segments[s].Value;
                double segHours = (list[end].Time - list[start].Time).TotalHours;
                if (segHours <= 0) continue;
                int segDrop = Math.Max(0, list[start].Level - list[end].Level);
                if (usedHours + segHours >= targetHours)
                {
                    double need = targetHours - usedHours;
                    DateTime cut = list[end].Time.AddHours(-need);
                    int cutIndex = start;
                    while (cutIndex < end && list[cutIndex].Time < cut) cutIndex++;
                    if (cutIndex > start && list[cutIndex].Time > cut)
                    {
                        double span = (list[cutIndex].Time - list[cutIndex - 1].Time).TotalHours;
                        double frac = span > 0 ? (cut - list[cutIndex - 1].Time).TotalHours / span : 0;
                        double levelAtCut = list[cutIndex - 1].Level + (list[cutIndex].Level - list[cutIndex - 1].Level) * frac;
                        usedDrop += Math.Max(0, levelAtCut - list[end].Level);
                    }
                    else
                    {
                        usedDrop += Math.Max(0, list[cutIndex].Level - list[end].Level);
                    }
                    usedHours = targetHours;
                    break;
                }
                usedHours += segHours;
                usedDrop += segDrop;
            }
            return usedHours >= 0.1;
        }

        internal string ActiveDrainText(string id)
        {
            double hours, drop;
            if (!ActiveDrain(Points(id, Keep), 24.0, out hours, out drop)) return "近24h运行耗电  —";
            if (hours >= 23.95) return "近24h运行耗电  " + Math.Round(drop) + "%";
            return "运行 " + hours.ToString("0.#", CultureInfo.InvariantCulture) + "h 耗电  " + Math.Round(drop) + "%";
        }

        // 按“实际使用时间”（剔除 >40 分钟的离线/休眠空白）拼接最近最多 maxHours 小时的曲线点。
        internal List<ActiveChartPoint> ActiveSeries(string id, double maxHours, out double totalHours)
        {
            totalHours = 0;
            var result = new List<ActiveChartPoint>();
            List<HistoryPoint> list = Points(id, Keep);
            if (list.Count < 2) return result;

            var cum = new double[list.Count];
            var gap = new bool[list.Count];
            for (int i = 1; i < list.Count; i++)
            {
                double dt = (list[i].Time - list[i - 1].Time).TotalMinutes;
                if (dt > 0 && dt <= 40) cum[i] = cum[i - 1] + dt / 60.0;
                else { cum[i] = cum[i - 1]; gap[i] = true; }
            }

            double endHour = cum[list.Count - 1];
            if (endHour < 0.05) return result;
            double startHour = Math.Max(0, endHour - maxHours);
            totalHours = endHour - startHour;

            for (int i = 0; i < list.Count; i++)
            {
                if (cum[i] < startHour) continue;
                if (result.Count == 0 && i > 0 && cum[i - 1] < startHour && cum[i] > cum[i - 1])
                {
                    double frac = (startHour - cum[i - 1]) / (cum[i] - cum[i - 1]);
                    int interp = (int)Math.Round(list[i - 1].Level + (list[i].Level - list[i - 1].Level) * frac);
                    result.Add(new ActiveChartPoint(0, interp, list[i].Charging, false));
                }
                bool jump = result.Count > 0 && gap[i] && Math.Abs(list[i].Level - list[i - 1].Level) > 2;
                result.Add(new ActiveChartPoint(cum[i] - startHour, list[i].Level, list[i].Charging, jump));
            }
            return result;
        }

        // 演示模式：生成 24 小时示例曲线
        private void Seed()
        {
            DateTime now = DateTime.Now;
            for (int step = 144; step >= 0; step--)
            {
                DateTime time = now.AddMinutes(-10 * step);
                Add("demo:mouse", new HistoryPoint(time, 64 + (int)Math.Round(step * 24 / 144.0), false));
                if (step > 110) Add("demo:keyboard", new HistoryPoint(time, Math.Min(100, 40 + (144 - step) * 2), true));
                else Add("demo:keyboard", new HistoryPoint(time, 83 + (int)Math.Round(step * 17 / 110.0), false));
            }
        }
    }
}
