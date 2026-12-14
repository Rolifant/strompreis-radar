using System;
using System.Collections.Generic;
using System.Globalization;

namespace StrompreisRadar
{
    // Erkennt Neuigkeiten. Jede Neuigkeit wird nur einmal gemeldet (Schlüssel in PriceStore.Fired).
    static class NewsEngine
    {
        const long H = 3600;

        public static List<NewsItem> Evaluate(PriceStore st, Settings cfg, long now, bool forecastFresh)
        {
            List<NewsItem> res = new List<NewsItem>();
            DateTime today = Tz.LocalDate(now);
            long slot = Tz.Slot(now);

            // 1) Neue Day-Ahead-Preise für morgen veröffentlicht
            for (int k = 0; k <= 1; k++)
            {
                DateTime d = today.AddDays(k);
                DayStat ds = st.Day(d);
                if (!ds.Complete) continue;
                string key = "da:" + Key(d);
                if (st.Fired.ContainsKey(key)) continue;
                st.Fired[key] = now;
                if (k == 0) continue;   // heute: nur vormerken, keine Meldung
                string txt = "Day-Ahead-Preise für " + Fmt.Day(d) + " sind da: Ø " + Fmt.P(cfg.Display(ds.Avg))
                    + " ct, Spanne " + Fmt.P(cfg.Display(ds.Min)) + " bis " + Fmt.P(cfg.Display(ds.Max)) + " ct.";
                Window w = st.CheapestWindow(ds.Start, ds.End, cfg.WindowHours * 4, true);
                if (w != null)
                    txt += " Günstigstes " + cfg.WindowHours + "-h-Fenster " + Fmt.T(w.Start) + "–" + Fmt.TEnd(w.End)
                        + " (Ø " + Fmt.P(cfg.Display(w.Avg)) + " ct).";
                AccEntry acc = Accuracy(st, ds);
                if (acc != null)
                {
                    st.Accuracy.RemoveAll(x => x.Day == acc.Day);
                    st.Accuracy.Add(acc);
                    txt += " Die Prognose lag im Mittel " + Fmt.P(cfg.DisplayDelta(acc.Mae)) + " ct daneben.";
                }
                res.Add(Make(st, "dayahead", txt, now, cfg.PopDayAhead, now + 12 * H));
            }

            double cur; bool curFc;
            bool hasCur = st.TryGet(slot, out cur, out curFc);

            // 2) Günstigstes Fenster (bekannte Preise, nächste 24 h) beginnt bald
            {
                Window w = st.CheapestWindow(slot, slot + 24 * H, cfg.WindowHours * 4, true);
                if (w != null && hasCur && w.Start > now && w.Start - now <= cfg.LeadMinutes * 60L && cur - w.Avg >= 1.0)
                {
                    string key = "cw:" + w.Start;
                    if (!st.Fired.ContainsKey(key))
                    {
                        st.Fired[key] = now;
                        string txt = "Günstigstes " + cfg.WindowHours + "-h-Fenster der bekannten Preise beginnt um " + Fmt.T(w.Start)
                            + ": bis " + Fmt.TEnd(w.End) + ", Ø " + Fmt.P(cfg.Display(w.Avg)) + " ct (jetzt " + Fmt.P(cfg.Display(cur)) + " ct).";
                        res.Add(Make(st, "cheap", txt, now, cfg.PopCheapWindow, w.Start));
                    }
                }
            }

            // 3) Endpreis fällt unter die Günstig-Schwelle
            {
                double thr = cfg.SpotFromGross(cfg.CheapThresholdCt);
                for (long t = slot + 900; t - now <= cfg.LeadMinutes * 60L; t += 900)
                {
                    double v, pv; bool fc, pfc;
                    if (!st.TryGet(t, out v, out fc) || fc) break;
                    if (!st.TryGet(t - 900, out pv, out pfc) || pfc) continue;
                    if (!(v <= thr && pv > thr)) continue;
                    string key = "bt:" + t;
                    if (st.Fired.ContainsKey(key)) break;
                    st.Fired[key] = now;
                    long end = t; double mn = v; long mnT = t;
                    while (true)
                    {
                        double x; bool xf;
                        if (!st.TryGet(end, out x, out xf) || xf || x > thr) break;
                        if (x < mn) { mn = x; mnT = end; }
                        end += 900;
                    }
                    string txt = "Ab " + Fmt.T(t) + " liegt der Endpreis unter deiner Schwelle von " + Fmt.P(cfg.CheapThresholdCt)
                        + " ct: bis " + Fmt.TEnd(end) + ", Tiefstwert " + Fmt.P(cfg.Gross(mn)) + " ct um " + Fmt.T(mnT) + ".";
                    res.Add(Make(st, "threshold", txt, now, cfg.PopBelowThreshold, t));
                    break;
                }
            }

            // 4) Negative Börsenpreise (nur bekannte Preise)
            for (int k = 0; k <= 1; k++)
            {
                DateTime d = today.AddDays(k);
                long s0 = Tz.DayStart(d), s1 = Tz.DayEnd(d);
                long first = 0, last = 0, mnT = 0; double mn = 0; bool found = false;
                for (long t = s0; t < s1; t += 900)
                {
                    double v;
                    if (!st.Actual.TryGetValue(t, out v) || v >= 0) continue;
                    if (!found) { first = t; mn = v; mnT = t; found = true; }
                    last = t;
                    if (v < mn) { mn = v; mnT = t; }
                }
                if (!found || last + 900 <= now) continue;
                string key = "neg:" + Key(d);
                if (st.Fired.ContainsKey(key)) continue;
                st.Fired[key] = now;
                string txt = "Negative Börsenpreise am " + Fmt.Day(d) + " zwischen " + Fmt.T(first) + " und " + Fmt.TEnd(last + 900)
                    + ", Tiefstwert " + Fmt.P(mn) + " ct netto um " + Fmt.T(mnT) + " (Endpreis ca. " + Fmt.P(cfg.Gross(mn)) + " ct).";
                res.Add(Make(st, "negative", txt, now, cfg.PopNegative, Math.Min(now + 12 * H, last + 900)));
            }

            // 5) Prognose für einen kommenden Tag hat sich deutlich verschoben
            if (forecastFresh)
            {
                for (int k = 1; k <= 4; k++)
                {
                    DateTime d = today.AddDays(k);
                    DayStat ds = st.Day(d);
                    if (ds.Actual > 0 || !ds.Covered) continue;
                    string key = "b:" + Key(d);
                    double baseV;
                    if (!st.Baselines.TryGetValue(key, out baseV)) { st.Baselines[key] = ds.Avg; continue; }
                    double diff = cfg.DisplayDelta(ds.Avg - baseV);
                    if (Math.Abs(diff) < cfg.ForecastShiftCt) continue;
                    st.Baselines[key] = ds.Avg;
                    string txt = "Prognose für " + Fmt.Day(d) + (diff < 0 ? " deutlich gesunken" : " deutlich gestiegen") + ": Ø "
                        + Fmt.P(cfg.Display(ds.Avg)) + " ct (zuvor " + Fmt.P(cfg.Display(baseV)) + " ct).";
                    res.Add(Make(st, "forecast", txt, now, cfg.PopForecastShift, now + 12 * H));
                }
            }
            // wichtigste Meldung eines Durchlaufs (zuerst erzeugt) steht oben
            for (int i = res.Count - 1; i >= 0; i--) st.News.Insert(0, res[i]);
            if (st.News.Count > 50) st.News.RemoveRange(50, st.News.Count - 50);
            return res;
        }

        static string Key(DateTime d) { return d.ToString("yyyyMMdd", CultureInfo.InvariantCulture); }

        static NewsItem Make(PriceStore st, string kind, string text, long now, bool popup, long until)
        {
            NewsItem n = new NewsItem { Time = now, Kind = kind, Text = text, Unread = true, Popup = popup, PopupUntil = until };
            Log.Write("Neuigkeit: " + text);
            return n;
        }

        // Vergleicht die letzte echte Prognose (vor Veröffentlichung) mit den veröffentlichten Preisen
        static AccEntry Accuracy(PriceStore st, DayStat ds)
        {
            double sumAbs = 0, sum = 0;
            int n = 0;
            for (long t = ds.Start; t < ds.End; t += 900)
            {
                FcEntry e; double a;
                if (!st.Forecast.TryGetValue(t, out e) || !st.Actual.TryGetValue(t, out a)) continue;
                if (ds.Start - e.Made > 48 * H) continue;
                sumAbs += Math.Abs(e.V - a);
                sum += e.V - a;
                n++;
            }
            if (n < ds.Slots * 0.8) return null;
            return new AccEntry { Day = Key(ds.Day), Mae = sumAbs / n, Bias = sum / n, N = n };
        }
    }
}
