
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDesktop
{
    class DockBar : Form
    {
        public float Dpi;
        public List<DockItem> Items = new List<DockItem>();
        List<AppWindow> windows = new List<AppWindow>();
        Timer tick = new Timer();
        int hover = -1;
        int dragIndex = -1;
        Point dragStart;
        bool draggingItem;
        int refreshCounter;
        Preview preview;
        Timer previewDelay = new Timer();
        Timer previewClose = new Timer();
        int previewFor = -1;
        float baseIcon = 52f;   // logical px, synced from Look.DockIconSize
        float gap = 10f;
        float padX = 12f;
        float padTop = 10f;
        float padBottom = 8f;
        float dotArea = 7f;
        float plateH, plateW, plateX, plateY;
        Font labelFont;
        string tooltip;
        RectangleF tooltipRect;
        int menuIndex = -1;
        DateTime lastLaunch = DateTime.MinValue;
        Timer edgeWatch = new Timer();
        bool revealTemp;
        DateTime revealUntil = DateTime.MinValue;
        float slide = 0f;          // 0 = dock fully shown, 1 = fully slid off the bottom
        float slideTarget = 0f;
        bool hideWhenDone;         // hide the dock window once the slide-out finishes
        Rectangle lastRegion = Rectangle.Empty;
        // 前台是最大化窗口时，程序坞像“隐藏程序坞”一样自动收起，让最大化窗口一直铺到屏幕底部；
        // 鼠标移到屏幕最底边时临时滑出。用户自己的 DockHidden 设置不变。
        internal bool maxHidden;
        DateTime maxShownSince = DateTime.MinValue;

        public DockBar()
        {
            Dpi = 1f;
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.Black;
            Text = "程序坞";
            AllowDrop = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            labelFont = new Font("Microsoft YaHei UI", 9.5f * Dpi, FontStyle.Regular, GraphicsUnit.Pixel);
            labelFont = new Font("Microsoft YaHei UI", 12.5f * Dpi, GraphicsUnit.Pixel);
            baseIcon = Math.Max(36f, Math.Min(72f, Look.DockIconSize));
            LoadPinned();
            preview = new Preview(this);
            previewDelay.Interval = 300;
            previewDelay.Tick += delegate { previewDelay.Stop(); ShowPreviewForHover(); };
            previewClose.Interval = 320;
            previewClose.Tick += delegate { previewClose.Stop(); if (!preview.PointerInside && hover != previewFor) { preview.HideCards(); previewFor = -1; } };
            tick.Interval = 16;
            tick.Tick += OnTick;
            tick.Start();
            edgeWatch.Interval = 80;
            edgeWatch.Tick += OnEdgeWatch;
            edgeWatch.Start();
            DragEnter += OnDragEnter;
            DragOver += OnDragOver;
            DragDrop += OnDragDrop;
            MouseMove += OnMove;
            MouseLeave += delegate { hover = -1; previewDelay.Stop(); previewClose.Start(); };
            MouseDown += OnDown;
            MouseUp += OnUp;
            LayoutDock();
            Look.Changed += OnLookChanged;
            if (Look.DockHidden) ApplyHiddenState();
        }

        void OnLookChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)OnLookChanged); return; }
            Invalidate();
            if (preview != null) preview.Invalidate();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // layered + toolwindow + noactivate + topmost — UpdateLayeredWindow presents the dock above the desktop
                cp.ExStyle |= 0x80 | 0x08000000 | 0x8; // toolwindow, noactivate, topmost
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LayoutDock();
            Invalidate();
            KeepOnTop();
        }

        float S(float v) { return v * Dpi; }

        void LoadPinned()
        {
            Items.Clear();
            var paths = new List<string>();
            if (File.Exists(Paths.Config))
            {
                foreach (var l in File.ReadAllLines(Paths.Config, Encoding.UTF8))
                    if (l.Trim().Length > 0) paths.Add(l.Trim());
            }
            else
            {
                // first run: file explorer and the apps grid
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                paths.Add(explorer);
                paths.Add("macdesktop:apps");
                SavePaths(paths);
            }
            // 固定项改为使用程序坞自己保存的独立副本（dock-library），桌面上的原快捷方式删掉也不影响
            bool migrated = false;
            for (int k = 0; k < paths.Count; k++)
            {
                string np = DockLibrary.Migrate(paths[k]);
                if (!string.Equals(np, paths[k], StringComparison.OrdinalIgnoreCase)) { paths[k] = np; migrated = true; }
            }
            if (migrated) SavePaths(paths);
            foreach (var p in paths)
            {
                var it = MakeItem(p);
                it.Pinned = true;
                Items.Add(it);
            }
        }

        DockItem MakeItem(string p)
        {
            var it = new DockItem { Path = p };
            if (p == "macdesktop:apps")
            {
                it.IsApps = true;
                it.Name = "应用";
                it.Target = p;
                it.Icon = DrawAppsIcon(128);
                return it;
            }
            if (DockLibrary.IsInside(p))
            {
                var lib = DockLibrary.Read(p);
                if (lib != null)
                {
                    it.Lib = lib;
                    string lt = lib.Target;
                    if (string.IsNullOrEmpty(lt) && File.Exists(p)) lt = Shortcut.Resolve(p);
                    it.Target = (string.IsNullOrEmpty(lt) ? p : lt).ToLowerInvariant();
                    it.Name = !string.IsNullOrEmpty(lib.Name) ? lib.Name : Shortcut.DisplayName(p);
                    it.Icon = DockLibrary.LoadIcon(lib);
                    if (it.Icon == null) it.Icon = Shortcut.LoadIcon(File.Exists(p) ? p : lt, 128);
                    return it;
                }
            }
            string target = Shortcut.Resolve(p);
            it.Target = (target ?? p).ToLowerInvariant();
            it.Name = Shortcut.DisplayName(p);
            if (string.Equals(Path.GetFileName(it.Target), "explorer.exe", StringComparison.OrdinalIgnoreCase) && p.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase))
                it.Name = "文件资源管理器";
            it.Icon = Shortcut.LoadIcon(File.Exists(p) ? p : target, 128);
            return it;
        }

        static Bitmap DrawAppsIcon(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(size * 0.04f, size * 0.04f, size * 0.92f, size * 0.92f);
                using (var path = RoundRect(r, size * 0.22f))
                using (var br = new LinearGradientBrush(r, Color.FromArgb(250, 250, 252), Color.FromArgb(214, 218, 226), 90f))
                    g.FillPath(br, path);
                Color[] cols = { Color.FromArgb(255, 95, 87), Color.FromArgb(255, 189, 46), Color.FromArgb(40, 200, 64),
                                 Color.FromArgb(10, 132, 255), Color.FromArgb(94, 92, 230), Color.FromArgb(255, 55, 95),
                                 Color.FromArgb(100, 210, 255), Color.FromArgb(191, 90, 242), Color.FromArgb(255, 159, 10) };
                float cell = size * 0.19f, start = size * 0.165f, step = size * 0.245f;
                for (int i = 0; i < 9; i++)
                {
                    int cx = i % 3, cy = i / 3;
                    using (var b = new SolidBrush(cols[i]))
                        g.FillEllipse(b, start + cx * step, start + cy * step, cell, cell);
                }
            }
            return bmp;
        }

        public static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void Save()
        {
            SavePaths(Items.Where(i => i.Pinned).Select(i => i.Path).ToList());
        }

        static void SavePaths(List<string> paths)
        {
            try { File.WriteAllLines(Paths.Config, paths.ToArray(), Encoding.UTF8); } catch (Exception ex) { Paths.LogLine("save: " + ex.Message); }
        }

        public void AddApp(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            string target = Shortcut.Resolve(path).ToLowerInvariant();
            if (Items.Any(i => i.Pinned && IsSameApp(i, path, target)))
            {
                var exist = Items.First(i => i.Pinned && IsSameApp(i, path, target));
                exist.Bounce = 0.001f;
                return;
            }
            string stored = path;
            if (DockLibrary.ShouldStore(path) && !DockLibrary.IsInside(path) && File.Exists(path))
            {
                try { stored = DockLibrary.Create(path).Launch; Paths.LogLine("dock-library added: " + path + " -> " + stored); }
                catch (Exception ex) { stored = path; Paths.LogLine("dock-library add failed " + path + ": " + ex.Message); }
            }
            var it = MakeItem(stored);
            it.Pinned = true;
            // insert after the last pinned item
            int idx = 0;
            for (int i = 0; i < Items.Count; i++) if (Items[i].Pinned) idx = i + 1;
            Items.Insert(idx, it);
            Save();
            LayoutDock();
            Invalidate();
        }

        static bool IsSameApp(DockItem i, string path, string target)
        {
            if (string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase) || i.Target == target) return true;
            if (i.Lib != null && !string.IsNullOrEmpty(i.Lib.Source) && string.Equals(i.Lib.Source, path, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void ShowDesktopAppsPicker()
        {
            DesktopAppsPicker.Show(this);
        }

        public void AddAppsDialog()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "添加应用到程序坞";
                dlg.Filter = "应用程序和快捷方式|*.lnk;*.exe;*.url;*.appref-ms|所有文件|*.*";
                dlg.Multiselect = true;
                string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
                if (Directory.Exists(startMenu)) dlg.InitialDirectory = startMenu;
                dlg.DereferenceLinks = false;
                if (dlg.ShowDialog() == DialogResult.OK)
                    foreach (var f in dlg.FileNames) AddApp(f);
            }
        }

        void OnDragEnter(object s, DragEventArgs e)
        {
            externalDrag = true;
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            externalDrag = false;
        }

        bool externalDrag;

        void OnDragOver(object s, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        void OnDragDrop(object s, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) { Paths.LogLine("dock drop: no file data"); return; }
            externalDrag = false;
            Paths.LogLine("dock drop at " + e.X + "," + e.Y + " effect=" + e.Effect);
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".lnk" || ext == ".exe" || ext == ".url" || ext == ".appref-ms" || Directory.Exists(f)) AddApp(f);
            }
            Paths.LogLine("dock drop: " + string.Join(";", files));
        }

        // ---------- refresh running apps ----------
        public void RefreshWindows()
        {
            windows = WinEnum.List(Program.SelfPid);
            foreach (var it in Items) it.Windows.Clear();
            var unmatched = new Dictionary<string, DockItem>();
            foreach (var w in windows)
            {
                string exe = (w.Exe ?? "").ToLowerInvariant();
                DockItem match = null;
                // explorer windows belong to the explorer item; the desktop itself is not a window with a title we list
                foreach (var it in Items)
                {
                    if (it.IsApps || !it.Pinned) continue;
                    if (exe.Length > 0 && (it.Target == exe || string.Equals(Shortcut.Resolve(it.Path), w.Exe, StringComparison.OrdinalIgnoreCase))) { match = it; break; }
                }
                if (match == null)
                {
                    string key = exe.Length > 0 ? exe : "pid:" + w.Pid;
                    if (!unmatched.TryGetValue(key, out match))
                    {
                        match = Items.FirstOrDefault(i => !i.Pinned && i.Target == key);
                        if (match == null)
                        {
                            match = new DockItem { Path = w.Exe, Target = key, Pinned = false };
                            match.Name = string.IsNullOrEmpty(w.Exe) ? w.Title : Shortcut.DisplayName(w.Exe);
                            match.Icon = string.IsNullOrEmpty(w.Exe) ? Shortcut.LoadIcon(w.Title, 128) : Shortcut.LoadIcon(w.Exe, 128);
                        }
                        unmatched[key] = match;
                    }
                }
                match.Windows.Add(w);
            }
            // running unpinned apps follow the pinned ones, keeping their previous order
            var oldRunning = Items.Where(i => !i.Pinned).ToList();
            var newRunning = new List<DockItem>();
            foreach (var o in oldRunning) if (unmatched.ContainsValue(o)) newRunning.Add(o);
            foreach (var u in unmatched.Values) if (!newRunning.Contains(u)) newRunning.Add(u);
            Items = Items.Where(i => i.Pinned).Concat(newRunning).ToList();
        }

        void OnTick(object sender, EventArgs e)
        {
            refreshCounter++;
            if (refreshCounter % 30 == 1)
            {
                int before = Items.Count;
                string sig = string.Join("|", Items.Select(i => i.Target + ":" + i.Windows.Count + ":" + i.Minimized.Count));
                RefreshWindows();
                string sig2 = string.Join("|", Items.Select(i => i.Target + ":" + i.Windows.Count + ":" + i.Minimized.Count));
                if (before != Items.Count || sig != sig2) LayoutDock();
                if (Program.TaskbarHidden) Program.HideTaskbar();
                if (!TopMost) TopMost = true;
                KeepOnTop();
            }
            // magnification animation
            Point mp = PointToClient(Cursor.Position);
            bool inside = ClientRectangle.Contains(mp) && hover >= 0;
            bool changed = false;
            for (int i = 0; i < Items.Count; i++)
            {
                float target = 1f;
                if (inside && !draggingItem)
                {
                    float cx = Items[i].Rect.X + Items[i].Rect.Width / 2;
                    float dist = Math.Abs(mp.X - cx) / S(baseIcon + gap);
                    if (dist < 1.8f) target = 1f + 0.38f * (float)Math.Cos(dist / 1.8f * Math.PI / 2);
                }
                float ns = Items[i].Scale + (target - Items[i].Scale) * 0.35f;
                if (Math.Abs(ns - Items[i].Scale) > 0.002f) { Items[i].Scale = ns; changed = true; }
                if (Items[i].Bounce > 0)
                {
                    Items[i].Bounce += 0.06f;
                    if (Items[i].Bounce > 2f) Items[i].Bounce = 0;
                    changed = true;
                }
            }
            if (changed) { LayoutIcons(); Invalidate(); }
            else if (refreshCounter % 60 == 1) Invalidate();
            StepSlide();
            UpdateSeeThrough();
            UpdateRegion();
            if (Visible && refreshCounter % 8 == 0) KeepOnTop();
            if (SeeThrough && Visible) PresentLayered();
        }

        public void KeepAboveDesktop() { KeepOnTop(); }

        void KeepOnTop()
        {
            try
            {
                if (!IsHandleCreated || !Visible) return;
                // Put the dock at the top of the topmost band, then tuck it right below any open
                // popup of this app (right-click menu, control center, panels, previews), otherwise
                // the dock window would cover the lower part of a menu opened from the dock.
                N.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                IntPtr popup = Program.TopPopupAbove(Handle);
                if (popup != IntPtr.Zero)
                    N.SetWindowPos(Handle, popup, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            }
            catch { }
        }

        // distance the dock travels when sliding away
        int SlideDistance { get { return (int)Math.Ceiling(plateH + S(6) + S(24)); } }

        void ApplySlidePosition()
        {
            var scr = Screen.PrimaryScreen.Bounds;
            int h = Height;
            int top = scr.Bottom - h + (int)Math.Round(slide * SlideDistance);
            if (Top != top || Left != scr.Left) Top = top;
        }

        void StepSlide()
        {
            if (Math.Abs(slide - slideTarget) < 0.001f)
            {
                if (hideWhenDone && slide >= 1f) { hideWhenDone = false; if (Visible) Hide(); ReserveWorkArea(); Program.FitMaximizedWindows(); }
                return;
            }
            float d = slideTarget - slide;
            float step = d * 0.28f;
            if (Math.Abs(step) < 0.02f) step = Math.Sign(d) * 0.02f;
            slide += step;
            if ((d > 0 && slide > slideTarget) || (d < 0 && slide < slideTarget)) slide = slideTarget;
            ApplySlidePosition();
            Invalidate();
            Program.FitMaximizedWindows();
        }

        void UpdateRegion()
        {
            if (!IsHandleCreated) return;
            try
            {
                // Only the plate (plus magnified icons / name tips above it) belongs to the dock;
                // the rest of the dock window is cut away so maximized windows show through it
                // and reach the visible plate.
                float top = plateY - S(4);
                float left = plateX - S(6);
                float right = plateX + plateW + S(6);
                foreach (var it in Items)
                {
                    if (it.Rect.Top - S(4) < top) top = it.Rect.Top - S(4);
                    if (it.Rect.Left - S(4) < left) left = it.Rect.Left - S(4);
                    if (it.Rect.Right + S(4) > right) right = it.Rect.Right + S(4);
                }
                if (draggingItem && dragIndex >= 0 && dragIndex < Items.Count)
                {
                    var pt = PointToClient(Cursor.Position);
                    var dr = Items[dragIndex].Rect;
                    top = Math.Min(top, pt.Y - dr.Height / 2 - S(4));
                    left = Math.Min(left, pt.X - dr.Width / 2 - S(4));
                    right = Math.Max(right, pt.X + dr.Width / 2 + S(4));
                }
                var r = Rectangle.FromLTRB((int)Math.Floor(left), (int)Math.Floor(top), (int)Math.Ceiling(right), Height);
                if (dropCatch) r = new Rectangle(0, 0, Width, Height);
                if (r == lastRegion) return;
                lastRegion = r;
                var old = Region;
                Region = new Region(r);
                if (old != null) old.Dispose();
            }
            catch { }
        }

        // 程序坞处于显示状态、且前台不是最大化窗口：这时才给普通窗口和最大化窗口在底部留出程序坞的位置
        public bool OccupiesBottom { get { return !Look.DockHidden && !maxHidden; } }

        public int DockReserveHeight
        {
            get
            {
                if (!Visible && slide >= 1f) return 0;
                // Auto-hidden dock: a temporary reveal floats over maximized windows instead of pushing them up,
                // so the transparent dock shows the window behind it and the window does not jump.
                if (!OccupiesBottom) return 0;
                int full = (int)Math.Ceiling(plateH + S(8));
                int cur = full - (int)Math.Round(slide * SlideDistance);
                return Math.Max(0, cur);
            }
        }

        public void ApplyIconSize()
        {
            baseIcon = Math.Max(36f, Math.Min(72f, Look.DockIconSize));
            LayoutDock();
            Invalidate();
            Program.FitMaximizedWindows();
        }

        public void SetHidden(bool hidden)
        {
            Look.DockHidden = hidden;
            revealTemp = false;
            Program.SaveSettings();
            ApplyHiddenState();
            Program.FitMaximizedWindows();
        }

        void ApplyHiddenState()
        {
            if ((Look.DockHidden || maxHidden) && !revealTemp)
            {
                if (preview != null) preview.HideCards();
                if (!Visible) { slide = 1f; slideTarget = 1f; }
                else { slideTarget = 1f; hideWhenDone = true; if (slide >= 1f) { hideWhenDone = false; Hide(); } }
            }
            else
            {
                hideWhenDone = false;
                if (!Visible)
                {
                    slide = 1f;
                    Show();
                    LayoutDock();
                }
                slideTarget = 0f;
                ApplySlidePosition();
                Invalidate();
            }
            ReserveWorkArea();
        }

        // 从桌面拖应用到底部：按住左键并往下移动超过一段距离，视为可能在拖文件。
        // 此时把隐藏的程序坞整个底部区域变成可接收放下的区域（平时两侧是透明、点击穿透的），
        // 这样松手位置不必正好落在程序坞图标上，也能把应用加进程序坞。
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        bool dropCatch;
        bool lbPrev;
        Point lbStart;
        bool lbDragged;
        DateTime dropCatchEnded = DateTime.MinValue;

        void UpdateDropCatch(bool leftDown, Point pt, Rectangle scr)
        {
            if (leftDown && !lbPrev) { lbStart = pt; lbDragged = false; }
            if (leftDown && (Math.Abs(pt.X - lbStart.X) > S(12) || Math.Abs(pt.Y - lbStart.Y) > S(12))) lbDragged = true;
            lbPrev = leftDown;
            bool want = leftDown && lbDragged && pt.Y >= scr.Bottom - scr.Height / 5 && !draggingItem;
            if (!leftDown && dropCatch) dropCatchEnded = DateTime.Now;
            // 松开后多保留一小段时间，确保放下事件先送达
            if (!want && dropCatch && !leftDown && (DateTime.Now - dropCatchEnded).TotalMilliseconds < 400) want = true;
            if (want != dropCatch)
            {
                dropCatch = want;
                lastRegion = Rectangle.Empty;
                Paths.LogLine("dock drop-catch " + (want ? "on" : "off") + " at " + pt.X + "," + pt.Y);
                if (IsHandleCreated && Visible) { UpdateRegion(); Invalidate(); }
            }
        }

        // 前台窗口是不是最大化的应用窗口（桌面、菜单栏、程序坞等不算）
        bool ForegroundMaximized()
        {
            try
            {
                IntPtr fg = N.GetForegroundWindow();
                if (fg == IntPtr.Zero || !N.IsZoomed(fg) || N.IsIconic(fg)) return false;
                string cls = WinEnum.ClassOf(fg);
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return false;
                uint pid; N.GetWindowThreadProcessId(fg, out pid);
                if (pid == Program.SelfPid) return false;
                var scr = Screen.PrimaryScreen.Bounds;
                N.RECT r;
                if (!N.GetWindowRect(fg, out r)) return false;
                if (r.R - r.L < scr.Width - 80) return false; // 只算主屏幕上的最大化窗口
                return true;
            }
            catch { return false; }
        }

        internal bool MenuOpen()
        {
            try { return Program.TopPopupAbove(Handle) != IntPtr.Zero; } catch { return false; }
        }

        void UpdateMaxHidden()
        {
            if (Look.DockHidden) { if (maxHidden) { maxHidden = false; } return; }
            bool want = ForegroundMaximized();
            if (want == maxHidden) return;
            if (!want)
            {
                // 最大化窗口刚不在前台：稍等一下再展开程序坞，避免切换窗口时来回闪
                if (maxShownSince == DateTime.MinValue) { maxShownSince = DateTime.Now; return; }
                if ((DateTime.Now - maxShownSince).TotalMilliseconds < 250) return;
                // 右键菜单或预览开着时先不展开
                if (MenuOpen() || (preview != null && preview.Visible)) return;
            }
            maxShownSince = DateTime.MinValue;
            maxHidden = want;
            if (want) revealTemp = false;
            Paths.LogLine("dock max-hide " + (want ? "on" : "off"));
            ApplyHiddenState();
            Program.FitMaximizedWindows();
        }

        void OnEdgeWatch(object s, EventArgs e)
        {
            UpdateMaxHidden();
            if (!Look.DockHidden && !maxHidden) { if (revealTemp) { revealTemp = false; ApplyHiddenState(); } return; }
            var scr = Screen.PrimaryScreen.Bounds;
            var pt = Cursor.Position;
            // 从桌面拖动图标时，靠近屏幕底部（约 1/8 屏高）就先把隐藏的程序坞唤出来，方便放上去
            bool leftDown = (Control.MouseButtons & MouseButtons.Left) != 0 || (GetAsyncKeyState(1) & 0x8000) != 0;
            bool nearBottom = pt.Y >= scr.Bottom - Math.Max(4, (int)S(6));
            if (leftDown && pt.Y >= scr.Bottom - scr.Height / 8) nearBottom = true;
            if (!leftDown) externalDrag = false;
            UpdateDropCatch(leftDown, pt, scr);
            if (dropCatch) nearBottom = true;
            bool overDock = Visible && Bounds.Contains(pt);
            if (nearBottom || overDock)
            {
                revealTemp = true;
                revealUntil = DateTime.Now.AddMilliseconds(900);
                hideWhenDone = false;
                if (!Visible) { slide = 1f; Show(); LayoutDock(); Invalidate(); }
                slideTarget = 0f;
                ReserveWorkArea(); Program.FitMaximizedWindows();
            }
            else if (revealTemp && DateTime.Now > revealUntil && (preview == null || !preview.Visible))
            {
                revealTemp = false;
                ApplyHiddenState();
                Program.FitMaximizedWindows();
            }
        }

        // ---------- layout ----------
        void LayoutDock()
        {
            var scr = Screen.PrimaryScreen.Bounds;
            int labelSpace = (int)S(34);
            int h = (int)Math.Ceiling(S(padTop + baseIcon * 1.42f + dotArea + padBottom) + labelSpace);
            Bounds = new Rectangle(scr.Left, scr.Bottom - h, scr.Width, h);
            LayoutIcons();
            ApplySlidePosition();
            ReserveWorkArea();
            if (IsHandleCreated && Visible) Invalidate();
            try
            {
                string first = Items.Count > 0 ? Items[0].Rect.ToString() : "-";
                System.IO.File.WriteAllText(System.IO.Path.Combine(Paths.DataDir, "dock-debug.txt"),
                    "dpi=" + Dpi + " W=" + Width + " H=" + Height + " bounds=" + Bounds +
                    " plate=" + plateX.ToString("0") + "," + plateY.ToString("0") + " " + plateW.ToString("0") + "x" + plateH.ToString("0") +
                    " items=" + Items.Count + " first=" + first + " hidden=" + Look.DockHidden +
                    " vis=" + Visible + " opac=" + Opacity + " top=" + TopMost);
            }
            catch { }
        }

        void LayoutIcons()
        {
            float icon = S(baseIcon);
            float g = S(gap);
            int n = Items.Count;
            bool hasSep = Items.Any(i => i.Pinned) && Items.Any(i => !i.Pinned);
            float sepW = hasSep ? S(14) : 0;
            float total = 0;
            foreach (var it in Items) total += icon * it.Scale + g;
            total -= g;
            total += sepW;
            plateW = total + S(padX) * 2;
            plateH = S(padTop + baseIcon + dotArea + padBottom);
            plateX = (Width - plateW) / 2f;
            plateY = Height - plateH - S(6);
            float x = plateX + S(padX);
            float baseline = plateY + S(padTop + baseIcon);
            bool sepDone = false;
            for (int i = 0; i < n; i++)
            {
                var it = Items[i];
                if (hasSep && !sepDone && !it.Pinned) { x += sepW; sepDone = true; }
                float sz = icon * it.Scale;
                float lift = 0;
                if (it.Bounce > 0) lift = (float)Math.Abs(Math.Sin(it.Bounce * Math.PI * 2)) * S(16);
                it.Rect = new RectangleF(x, baseline - sz - lift, sz, sz);
                x += sz + g;
            }
        }

        public float PlateTop { get { return plateY; } }

        void ReserveWorkArea()
        {
            try
            {
                var scr = Screen.PrimaryScreen.Bounds;
                int top = Program.Bar != null ? Program.Bar.BarHeight : (int)S(30);
                // Keep bottom at screen edge so desktop icons can sit at the bottom.
                // Maximized windows are fitted above the dock separately (FitMaximizedWindows).
                int bottomPad = (OccupiesBottom ? DockReserveHeight : 0);
                var r = new N.RECT { L = scr.Left, T = scr.Top + top, R = scr.Right, B = scr.Bottom - bottomPad };
                IntPtr p = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(r));
                System.Runtime.InteropServices.Marshal.StructureToPtr(r, p, false);
                N.SystemParametersInfo(N.SPI_SETWORKAREA, 0, p, 0);
                System.Runtime.InteropServices.Marshal.FreeHGlobal(p);
                Program.FitMaximizedWindows();
            }
            catch { }
        }

        public void Relayout() { LayoutDock(); Invalidate(); }

        // ---------- painting ----------
        // Hidden dock revealed by moving the pointer to the bottom edge: no plate, no edge,
        // only the icons, with whatever is behind (desktop or an open window) showing through.
        static readonly Color SeeThruKey = Color.FromArgb(255, 1, 2, 3);
        bool seeThruApplied;
        bool SeeThrough { get { return Look.DockHidden || maxHidden; } }

        void UpdateSeeThrough()
        {
            if (!IsHandleCreated) return;
            try
            {
                bool want = SeeThrough;
                if (want == seeThruApplied) return;
                int ex = N.GetWindowLong(Handle, -20);
                if (want)
                {
                    // Per-pixel alpha (UpdateLayeredWindow), so antialiased icon edges blend with
                    // whatever is behind instead of leaving a dark fringe from a colour key.
                    N.SetWindowLong(Handle, -20, ex | 0x80000); // WS_EX_LAYERED
                }
                else
                {
                    N.SetWindowLong(Handle, -20, ex & ~0x80000);
                }
                seeThruApplied = want;
                Invalidate();
            }
            catch { }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (SeeThrough) { return; }
            e.Graphics.Clear(Color.Black);
            try
            {
                using (var bmp = Wallpaper.Slice(Bounds))
                    if (bmp != null) e.Graphics.DrawImage(bmp, 0, 0);
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SeeThrough) { PresentLayered(); return; }
            PaintContent(e.Graphics);
        }

        int layeredLog;
        void PresentLayered()
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
            try
            {
                int ex = N.GetWindowLong(Handle, -20);
                if ((ex & 0x80000) == 0) N.SetWindowLong(Handle, -20, ex | 0x80000);
                using (var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        PaintContent(g);
                    }
                    UpdateRegion();
                    ApplyRegionAlpha(bmp);
                    IntPtr screen = N.GetDC(IntPtr.Zero);
                    IntPtr mem = N.CreateCompatibleDC(screen);
                    IntPtr hbmp = CreatePArgbHbitmap(bmp);
                    IntPtr old = N.SelectObject(mem, hbmp);
                    var dst = new N.POINT(Left, Top);
                    var size = new N.SIZE { cx = Width, cy = Height };
                    var src = new N.POINT(0, 0);
                    var blend = new N.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                    bool ulwOk = N.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, N.ULW_ALPHA);
                    if (!ulwOk || layeredLog < 3) { layeredLog++; Paths.LogLine("layered ok=" + ulwOk + " err=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + " size=" + Width + "x" + Height + " region=" + lastRegion + " ex=" + N.GetWindowLong(Handle, -20).ToString("X") + " pos=" + Left + "," + Top); }
                    N.SelectObject(mem, old);
                    N.DeleteObject(hbmp);
                    N.DeleteDC(mem);
                    N.ReleaseDC(IntPtr.Zero, screen);
                }
            }
            catch (Exception ex2) { Paths.LogLine("layered: " + ex2.Message); }
        }

        // 32bpp top-down DIB that keeps premultiplied alpha (GetHbitmap would drop it).
        static IntPtr CreatePArgbHbitmap(Bitmap bmp)
        {
            var bi = new N.BITMAPINFO();
            bi.bmiHeader.biSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(N.BITMAPINFOHEADER));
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

        // Keep the dock's click-through area: pixels outside the former window region become fully transparent.
        void ApplyRegionAlpha(Bitmap bmp)
        {
            if (lastRegion.IsEmpty) return;
            var fmt = System.Drawing.Imaging.PixelFormat.Format32bppPArgb;
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadWrite, fmt);
            int stride = data.Stride;
            var buf = new byte[stride * bmp.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            var keep = lastRegion;
            for (int y = 0; y < bmp.Height; y++)
            {
                bool rowIn = y >= keep.Top && y < keep.Bottom;
                for (int x = 0; x < bmp.Width; x++)
                {
                    if (rowIn && x >= keep.Left && x < keep.Right) continue;
                    int i = y * stride + x * 4;
                    buf[i] = buf[i + 1] = buf[i + 2] = buf[i + 3] = 0;
                }
            }
            if (dropCatch)
            {
                // 拖动期间整条底部区域给最低可见度的 alpha，放下才能落到程序坞窗口上
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        int i = y * stride + x * 4;
                        if (buf[i + 3] == 0) buf[i + 3] = 1;
                    }
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
            bmp.UnlockBits(data);
        }

        void PaintContent(Graphics g)
        {

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var plate = new RectangleF(plateX, plateY, plateW, plateH);
            using (var path = RoundRect(plate, S(18)))
            if (!SeeThrough)
            {
                using (var shadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0)))
                {
                    var sp = plate; sp.Offset(0, S(2)); sp.Inflate(S(2), S(2));
                    using (var shp = RoundRect(sp, S(20))) g.FillPath(shadow, shp);
                }
                using (var br = new SolidBrush(Look.DockTint)) g.FillPath(br, path);
                using (var pen = new Pen(Look.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255), Math.Max(1f, S(1)))) g.DrawPath(pen, path);
            }
            bool hasSep = Items.Any(i => i.Pinned) && Items.Any(i => !i.Pinned);
            bool sepDone = false;
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                if (hasSep && !sepDone && !it.Pinned)
                {
                    sepDone = true; // no divider line between pinned and running apps
                }
                if (draggingItem && i == dragIndex) continue;
                if (it.Icon != null) g.DrawImage(it.Icon, it.Rect);
                if (it.Running)
                {
                    float d = S(4.2f);
                    float cx = it.Rect.X + it.Rect.Width / 2;
                    float cy = plateY + plateH - S(padBottom) - d / 2 + S(1);
                    using (var b = new SolidBrush(Look.Dark ? Color.FromArgb(220, 235, 235, 240) : Color.FromArgb(210, 40, 40, 45))) g.FillEllipse(b, cx - d / 2, cy - d / 2, d, d);
                }
                // minimized windows are kept inside the app icon: a small stack mark at the icon's top-right
                int mini = it.Minimized.Count;
                if (mini > 0)
                {
                    float bs = S(15) * Math.Max(1f, it.Scale * 0.9f);
                    var badge = new RectangleF(it.Rect.Right - bs * 0.75f, it.Rect.Top - bs * 0.2f, bs, bs);
                    using (var b = new SolidBrush(Color.FromArgb(235, 255, 255, 255))) g.FillEllipse(b, badge);
                    using (var pen = new Pen(Color.FromArgb(160, 90, 90, 100), Math.Max(1f, S(0.8f)))) g.DrawEllipse(pen, badge);
                    string t = mini.ToString();
                    using (var f = new Font("Segoe UI", bs * 0.62f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(t, f, Brushes.Black, badge, sf);
                }
            }
            if (draggingItem && dragIndex >= 0 && dragIndex < Items.Count)
            {
                var it = Items[dragIndex];
                var pt = PointToClient(Cursor.Position);
                var r = new RectangleF(pt.X - it.Rect.Width / 2, pt.Y - it.Rect.Height / 2, it.Rect.Width, it.Rect.Height);
                if (it.Icon != null) g.DrawImage(it.Icon, r);
            }
            // 程序坞图标不再显示悬停名称：名称会挡住右键菜单，而且名称所在的那块区域
            // 会让程序坞窗口向上多露出一条底板背景（在打开的窗口上看像一条深色横条）。
            tooltipRect = RectangleF.Empty;
        }


        // ---------- mouse ----------
        int HitTest(Point p)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                var r = Items[i].Rect;
                // include the dot area below the icon
                if (p.X >= r.X - S(gap) / 2 && p.X <= r.Right + S(gap) / 2 && p.Y >= plateY && p.Y <= plateY + plateH) return i;
            }
            return -1;
        }

        void OnMove(object s, MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != hover && hover >= 0 && hover < Items.Count && dragIndex < 0)
            {
                // icons grow under the pointer; keep the current item while the pointer stays over its slot
                var hr = Items[hover].Rect;
                float m = S(gap) / 2 + S(6);
                if (e.X >= hr.X - m && e.X <= hr.Right + m && e.Y >= plateY - S(20) && e.Y <= plateY + plateH) h = hover;
            }
            if (dragIndex >= 0 && e.Button == MouseButtons.Left)
            {
                if (!draggingItem && (Math.Abs(e.X - dragStart.X) > S(6) || Math.Abs(e.Y - dragStart.Y) > S(6)))
                {
                    draggingItem = true;
                    preview.HideCards();
                }
                if (draggingItem)
                {
                    // pull out of the dock to remove
                    if (dragIndex < Items.Count && Items[dragIndex].Pinned && e.Y < plateY - S(70))
                    {
                        var it = Items[dragIndex];
                        Items.RemoveAt(dragIndex);
                        if (it.Pinned) DockLibrary.RemoveCopy(it.Path);
                        dragIndex = -1; draggingItem = false;
                        Save();
                        LayoutDock();
                        Cursor = Cursors.Default;
                        Invalidate();
                        return;
                    }
                    if (h >= 0 && h != dragIndex && h < Items.Count && Items[h].Pinned && Items[dragIndex].Pinned)
                    {
                        var it = Items[dragIndex];
                        Items.RemoveAt(dragIndex);
                        Items.Insert(h, it);
                        dragIndex = h;
                        Save();
                        LayoutIcons();
                    }
                    Invalidate();
                    return;
                }
            }
            if (h != hover)
            {
                hover = h;
                Invalidate();
                previewDelay.Stop();
                if (hover >= 0 && CanPreview(Items[hover]))
                {
                    previewClose.Stop();
                    // a preview is already open: switch to this app right away instead of closing and waiting again
                    if (preview.HasCards && previewFor != hover) ShowPreviewForHover();
                    else if (previewFor != hover) previewDelay.Start();
                }
                else if (preview.Visible && hover != previewFor)
                {
                    // passing over the gap between two running apps: keep the preview until the pointer reaches the next icon
                    bool gapInsidePlate = hover < 0 && e.Y >= plateY - S(20) && e.Y <= plateY + plateH && e.X >= plateX && e.X <= plateX + plateW;
                    if (!gapInsidePlate) previewClose.Start();
                }
            }
        }

        void ShowPreviewForHover()
        {
            if (hover < 0 || hover >= Items.Count) return;
            var it = Items[hover];
            var mins = PreviewWindows(it);
            if (mins.Count == 0) return;
            var r = it.Rect;
            var screenAnchor = new Rectangle((int)(Left + r.X), (int)(Top + r.Y), (int)r.Width, (int)r.Height);
            preview.ShowCards(it, mins, screenAnchor, (int)(Top + plateY));
            previewFor = hover;
            Invalidate();
        }

        static bool CanPreview(DockItem it)
        {
            return it != null && !it.IsApps && it.Windows.Count > 0;
        }

        // All windows of the app: visible ones first, then minimized ones.
        static List<AppWindow> PreviewWindows(DockItem it)
        {
            return it.Windows.Where(w => !w.Minimized).Concat(it.Windows.Where(w => w.Minimized)).ToList();
        }

        public void PreviewClosed() { previewFor = -1; Invalidate(); }

        public void PointerBackFromPreview()
        {
            previewClose.Stop();
        }

        public void PreviewPointerLeft()
        {
            previewClose.Start();
        }

        void OnDown(object s, MouseEventArgs e)
        {
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(Paths.DataDir, "dock-click.txt"), "down " + e.Location + " hit=" + HitTest(e.Location) + " " + DateTime.Now.ToString("HH:mm:ss")); } catch { }
            int i = HitTest(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                dragIndex = i;
                dragStart = e.Location;
                draggingItem = false;
            }
            else if (e.Button == MouseButtons.Right)
            {
                ShowMenu(i, e.Location);
            }
        }

        void OnUp(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int i = dragIndex;
            bool wasDrag = draggingItem;
            dragIndex = -1; draggingItem = false;
            if (wasDrag) { Invalidate(); return; }
            if (i < 0 || i >= Items.Count) return;
            Activate(Items[i]);
        }

        public void Activate(DockItem it)
        {
            preview.HideCards();
            if (it.IsApps) { AppLibrary.Toggle(this); return; }
            if (!it.Running)
            {
                Launch(it);
                return;
            }
            var visible = it.Windows.Where(w => !w.Minimized).ToList();
            var mini = it.Minimized;
            IntPtr fg = N.GetForegroundWindow();
            if (mini.Count > 0 && (visible.Count == 0 || mini.Count + visible.Count > 1))
            {
                // minimized windows are kept in the app's icon: expand them upward so one can be picked
                hover = Items.IndexOf(it);
                ShowPreviewForHover();
                if (visible.Count == 0 && mini.Count == 1 && !preview.HasCards) RestoreWindow(mini[0].Hwnd);
                return;
            }
            if (visible.Count > 0)
            {
                var target = visible.FirstOrDefault(w => w.Hwnd == fg) ?? visible[0];
                if (target.Hwnd == fg && visible.Count == 1)
                {
                    // already in front: nothing else to do
                    return;
                }
                N.SetForegroundWindow(target.Hwnd);
                return;
            }
            if (mini.Count == 1) RestoreWindow(mini[0].Hwnd);
        }

        void Launch(DockItem it)
        {
            try
            {
                it.Bounce = 0.001f;
                Process.Start(new ProcessStartInfo(it.Path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                it.Bounce = 0;
                MessageBox.Show("无法打开「" + it.Name + "」：\r\n" + ex.Message, "程序坞");
            }
        }

        public static void RestoreWindow(IntPtr h)
        {
            if (!N.IsWindow(h)) return;
            if (N.IsIconic(h)) N.ShowWindow(h, N.SW_RESTORE);
            N.SetForegroundWindow(h);
        }

        void ShowMenu(int i, Point at)
        {
            menuIndex = i;
            var items = new List<GlassItem>();
            if (i >= 0 && i < Items.Count)
            {
                var it = Items[i];
                if (!it.IsApps)
                {
                    items.Add(new GlassItem { Text = "打开", Click = delegate { if (menuIndex >= 0 && menuIndex < Items.Count) Activate(Items[menuIndex]); } });
                    if (RevealTarget(it) != null)
                    {
                        int ri = i;
                        items.Add(new GlassItem { Text = "打开文件所在位置", Click = delegate
                        {
                            if (ri >= 0 && ri < Items.Count && menuIndex == ri) RevealInExplorer(Items[ri]);
                        } });
                    }
                    if (it.Running)
                    {
                        items.Add(new GlassItem { Text = "显示窗口预览", Click = delegate { if (menuIndex >= 0) { hover = menuIndex; ShowPreviewForHover(); } } });
                        foreach (var w in it.Windows)
                        {
                            IntPtr hw = w.Hwnd;
                            items.Add(new GlassItem { Text = (w.Minimized ? "◇ " : "✓ ") + Trim(w.Title, 40), Click = delegate { RestoreWindow(hw); } });
                        }
                    }
                    items.Add(new GlassItem { Separator = true });
                    if (!it.Pinned)
                    {
                        items.Add(new GlassItem { Text = "在程序坞中保留", Click = delegate
                        {
                            if (menuIndex >= 0 && menuIndex < Items.Count)
                            {
                                var x = Items[menuIndex];
                                if (!string.IsNullOrEmpty(x.Path)) AddApp(x.Path);
                            }
                        } });
                    }
                    else
                    {
                        items.Add(new GlassItem { Text = "从程序坞中移除", Click = delegate
                        {
                            if (menuIndex >= 0 && menuIndex < Items.Count && Items[menuIndex].Pinned)
                            {
                                DockLibrary.RemoveCopy(Items[menuIndex].Path);
                                Items.RemoveAt(menuIndex);
                                Save(); RefreshWindows(); LayoutDock(); Invalidate();
                            }
                        } });
                    }
                    if (it.Running)
                    {
                        items.Add(new GlassItem { Text = "退出", Click = delegate
                        {
                            if (menuIndex >= 0 && menuIndex < Items.Count)
                                foreach (var w in Items[menuIndex].Windows) N.PostMessage(w.Hwnd, N.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        } });
                    }
                    items.Add(new GlassItem { Separator = true });
                }
            }
            items.Add(new GlassItem { Text = "从桌面添加应用…", Click = delegate { ShowDesktopAppsPicker(); } });
            items.Add(new GlassItem { Text = "添加应用…", Click = delegate { AddAppsDialog(); } });
            items.Add(new GlassItem { IsSlider = true });
            items.Add(new GlassItem { Text = "开机启动", IsToggle = true, Checked = AutoStart.IsEnabled, Click = delegate { AutoStart.Set(!AutoStart.IsEnabled()); } });
            items.Add(new GlassItem { Text = Look.DockHidden ? "显示程序坞" : "隐藏程序坞", Click = delegate { SetHidden(!Look.DockHidden); } });
            items.Add(new GlassItem { Text = "程序坞图标大小…", Click = delegate { DockSizePanel.ShowPanel(); } });
            items.Add(new GlassItem { Separator = true });
            items.Add(new GlassItem { Text = Program.HideTaskbarSetting ? "显示 Windows 任务栏" : "隐藏 Windows 任务栏", Click = delegate
            {
                Program.HideTaskbarSetting = !Program.HideTaskbarSetting;
                Program.SaveSettings();
                if (Program.HideTaskbarSetting) Program.HideTaskbar(); else Program.RestoreTaskbar();
            } });
            items.Add(new GlassItem { Text = "退出桌面栏（恢复任务栏）", Click = delegate { Program.Quit(); } });
            var sp = PointToScreen(at);
            GlassMenu.ShowMenu(items, new Point(sp.X, Math.Min(sp.Y, Top + (int)plateY - (int)S(6))), false, true);
        }

        // File to show for "打开文件所在位置": a .lnk shows its target when the target exists,
        // otherwise the shortcut file itself; an exe/file shows itself. null = nothing to show (store apps, missing paths).
        static string RevealTarget(DockItem it)
        {
            try
            {
                if (it == null || it.IsApps || string.IsNullOrEmpty(it.Path)) return null;
                string p = it.Path.Trim();
                if (p.StartsWith("macdesktop:", StringComparison.OrdinalIgnoreCase) || p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return null;
                if (DockLibrary.IsInside(p))
                {
                    // 独立副本：显示软件真正所在的位置，而不是副本文件夹
                    var lib = it.Lib ?? DockLibrary.Read(p);
                    string st = DockLibrary.StoredTarget(lib);
                    if (st != null) return st;
                    if (p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(p))
                    {
                        string rt = Shortcut.Resolve(p);
                        if (!string.IsNullOrEmpty(rt) && !string.Equals(rt, p, StringComparison.OrdinalIgnoreCase) && (File.Exists(rt) || Directory.Exists(rt))) return rt;
                    }
                    if (lib != null && !string.IsNullOrEmpty(lib.Source) && File.Exists(lib.Source)) return lib.Source;
                    return null;
                }
                if (!System.IO.Path.IsPathRooted(p)) return null;
                if (p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    string t = Shortcut.Resolve(p);
                    if (!string.IsNullOrEmpty(t) && !string.Equals(t, p, StringComparison.OrdinalIgnoreCase)
                        && (File.Exists(t) || Directory.Exists(t))) return t;
                    return File.Exists(p) ? p : null;
                }
                if (File.Exists(p) || Directory.Exists(p)) return p;
                // a pinned entry whose file moved: fall back to the resolved target if known
                if (!string.IsNullOrEmpty(it.Target) && System.IO.Path.IsPathRooted(it.Target) && File.Exists(it.Target)) return it.Target;
                return null;
            }
            catch { return null; }
        }

        static void RevealInExplorer(DockItem it)
        {
            string target = RevealTarget(it);
            if (target == null)
            {
                MessageBox.Show("找不到「" + (it != null ? it.Name : "") + "」的文件所在位置。", "程序坞");
                return;
            }
            try
            {
                string explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                Process.Start(new ProcessStartInfo(explorer, "/select,\"" + target + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开文件所在位置：\r\n" + ex.Message, "程序坞");
            }
        }

        static string Trim(string s, int n) { return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        public Rectangle IconScreenRect(DockItem it)
        {
            return new Rectangle((int)(Left + it.Rect.X), (int)(Top + it.Rect.Y), (int)it.Rect.Width, (int)it.Rect.Height);
        }
    }

    static class Wallpaper
    {
        static Bitmap cache;
        static string cachePath;
        static DateTime cacheTime;

        public static Bitmap Current()
        {
            try
            {
                string p = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string;
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) return null;
                var t = File.GetLastWriteTimeUtc(p);
                if (cache == null || p != cachePath || t != cacheTime)
                {
                    using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read))
                    using (var img = Image.FromStream(fs))
                        cache = new Bitmap(img);
                    cachePath = p; cacheTime = t;
                }
                return cache;
            }
            catch { return null; }
        }

        // Returns the part of the wallpaper (fill mode) under the given screen rectangle.
        public static Bitmap Slice(Rectangle screenRect)
        {
            var wp = Current();
            if (wp == null) return null;
            var scr = Screen.PrimaryScreen.Bounds;
            var bmp = new Bitmap(screenRect.Width, screenRect.Height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float scale = Math.Max((float)scr.Width / wp.Width, (float)scr.Height / wp.Height);
                float dw = wp.Width * scale, dh = wp.Height * scale;
                float ox = scr.Left + (scr.Width - dw) / 2, oy = scr.Top + (scr.Height - dh) / 2;
                g.DrawImage(wp, new RectangleF(ox - screenRect.Left, oy - screenRect.Top, dw, dh));
            }
            return bmp;
        }
    }
}
