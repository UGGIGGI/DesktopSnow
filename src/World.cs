using System;
using System.Collections.Generic;

namespace DesktopSnow
{
    struct Flake
    {
        public float x, y, vy, size, aspect, rot, spin, phase, freq, amp, alpha;
        public bool front;   // front flakes land on windows, back flakes pass behind them
        public bool hidden;
    }

    struct Bit // powder and snowball fragments
    {
        public float x, y, vx, vy, size, area, life, rot;
    }

    sealed class Ball
    {
        public float x, y, vx, vy, area, r, rot, seed, squash;
        public Bank rest;
        public bool held;
        public void SetArea(float a) { area = a; r = (float)Math.Sqrt(a / Math.PI); }
    }

    sealed class Mon
    {
        public IntPtr handle, hwnd;
        public RECT bounds, work;
        public float scale;
        public bool visible;
        public Gpu.Target target;
        public Flake[] flakes;
        public int count;
        public Bank ground;
    }

    sealed class Win
    {
        public IntPtr hwnd;
        public RECT r, raw;                 // visible frame, raw GetWindowRect
        public int ol, ot, or, ob;          // frame - raw
        public bool seen, covering;         // covering: maximized / fullscreen
        public string exe = "";             // program name, lower case
        public bool excluded;               // the user does not want snow on this program
        public Mon mon;
        public Bank bank;
    }

    /// Height map of the snow lying on one edge (a window top or the taskbar / screen bottom).
    sealed class Bank
    {
        public const int Cell = 4;
        public int left, top, width, n;     // n = number of nodes
        public float[] h, cap, clip;        // height, height limit, room before something covers it (0 = covered)
        public float scale, seed, maxH;
        public int active;
        public bool ground;
        public Win win;

        public float NodeX(int i) { int x = i * Cell; return left + (x > width ? width : x); }

        public void Resize(int nl, int nt, int nw, float sc)
        {
            bool grow = nw != width || h == null || sc != scale;
            int shift = 0;
            if (h != null && nw != width && nl != left && Math.Abs((nl + nw) - (left + width)) < 2) shift = (nl - left) / Cell;
            left = nl; top = nt; width = nw; scale = sc;
            if (!grow) return;
            int nn = (nw + Cell - 1) / Cell + 1;
            float[] nh = new float[nn];
            if (h != null) for (int i = 0; i < nn; i++) { int j = i + shift; if (j >= 0 && j < n) nh[i] = h[j]; }
            h = nh; n = nn; cap = new float[nn]; clip = new float[nn];
            BuildCaps();
        }

        public void SetMax(float max)
        {
            if (max == maxH) return;
            maxH = max;
            if (h != null) BuildCaps();
        }

        void BuildCaps()
        {
            float sc = scale, round = Math.Max(16, maxH * 1.1f) * sc;
            for (int i = 0; i < n; i++)
            {
                float x = Math.Min(i * Cell, width);
                float lump = 0.76f + 0.13f * (float)Math.Sin(x * 0.0131f / sc + seed) + 0.08f * (float)Math.Sin(x * 0.031f / sc + seed * 2.3f)
                           + 0.03f * (float)Math.Sin(x * 0.083f / sc + seed * 4.1f);
                float edge = 1;
                if (!ground)
                {
                    float d = Math.Min(x, width - x) / round;
                    if (d < 1) edge = (float)Math.Sqrt(Math.Max(0, 1 - (1 - d) * (1 - d)));
                }
                cap[i] = maxH * sc * lump * edge;
                if (h[i] > cap[i]) h[i] = cap[i];
            }
            active = 60;
        }

        public int Index(float x) { int i = (int)((x - left) / Cell + 0.5f); return i < 0 ? 0 : i >= n ? n - 1 : i; }

        static readonly float[] Kernel = { 0.20f, 0.17f, 0.12f, 0.07f, 0.04f };

        public void Deposit(float x, float area)
        {
            int c = Index(x);
            float q = area / Cell;
            for (int k = -4; k <= 4; k++)
            {
                int i = c + k;
                if (i < 0 || i >= n || cap[i] <= 0) continue;
                float room = 1 - h[i] / cap[i];
                if (room > 0) h[i] = Math.Min(cap[i], h[i] + q * Kernel[k < 0 ? -k : k] * room);
            }
            active = 30;
        }

        /// Lets steep edges slump. Runs at ~20 Hz and only while the bank is changing.
        public void Relax()
        {
            if (active <= 0) return;
            active--;
            float prev = h[0];
            for (int i = 1; i + 1 < n; i++) // soften carved steps
            {
                float cur = h[i];
                h[i] = Math.Min(cap[i], cur + 0.06f * ((prev + h[i + 1]) * 0.5f - cur));
                prev = cur;
            }
            float lim = (1.5f + maxH * 0.05f) * scale;
            for (int i = 0; i + 1 < n; i++)
            {
                float d = h[i] - h[i + 1];
                float ex = d > lim ? d - lim : d < -lim ? d + lim : 0;
                if (ex == 0) continue;
                ex *= 0.12f;
                h[i] -= ex; h[i + 1] += ex;
                if (h[i] > cap[i]) h[i] = cap[i];
                if (h[i + 1] > cap[i + 1]) h[i + 1] = cap[i + 1];   // slides off the end
            }
        }
    }

    /// The whole simulation, in virtual-desktop pixels. Allocation-free while running.
    unsafe sealed class World
    {
        public const int MaxFlakes = 1600, MaxBits = 1200, MaxBalls = 14;
        const float Gravity = 2400, WallBreak = 200;

        public readonly List<Mon> mons = new List<Mon>();
        public readonly List<Win> wins = new List<Win>();   // z-order, top first
        public readonly List<Ball> balls = new List<Ball>();
        readonly Bit[] bits = new Bit[MaxBits];
        int bitCount;
        public Ball held;
        public float amount = 125, speed = 1, maxHeight = 18, breakDrop = 300;
        public bool masksDirty = true;
        public int broken; // statistics

        readonly Random rng = new Random();
        float time, relaxAcc, grabX, grabY;
        float curX, curY, prevX, prevY; bool haveCursor;
        readonly float[] histX = new float[6], histY = new float[6], histT = new float[6]; int hist;

        float Rnd() { return (float)rng.NextDouble(); }
        float Rnd(float a, float b) { return a + (b - a) * (float)rng.NextDouble(); }

        // ---------------------------------------------------------------- setup

        public Bank NewBank(bool ground, Win w)
        {
            Bank b = new Bank();
            b.ground = ground; b.win = w; b.seed = Rnd(0, 6.28f); b.maxH = maxHeight;
            return b;
        }

        public void InitFlakes(Mon m)
        {
            if (m.flakes == null)
            {
                m.flakes = new Flake[MaxFlakes];
                m.count = 0;
            }
            float area = (float)m.bounds.Width * m.bounds.Height / (1920f * 1080f) / (m.scale * m.scale);
            int want = Math.Max(1, Math.Min(MaxFlakes, (int)(amount * area)));
            for (int i = m.count; i < want; i++) Spawn(m, ref m.flakes[i], true); // new ones drift in from above
            m.count = want;
        }

        void Spawn(Mon m, ref Flake f, bool first)
        {
            float s = m.scale;
            f.front = Rnd() < 0.5f;
            float depth = f.front ? Rnd(0.75f, 1.15f) : Rnd(0.5f, 0.9f);
            f.x = m.bounds.left + Rnd() * m.bounds.Width;
            f.y = m.bounds.top - 6 - (first ? Rnd() * m.bounds.Height : Rnd() * 60);
            f.vy = Rnd(48, 82) * depth * s;
            f.size = Rnd(1.15f, 2.1f) * depth * s;
            f.aspect = Rnd(0.55f, 0.95f);
            f.rot = Rnd(0, 6.28f); f.spin = Rnd(-1.2f, 1.2f);
            f.phase = Rnd(0, 6.28f); f.freq = Rnd(0.5f, 1.5f); f.amp = Rnd(4, 20) * s;
            f.alpha = f.front ? Rnd(0.8f, 1f) : Rnd(0.5f, 0.8f);
        }

        // ---------------------------------------------------------------- queries

        public Mon MonAt(float x, float y)
        {
            for (int i = 0; i < mons.Count; i++) if (mons[i].bounds.Contains(x, y)) return mons[i];
            return null;
        }
        bool Open(float x, float y) { Mon m = MonAt(x, y); return m != null && m.visible; }

        /// Is (x,y) covered by a window that is above wins[z]?
        bool Covered(float x, float y, int z)
        {
            for (int i = 0; i < z; i++) if (!wins[i].covering && wins[i].r.Contains(x, y)) return true;
            return false;
        }

        public void UpdateMasks()
        {
            masksDirty = false;
            for (int z = 0; z < wins.Count; z++) if (!wins[z].covering) Mask(wins[z].bank, z);
            for (int i = 0; i < mons.Count; i++) if (mons[i].ground != null) Mask(mons[i].ground, wins.Count);
        }

        void Mask(Bank b, int z)
        {
            int y = b.top - 1;
            for (int i = 0; i < b.n; i++) b.clip[i] = 999;
            if (!b.ground)
                for (int m = 0; m < mons.Count; m++)
                {
                    RECT q = mons[m].bounds; Bank g = mons[m].ground;
                    if (g == null || y < q.top || y < g.top) continue;
                    ClipRange(b, q.left, q.right, 0); // behind the taskbar
                }
            for (int k = 0; k < z; k++)
            {
                Win w = wins[k];
                if (w.covering || w.r.top > y || w.r.bottom < y - maxHeight * b.scale - 10) continue;
                ClipRange(b, w.r.left, w.r.right, y < w.r.bottom ? 0 : y - w.r.bottom + 1);
            }
        }

        static void ClipRange(Bank b, int l, int r, float v)
        {
            int i0 = Math.Max(0, (l - b.left + Bank.Cell - 1) / Bank.Cell);
            for (int i = i0; i < b.n; i++)
            {
                if (b.NodeX(i) >= r && !(i == b.n - 1 && b.NodeX(i) == r)) break;
                if (b.clip[i] > v) b.clip[i] = v;
            }
        }

        // ---------------------------------------------------------------- window events

        public void WindowMoved(Win w, int dx, int dy)
        {
            for (int i = 0; i < balls.Count; i++)
                if (balls[i].rest == w.bank) { balls[i].x += dx; balls[i].y += dy; }
            float speed = Math.Abs(dx) + Math.Abs(dy);
            if (speed < 28 * w.bank.scale) return;
            // A hard jerk shakes some of the snow off.
            Bank b = w.bank;
            float part = Math.Min(0.5f, speed / 400f);
            for (int i = 0; i < b.n; i++)
            {
                if (b.h[i] < 1 || Rnd() > 0.35f) continue;
                float take = b.h[i] * part; b.h[i] -= take;
                if (b.clip[i] > 0) AddBit(b.NodeX(i) - dx, b.top - b.h[i], -dx * 6 + Rnd(-60, 60), Rnd(-160, 0), Rnd(1, 2.4f) * b.scale, take * Bank.Cell * 0.6f, 3);
            }
            b.active = 60;
        }

        public void WindowGone(Win w)
        {
            Bank b = w.bank;
            for (int i = 0; i < balls.Count; i++) if (balls[i].rest == b) balls[i].rest = null;
            if (!w.covering) Drop(b);
            b.h = null;
        }

        /// Everything lying on the bank falls down.
        public void Drop(Bank b)
        {
            if (b.h == null) return;
            float p = Math.Min(1f, 220f / b.n);
            for (int i = 0; i < b.n; i++)
            {
                if (b.h[i] < 0.6f || b.clip[i] <= 0 || Rnd() > p) continue;
                AddBit(b.NodeX(i), b.top - b.h[i] * Rnd(), Rnd(-30, 30), Rnd(-40, 60), Rnd(1.2f, 3f) * b.scale, b.h[i] * Bank.Cell / p * 0.7f, 4);
            }
            Array.Clear(b.h, 0, b.n);
        }

        public void ClearAll()
        {
            for (int i = 0; i < wins.Count; i++) if (wins[i].bank.h != null) Array.Clear(wins[i].bank.h, 0, wins[i].bank.n);
            for (int i = 0; i < mons.Count; i++) if (mons[i].ground != null) Array.Clear(mons[i].ground.h, 0, mons[i].ground.n);
            balls.Clear(); held = null; bitCount = 0;
        }

        // ---------------------------------------------------------------- mouse

        public Ball BallAt(float x, float y)
        {
            for (int i = balls.Count - 1; i >= 0; i--)
            {
                Ball b = balls[i];
                float dx = x - b.x, dy = y - b.y, rr = b.r + 5;
                if (dx * dx + dy * dy < rr * rr) return b;
            }
            return null;
        }

        /// Finds a bank whose snow is under (or right next to) the cursor.
        public Bank SnowAt(float x, float y, out float depth)
        {
            depth = 0;
            Mon m = MonAt(x, y);
            if (m == null || !m.visible) return null;
            for (int i = 0; i <= wins.Count; i++)
            {
                if (i < wins.Count && wins[i].covering) continue;
                Bank b = i < wins.Count ? wins[i].bank : m.ground;
                if (b.h == null || x < b.left || x >= b.left + b.width || y > b.top || y < b.top - maxHeight * b.scale - 8) continue;
                int c = b.Index(x); if (b.clip[c] <= 0) continue;
                float best = 0;
                for (int k = Math.Max(0, c - 6); k <= Math.Min(b.n - 1, c + 6); k++) if (b.clip[k] > 0 && b.h[k] > best) best = b.h[k];
                if (best > 1.5f && y > b.top - best - 7) { depth = best; return b; }
            }
            return null;
        }

        public bool MouseDown(float x, float y)
        {
            Ball b = BallAt(x, y);
            if (b == null)
            {
                float depth; Bank s = SnowAt(x, y, out depth);
                if (s == null) return false;
                b = new Ball(); b.seed = Rnd(0, 6.28f); b.x = x; b.SetArea(70 * s.scale * s.scale); b.y = Math.Min(y, s.top - b.r);
                Gather(b, s, x - 18, x + 18);
                b.y = Math.Min(y, s.top - b.r);
                while (balls.Count >= MaxBalls) Break(balls[0], 0, 0);
            }
            else balls.Remove(b);
            balls.Add(b); // newest = drawn on top
            held = b; b.held = true; b.rest = null; b.vx = b.vy = 0;
            grabX = b.x - x; grabY = b.y - y;
            hist = 0;
            return true;
        }

        public void MouseUp()
        {
            if (held == null) return;
            Ball b = held; held = null; b.held = false;
            // Throw velocity = average over the last few frames.
            int n = Math.Min(hist, histX.Length);
            if (n >= 2)
            {
                int a = (hist - n) % histX.Length, z = (hist - 1) % histX.Length;
                float dt = Math.Max(0.004f, histT[z] - histT[a]);
                b.vx = (histX[z] - histX[a]) / dt; b.vy = (histY[z] - histY[a]) / dt;
                float v = (float)Math.Sqrt(b.vx * b.vx + b.vy * b.vy);
                if (v > 5200) { b.vx *= 5200 / v; b.vy *= 5200 / v; }
            }
        }

        // ---------------------------------------------------------------- step

        public void Step(float dt, float cx, float cy, bool anyButton)
        {
            time += dt;
            if (!haveCursor) { prevX = curX = cx; prevY = curY = cy; haveCursor = true; }
            else { prevX = curX; prevY = curY; curX = cx; curY = cy; }
            if (masksDirty) UpdateMasks();

            if (held != null) MoveHeld(dt);
            else if (!anyButton && (curX != prevX || curY != prevY)) Brush(dt);

            for (int i = 0; i < mons.Count; i++) if (mons[i].visible) StepFlakes(mons[i], dt);
            StepBalls(dt);
            StepBits(dt);

            relaxAcc += dt;
            if (relaxAcc > 0.05f)
            {
                relaxAcc = 0;
                for (int i = 0; i < wins.Count; i++) if (wins[i].bank.h != null) wins[i].bank.Relax();
                for (int i = 0; i < mons.Count; i++) mons[i].ground.Relax();
            }
        }

        public void CursorLost() { haveCursor = false; }

        void StepFlakes(Mon m, float dt)
        {
            float wind = ((float)Math.Sin(time * 0.11f) * 14 + (float)Math.Sin(time * 0.037f + 1) * 10) * m.scale;
            float l = m.bounds.left, w = m.bounds.Width;
            Bank g = m.ground;
            for (int i = 0; i < m.count; i++)
            {
                fixed (Flake* f = &m.flakes[i])
                {
                    float py = f->y;
                    f->phase += f->freq * dt; f->rot += f->spin * dt;
                    f->x += (wind + (float)Math.Sin(f->phase) * f->amp) * dt;
                    f->y += f->vy * speed * dt;
                    if (f->x < l) f->x += w; else if (f->x >= l + w) f->x -= w;

                    bool hidden = false, landed = false;
                    for (int k = 0; k < wins.Count; k++)
                    {
                        Win q = wins[k];
                        if (q.covering || f->x < q.r.left || f->x >= q.r.right) continue;
                        if (f->y >= q.r.top && f->y < q.r.bottom) { hidden = true; }
                        if (f->front && !landed && !q.excluded && f->y >= q.r.top - maxHeight * m.scale - 1 && py < q.r.top + 2)
                        {
                            int c = q.bank.Index(f->x);
                            if (q.bank.clip[c] > 0 && f->y >= q.r.top - q.bank.h[c]) { q.bank.Deposit(f->x, 30 * m.scale * m.scale); landed = true; }
                        }
                    }
                    if (!landed && f->y >= g.top - maxHeight * m.scale - 1)
                    {
                        int c = g.Index(f->x);
                        if (f->y >= g.top - g.h[c])
                        {
                            if (g.clip[c] > 0) g.Deposit(f->x, 30 * m.scale * m.scale);
                            landed = true;
                        }
                    }
                    f->hidden = hidden;
                    if (landed) Spawn(m, ref *f, false);
                }
            }
        }

        // ---------------------------------------------------------------- brushing with the bare cursor

        void Brush(float dt)
        {
            for (int i = 0; i < wins.Count; i++) if (!wins[i].covering && wins[i].bank.h != null) BrushBank(wins[i].bank, dt);
            for (int i = 0; i < mons.Count; i++) if (mons[i].visible) BrushBank(mons[i].ground, dt);
        }

        void BrushBank(Bank b, float dt)
        {
            float s = b.scale, rad = 9 * s;
            float loY = Math.Min(prevY, curY), hiY = Math.Max(prevY, curY);
            if (hiY < b.top - maxHeight * s - 10 || loY > b.top + 4) return;
            float x0 = Math.Min(prevX, curX) - rad, x1 = Math.Max(prevX, curX) + rad;
            if (x1 < b.left || x0 > b.left + b.width) return;
            float dx = curX - prevX, vx = dx / dt, vy = (curY - prevY) / dt;
            int i0 = b.Index(x0), i1 = b.Index(x1);
            for (int i = i0; i <= i1; i++)
            {
                float h = b.h[i];
                if (h <= 0.05f || b.clip[i] <= 0) continue;
                float x = b.NodeX(i);
                float t = Math.Abs(dx) < 1 ? 1 : (x - prevX) / dx; t = t < 0 ? 0 : t > 1 ? 1 : t;
                float y = prevY + (curY - prevY) * t;
                // near-vertical strokes: accept if the path crosses the snow anywhere
                bool hit = Math.Abs(dx) < rad ? hiY > b.top - h - 5 * s && loY < b.top + 4 : y > b.top - h - 5 * s && y < b.top + 4;
                if (!hit) continue;
                float px = prevX + dx * t, fall = 1 - Math.Abs(x - px) / (rad + 1);
                if (fall <= 0) continue;
                float take = h < 0.8f ? h : h * Math.Min(1, 0.35f + fall);
                // deep snow is only cut down to the height of the cursor
                float floor = b.top - (Math.Abs(dx) < rad ? hiY : y) - rad;
                if (h - take < floor) take = h - floor;
                if (take <= 0) continue;
                b.h[i] = h - take;
                b.active = 40;
                if (Rnd() < take * 0.16f)
                    AddBit(x, b.top - h * Rnd(), Clamp(vx * 0.22f, 420) + Rnd(-70, 70), Clamp(vy * 0.1f, 120) - Rnd(40, 200), Rnd(0.8f, 2.2f) * s, take * 1.5f, 1.3f);
            }
        }

        static float Clamp(float v, float m) { return v < -m ? -m : v > m ? m : v; }

        // ---------------------------------------------------------------- snowballs

        /// Rolls the ball over [x0,x1]: snow below sticks to it.
        void Gather(Ball b, Bank s, float x0, float x1)
        {
            float max = 58 * s.scale;
            if (b.r >= max || s.h == null) return;
            float w = b.r * 0.45f + 4, floor = Math.Max(0, s.top - b.y - b.r); // digs only as deep as the ball reaches
            int i0 = s.Index(Math.Min(x0, x1) - w), i1 = s.Index(Math.Max(x0, x1) + w);
            float got = 0;
            for (int i = i0; i <= i1; i++)
            {
                float h = s.h[i] - floor;
                if (h < 0.05f || s.clip[i] <= 0) continue;
                float take = h < 0.6f ? h : h * 0.92f;
                s.h[i] -= take; got += take * Bank.Cell;
            }
            if (got <= 0) return;
            s.active = 40;
            b.SetArea(Math.Min(b.area + got * 0.85f, max * max * 3.1416f));
            if (Rnd() < 0.3f) AddBit(b.x, s.top - 3, Rnd(-90, 90), Rnd(-150, -30), Rnd(0.8f, 1.8f) * s.scale, 3, 1);
        }

        void MoveHeld(float dt)
        {
            Ball b = held;
            float k = (float)Math.Exp(-9 * dt); grabX *= k; grabY *= k;
            float ox = b.x, oy = b.y, tx = curX + grabX, ty = curY + grabY;
            Bank touch = null;
            for (int z = 0; z < wins.Count && touch == null; z++)
            {
                Win w = wins[z];
                if (w.covering || w.bank.h == null || tx < w.r.left || tx > w.r.right) continue;
                if (oy + b.r > w.r.top + 4 || ty + b.r <= w.r.top - w.bank.h[w.bank.Index(tx)] || curY > w.r.top + 45) continue; // pull firmly to drag it past an edge
                if (w.bank.clip[w.bank.Index(tx)] <= 0) continue;
                touch = w.bank;
            }
            Mon m = MonAt(tx, curY);
            if (m != null && ty + b.r > m.ground.top - m.ground.h[m.ground.Index(tx)] && (touch == null || touch.top > m.ground.top)) touch = m.ground;
            if (touch != null)
            {
                ty = Math.Min(ty, touch.top - b.r);
                float d = tx - ox;
                if (Math.Abs(d) > 0.01f)
                {
                    bool was = oy + b.r > touch.top - touch.h[touch.Index(tx)] - 6;
                    b.y = ty;
                    Gather(b, touch, was ? ox : tx, tx);
                    b.rot += d / b.r;
                    ty = Math.Min(ty, touch.top - b.r);
                }
            }
            b.x = tx; b.y = ty;
            int i = hist % histX.Length; histX[i] = tx; histY[i] = ty; histT[i] = time; hist++;
            if (hist > 1 << 20) hist -= histX.Length * 1000;
        }

        /// Height at which a ball rests: it sinks into the snow by about a third of its radius.
        static float RestY(Ball b, Bank s, float x) { return s.top - b.r - Math.Max(0, s.h[s.Index(x)] - 0.35f * b.r); }

        void StepBalls(float dt)
        {
            for (int i = balls.Count - 1; i >= 0; i--)
            {
                if (i >= balls.Count) continue;
                Ball b = balls[i];
                b.squash *= (float)Math.Exp(-9 * dt);
                if (b.held) continue;
                Mon m = MonAt(b.x, b.y);
                if (m != null && !m.visible) continue; // frozen while its monitor is hidden
                if (m == null && b.rest == null && !Reachable(b)) { balls.RemoveAt(i); continue; }

                if (b.rest != null)
                {
                    Bank s = b.rest;
                    b.y += (RestY(b, s, b.x) - b.y) * Math.Min(1, dt * 18); b.vy = 0;
                    if (!s.ground && (b.x < s.left || b.x > s.left + s.width)) { b.rest = null; }
                    else if (Math.Abs(b.vx) < 5) { b.vx = 0; continue; }
                    else b.vx *= (float)Math.Exp(-1.9f * dt);
                }
                else { b.vy += Gravity * m_scale(m) * dt; b.vx *= (float)Math.Exp(-0.25f * dt); }

                float dist = (Math.Abs(b.vx) + Math.Abs(b.vy)) * dt;
                int steps = Math.Min(24, 1 + (int)(dist / Math.Max(4, b.r * 0.6f)));
                float h = dt / steps;
                for (int s = 0; s < steps; s++) if (!SubStep(b, h)) break;
            }
            Pairs();
        }

        static float m_scale(Mon m) { return m == null ? 1 : m.scale; }

        bool Reachable(Ball b)
        {
            for (int i = 0; i < mons.Count; i++)
            {
                RECT q = mons[i].bounds;
                if (b.x > q.left - 200 && b.x < q.right + 200 && b.y > q.top - 400 && b.y < q.bottom + 100) return true;
            }
            return false;
        }

        /// Returns false when the ball stopped moving (broke or came to rest).
        bool SubStep(Ball b, float dt)
        {
            float px = b.x, py = b.y, r = b.r;
            float nx = px + b.vx * dt, ny = b.rest != null ? py : py + b.vy * dt;

            // outer edge of the desktop, or a monitor currently taken by a maximized window
            if (b.vx != 0)
            {
                float e = b.vx > 0 ? r : -r;
                if (Open(px, py) && !Open(nx + e, py) && Open(px + e, py) | Math.Abs(b.vx) > 1)
                {
                    if (Math.Abs(b.vx) > WallBreak) { b.x = nx; Break(b, -b.vx * 0.25f, b.vy * 0.4f); return false; }
                    b.vx *= -0.3f; nx = px;
                }
            }
            if (b.rest == null && b.vy < 0 && Open(px, py) && !Open(px, ny - r)) { Break(b, b.vx * 0.4f, -b.vy * 0.15f); return false; }

            // windows: a hit is a crossing from outside to inside, so a ball dropped in front of a window just falls past it
            for (int z = 0; z < wins.Count; z++)
            {
                Win w = wins[z]; RECT q = w.r;
                if (w.covering || w.bank.h == null) continue;
                if (w.bank != b.rest && b.vy >= 0 && nx >= q.left && nx <= q.right && py + r <= q.top + 0.5f)
                {
                    float y = RestY(b, w.bank, nx); // lands on the snow surface
                    if (ny < y) continue;
                    if (w.bank.clip[w.bank.Index(nx)] <= 0) continue;
                    b.x = nx; b.y = y;
                    return Land(b, w.bank);
                }
                if (nx + r <= q.left || nx - r >= q.right || ny + r <= q.top || ny - r >= q.bottom) continue;
                if (py + r <= q.top + 0.5f) continue; // brushing past the corner
                if (py - r >= q.bottom - 0.5f) // from below
                {
                    if (b.vy >= 0 || Covered(nx, q.bottom - 1, z)) continue;
                    if (-b.vy > WallBreak) { Break(b, b.vx * 0.4f, 60); return false; }
                    b.vy *= -0.3f; ny = py; continue;
                }
                bool fromL = px + r <= q.left + 0.5f, fromR = px - r >= q.right - 0.5f;
                if (!fromL && !fromR) continue; // already in front of it
                if (Covered(fromL ? q.left : q.right - 1, ny, z)) continue;
                if (Math.Abs(b.vx) > WallBreak) { b.x = nx; Break(b, -b.vx * 0.22f, b.vy * 0.4f); return false; }
                b.vx *= -0.3f; nx = px;
            }

            if (b.rest != null)
            {
                b.rot += (nx - px) / r;
                Gather(b, b.rest, px, nx);
                b.x = nx; b.y = Math.Min(b.y, b.rest.top - b.r);
                return true;
            }
            b.rot += b.vx * dt / r * 0.5f;
            b.x = nx; b.y = ny;
            Mon m = MonAt(nx, Math.Min(ny, py)); if (m == null) m = MonAt(nx, py);
            if (m != null && b.vy >= 0)
            {
                float y = RestY(b, m.ground, nx);
                if (ny >= y) { b.y = y; return Land(b, m.ground); }
            }
            return true;
        }

        bool Land(Ball b, Bank s)
        {
            float limit = (float)Math.Sqrt(2 * Gravity * breakDrop) * s.scale;
            if (b.vy > limit) { Break(b, b.vx * 0.5f, -b.vy * 0.12f); return false; }
            b.squash = Math.Min(0.22f, b.vy / limit * 0.22f);
            b.rest = s; b.vy = 0; b.vx *= 0.8f;
            if (b.squash > 0.05f)
                for (int i = 0; i < 6; i++) AddBit(b.x + Rnd(-b.r, b.r) * 0.6f, s.top - 2, Rnd(-130, 130), Rnd(-170, -40), Rnd(0.8f, 1.8f) * s.scale, 4, 1);
            Gather(b, s, b.x, b.x);
            b.y = Math.Min(b.y, s.top - b.r);
            return Math.Abs(b.vx) > 5;
        }

        void Pairs()
        {
            for (int i = 0; i < balls.Count; i++)
                for (int j = i + 1; j < balls.Count; j++)
                {
                    Ball a = balls[i], b = balls[j];
                    float dx = b.x - a.x, dy = b.y - a.y, rr = a.r + b.r, d2 = dx * dx + dy * dy;
                    if (d2 >= rr * rr || d2 < 0.01f) continue;
                    float d = (float)Math.Sqrt(d2), rx = b.vx - a.vx, ry = b.vy - a.vy;
                    if (!a.held && !b.held && rx * rx + ry * ry > 650 * 650) { Break(b, b.vx * 0.3f, b.vy * 0.3f); Break(a, a.vx * 0.3f, a.vy * 0.3f); return; }
                    // resting / rolling balls shove each other along the surface
                    float push = (rr - d) * 0.5f, sx = dx >= 0 ? 1 : -1;
                    if (!a.held) { a.vx -= sx * push * 12; a.x -= sx * push * 0.3f; }
                    if (!b.held) { b.vx += sx * push * 12; b.x += sx * push * 0.3f; }
                }
        }

        public void Break(Ball b, float vx, float vy)
        {
            broken++;
            balls.Remove(b);
            if (held == b) held = null;
            int n = (int)Math.Max(14, Math.Min(110, b.r * 2.4f));
            float each = b.area * 0.7f / n;
            for (int i = 0; i < n; i++)
            {
                float a = Rnd(0, 6.28f), q = (float)Math.Sqrt(Rnd()) * b.r, sp = Rnd(30, 300);
                float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), big = Rnd();
                AddBit(b.x + ca * q, b.y + sa * q - 1, vx * Rnd(0.4f, 1.3f) + ca * sp, vy * Rnd(0.4f, 1.3f) + sa * sp - 70,
                    1.2f + big * big * Math.Min(7, b.r * 0.22f), each, Rnd(2.5f, 4));
            }
        }

        // ---------------------------------------------------------------- powder

        void AddBit(float x, float y, float vx, float vy, float size, float area, float life)
        {
            if (bitCount >= MaxBits) return;
            Bit p; p.x = x; p.y = y; p.vx = vx; p.vy = vy; p.size = size; p.area = area; p.life = life; p.rot = Rnd(0, 6.28f);
            bits[bitCount++] = p;
        }

        void StepBits(float dt)
        {
            float drag = (float)Math.Exp(-1.3f * dt);
            for (int i = bitCount - 1; i >= 0; i--)
            {
                bool dead = false;
                fixed (Bit* p = &bits[i])
                {
                    float py = p->y;
                    p->vy += 1100 * dt; p->vx *= drag; p->vy *= drag;
                    p->x += p->vx * dt; p->y += p->vy * dt; p->life -= dt;
                    if (p->life <= 0) dead = true;
                    else if (p->vy > 0)
                    {
                        for (int k = 0; k < wins.Count && !dead; k++)
                        {
                            Win q = wins[k];
                            if (q.covering || q.excluded || q.bank.h == null || p->x < q.r.left || p->x >= q.r.right || p->y < q.r.top || py >= q.r.top) continue;
                            if (q.bank.clip[q.bank.Index(p->x)] <= 0) continue;
                            q.bank.Deposit(p->x, p->area); dead = true;
                        }
                        if (!dead)
                        {
                            Mon m = MonAt(p->x, py);
                            if (m != null && p->y >= m.ground.top) { m.ground.Deposit(p->x, p->area); dead = true; }
                            else if (m == null && p->y > 0 && MonAt(p->x, p->y) == null && p->vy > 900) dead = true;
                        }
                    }
                }
                if (dead) bits[i] = bits[--bitCount];
            }
        }

        // ---------------------------------------------------------------- drawing

        DirtyList dirty; // rectangles touched by the monitor being drawn

        public int Draw(Mon m, Inst* o, DirtyList d)
        {
            Inst* p = o, end = o + Gpu.MaxInst - DirtyList.Max - 1;
            dirty = d;
            RECT q = m.bounds;
            for (int i = 0; i < m.count; i++)
            {
                fixed (Flake* f = &m.flakes[i])
                {
                    if (f->hidden || f->y < q.top - 4) continue;
                    Sprite(p++, f->x, f->y, f->size, f->size * f->aspect, f->rot, 0, 0, f->alpha, 0.16f);
                }
            }
            for (int i = 0; i < balls.Count; i++)
            {
                Ball b = balls[i];
                if (b == held || !Near(ref q, b.x, b.y, b.r)) continue;
                Sprite(p++, b.x, b.y, b.r, b.r, b.rot, b.squash, 1, 1, b.seed);
            }
            for (int z = wins.Count - 1; z >= 0; z--)
            {
                Win w = wins[z];
                if (!w.covering && w.bank.h != null && w.r.left < q.right && w.r.right > q.left && w.r.top >= q.top - 1 && w.r.top < q.bottom + 1) p = DrawBank(w.bank, ref q, p, end);
            }
            p = DrawBank(m.ground, ref q, p, end);
            for (int i = 0; i < bitCount && p < end; i++)
            {
                fixed (Bit* b = &bits[i])
                    if (Near(ref q, b->x, b->y, b->size)) Sprite(p++, b->x, b->y, b->size, b->size * 0.8f, b->rot, 0, 0, Math.Min(1, b->life * 2.5f), 0);
            }
            if (held != null && p < end && Near(ref q, held.x, held.y, held.r)) Sprite(p++, held.x, held.y, held.r, held.r, held.rot, held.squash, 1, 1, held.seed);
            return (int)(p - o);
        }

        static bool Near(ref RECT q, float x, float y, float r)
        {
            r = r * 1.2f + 4;
            return x + r > q.left && x - r < q.right && y + r > q.top && y - r < q.bottom;
        }

        void Sprite(Inst* p, float x, float y, float rx, float ry, float rot, float squash, float kind, float alpha, float seed)
        {
            p->ax = x; p->ay = y; p->az = rx; p->aw = ry;
            p->bx = (float)Math.Cos(rot); p->by = (float)Math.Sin(rot); p->bz = squash; p->bw = 0;
            p->cx = kind; p->cy = alpha; p->cz = seed; p->cw = 0;
            float e = rx * 1.1f + 4;
            dirty.Add(x - e, y - e, x + e, y + e);
        }

        Inst* DrawBank(Bank b, ref RECT q, Inst* p, Inst* end)
        {
            int i0 = Math.Max(0, (q.left - b.left) / Bank.Cell), i1 = Math.Min(b.n - 1, (q.right - b.left) / Bank.Cell + 1);
            bool have = false; float x0 = 0, t0 = 0, b0 = 0, h0 = 0, dl = 0, dr = 0, dt = 1e9f, db = -1e9f;
            for (int i = i0; i <= i1 && p < end; i++)
            {
                if (b.clip[i] <= 0) { have = false; continue; }
                float x = b.NodeX(i), h = Math.Min(b.h[i], b.clip[i]), drop = 0, over = 0;
                if (!b.ground)
                {
                    // hug the rounded corners of the window and hang slightly over its edge
                    float d = x - b.left, d2 = b.left + b.width - x; if (d2 < d) d = d2;
                    float c = 8 * b.scale;
                    if (d < c) drop = c - (float)Math.Sqrt(Math.Max(0, c * c - (c - d) * (c - d)));
                    over = Math.Min(b.h[i] * 0.4f, 3.6f * b.scale) * (0.7f + 0.3f * (float)Math.Sin(x * 0.045f + b.seed));
                }
                float t = b.top + drop - h, bt = b.top + drop + over;
                if (have && (h > 0.2f || h0 > 0.2f))
                {
                    p->ax = x0; p->ay = x; p->az = t0; p->aw = t; p->bx = b0; p->by = bt; p->bz = 0; p->bw = 0;
                    p->cx = 2; p->cy = 1; p->cz = 0; p->cw = 0;
                    p++;
                    if (dt > 1e8f) dl = x0;
                    dr = x; dt = Math.Min(dt, Math.Min(t0, t)); db = Math.Max(db, Math.Max(b0, bt));
                }
                x0 = x; t0 = t; b0 = bt; h0 = h; have = true;
            }
            if (db > dt) dirty.Add(dl, dt - 4, dr, db + 2);
            return p;
        }
    }
}
