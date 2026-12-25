
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using Windows.Networking.Connectivity;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDesktop
{
    class MenuBar : Form
    {
        float Dpi;
        public int BarHeight;
        Font font, bold;
        List<Tuple<string, Rectangle>> menus = new List<Tuple<string, Rectangle>>();
        string activeApp = ""; // 当前所用软件；没有开启软件时为空，不默认成文件资源管理器
        AppTip tip;
                        IntPtr lastForeign = IntPtr.Zero;
        Timer timer = new Timer();
        int hotIndex = -1;
        string clock = "";
        Rectangle batteryRect;
        int battery = -1;
        bool charging;
        Rectangle clockRect;
        Rectangle wifiRect;
        int wifi = -1; // -1 没有无线网卡, 0 未连接, 1 已连接
        string wifiName = "";

        public MenuBar()
        {
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            BarHeight = (int)Math.Round(30 * Dpi);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Text = "菜单栏";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            var scr = Screen.PrimaryScreen.Bounds;
            Bounds = new Rectangle(scr.Left, scr.Top, scr.Width, BarHeight);
            font = new Font("Microsoft YaHei UI", 13.5f * Dpi, GraphicsUnit.Pixel);
            bold = new Font("Microsoft YaHei UI", 13.5f * Dpi, FontStyle.Bold, GraphicsUnit.Pixel);
            MouseMove += delegate(object s, MouseEventArgs e) { int h = Hit(ToPaint(e.Location)); if (h != hotIndex) { hotIndex = h; Invalidate(); UpdateTip(); } };
            MouseLeave += delegate { hotIndex = -1; Invalidate(); UpdateTip(); };
            MouseDown += OnDown;
            timer.Interval = 1000;
            timer.Tick += delegate { UpdateState(); };
            timer.Start();
            UpdateState();
            Look.Changed += OnLookChanged;
        }

        void OnLookChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)OnLookChanged); return; }
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x001A) Look.Refresh(); // WM_SETTINGCHANGE (theme change broadcasts "ImmersiveColorSet")
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        float S(float v) { return v * Dpi; }

        float ClientScale()
        {
            float scale = 1f;
            try { uint d = N.GetDpiForSystem(); if (d >= 96) scale = d / 96f; } catch { }
            if (scale < 1.05f && Width >= 2000) scale = 2f;
            return scale < 1.05f ? 1f : scale;
        }

        Point ToPaint(Point p)
        {
            float sc = ClientScale();
            if (sc <= 1.05f) return p;
            return new Point((int)Math.Round(p.X / sc), (int)Math.Round(p.Y / sc));
        }

        void UpdateState()
        {
            UpdateActiveApp();
            UpdateTip();
            try
            {
                var now = DateTime.Now;
                string[] wd = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
                clock = wd[(int)now.DayOfWeek] + " " + now.Month + "月" + now.Day + "日  " + now.ToString("HH:mm");
            }
            catch { clock = DateTime.Now.ToString("HH:mm"); }
            try
            {
                var ps = SystemInformation.PowerStatus;
                battery = ps.BatteryLifePercent >= 0 && ps.BatteryLifePercent <= 1 && ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery ? (int)Math.Round(ps.BatteryLifePercent * 100) : -1;
                charging = ps.PowerLineStatus == PowerLineStatus.Online
                    || (ps.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0;
            }
            catch { battery = -1; }
            ReadWifi();
            Invalidate();
        }

        // -1 = 没有无线网卡, 0 = 有网卡但未连接, 1 = 已连接。只读本机网卡状态，不需要定位权限。
        void ReadWifi()
        {
            try
            {
                int st = -1; string nm = "";
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;
                    string d = ni.Description ?? "";
                    if (d.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) >= 0 || d.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 || d.IndexOf("Hosted", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (st < 0) st = 0;
                    if (ni.OperationalStatus == OperationalStatus.Up) { st = 1; nm = ni.Name; break; }
                }
                wifi = st; wifiName = nm;
            }
            catch { wifi = -1; }
        }

        static bool IsDesktopShell(IntPtr h)
        {
            string c = WinEnum.Cls(h);
            return c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd";
        }

        static string NameOfWindow(AppWindow w)
        {
            string exe = w.Exe ?? "";
            string name = exe.Length > 0 ? Shortcut.DisplayName(exe) : w.Title;
            if (exe.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase)) name = "文件资源管理器";
            return name ?? "";
        }

        // 当前所用软件 = 前台的软件窗口；前台是桌面时视为没有在用软件；
        // 前台是本桌面栏自己的窗口（菜单、提示等）时，沿用上一个软件，但它已关闭就清空。
        // 只统计真正打开的软件窗口，桌面本身（explorer 的桌面）不算文件资源管理器。
        void UpdateActiveApp()
        {
            try
            {
                var wins = WinEnum.List(Program.SelfPid);
                IntPtr fg = N.GetForegroundWindow();
                uint pid = 0;
                if (fg != IntPtr.Zero) N.GetWindowThreadProcessId(fg, out pid);
                AppWindow cur = null;
                if (fg != IntPtr.Zero && pid != Program.SelfPid && !IsDesktopShell(fg))
                {
                    foreach (var w in wins) if (w.Hwnd == fg) { cur = w; break; }
                    if (cur == null)
                    {
                        // 前台可能是该软件的对话框：按进程找它的主窗口
                        foreach (var w in wins) if (w.Pid == pid) { cur = w; break; }
                    }
                }
                if (cur != null) lastForeign = cur.Hwnd;
                else if (fg != IntPtr.Zero && pid != Program.SelfPid) lastForeign = IntPtr.Zero; // 桌面或非软件窗口在前台
                AppWindow act = null;
                if (lastForeign != IntPtr.Zero)
                    foreach (var w in wins) if (w.Hwnd == lastForeign) { act = w; break; }
                if (act == null) lastForeign = IntPtr.Zero;
                activeApp = act != null ? NameOfWindow(act) : "";
            }
            catch { }
        }

        void UpdateTip()
        {
            // 当前软件名改为在主图标右边常驻显示，不再用悬停提示
            if (tip != null && tip.Visible) tip.Hide();
            return;
            bool show = hotIndex == 0 && activeApp.Length > 0 && GlassMenu.Current == null;
            if (!show) { if (tip != null && tip.Visible) tip.Hide(); return; }
            if (menus.Count == 0) return;
            if (tip == null || tip.IsDisposed) tip = new AppTip();
            var mr = menus[0].Item2;
            float sc = ClientScale();
            int cx = PointToScreen(new Point((int)Math.Round((mr.Left + mr.Width / 2f) * sc), 0)).X;
            tip.ShowText(activeApp, cx, Bottom + (int)Math.Round(S(6)));
        }

        int Hit(Point p)
        {
            for (int i = 0; i < menus.Count; i++) if (menus[i].Item2.Contains(p)) return i;
            return -1;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            try
            {
                using (var bmp = Wallpaper.Slice(Bounds))
                    if (bmp != null) { e.Graphics.DrawImage(bmp, 0, 0); using (var br = new SolidBrush(Look.BarTint)) e.Graphics.FillRectangle(br, ClientRectangle); return; }
            }
            catch { }
            e.Graphics.Clear(Color.FromArgb(255, Look.BarTint));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            menus.Clear();
            float x = S(14);
            // original mark: a rounded square with a four-point sparkle, not any vendor logo
            float ms = S(16);
            var mark = new RectangleF(x, (Height - ms) / 2f, ms, ms);
            menus.Add(Tuple.Create("◆", Rectangle.Round(new RectangleF(mark.X - S(6), 0, mark.Width + S(12), Height))));
            if (hotIndex == 0) using (var b = new SolidBrush((Look.Dark ? Color.FromArgb(50, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0)))) using (var p = DockBar.RoundRect(RectangleF.Inflate(menus[0].Item2, -S(2), -S(4)), S(5))) g.FillPath(b, p);
            using (var path = DockBar.RoundRect(mark, S(4.5f)))
            using (var br = new LinearGradientBrush(mark, Color.FromArgb(245, 245, 250), Color.FromArgb(190, 196, 210), 90f))
            {
                g.FillPath(br, path);
                if (!Look.Dark) using (var pen = new Pen(Color.FromArgb(150, 60, 64, 80), Math.Max(1f, S(1)))) g.DrawPath(pen, path);
            }
            using (var br = new SolidBrush(Color.FromArgb(40, 44, 60)))
            {
                float cx = mark.X + ms / 2, cy = mark.Y + ms / 2, a = ms * 0.36f, b2 = ms * 0.11f;
                var pts = new[] { new PointF(cx, cy - a), new PointF(cx + b2, cy - b2), new PointF(cx + a, cy), new PointF(cx + b2, cy + b2), new PointF(cx, cy + a), new PointF(cx - b2, cy + b2), new PointF(cx - a, cy), new PointF(cx - b2, cy - b2) };
                g.FillPolygon(br, pts);
            }
            x = mark.Right + S(12);
            // 主功能图标右边常驻显示当前在用的软件名；前台是桌面、没有在用软件时不显示
            if (!string.IsNullOrEmpty(activeApp))
            {
                var nsz = g.MeasureString(activeApp, bold);
                using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                    Look.DrawText(g, activeApp, bold, new RectangleF(x, 0, nsz.Width + S(8), Height), sf, Look.Fg);
                x += nsz.Width + S(16);
            }
            string[] names = { }; // 当前软件名、文件、编辑、显示、窗口、帮助 已按用户要求删除，左侧只留自绘图标
            for (int i = 0; i < names.Length; i++)
            {
                var f = i == 0 ? bold : font;
                var sz = g.MeasureString(names[i], f);
                var r = new RectangleF(x - S(8), 0, sz.Width + S(16), Height);
                menus.Add(Tuple.Create(names[i], Rectangle.Round(r)));
                if (hotIndex == i + 1) using (var b = new SolidBrush((Look.Dark ? Color.FromArgb(50, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0)))) using (var p = DockBar.RoundRect(RectangleF.Inflate(r, -S(2), -S(4)), S(5))) g.FillPath(b, p);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    Look.DrawText(g, names[i], f, r, sf, Look.Fg);
                x += sz.Width + S(18);
            }
            // right side: battery and clock — fixed right alignment
            string clockText = string.IsNullOrEmpty(clock) ? DateTime.Now.ToString("HH:mm") : clock;
            SizeF csz = g.MeasureString(clockText, font);
            // Cap measured width so a bad MeasureString cannot push the clock into the menus.
            float clockW = Math.Min(csz.Width, S(220));
            float rightPad = S(14);
            float barW = Width; // paint coordinates are physical pixels
            float rx = barW - rightPad - clockW;
            clockRect = new Rectangle((int)(rx - S(8)), 0, (int)(clockW + S(16)), Height);
            Color ink = Look.Fg; // 与菜单栏文字同一颜色规则（有透明度或深色时为白）
            using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var br = new SolidBrush(ink))
                g.DrawString(clockText, font, br, new RectangleF(rx - S(4), 0, clockW + S(8), Height), sf);

            int batShow = battery;
            if (batShow < 0)
            {
                try
                {
                    var ps2 = SystemInformation.PowerStatus;
                    if (ps2.BatteryLifePercent >= 0 && ps2.BatteryLifePercent <= 1 && ps2.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery)
                        batShow = (int)Math.Round(ps2.BatteryLifePercent * 100);
                }
                catch { }
            }
            if (batShow >= 0)
            {
                bool isCharging = charging;
                try
                {
                    var ps3 = SystemInformation.PowerStatus;
                    isCharging = ps3.PowerLineStatus == PowerLineStatus.Online || (ps3.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0;
                }
                catch { }
                string bt = batShow.ToString() + "%";
                SizeF bsz = g.MeasureString(bt, font);
                float bw = S(24), bh = S(11);
                float gap = S(10);
                float block = bsz.Width + gap + bw + S(8) + (isCharging ? S(14) : 0);
                float bx = rx - gap - bw - (isCharging ? S(14) : 0);
                float by = (Height - bh) / 2f;
                float percentX = bx - gap - bsz.Width;
                batteryRect = new Rectangle((int)(percentX - S(4)), 0, (int)(rx - percentX), Height);
                using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                using (var br = new SolidBrush(ink))
                    g.DrawString(bt, font, br, new RectangleF(percentX, 0, bsz.Width + S(4), Height), sf);
                if (isCharging)
                {
                    float lx = bx - S(10), ly = Height / 2f;
                    using (var b = new SolidBrush(ink))
                    {
                        PointF[] bolt = {
                            new PointF(lx + S(3.5f), ly - S(7)),
                            new PointF(lx - S(1), ly - S(0.2f)),
                            new PointF(lx + S(2.5f), ly - S(0.2f)),
                            new PointF(lx - S(3.5f), ly + S(7)),
                            new PointF(lx + S(1), ly + S(0.2f)),
                            new PointF(lx - S(2.5f), ly + S(0.2f))
                        };
                        g.FillPolygon(b, bolt);
                    }
                }
                using (var pen = new Pen(ink, Math.Max(1f, S(1.2f))))
                using (var pathBat = DockBar.RoundRect(new RectangleF(bx, by, bw, bh), S(3)))
                    g.DrawPath(pen, pathBat);
                using (var b = new SolidBrush(ink)) g.FillRectangle(b, bx + bw + S(1), by + bh * 0.28f, S(2.2f), bh * 0.44f);
                float fillAmt = Math.Max(S(1), (bw - S(4)) * batShow / 100f);
                using (var b = new SolidBrush(isCharging ? Color.FromArgb(80, 220, 120) : ink))
                    g.FillRectangle(b, bx + S(2), by + S(2), fillAmt, bh - S(4));
            }
            // WiFi 状态图标：放在电池（没有电池时是时钟）左边
            {
                float anchor = batShow >= 0 ? batteryRect.Left : rx;
                float iw = S(18), ih = S(14);
                float ix = anchor - S(14) - iw;
                float iy = (Height - ih) / 2f + S(1);
                wifiRect = new Rectangle((int)(ix - S(7)), 0, (int)(iw + S(14)), Height);
                DrawWifi(g, ix, iy, iw, ih, ink, wifi);
            }
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(Paths.DataDir, "menubar-debug.txt"), "clock=" + clockText + " csz=" + csz.Width.ToString("0.0") + " rx=" + rx.ToString("0.0") + " W=" + Width + " barW=" + barW + " bat=" + batShow + " chg=" + charging + " tr=" + Look.Transparency + " wifi=" + wifi + " wifiRect=" + wifiRect); } catch { }
        }

        void DrawWifi(Graphics g, float x, float y, float w, float h, Color c, int state)
        {
            float cx = x + w / 2f, cy = y + h - S(1.5f);
            float pw = Math.Max(1.2f, S(1.7f));
            Color col = state == 1 ? c : Color.FromArgb(state < 0 ? 110 : 150, c);
            using (var pen = new Pen(col, pw))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                for (int k = 1; k <= 3; k++)
                {
                    float r = S(3.4f) * k;
                    g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, 222f, 96f);
                }
            }
            using (var b = new SolidBrush(col))
            {
                float d = S(3.2f);
                g.FillEllipse(b, cx - d / 2f, cy - d / 2f - S(0.3f), d, d);
            }
            if (state != 1)
            {
                // 未连接：一条斜线；没有无线网卡：一个叉
                using (var pen = new Pen(c, pw))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    if (state == 0) g.DrawLine(pen, x - S(1), y + h + S(1), x + w + S(1), y - S(2));
                    else
                    {
                        float q = S(3.5f);
                        g.DrawLine(pen, cx - q, cy - q - S(1), cx + q, cy + q - S(1));
                        g.DrawLine(pen, cx + q, cy - q - S(1), cx - q, cy + q - S(1));
                    }
                }
            }
        }

        static string WifiSsid()
        {
            try
            {
                var p = NetworkInformation.GetInternetConnectionProfile();
                if (p != null && p.IsWlanConnectionProfile) return p.ProfileName ?? "";
                foreach (var c in NetworkInformation.GetConnectionProfiles())
                    if (c.IsWlanConnectionProfile && c.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None) return c.ProfileName ?? "";
            }
            catch { }
            return "";
        }

        // 在 WiFi 图标正下方展开的下拉栏（不再调用系统从底部弹出的网络面板）
        void ToggleWifiMenu()
        {
            // wifiRect 已经是物理像素（和 clockRect 一样），不能再乘缩放，否则会被推到屏幕右边
            var wr = RectangleToScreen(wifiRect);
            int cx = wr.Left + wr.Width / 2;
            WifiPopup.Toggle(cx, Bottom + (int)Math.Round(S(6)));
        }

        void OnDown(object s, MouseEventArgs e)
        {
            try {
                var pp = ToPaint(e.Location);
                System.IO.File.WriteAllText(System.IO.Path.Combine(Paths.DataDir, "click-debug.txt"),
                    "e="+e.Location+" paint="+pp+" clock="+clockRect+" W="+Width+" H="+Height+" sc="+ClientScale()+" btn="+e.Button);
            } catch { }
            if (e.Button == MouseButtons.Right)
            {
                CalendarPopup.CloseCurrent(); WifiPopup.CloseCurrent();
                var items = new List<GlassItem>();
                items.Add(new GlassItem { IsSlider = true });
                items.Add(new GlassItem { Text = "开机启动", IsToggle = true, Checked = AutoStart.IsEnabled, Click = delegate { AutoStart.Set(!AutoStart.IsEnabled()); } });
                items.Add(new GlassItem { Text = Look.DockHidden ? "显示程序坞" : "隐藏程序坞", Click = delegate { if (Program.DockPanel != null) Program.DockPanel.SetHidden(!Look.DockHidden); } });
                items.Add(GI("程序坞图标大小…", delegate { DockSizePanel.ShowPanel(); }));
                items.Add(new GlassItem { Separator = true });
                items.Add(GI("添加应用到程序坞…", delegate { Program.DockPanel.AddAppsDialog(); }));
                items.Add(new GlassItem { Separator = true });
                items.Add(GI("退出桌面栏（恢复任务栏）", delegate { Program.Quit(); }));
                var sp = PointToScreen(e.Location);
                GlassMenu.ShowMenu(items, sp, false, false);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            // clock / date: toggle the calendar drop-down
            if (clockRect.Contains(e.Location))
            {
                GlassMenu.CloseCurrent();
                WifiPopup.CloseCurrent();
                CalendarPopup.Toggle(RectangleToScreen(clockRect), Bottom);
                return;
            }
            if (wifiRect.Width > 0 && (wifiRect.Contains(e.Location) || wifiRect.Contains(ToPaint(e.Location))))
            {
                CalendarPopup.CloseCurrent();
                GlassMenu.CloseCurrent();
                ToggleWifiMenu();
                return;
            }
            CalendarPopup.CloseCurrent(); WifiPopup.CloseCurrent();
            Point pt = ToPaint(e.Location);
            int i = Hit(pt);
            if (i < 0) { GlassMenu.CloseCurrent(); return; }
            var r = menus[i].Item2;
            var list = new List<GlassItem>();
            switch (i)
            {
                case 0: BuildSystem(list); break;
                case 1: BuildApp(list); break;
            }
            float sc2 = ClientScale();
            var at = PointToScreen(new Point((int)Math.Round(r.Left * sc2), (int)Math.Round((Height / sc2 + S(4)) * sc2)));
            GlassMenu.ShowMenu(list, at, false, false);
        }

        static GlassItem GI(string text, Action act, string shortcut = "")
        {
            return new GlassItem { Text = text, Click = act, Shortcut = shortcut };
        }

        void BuildSystem(List<GlassItem> popup)
        {
            popup.Add(GI("关于本桌面", ShowAbout));
            popup.Add(new GlassItem { Separator = true });
            popup.Add(GI("系统设置", delegate { Launch("ms-settings:"); }));
            popup.Add(GI("微软商店", delegate { Launch("ms-windows-store:"); }));
            popup.Add(GI("添加应用到程序坞…", delegate { Program.DockPanel.AddAppsDialog(); }));
            popup.Add(new GlassItem { IsSlider = true });
            popup.Add(new GlassItem { Text = "开机启动", IsToggle = true, Checked = AutoStart.IsEnabled, Click = delegate { AutoStart.Set(!AutoStart.IsEnabled()); } });
            popup.Add(new GlassItem { Text = Look.DockHidden ? "显示程序坞" : "隐藏程序坞", Click = delegate { if (Program.DockPanel != null) Program.DockPanel.SetHidden(!Look.DockHidden); } });
            popup.Add(GI("程序坞图标大小…", delegate { DockSizePanel.ShowPanel(); }));
            popup.Add(new GlassItem { Separator = true });
            popup.Add(GI("睡眠", delegate { Application.SetSuspendState(PowerState.Suspend, false, false); }));
            popup.Add(GI("重新启动…", delegate { if (MessageBox.Show("要重新启动电脑吗？请先保存工作。", "重新启动", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK) Process.Start("shutdown", "/r /t 0"); }));
            popup.Add(GI("关机…", delegate { if (MessageBox.Show("要关机吗？请先保存工作。", "关机", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK) Process.Start("shutdown", "/s /t 0"); }));
            popup.Add(new GlassItem { Separator = true });
            popup.Add(GI("退出桌面栏（恢复任务栏）", delegate { Program.Quit(); }));
        }

        void BuildApp(List<GlassItem> popup)
        {
            popup.Add(GI("关于 " + activeApp, ShowAbout));
            popup.Add(new GlassItem { Separator = true });
            popup.Add(GI("隐藏 " + activeApp, delegate { if (lastForeign != IntPtr.Zero) N.ShowWindow(lastForeign, 6); }, ""));
            popup.Add(new GlassItem { Separator = true });
            popup.Add(GI("退出 " + activeApp, delegate { if (lastForeign != IntPtr.Zero) N.PostMessage(lastForeign, N.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }));
        }

        static void Launch(string what)
        {
            try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(ex.Message, "菜单栏"); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
        void ShowAbout()
        {
            MessageBox.Show(
                "MacBook 风格桌面 1.1.0（无声音）\r\n\r\n" +
                "· 顶部菜单栏：左侧标记菜单可打开设置、添加应用、退出桌面栏。\r\n" +
                "· 程序坞添加应用：把桌面或开始菜单里的快捷方式拖到程序坞上，或右键程序坞选「添加应用…」。\r\n" +
                "· 调整顺序：左右拖动图标。移除：把图标向上拖出程序坞，或右键「从程序坞中移除」。\r\n" +
                "· 窗口缩小后会收进该软件在程序坞中的图标（右上角数字是缩小的窗口数）。鼠标停在图标上或点一下图标，缩小的窗口会向上展开，点其中一张即可还原。\r\n" +
                "· 程序坞没有音乐播放器，最右边也没有附加按钮。\r\n\r\n" +
                "退出：右键程序坞或点左上角标记菜单，选「退出桌面栏（恢复任务栏）」。",
                "关于本桌面", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    // 鼠标停在菜单栏左侧自绘图标上时，在图标下方显示当前所用软件名的提示标签（纯白文字，无底色，与程序坞名称提示一致）
    class AppTip : Form
    {
        float Dpi;
        string text = "";
        Font font;

        public AppTip()
        {
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Text = "提示";
            font = new Font("Microsoft YaHei UI", 13f * Dpi, GraphicsUnit.Pixel);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000 | 0x20 | 0x00080000; return cp; } // noactivate, transparent, layered
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public void ShowText(string t, int centerX, int top)
        {
            if (Visible && t == text && Top == top) return;
            text = t;
            SizeF sz;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) sz = g.MeasureString(t, font);
            int w = (int)Math.Ceiling(sz.Width + 12 * Dpi), h = (int)Math.Ceiling(sz.Height + 6 * Dpi);
            var scr = Screen.PrimaryScreen.Bounds;
            int x = Math.Max(scr.Left + 4, Math.Min(scr.Right - w - 4, centerX - w / 2));
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    Look.DrawText(g, t, font, new RectangleF(0, 0, w, h), sf, Color.White);
            }
            SetLayered(bmp, new Point(x, top));
            bmp.Dispose();
            if (!Visible) Show();
            N.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }

        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }
        [StructLayout(LayoutKind.Sequential)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        void SetLayered(Bitmap bmp, Point at)
        {
            if (!IsHandleCreated) { var hh = Handle; }
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(memDc, hBmp);
            var dst = new POINT(at.X, at.Y);
            var src = new POINT(0, 0);
            var size = new SIZE(bmp.Width, bmp.Height);
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            SelectObject(memDc, old);
            DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    }
}
