using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDesktop
{
    // Follows the Windows "system" (taskbar / Start) light/dark setting, and holds the
    // background transparency of the menu bar and the dock.
    static class Look
    {
        public const int MaxTransparency = 100;    // 100% = fully transparent background
        public const int DefaultTransparency = 41; // same as the original dock background (alpha 150/255)
        public static bool Dark;
        public static int Transparency = DefaultTransparency;
        public static int DockIconSize = 52;   // logical px, 36..72
        public static bool DockHidden = false;
        public static event Action Changed;

        public static Color Fg { get { return Transparency > 0 ? Color.White : (Dark ? Color.White : Color.FromArgb(28, 28, 32)); } }
        public static Color Halo { get { return Dark ? Color.FromArgb(190, 0, 0, 0) : Color.FromArgb(200, 255, 255, 255); } }

        public static int BgAlpha
        {
            get { return (int)Math.Round(255.0 * (100 - Transparency) / 100.0); }
        }

        public static Color BarTint
        {
            get { return Dark ? Color.FromArgb(BgAlpha, 24, 26, 34) : Color.FromArgb(BgAlpha, 240, 241, 245); }
        }

        public static Color DockTint
        {
            get {
                int a = Math.Max(38, BgAlpha);
                return Dark ? Color.FromArgb(a, 34, 36, 44) : Color.FromArgb(a, 236, 238, 242);
            }
        }

        public static Color PanelTint(int alpha)
        {
            return Dark ? Color.FromArgb(alpha, 38, 40, 48) : Color.FromArgb(alpha, 246, 246, 248);
        }

        // Reads SystemUsesLightTheme (Windows 模式 > 选择模式 is not this one; this is the
        // "Windows 默认" / taskbar setting). Falls back to AppsUseLightTheme, then light.
        public static bool ReadSystemDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("SystemUsesLightTheme");
                        if (v == null) v = k.GetValue("AppsUseLightTheme");
                        if (v is int) return (int)v == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void Init()
        {
            Dark = ReadSystemDark();
        }

        // Called periodically and on WM_SETTINGCHANGE; repaints only when the value changed.
        public static void Refresh()
        {
            bool d = ReadSystemDark();
            if (d == Dark) return;
            Dark = d;
            Paths.LogLine("theme -> " + (d ? "dark" : "light"));
            Raise();
        }

        public static void SetTransparency(int t, bool save)
        {
            t = Math.Max(0, Math.Min(MaxTransparency, t));
            if (t != Transparency)
            {
                Transparency = t;
                Raise();
            }
            if (save) Program.SaveSettings();
        }

        static void Raise()
        {
            var h = Changed;
            if (h != null) h();
        }

        public static void RaiseChanged() { Raise(); }

        // Plain text without outline or shadow.
        public static void DrawText(Graphics g, string text, Font f, RectangleF r, StringFormat sf, Color color)
        {
            var old = g.TextRenderingHint;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            using (var br = new SolidBrush(color)) g.DrawString(text, f, br, r, sf);
            g.TextRenderingHint = old;
        }
    }

    // Small panel with a slider, opened from the dock or menu bar right-click menu.
    class OpacityPanel : Form
    {
        static OpacityPanel current;
        TrackBar bar;
        Label value;
        float Dpi = 1f;

        public static void ShowPanel()
        {
            if (current != null && !current.IsDisposed) { current.Sync(); current.Activate(); return; }
            current = new OpacityPanel();
            current.Show();
            current.Activate();
        }

        OpacityPanel()
        {
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            Text = "调节透明度";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(S(360), S(150));
            Font = new Font("Microsoft YaHei UI", 9.5f);
            BackColor = Look.Dark ? Color.FromArgb(40, 42, 50) : Color.FromArgb(246, 246, 248);
            ForeColor = Look.Fg;

            var title = new Label { Text = "菜单栏和程序坞的背景透明度", AutoSize = true, Location = new Point(S(16), S(12)) };
            Controls.Add(title);

            bar = new TrackBar { Minimum = 0, Maximum = Look.MaxTransparency, TickFrequency = 10, SmallChange = 1, LargeChange = 10 };
            bar.SetBounds(S(10), S(40), S(270), S(45));
            bar.Value = Look.Transparency;
            bar.ValueChanged += delegate { Look.SetTransparency(bar.Value, false); UpdateValue(); };
            bar.MouseUp += delegate { Program.SaveSettings(); };
            bar.KeyUp += delegate { Program.SaveSettings(); };
            Controls.Add(bar);

            value = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
            value.SetBounds(S(285), S(46), S(70), S(26));
            Controls.Add(value);

            var hint = new Label { Text = "0% 不透明，" + Look.MaxTransparency + "% 最透明。拖动时立即生效。", AutoSize = true, Location = new Point(S(16), S(88)) };
            Controls.Add(hint);

            var reset = new Button { Text = "恢复默认" };
            reset.SetBounds(S(150), S(112), S(90), S(30));
            reset.Click += delegate { Look.SetTransparency(Look.DefaultTransparency, true); Sync(); };
            Controls.Add(reset);
            var close = new Button { Text = "完成" };
            close.SetBounds(S(250), S(112), S(90), S(30));
            close.Click += delegate { Close(); };
            Controls.Add(close);

            var scr = Screen.PrimaryScreen.Bounds;
            Location = new Point(scr.Left + (scr.Width - Width) / 2, scr.Bottom - Height - S(130));
            FormClosed += delegate { Program.SaveSettings(); current = null; };
            UpdateValue();
        }

        int S(float v) { return (int)Math.Round(v * Dpi); }

        void UpdateValue() { value.Text = Look.Transparency + "%"; }

        void Sync() { bar.Value = Look.Transparency; UpdateValue(); }
    }
    // Small panel to adjust dock icon size.
    class DockSizePanel : Form
    {
        static DockSizePanel current;
        TrackBar bar;
        Label value;
        float Dpi = 1f;

        public static void ShowPanel()
        {
            if (current != null && !current.IsDisposed) { current.Activate(); return; }
            current = new DockSizePanel();
            current.Show();
        }

        DockSizePanel()
        {
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Text = "程序坞图标大小";
            ClientSize = new Size(S(360), S(150));
            ForeColor = Look.Fg;
            BackColor = Look.Dark ? Color.FromArgb(40, 42, 50) : Color.FromArgb(248, 248, 250);
            var title = new Label { Text = "程序坞上软件图标的大小", AutoSize = true, Location = new Point(S(16), S(12)) };
            Controls.Add(title);
            bar = new TrackBar { Minimum = 36, Maximum = 72, TickFrequency = 4, SmallChange = 2, LargeChange = 8 };
            bar.SetBounds(S(10), S(40), S(270), S(45));
            bar.Value = Math.Max(36, Math.Min(72, Look.DockIconSize));
            bar.ValueChanged += delegate
            {
                Look.DockIconSize = bar.Value;
                if (Program.DockPanel != null) Program.DockPanel.ApplyIconSize();
                UpdateValue();
            };
            bar.MouseUp += delegate { Program.SaveSettings(); };
            bar.KeyUp += delegate { Program.SaveSettings(); };
            Controls.Add(bar);
            value = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
            value.SetBounds(S(285), S(46), S(70), S(26));
            Controls.Add(value);
            var hint = new Label { Text = "36 最小，72 最大。拖动时立即生效。", AutoSize = true, Location = new Point(S(16), S(88)) };
            Controls.Add(hint);
            var close = new Button { Text = "完成" };
            close.SetBounds(S(250), S(112), S(90), S(30));
            close.Click += delegate { Close(); };
            Controls.Add(close);
            var scr = Screen.PrimaryScreen.Bounds;
            Location = new Point(scr.Left + (scr.Width - Width) / 2, scr.Bottom - Height - S(130));
            FormClosed += delegate { Program.SaveSettings(); current = null; };
            UpdateValue();
        }

        int S(float v) { return (int)Math.Round(v * Dpi); }
        void UpdateValue() { value.Text = Look.DockIconSize + " px"; }
    }

}