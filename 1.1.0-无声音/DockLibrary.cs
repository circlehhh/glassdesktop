using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MacDesktop
{
    // 程序坞里一个固定项的独立副本，保存在 %APPDATA%\MacBookDesktop\dock-library\<Id>\。
    // 与桌面上的原快捷方式无关：桌面上的快捷方式被删除后，程序坞里的图标仍能显示和打开。
    class DockLibEntry
    {
        public string Id;
        public string Name;        // 显示名称
        public string Launch;      // 独立保存的启动文件
        public string Target;      // 目标程序
        public string Args;
        public string WorkDir;
        public string Source;      // 加入程序坞时的来源路径
        public string Dir;
        public string IconFile { get { return Path.Combine(Dir, "icon.png"); } }
    }

    static class DockLibrary
    {
        public static string Root { get { return Path.Combine(Paths.DataDir, "dock-library"); } }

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

        public static bool IsInside(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            try { return Path.GetFullPath(p).StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // 这类项目不做独立副本：内置项、文件夹
        public static bool ShouldStore(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            if (p.StartsWith("macdesktop:", StringComparison.OrdinalIgnoreCase)) return false;
            try { if (Directory.Exists(p)) return false; } catch { }
            return true;
        }

        static string Clean(string s)
        {
            if (s == null) return "";
            return s.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        static string SafeName(string n)
        {
            if (string.IsNullOrEmpty(n)) n = "launch";
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n;
        }

        static string InfoFile(string dir) { return Path.Combine(dir, "info.txt"); }

        static void WriteInfo(DockLibEntry e)
        {
            var lines = new[]
            {
                "Name=" + Clean(e.Name),
                "Launch=" + Clean(e.Launch),
                "Target=" + Clean(e.Target),
                "Args=" + Clean(e.Args),
                "WorkDir=" + Clean(e.WorkDir),
                "Source=" + Clean(e.Source),
            };
            File.WriteAllLines(InfoFile(e.Dir), lines, new UTF8Encoding(false));
        }

        // 读取 dock-library 里某个启动文件所属的副本；不是副本或读不到时返回 null
        public static DockLibEntry Read(string launchPath)
        {
            try
            {
                if (!IsInside(launchPath)) return null;
                string dir = Path.GetDirectoryName(Path.GetFullPath(launchPath));
                var e = new DockLibEntry { Dir = dir, Id = Path.GetFileName(dir), Launch = launchPath };
                string info = InfoFile(dir);
                if (File.Exists(info))
                {
                    foreach (var l in File.ReadAllLines(info, Encoding.UTF8))
                    {
                        int k = l.IndexOf('=');
                        if (k <= 0) continue;
                        string key = l.Substring(0, k), v = l.Substring(k + 1);
                        if (key == "Name") e.Name = v;
                        else if (key == "Launch" && v.Length > 0) e.Launch = v;
                        else if (key == "Target") e.Target = v;
                        else if (key == "Args") e.Args = v;
                        else if (key == "WorkDir") e.WorkDir = v;
                        else if (key == "Source") e.Source = v;
                    }
                }
                if (string.IsNullOrEmpty(e.Launch) || !File.Exists(e.Launch))
                {
                    var f = Directory.Exists(dir) ? Directory.GetFiles(dir).FirstOrDefault(x => !x.EndsWith("info.txt", StringComparison.OrdinalIgnoreCase) && !x.EndsWith("icon.png", StringComparison.OrdinalIgnoreCase)) : null;
                    if (f != null) e.Launch = f;
                }
                if (string.IsNullOrEmpty(e.Name)) e.Name = Path.GetFileNameWithoutExtension(e.Source ?? e.Launch ?? "");
                return e;
            }
            catch (Exception ex) { Paths.LogLine("dock-library read " + launchPath + ": " + ex.Message); return null; }
        }

        // 把来源文件保存成一份独立副本
        public static DockLibEntry Create(string src)
        {
            var e = new DockLibEntry { Id = DateTime.Now.Ticks.ToString("x") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) };
            e.Dir = Path.Combine(Root, e.Id);
            Directory.CreateDirectory(e.Dir);
            e.Source = src;
            e.Name = Shortcut.DisplayName(src);
            if (string.Equals(Path.GetFileName(src), "explorer.exe", StringComparison.OrdinalIgnoreCase)) e.Name = "文件资源管理器";
            FillFromSource(e, src);
            SaveIcon(e, src);
            WriteInfo(e);
            return e;
        }

        static void FillFromSource(DockLibEntry e, string src)
        {
            string ext = Path.GetExtension(src).ToLowerInvariant();
            e.Target = ""; e.Args = ""; e.WorkDir = "";
            string baseName = SafeName(Path.GetFileNameWithoutExtension(src));
            if (ext == ".lnk")
            {
                string dst = Path.Combine(e.Dir, baseName + ".lnk");
                File.Copy(src, dst, true);
                e.Launch = dst;
                ReadLnk(dst, e);
            }
            else if (ext == ".url")
            {
                string dst = Path.Combine(e.Dir, baseName + ".url");
                File.Copy(src, dst, true);
                e.Launch = dst;
                try
                {
                    foreach (var l in File.ReadAllLines(src))
                        if (l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) e.Target = l.Substring(4).Trim();
                }
                catch { }
            }
            else if (ext == ".appref-ms")
            {
                string dst = Path.Combine(e.Dir, baseName + ".appref-ms");
                File.Copy(src, dst, true);
                e.Launch = dst;
                e.Target = src;
            }
            else
            {
                // exe 或其他文件：不复制程序本身，生成一个指向它的快捷方式
                e.Target = src;
                e.WorkDir = Path.GetDirectoryName(src) ?? "";
                string dst = Path.Combine(e.Dir, baseName + ".lnk");
                WriteLnk(dst, src, "", e.WorkDir);
                e.Launch = dst;
            }
        }

        static void SaveIcon(DockLibEntry e, string from)
        {
            try
            {
                string p = from;
                if (string.IsNullOrEmpty(p) || !(File.Exists(p) || Directory.Exists(p))) p = e.Target;
                if (string.IsNullOrEmpty(p) || !(File.Exists(p) || Directory.Exists(p))) p = e.Launch;
                if (string.IsNullOrEmpty(p) || !(File.Exists(p) || Directory.Exists(p))) return;
                using (var bmp = Shortcut.LoadIcon(p, 128))
                    if (bmp != null) bmp.Save(e.IconFile, System.Drawing.Imaging.ImageFormat.Png);
            }
            catch { }
        }

        public static Bitmap LoadIcon(DockLibEntry e)
        {
            try
            {
                if (File.Exists(e.IconFile))
                {
                    using (var fs = new FileStream(e.IconFile, FileMode.Open, FileAccess.Read))
                    using (var img = Image.FromStream(fs))
                        return new Bitmap(img);
                }
            }
            catch { }
            try
            {
                string p = !string.IsNullOrEmpty(e.Launch) && File.Exists(e.Launch) ? e.Launch : e.Target;
                if (!string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p)))
                {
                    var bmp = Shortcut.LoadIcon(p, 128);
                    try { if (bmp != null) bmp.Save(e.IconFile, System.Drawing.Imaging.ImageFormat.Png); } catch { }
                    return bmp;
                }
            }
            catch { }
            return null;
        }

        static void ReadLnk(string lnk, DockLibEntry e)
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
            catch (Exception ex) { Paths.LogLine("dock-library read lnk: " + ex.Message); }
        }

        static void WriteLnk(string lnk, string target, string args, string workDir)
        {
            var sl = (IShellLinkW)new ShellLinkCo();
            sl.SetPath(target);
            if (!string.IsNullOrEmpty(args)) sl.SetArguments(args);
            if (!string.IsNullOrEmpty(workDir)) sl.SetWorkingDirectory(workDir);
            ((IPersistFile)sl).Save(lnk, true);
        }

        // 启动时迁移：返回应写回 dock-items.txt 的路径（副本的启动文件），无法处理时返回原路径
        public static string Migrate(string p)
        {
            try
            {
                if (!ShouldStore(p)) return p;
                if (IsInside(p))
                {
                    var cur = Read(p);
                    if (cur != null && !string.IsNullOrEmpty(cur.Launch) && File.Exists(cur.Launch))
                    {
                        if (!File.Exists(cur.IconFile)) SaveIcon(cur, cur.Source);
                        if (!File.Exists(InfoFile(cur.Dir))) WriteInfo(cur);
                        return cur.Launch;
                    }
                    // 副本丢了：尽量用来源或目标恢复
                    if (cur != null)
                    {
                        string from = null;
                        if (!string.IsNullOrEmpty(cur.Source) && File.Exists(cur.Source)) from = cur.Source;
                        if (from != null) { FillFromSource(cur, from); SaveIcon(cur, from); WriteInfo(cur); Paths.LogLine("dock-library repaired from source: " + cur.Name); return cur.Launch; }
                        if (!string.IsNullOrEmpty(cur.Target) && File.Exists(cur.Target))
                        {
                            Directory.CreateDirectory(cur.Dir);
                            string dst = Path.Combine(cur.Dir, SafeName(cur.Name) + ".lnk");
                            WriteLnk(dst, cur.Target, cur.Args, cur.WorkDir);
                            cur.Launch = dst; SaveIcon(cur, cur.Target); WriteInfo(cur);
                            Paths.LogLine("dock-library repaired from target: " + cur.Name);
                            return dst;
                        }
                    }
                    Paths.LogLine("dock-library missing copy, kept as is: " + p);
                    return p;
                }
                if (File.Exists(p))
                {
                    var e = Create(p);
                    Paths.LogLine("dock-library migrated: " + p + " -> " + e.Launch);
                    return e.Launch;
                }
                // 原来源已不存在：尽量恢复
                string rec = Recover(p);
                if (rec != null) return rec;
                Paths.LogLine("dock-library could not recover missing item, kept as is: " + p);
                return p;
            }
            catch (Exception ex)
            {
                Paths.LogLine("dock-library migrate failed " + p + ": " + ex.Message);
                return p;
            }
        }

        static string Recover(string missing)
        {
            string name = Path.GetFileNameWithoutExtension(missing);
            // 1) 「应用」页面保存的独立副本里，来源相同或名称相同的
            try
            {
                string idx = Path.Combine(Paths.DataDir, "apps-library", "index.txt");
                if (File.Exists(idx))
                {
                    var rows = File.ReadAllLines(idx, Encoding.UTF8).Select(l => l.Split('\t')).Where(r => r.Length > 2).ToList();
                    var row = rows.FirstOrDefault(r => r.Length > 6 && string.Equals(r[6], missing, StringComparison.OrdinalIgnoreCase))
                           ?? rows.FirstOrDefault(r => string.Equals(r[1], name, StringComparison.CurrentCultureIgnoreCase));
                    if (row != null && File.Exists(row[2]))
                    {
                        var e = Create(row[2]);
                        e.Source = missing;
                        if (!string.IsNullOrEmpty(row[1])) e.Name = row[1];
                        WriteInfo(e);
                        Paths.LogLine("dock-library recovered from apps-library: " + missing + " -> " + e.Launch);
                        return e.Launch;
                    }
                }
            }
            catch (Exception ex) { Paths.LogLine("dock-library recover apps-library: " + ex.Message); }
            // 2) 回收站里被删除的原快捷方式（只读取，不还原）
            try
            {
                string r = FindInRecycleBin(missing);
                if (r != null)
                {
                    var e = Create(r);
                    e.Source = missing;
                    e.Name = name;
                    WriteInfo(e);
                    Paths.LogLine("dock-library recovered from recycle bin: " + missing + " -> " + e.Launch);
                    return e.Launch;
                }
            }
            catch (Exception ex) { Paths.LogLine("dock-library recover recycle: " + ex.Message); }
            // 3) 开始菜单里同名的快捷方式
            try
            {
                foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
                {
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                    var f = Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories).FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x), name, StringComparison.CurrentCultureIgnoreCase));
                    if (f != null)
                    {
                        var e = Create(f);
                        e.Source = missing;
                        e.Name = name;
                        WriteInfo(e);
                        Paths.LogLine("dock-library recovered from start menu: " + missing + " -> " + e.Launch);
                        return e.Launch;
                    }
                }
            }
            catch (Exception ex) { Paths.LogLine("dock-library recover startmenu: " + ex.Message); }
            return null;
        }

        static string FindInRecycleBin(string original)
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                string rb;
                try { if (!drive.IsReady) continue; rb = Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin"); } catch { continue; }
                if (!Directory.Exists(rb)) continue;
                IEnumerable<string> sidDirs;
                try { sidDirs = Directory.GetDirectories(rb); } catch { continue; }
                foreach (var sd in sidDirs)
                {
                    string[] infos;
                    try { infos = Directory.GetFiles(sd, "$I*"); } catch { continue; }
                    foreach (var inf in infos)
                    {
                        try
                        {
                            var b = File.ReadAllBytes(inf);
                            if (b.Length < 28) continue;
                            long ver = BitConverter.ToInt64(b, 0);
                            string orig;
                            if (ver == 2)
                            {
                                int chars = BitConverter.ToInt32(b, 24);
                                orig = Encoding.Unicode.GetString(b, 28, Math.Min(chars * 2, b.Length - 28)).TrimEnd('\0');
                            }
                            else orig = Encoding.Unicode.GetString(b, 24, b.Length - 24).TrimEnd('\0');
                            if (!string.Equals(orig, original, StringComparison.OrdinalIgnoreCase)) continue;
                            string data = Path.Combine(sd, "$R" + Path.GetFileName(inf).Substring(2));
                            if (File.Exists(data)) return data;
                        }
                        catch { }
                    }
                }
            }
            return null;
        }

        // 从程序坞移除时：只删程序坞自己的副本，不动桌面和其他文件
        public static void RemoveCopy(string launchPath)
        {
            try
            {
                if (!IsInside(launchPath)) return;
                string dir = Path.GetDirectoryName(Path.GetFullPath(launchPath));
                if (Directory.Exists(dir) && !string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(Root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(dir, true);
                    Paths.LogLine("dock-library removed copy: " + dir);
                }
            }
            catch (Exception ex) { Paths.LogLine("dock-library remove: " + ex.Message); }
        }

        // 副本记录的目标程序（用于「打开文件所在位置」）
        public static string StoredTarget(DockLibEntry e)
        {
            if (e == null) return null;
            if (!string.IsNullOrEmpty(e.Target) && Path.IsPathRooted(e.Target) && (File.Exists(e.Target) || Directory.Exists(e.Target))) return e.Target;
            return null;
        }
    }
}
