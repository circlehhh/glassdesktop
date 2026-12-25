using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MacDesktop
{
    // 「从桌面添加应用…」：列出桌面（用户桌面 + 公用桌面）上的应用快捷方式，勾选后加入程序坞。
    // 只读取桌面上的快捷方式，不移动、不删除、不修改桌面图标。
    class DesktopAppsPicker : Form
    {
        ListView lv = new ListView();
        ImageList icons = new ImageList();
        List<string> paths = new List<string>();
        DockBar dock;
        float Dpi;

        public static void Show(DockBar dock)
        {
            using (var f = new DesktopAppsPicker(dock)) f.ShowDialog();
        }

        DesktopAppsPicker(DockBar d)
        {
            dock = d;
            using (var gg = Graphics.FromHwnd(IntPtr.Zero)) Dpi = gg.DpiX / 96f;
            Text = "从桌面添加应用到程序坞";
            Font = new Font("Microsoft YaHei UI", 10f);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            ClientSize = new Size(Sc(460), Sc(520));
            icons.ImageSize = new Size(Sc(32), Sc(32));
            icons.ColorDepth = ColorDepth.Depth32Bit;
            lv.View = View.Details;
            lv.CheckBoxes = true;
            lv.FullRowSelect = true;
            lv.HeaderStyle = ColumnHeaderStyle.None;
            lv.SmallImageList = icons;
            lv.Bounds = new Rectangle(Sc(12), Sc(40), Sc(436), Sc(420));
            lv.Columns.Add("", Sc(400));
            var tip = new Label { Text = "勾选桌面上的应用，点「添加到程序坞」。桌面上的图标不会被改动。", AutoSize = false, Bounds = new Rectangle(Sc(12), Sc(10), Sc(436), Sc(26)) };
            var ok = new Button { Text = "添加到程序坞", Bounds = new Rectangle(Sc(226), Sc(474), Sc(120), Sc(34)) };
            var cancel = new Button { Text = "取消", Bounds = new Rectangle(Sc(354), Sc(474), Sc(94), Sc(34)), DialogResult = DialogResult.Cancel };
            ok.Click += delegate { AddChecked(); Close(); };
            Controls.Add(tip); Controls.Add(lv); Controls.Add(ok); Controls.Add(cancel);
            CancelButton = cancel;
            AcceptButton = ok;
            LoadDesktop();
        }

        int Sc(int v) { return (int)Math.Round(v * Dpi); }

        void LoadDesktop()
        {
            var dirs = new List<string>();
            try { dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); } catch { }
            try { dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)); } catch { }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = new List<KeyValuePair<string, string>>();
            foreach (var dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".lnk" && ext != ".exe" && ext != ".url" && ext != ".appref-ms") continue;
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (!seen.Add(name)) continue;
                    entries.Add(new KeyValuePair<string, string>(name, f));
                }
            }
            entries.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.CurrentCultureIgnoreCase));
            foreach (var e in entries)
            {
                try
                {
                    using (var bmp = Shortcut.LoadIcon(e.Value, 64)) icons.Images.Add(new Bitmap(bmp, icons.ImageSize));
                }
                catch { icons.Images.Add(new Bitmap(icons.ImageSize.Width, icons.ImageSize.Height)); }
                paths.Add(e.Value);
                var item = new ListViewItem(e.Key) { ImageIndex = icons.Images.Count - 1 };
                lv.Items.Add(item);
            }
            if (entries.Count == 0) lv.Items.Add(new ListViewItem("桌面上没有应用快捷方式"));
        }

        void AddChecked()
        {
            foreach (ListViewItem it in lv.Items)
                if (it.Checked && it.Index < paths.Count) dock.AddApp(paths[it.Index]);
        }
    }
}
