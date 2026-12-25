using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Windows.Devices.Radios;

namespace MacDesktop
{
    // WiFi 图标下方的下拉栏：Wi-Fi 滑动开关、当前网络（点击展开可连接的网络）、网络和 Internet 设置。
    class WifiPopup : Form
    {
        static WifiPopup current;
        public static bool IsOpen { get { return current != null && !current.IsDisposed && current.Visible; } }
        public static DateTime LastClosed = DateTime.MinValue;
        public static bool IsCurrent(GlassMenu m) { return false; }

        float Dpi;
        Bitmap fallback;
        Font font, small, bold;
        int wifiState;          // 1 开 0 关 -1 无
        bool busy;
        string ssid = "";
        bool expanded;
        bool loading;
        List<WifiNet> nets = new List<WifiNet>();
        bool denied;
        int hover = -1;
        float rowH, sepH, padY, width;
        List<Tuple<string, RectangleF>> rows = new List<Tuple<string, RectangleF>>();
        System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();
        System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();
        bool mouseWasDown;
        DateTime openedAt;
        int anchorCx, anchorTop;

        public static void Toggle(int centerX, int top)
        {
            if (IsOpen) { current.Close(); return; }
            if ((DateTime.Now - LastClosed).TotalMilliseconds < 350) return;
            GlassMenu.CloseCurrent();
            CalendarPopup.CloseCurrent();
            var p = new WifiPopup();
            p.anchorCx = centerX; p.anchorTop = top;
            p.Place();
            current = p;
            p.Show();
        }

        public static void CloseCurrent() { if (current != null && !current.IsDisposed) current.Close(); }

        WifiPopup()
        {
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Text = "Wi-Fi";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            font = new Font("Microsoft YaHei UI", 13.5f * Dpi, GraphicsUnit.Pixel);
            bold = new Font("Microsoft YaHei UI", 13.5f * Dpi, FontStyle.Bold, GraphicsUnit.Pixel);
            small = new Font("Microsoft YaHei UI", 11.5f * Dpi, GraphicsUnit.Pixel);
            rowH = S(30); sepH = S(9); padY = S(6); width = S(270);
            wifiState = Radios.State(RadioKind.WiFi);
            ssid = Radios.CurrentSsid();
            Relayout();
            openedAt = DateTime.Now;
            MouseMove += OnMove;
            MouseLeave += delegate { hover = -1; Invalidate(); };
            MouseUp += OnUp;
            watch.Interval = 120; watch.Tick += WatchOutside; watch.Start();
            refresh.Interval = 1500; refresh.Tick += delegate { if (!busy) { wifiState = Radios.State(RadioKind.WiFi); ssid = Radios.CurrentSsid(); if (expanded && !loading) LoadNets(false); Invalidate(); } }; refresh.Start();
            Look.Changed += OnLook;
            FormClosed += delegate
            {
                watch.Stop(); refresh.Stop();
                Look.Changed -= OnLook;
                if (fallback != null) fallback.Dispose();
                LastClosed = DateTime.Now;
                if (current == this) current = null;
            };
        }

        float S(float v) { return v * Dpi; }

        protected override CreateParams CreateParams
        {
            // 不要 CS_DROPSHADOW（窗口投影）
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x00000008; return cp; } // WS_EX_LAYERED
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            BackColor = Glass.FallbackBack;
            using (var p = DockBar.RoundRect(new RectangleF(0, 0, Width, Height), S(10))) Region = new Region(p);
        }

        // 透明度或主题变化时，面板开着也立即刷新
        void OnLook()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)OnLook); return; }
            Invalidate();
        }

        void Relayout()
        {
            rows.Clear();
            float y = padY;
            rows.Add(Tuple.Create("switch", new RectangleF(0, y, width, S(36)))); y += S(36);
            rows.Add(Tuple.Create("sep", new RectangleF(0, y, width, sepH))); y += sepH;
            rows.Add(Tuple.Create("current", new RectangleF(0, y, width, rowH))); y += rowH;
            if (expanded)
            {
                if (loading) { rows.Add(Tuple.Create("note:正在查找网络…", new RectangleF(0, y, width, rowH))); y += rowH; }
                else
                {
                    if (denied)
                    {
                        rows.Add(Tuple.Create("note:系统定位已关闭，无法扫描附近网络", new RectangleF(0, y, width, S(24)))); y += S(24);
                        rows.Add(Tuple.Create("note:以下为已保存的网络", new RectangleF(0, y, width, S(24)))); y += S(24);
                    }
                    if (nets.Count == 0 && !denied) { rows.Add(Tuple.Create("note:没有找到可连接的网络", new RectangleF(0, y, width, rowH))); y += rowH; }
                    int shown = 0;
                    foreach (var n in nets)
                    {
                        if (shown++ >= 12) break;
                        rows.Add(Tuple.Create("net:" + n.Ssid, new RectangleF(0, y, width, rowH))); y += rowH;
                    }
                }
            }
            rows.Add(Tuple.Create("sep", new RectangleF(0, y, width, sepH))); y += sepH;
            rows.Add(Tuple.Create("settings", new RectangleF(0, y, width, rowH))); y += rowH;
            y += padY;
            var scr = Screen.PrimaryScreen.Bounds;
            int maxH = scr.Bottom - anchorTop - (int)S(8);
            ClientSize = new Size((int)Math.Ceiling(width), (int)Math.Ceiling(Math.Min(y, maxH)));
            if (IsHandleCreated) using (var p = DockBar.RoundRect(new RectangleF(0, 0, Width, Height), S(10))) { var old = Region; Region = new Region(p); if (old != null) old.Dispose(); }
        }

        void Place()
        {
            var scr = Screen.PrimaryScreen.Bounds;
            int x = anchorCx - Width / 2;
            x = Math.Max(scr.Left + 4, Math.Min(scr.Right - Width - 4, x));
            Location = new Point(x, anchorTop);
            var old = fallback;
            fallback = Backdrop.Grab(Bounds, IntPtr.Zero);
            if (old != null) old.Dispose();
        }

        void LoadNets(bool scan)
        {
            loading = nets.Count == 0;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (scan) { WlanScan.RequestScan(); Thread.Sleep(2500); }
                var list = WlanScan.List();
                bool d = WlanScan.Denied;
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((Action)delegate
                    {
                        nets = list; denied = d; loading = false;
                        Relayout(); Place(); Invalidate();
                    });
                }
                catch { }
            });
        }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        void WatchOutside(object s, EventArgs e)
        {
            bool down = (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;
            if ((DateTime.Now - openedAt).TotalMilliseconds < 400) { mouseWasDown = down; return; }
            if (down && !mouseWasDown && !Bounds.Contains(Cursor.Position)) { Close(); return; }
            mouseWasDown = down;
            if ((GetAsyncKeyState(27) & 0x8000) != 0) Close();
        }

        int Hit(Point p)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var k = rows[i].Item1;
                if (k == "sep" || k.StartsWith("note:")) continue;
                if (rows[i].Item2.Contains(p)) return i;
            }
            return -1;
        }

        void OnMove(object s, MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h >= 0 && rows[h].Item1.StartsWith("net:")) { } 
            if (h != hover) { hover = h; Invalidate(); }
        }

        void OnUp(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int i = Hit(e.Location);
            if (i < 0) return;
            string k = rows[i].Item1;
            if (k == "switch")
            {
                if (busy || wifiState < 0) return;
                bool turnOn = wifiState != 1;
                busy = true; Invalidate();
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Radios.Set(RadioKind.WiFi, turnOn);
                    Thread.Sleep(800);
                    int st = Radios.State(RadioKind.WiFi);
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            wifiState = st; busy = false; ssid = Radios.CurrentSsid();
                            if (expanded) LoadNets(true);
                            Invalidate();
                        });
                    }
                    catch { }
                });
                return;
            }
            if (k == "current")
            {
                expanded = !expanded;
                if (expanded) LoadNets(true);
                Relayout(); Place(); Invalidate();
                return;
            }
            if (k == "settings")
            {
                Close();
                try { Process.Start(new ProcessStartInfo("ms-settings:network") { UseShellExecute = true }); } catch { }
                return;
            }
            // 列出的网络只显示，不自动连接
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 背景在 OnPaint 里和内容一起画到位图上
        }

        // 分层窗口不一定会收到 WM_PAINT，所以显示和每次 Invalidate 时都直接重画并提交
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RenderLayer();
        }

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
            catch (Exception ex) { Paths.LogLine("wifi popup layered: " + ex.Message); }
        }

        void PaintContent(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            // 背景随透明度和主题颜色变化，与菜单栏一致；不画边缘描边
            PopupLayer.DrawBackground(g, fallback, Glass.FallbackBack, ClientSize, S(10));
            float padX = S(6);
            for (int i = 0; i < rows.Count; i++)
            {
                string k = rows[i].Item1;
                var r = rows[i].Item2;
                if (k == "sep")
                {
                    using (var pen = new Pen(Glass.Separator, 1)) g.DrawLine(pen, padX + S(8), r.Y + r.Height / 2, width - padX - S(8), r.Y + r.Height / 2);
                    continue;
                }
                bool hot = i == hover;
                if (hot && !k.StartsWith("net:"))
                {
                    using (var p = DockBar.RoundRect(new RectangleF(padX, r.Y + S(1), width - padX * 2, r.Height - S(2)), S(5)))
                    using (var b = new SolidBrush(Glass.Hover)) g.FillPath(b, p);
                }
                Color tc = hot && !k.StartsWith("net:") ? Color.White : Glass.Text;
                if (k == "switch")
                {
                    using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    using (var b = new SolidBrush(tc))
                        g.DrawString("Wi-Fi", bold, b, new RectangleF(padX + S(14), r.Y, S(120), r.Height), sf);
                    string st = busy ? "切换中…" : wifiState == 1 ? "已打开" : wifiState == 0 ? "已关闭" : "不可用";
                    using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    using (var b = new SolidBrush(hot ? Color.White : Glass.DimText))
                        g.DrawString(st, small, b, new RectangleF(0, r.Y, width - padX - S(14) - S(50), r.Height), sf);
                    DrawSwitch(g, new RectangleF(width - padX - S(14) - S(42), r.Y + (r.Height - S(24)) / 2, S(42), S(24)), wifiState == 1);
                }
                else if (k == "current")
                {
                    string t = wifiState != 1 ? "当前网络：Wi-Fi 已关闭" : ssid.Length > 0 ? "当前网络：" + ssid : "当前网络：未连接";
                    using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    using (var b = new SolidBrush(tc))
                        g.DrawString(t, font, b, new RectangleF(padX + S(14), r.Y, width - padX * 2 - S(40), r.Height), sf);
                    // 展开箭头
                    float cx = width - padX - S(22), cy = r.Y + r.Height / 2, q = S(4);
                    using (var pen = new Pen(tc, Math.Max(1.4f, S(1.6f))))
                    {
                        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                        if (expanded) g.DrawLines(pen, new[] { new PointF(cx - q, cy + q / 2), new PointF(cx, cy - q / 2), new PointF(cx + q, cy + q / 2) });
                        else g.DrawLines(pen, new[] { new PointF(cx - q, cy - q / 2), new PointF(cx, cy + q / 2), new PointF(cx + q, cy - q / 2) });
                    }
                }
                else if (k.StartsWith("note:"))
                {
                    using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    using (var b = new SolidBrush(Glass.DimText))
                        g.DrawString(k.Substring(5), small, b, new RectangleF(padX + S(26), r.Y, width - padX * 2 - S(30), r.Height), sf);
                }
                else if (k.StartsWith("net:"))
                {
                    string name = k.Substring(4);
                    WifiNet n = nets.Find(x => x.Ssid == name);
                    bool conn = n != null && n.Connected;
                    if (conn)
                    {
                        using (var pen = new Pen(hot ? Color.White : Glass.Accent, Math.Max(1.6f, S(1.8f))))
                        {
                            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                            float cx = padX + S(12), cy = r.Y + r.Height / 2;
                            g.DrawLines(pen, new[] { new PointF(cx, cy), new PointF(cx + S(3.5f), cy + S(4)), new PointF(cx + S(10), cy - S(4.5f)) });
                        }
                    }
                    using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    using (var b = new SolidBrush(Glass.Text))
                        g.DrawString(name, font, b, new RectangleF(padX + S(26), r.Y, width - padX * 2 - S(70), r.Height), sf);
                    if (n != null && n.Signal >= 0)
                    {
                        // 信号格
                        float bx = width - padX - S(34), by = r.Y + r.Height / 2 + S(6);
                        int bars = n.Signal >= 75 ? 4 : n.Signal >= 50 ? 3 : n.Signal >= 25 ? 2 : 1;
                        for (int q = 0; q < 4; q++)
                        {
                            float bh = S(3) + q * S(3);
                            using (var b = new SolidBrush(q < bars ? Glass.Text : Color.FromArgb(70, Glass.Text)))
                                g.FillRectangle(b, bx + q * S(6), by - bh, S(4), bh);
                        }
                    }
                    else if (n != null && n.Saved)
                    {
                        using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                        using (var b = new SolidBrush(Glass.DimText))
                            g.DrawString(conn ? "已连接" : "已保存", small, b, new RectangleF(0, r.Y, width - padX - S(12), r.Height), sf);
                    }
                }
                else if (k == "settings")
                {
                    using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    using (var b = new SolidBrush(tc))
                        g.DrawString("网络和 Internet 设置…", font, b, new RectangleF(padX + S(14), r.Y, width - padX * 2 - S(20), r.Height), sf);
                }
            }
        }

        void DrawSwitch(Graphics g, RectangleF r, bool on)
        {
            using (var p = DockBar.RoundRect(r, r.Height / 2))
            using (var b = new SolidBrush(on ? Color.FromArgb(255, 52, 199, 89) : Color.FromArgb(110, 140, 140, 150)))
                g.FillPath(b, p);
            float d = r.Height - S(4);
            float x = on ? r.Right - d - S(2) : r.X + S(2);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, r.Y + S(2), d, d);
        }
    }

    // Wi-Fi 下拉和控制中心共用：把面板内容画到带透明通道的位图上，再用 UpdateLayeredWindow 显示，
    // 这样背景可以随透明度设置一直变透（直到完全透明），圆角边缘也不会有窗口投影。
    static class PopupLayer
    {
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref N.POINT dst, ref N.SIZE size, IntPtr srcDc, ref N.POINT src, uint key, ref N.BLENDFUNCTION blend, uint flags);

        // 背景：先铺模糊的背后画面，再叠主题颜色，两者的不透明度都按 Look.BgAlpha（与菜单栏一致，100% 时为 0）
        public static void DrawBackground(Graphics g, Bitmap backdrop, Color fallback, Size size, float radius)
        {
            int a = Look.BgAlpha;
            var rect = new Rectangle(0, 0, size.Width, size.Height);
            using (var path = DockBar.RoundRect(new RectangleF(0, 0, size.Width, size.Height), radius))
            {
                var oldClip = g.Clip;
                g.SetClip(path);
                if (a > 0)
                {
                    if (backdrop != null)
                    {
                        if (a >= 255) g.DrawImage(backdrop, rect);
                        else
                        {
                            var cm = new System.Drawing.Imaging.ColorMatrix();
                            cm.Matrix33 = a / 255f;
                            using (var ia = new System.Drawing.Imaging.ImageAttributes())
                            {
                                ia.SetColorMatrix(cm, System.Drawing.Imaging.ColorMatrixFlag.Default, System.Drawing.Imaging.ColorAdjustType.Bitmap);
                                g.DrawImage(backdrop, rect, 0, 0, backdrop.Width, backdrop.Height, GraphicsUnit.Pixel, ia);
                            }
                        }
                    }
                    else
                    {
                        using (var b = new SolidBrush(Color.FromArgb(a, fallback))) g.FillRectangle(b, rect);
                    }
                    Color tint = Look.Dark ? Color.FromArgb(a, 24, 26, 34) : Color.FromArgb(a, 240, 241, 245);
                    using (var b = new SolidBrush(tint)) g.FillRectangle(b, rect);
                }
                g.Clip = oldClip;
            }
        }

        static IntPtr CreatePArgbHbitmap(Bitmap bmp)
        {
            var bi = new N.BITMAPINFO();
            bi.bmiHeader.biSize = Marshal.SizeOf(typeof(N.BITMAPINFOHEADER));
            bi.bmiHeader.biWidth = bmp.Width;
            bi.bmiHeader.biHeight = -bmp.Height;
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = 0;
            IntPtr bits;
            IntPtr hbmp = N.CreateDIBSection(IntPtr.Zero, ref bi, 0, out bits, IntPtr.Zero, 0);
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            for (int y = 0; y < bmp.Height; y++)
            {
                var srcRow = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                var dstRow = new IntPtr(bits.ToInt64() + (long)y * bmp.Width * 4);
                N.CopyMemory(dstRow, srcRow, bmp.Width * 4);
            }
            bmp.UnlockBits(data);
            return hbmp;
        }

        public static void Present(Form f, Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            IntPtr hbmp = CreatePArgbHbitmap(bmp);
            IntPtr old = SelectObject(mem, hbmp);
            var dst = new N.POINT(f.Left, f.Top);
            var size = new N.SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new N.POINT(0, 0);
            var blend = new N.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(f.Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
            SelectObject(mem, old);
            DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
