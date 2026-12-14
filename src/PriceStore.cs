using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace StrompreisRadar
{
    class FcEntry { public double V; public long Made; }
    class AccEntry { public string Day; public double Mae, Bias; public int N; }

    class NewsItem
    {
        public long Time;
        public string Kind, Text;
        public bool Unread;
        public bool Popup;       // nur zur Laufzeit
        public long PopupUntil;  // nur zur Laufzeit
    }

    class DayStat
    {
        public DateTime Day;
        public long Start, End;
        public int Slots, Actual, Fc;
        public double Avg = double.NaN, Min = double.NaN, Max = double.NaN;
        public long MinT, MaxT;
        public bool Complete { get { return Slots > 0 && Actual == Slots; } }
        public bool Covered { get { return Slots > 0 && Actual + Fc == Slots; } }
        public bool Any { get { return Actual + Fc > 0; } }
    }

    class Window { public long Start, End; public double Avg; public bool AnyFc; }

    // Alle Preise intern als Börsenpreis netto in ct/kWh je Viertelstunde (Schlüssel: Unix-Sekunden Slotbeginn)
    class PriceStore
    {
        public SortedDictionary<long, double> Actual = new SortedDictionary<long, double>();
        public SortedDictionary<long, FcEntry> Forecast = new SortedDictionary<long, FcEntry>();
        public long LastActualOk, LastForecastOk;
        public string ActualError, ForecastError;
        public List<NewsItem> News = new List<NewsItem>();
        public Dictionary<string, long> Fired = new Dictionary<string, long>();
        public Dictionary<string, double> Baselines = new Dictionary<string, double>();
        public List<AccEntry> Accuracy = new List<AccEntry>();

        public bool TryGet(long t, out double v, out bool fc)
        {
            if (Actual.TryGetValue(t, out v)) { fc = false; return true; }
            FcEntry e;
            if (Forecast.TryGetValue(t, out e)) { v = e.V; fc = true; return true; }
            fc = false;
            return false;
        }

        public long KnownEnd { get { return Actual.Count == 0 ? 0 : Actual.Keys.Last() + 900; } }

        public long DataEnd
        {
            get
            {
                long a = KnownEnd;
                long f = Forecast.Count == 0 ? 0 : Forecast.Keys.Last() + 900;
                return Math.Max(a, f);
            }
        }

        public bool HasForecastAfter(long t)
        {
            return Forecast.Count > 0 && Forecast.Keys.Last() >= t;
        }

        public DayStat Day(DateTime d)
        {
            DayStat s = new DayStat();
            s.Day = d.Date;
            s.Start = Tz.DayStart(d);
            s.End = Tz.DayEnd(d);
            s.Slots = (int)((s.End - s.Start) / 900);
            double sum = 0;
            int n = 0;
            for (long t = s.Start; t < s.End; t += 900)
            {
                double v; bool fc;
                if (!TryGet(t, out v, out fc)) continue;
                if (fc) s.Fc++; else s.Actual++;
                sum += v;
                n++;
                if (n == 1 || v < s.Min) { s.Min = v; s.MinT = t; }
                if (n == 1 || v > s.Max) { s.Max = v; s.MaxT = t; }
            }
            if (n > 0) s.Avg = sum / n;
            return s;
        }

        public void MinMax(long from, long to, out double mn, out double mx)
        {
            mn = double.NaN; mx = double.NaN;
            bool any = false;
            for (long t = Tz.Slot(from); t < to; t += 900)
            {
                double v; bool fc;
                if (!TryGet(t, out v, out fc)) continue;
                if (!any || v < mn) mn = v;
                if (!any || v > mx) mx = v;
                any = true;
            }
        }

        // Günstigstes zusammenhängendes Fenster (len Viertelstunden) mit Beginn in [from, to - len]
        public Window CheapestWindow(long from, long to, int len, bool actualOnly)
        {
            Window best = null;
            if (len < 1) len = 1;
            for (long st = Tz.Slot(from); st + len * 900L <= to; st += 900)
            {
                double sum = 0;
                bool ok = true, anyFc = false;
                for (int i = 0; i < len; i++)
                {
                    double v; bool fc;
                    if (!TryGet(st + i * 900L, out v, out fc) || (actualOnly && fc)) { ok = false; break; }
                    sum += v;
                    if (fc) anyFc = true;
                }
                if (!ok) continue;
                double avg = sum / len;
                if (best == null || avg < best.Avg - 1e-9)
                    best = new Window { Start = st, End = st + len * 900L, Avg = avg, AnyFc = anyFc };
            }
            return best;
        }

        public int UnreadCount()
        {
            int n = 0;
            foreach (NewsItem x in News) if (x.Unread) n++;
            return n;
        }

        public bool MarkAllRead()
        {
            bool changed = false;
            foreach (NewsItem x in News) if (x.Unread) { x.Unread = false; changed = true; }
            return changed;
        }

        public void Apply(FetchBundle b, long now)
        {
            if (b.Actual != null)
            {
                foreach (KeyValuePair<long, double> kv in b.Actual) Actual[kv.Key] = kv.Value;
                LastActualOk = now;
                ActualError = null;
            }
            if (b.ActualError != null) ActualError = b.ActualError;
            if (b.Known != null)
            {
                // Rückfallebene: bekannte Börsenpreise aus der Prognose-API, falls Energy-Charts sie (noch) nicht liefert
                foreach (KeyValuePair<long, double> kv in b.Known)
                    if (!Actual.ContainsKey(kv.Key)) Actual[kv.Key] = kv.Value;
            }
            if (b.Forecast != null)
            {
                foreach (KeyValuePair<long, double> kv in b.Forecast)
                    if (!Actual.ContainsKey(kv.Key)) Forecast[kv.Key] = new FcEntry { V = kv.Value, Made = now };
                LastForecastOk = now;
                ForecastError = null;
            }
            if (b.ForecastError != null) ForecastError = b.ForecastError;
            Prune(now);
        }

        void Prune(long now)
        {
            long cut = Tz.DayStart(Tz.LocalDate(now).AddDays(-2));
            foreach (long k in Actual.Keys.Where(k => k < cut).ToList()) Actual.Remove(k);
            foreach (long k in Forecast.Keys.Where(k => k < cut).ToList()) Forecast.Remove(k);
            foreach (string k in Fired.Where(kv => now - kv.Value > 14 * 86400L).Select(kv => kv.Key).ToList()) Fired.Remove(k);
            string todayKey = "b:" + Tz.LocalDate(now).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            foreach (string k in Baselines.Keys.Where(k => string.CompareOrdinal(k, todayKey) <= 0).ToList()) Baselines.Remove(k);
            if (News.Count > 50) News.RemoveRange(50, News.Count - 50);
            if (Accuracy.Count > 30) Accuracy.RemoveRange(0, Accuracy.Count - 30);
        }

        // ---------- Speichern / Laden ----------

        public void Save(string path)
        {
            try
            {
                Dictionary<string, object> r = new Dictionary<string, object>();
                List<object> a = new List<object>();
                foreach (KeyValuePair<long, double> kv in Actual) a.Add(new List<object> { kv.Key, Math.Round(kv.Value, 4) });
                r["actual"] = a;
                List<object> f = new List<object>();
                foreach (KeyValuePair<long, FcEntry> kv in Forecast) f.Add(new List<object> { kv.Key, Math.Round(kv.Value.V, 4), kv.Value.Made });
                r["forecast"] = f;
                r["lastActualOk"] = LastActualOk;
                r["lastForecastOk"] = LastForecastOk;
                List<object> n = new List<object>();
                foreach (NewsItem x in News)
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["t"] = x.Time; d["k"] = x.Kind; d["x"] = x.Text; d["u"] = x.Unread;
                    n.Add(d);
                }
                r["news"] = n;
                Dictionary<string, object> fired = new Dictionary<string, object>();
                foreach (KeyValuePair<string, long> kv in Fired) fired[kv.Key] = kv.Value;
                r["fired"] = fired;
                Dictionary<string, object> bl = new Dictionary<string, object>();
                foreach (KeyValuePair<string, double> kv in Baselines) bl[kv.Key] = kv.Value;
                r["baselines"] = bl;
                List<object> acc = new List<object>();
                foreach (AccEntry e in Accuracy)
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["d"] = e.Day; d["mae"] = e.Mae; d["bias"] = e.Bias; d["n"] = e.N;
                    acc.Add(d);
                }
                r["accuracy"] = acc;
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, Json.Write(r), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex) { Log.Write("Zustand nicht speicherbar: " + ex.Message); }
        }

        public static PriceStore Load(string path)
        {
            PriceStore s = new PriceStore();
            if (!File.Exists(path)) return s;
            try
            {
                Dictionary<string, object> r = (Dictionary<string, object>)Json.Parse(File.ReadAllText(path, Encoding.UTF8));
                List<object> a = Json.Get(r, "actual") as List<object>;
                if (a != null) foreach (object o in a) { List<object> p = (List<object>)o; s.Actual[Json.L(p[0])] = Json.D(p[1]); }
                List<object> f = Json.Get(r, "forecast") as List<object>;
                if (f != null) foreach (object o in f) { List<object> p = (List<object>)o; s.Forecast[Json.L(p[0])] = new FcEntry { V = Json.D(p[1]), Made = Json.L(p[2]) }; }
                if (Json.Get(r, "lastActualOk") != null) s.LastActualOk = Json.L(r["lastActualOk"]);
                if (Json.Get(r, "lastForecastOk") != null) s.LastForecastOk = Json.L(r["lastForecastOk"]);
                List<object> n = Json.Get(r, "news") as List<object>;
                if (n != null)
                    foreach (object o in n)
                    {
                        Dictionary<string, object> d = (Dictionary<string, object>)o;
                        s.News.Add(new NewsItem { Time = Json.L(d["t"]), Kind = (string)d["k"], Text = (string)d["x"], Unread = (bool)d["u"] });
                    }
                Dictionary<string, object> fired = Json.Get(r, "fired") as Dictionary<string, object>;
                if (fired != null) foreach (KeyValuePair<string, object> kv in fired) s.Fired[kv.Key] = Json.L(kv.Value);
                Dictionary<string, object> bl = Json.Get(r, "baselines") as Dictionary<string, object>;
                if (bl != null) foreach (KeyValuePair<string, object> kv in bl) s.Baselines[kv.Key] = Json.D(kv.Value);
                List<object> acc = Json.Get(r, "accuracy") as List<object>;
                if (acc != null)
                    foreach (object o in acc)
                    {
                        Dictionary<string, object> d = (Dictionary<string, object>)o;
                        s.Accuracy.Add(new AccEntry { Day = (string)d["d"], Mae = Json.D(d["mae"]), Bias = Json.D(d["bias"]), N = (int)Json.L(d["n"]) });
                    }
            }
            catch (Exception ex)
            {
                Log.Write("Zustandsdatei defekt, starte neu: " + ex.Message);
                try { File.Copy(path, path + ".defekt", true); } catch { }
                return new PriceStore();
            }
            return s;
        }
    }
}
