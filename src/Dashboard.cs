using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace StrompreisRadar
{
    // Momentaufnahme für einen Zeichendurchlauf
    class Ctx
    {
        public Settings Cfg;
        public PriceStore St;
        public long Now, Slot;
        public DateTime Today;
        double lvMin, lvMax;

        public Ctx(Settings c, PriceStore s)
        {
            Cfg = c; St = s;
            Now = Tz.Now(); Slot = Tz.Slot(Now); Today = Tz.LocalDate(Now);
            St.MinMax(Tz.DayStart(Today), Tz.DayStart(Today.AddDays(2)), out lvMin, out lvMax);
        }

        public double D(double spot) { return Cfg.Display(spot); }
        public double DD(double delta) { return Cfg.DisplayDelta(delta); }

        // relative Preislage heute+morgen: 0 = Tiefstwert, 1 = Höchstwert
        public double Level(double spot)
        {
            if (double.IsNaN(lvMin) || lvMax - lvMin < 1e-6) return 0.5;
            return (spot - lvMin) / (lvMax - lvMin);
        }
    }

    class Dashboard : Control
    {
        readonly MainForm F;
        public bool Busy;
        public float ForcedScale;
        Point mousePt = new Point(-10000, -10000);
        float S = 1f;
        readonly List<Hit> hits = new List<Hit>();
        RectangleF plot;
        readonly List<Bar> bars = new List<Bar>();
        float barW;
        int hoverBar = -1;
        string hoverKey = "";
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        readonly StringFormat sf;

        class Hit { public RectangleF R; public string Id; }
        class NewsHit { public RectangleF R; public string Text; }
        readonly List<NewsHit> newsHits = new List<NewsHit>();
        int hoverNews = -1;
        class Bar { public long T; public int N; public double Spot, V; public bool Fc, Has; }

        public Dashboard(MainForm f)
        {
            F = f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        }

        public void SetMouse(Point p) { mousePt = p; }

        protected override void OnPaint(PaintEventArgs e)
        {
            try { Render(e.Graphics, ClientSize.Width, ClientSize.Height); }
            catch (Exception ex) { Log.Write("Zeichnen: " + ex); }
        }

        // ---------------- Schrift- und Formhilfen ----------------

        void ClearFonts()
        {
            foreach (Font f in fonts.Values) f.Dispose();
            fonts.Clear();
        }

        Font Fn(float px) { return Fk("Segoe UI", px); }
        Font Fb(float px) { return Fk("Segoe UI Semibold", px); }

        Font Fk(string fam, float px)
        {
            string k = fam + "|" + px;
            Font f;
            if (fonts.TryGetValue(k, out f)) return f;
            f = new Font(fam, px * S, FontStyle.Regular, GraphicsUnit.Pixel);
            if (fam.EndsWith("Semibold") && f.Name != fam)
            {
                f.Dispose();
                f = new Font("Segoe UI", px * S, FontStyle.Bold, GraphicsUnit.Pixel);
            }
            fonts[k] = f;
            return f;
        }

        SizeF M(Graphics g, string s, Font f) { return g.MeasureString(s, f, PointF.Empty, sf); }

        float Asc(Font f)
        {
            FontFamily ff = f.FontFamily;
            return f.Size * ff.GetCellAscent(f.Style) / ff.GetEmHeight(f.Style);
        }

        float LineH(Graphics g, Font f) { return M(g, "Ag", f).Height; }

        float T(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, sf);
            return x + M(g, s, f).Width;
        }

        float TR(Graphics g, string s, Font f, Color c, float right, float y)
        {
            float w = M(g, s, f).Width;
            T(g, s, f, c, right - w, y);
            return right - w;
        }

        // Text auf Breite kürzen (eigene Ellipse, verhält sich auf allen Plattformen gleich)
        string Fit(Graphics g, string s, Font f, float maxW)
        {
            if (maxW <= 0) return "";
            if (M(g, s, f).Width <= maxW) return s;
            const string ell = "\u2026";
            int lo = 0, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (M(g, s.Substring(0, mid).TrimEnd() + ell, f).Width <= maxW) lo = mid; else hi = mid - 1;
            }
            return lo == 0 ? "" : s.Substring(0, lo).TrimEnd() + ell;
        }

        // erste Variante, die vollständig passt; sonst die letzte gekürzt
        string Pick(Graphics g, string[] variants, Font f, float maxW)
        {
            foreach (string v in variants) if (M(g, v, f).Width <= maxW) return v;
            return Fit(g, variants[variants.Length - 1], f, maxW);
        }

        void TBox(Graphics g, string s, Font f, Color c, RectangleF r, bool alignRight)
        {
            string t = Fit(g, s, f, r.Width);
            if (alignRight) TR(g, t, f, c, r.Right, r.Y); else T(g, t, f, c, r.X, r.Y);
        }

        void TBoxV(Graphics g, string[] variants, Font f, Color c, RectangleF r, bool alignRight)
        {
            string t = Pick(g, variants, f, r.Width);
            if (alignRight) TR(g, t, f, c, r.Right, r.Y); else T(g, t, f, c, r.X, r.Y);
        }

        static GraphicsPath RR(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2;
            if (d > r.Height) d = r.Height;
            if (d > r.Width) d = r.Width;
            if (d < 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void Card(Graphics g, RectangleF r, Color fill, Color border, float bw)
        {
            using (GraphicsPath p = RR(r, 10 * S))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border != Color.Empty) using (Pen pen = new Pen(border, bw)) g.DrawPath(pen, p);
            }
        }

        float Pill(Graphics g, string text, Color col, float x, float y)
        {
            Font f = Fb(11);
            SizeF sz = M(g, text, f);
            RectangleF r = new RectangleF(x, y, sz.Width + 14 * S, sz.Height + 5 * S);
            using (GraphicsPath p = RR(r, r.Height / 2))
            using (SolidBrush b = new SolidBrush(Theme.A(col, 42)))
                g.FillPath(b, p);
            T(g, text, f, col, x + 7 * S, y + 2.5f * S);
            return r.Right;
        }

        float Btn(Graphics g, string label, string id, float right, float y, float h)
        {
            Font f = Fn(12);
            float w = M(g, label, f).Width + 24 * S;
            RectangleF r = new RectangleF(right - w, y, w, h);
            bool hov = r.Contains(mousePt.X, mousePt.Y);
            using (GraphicsPath p = RR(r, 6 * S))
            {
                using (SolidBrush b = new SolidBrush(hov ? Theme.Line : Theme.CardHi)) g.FillPath(b, p);
                using (Pen pen = new Pen(Theme.Line, 1)) g.DrawPath(pen, p);
            }
            T(g, label, f, hov ? Theme.Text : Theme.Muted, r.X + 12 * S, y + (h - LineH(g, f)) / 2);
            hits.Add(new Hit { R = r, Id = id });
            return r.X;
        }

        float Seg(Graphics g, string[] labels, string[] ids, int active, float right, float y, float h)
        {
            Font f = Fn(12);
            float padX = 11 * S;
            float[] w = new float[labels.Length];
            float total = 0;
            for (int i = 0; i < labels.Length; i++) { w[i] = M(g, labels[i], f).Width + 2 * padX; total += w[i]; }
            RectangleF box = new RectangleF(right - total, y, total, h);
            using (GraphicsPath p = RR(box, 6 * S))
            {
                using (SolidBrush b = new SolidBrush(Theme.CardHi)) g.FillPath(b, p);
                using (Pen pen = new Pen(Theme.Line, 1)) g.DrawPath(pen, p);
            }
            float x = box.X;
            float lh = LineH(g, f);
            for (int i = 0; i < labels.Length; i++)
            {
                RectangleF seg = new RectangleF(x, y, w[i], h);
                bool hov = seg.Contains(mousePt.X, mousePt.Y);
                if (i == active)
                {
                    RectangleF inner = new RectangleF(seg.X + 2.5f * S, seg.Y + 2.5f * S, seg.Width - 5 * S, seg.Height - 5 * S);
                    using (GraphicsPath p = RR(inner, 4.5f * S))
                    using (SolidBrush b = new SolidBrush(Theme.A(Theme.Accent, 58)))
                        g.FillPath(b, p);
                }
                Color tc = i == active ? Theme.Text : (hov ? Theme.Text : Theme.Muted);
                T(g, labels[i], f, tc, x + padX, y + (h - lh) / 2);
                hits.Add(new Hit { R = seg, Id = ids[i] });
                x += w[i];
            }
            return box.X;
        }

        // ---------------- Gesamtaufbau ----------------

        public void Render(Graphics g, int W, int H)
        {
            float s = ForcedScale > 0 ? ForcedScale : g.DpiX / 96f;
            if (Math.Abs(s - S) > 0.001f) { S = s; ClearFonts(); }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Bg);
            hits.Clear();
            newsHits.Clear();

            Ctx c = new Ctx(F.Cfg, F.Store);
            float pad = 18 * S;
            int unread = F.Store.UnreadCount();
            if (unread > 0) using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, 0, 0, W, 2.5f * S);

            float y = 14 * S;
            DrawHeader(g, c, new RectangleF(pad, y, W - 2 * pad, 90 * S));
            y += 98 * S;
            DrawTiles(g, c, new RectangleF(pad, y, W - 2 * pad, 76 * S));
            y += 76 * S + 12 * S;
            float footH = 18 * S, newsH = 108 * S;
            float chartH = Math.Max(H - y - newsH - footH - 26 * S, 150 * S);
            DrawChart(g, c, new RectangleF(pad, y, W - 2 * pad, chartH));
            y += chartH + 10 * S;
            DrawNews(g, c, new RectangleF(pad, y, W - 2 * pad, newsH), unread);
            y += newsH + 8 * S;
            DrawFooter(g, new RectangleF(pad, y, W - 2 * pad, footH));
            DrawTooltip(g, c, W, H);
        }

        // ---------------- Kopfbereich ----------------

        void DrawHeader(Graphics g, Ctx c, RectangleF r)
        {
            // rechts: Bedienelemente
            float bh = 28 * S, by = r.Y;
            float rx = r.Right;
            rx = Btn(g, "Einstellungen", "settings", rx, by, bh) - 8 * S;
            rx = Btn(g, Busy ? "Lädt …" : "Aktualisieren", "refresh", rx, by, bh) - 14 * S;
            rx = Seg(g, new string[] { "Endpreis", "Börse" }, new string[] { "mode:gross", "mode:net" }, c.Cfg.ShowGross ? 0 : 1, rx, by, bh) - 10 * S;
            int ri = c.Cfg.RangeDays == 2 ? 0 : (c.Cfg.RangeDays == 4 ? 1 : 2);
            rx = Seg(g, new string[] { "2 Tage", "4 Tage", "7 Tage" }, new string[] { "range:2", "range:4", "range:7" }, ri, rx, by, bh);
            float rightBlockLeft = rx;

            // Statuszeilen unter den Knöpfen
            Font sf11 = Fn(11.5f);
            float sy = by + bh + 11 * S;
            string st1, st2;
            Color c1 = Theme.Muted;
            long lastOk = Math.Max(c.St.LastActualOk, c.St.LastForecastOk);
            if (c.St.ActualError != null && c.St.Actual.Count == 0)
            {
                st1 = "Börsenpreise nicht abrufbar: " + c.St.ActualError; c1 = Theme.Dear;
            }
            else if (c.St.ActualError != null)
            {
                st1 = "Abruf gescheitert (" + c.St.ActualError + ") · Daten von " + (c.St.LastActualOk > 0 ? Fmt.T(c.St.LastActualOk) : "–"); c1 = Theme.Dear;
            }
            else
            {
                st1 = (lastOk > 0 ? "Stand " + Fmt.T(lastOk) : "Noch keine Daten") + (c.St.KnownEnd > 0 ? "  ·  Börsenpreise bis " + Fmt.DayTimeEnd(c.St.KnownEnd) : "");
            }
            if (c.St.ForecastError != null && c.St.Forecast.Count == 0) st2 = "Prognose nicht abrufbar: " + c.St.ForecastError;
            else if (c.St.HasForecastAfter(c.St.KnownEnd)) st2 = "Prognose bis " + Fmt.DayTimeEnd(c.St.DataEnd) + (c.St.LastForecastOk > 0 ? " (berechnet " + Fmt.T(c.St.LastForecastOk) + ")" : "") + (c.St.ForecastError != null ? " · letzter Abruf gescheitert" : "");
            else st2 = "";
            float s1 = TR(g, st1, sf11, c1, r.Right, sy);
            float s2 = st2.Length > 0 ? TR(g, st2, sf11, c.St.ForecastError != null ? Theme.Mid : Theme.Muted, r.Right, sy + 18 * S) : r.Right;
            float limit = Math.Min(rightBlockLeft, Math.Min(s1, s2)) - 24 * S;
            if (!c.Cfg.FirstRunDone)
            {
                string hint = "Aufschlag aus deinem Rabot-Vertrag eintragen ›";
                Font hf = Fn(11.5f);
                float hx = TR(g, hint, hf, Theme.Accent, r.Right, sy + 36 * S);
                hits.Add(new Hit { R = new RectangleF(hx, sy + 36 * S, r.Right - hx, LineH(g, hf)), Id = "settings" });
                limit = Math.Min(limit, hx - 24 * S);
            }

            // links: aktueller Preis
            double cur; bool curFc;
            bool has = c.St.TryGet(c.Slot, out cur, out curFc);
            float x = r.X, y = r.Y;
            T(g, "JETZT  ·  " + Fmt.T(c.Slot) + "–" + Fmt.TEnd(c.Slot + 900) + (curFc ? "  ·  PROGNOSE" : ""), Fn(11.5f), Theme.Muted, x, y + 1 * S);
            Font big = Fb(42);
            float bigY = y + 14 * S;
            float bx = T(g, has ? Fmt.P(c.D(cur)) : "–", big, Theme.Text, x - 1.5f * S, bigY);
            Font uf = Fn(14);
            float uy = bigY + Asc(big) - Asc(uf);
            float ux = T(g, "ct/kWh", uf, Theme.Muted, bx + 7 * S, uy);
            float leftEnd = ux;
            if (has)
            {
                double lv = c.Level(cur);
                string lt = lv < 0.34 ? "günstig" : (lv < 0.67 ? "mittel" : "teuer");
                leftEnd = Pill(g, lt, Theme.Level(lv), ux + 10 * S, uy - 1 * S);
            }
            string sub;
            if (!has) sub = "Für die aktuelle Viertelstunde liegen noch keine Daten vor.";
            else if (c.Cfg.ShowGross)
                sub = "Börse " + Fmt.P(cur) + " ct netto + Aufschlag " + Fmt.P2(c.Cfg.SurchargeCt) + " ct " + (c.Cfg.SurchargeIsGross ? "brutto" : "netto") + ", " + Fmt.P0(c.Cfg.VatPercent) + " % MwSt.";
            else sub = "Day-Ahead-Börsenpreis DE-LU, ohne Aufschlag und Steuern";
            TBox(g, sub, Fn(11.5f), Theme.Muted, new RectangleF(x, y + 72 * S, Math.Max(80 * S, limit - x), 18 * S), false);

            // Mitte: Ausblick, nur wenn Platz
            float mx = Math.Max(leftEnd + 36 * S, x + 330 * S);
            if (has && mx + 210 * S <= limit)
            {
                double nxt; bool nfc;
                long t1 = c.Slot + 3600;
                T(g, "IN 1 STUNDE  ·  " + Fmt.T(t1), Fn(11.5f), Theme.Muted, mx, y + 1 * S);
                if (c.St.TryGet(t1, out nxt, out nfc))
                {
                    Font vf = Fb(24);
                    float vy = y + 19 * S;
                    float vx = T(g, Fmt.P(c.D(nxt)) + (nfc ? "*" : ""), vf, Theme.Text, mx, vy);
                    double dlt = c.DD(nxt - cur);
                    Color dc = dlt < -0.05 ? Theme.Cheap : (dlt > 0.05 ? Theme.Dear : Theme.Muted);
                    float ty = vy + Asc(vf) - 12 * S;
                    float tx = vx + 10 * S;
                    PointF[] tri = dlt < 0
                        ? new PointF[] { new PointF(tx, ty), new PointF(tx + 10 * S, ty), new PointF(tx + 5 * S, ty + 8 * S) }
                        : new PointF[] { new PointF(tx, ty + 8 * S), new PointF(tx + 10 * S, ty + 8 * S), new PointF(tx + 5 * S, ty) };
                    if (Math.Abs(dlt) >= 0.05) using (SolidBrush b = new SolidBrush(dc)) g.FillPolygon(b, tri);
                    T(g, Fmt.P(Math.Abs(dlt)) + " ct", Fn(12.5f), dc, tx + 14 * S, vy + Asc(vf) - Asc(Fn(12.5f)));
                }
                // Rest des Tages
                DayStat ds = c.St.Day(c.Today);
                long dayEnd = Tz.DayEnd(c.Today);
                double mn = double.NaN; long mnT = 0;
                for (long t = c.Slot; t < dayEnd; t += 900)
                {
                    double v; bool fc;
                    if (c.St.TryGet(t, out v, out fc) && (double.IsNaN(mn) || v < mn)) { mn = v; mnT = t; }
                }
                if (!double.IsNaN(mn) && ds.Any)
                    TBox(g, "Tiefster Wert heute noch: " + Fmt.P(c.D(mn)) + " ct um " + Fmt.T(mnT), Fn(11.5f), Theme.Muted, new RectangleF(mx, y + 54 * S, limit - mx, 18 * S), false);
            }
        }

        // ---------------- Kacheln ----------------

        void DrawTiles(Graphics g, Ctx c, RectangleF r)
        {
            float gap = 10 * S;
            float tw = (r.Width - 4 * gap) / 5;
            double cur; bool curFc;
            bool hasCur = c.St.TryGet(c.Slot, out cur, out curFc);

            // 1: günstigstes Fenster in den nächsten 24 h
            Window w = c.St.CheapestWindow(c.Slot, c.Slot + 86400, c.Cfg.WindowHours * 4, false);
            string v1 = "–", s1 = "keine Daten für die nächsten 24 h";
            if (w != null)
            {
                string dayPrefix = Tz.LocalDate(w.Start) == c.Today ? "" : Fmt.DayName(Tz.LocalDate(w.Start)) + " ";
                v1 = w.Start <= c.Now ? "jetzt bis " + Fmt.TEnd(w.End) : dayPrefix + Fmt.T(w.Start) + "–" + Fmt.TEnd(w.End);
                s1 = "Ø " + Fmt.P(c.D(w.Avg)) + " ct" + (w.AnyFc ? " · teils Prognose" : "");
                if (hasCur && cur - w.Avg > 0.05) s1 += " · " + Fmt.P(c.DD(cur - w.Avg)) + " ct unter jetzt";
            }
            string s1b = w == null ? s1 : "\u00D8 " + Fmt.P(c.D(w.Avg)) + " ct" + (w.AnyFc ? " \u00B7 teils Prognose" : "");
            Tile(g, new RectangleF(r.X, r.Y, tw, r.Height),
                new string[] { "GÜNSTIGSTE " + c.Cfg.WindowHours + " H \u00B7 NÄCHSTE 24 H", "GÜNSTIGSTE " + c.Cfg.WindowHours + " H" },
                v1, new string[] { s1, s1b }, Theme.Cheap);

            DayTile(g, c, new RectangleF(r.X + (tw + gap), r.Y, tw, r.Height), "HEUTE", c.Today);
            DayTile(g, c, new RectangleF(r.X + 2 * (tw + gap), r.Y, tw, r.Height), "MORGEN", c.Today.AddDays(1));
            DayTile(g, c, new RectangleF(r.X + 3 * (tw + gap), r.Y, tw, r.Height), "ÜBERMORGEN", c.Today.AddDays(2));

            // 5: Prognosegüte
            int n = 0; double mae = 0, bias = 0;
            for (int i = c.St.Accuracy.Count - 1; i >= 0 && n < 7; i--) { mae += c.St.Accuracy[i].Mae; bias += c.St.Accuracy[i].Bias; n++; }
            string v5, s5;
            if (n == 0) { v5 = "–"; s5 = "Messung ab nächster Veröffentlichung"; }
            else
            {
                mae /= n; bias /= n;
                v5 = "± " + Fmt.P(c.DD(mae)) + " ct";
                s5 = "Ø-Abweichung, " + n + (n == 1 ? " Tag" : " Tage") + (Math.Abs(bias) >= 0.3 ? " · eher zu " + (bias > 0 ? "hoch" : "niedrig") : "");
            }
            string s5b = n == 0 ? "ab nächster Veröffentlichung" : "Ø-Abweichung, " + n + (n == 1 ? " Tag" : " Tage");
            Tile(g, new RectangleF(r.X + 4 * (tw + gap), r.Y, r.Right - (r.X + 4 * (tw + gap)), r.Height),
                new string[] { "PROGNOSEGÜTE" }, v5, new string[] { s5, s5b }, Color.Empty);
        }

        void DayTile(Graphics g, Ctx c, RectangleF r, string title, DateTime d)
        {
            DayStat ds = c.St.Day(d);
            string v, s;
            if (!ds.Any) { v = "–"; s = "noch keine Daten"; }
            else
            {
                bool fc = !ds.Complete;
                v = "Ø " + (fc ? "~" : "") + Fmt.P(c.D(ds.Avg)) + " ct";
                s = (fc ? (ds.Actual == 0 ? "Prognose · " : "teils Prognose · ") : "")
                    + Fmt.P(c.D(ds.Min)) + " (" + Fmt.T(ds.MinT) + ") bis " + Fmt.P(c.D(ds.Max)) + " (" + Fmt.T(ds.MaxT) + ")";
            }
            Tile(g, r, title + "  ·  " + Fmt.Day(d), v, s, Color.Empty);
        }

        void Tile(Graphics g, RectangleF r, string title, string value, string sub, Color accent)
        {
            Tile(g, r, new string[] { title }, value, new string[] { sub }, accent);
        }

        void Tile(Graphics g, RectangleF r, string[] titles, string value, string[] subs, Color accent)
        {
            Card(g, r, Theme.Card, Color.Empty, 0);
            if (accent != Color.Empty)
            {
                using (GraphicsPath p = RR(new RectangleF(r.X, r.Y + 12 * S, 3.5f * S, r.Height - 24 * S), 1.75f * S))
                using (SolidBrush b = new SolidBrush(accent))
                    g.FillPath(b, p);
            }
            float x = r.X + 15 * S, w = r.Width - 24 * S;
            TBoxV(g, titles, Fn(10.5f), Theme.Muted, new RectangleF(x, r.Y + 10 * S, w, 17 * S), false);
            TBox(g, value, Fb(19.5f), Theme.Text, new RectangleF(x, r.Y + 27 * S, w, 30 * S), false);
            TBoxV(g, subs, Fn(11), Theme.Muted, new RectangleF(x, r.Y + 54 * S, w, 17 * S), false);
        }

        // ---------------- Diagramm ----------------

        static double NiceStep(double raw)
        {
            if (raw <= 0 || double.IsNaN(raw)) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double n = raw / p;
            double nice = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
            return nice * p;
        }

        float LegendItem(Graphics g, string text, int kind, float right, float y)
        {
            Font f = Fn(11.5f);
            float w = M(g, text, f).Width;
            float tx = right - w;
            T(g, text, f, Theme.Muted, tx, y);
            float sw = 12 * S, sh = 10 * S;
            float sx = tx - sw - 6 * S, syy = y + (LineH(g, f) - sh) / 2;
            if (kind == 0) using (SolidBrush b = new SolidBrush(Theme.Mid)) g.FillRectangle(b, sx, syy, sw, sh);
            else if (kind == 1)
            {
                using (SolidBrush b = new SolidBrush(Theme.A(Theme.Mid, 70))) g.FillRectangle(b, sx, syy, sw, sh);
                using (HatchBrush hb = new HatchBrush(HatchStyle.WideUpwardDiagonal, Theme.A(Theme.Mid, 150), Color.Transparent)) g.FillRectangle(hb, sx, syy, sw, sh);
                using (SolidBrush b = new SolidBrush(Theme.Mid)) g.FillRectangle(b, sx, syy, sw, 2 * S);
            }
            else if (kind == 2) using (Pen p = new Pen(Theme.Accent, 2 * S)) g.DrawLine(p, sx + sw / 2, syy - 2 * S, sx + sw / 2, syy + sh + 2 * S);
            else if (kind == 3) using (SolidBrush b = new SolidBrush(Theme.A(Theme.Cheap, 60))) g.FillRectangle(b, sx, syy, sw, sh);
            return sx;
        }

        void DrawChart(Graphics g, Ctx c, RectangleF r)
        {
            Card(g, r, Theme.Card, Color.Empty, 0);
            float hx = r.X + 16 * S, hy = r.Y + 12 * S;
            Font tf = Fb(13.5f), tf2 = Fn(12);
            float tx = T(g, "Preisverlauf", tf, Theme.Text, hx, hy);
            T(g, "  ·  " + c.Cfg.UnitLong + " in ct/kWh", tf2, Theme.Muted, tx, hy + Asc(tf) - Asc(tf2));
            float lx = r.Right - 16 * S, ly = hy + 2 * S;
            lx = LegendItem(g, "günstigste " + c.Cfg.WindowHours + " h", 3, lx, ly) - 16 * S;
            lx = LegendItem(g, "jetzt", 2, lx, ly) - 16 * S;
            lx = LegendItem(g, "Prognose", 1, lx, ly) - 16 * S;
            LegendItem(g, "Börsenergebnis (Day-Ahead)", 0, lx, ly);

            plot = new RectangleF(r.X + 52 * S, r.Y + 64 * S, r.Width - 52 * S - 18 * S, r.Height - 64 * S - 30 * S);
            int days = c.Cfg.RangeDays;
            long vStart = Tz.DayStart(c.Today), vEnd = Tz.DayStart(c.Today.AddDays(days));
            double span = vEnd - vStart;
            int nSlots = (int)((vEnd - vStart) / 900);
            int agg = plot.Width / nSlots >= 2.6f * S ? 1 : 4;

            bars.Clear();
            double mn = double.MaxValue, mx = double.MinValue;
            for (long t = vStart; t < vEnd; t += 900L * agg)
            {
                Bar b = new Bar { T = t, N = agg };
                double sum = 0; int n = 0; bool anyFc = false;
                for (int i = 0; i < agg; i++)
                {
                    double v; bool fc;
                    if (c.St.TryGet(t + i * 900L, out v, out fc)) { sum += v; n++; if (fc) anyFc = true; }
                }
                if (n == agg)
                {
                    b.Has = true; b.Spot = sum / n; b.V = c.D(b.Spot); b.Fc = anyFc;
                    mn = Math.Min(mn, b.V); mx = Math.Max(mx, b.V);
                }
                bars.Add(b);
            }
            bool anyData = mn <= mx;
            if (!anyData) { mn = 0; mx = 10; }
            double lo = Math.Min(0, mn), hi = Math.Max(mx, 0.5);
            double step = NiceStep((hi - lo) / 5);
            double yMin = Math.Floor(lo / step + 1e-9) * step, yMax = Math.Ceiling(hi / step - 1e-9) * step;
            if (yMax - hi < step * 0.12) yMax += step;
            Func<double, float> Y = v => (float)(plot.Bottom - (v - yMin) / (yMax - yMin) * plot.Height);
            Func<long, float> X = t => (float)(plot.Left + (t - vStart) / span * plot.Width);

            // Gitter
            Font af = Fn(11);
            float afh = LineH(g, af);
            g.SmoothingMode = SmoothingMode.None;
            using (Pen gp = new Pen(Theme.Line, 1))
            using (Pen zp = new Pen(Theme.Faint, 1))
            {
                for (double v = yMin; v <= yMax + step * 0.01; v += step)
                {
                    float yy = (float)Math.Round(Y(v));
                    g.DrawLine(Math.Abs(v) < 1e-9 ? zp : gp, plot.Left, yy, plot.Right, yy);
                    TR(g, Fmt.Axis(v, step), af, Theme.Muted, plot.Left - 9 * S, yy - afh / 2);
                }
            }

            // günstigstes Fenster als Band
            Window w = c.St.CheapestWindow(c.Slot, c.Slot + 86400, c.Cfg.WindowHours * 4, false);
            if (w != null && w.End > vStart && w.Start < vEnd)
            {
                float x1 = Math.Max(plot.Left, X(w.Start)), x2 = Math.Min(plot.Right, X(w.End));
                using (SolidBrush b = new SolidBrush(Theme.A(Theme.Cheap, 26))) g.FillRectangle(b, x1, plot.Top, x2 - x1, plot.Height);
            }

            // Tagestrenner und Tageslabels
            int hstep = days <= 2 ? 3 : (days <= 4 ? 6 : 12);
            using (Pen dp = new Pen(Theme.Line, 1))
            using (Pen tp = new Pen(Theme.Faint, 1))
            {
                for (int k = 0; k < days; k++)
                {
                    DateTime d = c.Today.AddDays(k);
                    float x0 = X(Tz.DayStart(d)), x1 = X(Tz.DayStart(d.AddDays(1)));
                    if (k > 0) g.DrawLine(dp, (float)Math.Round(x0), plot.Top - 24 * S, (float)Math.Round(x0), plot.Bottom + 4 * S);
                    DayStat ds = c.St.Day(d);
                    string lab = (x1 - x0) > 120 * S ? Fmt.Day(d) : Fmt.DayName(d);
                    Font lf = Fb(12);
                    float lx2 = T(g, lab, lf, ds.Any ? Theme.Text : Theme.Faint, x0 + 7 * S, plot.Top - 24 * S);
                    if (ds.Any && (x1 - x0) > 150 * S)
                    {
                        string avg = "Ø " + (ds.Complete ? "" : "~") + Fmt.P(c.D(ds.Avg));
                        T(g, avg, Fn(11.5f), Theme.Muted, lx2 + 8 * S, plot.Top - 24 * S + Asc(lf) - Asc(Fn(11.5f)));
                    }
                    for (int h = hstep; h < 24; h += hstep)
                    {
                        float hx2 = (float)Math.Round(X(Tz.FromLocal(d.AddHours(h))));
                        g.DrawLine(tp, hx2, plot.Bottom, hx2, plot.Bottom + 4 * S);
                        string hl = h.ToString("00");
                        float hw = M(g, hl, af).Width;
                        T(g, hl, af, Theme.Muted, hx2 - hw / 2, plot.Bottom + 7 * S);
                    }
                }
            }

            // Balken
            barW = plot.Width / bars.Count;
            float gap = barW >= 4 * S ? Math.Max(1f, barW * 0.14f) : 0f;
            float y0 = Y(Math.Max(yMin, Math.Min(0, yMax)));
            double cmn = anyData ? mn : 0, cmx = anyData ? mx : 1;
            for (int i = 0; i < bars.Count; i++)
            {
                Bar b = bars[i];
                if (!b.Has) continue;
                float x = plot.Left + i * barW;
                float yv = Y(b.V);
                float top = Math.Min(y0, yv), h = Math.Max(Math.Abs(y0 - yv), 1.5f * S);
                if (yv < y0) top = y0 - h;
                RectangleF br = new RectangleF(x + gap / 2, top, Math.Max(barW - gap, 1f), h);
                double lvl = cmx - cmn < 1e-6 ? 0.5 : (b.V - cmn) / (cmx - cmn);
                Color col = Theme.Level(lvl);
                bool past = b.T + b.N * 900L <= c.Now;
                if (!b.Fc)
                {
                    using (SolidBrush sb = new SolidBrush(Theme.A(col, past ? 85 : 235))) g.FillRectangle(sb, br);
                }
                else
                {
                    using (SolidBrush sb = new SolidBrush(Theme.A(col, past ? 30 : 62))) g.FillRectangle(sb, br);
                    if (barW >= 4 * S)
                        using (HatchBrush hb = new HatchBrush(HatchStyle.WideUpwardDiagonal, Theme.A(col, past ? 60 : 120), Color.Transparent))
                        {
                            g.RenderingOrigin = new Point(0, 0);
                            g.FillRectangle(hb, br);
                        }
                    float capH = Math.Min(2 * S, br.Height);
                    using (SolidBrush cb = new SolidBrush(Theme.A(col, past ? 110 : 235)))
                        g.FillRectangle(cb, br.X, b.V >= 0 ? br.Top : br.Bottom - capH, br.Width, capH);
                }
                if (i == hoverBar)
                    using (Pen hp = new Pen(Theme.A(Color.White, 210), 1.5f * S))
                        g.DrawRectangle(hp, br.X, br.Y, br.Width, br.Height);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // Fenster-Beschriftung
            if (w != null && w.End > vStart && w.Start < vEnd)
            {
                float x1 = Math.Max(plot.Left, X(w.Start));
                T(g, "Ø " + Fmt.P(c.D(w.Avg)), Fn(11), Theme.Cheap, x1 + 4 * S, plot.Top + 4 * S);
            }

            // Schwelle
            double thr = c.Cfg.ShowGross ? c.Cfg.CheapThresholdCt : c.Cfg.SpotFromGross(c.Cfg.CheapThresholdCt);
            if (thr > yMin && thr < yMax)
            {
                float ty = Y(thr);
                using (Pen p = new Pen(Theme.A(Theme.Cheap, 170), 1.2f * S))
                {
                    p.DashStyle = DashStyle.Dash;
                    g.DrawLine(p, plot.Left, ty, plot.Right, ty);
                }
                string tl = "Günstig-Schwelle " + Fmt.P(thr);
                Font tlf = Fn(11);
                SizeF tsz = M(g, tl, tlf);
                RectangleF tr = new RectangleF(plot.Right - tsz.Width - 14 * S, ty - tsz.Height / 2 - 3 * S, tsz.Width + 10 * S, tsz.Height + 6 * S);
                using (GraphicsPath p = RR(tr, 4 * S))
                using (SolidBrush b = new SolidBrush(Theme.A(Theme.Card, 235)))
                    g.FillPath(b, p);
                T(g, tl, tlf, Theme.Cheap, tr.X + 5 * S, tr.Y + 3 * S);
            }

            // Grenze Börsenergebnis | Prognose
            long ke = c.St.KnownEnd;
            if (ke > vStart && ke < vEnd && c.St.HasForecastAfter(ke))
            {
                float kx = (float)Math.Round(X(ke));
                using (Pen p = new Pen(Theme.A(Theme.Text, 120), 1))
                {
                    p.DashStyle = DashStyle.Dot;
                    g.DrawLine(p, kx, plot.Top, kx, plot.Bottom);
                }
                T(g, "Prognose ›", Fn(11), Theme.Muted, kx + 5 * S, plot.Top + 4 * S);
            }

            // keine Daten im rechten Bereich
            long de = c.St.DataEnd;
            if (de < vEnd)
            {
                float ex = Math.Max(plot.Left, X(Math.Max(de, vStart)));
                if (plot.Right - ex > 110 * S)
                {
                    string msg = de <= vStart ? "keine Daten" : "keine Prognose";
                    Font mf = Fn(12);
                    float mw = M(g, msg, mf).Width;
                    T(g, msg, mf, Theme.Faint, ex + (plot.Right - ex - mw) / 2, plot.Top + plot.Height / 2 - 8 * S);
                }
            }

            // Jetzt-Linie
            if (c.Now > vStart && c.Now < vEnd)
            {
                float nx = X(c.Now);
                using (Pen p = new Pen(Theme.Accent, 1.8f * S)) g.DrawLine(p, nx, plot.Top - 3 * S, nx, plot.Bottom);
                using (SolidBrush b = new SolidBrush(Theme.Accent))
                    g.FillPolygon(b, new PointF[] { new PointF(nx - 5 * S, plot.Top - 9 * S), new PointF(nx + 5 * S, plot.Top - 9 * S), new PointF(nx, plot.Top - 2 * S) });
            }
        }

        void DrawTooltip(Graphics g, Ctx c, int W, int H)
        {
            if (hoverNews >= 0 && hoverNews < newsHits.Count) { DrawNewsTooltip(g, newsHits[hoverNews], W); return; }
            if (hoverBar < 0 || hoverBar >= bars.Count || !bars[hoverBar].Has) return;
            if (!plot.Contains(mousePt.X, mousePt.Y)) return;
            Bar b = bars[hoverBar];
            string l1 = Fmt.Day(Tz.LocalDate(b.T)) + "  " + Fmt.T(b.T) + "–" + Fmt.TEnd(b.T + b.N * 900L);
            string l2 = Fmt.P(b.V) + " ct/kWh";
            string l3 = (b.Fc ? "Prognose" : "Börsenergebnis") + (b.N > 1 ? ", Stundenmittel" : "");
            string l4 = c.Cfg.ShowGross ? "Börse " + Fmt.P(b.Spot) + " ct netto" : "Endpreis ca. " + Fmt.P(c.Cfg.Gross(b.Spot)) + " ct brutto";
            Font f1 = Fn(11.5f), f2 = Fb(17), f3 = Fn(11.5f);
            float w = Math.Max(Math.Max(M(g, l1, f1).Width, M(g, l2, f2).Width), Math.Max(M(g, l3, f3).Width, M(g, l4, f3).Width)) + 24 * S;
            float h = 12 * S + LineH(g, f1) + 4 * S + LineH(g, f2) + 4 * S + 2 * LineH(g, f3) + 12 * S;
            float x = mousePt.X + 16 * S, y = mousePt.Y - h - 12 * S;
            if (x + w > W - 8 * S) x = mousePt.X - 16 * S - w;
            if (y < 8 * S) y = mousePt.Y + 20 * S;
            RectangleF r = new RectangleF(x, y, w, h);
            using (GraphicsPath p = RR(r, 8 * S))
            {
                using (SolidBrush sb = new SolidBrush(Theme.A(Theme.CardHi, 248))) g.FillPath(sb, p);
                using (Pen pen = new Pen(Theme.Line, 1)) g.DrawPath(pen, p);
            }
            float yy = y + 12 * S;
            T(g, l1, f1, Theme.Muted, x + 12 * S, yy); yy += LineH(g, f1) + 4 * S;
            T(g, l2, f2, Theme.Text, x + 12 * S, yy); yy += LineH(g, f2) + 4 * S;
            T(g, l3, f3, b.Fc ? Theme.Mid : Theme.Muted, x + 12 * S, yy); yy += LineH(g, f3);
            T(g, l4, f3, Theme.Muted, x + 12 * S, yy);
        }

        void DrawNewsTooltip(Graphics g, NewsHit h, int W)
        {
            Font f = Fn(12.5f);
            float maxW = Math.Min(560 * S, W - 40 * S);
            SizeF sz;
            using (StringFormat wrap = new StringFormat(StringFormatFlags.NoClip))
            {
                sz = g.MeasureString(h.Text, f, (int)maxW, wrap);
                float w = sz.Width + 26 * S, hh = sz.Height + 20 * S;
                float x = Math.Min(Math.Max(8 * S, mousePt.X - w / 2), W - w - 8 * S);
                float y = h.R.Y - hh - 6 * S;
                RectangleF r = new RectangleF(x, y, w, hh);
                using (GraphicsPath p = RR(r, 8 * S))
                {
                    using (SolidBrush sb = new SolidBrush(Theme.A(Theme.CardHi, 250))) g.FillPath(sb, p);
                    using (Pen pen = new Pen(Theme.Line, 1)) g.DrawPath(pen, p);
                }
                using (SolidBrush tb = new SolidBrush(Theme.Text))
                    g.DrawString(h.Text, f, tb, new RectangleF(x + 13 * S, y + 10 * S, sz.Width + 2 * S, sz.Height + 2 * S), wrap);
            }
        }

        // ---------------- Neuigkeiten und Fußzeile ----------------

        void DrawNews(Graphics g, Ctx c, RectangleF r, int unread)
        {
            Card(g, r, Theme.Card, unread > 0 ? Theme.A(Theme.Accent, 150) : Color.Empty, 1.2f * S);
            float x = r.X + 16 * S, y = r.Y + 11 * S;
            Font tf = Fb(13);
            float tx = T(g, "Neuigkeiten", tf, Theme.Text, x, y);
            if (unread > 0) tx = Pill(g, unread == 1 ? "1 neu" : unread + " neu", Theme.Accent, tx + 10 * S, y);

            List<string> kinds = new List<string>();
            if (c.Cfg.PopDayAhead) kinds.Add("Day-Ahead");
            if (c.Cfg.PopCheapWindow) kinds.Add("Günstig-Fenster");
            if (c.Cfg.PopBelowThreshold) kinds.Add("Schwelle");
            if (c.Cfg.PopNegative) kinds.Add("Negativpreise");
            if (c.Cfg.PopForecastShift) kinds.Add("Prognoseänderung");
            string info = kinds.Count == 0 ? "kommt nicht von selbst nach vorne" : "kommt dezent nach vorne bei: " + string.Join(", ", kinds.ToArray());
            if (c.Cfg.QuietFrom != c.Cfg.QuietTo) info += "  ·  Ruhezeit " + c.Cfg.QuietFrom + "–" + c.Cfg.QuietTo + " Uhr";
            TBox(g, info, Fn(11.5f), Theme.Faint, new RectangleF(tx + 20 * S, y + Asc(tf) - Asc(Fn(11.5f)), r.Right - 16 * S - (tx + 20 * S), 18 * S), true);

            Font nf = Fn(12.5f);
            float lh = 20 * S;
            float ly = r.Y + 38 * S;
            int max = (int)((r.Bottom - ly - 6 * S) / lh);
            if (c.St.News.Count == 0)
            {
                TBox(g, "Noch keine Neuigkeiten. Bei neuen Börsenpreisen, günstigen Fenstern oder Prognoseänderungen kommt das Fenster nach vorne, ohne den Fokus zu nehmen.",
                    nf, Theme.Muted, new RectangleF(x, ly, r.Width - 32 * S, lh), false);
                return;
            }
            for (int i = 0; i < c.St.News.Count && i < max; i++)
            {
                NewsItem n = c.St.News[i];
                float yy = ly + i * lh;
                using (SolidBrush b = new SolidBrush(n.Unread ? Theme.Accent : Theme.Faint))
                    g.FillEllipse(b, x, yy + 6 * S, 7 * S, 7 * S);
                DateTime nd = Tz.LocalDate(n.Time);
                string ts = (nd == c.Today ? "" : Fmt.DayName(nd) + " ") + Fmt.T(n.Time);
                float tw = M(g, "Mo 00:00", nf).Width;
                T(g, ts, nf, Theme.Muted, x + 16 * S, yy);
                RectangleF nr = new RectangleF(x + 24 * S + tw, yy, r.Right - 16 * S - (x + 24 * S + tw), lh);
                string fitted = Fit(g, n.Text, nf, nr.Width);
                T(g, fitted, nf, n.Unread ? Theme.Text : Theme.Muted, nr.X, nr.Y);
                if (fitted != n.Text) newsHits.Add(new NewsHit { R = new RectangleF(r.X, yy, r.Width, lh), Text = n.Text });
            }
        }

        void DrawFooter(Graphics g, RectangleF r)
        {
            string a = "Börsenpreise: Bundesnetzagentur | SMARD.de via Energy-Charts (CC BY 4.0)  ·  Prognose: EpexPredictor, statistisches Modell mit Wetterdaten von Open-Meteo, ohne Gewähr  ·  Endpreis = Schätzung aus deinen Einstellungen";
            Font f = Fn(10.5f);
            string v = "v" + Program.AppVersion;
            float vw = M(g, v, f).Width;
            string b = "Börsenpreise: Bundesnetzagentur | SMARD.de via Energy-Charts (CC BY 4.0)  \u00B7  Prognose: EpexPredictor (Wetter: Open-Meteo), ohne Gewähr";
            TBoxV(g, new string[] { a, b }, f, Theme.Faint, new RectangleF(r.X, r.Y, r.Width - vw - 16 * S, r.Height), false);
            TR(g, v, f, Theme.Faint, r.Right, r.Y);
        }

        // ---------------- Maus ----------------

        Hit HitAt(Point p)
        {
            foreach (Hit h in hits) if (h.R.Contains(p.X, p.Y)) return h;
            return null;
        }

        string ComputeHover()
        {
            Hit h = HitAt(mousePt);
            hoverBar = -1;
            hoverNews = -1;
            if (h != null) return "h:" + h.Id;
            for (int i = 0; i < newsHits.Count; i++)
                if (newsHits[i].R.Contains(mousePt.X, mousePt.Y)) { hoverNews = i; return "n:" + i; }
            if (barW > 0 && plot.Contains(mousePt.X, mousePt.Y))
            {
                hoverBar = (int)((mousePt.X - plot.Left) / barW);
                return "b:" + hoverBar;
            }
            return "";
        }

        public void UpdateHoverFromMouse() { ComputeHover(); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mousePt = e.Location;
            string k = ComputeHover();
            Cursor = HitAt(mousePt) != null ? Cursors.Hand : Cursors.Default;
            if (k != hoverKey) { hoverKey = k; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            mousePt = new Point(-10000, -10000);
            hoverBar = -1;
            hoverNews = -1;
            hoverKey = "";
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            Hit h = HitAt(e.Location);
            if (h != null) F.Command(h.Id);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { ClearFonts(); sf.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
