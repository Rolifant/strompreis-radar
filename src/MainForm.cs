using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace StrompreisRadar
{
    class MainForm : Form
    {
        public Settings Cfg;
        public PriceStore Store;
        public Dashboard Dash;
        readonly string dataDir, cfgPath, statePath;
        NotifyIcon tray;
        readonly System.Windows.Forms.Timer tick, fadeTimer, readTimer;
        volatile bool fetching;
        bool quietShow, exiting, popupPending, lastActualOk = true, lastForecastOk = true;
        long popupUntil, lastActualAttempt, lastForecastAttempt, lastMinute;
        IntPtr trayHandle = IntPtr.Zero, formHandle = IntPtr.Zero;
        Icon trayIcon, formIcon;
        EventWaitHandle showEvent;
        readonly bool headless;

        public MainForm(bool headless)
        {
            this.headless = headless;
            dataDir = AppPaths.DataDir();
            Log.Init(dataDir);
            cfgPath = Path.Combine(dataDir, "einstellungen.ini");
            statePath = Path.Combine(dataDir, "zustand.json");
            Cfg = Settings.Load(cfgPath);
            Store = PriceStore.Load(statePath);

            Text = Program.AppName;
            BackColor = Theme.Bg;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            float s = DpiScale();
            MinimumSize = new Size((int)(880 * s), (int)(620 * s));
            Size = new Size((int)(1200 * s), (int)(780 * s));
            StartPosition = FormStartPosition.CenterScreen;
            RestoreSavedBounds();

            Dash = new Dashboard(this);
            Dash.Dock = DockStyle.Fill;
            Controls.Add(Dash);

            tick = new System.Windows.Forms.Timer { Interval = 20000 };
            tick.Tick += delegate { OnTick(); };
            fadeTimer = new System.Windows.Forms.Timer { Interval = 25 };
            fadeTimer.Tick += delegate { FadeStep(); };
            readTimer = new System.Windows.Forms.Timer { Interval = 8000 };
            readTimer.Tick += delegate { readTimer.Stop(); MarkRead(); };

            if (!headless)
            {
                BuildTray();
                IntPtr h = Handle;   // Fensterhandle früh anlegen (für BeginInvoke aus Hintergrund-Threads)
                StartShowListener();
                try { SystemEvents.PowerModeChanged += OnPowerMode; } catch { }
            }
        }

        float DpiScale()
        {
            try { using (Graphics g = CreateGraphics()) return Math.Max(1f, g.DpiX / 96f); }
            catch { return 1f; }
        }

        void RestoreSavedBounds()
        {
            if (Cfg.WinW <= 0 || Cfg.WinH <= 0) return;
            Rectangle r = new Rectangle(Cfg.WinX, Cfg.WinY, Cfg.WinW, Cfg.WinH);
            foreach (Screen sc in Screen.AllScreens)
            {
                Rectangle i = Rectangle.Intersect(sc.WorkingArea, r);
                if (i.Width > 200 && i.Height > 150)
                {
                    StartPosition = FormStartPosition.Manual;
                    Bounds = r;
                    return;
                }
            }
        }

        void RememberBounds()
        {
            if (WindowState == FormWindowState.Normal && Visible)
            {
                Cfg.WinX = Left; Cfg.WinY = Top; Cfg.WinW = Width; Cfg.WinH = Height;
            }
            Cfg.WinMax = WindowState == FormWindowState.Maximized;
        }

        public void Start(bool startHidden)
        {
            UpdateTrayAndTitle();
            if (tray != null) tray.Visible = true;
            if (!startHidden)
            {
                Show();
                if (Cfg.WinMax) WindowState = FormWindowState.Maximized;
            }
            tick.Start();
            BeginInvoke(new Action(delegate { StartFetch(true); }));
        }

        // ---------------- Infobereich (Tray) ----------------

        void BuildTray()
        {
            try
            {
                tray = new NotifyIcon();
                tray.Text = Program.AppName;
                tray.Icon = Icon;
                ContextMenuStrip menu = new ContextMenuStrip();
                menu.Items.Add("Öffnen", null, delegate { ShowFromUser(); });
                menu.Items.Add("Jetzt aktualisieren", null, delegate { ForceRefresh(); });
                menu.Items.Add("Einstellungen …", null, delegate { ShowFromUser(); OpenSettings(); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Beenden", null, delegate { ExitApp(); });
                tray.ContextMenuStrip = menu;
                tray.MouseClick += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowFromUser(); };
            }
            catch (Exception ex) { Log.Write("Infobereich-Symbol nicht verfügbar: " + ex.Message); tray = null; }
        }

        void StartShowListener()
        {
            try
            {
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\StrompreisRadar_Show");
                Thread t = new Thread(delegate ()
                {
                    while (true)
                    {
                        showEvent.WaitOne();
                        try { BeginInvoke(new Action(ShowFromUser)); } catch { }
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex) { Log.Write("Einzelinstanz-Signal nicht verfügbar: " + ex.Message); }
        }

        void OnPowerMode(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    lastActualAttempt = 0;
                    lastForecastAttempt = Math.Min(lastForecastAttempt, Tz.Now() - 3000);
                }));
            }
            catch { }
        }

        // ---------------- Fensterverhalten ----------------

        protected override bool ShowWithoutActivation { get { return quietShow; } }

        public void ShowFromUser()
        {
            fadeTimer.Stop();
            Opacity = 1.0;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = Cfg.WinMax ? FormWindowState.Maximized : FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        // Dezent nach vorne: sichtbar machen und in der Z-Reihenfolge nach oben, aber ohne Fokus,
        // ohne Ton, ohne Blinken; das Fenster bleibt danach ein normales Fenster.
        void BringForwardQuietly()
        {
            if (headless) return;
            if (Visible && WindowState != FormWindowState.Minimized && Native.IsForeground(Handle)) { Dash.Invalidate(); return; }
            quietShow = true;
            try
            {
                bool fade = false;
                if (!Visible)
                {
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                    Opacity = 0.0; fade = true;
                    Visible = true;
                }
                else if (WindowState == FormWindowState.Minimized)
                {
                    Opacity = 0.0; fade = true;
                    if (Native.IsWindows) Native.ShowNoActivate(Handle);
                    else WindowState = FormWindowState.Normal;
                }
                Native.RaiseWithoutFocus(Handle);
                if (fade) fadeTimer.Start(); else Opacity = 1.0;
            }
            catch (Exception ex) { Log.Write("Nach-vorne-Holen: " + ex.Message); Opacity = 1.0; }
            finally { quietShow = false; }
            Dash.Invalidate();
        }

        // Vorführung: Fenster verschwindet und taucht nach 8 s dezent wieder auf
        void DemoPopup()
        {
            RememberBounds();
            if (Visible) Hide();
            System.Windows.Forms.Timer once = new System.Windows.Forms.Timer { Interval = 8000 };
            once.Tick += delegate { once.Stop(); once.Dispose(); BringForwardQuietly(); };
            once.Start();
        }

        void FadeStep()
        {
            double o = Opacity + 0.07;
            if (o >= 1.0) { fadeTimer.Stop(); Opacity = 1.0; }
            else Opacity = o;
        }

        void HideToTray()
        {
            RememberBounds();
            Cfg.Save(cfgPath);
            Hide();
            if (!Cfg.TrayHintShown && tray != null)
            {
                Cfg.TrayHintShown = true;
                Cfg.Save(cfgPath);
                try { tray.ShowBalloonTip(5000, Program.AppName, "Läuft im Infobereich weiter und kommt bei Neuigkeiten dezent nach vorne. Beenden über Rechtsklick auf das Symbol.", ToolTipIcon.None); } catch { }
            }
        }

        public void ExitApp()
        {
            exiting = true;
            RememberBounds();
            Cfg.Save(cfgPath);
            Store.Save(statePath);
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            try { SystemEvents.PowerModeChanged -= OnPowerMode; } catch { }
            Application.Exit();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing && Cfg.TrayOnClose && tray != null)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (!exiting) ExitApp();
        }

        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); RememberBounds(); }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (Store.UnreadCount() > 0) { readTimer.Stop(); readTimer.Start(); }
        }

        void MarkRead()
        {
            if (Store.MarkAllRead())
            {
                Store.Save(statePath);
                UpdateTrayAndTitle();
                Dash.Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F5) ForceRefresh();
            else if (e.KeyCode == Keys.Escape && Cfg.TrayOnClose && tray != null) HideToTray();
        }

        // ---------------- Befehle aus dem Dashboard ----------------

        public void Command(string id)
        {
            switch (id)
            {
                case "range:2": Cfg.RangeDays = 2; break;
                case "range:4": Cfg.RangeDays = 4; break;
                case "range:7": Cfg.RangeDays = 7; break;
                case "mode:gross": Cfg.ShowGross = true; break;
                case "mode:net": Cfg.ShowGross = false; break;
                case "refresh": ForceRefresh(); return;
                case "settings": OpenSettings(); return;
            }
            Cfg.Save(cfgPath);
            UpdateTrayAndTitle();
            Dash.Invalidate();
        }

        void ForceRefresh()
        {
            long now = Tz.Now();
            StartFetch(now - lastForecastAttempt > 300);
        }

        void OpenSettings()
        {
            Settings copy = Cfg.Clone();
            using (SettingsForm f = new SettingsForm(copy, IsAutostart()))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                Cfg = f.Result;
                Cfg.FirstRunDone = true;
                Cfg.Save(cfgPath);
                SetAutostart(f.Autostart);
            }
            RunNews(false);
            UpdateTrayAndTitle();
            Dash.Invalidate();
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "StrompreisRadar";

        static bool IsAutostart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return k != null && k.GetValue(RunName) != null;
            }
            catch { return false; }
        }

        static void SetAutostart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --minimized");
                    else if (k.GetValue(RunName) != null) k.DeleteValue(RunName, false);
                }
            }
            catch (Exception ex) { Log.Write("Autostart nicht änderbar: " + ex.Message); }
        }

        // ---------------- Takt, Abruf, Neuigkeiten ----------------

        void OnTick()
        {
            long now = Tz.Now();
            DateTime ln = Tz.Local(now);
            int mins = ln.Hour * 60 + ln.Minute;
            bool tomorrowMissing = !Store.Day(Tz.LocalDate(now).AddDays(1)).Complete;
            // Day-Ahead-Ergebnisse erscheinen gegen 13 Uhr: dann engmaschig nachsehen, sonst alle 15 Minuten
            int actualEvery = !lastActualOk ? 120 : (tomorrowMissing && mins >= 12 * 60 + 40 && mins < 18 * 60 ? 180 : 900);
            int forecastEvery = lastForecastOk ? 3600 : 600;
            bool needA = now - lastActualAttempt >= actualEvery;
            bool needF = now - lastForecastAttempt >= forecastEvery;
            if (!fetching && (needA || needF)) StartFetch(needF);

            RunNews(false);
            CheckPendingPopup(now);
            if (now / 60 != lastMinute)
            {
                lastMinute = now / 60;
                UpdateTrayAndTitle();
                if (Visible) Dash.Invalidate();
            }
        }

        void StartFetch(bool withForecast)
        {
            if (fetching) return;
            fetching = true;
            long now = Tz.Now();
            lastActualAttempt = now;
            if (withForecast) lastForecastAttempt = now;
            Dash.Busy = true;
            Dash.Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                FetchBundle b = DataService.FetchAll(withForecast);
                try { BeginInvoke(new Action(delegate { OnFetched(b); })); }
                catch (Exception ex) { fetching = false; Log.Write("Rückgabe Abruf: " + ex.Message); }
            });
        }

        public void ApplyFetchSync(FetchBundle b) { OnFetched(b); }

        void OnFetched(FetchBundle b)
        {
            fetching = false;
            Dash.Busy = false;
            long now = Tz.Now();
            Store.Apply(b, now);
            lastActualOk = b.ActualError == null;
            if (b.ForecastRequested) lastForecastOk = b.ForecastError == null;
            if (b.ActualError != null) Log.Write("Energy-Charts: " + b.ActualError);
            if (b.ForecastError != null) Log.Write("Prognose: " + b.ForecastError);
            RunNews(b.ForecastRequested && b.ForecastError == null);
            Store.Save(statePath);
            UpdateTrayAndTitle();
            Dash.Invalidate();
        }

        public void RunNews(bool forecastFresh)
        {
            long now = Tz.Now();
            int firedBefore = Store.Fired.Count, baseBefore = Store.Baselines.Count;
            List<NewsItem> fresh = NewsEngine.Evaluate(Store, Cfg, now, forecastFresh);
            if (fresh.Count == 0)
            {
                if (Store.Fired.Count != firedBefore || Store.Baselines.Count != baseBefore) Store.Save(statePath);
                return;
            }
            long until = 0;
            foreach (NewsItem n in fresh) if (n.Popup) until = Math.Max(until, n.PopupUntil);
            if (until > now) { popupPending = true; popupUntil = Math.Max(popupUntil, until); }
            Store.Save(statePath);
            UpdateTrayAndTitle();
            Dash.Invalidate();
            CheckPendingPopup(now);
        }

        void CheckPendingPopup(long now)
        {
            if (!popupPending) return;
            if (now > popupUntil) { popupPending = false; return; }
            if (Cfg.InQuietHours(Tz.Local(now).Hour)) return;
            if (Cfg.RespectBusy && Native.UserBusyOrAway()) return;
            popupPending = false;
            BringForwardQuietly();
        }

        // ---------------- Titel, Taskleisten- und Infobereich-Symbol mit aktuellem Preis ----------------

        void UpdateTrayAndTitle()
        {
            if (headless) return;
            Ctx c = new Ctx(Cfg, Store);
            double cur; bool fc;
            bool has = Store.TryGet(c.Slot, out cur, out fc);
            int unread = Store.UnreadCount();
            string p = has ? Fmt.P(c.D(cur)) : "–";
            Text = Program.AppName + "  ·  " + p + " ct/kWh" + (unread > 0 ? "  ·  neu" : "");
            Color col = has ? Theme.Level(c.Level(cur)) : Theme.Faint;
            string label = has ? IconLabel(c.D(cur)) : "–";
            try
            {
                Icon oldTray = trayIcon, oldForm = formIcon;
                IntPtr oldTh = trayHandle, oldFh = formHandle;
                trayIcon = MakeIcon(SystemInformation.SmallIconSize.Width, label, col, unread > 0, out trayHandle);
                formIcon = MakeIcon(Math.Max(32, SystemInformation.IconSize.Width), label, col, unread > 0, out formHandle);
                Icon = formIcon;
                if (tray != null)
                {
                    tray.Icon = trayIcon;
                    string tip = "Strom jetzt " + p + " ct/kWh";
                    double n1; bool f1;
                    if (Store.TryGet(c.Slot + 3600, out n1, out f1)) tip += ", in 1 h " + Fmt.P(c.D(n1));
                    if (unread > 0) tip += " · neu";
                    tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                }
                if (oldTray != null) oldTray.Dispose();
                if (oldForm != null) oldForm.Dispose();
                if (oldTh != IntPtr.Zero && Native.IsWindows) Native.DestroyIcon(oldTh);
                if (oldFh != IntPtr.Zero && Native.IsWindows) Native.DestroyIcon(oldFh);
            }
            catch (Exception ex) { Log.Write("Symbol: " + ex.Message); }
        }

        static string IconLabel(double v)
        {
            int r = (int)Math.Round(v);
            if (r > 99) return "99";
            if (r < -9) return "-9";
            return r.ToString();
        }

        public static Bitmap MakeIconBitmap(int size, string text, Color bg, bool dot)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                float rad = size * 0.24f;
                using (GraphicsPath p = new GraphicsPath())
                {
                    RectangleF r = new RectangleF(0.5f, 0.5f, size - 1f, size - 1f);
                    float d = rad * 2;
                    p.AddArc(r.X, r.Y, d, d, 180, 90);
                    p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                    p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                    p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                    p.CloseFigure();
                    using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, p);
                }
                float fs = size * (text.Length <= 2 ? 0.66f : 0.5f);
                using (Font f = new Font("Segoe UI", fs, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
                using (SolidBrush tb = new SolidBrush(Theme.Ink))
                {
                    SizeF sz = g.MeasureString(text, f, PointF.Empty, sf);
                    float asc = f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style);
                    float capH = f.Size * 0.70f;
                    float x = (size - sz.Width) / 2f;
                    float y = (size - capH) / 2f - (asc - capH);
                    g.DrawString(text, f, tb, x, y, sf);
                }
                if (dot)
                {
                    float ds = Math.Max(5f, size * 0.36f);
                    using (SolidBrush rb = new SolidBrush(Theme.Bg)) g.FillEllipse(rb, size - ds - 0.5f, -0.5f, ds + 1f, ds + 1f);
                    using (SolidBrush ab = new SolidBrush(Theme.Accent)) g.FillEllipse(ab, size - ds, 0f, ds, ds);
                }
            }
            return bmp;
        }

        static Icon MakeIcon(int size, string text, Color bg, bool dot, out IntPtr handle)
        {
            using (Bitmap bmp = MakeIconBitmap(size, text, bg, dot))
            {
                handle = bmp.GetHicon();
                return Icon.FromHandle(handle);
            }
        }
    }
}
