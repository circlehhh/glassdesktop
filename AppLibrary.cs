using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MacDesktop
{
    // 「应用」页面里的一个快捷方式。内容独立保存在 %APPDATA%\MacBookDesktop\apps-library\<Id>\，
    // 与桌面上的原快捷方式无关：桌面上的快捷方式被删除后，这里仍能打开和删除。
    class LibEntry
    {
        public string Id;
        public string Name;
        public string Launch;      // 独立保存的启动文件（复制的 .lnk/.url/.exe，或生成的 .lnk）
        public string Target;      // 目标程序
        public string Args;
        public string WorkDir;
        public string Source;      // 添加时的来源路径（仅用于去重）
        public string Dir;
        public Bitmap Icon;
    }

    static class AppLibraryStore
    {
        public static string Root { get { return Path.Combine(Paths.DataDir, "apps-library"); } }
        static string IndexFile { get { return Path.Combine(Root, "index.txt"); } }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkCo { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr pfd, uint flags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder icon, int cch, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icon, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string rel, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
        interface IPersistFile
        {
            void GetClassID(out Guid id);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
        }

        static string Clean(string s)
        {
            if (s == null) return "";
            return s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        public static List<LibEntry> Load()
        {
            var list = new List<LibEntry>();
            try
            {
                Directory.CreateDirectory(Root);
                if (!File.Exists(IndexFile)) { Seed(list); SaveIndex(list); return list; }
                bool changed = false;
                foreach (var line in File.ReadAllLines(IndexFile, Encoding.UTF8))
                {
                    if (line.Trim().Length == 0) continue;
                    var p = line.Split('\t');
                    if (p.Length < 2) continue;
                    var e = new LibEntry { Id = p[0], Name = p[1] };
                    e.Launch = p.Length > 2 ? p[2] : "";
                    e.Target = p.Length > 3 ? p[3] : "";
                    e.Args = p.Length > 4 ? p[4] : "";
                    e.WorkDir = p.Length > 5 ? p[5] : "";
                    e.Source = p.Length > 6 ? p[6] : "";
                    e.Dir = Path.Combine(Root, e.Id);
                    // 条目如果仍指向桌面等外部文件，迁移为独立保存
                    if (!IsInsideStore(e.Launch) || !File.Exists(e.Launch))
                    {
                        string src = File.Exists(e.Launch) ? e.Launch : (File.Exists(e.Source) ? e.Source : null);
                        if (src != null)
                        {
                            try { FillFromSource(e, src); changed = true; Paths.LogLine("apps-library migrated: " + e.Name); }
                            catch (Exception ex) { Paths.LogLine("apps-library migrate failed " + e.Name + ": " + ex.Message); }
                        }
                    }
                    LoadIcon(e);
                    list.Add(e);
                }
                if (changed) SaveIndex(list);
            }
            catch (Exception ex) { Paths.LogLine("apps-library load: " + ex.Message); }
            return list;
        }

        static bool IsInsideStore(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            try { return Path.GetFullPath(p).StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // 第一次使用：把原来「应用」页面自动列出的开始菜单和桌面应用各自独立保存一份
        static void Seed(List<LibEntry> list)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dirs = new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.Desktop) };
            var found = new List<string>();
            foreach (var dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                IEnumerable<string> files;
                try { files = Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories); } catch { continue; }
                foreach (var f in files)
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".lnk" && ext != ".url") continue;
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (name.Contains("卸载") || name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (!seen.Add(name)) continue;
                    found.Add(f);
                }
            }
            found.Sort((a, b) => string.Compare(Path.GetFileNameWithoutExtension(a), Path.GetFileNameWithoutExtension(b), StringComparison.CurrentCultureIgnoreCase));
            foreach (var f in found)
            {
                try { list.Add(Create(f)); } catch (Exception ex) { Paths.LogLine("apps-library seed " + f + ": " + ex.Message); }
            }
            Paths.LogLine("apps-library seeded " + list.Count);
        }

        public static void SaveIndex(List<LibEntry> list)
        {
            try
            {
                Directory.CreateDirectory(Root);
                var lines = list.Select(e => string.Join("\t", new[] { e.Id, Clean(e.Name), Clean(e.Launch), Clean(e.Target), Clean(e.Args), Clean(e.WorkDir), Clean(e.Source) }));
                File.WriteAllLines(IndexFile, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Paths.LogLine("apps-library save: " + ex.Message); }
        }

        public static LibEntry Create(string src)
        {
            var e = new LibEntry { Id = DateTime.Now.Ticks.ToString("x") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) };
            e.Dir = Path.Combine(Root, e.Id);
            Directory.CreateDirectory(e.Dir);
            e.Name = Path.GetFileNameWithoutExtension(src);
            e.Source = src;
            FillFromSource(e, src);
            try
            {
                using (var bmp = Shortcut.LoadIcon(src, 128))
                    if (bmp != null) bmp.Save(Path.Combine(e.Dir, "icon.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            catch { }
            LoadIcon(e);
            return e;
        }

        static void FillFromSource(LibEntry e, string src)
        {
            Directory.CreateDirectory(e.Dir);
            string ext = Path.GetExtension(src).ToLowerInvariant();
            e.Target = ""; e.Args = ""; e.WorkDir = "";
            if (ext == ".lnk")
            {
                string dst = Path.Combine(e.Dir, "launch.lnk");
                if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(src, dst, true);
                e.Launch = dst;
                ReadLnk(src, e);
            }
            else if (ext == ".url")
            {
                string dst = Path.Combine(e.Dir, "launch.url");
                if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(src, dst, true);
                e.Launch = dst;
                try
                {
                    foreach (var l in File.ReadAllLines(src))
                        if (l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) e.Target = l.Substring(4).Trim();
                }
                catch { }
            }
            else if (ext == ".exe" && new FileInfo(src).Length < 20 * 1024 * 1024)
            {
                string dst = Path.Combine(e.Dir, "launch.exe");
                if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(src, dst, true);
                e.Launch = dst;
                e.Target = src;
            }
            else
            {
                e.Target = src;
                string dst = Path.Combine(e.Dir, "launch.lnk");
                WriteLnk(dst, src, "", Path.GetDirectoryName(src) ?? "");
                e.Launch = dst;
            }
        }

        static void ReadLnk(string lnk, LibEntry e)
        {
            try
            {
                var sl = (IShellLinkW)new ShellLinkCo();
                ((IPersistFile)sl).Load(lnk, 0);
                var sb = new StringBuilder(1024);
                sl.GetPath(sb, sb.Capacity, IntPtr.Zero, 4 /* SLGP_RAWPATH */);
                e.Target = Environment.ExpandEnvironmentVariables(sb.ToString());
                sb = new StringBuilder(2048); sl.GetArguments(sb, sb.Capacity); e.Args = sb.ToString();
                sb = new StringBuilder(1024); sl.GetWorkingDirectory(sb, sb.Capacity); e.WorkDir = Environment.ExpandEnvironmentVariables(sb.ToString());
            }
            catch (Exception ex) { Paths.LogLine("apps-library read lnk: " + ex.Message); }
        }

        static void WriteLnk(string lnk, string target, string args, string workDir)
        {
            var sl = (IShellLinkW)new ShellLinkCo();
            sl.SetPath(target);
            if (!string.IsNullOrEmpty(args)) sl.SetArguments(args);
            if (!string.IsNullOrEmpty(workDir)) sl.SetWorkingDirectory(workDir);
            ((IPersistFile)sl).Save(lnk, true);
        }

        static void LoadIcon(LibEntry e)
        {
            try
            {
                string ip = Path.Combine(e.Dir, "icon.png");
                if (File.Exists(ip))
                {
                    using (var fs = new FileStream(ip, FileMode.Open, FileAccess.Read))
                    using (var img = Image.FromStream(fs))
                        e.Icon = new Bitmap(img);
                    return;
                }
            }
            catch { }
            try
            {
                string p = !string.IsNullOrEmpty(e.Launch) && File.Exists(e.Launch) ? e.Launch : e.Target;
                if (!string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))) e.Icon = Shortcut.LoadIcon(p, 128);
            }
            catch { }
            if (e.Icon == null)
            {
                e.Icon = new Bitmap(64, 64);
                using (var g = Graphics.FromImage(e.Icon)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillEllipse(Brushes.LightGray, 2, 2, 60, 60); }
            }
        }

        public static void Launch(LibEntry e)
        {
            if (!string.IsNullOrEmpty(e.Launch) && File.Exists(e.Launch))
            {
                Process.Start(new ProcessStartInfo(e.Launch) { UseShellExecute = true });
                return;
            }
            if (!string.IsNullOrEmpty(e.Target))
            {
                var psi = new ProcessStartInfo(e.Target) { UseShellExecute = true };
                if (!string.IsNullOrEmpty(e.Args)) psi.Arguments = e.Args;
                if (!string.IsNullOrEmpty(e.WorkDir) && Directory.Exists(e.WorkDir)) psi.WorkingDirectory = e.WorkDir;
                Process.Start(psi);
                try
                {
                    Directory.CreateDirectory(e.Dir);
                    string dst = Path.Combine(e.Dir, "launch.lnk");
                    WriteLnk(dst, e.Target, e.Args, e.WorkDir);
                    e.Launch = dst;
                }
                catch { }
                return;
            }
            throw new Exception("找不到「" + e.Name + "」的启动目标");
        }

        public static void Remove(LibEntry e)
        {
            // 只删自己保存的副本，不动桌面文件
            try { if (e.Dir != null && IsInsideStore(e.Dir) && Directory.Exists(e.Dir)) Directory.Delete(e.Dir, true); }
            catch (Exception ex) { Paths.LogLine("apps-library remove: " + ex.Message); }
        }

        public static bool IsAppFile(string f)
        {
            if (Directory.Exists(f)) return false;
            string ext = Path.GetExtension(f).ToLowerInvariant();
            return ext == ".lnk" || ext == ".exe" || ext == ".url" || ext == ".appref-ms";
        }
    }

    // 「应用」页面：可从桌面拖入快捷方式添加，点击打开，右键「从应用中移除」。
    // 页面保持打开，只有点击桌面空白处或再点程序坞的「应用」图标时关闭。
    class AppLibrary : Form
    {
        static AppLibrary current;
        DockBar dock;
        float Dpi;
        List<LibEntry> apps = new List<LibEntry>();
        TextBox search = new TextBox();
        Panel grid = new Panel();
        List<LibEntry> shown = new List<LibEntry>();
        int hover = -1;
        float cellW, cellH, iconS;
        int cols = 7;
        Font nameFont;
        ContextMenuStrip menu = new ContextMenuStrip();
        bool dropHover;
        DesktopClickWatch watch;

        public static bool IsOpen { get { return current != null && !current.IsDisposed && current.Visible; } }

        public static void Toggle(DockBar d)
        {
            if (IsOpen) { current.Close(); current = null; return; }
            current = new AppLibrary(d);
            current.CaptureBackdrop();
            current.Show();
            current.Activate();
        }

        public static void CloseIfOpen()
        {
            try { if (IsOpen) { current.Close(); current = null; } } catch { }
        }

        AppLibrary(DockBar d)
        {
            dock = d;
            Dpi = d.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "应用";
            // 玻璃拟态（t111/t112）：分层窗口按像素 alpha 呈现。背景是背后桌面的模糊图 + 白色 12% 填充，圆角 20，
            // 不加发光描边（t113）。圆角外的角给 alpha=1：看不见，但点击、拖放仍落在页面上，不会穿到桌面。
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            var scr = Screen.PrimaryScreen.Bounds;
            int w = (int)(scr.Width * 0.72), h = (int)(scr.Height * 0.70);
            Bounds = new Rectangle(scr.Left + (scr.Width - w) / 2, scr.Top + (scr.Height - h) / 2, w, h);
            BackColor = Color.Black;
            nameFont = new Font("Microsoft YaHei UI", 12f * Dpi, GraphicsUnit.Pixel);
            search.Font = new Font("Microsoft YaHei UI", 13f * Dpi, GraphicsUnit.Pixel);
            search.BorderStyle = BorderStyle.None;
            search.Width = (int)S(280);
            search.Location = new Point((Width - search.Width) / 2, (int)S(22));
            searchRect = new Rectangle(search.Location, new Size(search.Width, search.Height + (int)S(8)));
            search.TextChanged += delegate { Filter(); };
            // 搜索框单独做成一个小的顶层窗口，贴在页面上方，这样分层窗口不影响输入
            grid.Location = new Point((int)S(20), (int)S(64));
            grid.Size = new Size(Width - (int)S(40), Height - (int)S(84));
            grid.BackColor = BackColor;
            grid.AutoScroll = true;
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(grid, true, null);
            grid.Paint += PaintGrid;
            grid.MouseMove += delegate(object s, MouseEventArgs e) { int i = Hit(e.Location); if (i != hover) { hover = i; Invalidate(); } };
            grid.MouseLeave += delegate { hover = -1; Invalidate(); };
            grid.MouseClick += OnGridClick;
            grid.Visible = false; // 只用来保存尺寸和滚动位置，图标由页面自己画
            Controls.Add(grid);
            var gh = grid.Handle; // 创建句柄，滚动位置才能生效

            AllowDrop = true;
            grid.AllowDrop = true;
            search.AllowDrop = true;
            DragEnter += OnDragEnter; DragOver += OnDragEnter; DragDrop += OnDragDrop;
            grid.DragEnter += OnDragEnter; grid.DragOver += OnDragEnter; grid.DragDrop += OnDragDrop;
            search.DragEnter += OnDragEnter; search.DragOver += OnDragEnter; search.DragDrop += OnDragDrop;
            DragLeave += delegate { dropHover = false; Invalidate(); };
            grid.DragLeave += delegate { dropHover = false; Invalidate(); };

            // 不再因为失去焦点而关闭
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
            apps = AppLibraryStore.Load();
            Filter();
            MouseMove += delegate(object s, MouseEventArgs e) { int i = Hit(ToGrid(e.Location)); if (i != hover) { hover = i; Invalidate(); } };
            MouseLeave += delegate { hover = -1; Invalidate(); };
            MouseClick += delegate(object s, MouseEventArgs e) { OnGridClick(s, new MouseEventArgs(e.Button, e.Clicks, e.X - grid.Left, e.Y - grid.Top, e.Delta)); };
            MouseWheel += delegate(object s, MouseEventArgs e)
            {
                int y = -grid.AutoScrollPosition.Y - Math.Sign(e.Delta) * (int)cellH;
                int max = Math.Max(0, grid.AutoScrollMinSize.Height - grid.Height);
                y = Math.Max(0, Math.Min(max, y));
                grid.AutoScrollPosition = new Point(0, y);
                hover = -1;
                Invalidate();
            };
            Load += delegate
            {
                searchHost = new SearchHost(this, search);
                searchHost.Show(this);
                PlaceSearch();
                search.Focus();
                watch = new DesktopClickWatch(this);
                Present();
            };
            LocationChanged += delegate { PlaceSearch(); };
            VisibleChanged += delegate { if (searchHost != null && !searchHost.IsDisposed) searchHost.Visible = Visible; };
            FormClosed += delegate { if (watch != null) { watch.Dispose(); watch = null; } if (searchHost != null && !searchHost.IsDisposed) searchHost.Close(); if (backdrop != null) { backdrop.Dispose(); backdrop = null; } if (current == this) current = null; };
        }

        float S(float v) { return v * Dpi; }

        SearchHost searchHost;
        Rectangle searchRect;
        Bitmap backdrop;

        // 在页面显示之前截取背后的屏幕并模糊，作为磨砂玻璃底图
        internal void CaptureBackdrop()
        {
            try
            {
                var old = backdrop;
                backdrop = Backdrop.Grab(Bounds, IntPtr.Zero);
                if (backdrop == null) backdrop = Glass.BlurredWallpaper(Bounds);
                if (old != null) old.Dispose();
            }
            catch (Exception ex) { Paths.LogLine("apps-library backdrop: " + ex.Message); }
        }

        Point ToGrid(Point p) { return new Point(p.X - grid.Left, p.Y - grid.Top); }

        void PlaceSearch()
        {
            if (searchHost == null || searchHost.IsDisposed) return;
            // t113：搜索框窗口铺满整个圆角底，并裁成同样的圆角，不再露出底色不同的一圈亮边
            searchHost.Bounds = new Rectangle(Left + searchRect.X, Top + searchRect.Y, searchRect.Width, searchRect.Height);
            StyleSearch();
        }

        // 搜索框是独立小窗口，不能真正透明：取玻璃底图在搜索框位置的平均色，作为它的底色，看起来和玻璃融为一体
        void StyleSearch()
        {
            try
            {
                Color c = Color.FromArgb(60, 80, 130);
                if (backdrop != null)
                {
                    var rc = searchRect;
                    rc.Intersect(new Rectangle(0, 0, backdrop.Width, backdrop.Height));
                    long r0 = 0, g0 = 0, b0 = 0, n = 0;
                    for (int y = rc.Top; y < rc.Bottom; y += 4)
                        for (int x = rc.Left; x < rc.Right; x += 4)
                        { var p = backdrop.GetPixel(x, y); r0 += p.R; g0 += p.G; b0 += p.B; n++; }
                    if (n > 0) c = Color.FromArgb((int)(r0 / n), (int)(g0 / n), (int)(b0 / n));
                }
                // 叠加白色 12%
                Color m = Color.FromArgb((int)(c.R * 0.88 + 255 * 0.12), (int)(c.G * 0.88 + 255 * 0.12), (int)(c.B * 0.88 + 255 * 0.12));
                search.ForeColor = Color.White;
                // t113：搜索框底色直接用页面玻璃在这里的颜色（模糊底图 + 白色 12%），和周围完全一致，不出现边缘亮圈
                Bitmap bg = new Bitmap(Math.Max(1, searchRect.Width), Math.Max(1, searchRect.Height));
                using (var g = Graphics.FromImage(bg))
                {
                    if (backdrop != null) g.DrawImage(backdrop, new Rectangle(0, 0, bg.Width, bg.Height), searchRect, GraphicsUnit.Pixel);
                    else g.Clear(Color.FromArgb(255, 30, 40, 70));
                    using (var b = new SolidBrush(Color.FromArgb(31, 255, 255, 255))) g.FillRectangle(b, 0, 0, bg.Width, bg.Height);
                }
                var oldBg = searchHost.BackgroundImage;
                searchHost.BackgroundImage = bg;
                search.BackColor = bg.GetPixel(bg.Width / 2, bg.Height / 2);
                searchHost.BackColor = search.BackColor;
                if (oldBg != null) oldBg.Dispose();
                int d = Math.Max(2, searchRect.Height);
                IntPtr rgn = N.CreateRoundRectRgn(0, 0, searchRect.Width + 1, searchRect.Height + 1, d, d);
                N.SetWindowRgn(searchHost.Handle, rgn, true);
            }
            catch { }
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80; return cp; } // WS_EX_LAYERED, WS_EX_TOOLWINDOW
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e) { Present(); }

        // 分层窗口不一定会收到 WM_PAINT：拖入、移除、搜索、悬停后直接重画，避免页面停留在旧画面
        protected override void OnInvalidated(InvalidateEventArgs e) { base.OnInvalidated(e); if (IsHandleCreated && Visible) Present(); }

        // 菜单弹出时也要重画
        internal void RefreshLayer() { Present(); }


        void OnDragEnter(object s, DragEventArgs e)
        {
            bool ok = e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effect = ok ? DragDropEffects.Copy : DragDropEffects.None;
            if (ok && !dropHover) { dropHover = true; Invalidate(); }
        }

        void OnDragDrop(object s, DragEventArgs e)
        {
            dropHover = false;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            int added = 0;
            foreach (var f in files)
            {
                try
                {
                    if (!AppLibraryStore.IsAppFile(f)) continue;
                    string name = Path.GetFileNameWithoutExtension(f);
                    bool dup = apps.Any(a => string.Equals(a.Name, name, StringComparison.CurrentCultureIgnoreCase)
                        || string.Equals(a.Source, f, StringComparison.OrdinalIgnoreCase));
                    if (dup) { Paths.LogLine("apps-library drop duplicate: " + f); continue; }
                    apps.Add(AppLibraryStore.Create(f));
                    added++;
                    Paths.LogLine("apps-library drop: " + f);
                }
                catch (Exception ex) { Paths.LogLine("apps-library drop failed " + f + ": " + ex.Message); }
            }
            if (added > 0)
            {
                apps.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                AppLibraryStore.SaveIndex(apps);
                search.Text = "";
                Filter();
            }
            Invalidate();
            try { Activate(); } catch { }
        }

        void PaintDropBorder(Graphics g)
        {
            if (dropHover)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Color.FromArgb(10, 132, 255), S(4)))
                using (var p = DockBar.RoundRect(new RectangleF(S(3), S(3), Width - S(6), Height - S(6)), S(20)))
                    g.DrawPath(pen, p);
            }
        }


        // 把页面画到带 alpha 的位图上再交给分层窗口：背景 alpha=1，图标和文字不透明。
        void Present()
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
                        // 整个矩形（含圆角外的角）都给 alpha=1：看不见，但点击、拖放都落在页面上，不会穿到桌面
                        g.Clear(Color.FromArgb(1, 0, 0, 0));
                        PaintGlass(g);
                        PaintGridOn(g);
                        PaintDropBorder(g);
                    }
                    IntPtr screen = N.GetDC(IntPtr.Zero);
                    IntPtr mem = N.CreateCompatibleDC(screen);
                    IntPtr hbmp = CreatePArgbHbitmap(bmp);
                    IntPtr old = N.SelectObject(mem, hbmp);
                    var dst = new N.POINT(Left, Top);
                    var size = new N.SIZE { cx = Width, cy = Height };
                    var src = new N.POINT(0, 0);
                    var blend = new N.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                    bool ok = N.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, N.ULW_ALPHA);
                    if (!ok) Paths.LogLine("apps-library layered failed err=" + Marshal.GetLastWin32Error());
                    N.SelectObject(mem, old);
                    N.DeleteObject(hbmp);
                    N.DeleteDC(mem);
                    N.ReleaseDC(IntPtr.Zero, screen);
                }
            }
            catch (Exception ex2) { Paths.LogLine("apps-library layered: " + ex2.Message); }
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

        // 磨砂玻璃底：模糊背景 + rgba(255,255,255,.12)，圆角 20（按 DPI 缩放），抗锯齿边缘，不描边、不发光
        void PaintGlass(Graphics g)
        {
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var path = DockBar.RoundRect(new RectangleF(0, 0, Width, Height), S(20)))
            {
                g.SetClip(path);
                if (backdrop != null) g.DrawImage(backdrop, new Rectangle(0, 0, Width, Height));
                else g.Clear(Color.FromArgb(255, 30, 40, 70));
                using (var b = new SolidBrush(Color.FromArgb(31, 255, 255, 255))) g.FillRectangle(b, 0, 0, Width, Height);
            }
            g.Restore(st);
        }

        // 搜索框底：白色 10% 的圆角小块，不描边
        void PaintSearchField(Graphics g)
        {
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = DockBar.RoundRect(new RectangleF(searchRect.X, searchRect.Y, searchRect.Width, searchRect.Height), searchRect.Height / 2f))
            using (var b = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
                g.FillPath(b, p);
            g.Restore(st);
        }

        void Filter()
        {
            string q = search.Text.Trim();
            shown = q.Length == 0 ? apps.ToList() : apps.Where(a => a.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            cellW = S(120); cellH = S(118); iconS = S(60);
            cols = Math.Max(1, (int)((grid.Width - S(20)) / cellW));
            int rows = (shown.Count + cols - 1) / cols;
            grid.AutoScrollMinSize = new Size(0, (int)(rows * cellH + S(10)));
            Invalidate();
        }

        RectangleF CellRect(int i)
        {
            int c = i % cols, r = i / cols;
            float off = (grid.Width - S(20) - cols * cellW) / 2;
            return new RectangleF(S(10) + off + c * cellW, S(6) + r * cellH + grid.AutoScrollPosition.Y, cellW, cellH);
        }

        int Hit(Point p)
        {
            for (int i = 0; i < shown.Count; i++) if (CellRect(i).Contains(p)) return i;
            return -1;
        }

        void PaintGrid(object s, PaintEventArgs e) { Present(); }

        void PaintGridOn(Graphics g0)
        {
            var state = g0.Save();
            g0.TranslateTransform(grid.Left, grid.Top);
            g0.SetClip(new Rectangle(0, 0, grid.Width, grid.Height));
            var g = g0;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            if (shown.Count == 0)
            {
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    DrawLabel(g, "把桌面上的软件快捷方式拖到这里即可添加", new RectangleF(0, 0, grid.Width, S(80)), sf);
            }
            for (int i = 0; i < shown.Count; i++)
            {
                var c = CellRect(i);
                if (c.Bottom < 0 || c.Top > grid.Height) continue;
                if (i == hover) using (var p = DockBar.RoundRect(RectangleF.Inflate(c, -S(6), -S(4)), S(12))) using (var b = new SolidBrush(Color.FromArgb(70, 255, 255, 255))) g.FillPath(b, p);
                var a = shown[i];
                if (a.Icon != null) g.DrawImage(a.Icon, c.X + (c.Width - iconS) / 2, c.Y + S(10), iconS, iconS);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter })
                    DrawLabel(g, a.Name, new RectangleF(c.X + S(4), c.Y + S(16) + iconS, c.Width - S(8), S(36)), sf);
            }
            g0.Restore(state);
        }

        // t114：应用页面里的软件名称只用纯白色文字，不描边、不加阴影或光晕
        void DrawLabel(Graphics g, string text, RectangleF r, StringFormat sf)
        {
            g.DrawString(text, nameFont, Brushes.White, r, sf);
        }

        void OnGridClick(object s, MouseEventArgs e)
        {
            int i = Hit(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (i < 0) return;
                var a = shown[i];
                menu.Items.Clear();
                var open = new ToolStripMenuItem("打开");
                open.Click += delegate { Open(a); };
                menu.Items.Add(open);
                var add = new ToolStripMenuItem("添加到程序坞");
                add.Click += delegate { try { dock.AddApp(!string.IsNullOrEmpty(a.Target) && (File.Exists(a.Target) || Directory.Exists(a.Target)) ? a.Target : a.Launch); } catch { } };
                menu.Items.Add(add);
                menu.Items.Add(new ToolStripSeparator());
                var rm = new ToolStripMenuItem("从应用中移除");
                rm.Click += delegate { Remove(a); };
                menu.Items.Add(rm);
                menu.Show(this, new Point(e.X + grid.Left, e.Y + grid.Top));
                return;
            }
            if (i < 0) return;
            Open(shown[i]);
        }

        void Remove(LibEntry a)
        {
            apps.Remove(a);
            AppLibraryStore.Remove(a);
            AppLibraryStore.SaveIndex(apps);
            Paths.LogLine("apps-library removed: " + a.Name);
            Filter();
        }

        void Open(LibEntry a)
        {
            // 打开后页面保持打开
            try { AppLibraryStore.Launch(a); Paths.LogLine("apps-library open: " + a.Name + " via " + a.Launch); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "应用"); }
        }
    }

    // 监听全局鼠标按下：点在桌面空白处（不是桌面图标上）时关闭「应用」页面。
    class DesktopClickWatch : IDisposable
    {
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(N.POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref N.POINT p);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, UIntPtr s, uint t, uint pr);
        [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr a, UIntPtr s, uint t);
        [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, UIntPtr s, out UIntPtr r);
        [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, UIntPtr s, out UIntPtr r);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential)]
        struct MSLLHOOKSTRUCT { public N.POINT pt; public uint mouseData, flags, time; public UIntPtr extra; }

        IntPtr hook;
        HookProc proc;
        AppLibrary lib;
        Timer defer = new Timer();
        Point pending;

        public DesktopClickWatch(AppLibrary l)
        {
            lib = l;
            proc = Callback;
            hook = SetWindowsHookEx(14 /* WH_MOUSE_LL */, proc, IntPtr.Zero, 0);
            defer.Interval = 30;
            defer.Tick += delegate { defer.Stop(); Check(pending); };
        }

        IntPtr Callback(int code, IntPtr w, IntPtr l)
        {
            try
            {
                int msg = w.ToInt32();
                if (code >= 0 && msg == 0x0201) // 左键按下
                {
                    var hs = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(MSLLHOOKSTRUCT));
                    pending = new Point(hs.pt.x, hs.pt.y);
                    defer.Stop(); defer.Start();
                }
            }
            catch { }
            return CallNextHookEx(hook, code, w, l);
        }

        void Check(Point p)
        {
            try
            {
                if (lib == null || lib.IsDisposed || !lib.Visible) return;
                if (lib.Bounds.Contains(p)) return;
                IntPtr h = WindowFromPoint(new N.POINT(p.X, p.Y));
                if (h == IntPtr.Zero) return;
                var sb = new StringBuilder(128);
                N.GetClassName(h, sb, 128);
                string cls = sb.ToString();
                bool empty = false;
                if (cls == "SysListView32")
                {
                    IntPtr par = GetParent(h);
                    var pb = new StringBuilder(128); N.GetClassName(par, pb, 128);
                    if (pb.ToString() == "SHELLDLL_DefView") empty = !HitDesktopIcon(h, p);
                }
                else if (cls == "SHELLDLL_DefView" || cls == "Progman" || cls == "WorkerW") empty = true;
                if (empty)
                {
                    Paths.LogLine("apps-library close: desktop blank click at " + p.X + "," + p.Y);
                    AppLibrary.CloseIfOpen();
                }
            }
            catch { }
        }

        // 跨进程 LVM_HITTEST：判断点击处是否落在某个桌面图标上
        static bool HitDesktopIcon(IntPtr lv, Point screen)
        {
            uint pid; N.GetWindowThreadProcessId(lv, out pid);
            IntPtr hp = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
            if (hp == IntPtr.Zero) return false;
            IntPtr mem = IntPtr.Zero;
            try
            {
                var cp = new N.POINT(screen.X, screen.Y);
                ScreenToClient(lv, ref cp);
                mem = VirtualAllocEx(hp, IntPtr.Zero, (UIntPtr)64, 0x3000, 4);
                if (mem == IntPtr.Zero) return false;
                byte[] info = new byte[24];
                BitConverter.GetBytes(cp.x).CopyTo(info, 0);
                BitConverter.GetBytes(cp.y).CopyTo(info, 4);
                UIntPtr n;
                WriteProcessMemory(hp, mem, info, (UIntPtr)info.Length, out n);
                IntPtr res;
                N.SendMessageTimeout(lv, 0x1012 /* LVM_HITTEST */, IntPtr.Zero, mem, 2, 500, out res);
                byte[] outb = new byte[16];
                ReadProcessMemory(hp, mem, outb, (UIntPtr)outb.Length, out n);
                int item = BitConverter.ToInt32(outb, 12);
                return item >= 0;
            }
            finally
            {
                if (mem != IntPtr.Zero) VirtualFreeEx(hp, mem, UIntPtr.Zero, 0x8000);
                CloseHandle(hp);
            }
        }

        public void Dispose()
        {
            defer.Stop(); defer.Dispose();
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        }
    }

    // 「应用」页面的搜索框：独立的小顶层窗口，跟随页面移动，随页面关闭。
    class SearchHost : Form
    {
        AppLibrary lib;
        public SearchHost(AppLibrary l, TextBox box)
        {
            lib = l;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.White;
            search = box;
            Controls.Add(box);
            Resize += delegate { LayoutSearch(); };
            HandleCreated += delegate { LayoutSearch(); };
        }
        TextBox search;
        internal void LayoutSearch()
        {
            // 输入框在圆角底里左右留边、上下居中
            int pad = Math.Max(4, (int)Math.Round(14.0 * 2));
            search.SetBounds(pad, Math.Max(0, (ClientSize.Height - search.PreferredHeight) / 2), Math.Max(10, ClientSize.Width - pad * 2), search.PreferredHeight);
        }
        protected override bool ShowWithoutActivation { get { return false; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; }
        }
    }
}
