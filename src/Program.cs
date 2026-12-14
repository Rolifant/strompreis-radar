using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace StrompreisRadar
{
    static class Program
    {
        public const string AppName = "Strompreis-Radar";
        public const string AppVersion = "1.0";

        // Main bleibt minimal: Fehler beim Laden oder Starten werden sichtbar gemeldet und in absturz.txt protokolliert
        [STAThread]
        static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception ex)
            {
                ReportCrash(ex);
                return 1;
            }
        }

        static void ReportCrash(Exception ex)
        {
            string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + ex.ToString() + Environment.NewLine;
            string file = null;
            try
            {
                file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "absturz.txt");
                File.AppendAllText(file, text);
            }
            catch
            {
                try { file = Path.Combine(Path.GetTempPath(), "StrompreisRadar-absturz.txt"); File.AppendAllText(file, text); }
                catch { file = null; }
            }
            try
            {
                MessageBox.Show("Strompreis-Radar konnte nicht starten:\n\n" + ex.GetType().Name + ": " + ex.Message
                    + (file != null ? "\n\nDetails: " + file : ""), AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            bool startHidden = false;
            string shot = null, hover = null, settingsShot = null;
            int shotW = 1200, shotH = 780;
            float shotScale = 1f;
            bool offline = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--minimized" || a == "/minimized") startHidden = true;
                else if (a == "--shot" && i + 1 < args.Length) shot = args[++i];
                else if (a == "--settings-shot" && i + 1 < args.Length) settingsShot = args[++i];
                else if (a == "--size" && i + 1 < args.Length) { string[] p = args[++i].Split('x'); shotW = int.Parse(p[0]); shotH = int.Parse(p[1]); }
                else if (a == "--scale" && i + 1 < args.Length) shotScale = float.Parse(args[++i], CultureInfo.InvariantCulture);
                else if (a == "--hover" && i + 1 < args.Length) hover = args[++i];
                else if (a == "--offline") offline = true;
            }

            // TLS 1.2 erzwingen (ältere .NET-Voreinstellungen kennen es sonst nicht)
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }

            if (shot != null || settingsShot != null) return Screenshot(shot, settingsShot, shotW, shotH, shotScale, hover, offline);

            bool createdNew;
            Mutex mutex = new Mutex(true, "Local\\StrompreisRadar_SingleInstance", out createdNew);
            if (!createdNew)
            {
                // läuft schon: vorhandenes Fenster nach vorne holen
                Native.AllowAnyForeground();
                try { EventWaitHandle.OpenExisting("Local\\StrompreisRadar_Show").Set(); } catch { }
                return 0;
            }

            Native.TryEnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e) { Log.Write("Fehler: " + e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                Log.Write("Unbehandelter Fehler: " + e.ExceptionObject);
                Exception ex = e.ExceptionObject as Exception;
                if (ex != null) ReportCrash(ex);
            };

            MainForm form = new MainForm(false);
            form.Start(startHidden);
            Application.Run();
            GC.KeepAlive(mutex);
            return 0;
        }

        // Prüfmodus: rendert das Dashboard in eine PNG-Datei (für Tests ohne Bildschirm)
        static int Screenshot(string path, string settingsPath, int w, int h, float scale, string hover, bool offline)
        {
            MainForm f = new MainForm(true);
            if (!offline) f.ApplyFetchSync(DataService.FetchAll(true));
            else f.RunNews(false);
            if (path != null)
            {
                using (Bitmap bmp = new Bitmap(w, h))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    f.Dash.ForcedScale = scale;
                    f.Dash.Render(g, w, h);
                    if (hover != null)
                    {
                        string[] p = hover.Split(',');
                        f.Dash.SetMouse(new Point(int.Parse(p[0]), int.Parse(p[1])));
                        f.Dash.UpdateHoverFromMouse();
                        f.Dash.Render(g, w, h);
                    }
                    bmp.Save(path, ImageFormat.Png);
                }
                int[] sizes = { 16, 24, 32 };
                foreach (int sz in sizes)
                    using (Bitmap ib = MainForm.MakeIconBitmap(sz, "37", Theme.Level(0.8), sz == 24))
                        ib.Save(path.Replace(".png", "_icon" + sz + ".png"), ImageFormat.Png);
            }
            if (settingsPath != null)
            {
                using (SettingsForm sfm = new SettingsForm(f.Cfg.Clone(), false))
                {
                    sfm.StartPosition = FormStartPosition.Manual;
                    sfm.Location = new Point(0, 0);
                    sfm.Show();
                    DateTime until = DateTime.Now.AddSeconds(3);
                    while (DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(50); }
                    Rectangle b = sfm.Bounds;
                    using (Bitmap bmp = new Bitmap(Math.Max(b.Width, 50), Math.Max(b.Height, 50)))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                        bmp.Save(settingsPath, ImageFormat.Png);
                    }
                    sfm.Close();
                }
            }
            return 0;
        }
    }
}
