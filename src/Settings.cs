using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace DesktopSnow
{
    /// Settings shared by the snow process and the settings window. The ini file is the single source of truth:
    /// whoever changes something loads it, edits its own keys, saves, and (from the window) posts ReloadMessage.
    sealed class Settings
    {
        public const string ReloadMessage = "DesktopSnow.Reload";

        // min, max, default
        public static readonly int[] AmountRange = { 10, 600, 125 };    // flakes per 1920x1080
        public static readonly int[] SpeedRange = { 20, 300, 100 };     // percent
        public static readonly int[] HeightRange = { 0, 100, 18 };      // px
        public static readonly int[] BreakRange = { 50, 1500, 300 };    // px

        public int amount = AmountRange[2], speed = SpeedRange[2], height = HeightRange[2], breakDrop = BreakRange[2];
        public bool eco, frontOnly;
        public string lang;                                             // one of L.Codes, null = not chosen yet
        public readonly List<string> excluded = new List<string>();     // executable names, lower case

        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
        static readonly string Folder = FindFolder(), IniPath = Path.Combine(Folder, "DesktopSnow.ini");

        static string FindFolder()
        {
#if TEST
            string t = Environment.GetEnvironmentVariable("SNOW_DATA"); if (t != null) return t;
#endif
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopSnow");
        }

        /// Early builds kept the file next to the exe: move it to its new place, unless there already is one.
        public static void MoveOldFile()
        {
            string old = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DesktopSnow.ini");
            try
            {
                if (!File.Exists(old) || File.Exists(IniPath)) return;
                Directory.CreateDirectory(Folder);
                File.Copy(old, IniPath);
                File.Delete(old);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static int Clamp(int v, int[] range) { return Math.Max(range[0], Math.Min(range[1], v)); }

        /// Returns null if the file is busy, so the caller can keep its current values.
        public static Settings Load()
        {
            Settings s = new Settings();
            string[] lines;
            try
            {
                if (!File.Exists(IniPath)) return s;
                lines = File.ReadAllLines(IniPath, Encoding.UTF8);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            foreach (string line in lines)
            {
                int eq = line.IndexOf('='); if (eq < 0) continue;
                string k = line.Substring(0, eq).Trim(), t = line.Substring(eq + 1).Trim();
                if (k == "exclude") { if (t.Length > 0 && !s.excluded.Contains(t.ToLowerInvariant())) s.excluded.Add(t.ToLowerInvariant()); continue; }
                if (k == "lang") { if (Array.IndexOf(L.Codes, t) >= 0) s.lang = t; continue; }
                int v; if (!int.TryParse(t, out v)) continue;
                switch (k)
                {
                    case "amount": s.amount = Clamp(v, AmountRange); break;
                    case "speed": s.speed = Clamp(v, SpeedRange); break;
                    case "height": s.height = Clamp(v, HeightRange); break;
                    case "breakDrop": s.breakDrop = Clamp(v, BreakRange); break;
                    case "density": s.amount = v <= 0 ? 60 : v == 1 ? 125 : 280; break; // first version of the file
                    case "eco": s.eco = v != 0; break;
                    case "frontOnly": s.frontOnly = v != 0; break;
                }
            }
            return s;
        }

        public bool Save()
        {
            StringBuilder b = new StringBuilder();
            b.AppendFormat("amount={0}\r\nspeed={1}\r\nheight={2}\r\nbreakDrop={3}\r\neco={4}\r\nfrontOnly={5}\r\n", amount, speed, height, breakDrop, eco ? 1 : 0, frontOnly ? 1 : 0);
            if (lang != null) b.Append("lang=").Append(lang).Append("\r\n");
            foreach (string e in excluded) b.Append("exclude=").Append(e).Append("\r\n");
            try
            {
                // Replace in one step so the other process never sees a half-written file.
                Directory.CreateDirectory(Folder);
                string tmp = IniPath + ".tmp";
                File.WriteAllText(tmp, b.ToString(), new UTF8Encoding(false));
                if (File.Exists(IniPath)) File.Replace(tmp, IniPath, null); else File.Move(tmp, IniPath);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        // ---------------------------------------------------------------- start with Windows

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "DesktopSnow";
        static string RunCommand { get { return "\"" + ExePath + "\" --background"; } }

        public static bool AutoStart
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue(RunName, RunCommand); else k.DeleteValue(RunName, false);
            }
        }

        /// Keeps the entry valid if the program was moved to another folder.
        public static void RefreshAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k != null && k.GetValue(RunName) != null && !RunCommand.Equals(k.GetValue(RunName))) k.SetValue(RunName, RunCommand);
            }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }
    }

    /// Decides which top-level windows count as "windows", and which program they belong to.
    static class AppWindows
    {
        static readonly StringBuilder cls = new StringBuilder(128), path = new StringBuilder(1024);

        public static bool IsCandidate(IntPtr h, out RECT raw)
        {
            raw = new RECT();
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return false;
            int ex = Native.GetWindowLongW(h, -20);
            if ((ex & (0x20 | 0x80)) != 0) return false;            // click-through overlays, tool windows, our own windows
            int cloaked;
            if (!Native.GetWindowRect(h, out raw) || raw.Width < 120 || raw.Height < 50) return false;
            if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return false;
            uint key, fl; byte alpha;
            if ((ex & 0x80000) != 0 && Native.GetLayeredWindowAttributes(h, out key, out alpha, out fl) && (fl & 2) != 0 && alpha < 8) return false;
            string c = ClassOf(h);
            return !(c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Windows.UI.Core.CoreWindow" || c == "XamlExplorerHostIslandWindow" || c == "#32768");
        }

        static string ClassOf(IntPtr h) { cls.Length = 0; Native.GetClassNameW(h, cls, 128); return cls.ToString(); }

        /// Full path of the program that owns the window ("" if unknown). Store apps are looked up through their frame window.
        public static string PathOf(IntPtr h)
        {
            uint pid, inner;
            Native.GetWindowThreadProcessId(h, out pid);
            if (ClassOf(h) == "ApplicationFrameWindow")
            {
                IntPtr c = Native.FindWindowExW(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
                if (c == IntPtr.Zero) return "";
                Native.GetWindowThreadProcessId(c, out inner);
                if (inner != 0) pid = inner;
            }
            IntPtr p = Native.OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            uint n = (uint)path.Capacity; path.Length = 0;
            bool ok = Native.QueryFullProcessImageNameW(p, 0, path, ref n);
            Native.CloseHandle(p);
            return ok ? path.ToString() : "";
        }

        public static string NameOf(string fullPath) { return fullPath.Substring(fullPath.LastIndexOf('\\') + 1).ToLowerInvariant(); }
    }
}
