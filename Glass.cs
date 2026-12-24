
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDesktop
{
    // Startup entry of this desktop app only (HKCU Run "MacBookDesktop"). Other programs' entries are never touched.
    static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "MacBookDesktop";

        public static bool IsEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(Name) != null;
            }
            catch { return false; }
        }

        public static void Set(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(Name, "\"" + Application.ExecutablePath + "\"");
                    else if (k.GetValue(Name) != null) k.DeleteValue(Name, false);
                }
                Paths.LogLine("autostart " + (on ? "on" : "off"));
            }
            catch (Exception ex) { Paths.LogLine("autostart: " + ex.Message); }
        }
    }

    static class Glass
    {
        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WCA data);
        [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int State, Flags, Color, Anim; }
        [StructLayout(LayoutKind.Sequential)] struct WCA { public int Attr; public IntPtr Data; public int Size; }

        // Real blur of whatever is behind the window (Windows acrylic). Returns false if unavailable.
        public static bool EnableBlur(IntPtr hwnd, bool dark, int tintAlpha)
        {
            IntPtr p = IntPtr.Zero;
            try
            {
                Color t = dark ? Color.FromArgb(30, 32, 40) : Color.FromArgb(242, 243, 247);
                int abgr = (tintAlpha << 24) | (t.B << 16) | (t.G << 8) | t.R;
                var a = new ACCENT { State = 4, Flags = 2, Color = abgr, Anim = 0 };
                p = Marshal.AllocHGlobal(Marshal.SizeOf(a));
                Marshal.StructureToPtr(a, p, false);
                var d = new WCA { Attr = 19, Data = p, Size = Marshal.SizeOf(a) };
                return SetWindowCompositionAttribute(hwnd, ref d) != 0;
            }
            catch { return false; }
            finally { if (p != IntPtr.Zero) Marshal.FreeHGlobal(p); }
        }

        public static void DisableBlur(IntPtr hwnd)
        {
            IntPtr p = IntPtr.Zero;
            try
            {
                var a = new ACCENT { State = 0 };
                p = Marshal.AllocHGlobal(Marshal.SizeOf(a));
                Marshal.StructureToPtr(a, p, false);
                var d = new WCA { Attr = 19, Data = p, Size = Marshal.SizeOf(a) };
                SetWindowCompositionAttribute(hwnd, ref d);
            }
            catch { }
            finally { if (p != IntPtr.Zero) Marshal.FreeHGlobal(p); }
        }

        // Fallback when acrylic is unavailable: blurred wallpaper under the rectangle.
        public static Bitmap BlurredWallpaper(Rectangle screenRect)
        {
            try
            {
                using (var slice = Wallpaper.Slice(screenRect))
                {
                    if (slice == null) return null;
                    int sw = Math.Max(1, slice.Width / 12), sh = Math.Max(1, slice.Height / 12);
                    using (var small = new Bitmap(sw, sh))
                    {
                        using (var g = Graphics.FromImage(small))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            g.DrawImage(slice, 0, 0, sw, sh);
                        }
                        var big = new Bitmap(slice.Width, slice.Height);
                        using (var g = Graphics.FromImage(big))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            g.DrawImage(small, new Rectangle(0, 0, big.Width, big.Height));
                        }
                        return big;
                    }
                }
            }
            catch { return null; }
        }

        // Tint alpha follows the overall transparency setting, but keeps enough body for a glass look.
        public static int TintAlpha
        {
            get
            {
                int a = (int)Math.Round(225 - Look.Transparency * 1.55);
                return Math.Max(70, Math.Min(235, a));
            }
        }

        public static Color Tint
        {
            get { return Look.Dark ? Color.FromArgb(TintAlpha, 36, 38, 46) : Color.FromArgb(TintAlpha, 244, 245, 248); }
        }

        public static Color FallbackBack { get { return Look.Dark ? Color.FromArgb(36, 38, 46) : Color.FromArgb(244, 245, 248); } }
        public static Color Text { get { return Look.Transparency > 0 ? Color.White : (Look.Dark ? Color.FromArgb(240, 240, 244) : Color.FromArgb(28, 28, 32)); } }
        public static Color DimText { get { return Look.Transparency > 0 ? Color.White : (Look.Dark ? Color.FromArgb(170, 235, 235, 240) : Color.FromArgb(170, 30, 30, 36)); } }
        public static Color Hover { get { return Color.FromArgb(235, 10, 110, 235); } }
        public static Color Separator { get { return Look.Dark ? Color.FromArgb(50, 255, 255, 255) : Color.FromArgb(38, 0, 0, 0); } }
        public static Color Border { get { return Look.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255); } }
        public static readonly Color Accent = Color.FromArgb(10, 122, 255);
    }


    // Backdrop of a glass popup: a blurred snapshot of the screen behind it, taken just before it is shown.
    static class Backdrop
    {
        public static Bitmap Grab(Rectangle r, IntPtr self)
        {
            try
            {
                if (r.Width <= 0 || r.Height <= 0) return null;
                var snap = new Bitmap(r.Width, r.Height);
                using (var g = Graphics.FromImage(snap)) g.CopyFromScreen(r.Left, r.Top, 0, 0, snap.Size);
                int sw = Math.Max(1, r.Width / 14), sh = Math.Max(1, r.Height / 14);
                using (var small = new Bitmap(sw, sh))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(snap, new Rectangle(0, 0, sw, sh));
                    }
                    // second pass for a smoother blur
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(small, new Rectangle(-1, -1, sw + 2, sh + 2));
                    }
                    var big = new Bitmap(r.Width, r.Height);
                    using (var g = Graphics.FromImage(big))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(small, new Rectangle(0, 0, big.Width, big.Height));
                    }
                    snap.Dispose();
                    Saturate(big, 1.35f);
                    return big;
                }
            }
            catch { return null; }
        }

        static void Saturate(Bitmap b, float s)
        {
            float lr = 0.213f, lg = 0.715f, lb = 0.072f;
            var m = new ColorMatrix(new[] {
                new[] { lr + s * (1 - lr), lr - s * lr, lr - s * lr, 0, 0 },
                new[] { lg - s * lg, lg + s * (1 - lg), lg - s * lg, 0, 0 },
                new[] { lb - s * lb, lb - s * lb, lb + s * (1 - lb), 0, 0 },
                new float[] { 0, 0, 0, 1, 0 },
                new float[] { 0, 0, 0, 0, 1 } });
            using (var ia = new ImageAttributes())
            using (var g = Graphics.FromImage(b))
            {
                ia.SetColorMatrix(m);
                g.DrawImage(b, new Rectangle(0, 0, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
            }
        }
    }

    class GlassItem
    {
        public string Text = "";
        public string Shortcut = "";
        public Action Click;
        public bool Separator;
        public bool IsToggle;          // shows a check mark when Checked() is true
        public Func<bool> Checked;
        public bool IsSlider;          // transparency slider row
        public bool KeepOpen;          // do not close the menu after clicking
    }

    // macOS-style translucent drop-down menu (custom drawn, blurred background).
    class GlassMenu : Form
    {
        static GlassMenu current;
        public static GlassMenu Current { get { return current; } }

        List<GlassItem> items;
        List<RectangleF> rects = new List<RectangleF>();
        float Dpi;
        float itemH, sepH, padY, padX, width, sliderH;
        int hover = -1;
        bool blurred;
        Bitmap fallback;
        Font font, small;
        bool draggingSlider;
        RectangleF sliderTrack;
        Timer watch = new Timer();
        bool mouseWasDown;

        public static void CloseCurrent()
        {
            if (current != null && !current.IsDisposed) current.Close();
            current = null;
        }

        // 移到指定位置，并按新位置重新取背景
        public void MoveTo(Point loc)
        {
            var scr = Screen.PrimaryScreen.Bounds;
            int x = Math.Max(scr.Left + 4, Math.Min(scr.Right - Width - 4, loc.X));
            int y = Math.Max(scr.Top + 2, Math.Min(scr.Bottom - Height - 4, loc.Y));
            Location = new Point(x, y);
            var old = fallback;
            fallback = Backdrop.Grab(Bounds, IntPtr.Zero);
            if (old != null) old.Dispose();
            Invalidate();
        }

        public static GlassMenu ShowMenu(List<GlassItem> items, Point screenAt, bool alignRight, bool openUp)
        {
            CloseCurrent();
            WifiPopup.CloseCurrent();
            var m = new GlassMenu(items);
            var scr = Screen.PrimaryScreen.Bounds;
            int x = alignRight ? screenAt.X - m.Width : screenAt.X;
            int y = openUp ? screenAt.Y - m.Height : screenAt.Y;
            x = Math.Max(scr.Left + 4, Math.Min(scr.Right - m.Width - 4, x));
            y = Math.Max(scr.Top + 2, Math.Min(scr.Bottom - m.Height - 4, y));
            m.Location = new Point(x, y);
            current = m;
            m.fallback = Backdrop.Grab(new Rectangle(x, y, m.Width, m.Height), IntPtr.Zero);
            m.Show();
            return m;
        }

        GlassMenu(List<GlassItem> its)
        {
            items = its;
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Text = "菜单";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            font = new Font("Microsoft YaHei UI", 13.5f * Dpi, GraphicsUnit.Pixel);
            small = new Font("Microsoft YaHei UI", 12f * Dpi, GraphicsUnit.Pixel);
            itemH = S(27); sepH = S(9); padY = S(5); padX = S(6); sliderH = S(54);
            float w = S(230);
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                foreach (var it in items)
                {
                    if (it.Separator) continue;
                    float t = g.MeasureString(it.Text, font).Width + S(28) + S(24);
                    if (it.Shortcut.Length > 0) t += g.MeasureString(it.Shortcut, font).Width + S(20);
                    if (it.IsSlider) t = S(300);
                    w = Math.Max(w, t);
                }
            }
            width = Math.Min(w, S(520));
            float h = padY * 2;
            foreach (var it in items) h += it.Separator ? sepH : it.IsSlider ? sliderH : itemH;
            ClientSize = new Size((int)Math.Ceiling(width), (int)Math.Ceiling(h));
            LayoutItems();
            Look.Changed += OnLook;
            MouseMove += OnMove;
            MouseLeave += delegate { if (hover != -1) { hover = -1; Invalidate(); } };
            MouseDown += OnDown;
            MouseUp += OnUp;
            Deactivate += delegate { if (!draggingSlider) Close(); };
            watch.Interval = 120;
            watch.Tick += WatchOutside;
            watch.Start();
            FormClosed += delegate
            {
                watch.Stop();
                Look.Changed -= OnLook;
                if (fallback != null) fallback.Dispose();
                if (current == this) current = null;
            };
        }

        float S(float v) { return v * Dpi; }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x00000008; cp.ClassStyle |= 0x00020000; return cp; } // toolwindow, topmost, drop shadow
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            blurred = false;
            BackColor = Glass.FallbackBack;
            using (var p = DockBar.RoundRect(new RectangleF(0, 0, Width, Height), S(10))) Region = new Region(p);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (fallback == null) fallback = Glass.BlurredWallpaper(Bounds);
            Activate();
            Invalidate();
        }

        void OnLook()
        {
            if (IsDisposed) return;
            BackColor = Glass.FallbackBack;
            Invalidate();
        }

        void LayoutItems()
        {
            rects.Clear();
            float y = padY;
            foreach (var it in items)
            {
                float h = it.Separator ? sepH : it.IsSlider ? sliderH : itemH;
                rects.Add(new RectangleF(0, y, width, h));
                y += h;
            }
        }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        void WatchOutside(object s, EventArgs e)
        {
            // close when the user clicks anywhere outside this menu
            bool down = (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;
            if (down && !mouseWasDown && !Bounds.Contains(Cursor.Position) && !draggingSlider)
            {
                // a click on the menu bar itself is handled by the menu bar (it toggles menus)
                Close();
                return;
            }
            mouseWasDown = down;
            if ((GetAsyncKeyState(27) & 0x8000) != 0) Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        int Hit(Point p)
        {
            for (int i = 0; i < items.Count; i++)
                if (!items[i].Separator && rects[i].Contains(p)) return i;
            return -1;
        }

        void SetSliderFromX(float x)
        {
            float t = (x - sliderTrack.Left) / Math.Max(1f, sliderTrack.Width);
            t = Math.Max(0f, Math.Min(1f, t));
            Look.SetTransparency((int)Math.Round(t * Look.MaxTransparency), false);
            Invalidate();
        }

        void OnDown(object s, MouseEventArgs e)
        {
            int i = Hit(e.Location);
            if (i >= 0 && items[i].IsSlider && e.Button == MouseButtons.Left)
            {
                draggingSlider = true;
                SetSliderFromX(e.X);
            }
        }

        void OnMove(object s, MouseEventArgs e)
        {
            if (draggingSlider) { SetSliderFromX(e.X); return; }
            int h = Hit(e.Location);
            if (h >= 0 && items[h].IsSlider) h = -1;
            if (h != hover) { hover = h; Invalidate(); }
        }

        void OnUp(object s, MouseEventArgs e)
        {
            if (draggingSlider)
            {
                draggingSlider = false;
                Program.SaveSettings();
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            int i = Hit(e.Location);
            if (i < 0) return;
            var it = items[i];
            if (it.IsSlider) return;
            if (it.KeepOpen || it.IsToggle)
            {
                if (it.Click != null) it.Click();
                Invalidate();
                return;
            }
            var act = it.Click;
            Close();
            if (act != null) act();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (blurred) { e.Graphics.Clear(Color.Black); return; }
            if (fallback != null) e.Graphics.DrawImage(fallback, 0, 0);
            else e.Graphics.Clear(Glass.FallbackBack);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            // glass tint (lighter when acrylic already tinted the blur)
            int a = blurred ? Math.Max(20, Glass.TintAlpha / 3) : Glass.TintAlpha;
            using (var b = new SolidBrush(Color.FromArgb(a, Glass.Tint))) g.FillRectangle(b, ClientRectangle);
            // subtle top sheen for the glass feel
            using (var lg = new LinearGradientBrush(new Rectangle(0, 0, Width, Math.Max(2, Height / 2)), Color.FromArgb(Look.Dark ? 22 : 60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillRectangle(lg, 0, 0, Width, Math.Max(2, Height / 2));
            using (var pen = new Pen(Glass.Border, Math.Max(1f, S(1))))
            using (var p = DockBar.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(10)))
                g.DrawPath(pen, p);

            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var r = rects[i];
                if (it.Separator)
                {
                    using (var pen = new Pen(Glass.Separator, 1))
                        g.DrawLine(pen, padX + S(8), r.Y + r.Height / 2, width - padX - S(8), r.Y + r.Height / 2);
                    continue;
                }
                if (it.IsSlider) { DrawSlider(g, it, r); continue; }
                bool hot = i == hover;
                if (hot)
                {
                    var hr = new RectangleF(padX, r.Y + S(1), width - padX * 2, r.Height - S(2));
                    using (var p = DockBar.RoundRect(hr, S(5)))
                    using (var b = new SolidBrush(Glass.Hover)) g.FillPath(b, p);
                }
                Color tc = hot ? Color.White : Glass.Text;
                if (it.IsToggle && it.Checked != null && it.Checked())
                {
                    using (var pen = new Pen(hot ? Color.White : Glass.Text, Math.Max(1.6f, S(1.8f))))
                    {
                        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                        float cx = padX + S(10), cy = r.Y + r.Height / 2;
                        g.DrawLines(pen, new[] { new PointF(cx, cy), new PointF(cx + S(3.5f), cy + S(4)), new PointF(cx + S(10), cy - S(4.5f)) });
                    }
                }
                using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                using (var b = new SolidBrush(tc))
                    g.DrawString(it.Text, font, b, new RectangleF(padX + S(24), r.Y, width - padX * 2 - S(28) - (it.Shortcut.Length > 0 ? S(70) : 0), r.Height), sf);
                if (it.Shortcut.Length > 0)
                    using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    using (var b = new SolidBrush(hot ? Color.White : Glass.DimText))
                        g.DrawString(it.Shortcut, font, b, new RectangleF(padX, r.Y, width - padX * 2 - S(10), r.Height), sf);
            }
        }

        void DrawSlider(Graphics g, GlassItem it, RectangleF r)
        {
            using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
            using (var b = new SolidBrush(Glass.Text))
                g.DrawString("透明度", font, b, new RectangleF(padX + S(24), r.Y + S(2), S(80), S(24)), sf);
            using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var b = new SolidBrush(Glass.DimText))
                g.DrawString(Look.Transparency + "%", font, b, new RectangleF(0, r.Y + S(2), width - padX - S(12), S(24)), sf);
            float left = padX + S(24), right = width - padX - S(14);
            float cy = r.Y + S(38);
            sliderTrack = new RectangleF(left, cy - S(2), right - left, S(4));
            using (var p = DockBar.RoundRect(sliderTrack, S(2)))
            using (var b = new SolidBrush(Look.Dark ? Color.FromArgb(80, 255, 255, 255) : Color.FromArgb(50, 0, 0, 0))) g.FillPath(b, p);
            float frac = Look.Transparency / (float)Look.MaxTransparency;
            float kx = left + (right - left) * frac;
            if (kx > left + 1)
                using (var p = DockBar.RoundRect(new RectangleF(left, cy - S(2), kx - left, S(4)), S(2)))
                using (var b = new SolidBrush(Glass.Accent)) g.FillPath(b, p);
            float kr = S(8);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx - kr, cy - kr, kr * 2, kr * 2);
            using (var pen = new Pen(Color.FromArgb(90, 0, 0, 0), 1)) g.DrawEllipse(pen, kx - kr, cy - kr, kr * 2, kr * 2);
        }
    }


    // Control Center under the menu bar clock/date: glass panel with useful toggles (no calendar).
    // 「+」打开功能选择：用户可添加 / 移除 无线局域网、蓝牙，选择保存在 settings.txt 的 CcTiles。
    class CalendarPopup : Form
    {
        static CalendarPopup current;
        public static bool IsOpen { get { return current != null && !current.IsDisposed && current.Visible; } }
        public static DateTime LastClosed = DateTime.MinValue;

        float Dpi;
        Bitmap fallback;
        Font fTitle, fSmall, fVal;
        RectangleF darkRect, plusRect;
        Dictionary<string, RectangleF> tileRects = new Dictionary<string, RectangleF>();
        List<Tuple<string, RectangleF, RectangleF>> editRows = new List<Tuple<string, RectangleF, RectangleF>>(); // id, row, button
        RectangleF doneRect;
        bool editing;
        RectangleF volTrack, brightTrack, opacTrack;
        RectangleF volThumb, brightThumb, opacThumb;
        bool hasBright;
        int drag; // 0 none, 1 vol, 2 bright, 3 opac
        Timer watch = new Timer();
        Timer stateTimer = new Timer();
        bool mouseWasDown;
        DateTime openedAt;
        int wifiState = -2, btState = -2;
        bool wifiBusy, btBusy;

        static readonly string[] AllOptional = { "wifi", "bluetooth" };

        public static void Toggle(Rectangle clockScreenRect, int barBottom)
        {
            if (IsOpen) { current.Close(); return; }
            if ((DateTime.Now - LastClosed).TotalMilliseconds < 300) return;
            current = new CalendarPopup();
            var scr = Screen.PrimaryScreen.Bounds;
            int x = clockScreenRect.Right - current.Width + (int)(8 * current.Dpi);
            x = Math.Max(scr.Left + 4, Math.Min(scr.Right - current.Width - (int)(8 * current.Dpi), x));
            current.Location = new Point(x, barBottom + (int)(6 * current.Dpi));
            current.fallback = Backdrop.Grab(new Rectangle(current.Location, current.Size), IntPtr.Zero);
            current.openedAt = DateTime.Now;
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(Paths.DataDir, "cc-debug.txt"), "show at " + current.Location + " size=" + current.Size + " scr=" + scr); } catch { }
            current.Show();
            current.Activate();
        }

        public static void CloseCurrent()
        {
            if (current != null && !current.IsDisposed) current.Close();
        }

        static List<string> Enabled()
        {
            var l = new List<string>();
            foreach (var s in (Program.CcTiles ?? "").Split(','))
            {
                string t = s.Trim();
                if (Array.IndexOf(AllOptional, t) >= 0 && !l.Contains(t)) l.Add(t);
            }
            return l;
        }

        static void SetEnabled(string id, bool on)
        {
            var l = Enabled();
            if (on && !l.Contains(id)) l.Add(id);
            if (!on) l.Remove(id);
            Program.CcTiles = string.Join(",", l.ToArray());
            Program.SaveSettings();
        }

        CalendarPopup()
        {
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Text = "控制中心";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            fTitle = new Font("Microsoft YaHei UI", 13f * Dpi, FontStyle.Bold, GraphicsUnit.Pixel);
            fSmall = new Font("Microsoft YaHei UI", 12f * Dpi, GraphicsUnit.Pixel);
            fVal = new Font("Microsoft YaHei UI", 11f * Dpi, GraphicsUnit.Pixel);
            hasBright = Brightness.Available;
            ReadStates();
            Relayout(true);
            Look.Changed += OnLook;
            Deactivate += delegate { if ((DateTime.Now - openedAt).TotalMilliseconds >= 1200) Close(); };
            MouseDown += OnDown;
            MouseMove += OnMove;
            MouseUp += delegate { if (drag == 3) Program.SaveSettings(); drag = 0; };
            watch.Interval = 120;
            watch.Tick += WatchOutside;
            watch.Start();
            stateTimer.Interval = 2000;
            stateTimer.Tick += delegate { if (!wifiBusy && !btBusy) { ReadStates(); Invalidate(); } };
            stateTimer.Start();
            FormClosed += delegate
            {
                watch.Stop(); stateTimer.Stop();
                Look.Changed -= OnLook;
                if (fallback != null) fallback.Dispose();
                LastClosed = DateTime.Now;
                if (current == this) current = null;
            };
        }

        void ReadStates()
        {
            try { wifiState = Radios.State(Windows.Devices.Radios.RadioKind.WiFi); } catch { wifiState = -1; }
            try { btState = Radios.State(Windows.Devices.Radios.RadioKind.Bluetooth); } catch { btState = -1; }
        }

        float S(float v) { return v * Dpi; }

        void Relayout(bool first)
        {
            float pad = S(14), gap = S(10), tile = S(64);
            float y = S(14);
            float tw = (S(340) - pad * 2 - gap) / 2f;
            tileRects.Clear();
            editRows.Clear();
            if (!editing)
            {
                var cells = new List<string>();
                cells.Add("dark");
                cells.Add("plus"); // 「+」放在原来「无线局域网」的位置（右上）
                cells.AddRange(Enabled());
                for (int i = 0; i < cells.Count; i++)
                {
                    var r = new RectangleF(pad + (i % 2) * (tw + gap), y + (i / 2) * (tile + gap), tw, tile);
                    if (cells[i] == "dark") darkRect = r;
                    else if (cells[i] == "plus") plusRect = r;
                    else tileRects[cells[i]] = r;
                }
                int rows = (cells.Count + 1) / 2;
                y += rows * tile + (rows - 1) * gap + S(18);
            }
            else
            {
                darkRect = RectangleF.Empty; plusRect = RectangleF.Empty;
                y += S(26) + S(8);
                float rh = S(44);
                foreach (var id in AllOptional)
                {
                    var row = new RectangleF(pad, y, S(340) - pad * 2, rh);
                    float bw = S(64), bh = S(28);
                    var btn = new RectangleF(row.Right - bw - S(8), row.Y + (rh - bh) / 2, bw, bh);
                    editRows.Add(Tuple.Create(id, row, btn));
                    y += rh + S(6);
                }
                doneRect = new RectangleF(S(340) - pad - S(72), y + S(2), S(72), S(30));
                y += S(40);
            }
            float labelH = S(22), trackH = S(22);
            opacTrack = new RectangleF(pad, y + labelH, S(340) - pad * 2, trackH);
            y += labelH + trackH + S(16);
            volTrack = new RectangleF(pad, y + labelH, S(340) - pad * 2, trackH);
            y += labelH + trackH + S(16);
            if (hasBright)
            {
                brightTrack = new RectangleF(pad, y + labelH, S(340) - pad * 2, trackH);
                y += labelH + trackH;
            }
            else
                brightTrack = RectangleF.Empty;
            y += S(14);
            var old = ClientSize;
            ClientSize = new Size((int)S(340), (int)Math.Ceiling(y));
            if (!first && IsHandleCreated)
            {
                using (var p = DockBar.RoundRect(new RectangleF(0, 0, Width, Height), S(14))) { var or = Region; Region = new Region(p); if (or != null) or.Dispose(); }
                var of = fallback;
                fallback = Backdrop.Grab(Bounds, IntPtr.Zero);
                if (of != null) of.Dispose();
            }
            UpdateThumbs();
        }

        void UpdateThumbs()
        {
            float th = S(18);
            float ox = opacTrack.X + opacTrack.Width * (Look.Transparency / 100f);
            opacThumb = new RectangleF(ox - th / 2, opacTrack.Y + opacTrack.Height / 2 - th / 2, th, th);
            float vx = volTrack.X + volTrack.Width * AudioVol.Get();
            volThumb = new RectangleF(vx - th / 2, volTrack.Y + volTrack.Height / 2 - th / 2, th, th);
            if (hasBright)
            {
                float bx = brightTrack.X + brightTrack.Width * Brightness.Get();
                brightThumb = new RectangleF(bx - th / 2, brightTrack.Y + brightTrack.Height / 2 - th / 2, th, th);
            }
        }

        protected override CreateParams CreateParams
        {
            // 不要 CS_DROPSHADOW（窗口投影）
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x00000008; return cp; } // WS_EX_LAYERED
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            BackColor = Glass.FallbackBack;
            using (var p = DockBar.RoundRect(new RectangleF(0, 0, Width, Height), S(14))) Region = new Region(p);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (fallback == null) fallback = Glass.BlurredWallpaper(Bounds);
            Activate();
            Invalidate();
            RenderLayer();
        }

        void OnLook()
        {
            if (IsDisposed) return;
            BackColor = Glass.FallbackBack;
            Invalidate();
        }

        void WatchOutside(object s, EventArgs e)
        {
            bool down = (Control.MouseButtons & MouseButtons.Left) != 0;
            if ((DateTime.Now - openedAt).TotalMilliseconds < 500)
            {
                mouseWasDown = down;
                return;
            }
            if (mouseWasDown && !down && !Bounds.Contains(Cursor.Position)) Close();
            mouseWasDown = down;
        }

        void ToggleRadio(bool wifi)
        {
            if (wifi ? wifiBusy : btBusy) return;
            int st = wifi ? wifiState : btState;
            if (st < 0) { try { Process.Start(new ProcessStartInfo(wifi ? "ms-settings:network-wifi" : "ms-settings:bluetooth") { UseShellExecute = true }); } catch { } return; }
            if (wifi) wifiBusy = true; else btBusy = true;
            bool turnOn = st != 1;
            Invalidate();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                Radios.Set(wifi ? Windows.Devices.Radios.RadioKind.WiFi : Windows.Devices.Radios.RadioKind.Bluetooth, turnOn);
                System.Threading.Thread.Sleep(800);
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((Action)delegate { if (wifi) wifiBusy = false; else btBusy = false; ReadStates(); Invalidate(); });
                }
                catch { }
            });
        }

        void OnDown(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var p = e.Location;
            if (editing)
            {
                foreach (var er in editRows)
                {
                    if (er.Item2.Contains(p))
                    {
                        bool on = Enabled().Contains(er.Item1);
                        SetEnabled(er.Item1, !on);
                        Invalidate();
                        return;
                    }
                }
                if (doneRect.Contains(p)) { editing = false; Relayout(false); Invalidate(); return; }
            }
            else
            {
                if (darkRect.Contains(p)) { ThemeToggle.SetDark(!Look.Dark); Look.Refresh(); Invalidate(); return; }
                if (plusRect.Contains(p)) { editing = true; Relayout(false); Invalidate(); return; }
                RectangleF r;
                if (tileRects.TryGetValue("wifi", out r) && r.Contains(p)) { ToggleRadio(true); return; }
                if (tileRects.TryGetValue("bluetooth", out r) && r.Contains(p)) { ToggleRadio(false); return; }
            }
            if (ThumbHit(opacTrack, opacThumb, p)) { drag = 3; SetOpac(p.X); return; }
            if (ThumbHit(volTrack, volThumb, p)) { drag = 1; SetVol(p.X); return; }
            if (hasBright && ThumbHit(brightTrack, brightThumb, p)) { drag = 2; SetBright(p.X); return; }
        }

        void OnMove(object s, MouseEventArgs e)
        {
            if (drag == 0) return;
            if (drag == 1) SetVol(e.X);
            else if (drag == 2) SetBright(e.X);
            else if (drag == 3) SetOpac(e.X);
        }

        bool ThumbHit(RectangleF track, RectangleF thumb, Point p)
        {
            var hit = RectangleF.Union(track, RectangleF.Inflate(thumb, S(6), S(6)));
            return hit.Contains(p);
        }

        void SetOpac(int x)
        {
            float t = (x - opacTrack.X) / opacTrack.Width;
            t = Math.Max(0, Math.Min(1, t));
            Look.SetTransparency((int)Math.Round(t * Look.MaxTransparency), false);
            UpdateThumbs(); Invalidate();
        }

        void SetVol(int x)
        {
            float t = (x - volTrack.X) / volTrack.Width;
            t = Math.Max(0, Math.Min(1, t));
            AudioVol.Set(t);
            UpdateThumbs(); Invalidate();
        }

        void SetBright(int x)
        {
            float t = (x - brightTrack.X) / brightTrack.Width;
            t = Math.Max(0, Math.Min(1, t));
            Brightness.Set(t);
            UpdateThumbs(); Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 背景在 OnPaint 里和内容一起画到位图上
        }

        // 分层窗口不一定会收到 WM_PAINT，所以显示和每次 Invalidate 时都直接重画并提交
        protected override void OnInvalidated(InvalidateEventArgs e)
        {
            base.OnInvalidated(e);
            if (IsHandleCreated && Visible) RenderLayer();
        }

        void RenderLayer() { OnPaint(null); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0) return;
            try
            {
                using (var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        PaintContent(g);
                    }
                    PopupLayer.Present(this, bmp);
                }
            }
            catch (Exception ex) { Paths.LogLine("control center layered: " + ex.Message); }
        }

        void PaintContent(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            // 背景随透明度和主题颜色变化，与菜单栏一致；面板本身不画描边
            PopupLayer.DrawBackground(g, fallback, Glass.FallbackBack, ClientSize, S(14));
            try { UpdateThumbs(); } catch { }
            if (!editing)
            {
                DrawTile(g, darkRect, Look.Dark ? "深色模式" : "浅色模式", Look.Dark ? "开" : "关", Look.Dark);
                RectangleF r;
                if (tileRects.TryGetValue("wifi", out r))
                {
                    string sub = wifiBusy ? "切换中…" : wifiState == 1 ? "已打开" : wifiState == 0 ? "已关闭" : "不可用";
                    DrawTile(g, r, "无线局域网", sub, wifiState == 1);
                }
                if (tileRects.TryGetValue("bluetooth", out r))
                {
                    string sub = btBusy ? "切换中…" : btState == 1 ? "已打开" : btState == 0 ? "已关闭" : "不可用";
                    DrawTile(g, r, "蓝牙", sub, btState == 1);
                }
                DrawPlus(g, plusRect);
            }
            else
            {
                using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    Look.DrawText(g, "添加功能", fTitle, new RectangleF(S(16), S(12), S(200), S(26)), sf, Glass.Text);
                var en = Enabled();
                foreach (var er in editRows)
                {
                    using (var path = DockBar.RoundRect(er.Item2, S(10)))
                    using (var br = new SolidBrush(Look.Transparency > 0 ? Color.FromArgb(120, 40, 44, 52) : Color.FromArgb(160, 245, 247, 250)))
                        g.FillPath(br, path);
                    string name = er.Item1 == "wifi" ? "无线局域网" : "蓝牙";
                    using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                        Look.DrawText(g, name, fTitle, new RectangleF(er.Item2.X + S(14), er.Item2.Y, er.Item2.Width - S(100), er.Item2.Height), sf, Glass.Text);
                    bool on = en.Contains(er.Item1);
                    using (var path = DockBar.RoundRect(er.Item3, er.Item3.Height / 2))
                    using (var br = new SolidBrush(on ? Color.FromArgb(200, 90, 94, 104) : Color.FromArgb(235, 10, 132, 255)))
                        g.FillPath(br, path);
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        Look.DrawText(g, on ? "移除" : "添加", fSmall, er.Item3, sf, Color.White);
                }
                using (var path = DockBar.RoundRect(doneRect, doneRect.Height / 2))
                using (var br = new SolidBrush(Color.FromArgb(235, 10, 132, 255)))
                    g.FillPath(br, path);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    Look.DrawText(g, "完成", fSmall, doneRect, sf, Color.White);
            }
            DrawSlider(g, "透明度", Look.Transparency + "%", opacTrack, opacThumb, opacTrack.Y - S(22));
            DrawSlider(g, "音量", ((int)Math.Round(AudioVol.Get() * 100)) + "%", volTrack, volThumb, volTrack.Y - S(22));
            if (hasBright)
                DrawSlider(g, "亮度", ((int)Math.Round(Brightness.Get() * 100)) + "%", brightTrack, brightThumb, brightTrack.Y - S(22));
        }

        void DrawPlus(Graphics g, RectangleF r)
        {
            using (var path = DockBar.RoundRect(r, S(14)))
            {
                Color fill = Look.Transparency > 0 ? Color.FromArgb(180, 40, 44, 52) : Color.FromArgb(230, 245, 247, 250);
                using (var br = new SolidBrush(fill)) g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(140, 255, 255, 255), Math.Max(1f, S(1)))) g.DrawPath(pen, path);
            }
            Color c = Look.Transparency > 0 ? Color.White : Color.FromArgb(28, 28, 32);
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2 - S(6), q = S(11);
            using (var pen = new Pen(c, Math.Max(2f, S(2.6f))))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx - q, cy, cx + q, cy);
                g.DrawLine(pen, cx, cy - q, cx, cy + q);
            }
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                Look.DrawText(g, "添加功能", fVal, new RectangleF(r.X, r.Bottom - S(22), r.Width, S(18)), sf, c);
        }

        void DrawTile(Graphics g, RectangleF r, string title, string sub, bool on)
        {
            using (var path = DockBar.RoundRect(r, S(14)))
            {
                Color fill = on
                    ? Color.FromArgb(230, 10, 132, 255)
                    : (Look.Transparency > 0 ? Color.FromArgb(180, 40, 44, 52) : Color.FromArgb(230, 245, 247, 250));
                using (var br = new SolidBrush(fill)) g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(140, 255, 255, 255), Math.Max(1f, S(1)))) g.DrawPath(pen, path);
            }
            Color titleC = on || Look.Transparency > 0 ? Color.White : Color.FromArgb(28, 28, 32);
            Color subC = on || Look.Transparency > 0
                ? Color.White
                : Color.FromArgb(140, 40, 40, 48);
            using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near })
            {
                Look.DrawText(g, title, fTitle, new RectangleF(r.X + S(12), r.Y + S(12), r.Width - S(20), S(24)), sf, titleC);
                Look.DrawText(g, sub, fSmall, new RectangleF(r.X + S(12), r.Y + S(36), r.Width - S(20), S(20)), sf, subC);
            }
        }

        void DrawSlider(Graphics g, string label, string val, RectangleF track, RectangleF thumb, float labelY)
        {
            using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                Look.DrawText(g, label, fSmall, new RectangleF(track.X, labelY, S(120), S(22)), sf, Glass.Text);
            using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                Look.DrawText(g, val, fVal, new RectangleF(track.Right - S(80), labelY, S(80), S(22)), sf, Glass.DimText);
            float midY = track.Y + track.Height / 2;
            using (var pen = new Pen(Color.FromArgb(100, 255, 255, 255), S(4)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                g.DrawLine(pen, track.X, midY, track.Right, midY);
            }
            using (var pen = new Pen(Glass.Accent, S(4)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                g.DrawLine(pen, track.X, midY, thumb.X + thumb.Width / 2, midY);
            }
            using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, thumb);
            using (var pen = new Pen(Color.FromArgb(80, 0, 0, 0), 1)) g.DrawEllipse(pen, thumb);
        }
    }

    // System master volume via Core Audio (endpoint volume).
    static class AudioVol
    {
        static bool ready;
        static IAudioEndpointVolume vol;

        static void Ensure()
        {
            if (ready) return;
            ready = true;
            try
            {
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice device;
                enumerator.GetDefaultAudioEndpoint(0, 1, out device);
                object o;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                device.Activate(ref iid, 1, IntPtr.Zero, out o);
                vol = (IAudioEndpointVolume)o;
            }
            catch { vol = null; }
        }

        public static float Get()
        {
            Ensure();
            if (vol == null) return 0.5f;
            try { float v; vol.GetMasterVolumeLevelScalar(out v); return Math.Max(0f, Math.Min(1f, v)); }
            catch { return 0.5f; }
        }

        public static void Set(float v)
        {
            Ensure();
            if (vol == null) return;
            try { vol.SetMasterVolumeLevelScalar(Math.Max(0f, Math.Min(1f, v)), Guid.Empty); } catch { }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig] int GetChannelCount(out uint pnChannelCount);
            [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, Guid pguidEventContext);
            [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
            [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        }
    }

    // Display brightness via WMI when the monitor exposes it; otherwise Available=false.
    static class Brightness
    {
        static bool probed;
        static bool available;
        static float cached = 0.7f;

        public static bool Available { get { Ensure(); return available; } }

        static object ConnectWmi()
        {
            Type t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (t == null) return null;
            object loc = Activator.CreateInstance(t);
            return t.InvokeMember("ConnectServer", System.Reflection.BindingFlags.InvokeMethod, null, loc, new object[] { ".", "root\\WMI" });
        }

        static void Ensure()
        {
            if (probed) return;
            probed = true;
            try
            {
                object svc = ConnectWmi();
                if (svc == null) { available = false; return; }
                object res = svc.GetType().InvokeMember("ExecQuery", System.Reflection.BindingFlags.InvokeMethod, null, svc,
                    new object[] { "SELECT CurrentBrightness FROM WmiMonitorBrightness" });
                foreach (object o in (System.Collections.IEnumerable)res)
                {
                    object v = o.GetType().InvokeMember("CurrentBrightness", System.Reflection.BindingFlags.GetProperty, null, o, null);
                    cached = Convert.ToSingle(v) / 100f;
                    available = true;
                    break;
                }
            }
            catch { available = false; }
        }

        public static float Get()
        {
            Ensure();
            if (!available) return cached;
            try
            {
                object svc = ConnectWmi();
                object res = svc.GetType().InvokeMember("ExecQuery", System.Reflection.BindingFlags.InvokeMethod, null, svc,
                    new object[] { "SELECT CurrentBrightness FROM WmiMonitorBrightness" });
                foreach (object o in (System.Collections.IEnumerable)res)
                {
                    object v = o.GetType().InvokeMember("CurrentBrightness", System.Reflection.BindingFlags.GetProperty, null, o, null);
                    cached = Convert.ToSingle(v) / 100f;
                    break;
                }
            }
            catch { }
            return cached;
        }

        public static void Set(float v)
        {
            Ensure();
            if (!available) return;
            cached = Math.Max(0f, Math.Min(1f, v));
            try
            {
                int pct = (int)Math.Round(cached * 100);
                object svc = ConnectWmi();
                object res = svc.GetType().InvokeMember("ExecQuery", System.Reflection.BindingFlags.InvokeMethod, null, svc,
                    new object[] { "SELECT * FROM WmiMonitorBrightnessMethods" });
                foreach (object o in (System.Collections.IEnumerable)res)
                {
                    o.GetType().InvokeMember("WmiSetBrightness", System.Reflection.BindingFlags.InvokeMethod, null, o, new object[] { 1, pct });
                    break;
                }
            }
            catch { }
        }
    }

    static class NetStatus
    {
        public static bool WifiOn
        {
            get
            {
                try
                {
                    foreach (System.Net.NetworkInformation.NetworkInterface n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211
                            && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                            return true;
                    }
                }
                catch { }
                return false;
            }
        }
    }

    static class ThemeToggle
    {
        public static void SetDark(bool dark)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
                {
                    int v = dark ? 0 : 1;
                    k.SetValue("SystemUsesLightTheme", v, RegistryValueKind.DWord);
                    k.SetValue("AppsUseLightTheme", v, RegistryValueKind.DWord);
                }
            }
            catch { }
            Look.Dark = !dark;
            Look.Refresh();
            if (Look.Dark != dark) Look.Dark = dark;
            Look.RaiseChanged();
            try
            {
                IntPtr p = Marshal.StringToHGlobalUni("ImmersiveColorSet");
                IntPtr result;
                N.SendMessageTimeout(new IntPtr(0xffff), 0x001A, IntPtr.Zero, p, 0x0002, 1000, out result);
                Marshal.FreeHGlobal(p);
            }
            catch { }
        }
    }
}
