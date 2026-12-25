
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("MacBook 风格桌面")]
[assembly: System.Reflection.AssemblyProduct("MacBook 风格桌面")]
[assembly: System.Reflection.AssemblyDescription("自用的 MacBook 风格桌面：顶部菜单栏与底部程序坞（无声音）")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]

namespace MacDesktop
{
    static class N
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int idx, int val);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdi);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        public const uint ULW_ALPHA = 2;
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
        [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFOHEADER {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public int bmiColors; }
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] public static extern void CopyMemory(IntPtr dest, IntPtr src, int length);
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; public POINT(int x, int y) { this.x = x; this.y = y; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc cb, uint pid, uint tid, uint flags);
        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT val, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES p);
        [DllImport("dwmapi.dll")] public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref uint size);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("shell32.dll")] public static extern int SHAppBarMessage(uint msg, ref APPBARDATA d);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("shell32.dll")] public static extern void SHChangeNotify(int ev, uint flags, IntPtr a, IntPtr b);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SystemParametersInfo(uint act, uint p, string v, uint w);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint act, uint p, IntPtr v, uint w);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int ew, int eh);
        [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);

        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public int W { get { return R - L; } } public int H { get { return B - T; } } }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] public struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public short bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)] public struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public int dsBitfields1, dsBitfields2, dsBitfields3; public IntPtr dshSection; public int dsOffset; }
        [StructLayout(LayoutKind.Sequential)] public struct DWM_THUMBNAIL_PROPERTIES { public uint dwFlags; public RECT rcDestination; public RECT rcSource; public byte opacity; public bool fVisible; public bool fSourceClientAreaOnly; }
        [StructLayout(LayoutKind.Sequential)] public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint attr; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type; }

        public const int SW_HIDE = 0, SW_SHOW = 5, SW_RESTORE = 9, SW_SHOWNOACTIVATE = 4;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
        public const uint WM_CLOSE = 0x10;
        public const uint SPI_SETWORKAREA = 0x2F;
    }

    class AppWindow
    {
        public IntPtr Hwnd;
        public string Title;
        public string Exe;
        public uint Pid;
        public bool Minimized;
    }

    static class WinEnum
    {
        static readonly HashSet<string> SkipClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
            "XamlExplorerHostIslandWindow", "ForegroundStaging", "MultitaskingViewFrame", "MacDesktopBar", "MacDesktopDock" };

        public static string ProcessPath(uint pid)
        {
            IntPtr h = N.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                uint n = 1024;
                if (N.QueryFullProcessImageName(h, 0, sb, ref n)) return sb.ToString();
                return null;
            }
            finally { N.CloseHandle(h); }
        }

        public static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(256);
            N.GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string Title(IntPtr h)
        {
            var sb = new StringBuilder(512);
            N.GetWindowText(h, sb, 512);
            return sb.ToString();
        }

        public static string Cls(IntPtr h)
        {
            var sb = new StringBuilder(256);
            N.GetClassName(h, sb, 256);
            return sb.ToString();
        }

        static bool Cloaked(IntPtr h)
        {
            int v;
            return N.DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0;
        }

        public static bool IsAppWindow(IntPtr h, uint selfPid)
        {
            if (!N.IsWindowVisible(h)) return false;
            uint pid; N.GetWindowThreadProcessId(h, out pid);
            if (pid == selfPid) return false;
            int ex = N.GetWindowLong(h, N.GWL_EXSTYLE);
            if ((ex & N.WS_EX_TOOLWINDOW) != 0 && (ex & N.WS_EX_APPWINDOW) == 0) return false;
            if (N.GetWindow(h, 4) != IntPtr.Zero && (ex & N.WS_EX_APPWINDOW) == 0) return false; // GW_OWNER
            if (Title(h).Length == 0) return false;
            if (SkipClasses.Contains(Cls(h))) return false;
            if (Cloaked(h)) return false;
            return true;
        }

        public static List<AppWindow> List(uint selfPid)
        {
            var res = new List<AppWindow>();
            var cache = new Dictionary<uint, string>();
            N.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!IsAppWindow(h, selfPid)) return true;
                uint pid; N.GetWindowThreadProcessId(h, out pid);
                string exe;
                if (!cache.TryGetValue(pid, out exe)) { exe = ProcessPath(pid) ?? ""; cache[pid] = exe; }
                res.Add(new AppWindow { Hwnd = h, Title = Title(h), Exe = exe, Pid = pid, Minimized = N.IsIconic(h) });
                return true;
            }, IntPtr.Zero);
            return res;
        }

        public static string ExeOf(IntPtr h)
        {
            uint pid; N.GetWindowThreadProcessId(h, out pid);
            return ProcessPath(pid) ?? "";
        }
    }

    // A pinned or running entry shown in the dock.
    class DockItem
    {
        public string Path;        // shortcut or exe as added
        public string Target;      // resolved exe (lowercase) for matching windows
        public string Name;
        public bool Pinned;
        public bool IsApps;        // the "应用" grid entry
        public DockLibEntry Lib;   // 程序坞独立副本（dock-library），没有则为 null
        public List<AppWindow> Windows = new List<AppWindow>();
        public Bitmap Icon;
        public float Scale = 1f;   // hover magnification
        public float Bounce;       // launch bounce phase
        public RectangleF Rect;
        public bool Running { get { return Windows.Count > 0; } }
        public List<AppWindow> Minimized { get { return Windows.Where(w => w.Minimized).ToList(); } }
    }

    static class Paths
    {
        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacBookDesktop");
        public static string Config = Path.Combine(DataDir, "dock-items.txt");
        public static string Settings = Path.Combine(DataDir, "settings.txt");
        public static string Backup = Path.Combine(DataDir, "backup");
        public static string Log = Path.Combine(DataDir, "log.txt");
        public static void LogLine(string s)
        {
            try { Directory.CreateDirectory(DataDir); File.AppendAllText(Log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n", Encoding.UTF8); } catch { }
        }
    }

    static class Shortcut
    {
        public static string Resolve(string path)
        {
            try
            {
                if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    Type t = Type.GetTypeFromProgID("WScript.Shell");
                    object sh = Activator.CreateInstance(t);
                    object lnk = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { path });
                    object target = lnk.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, lnk, null);
                    string s = target as string;
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return path;
        }

        public static string DisplayName(string path)
        {
            try
            {
                string n = Path.GetFileNameWithoutExtension(path);
                if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    var vi = FileVersionInfo.GetVersionInfo(path);
                    if (!string.IsNullOrEmpty(vi.FileDescription)) n = vi.FileDescription;
                }
                return n;
            }
            catch { return Path.GetFileNameWithoutExtension(path); }
        }

        // Icon of a file as the shell draws it, but without the shortcut arrow overlay (dock display only;
        // the shortcut files themselves are not touched).
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(N.SIZE size, int flags, out IntPtr phbm);
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItemImageFactory factory);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        public static Bitmap LoadIconNoOverlay(string path, int size)
        {
            try
            {
                Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                IShellItemImageFactory f;
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f) == 0 && f != null)
                {
                    IntPtr hbm;
                    const int SIIGBF_ICONONLY = 0x4;
                    if (f.GetImage(new N.SIZE { cx = size, cy = size }, SIIGBF_ICONONLY, out hbm) == 0 && hbm != IntPtr.Zero)
                    {
                        try
                        {
                            using (var tmp = Image.FromHbitmap(hbm))
                            {
                                // FromHbitmap loses alpha; copy pixels preserving alpha from the 32bpp DIB.
                                var bmp = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppArgb);
                                using (var g = Graphics.FromImage(bmp)) g.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
                                CopyAlpha(hbm, bmp);
                                return bmp;
                            }
                        }
                        finally { DeleteObject(hbm); }
                    }
                }
            }
            catch { }
            return null;
        }

        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int c, ref N.DIBSECTION ds);
        static void CopyAlpha(IntPtr hbm, Bitmap bmp)
        {
            try
            {
                var ds = new N.DIBSECTION();
                if (GetObject(hbm, Marshal.SizeOf(ds), ref ds) == 0 || ds.dsBm.bmBits == IntPtr.Zero || ds.dsBm.bmBitsPixel != 32) return;
                var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                int w = bmp.Width, h = bmp.Height;
                bool anyAlpha = false;
                var buf = new byte[w * 4 * h];
                for (int y = 0; y < h; y++)
                {
                    int srcY = ds.dsBmih.biHeight < 0 ? y : h - 1 - y;
                    Marshal.Copy(new IntPtr(ds.dsBm.bmBits.ToInt64() + (long)srcY * ds.dsBm.bmWidthBytes), buf, y * w * 4, w * 4);
                }
                for (int i = 3; i < buf.Length; i += 4) if (buf[i] != 0) { anyAlpha = true; break; }
                if (anyAlpha) Marshal.Copy(buf, 0, data.Scan0, buf.Length);
                bmp.UnlockBits(data);
            }
            catch { }
        }

        public static Bitmap LoadIcon(string path, int size)
        {
            var noOverlay = LoadIconNoOverlay(path, Math.Max(size, 128));
            if (noOverlay != null) return noOverlay;
            IntPtr hIcon = IntPtr.Zero;
            try
            {
                var info = new N.SHFILEINFO();
                uint flags = 0x100; // SHGFI_ICON
                flags |= size > 32 ? 0x0u : 0x1u; // large / small
                N.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), flags);
                hIcon = info.hIcon;
                if (hIcon != IntPtr.Zero)
                {
                    using (var ic = Icon.FromHandle(hIcon))
                    using (var bmp = ic.ToBitmap())
                        return new Bitmap(bmp);
                }
            }
            catch { }
            finally { if (hIcon != IntPtr.Zero) N.DestroyIcon(hIcon); }
            try { using (var ic = Icon.ExtractAssociatedIcon(path)) return ic.ToBitmap(); } catch { }
            var fallback = new Bitmap(size, size);
            using (var g = Graphics.FromImage(fallback)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillEllipse(Brushes.LightGray, 2, 2, size - 4, size - 4); }
            return fallback;
        }
    }

    // Keeps the desktop icon area (Progman > SHELLDLL_DefView) below the top menu bar,
    // so the first row of desktop icons is not covered. Icon positions themselves are not changed.
    static class DesktopIcons
    {
        static IntPtr view = IntPtr.Zero;
        static bool applied;

        static IntPtr FindView()
        {
            IntPtr prog = N.FindWindow("Progman", null);
            IntPtr dv = prog != IntPtr.Zero ? N.FindWindowEx(prog, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
            if (dv == IntPtr.Zero)
            {
                // desktop icons can live under a WorkerW instead
                IntPtr w = IntPtr.Zero;
                while ((w = N.FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
                {
                    dv = N.FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (dv != IntPtr.Zero) break;
                }
            }
            return dv;
        }

        public static void Apply(int top)
        {
            try
            {
                IntPtr dv = FindView();
                if (dv == IntPtr.Zero) return;
                var scr = Screen.PrimaryScreen.Bounds;
                N.RECT r;
                if (!N.GetWindowRect(dv, out r)) return;
                // Desktop icons may be placed all the way to the screen bottom.
                // The dock is topmost and draws above them.
                // 图标视图整体上移一点：原来第一排图标离菜单栏偏远、最后一排离屏幕底部偏近。
                // 只移动视图窗口，图标在视图内的位置和排列不变。
                // 电脑重启后 Windows 把第一排图标在视图内的位置从 y=62 上移到了 y=2，
                // 原来的上移 17 像素会让第一排图标顶部被菜单栏下沿切掉。
                // 改为把视图顶部对齐菜单栏下沿：图标不再被切掉，也不会在菜单栏和图标视图之间
                // 露出一条黑色（桌面背景色是黑色，视图没盖住的地方就是黑的）。
                int viewTop = top;
                int wantH = Math.Max(100, scr.Height - viewTop);
                if (!(dv == view && r.L == scr.Left && r.T == scr.Top + viewTop && r.R - r.L == scr.Width && r.B - r.T == wantH))
                {
                    N.SetWindowPos(dv, IntPtr.Zero, scr.Left, scr.Top + viewTop, scr.Width, wantH, 0x0014);
                    view = dv;
                    applied = true;
                }
                if (Program.DockPanel != null && Program.DockPanel.IsHandleCreated && Program.DockPanel.Visible)
                    Program.DockPanel.KeepAboveDesktop();
            }
            catch { }
        }

        public static void Restore()
        {
            try
            {
                IntPtr dv = FindView();
                if (dv == IntPtr.Zero) return;
                var scr = Screen.PrimaryScreen.Bounds;
                N.RECT r;
                if (N.GetWindowRect(dv, out r) && r.T == scr.Top && r.B - r.T == scr.Height && r.L == scr.Left) { applied = false; return; }
                if (!applied && r.T == scr.Top) return;
                N.SetWindowPos(dv, IntPtr.Zero, scr.Left, scr.Top, scr.Width, scr.Height, 0x0014);
                applied = false;
            }
            catch { }
        }
    }

    static class Program
    {
        public static uint SelfPid;
        public static MenuBar Bar;
        public static DockBar DockPanel;
        public static bool TaskbarHidden;
        public static bool HideTaskbarSetting = true;
        // 控制中心里用户通过「+」添加的功能，逗号分隔（wifi / bluetooth）
        public static string CcTiles = "bluetooth";
        static Mutex mutex;

        [STAThread]
        static void Main(string[] args)
        {
            N.SetProcessDPIAware();
            SelfPid = (uint)Process.GetCurrentProcess().Id;
            Directory.CreateDirectory(Paths.DataDir);
            if (args.Length > 0 && args[0] == "--restore")
            {
                RestoreTaskbar();
                RestoreWorkArea();
                DesktopIcons.Restore();
                return;
            }
            bool created;
            mutex = new Mutex(true, "MacBookDesktop.SingleInstance", out created);
            if (!created) return;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            LoadSettings();
            Look.Init();
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Paths.LogLine("error: " + e.ExceptionObject); RestoreTaskbar(); DesktopIcons.Restore(); };
            Application.ApplicationExit += delegate { RestoreTaskbar(); RestoreWorkArea(); DesktopIcons.Restore(); };
            try
            {
                DockPanel = new DockBar();
                Bar = new MenuBar();
                Bar.Show();
                DockPanel.Owner = Bar;
                DockPanel.Show();
                if (Look.DockHidden) DockPanel.SetHidden(true);
                N.SetWindowPos(DockPanel.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                if (HideTaskbarSetting) HideTaskbar();
                DesktopIcons.Apply(Bar.BarHeight);
                var iconTimer = new System.Windows.Forms.Timer();
                iconTimer.Interval = 1000;
                iconTimer.Tick += delegate { DesktopIcons.Apply(Bar.BarHeight); };
                iconTimer.Start();
                var themeTimer = new System.Windows.Forms.Timer();
                themeTimer.Interval = 700;
                themeTimer.Tick += delegate { Look.Refresh(); };
                themeTimer.Start();
                var fitTimer = new System.Windows.Forms.Timer();
                fitTimer.Interval = 500;
                fitTimer.Tick += delegate { FitMaximizedWindows(); };
                fitTimer.Start();
                FitMaximizedWindows();
                var shotTimer = new System.Windows.Forms.Timer();
                shotTimer.Interval = 8000;
                shotTimer.Tick += delegate
                {
                    try { foreach (var w in WinEnum.List(SelfPid)) if (!w.Minimized) ShotStore.Remember(w.Hwnd, w.Title); } catch { }
                };
                shotTimer.Start();
                SoundFx.Start();
                SystemEvents.UserPreferenceChanged += delegate { try { if (Bar != null && Bar.IsHandleCreated) Bar.BeginInvoke((Action)Look.Refresh); } catch { } };
                Application.Run();
            }
            catch (Exception ex)
            {
                Paths.LogLine("fatal: " + ex);
                RestoreTaskbar();
                RestoreWorkArea();
                DesktopIcons.Restore();
            }
        }

        static void LoadSettings()
        {
            try
            {
                if (File.Exists(Paths.Settings))
                    foreach (var line in File.ReadAllLines(Paths.Settings, Encoding.UTF8))
                    {
                        if (line.StartsWith("HideTaskbar=")) HideTaskbarSetting = line.EndsWith("1");
                        else if (line.StartsWith("Transparency="))
                        {
                            int tv;
                            if (int.TryParse(line.Substring("Transparency=".Length).Trim(), out tv))
                                Look.Transparency = Math.Max(0, Math.Min(Look.MaxTransparency, tv));
                        }
                        else if (line.StartsWith("DockIconSize="))
                        {
                            int sz;
                            if (int.TryParse(line.Substring("DockIconSize=".Length).Trim(), out sz))
                                Look.DockIconSize = Math.Max(36, Math.Min(72, sz));
                        }
                        else if (line.StartsWith("DockHidden=")) Look.DockHidden = line.EndsWith("1");
                        else if (line.StartsWith("CcTiles=")) CcTiles = line.Substring("CcTiles=".Length).Trim();
                    }
            }
            catch { }
        }

        public static void SaveSettings()
        {
            try
            {
                File.WriteAllText(Paths.Settings,
                    "HideTaskbar=" + (HideTaskbarSetting ? "1" : "0") + "\r\n" +
                    "Transparency=" + Look.Transparency + "\r\n" +
                    "DockIconSize=" + Look.DockIconSize + "\r\n" +
                    "DockHidden=" + (Look.DockHidden ? "1" : "0") + "\r\n" +
                    "CcTiles=" + (CcTiles ?? "") + "\r\n",
                    Encoding.UTF8);
            }
            catch { }
        }

        public static void HideTaskbar()
        {
            foreach (var h in Taskbars()) N.ShowWindow(h, N.SW_HIDE);
            TaskbarHidden = true;
        }

        public static void RestoreTaskbar()
        {
            foreach (var h in Taskbars()) N.ShowWindow(h, N.SW_SHOW);
            TaskbarHidden = false;
        }

        static List<IntPtr> Taskbars()
        {
            var list = new List<IntPtr>();
            IntPtr h = N.FindWindow("Shell_TrayWnd", null);
            if (h != IntPtr.Zero) list.Add(h);
            IntPtr s = IntPtr.Zero;
            while ((s = N.FindWindowEx(IntPtr.Zero, s, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) list.Add(s);
            return list;
        }


        public static void FitMaximizedWindows()
        {
            try
            {
                FitNormalWindowsAboveDock();
                var scr = Screen.PrimaryScreen.Bounds;
                int top = Bar != null ? Bar.BarHeight : 30;
                // 最大化窗口一律铺到屏幕底部（不再为程序坞缩短）；前台是最大化窗口时程序坞会自动收起，
                // 所以程序坞不会盖在最大化窗口上。
                int bottom = 0;
                int x = scr.Left, y = scr.Top + top, w = scr.Width, h = scr.Height - top - bottom;
                if (h < 100) return;
                N.EnumWindows(delegate(IntPtr hwnd, IntPtr l)
                {
                    try
                    {
                        if (!N.IsWindow(hwnd) || !N.IsWindowVisible(hwnd) || N.IsIconic(hwnd)) return true;
                        if (!N.IsZoomed(hwnd)) return true;
                        uint pid; N.GetWindowThreadProcessId(hwnd, out pid);
                        if (pid == SelfPid) return true;
                        string cls = WinEnum.ClassOf(hwnd);
                        if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" || cls == "Progman" || cls == "WorkerW") return true;
                        N.RECT r;
                        if (!N.GetWindowRect(hwnd, out r)) return true;
                        // Maximized windows often sit a little below 0 because of the invisible frame.
                        if (r.R - r.L < scr.Width - 80) return true;
                        if (r.T > scr.Top + top + 40) return true;
                        if (r.L == x && r.T == y && r.R == x + w && r.B == y + h) return true;
                        N.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, 0x0014);
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
        }

        // ---------- 普通（非最大化）窗口不与显示中的程序坞重叠 ----------
        // 记录被我们缩短过的窗口原来的位置，窗口离开程序坞区域或程序坞收起后尽量还原。
        class FitRec { public Rectangle Orig; public Rectangle Applied; }
        static readonly Dictionary<IntPtr, FitRec> fitted = new Dictionary<IntPtr, FitRec>();
        [DllImport("user32.dll")] static extern bool IsWindowArranged(IntPtr h); // Win10+: 贴靠/分屏的窗口

        static bool IsArranged(IntPtr h)
        {
            try { return IsWindowArranged(h); } catch { return false; }
        }

        // 窗口可见边框（不含 Win10/11 四周看不见的调整大小边框）
        static Rectangle VisibleRect(IntPtr h, N.RECT wr)
        {
            N.RECT fr;
            if (N.DwmGetWindowAttribute(h, 9, out fr, System.Runtime.InteropServices.Marshal.SizeOf(typeof(N.RECT))) == 0 && fr.R > fr.L && fr.B > fr.T)
                return Rectangle.FromLTRB(fr.L, fr.T, fr.R, fr.B);
            return Rectangle.FromLTRB(wr.L, wr.T, wr.R, wr.B);
        }

        static bool SameRect(Rectangle a, Rectangle b)
        {
            return Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1 && Math.Abs(a.Width - b.Width) <= 1 && Math.Abs(a.Height - b.Height) <= 1;
        }

        static void RestoreFitted(IntPtr h, FitRec rec, int limit)
        {
            N.RECT wr;
            if (!N.GetWindowRect(h, out wr)) return;
            var cur = Rectangle.FromLTRB(wr.L, wr.T, wr.R, wr.B);
            // 只有窗口还保持我们设置的位置时才还原；用户自己移动/调整过就不再动它
            if (SameRect(cur, rec.Applied) && !N.IsZoomed(h))
            {
                int ob = rec.Orig.Bottom;
                // 原位置底部仍在限制线以下时（例如程序坞变高了），只还原到限制线
                int nb = Math.Min(ob, limit + (rec.Applied.Bottom - VisibleRect(h, wr).Bottom));
                int nh = nb - rec.Orig.Top;
                if (nh > 60) N.SetWindowPos(h, IntPtr.Zero, rec.Orig.Left, rec.Orig.Top, rec.Orig.Width, nh, 0x0014);
            }
        }

        public static void FitNormalWindowsAboveDock()
        {
            try
            {
                var scr = Screen.PrimaryScreen.Bounds;
                int top = Bar != null ? Bar.BarHeight : 30;
                bool occupy = DockPanel != null && DockPanel.OccupiesBottom && DockPanel.Visible;
                int reserve = occupy ? DockPanel.DockReserveHeight : 0;
                int gap = 4;
                // 普通窗口可见底边最多到这里（屏幕坐标）
                int limit = scr.Bottom - reserve - gap;
                bool leftDown = (Control.MouseButtons & MouseButtons.Left) != 0;

                // 先处理之前缩短过的窗口：程序坞不再占底部，或窗口已被用户改动
                foreach (var kv in new List<KeyValuePair<IntPtr, FitRec>>(fitted))
                {
                    IntPtr h = kv.Key;
                    if (!N.IsWindow(h) || !N.IsWindowVisible(h))
                    {
                        if (!N.IsWindow(h)) fitted.Remove(h);
                        continue;
                    }
                    if (N.IsIconic(h)) continue;
                    if (!occupy) { RestoreFitted(h, kv.Value, scr.Bottom); fitted.Remove(h); continue; }
                    N.RECT wr;
                    if (!N.GetWindowRect(h, out wr)) continue;
                    var cur = Rectangle.FromLTRB(wr.L, wr.T, wr.R, wr.B);
                    if (N.IsZoomed(h)) { fitted.Remove(h); continue; }
                    if (!SameRect(cur, kv.Value.Applied))
                    {
                        // 用户移动或调整了窗口：如果用户把它放回原大小且不再超出，就忘掉记录
                        fitted.Remove(h);
                    }
                }
                if (!occupy || reserve <= 0) return;

                N.EnumWindows(delegate(IntPtr hwnd, IntPtr l)
                {
                    try
                    {
                        if (!WinEnum.IsAppWindow(hwnd, SelfPid)) return true;
                        if (N.IsIconic(hwnd) || N.IsZoomed(hwnd)) return true;
                        int st = N.GetWindowLong(hwnd, -16); // GWL_STYLE
                        if ((st & 0x40000000) != 0) return true; // WS_CHILD
                        N.RECT wr;
                        if (!N.GetWindowRect(hwnd, out wr)) return true;
                        var cur = Rectangle.FromLTRB(wr.L, wr.T, wr.R, wr.B);
                        // 只处理主屏幕上的窗口
                        if (cur.Right <= scr.Left || cur.Left >= scr.Right) return true;
                        var vis = VisibleRect(hwnd, wr);
                        if (vis.Bottom <= limit) return true;
                        if (leftDown) return true; // 用户正在拖动/调整大小时不打断
                        FitRec rec;
                        if (!fitted.TryGetValue(hwnd, out rec)) rec = new FitRec { Orig = cur };
                        int delta = vis.Bottom - limit;
                        int newTop = cur.Top;
                        int newH = cur.Height - delta;
                        int minTop = scr.Top + top;
                        // 缩短后太矮，或者窗口本身不能调整大小：改为整体上移
                        bool sizable = (st & 0x00040000) != 0; // WS_THICKFRAME
                        if (!sizable || newH < 160 || vis.Top - delta < scr.Top - 40)
                        {
                            newH = cur.Height;
                            newTop = cur.Top - delta;
                        }
                        else if (newTop < minTop && vis.Top < minTop)
                        {
                            // 保持原样
                        }
                        if (newH < 60) return true;
                        N.SetWindowPos(hwnd, IntPtr.Zero, cur.Left, newTop, cur.Width, newH, 0x0014);
                        N.RECT ar;
                        if (N.GetWindowRect(hwnd, out ar))
                            rec.Applied = Rectangle.FromLTRB(ar.L, ar.T, ar.R, ar.B);
                        else
                            rec.Applied = new Rectangle(cur.Left, newTop, cur.Width, newH);
                        fitted[hwnd] = rec;
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
        }

        // Lowest open popup of this app (menu, control center, panels, preview) that sits above the dock
        // in z-order; IntPtr.Zero when none. Used to keep the dock from covering its own popups.
        public static IntPtr TopPopupAbove(IntPtr dock)
        {
            IntPtr found = IntPtr.Zero;
            try
            {
                uint pid = SelfPid;
                N.EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    if (h == dock) return false; // reached the dock: nothing below it matters
                    uint p; N.GetWindowThreadProcessId(h, out p);
                    if (p == pid && N.IsWindowVisible(h))
                    {
                        string t = WinEnum.Title(h);
                        if (t != "菜单栏" && t != "程序坞") found = h; // lowest popup above the dock
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        public static void RestoreWorkArea()
        {
            try
            {
                var b = Screen.PrimaryScreen.Bounds;
                var wa = Screen.PrimaryScreen.WorkingArea;
                // give the full screen back; Explorer recomputes when the taskbar shows again
                var r = new N.RECT { L = b.Left, T = b.Top, R = b.Right, B = b.Bottom };
                IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(r));
                Marshal.StructureToPtr(r, p, false);
                N.SystemParametersInfo(N.SPI_SETWORKAREA, 0, p, 0);
                Marshal.FreeHGlobal(p);
            }
            catch { }
        }

        public static void Quit()
        {
            Application.Exit();
        }
    }
}
