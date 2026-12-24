using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DesktopSnow
{
    static class Theme
    {
        public static readonly Color Sky = Color.FromArgb(20, 31, 62), Body = Color.FromArgb(27, 40, 70), Well = Color.FromArgb(19, 29, 53),
            Line = Color.FromArgb(58, 77, 120), Text = Color.FromArgb(238, 242, 248), Muted = Color.FromArgb(166, 182, 211),
            Snow = Color.FromArgb(241, 239, 234), Shade = Color.FromArgb(178, 190, 212), Focus = Color.FromArgb(150, 194, 255), Lamp = Color.FromArgb(255, 200, 118);

        public static Font Font(float px, bool bold) { return new Font(L.Font, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
        public static void Smooth(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; }

        public static void Snowball(Graphics g, float cx, float cy, float r, float rot)
        {
            PointF[] p = new PointF[28];
            for (int i = 0; i < p.Length; i++)
            {
                double a = i * Math.PI * 2 / p.Length;
                float q = r * (float)(1 + 0.035 * Math.Sin(3 * a + 1) + 0.025 * Math.Sin(5 * a + 2));
                p[i] = new PointF(cx + q * (float)Math.Cos(a + rot), cy + q * (float)Math.Sin(a + rot));
            }
            using (LinearGradientBrush b = new LinearGradientBrush(new PointF(cx - r, cy - r * 1.2f), new PointF(cx + r, cy + r * 1.3f), Snow, Shade))
            {
                b.Blend = new Blend { Positions = new float[] { 0, 0.55f, 1 }, Factors = new float[] { 0, 0.05f, 1 } };
                g.FillClosedCurve(b, p);
            }
        }

        public static GraphicsPath Round(RectangleF r, float d)
        {
            GraphicsPath p = new GraphicsPath(); d *= 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
    }

    /// The winter landscape at the top. It doubles as a live preview of amount and speed.
    sealed class Scene : Control
    {
        struct F { public float x, y, v, r, ph; }
        readonly F[] f = new F[170];
        readonly Random rnd = new Random(7);
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        double last; float s = 1;
        Bitmap back, front;
        public int Amount = 125, Speed = 100;
        string title = "", note = "";

        public Scene()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            for (int i = 0; i < f.Length; i++) { New(ref f[i]); f[i].y = (float)rnd.NextDouble() * 170; }
        }

        public void SetText(string t, string n) { if (t == title && n == note) return; title = t; note = n; AccessibleName = t + ". " + n; Invalidate(); }
        public void SetScale(float k) { s = k; if (back != null) { back.Dispose(); front.Dispose(); back = null; } Invalidate(); }

        /// Lets a control lying on the sky show the landscape around its rounded shape.
        public void PaintSky(Graphics g, Point at) { if (back == null) Build(); g.DrawImageUnscaled(back, -at.X, -at.Y); }

        void New(ref F q)
        {
            q.x = (float)rnd.NextDouble() * 800; q.y = -4; q.v = 26 + 34 * (float)rnd.NextDouble();
            q.r = 0.8f + 1.2f * (float)rnd.NextDouble(); q.ph = 6.28f * (float)rnd.NextDouble();
        }

        static float BankY(float x) { return 150 + 4 * (float)Math.Sin(x * 0.012 + 0.6) + 2.4f * (float)Math.Sin(x * 0.031 + 2); }

        public void Tick()
        {
            double now = clock.Elapsed.TotalSeconds; float dt = (float)Math.Min(0.1, now - last); last = now;
            for (int i = 0; i < f.Length; i++)
            {
                f[i].ph += dt; f[i].y += f[i].v * Speed / 100f * dt; f[i].x += (float)Math.Sin(f[i].ph) * 9 * dt;
                if (f[i].y > BankY(f[i].x) + 2) New(ref f[i]);
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (back == null) Build();
            g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(back, 0, 0); g.CompositingMode = CompositingMode.SourceOver;
            Theme.Smooth(g);
            int n = Math.Min(f.Length, 4 + Amount * 160 / 600);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(225, Theme.Snow)))
                for (int i = 0; i < n; i++) g.FillEllipse(b, (f[i].x - f[i].r) * s, (f[i].y - f[i].r) * s, f[i].r * 2 * s, f[i].r * 1.7f * s);
            g.DrawImageUnscaled(front, 0, 0);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (Font a = Theme.Font(27 * s, true)) using (Font c = Theme.Font(13.5f * s, false))
            using (SolidBrush w = new SolidBrush(Theme.Text)) using (SolidBrush m = new SolidBrush(Color.FromArgb(222, 230, 245)))
            {
                g.DrawString(title, a, w, 28 * s, 26 * s);
                g.DrawString(note, c, m, 31 * s, 66 * s);
            }
        }

        // ------------------------------------------------------------ artwork (780 x 172 units)

        void Build()
        {
            back = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            front = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            Random r = new Random(21);
            using (Graphics g = Graphics.FromImage(back))
            {
                Theme.Smooth(g); g.ScaleTransform(s, s);
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, -1, 780, 160), Theme.Sky, Color.White, 90f))
                {
                    b.InterpolationColors = new ColorBlend
                    {
                        Positions = new float[] { 0, 0.45f, 0.78f, 1 },
                        Colors = new Color[] { Theme.Sky, Color.FromArgb(48, 70, 122), Color.FromArgb(124, 144, 190), Color.FromArgb(214, 196, 208) }
                    };
                    g.FillRectangle(b, 0, 0, 781, 173);
                }
                for (int i = 0; i < 46; i++)
                {
                    float q = 0.4f + 0.6f * (float)r.NextDouble(), y = (float)Math.Pow(r.NextDouble(), 1.6) * 80;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(170 * (1 - y / 100)), 235, 240, 255))) g.FillEllipse(b, (float)r.NextDouble() * 780, y, q * 2, q * 2);
                }
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(592 - 45, 46 - 45, 90, 90);
                    using (PathGradientBrush b = new PathGradientBrush(p)) { b.CenterColor = Color.FromArgb(105, 238, 236, 225); b.SurroundColors = new Color[] { Color.FromArgb(0, 238, 236, 225) }; g.FillPath(b, p); }
                }
                using (SolidBrush b = new SolidBrush(Color.FromArgb(246, 241, 226))) g.FillEllipse(b, 592 - 19, 46 - 19, 38, 38);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(232, 224, 206))) { g.FillEllipse(b, 582, 38, 9, 8); g.FillEllipse(b, 595, 50, 7, 6); g.FillEllipse(b, 598, 35, 5, 4); }

                Ridge(g, r, 120, 34, Color.FromArgb(104, 124, 172), Color.FromArgb(206, 214, 234));
                Ridge(g, r, 134, 22, Color.FromArgb(78, 98, 148), Color.FromArgb(188, 199, 224));
                for (float x = -6; x < 790; x += 7 + 7 * (float)r.NextDouble()) Pine(g, r, x, 158, 17 + 15 * (float)r.NextDouble(), Color.FromArgb(52, 72, 116), Color.FromArgb(150, 166, 200));
            }
            using (Graphics g = Graphics.FromImage(front))
            {
                Theme.Smooth(g); g.ScaleTransform(s, s);
                float[] xs = { 356, 384, 418, 446, 668, 700, 726, 757, 482, 640, 14 }, hs = { 40, 58, 74, 48, 60, 88, 66, 98, 34, 42, 44 };
                for (int i = 0; i < xs.Length; i++) Pine(g, r, xs[i], BankY(xs[i]) + 6, hs[i], Color.FromArgb(24, 42, 74), Color.FromArgb(226, 231, 241));
                Cabin(g, 560, BankY(560) + 5);

                // The snow bank lies on the top edge of the panel below, exactly like it does on real windows.
                using (SolidBrush b = new SolidBrush(Theme.Body)) g.FillRectangle(b, -1, 160, 783, 14);
                List<PointF> p = new List<PointF>();
                for (float x = -4; x <= 784; x += 4) p.Add(new PointF(x, BankY(x)));
                for (float x = 784; x >= -4; x -= 4) p.Add(new PointF(x, 163 + 1.8f * (float)Math.Sin(x * 0.045) + 1.1f * (float)Math.Sin(x * 0.021 + 1)));
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, 142, 10, 26), Theme.Snow, Theme.Shade, 90f))
                {
                    b.Blend = new Blend { Positions = new float[] { 0, 0.5f, 1 }, Factors = new float[] { 0, 0.1f, 0.85f } };
                    g.FillPolygon(b, p.ToArray());
                }
            }
        }

        static void Ridge(Graphics g, Random r, float y, float amp, Color rock, Color snow)
        {
            float x = -30; bool up = true; List<PointF> p = new List<PointF>();
            p.Add(new PointF(-30, 175));
            while (x < 810)
            {
                p.Add(new PointF(x, up ? y - amp * (0.55f + 0.45f * (float)r.NextDouble()) : y - amp * 0.18f * (float)r.NextDouble()));
                x += 34 + 38 * (float)r.NextDouble(); up = !up;
            }
            p.Add(new PointF(x, 175));
            using (SolidBrush b = new SolidBrush(rock)) g.FillPolygon(b, p.ToArray());
            using (SolidBrush b = new SolidBrush(snow))
                for (int i = 2; i < p.Count - 2; i++)
                {
                    PointF t = p[i], a = p[i - 1], c = p[i + 1];
                    if (t.Y >= a.Y || t.Y >= c.Y) continue;
                    PointF l = Mix(t, a, 0.42f), q = Mix(t, c, 0.34f);
                    g.FillPolygon(b, new PointF[] { t, l, new PointF(t.X - (t.X - l.X) * 0.45f, l.Y - 3), new PointF(t.X - 1, l.Y + 2), new PointF(t.X + (q.X - t.X) * 0.5f, q.Y - 3), q });
                }
        }

        static PointF Mix(PointF a, PointF b, float t) { return new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t); }

        static void Pine(Graphics g, Random r, float x, float y, float h, Color leaf, Color snow)
        {
            using (SolidBrush d = new SolidBrush(leaf)) using (SolidBrush w = new SolidBrush(snow))
            {
                g.FillRectangle(d, x - h * 0.025f, y - h * 0.12f, h * 0.05f, h * 0.14f);
                for (int i = 3; i >= 0; i--)
                {
                    float top = y - h + h * 0.19f * i, len = h * (0.27f + 0.045f * i), half = h * (0.11f + 0.062f * i), j = (float)(r.NextDouble() - 0.5) * h * 0.02f;
                    PointF a = new PointF(x, top), l = new PointF(x - half + j, top + len), q = new PointF(x + half + j, top + len);
                    g.FillPolygon(d, new PointF[] { a, new PointF(x - half * 0.42f, top + len * 0.58f), l, new PointF(x - half * 0.3f, top + len * 0.93f), new PointF(x + half * 0.3f, top + len * 0.93f), q, new PointF(x + half * 0.42f, top + len * 0.58f) });
                    g.FillPolygon(w, new PointF[] { a, new PointF(x - half * 0.42f, top + len * 0.58f), new PointF(x - half * 0.78f, top + len * 0.86f), new PointF(x - half * 0.3f, top + len * 0.66f), new PointF(x - half * 0.06f, top + len * 0.74f), new PointF(x + half * 0.2f, top + len * 0.5f) });
                }
            }
        }

        static void Cabin(Graphics g, float x, float y)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(x - 44, y - 52, 88, 74);
                using (PathGradientBrush b = new PathGradientBrush(p)) { b.CenterColor = Color.FromArgb(90, Theme.Lamp); b.SurroundColors = new Color[] { Color.FromArgb(0, Theme.Lamp) }; g.FillPath(b, p); }
            }
            using (SolidBrush wall = new SolidBrush(Color.FromArgb(74, 56, 58))) using (SolidBrush dark = new SolidBrush(Color.FromArgb(52, 40, 46)))
            using (SolidBrush lamp = new SolidBrush(Theme.Lamp)) using (SolidBrush snow = new SolidBrush(Theme.Snow)) using (Pen bar = new Pen(dark.Color, 1.4f)) using (Pen log = new Pen(Color.FromArgb(60, 45, 50), 1))
            {
                g.FillRectangle(dark, x + 14, y - 50, 8, 18); g.FillRectangle(snow, x + 12.5f, y - 52, 11, 4);
                g.FillPolygon(wall, new PointF[] { new PointF(x - 28, y), new PointF(x - 28, y - 21), new PointF(x, y - 43), new PointF(x + 28, y - 21), new PointF(x + 28, y) });
                for (int i = 1; i < 4; i++) g.DrawLine(log, x - 28, y - i * 5.4f, x + 28, y - i * 5.4f);
                g.FillRectangle(lamp, x - 19, y - 19, 13, 11); g.DrawLine(bar, x - 12.5f, y - 19, x - 12.5f, y - 8); g.DrawLine(bar, x - 19, y - 13.5f, x - 6, y - 13.5f);
                g.FillRectangle(dark, x + 5, y - 20, 11, 20); g.FillEllipse(lamp, x + 12.5f, y - 10, 1.8f, 1.8f);
                g.FillClosedCurve(snow, new PointF[] { new PointF(x - 36, y - 17), new PointF(x - 19, y - 34), new PointF(x, y - 51), new PointF(x + 19, y - 34), new PointF(x + 36, y - 17), new PointF(x + 30, y - 16), new PointF(x + 14, y - 30), new PointF(x, y - 41), new PointF(x - 14, y - 30), new PointF(x - 30, y - 16) }, FillMode.Winding, 0.25f);
            }
        }
    }

    /// A slider whose thumb is a snowball leaving a bank of snow behind it.
    sealed class SnowSlider : Control
    {
        readonly int min, max, step; string unit = "";
        int val; bool drag, hover; public float S = 1;
        public event EventHandler Changed;

        public SnowSlider(int[] range, int step)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            min = range[0]; max = range[1]; this.step = step; val = min;
            TabStop = true; BackColor = Theme.Body;
        }

        public void SetText(string label, string unit) { Text = AccessibleName = label; this.unit = unit; Invalidate(); }
        public int Value { get { return val; } set { Set(value, false); } }
        void Set(int v, bool user)
        {
            v = Math.Max(min, Math.Min(max, v)); if (v == val) return;
            val = v; Invalidate();
            if (!user) return;
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        float R { get { return 11 * S; } }
        float ThumbX { get { return R + (Width - 2 * R) * (val - min) / (max - min); } }
        void FromMouse(int x)
        {
            float t = (x - R) / (Width - 2 * R);
            Set((int)Math.Round((min + t * (max - min)) / step) * step, true);
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; Focus(); drag = true; if (Math.Abs(e.X - ThumbX) > R) FromMouse(e.X); Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (drag) FromMouse(e.X); bool h = e.Y > 22 * S; if (h != hover) { hover = h; Cursor = h ? Cursors.Hand : Cursors.Default; } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); drag = false; Invalidate(); }
        protected override bool IsInputKey(Keys k) { return (k >= Keys.PageUp && k <= Keys.Down) || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Down: Set(val - step, true); break;
                case Keys.Right: case Keys.Up: Set(val + step, true); break;
                case Keys.PageDown: Set(val - step * 10, true); break;
                case Keys.PageUp: Set(val + step * 10, true); break;
                case Keys.Home: Set(min, true); break;
                case Keys.End: Set(max, true); break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(BackColor);
            using (Font f = Theme.Font(14 * S, false)) using (Font b = Theme.Font(14 * S, true))
            {
                TextRenderer.DrawText(g, Text, f, new Point(0, 0), Theme.Text, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, val + unit, b, new Rectangle(0, 0, Width, (int)(24 * S)), Theme.Text, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            }
            Theme.Smooth(g);
            float y = 48 * S, tx = ThumbX, x0 = 2 * S;
            using (GraphicsPath p = Theme.Round(new RectangleF(x0, y, Width - 2 * x0, 4 * S), 2 * S)) using (SolidBrush l = new SolidBrush(Theme.Line)) g.FillPath(l, p);
            if (tx - x0 > 6 * S)
            {
                List<PointF> p = new List<PointF>();
                for (float x = x0; x <= tx; x += 3 * S)
                {
                    float d = Math.Min(1, (x - x0) / (9 * S)), u = x / S;
                    p.Add(new PointF(x, y + 2 * S - (float)Math.Sqrt(1 - (1 - d) * (1 - d)) * (7.5f + 1.2f * (float)Math.Sin(u * 0.05) + 0.7f * (float)Math.Sin(u * 0.13 + 1)) * S));
                }
                p.Add(new PointF(tx, y + 2 * S));
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, y - 8 * S, 10, 13 * S), Theme.Snow, Theme.Shade, 90f)) g.FillPolygon(b, p.ToArray());
            }
            float cy = y + 1.5f * S - R;
            Theme.Snowball(g, tx, cy, R, tx / R);
            if (Focused && ShowFocusCues) using (Pen q = new Pen(Theme.Focus, 2 * S)) g.DrawEllipse(q, tx - R - 3 * S, cy - R - 3 * S, 2 * R + 6 * S, 2 * R + 6 * S);
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Acc(this); }
        sealed class Acc : ControlAccessibleObject
        {
            readonly SnowSlider o; public Acc(SnowSlider s) : base(s) { o = s; }
            public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
            public override string Value { get { return o.val + o.unit; } set { int v; if (int.TryParse(value, out v)) o.Set(v, true); } }
        }
    }

    sealed class SnowToggle : CheckBox
    {
        public float S = 1;
        public SnowToggle() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); AutoSize = false; BackColor = Theme.Body; Cursor = Cursors.Hand; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(BackColor);
            Theme.Smooth(g);
            float h = 20 * S, w = 38 * S, y = (Height - h) / 2, x = 3 * S;
            using (GraphicsPath p = Theme.Round(new RectangleF(x, y, w, h), h / 2 - 0.1f))
            using (SolidBrush b = new SolidBrush(Checked ? Color.FromArgb(92, 140, 214) : Theme.Line)) g.FillPath(b, p);
            Theme.Snowball(g, Checked ? x + w - h / 2 : x + h / 2, y + h / 2, h / 2 - 2.5f * S, Checked ? 2 : 0);
            if (Focused && ShowFocusCues) using (GraphicsPath p = Theme.Round(new RectangleF(x - 2 * S, y - 2 * S, w + 4 * S, h + 4 * S), h / 2 + 1.9f * S)) using (Pen q = new Pen(Theme.Focus, 1.6f * S)) g.DrawPath(q, p);
            using (Font f = Theme.Font(13.5f * S, false))
                TextRenderer.DrawText(g, Text, f, new Rectangle((int)(x + w + 9 * S), 0, Width, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    sealed class SnowButton : Button
    {
        public float S = 1; public bool Primary; bool hot;
        public SnowButton() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); BackColor = Theme.Body; Cursor = Cursors.Hand; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(BackColor); Theme.Smooth(g);
            Color c = Primary ? (hot ? Color.White : Theme.Snow) : (hot ? Color.FromArgb(56, 75, 118) : Color.FromArgb(43, 60, 99));
            using (GraphicsPath p = Theme.Round(new RectangleF(2 * S, 2 * S, Width - 4 * S, Height - 4 * S), 8 * S))
            {
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                if (Focused && ShowFocusCues) using (Pen q = new Pen(Theme.Focus, 2 * S)) g.DrawPath(q, p);
            }
            using (Font f = Theme.Font(13.5f * S, Primary))
                TextRenderer.DrawText(g, Text, f, ClientRectangle, Primary ? Theme.Sky : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// The language picker in the sky: shows the current language, opens a menu with all of them.
    sealed class LangButton : Button
    {
        public float S = 1; bool hot; readonly Scene sky;
        public event Action<int> Picked;
        public LangButton(Scene behind) { sky = behind; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Opaque, true); Cursor = Cursors.Hand; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.F4) { PerformClick(); e.Handled = true; } base.OnKeyDown(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            ContextMenu m = new ContextMenu();
            for (int i = 0; i < L.Names.Length; i++)
            {
                int n = i;
                MenuItem q = new MenuItem(L.Names[i], delegate { if (Picked != null) Picked(n); });
                q.RadioCheck = true; q.Checked = i == L.Current; m.MenuItems.Add(q);
            }
            m.Show(this, new Point(Width, Height), LeftRightAlignment.Left);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; sky.PaintSky(g, Location); Theme.Smooth(g);
            float h = Height, r = 6.5f * S, cx = 17 * S, cy = h / 2;
            using (GraphicsPath p = Theme.Round(new RectangleF(2 * S, 2 * S, Width - 4 * S, h - 4 * S), (h - 4 * S) / 2 - 0.1f))
            {
                using (SolidBrush b = new SolidBrush(hot ? Color.FromArgb(230, 56, 75, 118) : Color.FromArgb(190, Theme.Sky))) g.FillPath(b, p);
                using (Pen q = new Pen(Focused && ShowFocusCues ? Theme.Focus : Color.FromArgb(120, 150, 172, 215), (Focused && ShowFocusCues ? 2 : 1) * S)) g.DrawPath(q, p);
            }
            using (Pen q = new Pen(Theme.Text, 1.2f * S))
            {
                g.DrawEllipse(q, cx - r, cy - r, 2 * r, 2 * r); g.DrawEllipse(q, cx - r * 0.45f, cy - r, r * 0.9f, 2 * r); g.DrawLine(q, cx - r, cy, cx + r, cy);
                float ax = Width - 17 * S; q.Width = 1.5f * S; q.StartCap = q.EndCap = LineCap.Round;
                g.DrawLines(q, new PointF[] { new PointF(ax - 3.5f * S, cy - 1.7f * S), new PointF(ax, cy + 1.8f * S), new PointF(ax + 3.5f * S, cy - 1.7f * S) });
            }
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; // the sky shows through: ClearType would fringe
            using (Font f = Theme.Font(12.5f * S, false)) using (SolidBrush b = new SolidBrush(Theme.Text)) using (StringFormat c = new StringFormat(StringFormatFlags.NoWrap))
            {
                c.Alignment = c.LineAlignment = StringAlignment.Center;
                g.DrawString(Text, f, b, new RectangleF(26 * S, 0, Width - 51 * S, h), c);
            }
        }
    }

    sealed class AppItem
    {
        public string exe, name, detail; public Image icon; public bool excluded;
        public override string ToString() { return name + ", " + L.T(excluded ? L.ItemClear : L.ItemSnowy); } // read by screen readers
    }

    /// Running programs with a check box each.
    sealed class AppList : ListBox
    {
        public float S = 1;
        public event Action<AppItem> Toggled;
        public AppList()
        {
            DrawMode = DrawMode.OwnerDrawFixed; BorderStyle = BorderStyle.None; BackColor = Theme.Well; ForeColor = Theme.Text; IntegralHeight = false;
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.SetWindowTheme(Handle, "DarkMode_Explorer", null); }

        void Flip(int i)
        {
            if (i < 0 || i >= Items.Count) return;
            AppItem a = (AppItem)Items[i]; a.excluded = !a.excluded;
            Invalidate(GetItemRectangle(i));
            if (Toggled != null) Toggled(a);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && i < Items.Count && GetItemRectangle(i).Contains(e.Location)) Flip(i);
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { Flip(SelectedIndex); e.Handled = e.SuppressKeyPress = true; } base.OnKeyDown(e); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0) return;
            AppItem a = (AppItem)Items[e.Index];
            using (Bitmap bmp = new Bitmap(e.Bounds.Width, e.Bounds.Height, PixelFormat.Format32bppPArgb)) // drawn off-screen: no flicker
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    bool sel = (e.State & DrawItemState.Selected) != 0 && Focused;
                    g.Clear(sel ? Color.FromArgb(33, 48, 84) : BackColor);
                    Theme.Smooth(g);
                    float h = e.Bounds.Height, bx = 12 * S, bs = 18 * S, by = (h - bs) / 2;
                    using (GraphicsPath p = Theme.Round(new RectangleF(bx, by, bs, bs), 5 * S))
                    {
                        if (a.excluded)
                        {
                            using (SolidBrush b = new SolidBrush(Theme.Snow)) g.FillPath(b, p);
                            using (Pen q = new Pen(Theme.Sky, 2.2f * S)) { q.StartCap = q.EndCap = LineCap.Round; q.LineJoin = LineJoin.Round; g.DrawLines(q, new PointF[] { new PointF(bx + 4.6f * S, by + 9.4f * S), new PointF(bx + 7.8f * S, by + 12.6f * S), new PointF(bx + 13.4f * S, by + 5.8f * S) }); }
                        }
                        else using (Pen q = new Pen(Color.FromArgb(112, 134, 180), 1.6f * S)) g.DrawPath(q, p);
                    }
                    Rectangle ic = new Rectangle((int)(41 * S), (int)((h - 22 * S) / 2), (int)(22 * S), (int)(22 * S));
                    if (a.icon != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(a.icon, ic); }
                    else Theme.Snowball(g, ic.X + ic.Width / 2f, ic.Y + ic.Height / 2f, ic.Width * 0.36f, 0);
                    int tx = (int)(73 * S), tw = e.Bounds.Width - tx - (int)(8 * S);
                    TextFormatFlags fl = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsTranslateTransform;
                    using (Font f1 = Theme.Font(13.5f * S, false)) using (Font f2 = Theme.Font(11.5f * S, false))
                    {
                        Color bg = sel ? Color.FromArgb(33, 48, 84) : BackColor;
                        TextRenderer.DrawText(g, a.name, f1, new Rectangle(tx, (int)(5 * S), tw, (int)(20 * S)), Theme.Text, bg, fl);
                        TextRenderer.DrawText(g, a.detail, f2, new Rectangle(tx, (int)(25 * S), tw, (int)(17 * S)), Theme.Muted, bg, fl);
                    }
                }
                e.Graphics.DrawImageUnscaled(bmp, e.Bounds.Location);
            }
        }
    }
}
