
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Timer = System.Windows.Forms.Timer;
using System.Windows.Forms;

namespace MacDesktop
{
    // Window previews of one app expand upward out of the app icon as cards; clicking a card brings that window to the front.
    // The picture of each window is a live DWM thumbnail; if that is unavailable a captured bitmap is drawn instead.
    class Preview : Form
    {
        DockBar dock;
        List<AppWindow> wins = new List<AppWindow>();
        List<RectangleF> cards = new List<RectangleF>();
        List<Bitmap> shots = new List<Bitmap>();
        List<IntPtr> thumbs = new List<IntPtr>();
        List<bool> thumbOk = new List<bool>();
        DockItem owner;
        Rectangle anchor;
        float Dpi;
        float progress;
        Timer anim = new Timer();
        Timer live = new Timer();
        bool closing;
        int hoverCard = -1;
        Rectangle finalBounds;
        Font titleFont;
        public bool PointerInside;

        public Preview(DockBar d)
        {
            dock = d;
            Dpi = d.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(255, 1, 2, 3);
            TransparencyKey = Color.FromArgb(255, 1, 2, 3);
            titleFont = new Font("Microsoft YaHei UI", 12f * Dpi, GraphicsUnit.Pixel);
            anim.Interval = 15;
            anim.Tick += OnAnim;
            live.Interval = 900;
            live.Tick += delegate { if (Visible && !closing && progress >= 1f) RefreshShots(); };
            sync = SynchronizationContext.Current ?? new SynchronizationContext();
            MouseMove += OnMove;
            MouseLeave += delegate { PointerInside = false; hoverCard = -1; Invalidate(); dock.PreviewPointerLeft(); };
            MouseEnter += delegate { PointerInside = true; dock.PointerBackFromPreview(); };
            MouseClick += OnClick;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; } // toolwindow, noactivate (NOT layered: DWM thumbnails are not drawn on layered windows)
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public bool HasCards { get { return Visible && wins.Count > 0; } }

        float S(float v) { return v * Dpi; }

        public void ShowCards(DockItem it, List<AppWindow> list, Rectangle anchorScreen, int plateTop)
        {
            ClearThumbs();
            owner = it;
            wins = list.Where(w => N.IsWindow(w.Hwnd)).Take(6).ToList();
            if (wins.Count == 0) return;
            anchor = anchorScreen;
            DisposeShots();
            float cardW = S(250), cardH = S(150), gap = S(10), pad = S(4);
            int n = wins.Count;
            var scr = Screen.PrimaryScreen.Bounds;
            float maxW = scr.Width - S(40);
            if (n * cardW + (n - 1) * gap + pad * 2 > maxW)
            {
                cardW = Math.Max(S(110), (maxW - pad * 2 - (n - 1) * gap) / n);
                cardH = cardW * 0.6f;
            }
            float totalW = n * cardW + (n - 1) * gap + pad * 2;
            float h = cardH + pad * 2;
            float x = anchor.X + anchor.Width / 2f - totalW / 2f;
            x = Math.Max(scr.Left + S(8), Math.Min(scr.Right - totalW - S(8), x));
            float y = plateTop - h - S(8);
            finalBounds = new Rectangle((int)x, (int)y, (int)Math.Ceiling(totalW), (int)Math.Ceiling(h));
            cards.Clear();
            for (int i = 0; i < n; i++)
            {
                cards.Add(new RectangleF(pad + i * (cardW + gap), pad, cardW, cardH));
            }
            // Show the remembered picture right away (no waiting), then capture the current content in the background.
            foreach (var win in wins)
            {
                var c0 = ShotStore.Get(win.Hwnd, win.Title);
                shots.Add(c0 != null ? new Bitmap(c0) : null);
            }
            RefreshShots();
            Bounds = finalBounds;
            // switching from one app to the next while the preview is open: keep it fully open, no replay of the reveal
            bool switching = Visible && !closing && progress >= 1f;
            closing = false;
            if (!switching) progress = 0f;
            if (!Visible) Show();
            ApplyFrame();
            if (!switching) anim.Start(); else anim.Stop();
            live.Start();
            Invalidate();
        }

        void DisposeShots()
        {
            foreach (var b in shots) if (b != null) b.Dispose();
            shots.Clear();
        }

        void RefreshShots()
        {
            for (int i = 0; i < wins.Count; i++)
            {
                var w = wins[i];
                ShotStore.Request(w.Hwnd, w.Title, w.Minimized, delegate(IntPtr h, Bitmap b)
                {
                    if (b == null) return;
                    try
                    {
                        sync.Post(delegate(object o)
                        {
                            var bmp = (Bitmap)o;
                            bool used = false;
                            if (!IsDisposed && Visible)
                                for (int k = 0; k < wins.Count && k < shots.Count; k++)
                                    if (wins[k].Hwnd == h)
                                    {
                                        if (shots[k] != null) shots[k].Dispose();
                                        shots[k] = bmp; used = true;
                                        Invalidate();
                                        break;
                                    }
                            if (!used) bmp.Dispose();
                        }, b);
                    }
                    catch { b.Dispose(); }
                });
            }
        }

        void SetupThumbs()
        {
            thumbs.Clear(); thumbOk.Clear();
            for (int i = 0; i < wins.Count; i++)
            {
                IntPtr t;
                int hr = N.DwmRegisterThumbnail(Handle, wins[i].Hwnd, out t);
                if (hr == 0) { thumbs.Add(t); thumbOk.Add(true); } else { thumbs.Add(IntPtr.Zero); thumbOk.Add(false); }
            }
        }

        void ClearThumbs()
        {
            foreach (var t in thumbs) if (t != IntPtr.Zero) N.DwmUnregisterThumbnail(t);
            thumbs.Clear(); thumbOk.Clear();
        }

        void UpdateThumbs(bool visible)
        {
            for (int i = 0; i < thumbs.Count && i < cards.Count; i++)
            {
                if (thumbs[i] == IntPtr.Zero) continue;
                N.SIZE src;
                N.DwmQueryThumbnailSourceSize(thumbs[i], out src);
                var c = cards[i];
                var inset = RectangleF.Inflate(c, -S(3), -S(3));
                float sc = src.cx > 0 && src.cy > 0 ? Math.Min(inset.Width / src.cx, inset.Height / src.cy) : 1f;
                float dw = src.cx * sc, dh = src.cy * sc;
                var p = new N.DWM_THUMBNAIL_PROPERTIES();
                p.dwFlags = 0x1 | 0x4 | 0x8;
                p.opacity = 255;
                p.fVisible = visible && progress >= 1f && dw > 1 && dh > 1;
                p.rcDestination = new N.RECT { L = (int)(inset.X + (inset.Width - dw) / 2), T = (int)(inset.Y + (inset.Height - dh) / 2), R = (int)(inset.X + (inset.Width + dw) / 2), B = (int)(inset.Y + (inset.Height + dh) / 2) };
                int hr = N.DwmUpdateThumbnailProperties(thumbs[i], ref p);
                if (hr != 0 || src.cx <= 0 || src.cy <= 0) thumbOk[i] = false; else thumbOk[i] = true;
            }
        }

        void OnAnim(object s, EventArgs e)
        {
            if (closing)
            {
                progress -= 0.25f;
                if (progress <= 0f)
                {
                    progress = 0f; anim.Stop(); live.Stop(); HardHide(); ClearThumbs(); dock.PreviewClosed(); return;
                }
            }
            else
            {
                progress += 0.2f;
                if (progress >= 1f) { progress = 1f; anim.Stop(); }
            }
            ApplyFrame();
        }

        // Slides up from the icon by moving/clipping a fixed-size window would be costly; instead the
        // window keeps its final size and a region reveals it from the bottom upward.
        void ApplyFrame()
        {
            if (Bounds != finalBounds) Bounds = finalBounds;
            float t = 1f - (float)Math.Pow(1f - progress, 3);
            int h = Math.Max(1, (int)(finalBounds.Height * (0.25f + 0.75f * t)));
            int top = finalBounds.Height - h;
            // reveal from bottom (nearest the icon) upward; shift window down so the revealed part starts at the icon
            int shift = (int)((1f - t) * S(30));
            var loc = new Point(finalBounds.X, finalBounds.Y + shift);
            if (Location != loc) Location = loc;
            using (var path = DockBar.RoundRect(new RectangleF(0, top, finalBounds.Width, h + S(16)), S(16)))
                Region = new Region(path);
            Opacity8 = 0;
            Invalidate();
        }

        int Opacity8;
        SynchronizationContext sync;

        public void HideCards()
        {
            if (!Visible) return;
            closing = true;
            anim.Start();
        }

        public void HardHide()
        {
            closing = false;
            progress = 0f;
            anim.Stop();
            live.Stop();
            try { Region = null; } catch { }
            Hide();
            Bounds = new Rectangle(-32000, -32000, 1, 1);
            ClearThumbs();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(BackColor); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            // Only the window picture — no title, no board, no fill behind the shot.
            for (int i = 0; i < cards.Count && i < wins.Count; i++)
            {
                var c = cards[i];
                var shot = i < shots.Count ? shots[i] : null;
                using (var path = DockBar.RoundRect(c, S(8)))
                {
                    if (shot != null)
                    {
                        var inset = c;
                        float sc = Math.Min(inset.Width / Math.Max(1, shot.Width), inset.Height / Math.Max(1, shot.Height));
                        float dw = shot.Width * sc, dh = shot.Height * sc;
                        var oldClip = g.Clip;
                        g.SetClip(path, CombineMode.Intersect);
                        g.DrawImage(shot, inset.X + (inset.Width - dw) / 2, inset.Y + (inset.Height - dh) / 2, dw, dh);
                        g.Clip = oldClip;
                    }
                    else if (owner != null && owner.Icon != null)
                    {
                        float isz = Math.Min(c.Width, c.Height) * 0.5f;
                        g.DrawImage(owner.Icon, c.X + (c.Width - isz) / 2, c.Y + (c.Height - isz) / 2, isz, isz);
                    }

                }
            }
        }

        void OnMove(object s, MouseEventArgs e)
        {
            int h = -1;
            for (int i = 0; i < cards.Count; i++) if (cards[i].Contains(e.Location)) h = i;
            if (h != hoverCard) { hoverCard = h; Invalidate(); }
        }

        void OnClick(object s, MouseEventArgs e)
        {
            for (int i = 0; i < cards.Count && i < wins.Count; i++)
            {
                if (cards[i].Contains(e.Location))
                {
                    IntPtr h = wins[i].Hwnd;
                    HideCards();
                    DockBar.RestoreWindow(h);
                    return;
                }
            }
        }
    }

    static class WindowShot
    {
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int rop);
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, showCmd; public Point min, max; public N.RECT normal; }

        // Captures a window's current content. Minimized windows are captured at their restored size.
        public static Bitmap Capture(IntPtr h)
        {
            try
            {
                int ww, hh;
                N.RECT r;
                if (N.IsIconic(h))
                {
                    var wp = new WINDOWPLACEMENT(); wp.length = Marshal.SizeOf(wp);
                    if (!GetWindowPlacement(h, ref wp)) return null;
                    ww = wp.normal.W; hh = wp.normal.H;
                    if (ww <= 0 || hh <= 0) { ww = wp.normal.R - wp.normal.L; hh = wp.normal.B - wp.normal.T; }
                }
                else
                {
                    N.GetWindowRect(h, out r);
                    N.RECT ext;
                    if (N.DwmGetWindowAttribute(h, 9, out ext, Marshal.SizeOf(typeof(N.RECT))) == 0 && ext.W > 0) r = ext;
                    ww = r.W; hh = r.H;
                }
                if (ww <= 0 || hh <= 0 || ww > 10000 || hh > 10000) return null;
                var full = new Bitmap(ww, hh, PixelFormat.Format32bppRgb);
                bool ok;
                using (var g = Graphics.FromImage(full))
                {
                    IntPtr hdc = g.GetHdc();
                    ok = N.PrintWindow(h, hdc, 2);
                    g.ReleaseHdc(hdc);
                }
                if (!ok || IsBlank(full)) { full.Dispose(); return null; }
                return full;
            }
            catch { return null; }
        }

        static bool IsBlank(Bitmap b)
        {
            // a capture that is (almost) one flat colour carries no window content
            var c0 = b.GetPixel(b.Width / 2, b.Height / 2);
            int diff = 0, total = 0;
            for (int y = 1; y < 12; y++)
                for (int x = 1; x < 12; x++)
                {
                    var c = b.GetPixel(b.Width * x / 12, b.Height * y / 12);
                    total++;
                    if (Math.Abs(c.R - c0.R) + Math.Abs(c.G - c0.G) + Math.Abs(c.B - c0.B) > 24) diff++;
                }
            return diff < 2;
        }
    }
}
