using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

[assembly: AssemblyTitle("Desktop Snow")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace DesktopSnow
{
    unsafe static class Program
    {
        const uint EX_TOPMOST = 0x8, EX_TRANSPARENT = 0x20, EX_TOOL = 0x80, EX_LAYERED = 0x80000, EX_NOREDIR = 0x200000, EX_NOACTIVATE = 0x8000000;
        static readonly IntPtr TOPMOST = (IntPtr)(-1);
        const uint WM_TRAY = 0x8001;

        static readonly World world = new World();
        static Gpu gpu;
        static IntPtr inst, mainWnd, inputWnd, handCursor;
        static WndProc wndProc; static WinEventProc eventProc; static EnumWindowsProc enumProc; static EnumMonitorsProc monProc; // keep alive
        static NOTIFYICONDATA tray; static uint taskbarCreated, reloadMsg;
        static bool quit, paused, eco, frontOnly, scanDirty = true, monsDirty = true, reload = true, inputShown, sessionBlocked;
        static RECT inputRect;
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static Settings cfg = new Settings();

        static double Now { get { return clock.Elapsed.TotalSeconds; } }

        [STAThread]
        static void Main(string[] args)
        {
            bool first, background = Array.IndexOf(args, "--background") >= 0;
            Settings.MoveOldFile();
            if (Array.IndexOf(args, "--settings") >= 0) { SettingsWindow.Run(); return; }
            using (Mutex mx = new Mutex(true, "DesktopSnow.SingleInstance", out first))
            {
                if (!first)
                {
                    if (!background) SettingsWindow.Run(); // already snowing: just show the settings
                    return;
                }
                try { Native.SetProcessDpiAwarenessContext((IntPtr)(-4)); } catch (EntryPointNotFoundException) { }
                GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
                Settings.RefreshAutoStart();
                CreateWindows();
                if (!background) OpenSettings();
                try { Loop(); }
                finally
                {
                    Native.Shell_NotifyIconW(2, ref tray);
                    DropGpu();
                }
            }
        }

        // ---------------------------------------------------------------- windows

        static void CreateWindows()
        {
            inst = Native.GetModuleHandleW(null);
            wndProc = OnMessage;
            handCursor = Native.LoadCursorW(IntPtr.Zero, (IntPtr)32649);
            WNDCLASSEX c = new WNDCLASSEX();
            c.cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)); c.lpfnWndProc = wndProc; c.hInstance = inst; c.lpszClassName = "DesktopSnowWnd";
            c.hCursor = Native.LoadCursorW(IntPtr.Zero, (IntPtr)32512);
            Native.RegisterClassExW(ref c);

            mainWnd = Native.CreateWindowExW(EX_TOOL, "DesktopSnowWnd", "Desktop Snow", 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            // A tiny invisible window that is only placed under the cursor while it hovers a snowball or a snow bank.
            // Everything else on the desktop stays fully clickable, and no global mouse hook is needed.
            inputWnd = Native.CreateWindowExW(EX_TOPMOST | EX_TOOL | EX_LAYERED | EX_NOACTIVATE, "DesktopSnowWnd", "Desktop Snow Input", 0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            Native.SetLayeredWindowAttributes(inputWnd, 0, 1, 2);

            taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
            reloadMsg = Native.RegisterWindowMessageW(Settings.ReloadMessage);
            tray = new NOTIFYICONDATA();
            tray.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)); tray.hWnd = mainWnd; tray.uID = 1; tray.uFlags = 7; tray.uCallbackMessage = WM_TRAY;
            tray.hIcon = Native.LoadImageW(inst, (IntPtr)32512, 1, 16, 16, 0);
            tray.szTip = L.T(L.App); tray.szInfo = ""; tray.szInfoTitle = "";
            Native.Shell_NotifyIconW(0, ref tray);

            eventProc = OnWinEvent; enumProc = OnEnumWindow; monProc = OnEnumMonitor;
            Native.SetWinEventHook(0x3, 0x3, IntPtr.Zero, eventProc, 0, 0, 2);          // foreground
            Native.SetWinEventHook(0xA, 0xB, IntPtr.Zero, eventProc, 0, 0, 2);          // move/size
            Native.SetWinEventHook(0x16, 0x17, IntPtr.Zero, eventProc, 0, 0, 2);        // minimize/restore
            Native.SetWinEventHook(0x8001, 0x8003, IntPtr.Zero, eventProc, 0, 0, 2);    // destroy/show/hide
        }

        static void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (obj == 0 && child == 0) scanDirty = true;
        }

        static IntPtr OnMessage(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (h == inputWnd)
            {
                switch (m)
                {
                    case 0x21: return (IntPtr)3;                             // WM_MOUSEACTIVATE -> no activate
                    case 0x20: Native.SetCursor(handCursor); return (IntPtr)1;
                    case 0x201:
                    case 0x203:
                        POINT p;
                        if (Cursor(out p) && world.MouseDown(p.x, p.y)) Native.SetCapture(h);
                        return IntPtr.Zero;
                    case 0x202: world.MouseUp(); Native.ReleaseCapture(); return IntPtr.Zero;
                    case 0x215: world.MouseUp(); return IntPtr.Zero;         // capture lost
                }
            }
            else if (h == mainWnd)
            {
                if (m == WM_TRAY && (int)l == 0x205) { ShowMenu(); return IntPtr.Zero; }
                if (m == WM_TRAY && (int)l == 0x202) { OpenSettings(); return IntPtr.Zero; }
                if (m == reloadMsg && m != 0) { reload = true; return IntPtr.Zero; }
                if (m == 0x7E || m == 0x1A) monsDirty = true;                // display / work area changed
                if (m == 0x10 || m == 0x16) quit = true;                     // WM_CLOSE / WM_ENDSESSION
                if (m == taskbarCreated && m != 0) { Native.Shell_NotifyIconW(0, ref tray); monsDirty = true; }
#if TEST
                if (m == 0x8010) { testX = (int)w; testY = (int)l; testCursor = true; return IntPtr.Zero; }
                if (m == 0x8011) { DumpState(); return (IntPtr)world.balls.Count; }
                if (m == 0x8013) { foreach (Win q in world.wins) if (q.bank.h != null) Fill(q.bank, (int)w); foreach (Mon q in world.mons) Fill(q.ground, (int)w); return IntPtr.Zero; }
                if (m == 0x8012) { Gpu.ForceFull = (int)w != 0; return IntPtr.Zero; }
#endif
            }
            return Native.DefWindowProcW(h, m, w, l);
        }

#if TEST
        static int testX, testY; static bool testCursor; static double cpuAcc; static int frames; static double statT;
        static void DumpState()
        {
            StringBuilder s = new StringBuilder();
            double t = Now - statT;
            s.AppendFormat("fps={0:F1} cpuMsPerFrame={1:F3} broken={2} held={3} input={4} [{5},{6},{7},{8}] gc0={9}\r\n", frames / t, cpuAcc / Math.Max(1, frames) * 1000, world.broken, world.held != null, inputShown, inputRect.left, inputRect.top, inputRect.right, inputRect.bottom, GC.CollectionCount(0));
            statT = Now; frames = 0; cpuAcc = 0;
            s.AppendFormat("lang={0} tip={1} menu={2}|{3}|{4}\r\n", L.Codes[L.Current], tray.szTip, L.T(L.MenuSettings), L.T(L.MenuFront), L.T(L.MenuExit));
            s.AppendFormat("cfg amount={0} speed={1} height={2} break={3}\r\n", world.amount, world.speed, world.maxHeight, world.breakDrop);
            foreach (Mon m in world.mons) s.AppendFormat("mon {0},{1} {2}x{3} visible={4} flakes={5} ground={6} avgH={7:F2}\r\n", m.bounds.left, m.bounds.top, m.bounds.Width, m.bounds.Height, m.visible, m.count, m.ground.top, Avg(m.ground));
            foreach (Win w in world.wins) s.AppendFormat("win {0:X} [{1},{2},{3},{4}] covering={5} avgH={6:F2} exe={7} excluded={8}\r\n", (long)w.hwnd, w.r.left, w.r.top, w.r.right, w.r.bottom, w.covering, w.bank.h == null ? -1 : Avg(w.bank), w.exe, w.excluded);
            foreach (Ball b in world.balls) s.AppendFormat("ball x={0:F0} y={1:F0} r={2:F1} v={3:F0},{4:F0} rest={5}\r\n", b.x, b.y, b.r, b.vx, b.vy, b.rest != null);
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "state.txt"), s.ToString());
        }
        static void Fill(Bank b, int pct) { for (int i = 0; i < b.n; i++) b.h[i] = b.cap[i] * pct / 100f; b.active = 60; }
        static float Avg(Bank b) { float s = 0; for (int i = 0; i < b.n; i++) s += b.h[i]; return s / b.n; }
#endif

        static bool Cursor(out POINT p)
        {
#if TEST
            if (testCursor) { p.x = testX; p.y = testY; return true; }
#endif
            return Native.GetCursorPos(out p);
        }

        // ---------------------------------------------------------------- monitors & window tracking

        static readonly List<IntPtr> monHandles = new List<IntPtr>();
        static bool OnEnumMonitor(IntPtr mon, IntPtr dc, IntPtr r, IntPtr lp) { monHandles.Add(mon); return true; }

        static void RebuildMonitors()
        {
            monsDirty = false; scanDirty = true;
            foreach (Mon m in world.mons) { if (m.target != null) m.target.Dispose(); Native.DestroyWindow(m.hwnd); }
            List<Mon> old = new List<Mon>(world.mons);
            world.mons.Clear(); monHandles.Clear();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, monProc, IntPtr.Zero);
            foreach (IntPtr h in monHandles)
            {
                MONITORINFO mi = new MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!Native.GetMonitorInfoW(h, ref mi)) continue;
                Mon m = new Mon(); m.handle = h; m.bounds = mi.rcMonitor; m.work = mi.rcWork;
                uint dx, dy; m.scale = Native.GetDpiForMonitor(h, 0, out dx, out dy) == 0 ? Math.Max(1, dx / 96f) : 1;
                foreach (Mon o in old) if (o.bounds.Same(ref m.bounds)) { m.ground = o.ground; m.flakes = o.flakes; }
                if (m.ground == null) m.ground = world.NewBank(true, null);
                world.InitFlakes(m);
                m.hwnd = Native.CreateWindowExW(EX_TOPMOST | EX_TRANSPARENT | EX_TOOL | EX_LAYERED | EX_NOREDIR | EX_NOACTIVATE, "DesktopSnowWnd", "Desktop Snow Overlay", 0x80000000,
                    m.bounds.left, m.bounds.top, m.bounds.Width, m.bounds.Height, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
                Native.SetLayeredWindowAttributes(m.hwnd, 0, 255, 2);
                // Tell the shell this full-screen sized window is not a full-screen app (keeps taskbar and notifications normal).
                Native.SetPropW(m.hwnd, "NonRudeHWND", (IntPtr)1);
                world.mons.Add(m);
            }
            UpdateGround();
        }

        /// Ground = top of a bottom-docked taskbar, or the screen bottom (auto-hidden / other side).
        static void UpdateGround()
        {
            foreach (Mon m in world.mons)
            {
                int top = m.bounds.bottom;
                IntPtr h = IntPtr.Zero;
                for (int pass = 0; pass < 2; pass++)
                {
                    h = IntPtr.Zero;
                    while ((h = Native.FindWindowExW(IntPtr.Zero, h, pass == 0 ? "Shell_TrayWnd" : "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                    {
                        RECT r;
                        if (!Native.IsWindowVisible(h) || !Native.GetWindowRect(h, out r)) continue;
                        int cx = (r.left + r.right) / 2;
                        if (cx < m.bounds.left || cx >= m.bounds.right || r.Width < m.bounds.Width / 2) continue;
                        if (r.top > m.bounds.top + m.bounds.Height / 2 && r.top < m.bounds.bottom - 6) top = r.top;
                    }
                }
                if (m.ground.h == null || m.ground.top != top || m.ground.width != m.bounds.Width || m.ground.left != m.bounds.left || m.ground.scale != m.scale)
                {
                    m.ground.Resize(m.bounds.left, top, m.bounds.Width, m.scale);
                    world.masksDirty = true;
                }
            }
        }

        static readonly List<Win> next = new List<Win>();

        static bool OnEnumWindow(IntPtr h, IntPtr lp)
        {
            RECT raw, fr;
            if (!AppWindows.IsCandidate(h, out raw)) return true;
            if (Native.DwmGetWindowAttribute(h, 9, out fr, 16) != 0) fr = raw;

            Win w = null;
            for (int i = 0; i < world.wins.Count; i++) if (world.wins[i].hwnd == h) { w = world.wins[i]; break; }
            bool isNew = w == null;
            if (isNew) { w = new Win(); w.hwnd = h; w.bank = world.NewBank(false, w); }
            if (w.exe.Length == 0)
            {
                w.exe = AppWindows.NameOf(AppWindows.PathOf(h));
                w.excluded = cfg.excluded.Contains(w.exe);
                w.bank.SetMax(w.excluded ? 0 : world.maxHeight);
            }
            w.ol = fr.left - raw.left; w.ot = fr.top - raw.top; w.or = fr.right - raw.right; w.ob = fr.bottom - raw.bottom;
            w.seen = true; w.raw = raw;
            Place(w, fr, isNew);
            next.Add(w);
            return true;
        }

        static void Place(Win w, RECT fr, bool isNew)
        {
            bool zoom = Native.IsZoomed(w.hwnd), cover = zoom;
            Mon mon = null;
            if (zoom) { IntPtr mh = Native.MonitorFromWindow(w.hwnd, 2); foreach (Mon m in world.mons) if (m.handle == mh) mon = m; }
            else
                foreach (Mon m in world.mons)
                    if (fr.left <= m.work.left + 1 && fr.top <= m.work.top + 1 && fr.right >= m.work.right - 1 && fr.bottom >= m.work.bottom - 1) { cover = true; mon = m; }
            if (cover != w.covering) world.masksDirty = true;
            w.covering = cover;
            if (mon == null) mon = world.MonAt((fr.left + fr.right) / 2, Math.Max(fr.top, (fr.top + fr.bottom) / 2));
            w.mon = mon;
            RECT old = w.r;
            if (!isNew && old.Same(ref fr) && w.bank.h != null) return;
            w.r = fr;
            world.masksDirty = true;
            if (cover) { if (w.bank.h == null) w.bank.Resize(fr.left, fr.top, fr.Width, mon != null ? mon.scale : 1); return; } // keep the snow for when it is restored
            float sc = mon != null ? mon.scale : 1;
            bool moved = !isNew && w.bank.h != null && w.bank.width == fr.Width;
            int dx = fr.left - w.bank.left, dy = fr.top - w.bank.top;
            w.bank.Resize(fr.left, fr.top, fr.Width, sc);
            if (moved && (dx != 0 || dy != 0)) world.WindowMoved(w, dx, dy);
        }

        static void Scan()
        {
            scanDirty = false;
            UpdateGround();
            foreach (Win w in world.wins) w.seen = false;
            next.Clear();
            Native.EnumWindows(enumProc, IntPtr.Zero);
            bool changed = next.Count != world.wins.Count;
            for (int i = 0; i < world.wins.Count; i++)
            {
                Win w = world.wins[i];
                if (!w.seen) { world.WindowGone(w); changed = true; }
                else if (!changed && next[i] != w) changed = true;
            }
            if (changed) { world.wins.Clear(); world.wins.AddRange(next); world.masksDirty = true; }
            UpdateVisibility();
        }

        /// Cheap per-frame check: only reacts when a rectangle really changed.
        static void Track()
        {
            bool any = false;
            for (int i = 0; i < world.wins.Count; i++)
            {
                Win w = world.wins[i]; RECT raw;
                if (!Native.GetWindowRect(w.hwnd, out raw)) { scanDirty = true; continue; }
                if (raw.Same(ref w.raw)) continue;
                w.raw = raw; any = true;
                RECT fr;
                if (Native.IsIconic(w.hwnd)) { scanDirty = true; continue; }
                if (Native.IsZoomed(w.hwnd) != w.covering) { scanDirty = true; if (Native.DwmGetWindowAttribute(w.hwnd, 9, out fr, 16) != 0) fr = raw; }
                else { fr.left = raw.left + w.ol; fr.top = raw.top + w.ot; fr.right = raw.right + w.or; fr.bottom = raw.bottom + w.ob; }
                Place(w, fr, false);
            }
            if (any) UpdateVisibility();
        }

        static void UpdateVisibility()
        {
            foreach (Mon m in world.mons)
            {
                bool vis = !paused && !sessionBlocked;
                for (int i = 0; i < world.wins.Count && vis; i++)
                {
                    Win w = world.wins[i];
                    if (w.mon != m) continue;
                    if (w.covering) vis = false;
                    else if (frontOnly) break; // only the front-most window decides
                }
                if (vis == m.visible) continue;
                m.visible = vis;
                if (m.target != null) m.target.Invalidate();
                if (!vis) Native.ShowWindow(m.hwnd, 0);
                else Native.SetWindowPos(m.hwnd, TOPMOST, 0, 0, 0, 0, 0x53); // show, no move/size/activate
            }
        }

        // ---------------------------------------------------------------- main loop

        static void DropGpu()
        {
            foreach (Mon m in world.mons) if (m.target != null) { m.target.Dispose(); m.target = null; }
            if (gpu != null) { gpu.Dispose(); gpu = null; }
        }

        static void Loop()
        {
            double last = Now, lastScan = -1, lastCheck = -1, lastFail = -10; int fails = 0;
            MSG msg; bool wasIdle = true;
            while (!quit)
            {
                while (Native.PeekMessageW(out msg, IntPtr.Zero, 0, 0, 1)) { if (msg.message == 0x12) quit = true; Native.DispatchMessageW(ref msg); }
                double now = Now;

                // Lock screen / UAC desktop: the cursor is not readable, nothing to draw.
                POINT cur; bool ok = Cursor(out cur);
                if (ok == sessionBlocked) { sessionBlocked = !ok; scanDirty = true; }

                if (reload) ApplySettings();
                if (monsDirty) RebuildMonitors();
                if (scanDirty && now - lastScan > 0.08 || now - lastScan > 1.0) { Scan(); lastScan = now; }
                else if (!wasIdle || now - lastCheck > 0.2) { Track(); lastCheck = now; }

                bool any = false;
                for (int i = 0; i < world.mons.Count; i++) any |= world.mons[i].visible;
                if (!any)
                {
                    if (inputShown) HideInput();
                    if (world.held != null) world.MouseUp();
                    wasIdle = true;
                    Native.MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, scanDirty ? 80u : 250u, 0x4FF, 4);
                    continue;
                }
                if (wasIdle) { wasIdle = false; last = Now; world.CursorLost(); }

                // Pace to the compositor; cap very high refresh rates and guard against DwmFlush returning immediately.
                double target = eco ? 0.030 : 0.0125, t = Now;
                do { double a = Now; Native.DwmFlush(); if (Now - a < 0.001) Thread.Sleep(4); } while (Now - last < target && Now - t < 0.1);
                now = Now;
                float dt = (float)Math.Min(0.05, now - last); last = now;

                if (!Cursor(out cur)) continue;
                bool btn = Native.GetAsyncKeyState(1) < 0 || Native.GetAsyncKeyState(2) < 0;
                world.Step(dt, cur.x, cur.y, btn);
                UpdateInput(cur, btn);

                try
                {
                    if (gpu == null) gpu = new Gpu();
                    for (int i = 0; i < world.mons.Count; i++)
                    {
                        Mon m = world.mons[i];
                        if (!m.visible) continue;
                        if (m.target == null) m.target = gpu.CreateTarget(m.hwnd, m.bounds.Width, m.bounds.Height);
                        int erase; Inst* p = gpu.Begin(m.target, m.bounds.left, m.bounds.top, out erase);
                        gpu.End(m.target, erase, world.Draw(m, p, m.target.dirty[0]), m.bounds.left, m.bounds.top);
                    }
                    fails = 0;
                }
                catch (GpuException)
                {
                    // Driver reset / GPU removed: rebuild the device, give up only if it keeps failing.
                    DropGpu();
                    if (now - lastFail > 30) fails = 0;
                    lastFail = now;
                    if (++fails > 5) throw;
                    Thread.Sleep(500);
                }
#if TEST
                cpuAcc += Now - now; frames++;
#endif
            }
        }

        // ---------------------------------------------------------------- click target under the cursor

        static void UpdateInput(POINT c, bool btn)
        {
            if (world.held != null) return; // captured: keep it where it is
            RECT r = new RECT(); bool want = false;
            if (!btn)
            {
                Mon m = world.MonAt(c.x, c.y);
                if (m != null && m.visible)
                {
                    Ball b = world.BallAt(c.x, c.y);
                    if (b != null)
                    {
                        int e = (int)b.r + 6; want = true;
                        r.left = (int)b.x - e; r.right = (int)b.x + e; r.top = (int)b.y - e; r.bottom = (int)b.y + e;
                        if (b.rest != null) r.bottom = Math.Min(r.bottom, b.rest.top);
                    }
                    else
                    {
                        float depth; Bank s = world.SnowAt(c.x, c.y, out depth);
                        if (s != null)
                        {
                            want = true; int gx = c.x / 32 * 32; // coarse steps: far fewer SetWindowPos calls
                            r.left = Math.Max(s.left, gx - 32); r.right = Math.Min(s.left + s.width, gx + 64); r.top = s.top - ((int)depth / 8 + 2) * 8; r.bottom = s.top;
                        }
                    }
                }
            }
            else if (inputShown) return;
            if (!want) { if (inputShown) HideInput(); return; }
            if (inputShown && r.Same(ref inputRect)) return;
            inputRect = r; inputShown = true;
            Native.SetWindowPos(inputWnd, TOPMOST, r.left, r.top, r.Width, r.Height, 0x50);
        }

        static void HideInput() { inputShown = false; Native.ShowWindow(inputWnd, 0); }

        // ---------------------------------------------------------------- tray menu & settings

        static void ShowMenu()
        {
            IntPtr m = Native.CreatePopupMenu();
            Item(m, 7, L.T(L.MenuSettings), false);
            Native.AppendMenuW(m, 0x800, UIntPtr.Zero, null);
            Item(m, 1, L.T(L.MenuEco), eco);
            Item(m, 2, L.T(L.MenuFront), frontOnly);
            Item(m, 3, L.T(L.AutoStart), Settings.AutoStart);
            Native.AppendMenuW(m, 0x800, UIntPtr.Zero, null);
            Item(m, 4, L.T(L.MenuClear), false);
            Item(m, 5, L.T(L.MenuPause), paused);
            Native.AppendMenuW(m, 0x800, UIntPtr.Zero, null);
            Item(m, 6, L.T(L.MenuExit), false);
            POINT p; Native.GetCursorPos(out p);
            Native.SetForegroundWindow(mainWnd);
            int id = Native.TrackPopupMenu(m, 0x100 | 0x80 | 0x2, p.x, p.y, 0, mainWnd, IntPtr.Zero);
            Native.DestroyMenu(m);
            if (id == 0) return;
            switch (id)
            {
                case 1: eco = !eco; break;
                case 2: frontOnly = !frontOnly; break;
                case 3: Settings.AutoStart = !Settings.AutoStart; break;
                case 4: world.ClearAll(); break;
                case 5: paused = !paused; break;
                case 6: quit = true; break;
                case 7: OpenSettings(); return;
            }
            scanDirty = true;
            if (id > 2) return;
            Settings c = Settings.Load() ?? cfg;
            c.eco = eco; c.frontOnly = frontOnly;
            c.Save();
        }

        static void Item(IntPtr m, int id, string text, bool on) { Native.AppendMenuW(m, on ? 8u : 0u, (UIntPtr)(uint)id, text); }

        static void ApplySettings()
        {
            Settings c = Settings.Load();
            if (c == null) return; // file is busy: try again on the next pass
            reload = false; cfg = c;
            eco = c.eco; frontOnly = c.frontOnly;
            L.Use(c.lang);
            if (tray.szTip != L.T(L.App)) { tray.szTip = L.T(L.App); Native.Shell_NotifyIconW(1, ref tray); }
            world.speed = c.speed / 100f; world.breakDrop = c.breakDrop; world.maxHeight = c.height;
            if (world.amount != c.amount) { world.amount = c.amount; foreach (Mon m in world.mons) world.InitFlakes(m); }
            foreach (Mon m in world.mons) m.ground.SetMax(c.height);
            foreach (Win w in world.wins)
            {
                bool ex = c.excluded.Contains(w.exe);
                if (ex && !w.excluded && !w.covering) world.Drop(w.bank);
                w.excluded = ex;
                w.bank.SetMax(ex ? 0 : c.height);
            }
            world.masksDirty = true; scanDirty = true;
        }

        /// The settings window is its own short-lived process: closing it frees everything it used
        /// and can never stop or stall the snow.
        static void OpenSettings()
        {
            try { using (Process.Start(Settings.ExePath, "--settings")) { } }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}