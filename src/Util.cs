using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace StrompreisRadar
{
    // Zeit: alle Marktzeiten in deutscher Ortszeit (Europe/Berlin), intern Unix-Sekunden (UTC)
    static class Tz
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly TimeZoneInfo Zone = FindZone();
        static readonly long OverrideNow = ReadOverride();

        static TimeZoneInfo FindZone()
        {
            string[] ids = { "W. Europe Standard Time", "Europe/Berlin" };
            foreach (string id in ids)
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
            }
            return TimeZoneInfo.Local;
        }

        static long ReadOverride()
        {
            string s = Environment.GetEnvironmentVariable("STROMRADAR_NOW");
            long v;
            if (!string.IsNullOrEmpty(s) && long.TryParse(s, out v)) return v;
            return 0;
        }

        public static long Now()
        {
            if (OverrideNow > 0) return OverrideNow;
            return (long)(DateTime.UtcNow - Epoch).TotalSeconds;
        }

        public static long Slot(long t) { return t - (((t % 900) + 900) % 900); }
        public static DateTime Local(long t) { return TimeZoneInfo.ConvertTimeFromUtc(Epoch.AddSeconds(t), Zone); }
        public static DateTime LocalDate(long t) { return Local(t).Date; }

        public static long FromLocal(DateTime local)
        {
            DateTime u = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            if (Zone.IsInvalidTime(u)) u = u.AddHours(1);
            return (long)(TimeZoneInfo.ConvertTimeToUtc(u, Zone) - Epoch).TotalSeconds;
        }

        public static long DayStart(DateTime d) { return FromLocal(d.Date); }
        public static long DayEnd(DateTime d) { return FromLocal(d.Date.AddDays(1)); }

        public static long FromIso(string s)
        {
            DateTimeOffset o = DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.None);
            return (long)(o.UtcDateTime - Epoch).TotalSeconds;
        }

        public static string IsoUtc(long t)
        {
            return Epoch.AddSeconds(t).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }
    }

    static class Fmt
    {
        public static readonly CultureInfo De = MakeDe();
        static readonly string[] Days = { "So", "Mo", "Di", "Mi", "Do", "Fr", "Sa" };

        static CultureInfo MakeDe()
        {
            try { return new CultureInfo("de-DE"); } catch { return CultureInfo.InvariantCulture; }
        }

        static string Minus(string s) { return s.StartsWith("-") ? "−" + s.Substring(1) : s; }

        public static string P(double v)
        {
            if (double.IsNaN(v)) return "–";
            if (Math.Abs(v) < 0.05) v = 0;
            return Minus(v.ToString("0.0", De));
        }

        public static string P2(double v) { if (Math.Abs(v) < 0.005) v = 0; return Minus(v.ToString("0.00", De)); }
        public static string P0(double v) { return Minus(v.ToString("0.##", De)); }
        public static string Axis(double v, double step) { if (Math.Abs(v) < 1e-9) v = 0; return Minus(v.ToString(step >= 1 ? "0" : "0.0", De)); }

        public static string T(long t) { return Tz.Local(t).ToString("HH:mm", CultureInfo.InvariantCulture); }

        // Endzeitpunkt: Mitternacht als 24:00
        public static string TEnd(long t)
        {
            DateTime d = Tz.Local(t);
            if (d.Hour == 0 && d.Minute == 0) return "24:00";
            return d.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        public static string Day(DateTime d) { return Days[(int)d.DayOfWeek] + " " + d.ToString("dd.MM.", CultureInfo.InvariantCulture); }
        public static string DayName(DateTime d) { return Days[(int)d.DayOfWeek]; }

        // „Di 15.12. 24:00" für Datenenden
        public static string DayTimeEnd(long t)
        {
            DateTime d = Tz.Local(t);
            if (d.Hour == 0 && d.Minute == 0) return Day(d.AddDays(-1)) + " 24:00";
            return Day(d.Date) + " " + d.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
    }

    static class Log
    {
        static string path;
        static readonly object Lk = new object();

        public static void Init(string dir) { path = Path.Combine(dir, "protokoll.txt"); }

        public static void Write(string msg)
        {
            try
            {
                lock (Lk)
                {
                    if (path == null) return;
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 300000)
                    {
                        string old = path + ".alt";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(path, old);
                    }
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + msg + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    static class AppPaths
    {
        public static string ExeDir()
        {
            return Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
        }

        // Daten liegen portabel neben der exe (Unterordner „Daten"), sonst unter %LOCALAPPDATA%
        public static string DataDir()
        {
            string env = Environment.GetEnvironmentVariable("STROMRADAR_DATA");
            if (!string.IsNullOrEmpty(env)) { Directory.CreateDirectory(env); return env; }
            string d = Path.Combine(ExeDir(), "Daten");
            if (Writable(d)) return d;
            d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StrompreisRadar");
            Directory.CreateDirectory(d);
            return d;
        }

        static bool Writable(string d)
        {
            try
            {
                Directory.CreateDirectory(d);
                string p = Path.Combine(d, ".schreibtest");
                File.WriteAllText(p, "ok");
                File.Delete(p);
                return true;
            }
            catch { return false; }
        }
    }

    static class Native
    {
        public static bool IsWindows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        const int SW_SHOWNOACTIVATE = 4;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

        public static void TryEnableDpiAwareness()
        {
            if (!IsWindows) return;
            try { SetProcessDPIAware(); } catch { }
        }

        public static void AllowAnyForeground()
        {
            if (!IsWindows) return;
            try { AllowSetForegroundWindow(-1); } catch { }
        }

        public static bool IsForeground(IntPtr h)
        {
            if (!IsWindows) return false;
            try { return GetForegroundWindow() == h; } catch { return false; }
        }

        public static void ShowNoActivate(IntPtr h)
        {
            if (!IsWindows) return;
            try { ShowWindow(h, SW_SHOWNOACTIVATE); } catch { }
        }

        // Fenster in der Z-Reihenfolge ganz nach oben holen, ohne Fokus zu nehmen und ohne dauerhaft „immer oben" zu bleiben
        public static void RaiseWithoutFocus(IntPtr h)
        {
            if (!IsWindows) return;
            try
            {
                uint f = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW;
                SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, f);
                SetWindowPos(h, HWND_NOTOPMOST, 0, 0, 0, 0, f);
            }
            catch { }
        }

        // Vollbild, Präsentation, gesperrter Bildschirm: dann nicht stören, sondern später nachholen
        public static bool UserBusyOrAway()
        {
            if (!IsWindows) return false;
            try
            {
                int s;
                if (SHQueryUserNotificationState(out s) == 0)
                    return s == 1 || s == 2 || s == 3 || s == 4 || s == 7;
            }
            catch { }
            return false;
        }
    }

    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(0x13, 0x15, 0x1A);
        public static readonly Color Card = Color.FromArgb(0x1B, 0x1F, 0x26);
        public static readonly Color CardHi = Color.FromArgb(0x25, 0x2A, 0x33);
        public static readonly Color Line = Color.FromArgb(0x2D, 0x33, 0x3D);
        public static readonly Color Text = Color.FromArgb(0xE8, 0xEA, 0xED);
        public static readonly Color Muted = Color.FromArgb(0x95, 0x9E, 0xAA);
        public static readonly Color Faint = Color.FromArgb(0x5A, 0x63, 0x6F);
        public static readonly Color Accent = Color.FromArgb(0x4C, 0xC2, 0xFF);
        public static readonly Color Cheap = Color.FromArgb(0x3D, 0xD6, 0x8C);
        public static readonly Color Mid = Color.FromArgb(0xF2, 0xC1, 0x4E);
        public static readonly Color Dear = Color.FromArgb(0xFF, 0x6B, 0x6B);
        public static readonly Color Ink = Color.FromArgb(0x10, 0x12, 0x16);

        public static Color Lerp(Color a, Color b, double t)
        {
            if (t < 0) t = 0; if (t > 1) t = 1;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        // 0 = günstig (grün) … 0,5 = mittel (gelb) … 1 = teuer (rot)
        public static Color Level(double t)
        {
            if (double.IsNaN(t)) t = 0.5;
            if (t < 0.5) return Lerp(Cheap, Mid, t * 2);
            return Lerp(Mid, Dear, (t - 0.5) * 2);
        }

        public static Color A(Color c, int alpha) { return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c); }
    }
}
