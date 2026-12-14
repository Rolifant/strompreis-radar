using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace StrompreisRadar
{
    class Settings
    {
        // Preisberechnung
        public bool ShowGross = true;            // Endpreis brutto statt Börsenpreis netto anzeigen
        public double SurchargeCt = 16.0;        // feste Preisbestandteile je kWh (Netzentgelt, Steuern, Umlagen, Rabot-Anteil)
        public bool SurchargeIsGross = false;    // Aufschlag bereits inkl. MwSt.?
        public double VatPercent = 19.0;
        public double CheapThresholdCt = 30.0;   // Günstig-Schwelle, Endpreis brutto
        public int WindowHours = 3;              // Länge des „günstigsten Fensters"
        public int RangeDays = 2;

        // Wann kommt das Fenster dezent nach vorne?
        public bool PopDayAhead = true;
        public bool PopCheapWindow = true;
        public bool PopBelowThreshold = true;
        public bool PopNegative = true;
        public bool PopForecastShift = true;
        public int LeadMinutes = 30;
        public double ForecastShiftCt = 3.0;
        public int QuietFrom = 22;
        public int QuietTo = 7;
        public bool RespectBusy = true;

        // Fenster
        public bool TrayOnClose = true;
        public bool FirstRunDone = false;
        public bool TrayHintShown = false;
        public int WinX = 0, WinY = 0, WinW = 0, WinH = 0;
        public bool WinMax = false;

        public double Factor { get { return 1.0 + VatPercent / 100.0; } }

        public double Gross(double spot)
        {
            return SurchargeIsGross ? spot * Factor + SurchargeCt : (spot + SurchargeCt) * Factor;
        }

        public double Display(double spot) { return ShowGross ? Gross(spot) : spot; }
        public double DisplayDelta(double spotDelta) { return ShowGross ? spotDelta * Factor : spotDelta; }

        public double SpotFromGross(double g)
        {
            return SurchargeIsGross ? (g - SurchargeCt) / Factor : g / Factor - SurchargeCt;
        }

        public string UnitLong { get { return ShowGross ? "Endpreis brutto" : "Börsenpreis netto"; } }

        public bool InQuietHours(int hour)
        {
            if (QuietFrom == QuietTo) return false;
            if (QuietFrom > QuietTo) return hour >= QuietFrom || hour < QuietTo;
            return hour >= QuietFrom && hour < QuietTo;
        }

        public Settings Clone() { return (Settings)MemberwiseClone(); }

        public static Settings Load(string path)
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(path)) return s;
                Dictionary<string, string> kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string l = line.Trim();
                    if (l.Length == 0 || l.StartsWith("#") || l.StartsWith(";")) continue;
                    int p = l.IndexOf('=');
                    if (p <= 0) continue;
                    kv[l.Substring(0, p).Trim()] = l.Substring(p + 1).Trim();
                }
                foreach (FieldInfo f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    string v;
                    if (!kv.TryGetValue(f.Name, out v)) continue;
                    try
                    {
                        if (f.FieldType == typeof(bool)) f.SetValue(s, v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1");
                        else if (f.FieldType == typeof(int)) f.SetValue(s, int.Parse(v, CultureInfo.InvariantCulture));
                        else if (f.FieldType == typeof(double)) f.SetValue(s, double.Parse(v.Replace(',', '.'), CultureInfo.InvariantCulture));
                        else if (f.FieldType == typeof(string)) f.SetValue(s, v);
                    }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Write("Einstellungen nicht lesbar: " + ex.Message); }
            if (s.WindowHours < 1) s.WindowHours = 1;
            if (s.WindowHours > 12) s.WindowHours = 12;
            if (s.RangeDays != 2 && s.RangeDays != 4 && s.RangeDays != 7) s.RangeDays = 2;
            return s;
        }

        public void Save(string path)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Strompreis-Radar – Einstellungen (wird von der App geschrieben; Dezimalpunkt verwenden)");
                foreach (FieldInfo f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object v = f.GetValue(this);
                    string sv;
                    if (v is bool) sv = (bool)v ? "true" : "false";
                    else if (v is double) sv = ((double)v).ToString("R", CultureInfo.InvariantCulture);
                    else sv = Convert.ToString(v, CultureInfo.InvariantCulture);
                    sb.AppendLine(f.Name + "=" + sv);
                }
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex) { Log.Write("Einstellungen nicht speicherbar: " + ex.Message); }
        }
    }
}
