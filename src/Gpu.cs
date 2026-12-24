using System;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace DesktopSnow
{
    /// One GPU instance (48 bytes). c.x selects the shape:
    ///   0 flake/particle : a = cx,cy,rx,ry   b = cos,sin          c = kind,alpha,outline
    ///   1 snowball       : a = cx,cy,r,r     b = cos,sin,squash   c = kind,alpha,seed
    ///   2 snow bank slice: a = x0,x1,top0,top1  b = bottom0,bottom1
    ///   3 eraser         : a = x0,x1,y0,y1 (drawn with blending off)
    [StructLayout(LayoutKind.Sequential)]
    struct Inst
    {
        public float ax, ay, az, aw, bx, by, bz, bw, cx, cy, cz, cw;
    }

    /// Rectangles touched in one frame, in monitor-local pixels.
    sealed class DirtyList
    {
        public const int Max = 1200;
        public readonly RECT[] r = new RECT[Max];
        public int n, ox, oy, w, h;
        public bool full = true;
        public void Reset(int ox, int oy, int w, int h) { n = 0; full = false; this.ox = ox; this.oy = oy; this.w = w; this.h = h; }
        public void Add(float x0, float y0, float x1, float y1)
        {
            if (full) return;
            int a = Math.Max(0, (int)Math.Floor(x0) - ox), b = Math.Max(0, (int)Math.Floor(y0) - oy);
            int c = Math.Min(w, (int)Math.Ceiling(x1) - ox), d = Math.Min(h, (int)Math.Ceiling(y1) - oy);
            if (a >= c || b >= d) return;
            if (n == Max) { full = true; return; }
            r[n].left = a; r[n].top = b; r[n].right = c; r[n].bottom = d; n++;
        }
    }

    class GpuException : Exception { public GpuException(string m, int hr) : base(m + " 0x" + hr.ToString("X8")) { } }

    /// Minimal Direct3D 11 + DirectComposition renderer, called straight through COM vtables
    /// so that no external library is needed. Everything is drawn with a single instanced draw call per monitor.
    unsafe sealed class Gpu : IDisposable
    {
        public const int MaxInst = 8192 + DirtyList.Max;

        const CallingConvention S = CallingConvention.StdCall;
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FRelease(IntPtr t);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FQuery(IntPtr t, ref Guid g, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FOut(IntPtr t, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FPtr(IntPtr t, IntPtr p);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FCreateScComp(IntPtr t, IntPtr dev, void* desc, IntPtr output, out IntPtr sc);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] internal delegate int FPresent(IntPtr t, uint sync, uint flags);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FGetBuffer(IntPtr t, uint i, ref Guid g, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FTargetForHwnd(IntPtr t, IntPtr h, int top, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FCreateBuffer(IntPtr t, void* desc, void* init, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FCreateRtv(IntPtr t, IntPtr res, void* desc, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FCreateLayout(IntPtr t, void* el, uint n, IntPtr code, IntPtr len, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FCreateShader(IntPtr t, IntPtr code, IntPtr len, IntPtr link, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FCreateBlend(IntPtr t, void* desc, out IntPtr o);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FSetCb(IntPtr t, uint slot, uint n, IntPtr* b);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FSetShader(IntPtr t, IntPtr s, IntPtr inst, uint n);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FMap(IntPtr t, IntPtr res, uint sub, uint type, uint flags, Mapped* m);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FUnmap(IntPtr t, IntPtr res, uint sub);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FSetPtr(IntPtr t, IntPtr p);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FSetVb(IntPtr t, uint slot, uint n, IntPtr* b, uint* stride, uint* off);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FDrawInst(IntPtr t, uint vpi, uint inst, uint sv, uint si);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FTopology(IntPtr t, uint v);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FSetRt(IntPtr t, uint n, IntPtr* r, IntPtr dsv);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FSetBlend(IntPtr t, IntPtr b, float* f, uint mask);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FViewport(IntPtr t, uint n, float* v);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FUpdate(IntPtr t, IntPtr res, uint sub, void* box, void* data, uint rp, uint dp);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate void FClear(IntPtr t, IntPtr rtv, float* c);
        [UnmanagedFunctionPointer(S), SuppressUnmanagedCodeSecurity] delegate int FSetContent(IntPtr t, IntPtr c);

        [StructLayout(LayoutKind.Sequential)] struct Mapped { public Inst* data; public uint row, depth; }

        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint n, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
        [DllImport("dcomp.dll")] static extern int DCompositionCreateDevice(IntPtr dxgi, ref Guid g, out IntPtr o);
        [UnmanagedFunctionPointer(S)]
        delegate int FCompile([MarshalAs(UnmanagedType.LPStr)] string src, IntPtr len, IntPtr name, IntPtr defs, IntPtr inc,
            [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint f1, uint f2, out IntPtr code, out IntPtr err);
        [UnmanagedFunctionPointer(S)] delegate IntPtr FBlobPtr(IntPtr t);

        static T Fn<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr vtbl = *(IntPtr*)obj;
            return (T)(object)Marshal.GetDelegateForFunctionPointer(((IntPtr*)vtbl)[slot], typeof(T));
        }
        static void Check(int hr, string what) { if (hr < 0) throw new GpuException(what, hr); }
        static void Release(ref IntPtr p) { if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; } }

        /// Swap chain + composition target for one overlay window.
        public sealed class Target : IDisposable
        {
            public IntPtr swap, rtv, target, visual;
            public int w, h;
            internal FPresent present;
            // The swap chain has two buffers that keep their content: [0] = this frame, [1] = previous frame (other buffer), [2] = what this buffer still shows.
            public readonly DirtyList[] dirty = { new DirtyList(), new DirtyList(), new DirtyList() };
            public void Invalidate() { dirty[0].full = dirty[1].full = dirty[2].full = true; }
            public void Dispose() { Release(ref rtv); Release(ref target); Release(ref visual); Release(ref swap); }
        }

        IntPtr dev, ctx, dxgi, factory, dcomp, vs, ps, layout, vb, cb, blend, noBlend;
        FMap map; FUnmap unmap; FDrawInst draw; FSetRt setRt; FViewport setVp; FUpdate update; FClear clear; FSetBlend setBlend;

        public Gpu()
        {
            int lvl;
            const uint flags = 0x20 | 0x1 | 0x8; // BGRA, single threaded, no internal worker threads
            int hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, flags, IntPtr.Zero, 0, 7, out dev, out lvl, out ctx);
            if (hr < 0 || lvl < 0xa000)
            {
                Release(ref dev); Release(ref ctx);
                Check(D3D11CreateDevice(IntPtr.Zero, 5, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out dev, out lvl, out ctx), "D3D11CreateDevice");
            }
            Guid gDxgi = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Check(Marshal.QueryInterface(dev, ref gDxgi, out dxgi), "IDXGIDevice");
            IntPtr adapter;
            Check(Fn<FOut>(dxgi, 7)(dxgi, out adapter), "GetAdapter");
            Guid gFac = new Guid("50C83A1C-E072-4C48-87B0-3630FA36A6D0");
            hr = Fn<FQuery>(adapter, 6)(adapter, ref gFac, out factory);
            Release(ref adapter);
            Check(hr, "IDXGIFactory2");
            Guid gDc = new Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
            Check(DCompositionCreateDevice(dxgi, ref gDc, out dcomp), "DComposition");

            CreatePipeline();

            map = Fn<FMap>(ctx, 14); unmap = Fn<FUnmap>(ctx, 15); draw = Fn<FDrawInst>(ctx, 21);
            setRt = Fn<FSetRt>(ctx, 33); setVp = Fn<FViewport>(ctx, 44); update = Fn<FUpdate>(ctx, 48); clear = Fn<FClear>(ctx, 50); setBlend = Fn<FSetBlend>(ctx, 35);
        }

        IntPtr Compile(FCompile fn, string entry, string target)
        {
            IntPtr code, err;
            int hr = fn(Shader, (IntPtr)Shader.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, entry, target, 1 << 15, 0, out code, out err);
            if (hr < 0)
            {
                string m = err != IntPtr.Zero ? Marshal.PtrToStringAnsi(Fn<FBlobPtr>(err, 3)(err)) : "";
                throw new GpuException("shader " + m, hr);
            }
            Release(ref err);
            return code;
        }

        void CreatePipeline()
        {
            IntPtr lib = Native.LoadLibraryW("d3dcompiler_47.dll");
            FCompile fn = (FCompile)Marshal.GetDelegateForFunctionPointer(Native.GetProcAddress(lib, "D3DCompile"), typeof(FCompile));
            IntPtr v = Compile(fn, "vs", "vs_4_0"), p = Compile(fn, "ps", "ps_4_0");
            IntPtr vp = Fn<FBlobPtr>(v, 3)(v), vl = Fn<FBlobPtr>(v, 4)(v), pp = Fn<FBlobPtr>(p, 3)(p), pl = Fn<FBlobPtr>(p, 4)(p);
            Check(Fn<FCreateShader>(dev, 12)(dev, vp, vl, IntPtr.Zero, out vs), "CreateVertexShader");
            Check(Fn<FCreateShader>(dev, 15)(dev, pp, pl, IntPtr.Zero, out ps), "CreatePixelShader");

            // D3D11_INPUT_ELEMENT_DESC x3 : { char* name; uint idx, format, slot, offset, class, step; }
            byte* names = stackalloc byte[6]; names[0] = (byte)'A'; names[1] = 0; names[2] = (byte)'B'; names[3] = 0; names[4] = (byte)'C'; names[5] = 0;
            byte* el = stackalloc byte[32 * 3];
            for (int i = 0; i < 3; i++)
            {
                *(byte**)(el + 32 * i) = names + 2 * i;
                uint* u = (uint*)(el + 32 * i + 8);
                u[0] = 0; u[1] = 2 /*R32G32B32A32_FLOAT*/; u[2] = 0; u[3] = (uint)(16 * i); u[4] = 1; u[5] = 1;
            }
            Check(Fn<FCreateLayout>(dev, 11)(dev, el, 3, vp, vl, out layout), "CreateInputLayout");
            Release(ref v); Release(ref p);
            Native.FreeLibrary(lib);

            uint* bd = stackalloc uint[6];
            bd[0] = (uint)(MaxInst * sizeof(Inst)); bd[1] = 2; bd[2] = 1; bd[3] = 0x10000; bd[4] = 0; bd[5] = 0;
            Check(Fn<FCreateBuffer>(dev, 3)(dev, bd, null, out vb), "vertex buffer");
            bd[0] = 16; bd[1] = 0; bd[2] = 4; bd[3] = 0;
            Check(Fn<FCreateBuffer>(dev, 3)(dev, bd, null, out cb), "constant buffer");

            int* bl = stackalloc int[2 + 8 * 8];
            for (int i = 0; i < 66; i++) bl[i] = 0;
            bl[2] = 1; bl[3] = 2; bl[4] = 6; bl[5] = 1; bl[6] = 2; bl[7] = 6; bl[8] = 1; bl[9] = 15; // premultiplied alpha
            for (int i = 1; i < 8; i++) { int* b = bl + 2 + 8 * i; b[1] = 2; b[2] = 1; b[3] = 1; b[4] = 2; b[5] = 1; b[6] = 1; b[7] = 15; }
            Check(Fn<FCreateBlend>(dev, 20)(dev, bl, out blend), "blend state");
            bl[2] = 0;
            Check(Fn<FCreateBlend>(dev, 20)(dev, bl, out noBlend), "blend state");

            // The pipeline never changes, so it is bound once.
            IntPtr t = cb;
            Fn<FSetCb>(ctx, 7)(ctx, 0, 1, &t);
            Fn<FSetShader>(ctx, 9)(ctx, ps, IntPtr.Zero, 0);
            Fn<FSetShader>(ctx, 11)(ctx, vs, IntPtr.Zero, 0);
            Fn<FSetPtr>(ctx, 17)(ctx, layout);
            t = vb; uint stride = (uint)sizeof(Inst), off = 0;
            Fn<FSetVb>(ctx, 18)(ctx, 0, 1, &t, &stride, &off);
            Fn<FTopology>(ctx, 24)(ctx, 5); // triangle strip
            Fn<FSetBlend>(ctx, 35)(ctx, blend, null, 0xffffffff);
        }

        public Target CreateTarget(IntPtr hwnd, int w, int h)
        {
            Target t = new Target(); t.w = w; t.h = h;
            uint* d = stackalloc uint[12];
            d[0] = (uint)w; d[1] = (uint)h; d[2] = 87 /*B8G8R8A8*/; d[3] = 0; d[4] = 1; d[5] = 0; d[6] = 0x20; d[7] = 2;
            d[8] = 0 /*stretch*/; d[9] = 3 /*flip sequential*/; d[10] = 1 /*premultiplied*/; d[11] = 0;
            Check(Fn<FCreateScComp>(factory, 24)(factory, dev, d, IntPtr.Zero, out t.swap), "CreateSwapChainForComposition");
            Guid gTex = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            IntPtr tex;
            Check(Fn<FGetBuffer>(t.swap, 9)(t.swap, 0, ref gTex, out tex), "GetBuffer");
            int hr = Fn<FCreateRtv>(dev, 9)(dev, tex, null, out t.rtv);
            Release(ref tex);
            Check(hr, "CreateRenderTargetView");
            Check(Fn<FTargetForHwnd>(dcomp, 6)(dcomp, hwnd, 1, out t.target), "CreateTargetForHwnd");
            Check(Fn<FOut>(dcomp, 7)(dcomp, out t.visual), "CreateVisual");
            Check(Fn<FSetContent>(t.visual, 15)(t.visual, t.swap), "SetContent");
            Check(Fn<FPtr>(t.target, 3)(t.target, t.visual), "SetRoot");
            Check(Fn<FRelease>(dcomp, 3)(dcomp), "Commit");
            t.present = Fn<FPresent>(t.swap, 8);
            return t;
        }

#if TEST
        public static bool ForceFull;
#endif

        /// Maps the instance buffer and queues erasers for whatever this back buffer still shows.
        /// Only touched pixels are cleared and drawn, which saves a full-screen clear per frame.
        public Inst* Begin(Target t, int ox, int oy, out int erase)
        {
            DirtyList d = t.dirty[2]; t.dirty[2] = t.dirty[1]; t.dirty[1] = t.dirty[0]; t.dirty[0] = d;
            d = t.dirty[2]; // content currently in the buffer we are about to draw into
            Mapped m;
            Check(map(ctx, vb, 0, 4 /*WRITE_DISCARD*/, 0, &m), "Map");
            erase = d.full ? -1 : d.n;
            Inst* p = m.data;
            for (int i = 0; i < erase; i++, p++)
            {
                p->ax = d.r[i].left + ox; p->ay = d.r[i].right + ox; p->az = d.r[i].top + oy; p->aw = d.r[i].bottom + oy;
                p->bx = p->by = p->bz = p->bw = 0; p->cx = 3; p->cy = p->cz = p->cw = 0;
            }
            t.dirty[0].Reset(ox, oy, t.w, t.h);
#if TEST
            if (ForceFull) t.dirty[0].full = true;
#endif
            return p;
        }

        public void End(Target t, int erase, int count, float ox, float oy)
        {
            unmap(ctx, vb, 0);
            float* c = stackalloc float[6];
            c[0] = 2f / t.w; c[1] = -2f / t.h; c[2] = ox; c[3] = oy;
            update(ctx, cb, 0, null, c, 0, 0);
            IntPtr r = t.rtv;
            setRt(ctx, 1, &r, IntPtr.Zero);
            c[0] = 0; c[1] = 0; c[2] = t.w; c[3] = t.h; c[4] = 0; c[5] = 1;
            setVp(ctx, 1, c);
            if (erase < 0) { c[2] = 0; c[3] = 0; clear(ctx, r, c); erase = 0; }
            else if (erase > 0) { setBlend(ctx, noBlend, null, 0xffffffff); draw(ctx, 4, (uint)erase, 0, 0); }
            setBlend(ctx, blend, null, 0xffffffff);
            if (count > 0) draw(ctx, 4, (uint)count, 0, (uint)erase);

            // Handing the rectangle list to Present1 was measured too: hundreds of tiny rects cost ~3 ms CPU per frame, so a plain Present wins.
            Check(t.present(t.swap, 0, 0), "Present");
        }
        public void Dispose()
        {
            Release(ref blend); Release(ref noBlend); Release(ref cb); Release(ref vb); Release(ref layout); Release(ref vs); Release(ref ps);
            Release(ref dcomp); Release(ref factory); Release(ref dxgi); Release(ref ctx); Release(ref dev);
        }

        // Analytic anti-aliasing: every shape computes its own pixel coverage, so no MSAA buffer is needed.
        const string Shader = @"
cbuffer C : register(b0) { float4 vp; };
struct I { float4 a : A; float4 b : B; float4 c : C; uint id : SV_VertexID; };
struct O { float4 pos : SV_Position; float2 p : P; float2 e : E; nointerpolation float4 a : A; nointerpolation float4 b : B; nointerpolation float4 c : C; };

O vs(I i)
{
    O o; float2 k = float2(i.id & 1, i.id >> 1), w;
    o.e = 0;
    if (i.c.x > 2.5)
    {
        w = float2(lerp(i.a.x, i.a.y, k.x), lerp(i.a.z, i.a.w, k.y));
        o.p = w;
    }
    else if (i.c.x > 1.5)
    {
        float t = lerp(i.a.z, i.a.w, k.x), b = lerp(i.b.x, i.b.y, k.x);
        w = float2(lerp(i.a.x, i.a.y, k.x), k.y < 0.5 ? t - 3 : b + 1.5);
        o.p = w; o.e = float2(t, b);
    }
    else
    {
        float2 q = (k * 2 - 1) * (i.a.zw * 1.1 + 3);
        o.p = q;
        w = float2(q.x * i.b.x - q.y * i.b.y, q.x * i.b.y + q.y * i.b.x);
        w.y = w.y * (1 - i.b.z) + i.b.z * i.a.w;
        w += i.a.xy;
    }
    o.a = i.a; o.b = i.b; o.c = i.c;
    o.pos = float4((w - vp.zw) * vp.xy + float2(-1, 1), 0, 1);
    return o;
}

static const float3 SNOW = float3(0.945, 0.937, 0.918);
static const float3 COOL = float3(0.70, 0.74, 0.81);

float4 comp(float3 col, float cov, float halo)
{
    float sh = halo * (1 - cov);
    return float4(col * cov + float3(0.10, 0.12, 0.17) * sh, cov + sh);
}

float4 ps(O i) : SV_Target
{
    if (i.c.x < 0.5)
    {
        float l = length(i.p / i.a.zw);
        float d = (1 - l) * min(i.a.z, i.a.w);
        return comp(SNOW, saturate(d + 0.5), i.c.z * saturate(1 + d / 1.6)) * i.c.y;
    }
    if (i.c.x < 1.5)
    {
        float s = i.c.z, r0 = i.a.z, an = atan2(i.p.y, i.p.x);
        float r = r0 * (1 + 0.032 * sin(3 * an + s) + 0.022 * sin(5 * an + 2.1 * s) + 0.012 * sin(9 * an + 3.7 * s));
        float d = r - length(i.p);
        float2 w = float2(i.p.x * i.b.x - i.p.y * i.b.y, i.p.x * i.b.y + i.p.y * i.b.x) / r0;
        float shade = smoothstep(0.35, 1.25, dot(w, float2(0.42, 0.80)) + 0.25 * dot(w, w)) * 0.42;
        float2 q = i.p / r0;
        float pit = smoothstep(0.45, 0.95, sin(q.x * 6.3 + s) * sin(q.y * 5.7 + s * 1.7)) * 0.07;
        return comp(lerp(SNOW, COOL, saturate(shade + pit)), saturate(d + 0.5), 0.20 * saturate(1 + d / 2.6)) * i.c.y;
    }
    if (i.c.x > 2.5) return 0;
    float dt = i.p.y - i.e.x, db = i.e.y - i.p.y;
    float cov = saturate(dt + 0.5) * saturate(db + 0.5);
    float sh = smoothstep(0.25, 1.0, dt / max(i.e.y - i.e.x, 5)) * 0.32;
    return comp(lerp(SNOW, COOL, sh), cov, 0.14 * saturate(1 + dt / 2.6) * saturate(db + 0.5));
}
";
    }
}
