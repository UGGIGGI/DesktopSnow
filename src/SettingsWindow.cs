using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DesktopSnow
{
    /// The settings window. Runs in its own process (DesktopSnow.exe --settings); the snow process only sees the ini file
    /// and a "reload" message, so closing this window has no effect on the snow.
    sealed class SettingsWindow : Form
    {
        const int W = 780, H = 556, HeroH = 172;

        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);

        readonly Scene scene = new Scene();
        readonly SnowSlider amount = new SnowSlider(Settings.AmountRange, 5);
        readonly SnowSlider speed = new SnowSlider(Settings.SpeedRange, 5);
        readonly SnowSlider height = new SnowSlider(Settings.HeightRange, 1);
        readonly SnowSlider drop = new SnowSlider(Settings.BreakRange, 10);
        readonly Label listTitle = new Label(), listNote = new Label();
        readonly AppList list = new AppList();
        readonly SnowToggle auto = new SnowToggle();
        readonly SnowButton reset = new SnowButton(), power = new SnowButton();
        readonly LangButton langs;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer(), save = new System.Windows.Forms.Timer(), poll = new System.Windows.Forms.Timer();
        readonly List<string> excluded = new List<string>();
        readonly Dictionary<string, Image> icons = new Dictionary<string, Image>();
        readonly Dictionary<string, string> names = new Dictionary<string, string>();
        readonly uint reloadMsg = Native.RegisterWindowMessageW(Settings.ReloadMessage);
        float s = 1; bool loading, saveFailed; string listKey, lang;

        public static void Run()
        {
            foreach (string caption in L.Caption) // already open, in whatever language
            {
                IntPtr open = Native.FindWindowExW(IntPtr.Zero, IntPtr.Zero, null, caption);
                if (open != IntPtr.Zero) { Native.ShowWindow(open, 9); Native.SetForegroundWindow(open); return; }
            }
            try { Native.SetProcessDpiAwarenessContext((IntPtr)(-4)); SetPreferredAppMode(2); } catch (EntryPointNotFoundException) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SettingsWindow());
        }

        SettingsWindow()
        {
            AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            BackColor = Theme.Body; ForeColor = Theme.Text; StartPosition = FormStartPosition.Manual; KeyPreview = true;
            Icon = Icon.ExtractAssociatedIcon(Settings.ExePath);

            listTitle.ForeColor = Theme.Text; listNote.ForeColor = Theme.Muted;
            langs = new LangButton(scene);
            Controls.AddRange(new Control[] { langs, scene, amount, speed, height, drop, listTitle, listNote, list, auto, reset, power });
            for (int i = 0; i < Controls.Count; i++) Controls[i].TabIndex = i;

            Settings c = Settings.Load() ?? new Settings();
            Show(c); excluded.AddRange(c.excluded);
            lang = c.lang; L.Use(lang); SetTexts();
            loading = true; auto.Checked = Settings.AutoStart; loading = false;

            foreach (SnowSlider q in new SnowSlider[] { amount, speed, height, drop }) q.Changed += delegate { Changed(); };
            list.Toggled += delegate(AppItem a) { excluded.Remove(a.exe); if (a.excluded) excluded.Add(a.exe); Changed(); };
            reset.Click += delegate { Settings d = new Settings(); Show(d); Changed(); };
            auto.CheckedChanged += delegate { SetAutoStart(); };
            power.Click += delegate { TogglePower(); };
            langs.Picked += delegate(int i) { lang = L.Codes[i]; L.Use(lang); SetTexts(); Arrange(s); UpdateStatus(); listKey = null; RefreshList(); Changed(); };

            anim.Interval = 33; anim.Tick += delegate { if (WindowState != FormWindowState.Minimized) scene.Tick(); };
            save.Interval = 60; save.Tick += delegate { Flush(); };
            poll.Interval = 1500; poll.Tick += delegate { UpdateStatus(); RefreshList(); };
        }

        void Show(Settings c)
        {
            amount.Value = c.amount; speed.Value = c.speed; height.Value = c.height; drop.Value = c.breakDrop;
            scene.Amount = c.amount; scene.Speed = c.speed;
        }

        void SetTexts()
        {
            Text = L.T(L.Caption);
            amount.SetText(L.T(L.Amount), L.T(L.UnitFlakes)); speed.SetText(L.T(L.Speed), L.T(L.UnitPercent));
            height.SetText(L.T(L.Height), L.T(L.UnitPixels)); drop.SetText(L.T(L.Break), L.T(L.UnitPixels));
            listTitle.Text = list.AccessibleName = L.T(L.ListTitle); listNote.Text = L.T(L.ListNote);
            auto.Text = L.T(L.AutoStart); reset.Text = L.T(L.Reset);
            langs.Text = L.Names[L.Current]; langs.AccessibleName = L.T(L.Language) + ": " + langs.Text;
        }

        // ---------------------------------------------------------------- layout & DPI

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1, cap = ColorTranslator.ToWin32(Theme.Sky), txt = ColorTranslator.ToWin32(Theme.Text);
            Native.DwmSetWindowAttribute(Handle, 20, ref on, 4);
            Native.DwmSetWindowAttribute(Handle, 35, ref cap, 4);   // title bar continues the night sky (Windows 11)
            Native.DwmSetWindowAttribute(Handle, 36, ref txt, 4);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Screen sc = Screen.FromPoint(Cursor.Position);
            Location = sc.WorkingArea.Location;
            uint dx, dy; float k = Native.GetDpiForMonitor(Native.MonitorFromWindow(Handle, 2), 0, out dx, out dy) == 0 ? dx / 96f : 1;
#if TEST
            string t = Environment.GetEnvironmentVariable("SNOW_SCALE"), at = Environment.GetEnvironmentVariable("SNOW_AT");
            if (t != null) k = float.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
#endif
            Arrange(k);
            Rectangle a = sc.WorkingArea;
            Location = new Point(a.X + Math.Max(0, (a.Width - Width) / 2), a.Y + Math.Max(0, (a.Height - Height) / 2));
#if TEST
            if (at != null) Location = new Point(int.Parse(at.Split(',')[0]), int.Parse(at.Split(',')[1]));
#endif
            UpdateStatus(); RefreshList();
            anim.Start(); poll.Start();
        }

        void Arrange(float k)
        {
            s = k;
            SuspendLayout();
            ClientSize = new Size((int)(W * s), (int)(H * s));
            Put(scene, 0, 0, W, HeroH); scene.SetScale(s);
            SnowSlider[] q = { amount, speed, height, drop };
            for (int i = 0; i < 4; i++) { q[i].S = s; Put(q[i], 32, 194 + i * 72, 336, 60); }
            listTitle.Font = Theme.Font(14 * s, false); Put(listTitle, 408, 194, 336, 21);
            listNote.Font = Theme.Font(12 * s, false); Put(listNote, 409, 216, 336, 19);
            listTitle.Padding = listNote.Padding = Padding.Empty;
            list.S = s; list.ItemHeight = Math.Min(255, (int)(46 * s)); Put(list, 412, 244, 336, 230);
            auto.S = reset.S = power.S = langs.S = s;
            Put(langs, 634, 16, 118, 30);
            // The buttons are as wide as their text needs, flush right; the switch gets the rest.
            float pw = Math.Max(106, Math.Max(TextWidth(L.T(L.TurnOff)), TextWidth(L.T(L.TurnOn))) + 30), rw = Math.Max(104, TextWidth(reset.Text) + 30), rx = 750 - pw - 8 - rw;
            Put(auto, 29, 502, rx - 29 - 12, 32); Put(reset, rx, 500, rw, 36); Put(power, 750 - pw, 500, pw, 36);
            ResumeLayout(); Invalidate(true);
        }

        float TextWidth(string t) { using (Font f = Theme.Font(13.5f * s, true)) return TextRenderer.MeasureText(t, f, Size.Empty, TextFormatFlags.NoPadding).Width / s; }
        void Put(Control c, float x, float y, float w, float h) { c.SetBounds((int)(x * s), (int)(y * s), (int)(w * s), (int)(h * s)); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x2E0) // WM_DPICHANGED: moved to a monitor with another scale
            {
                RECT r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                Arrange(((int)m.WParam & 0xffff) / 96f); Location = new Point(r.left, r.top);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape) Close(); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (save.Enabled) Flush(); base.OnFormClosing(e); }

        // ---------------------------------------------------------------- saving

        void Changed()
        {
            scene.Amount = amount.Value; scene.Speed = speed.Value;
            if (!save.Enabled) save.Start(); // several changes while dragging become one write
        }

        void Flush()
        {
            Settings c = Settings.Load();
            bool ok = c != null;
            if (ok)
            {
                c.amount = amount.Value; c.speed = speed.Value; c.height = height.Value; c.breakDrop = drop.Value;
                c.excluded.Clear(); c.excluded.AddRange(excluded);
                if (lang != null) c.lang = lang;
                ok = c.Save();
            }
            save.Enabled = !ok; // keeps retrying while the file is not writable
            if (saveFailed == ok) { saveFailed = !ok; UpdateStatus(); }
            IntPtr w = SnowWindow();
            if (ok && w != IntPtr.Zero) Native.PostMessageW(w, reloadMsg, IntPtr.Zero, IntPtr.Zero);
        }

        static IntPtr SnowWindow() { return Native.FindWindowExW(IntPtr.Zero, IntPtr.Zero, "DesktopSnowWnd", "Desktop Snow"); }

        void UpdateStatus()
        {
            bool on = SnowWindow() != IntPtr.Zero;
            power.Text = L.T(on ? L.TurnOff : L.TurnOn); power.Primary = !on; power.Invalidate();
            scene.SetText(L.T(L.App), L.T(saveFailed ? L.SaveFailed : on ? L.StatusOn : L.StatusOff));
        }

        void TogglePower()
        {
            IntPtr w = SnowWindow();
            if (w != IntPtr.Zero) Native.PostMessageW(w, 0x10, IntPtr.Zero, IntPtr.Zero);
            else
            {
                try { using (Process.Start(Settings.ExePath, "--background")) { } }
                catch (System.ComponentModel.Win32Exception) { return; }
            }
            for (int i = 0; i < 20 && (SnowWindow() != IntPtr.Zero) == (w != IntPtr.Zero); i++) System.Threading.Thread.Sleep(50);
            UpdateStatus();
        }

        void SetAutoStart()
        {
            if (loading) return;
            try { Settings.AutoStart = auto.Checked; }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            loading = true; auto.Checked = Settings.AutoStart; loading = false;
        }

        // ---------------------------------------------------------------- running programs

        void RefreshList()
        {
            List<AppItem> items = new List<AppItem>();
            StringBuilder title = new StringBuilder(256);
            string self = AppWindows.NameOf(Settings.ExePath);
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                RECT r;
                if (!AppWindows.IsCandidate(h, out r)) return true;
                string path = AppWindows.PathOf(h), exe = AppWindows.NameOf(path);
                if (exe.Length == 0 || exe == self) return true;
                title.Length = 0; Native.GetWindowTextW(h, title, 256);
                foreach (AppItem o in items) if (o.exe == exe) { if (o.detail.Length == 0) o.detail = title.ToString(); return true; }
                items.Add(new AppItem { exe = exe, name = NiceName(path, exe), detail = title.ToString(), icon = IconOf(path, exe), excluded = excluded.Contains(exe) });
                return true;
            }, IntPtr.Zero);
            items.Sort(delegate(AppItem a, AppItem b) { return string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase); });
            foreach (string e in excluded)
            {
                bool found = false; foreach (AppItem o in items) found |= o.exe == e;
                Image ic; string nm;
                if (!found) items.Add(new AppItem { exe = e, name = names.TryGetValue(e, out nm) ? nm : e, detail = L.T(L.NoWindow), icon = icons.TryGetValue(e, out ic) ? ic : null, excluded = true });
            }
            StringBuilder key = new StringBuilder();
            foreach (AppItem o in items) { if (o.detail.Length == 0) o.detail = o.exe; key.Append(o.exe).Append('|').Append(o.detail).Append('|').Append(o.excluded).Append('\n'); }
            if (key.ToString() == listKey) return;
            listKey = key.ToString();
            int top = list.TopIndex; AppItem was = list.SelectedItem as AppItem;
            list.BeginUpdate(); list.Items.Clear();
            foreach (AppItem o in items) { list.Items.Add(o); if (was != null && was.exe == o.exe) list.SelectedIndex = list.Items.Count - 1; }
            if (top >= 0 && top < list.Items.Count) list.TopIndex = top;
            list.EndUpdate();
        }

        string NiceName(string path, string exe)
        {
            string n;
            if (names.TryGetValue(exe, out n)) return n;
            n = null;
            try { n = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch (FileNotFoundException) { } catch (UnauthorizedAccessException) { }
            if (string.IsNullOrWhiteSpace(n)) n = exe;
            return names[exe] = n.Trim();
        }

        Image IconOf(string path, string exe)
        {
            Image i;
            if (icons.TryGetValue(exe, out i)) return i;
            try { using (Icon c = Icon.ExtractAssociatedIcon(path)) i = c.ToBitmap(); } catch (IOException) { } catch (ArgumentException) { } catch (UnauthorizedAccessException) { }
            return icons[exe] = i;
        }
    }
}
