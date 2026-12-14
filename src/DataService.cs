using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace StrompreisRadar
{
    class FetchBundle
    {
        public SortedDictionary<long, double> Actual;    // Energy-Charts (amtliche Day-Ahead-Ergebnisse)
        public string ActualError;
        public bool ForecastRequested;
        public SortedDictionary<long, double> Known;     // EpexPredictor: bereits bekannte Preise
        public SortedDictionary<long, double> Forecast;  // EpexPredictor: Prognose
        public string ForecastError;
    }

    static class DataService
    {
        public const string EnergyChartsUrl = "https://api.energy-charts.info/price?bzn=DE-LU";
        public const string PredictorUrl = "https://epexpredictor.batzill.com/prices?region=DE&unit=CT_PER_KWH";

        public static FetchBundle FetchAll(bool withForecast)
        {
            FetchBundle b = new FetchBundle();
            b.ForecastRequested = withForecast;
            try { b.Actual = FetchEnergyCharts(); }
            catch (Exception ex) { b.ActualError = Short(ex); }
            if (withForecast)
            {
                try { FetchPredictor(b); }
                catch (Exception ex) { b.ForecastError = Short(ex); }
            }
            return b;
        }

        static string Short(Exception ex)
        {
            WebException we = ex as WebException;
            if (we != null && we.Response is HttpWebResponse)
                return "HTTP " + (int)((HttpWebResponse)we.Response).StatusCode;
            return ex.Message;
        }

        static string Get(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 25000;
            req.ReadWriteTimeout = 25000;
            req.UserAgent = "StrompreisRadar/" + Program.AppVersion + " (Windows-Desktop, private Nutzung)";
            req.Accept = "application/json";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        // Day-Ahead-Ergebnisse DE-LU, Quelle Bundesnetzagentur | SMARD.de (CC BY 4.0) via Energy-Charts (Fraunhofer ISE)
        static SortedDictionary<long, double> FetchEnergyCharts()
        {
            DateTime today = Tz.LocalDate(Tz.Now());
            string url = EnergyChartsUrl + "&start=" + today.AddDays(-1).ToString("yyyy-MM-dd") + "&end=" + today.AddDays(1).ToString("yyyy-MM-dd");
            Dictionary<string, object> d = Json.Parse(Get(url)) as Dictionary<string, object>;
            List<object> ts = Json.Get(d, "unix_seconds") as List<object>;
            List<object> ps = Json.Get(d, "price") as List<object>;
            if (ts == null || ps == null || ts.Count != ps.Count) throw new Exception("unerwartetes Antwortformat");
            string unit = (Json.Get(d, "unit") as string) ?? "EUR / MWh";
            double factor = UnitFactor(unit);
            SortedDictionary<long, double> res = new SortedDictionary<long, double>();
            long prevStep = 900;
            for (int i = 0; i < ts.Count; i++)
            {
                if (ps[i] == null) continue;
                long t = Json.L(ts[i]);
                double v = Json.D(ps[i]) * factor;
                long step = i + 1 < ts.Count ? Json.L(ts[i + 1]) - t : prevStep;
                if (step <= 0 || step > 3600) step = prevStep;
                prevStep = step;
                if (step == 3600) { for (int k = 0; k < 4; k++) res[t + k * 900] = v; }   // ältere Stundenwerte auf Viertelstunden verteilen
                else res[Tz.Slot(t)] = v;
            }
            if (res.Count == 0) throw new Exception("keine Preise geliefert");
            return res;
        }

        static double UnitFactor(string unit)
        {
            string u = unit.ToUpperInvariant().Replace(" ", "");
            if (u.Contains("EUR/MWH")) return 0.1;     // €/MWh -> ct/kWh
            if (u.Contains("CT/KWH")) return 1.0;
            if (u.Contains("EUR/KWH")) return 100.0;
            return 0.1;
        }

        // Prognose: EpexPredictor (b3nn0, statistisches LightGBM-Modell, Wetterdaten Open-Meteo); Fair Use, ohne Gewähr
        static void FetchPredictor(FetchBundle b)
        {
            long start = Tz.DayStart(Tz.LocalDate(Tz.Now()));
            string url = PredictorUrl + "&startTs=" + Uri.EscapeDataString(Tz.IsoUtc(start));
            Dictionary<string, object> d = Json.Parse(Get(url)) as Dictionary<string, object>;
            List<object> prices = Json.Get(d, "prices") as List<object>;
            if (prices == null) throw new Exception("unerwartetes Antwortformat");
            string ku = Json.Get(d, "knownUntil") as string;
            long knownUntil = string.IsNullOrEmpty(ku) ? long.MinValue : Tz.FromIso(ku);
            b.Known = new SortedDictionary<long, double>();
            b.Forecast = new SortedDictionary<long, double>();
            foreach (object o in prices)
            {
                Dictionary<string, object> p = o as Dictionary<string, object>;
                if (p == null) continue;
                object sa = Json.Get(p, "startsAt"), tot = Json.Get(p, "total");
                if (sa == null || tot == null) continue;
                long t = Tz.Slot(Tz.FromIso((string)sa));
                double v = Json.D(tot);
                if (t <= knownUntil) b.Known[t] = v; else b.Forecast[t] = v;
            }
        }
    }
}
