using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;

namespace MacDesktop
{
    // Keeps the last picture of each window that actually showed content.
    // Some apps (side panels that slide off the screen and clip themselves) leave only a thin strip
    // visible; their live capture is then almost fully transparent. For those the last full picture is shown.
    static class ShotStore
    {
        static readonly object gate = new object();
        static readonly Dictionary<IntPtr, Bitmap> good = new Dictionary<IntPtr, Bitmap>();
        static readonly HashSet<IntPtr> busy = new HashSet<IntPtr>();
        static readonly Dictionary<IntPtr, DateTime> last = new Dictionary<IntPtr, DateTime>();
        static string Dir { get { return Path.Combine(Paths.DataDir, "preview-cache"); } }

        public static bool HasContent(Bitmap b)
        {
            return b != null && WgcCap.TransparentRatio(b) < 0.5;
        }

        static string KeyFile(IntPtr h, string title)
        {
            string key = (title ?? "").Trim();
            if (key.Length == 0) key = h.ToString();
            foreach (var c in Path.GetInvalidFileNameChars()) key = key.Replace(c, '_');
            if (key.Length > 60) key = key.Substring(0, 60);
            return Path.Combine(Dir, key + ".png");
        }

        public static Bitmap Get(IntPtr h, string title)
        {
            lock (gate)
            {
                Bitmap b;
                if (good.TryGetValue(h, out b)) return b;
            }
            try
            {
                var f = KeyFile(h, title);
                if (File.Exists(f))
                {
                    Bitmap b;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read))
                    using (var tmp = new Bitmap(fs)) b = new Bitmap(tmp);
                    lock (gate) { good[h] = b; }
                    return b;
                }
            }
            catch { }
            return null;
        }

        static void Put(IntPtr h, string title, Bitmap b)
        {
            lock (gate)
            {
                Bitmap old;
                if (good.TryGetValue(h, out old) && old != b) old.Dispose();
                good[h] = b;
            }
            try
            {
                Directory.CreateDirectory(Dir);
                b.Save(KeyFile(h, title), ImageFormat.Png);
            }
            catch { }
        }

        // Captures in the background; calls done(hwnd, bitmap or null) on the thread pool.
        public static void Request(IntPtr h, string title, bool minimized, Action<IntPtr, Bitmap> done)
        {
            lock (gate)
            {
                if (busy.Contains(h)) return;
                DateTime t;
                if (last.TryGetValue(h, out t) && (DateTime.Now - t).TotalMilliseconds < 700) return;
                busy.Add(h);
                last[h] = DateTime.Now;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                Bitmap result = null;
                try
                {
                    if (!minimized)
                    {
                        try { result = WgcCap.Capture(h.ToInt64(), 1200); } catch { result = null; }
                    }
                    if (result != null && !HasContent(result))
                    {
                        // clipped / hidden window: keep showing the last full picture
                        var cached = Get(h, title);
                        result.Dispose();
                        result = cached != null ? new Bitmap(cached) : null;
                    }
                    if (result == null || (!minimized && !HasContent(result)))
                    {
                        var pw = WindowShot.Capture(h);
                        if (pw != null) { if (result != null) result.Dispose(); result = pw; }
                    }
                    if (result != null && HasContent(result)) RememberGood(h, title, result);
                }
                catch { }
                finally { lock (gate) { busy.Remove(h); } }
                if (done != null) done(h, result);
            });
        }

        // Keeps the picture in memory; writes the PNG only when it changed and at most every 30 s,
        // so the background refresh does not keep hitting the disk.
        static readonly Dictionary<IntPtr, long> savedHash = new Dictionary<IntPtr, long>();
        static readonly Dictionary<IntPtr, DateTime> savedAt = new Dictionary<IntPtr, DateTime>();
        static long Hash(Bitmap b)
        {
            long hsh = 17;
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    var c = b.GetPixel(Math.Min(b.Width - 1, b.Width * x / 16), Math.Min(b.Height - 1, b.Height * y / 16));
                    hsh = hsh * 31 + c.ToArgb();
                }
            return hsh * 31 + b.Width * 7 + b.Height;
        }
        static void RememberGood(IntPtr h, string title, Bitmap src)
        {
            var copy = new Bitmap(src);
            long hsh = Hash(copy);
            bool write = false;
            lock (gate)
            {
                Bitmap old;
                if (good.TryGetValue(h, out old) && old != copy) old.Dispose();
                good[h] = copy;
                long prev; DateTime at;
                bool same = savedHash.TryGetValue(h, out prev) && prev == hsh;
                bool recent = savedAt.TryGetValue(h, out at) && (DateTime.Now - at).TotalSeconds < 30;
                if (!same && !recent) { write = true; savedHash[h] = hsh; savedAt[h] = DateTime.Now; }
                else if (!same && !savedHash.ContainsKey(h)) { write = true; savedHash[h] = hsh; savedAt[h] = DateTime.Now; }
            }
            if (!write) return;
            try
            {
                Directory.CreateDirectory(Dir);
                copy.Save(KeyFile(h, title), ImageFormat.Png);
            }
            catch { }
        }

        // Periodically remembers what running windows look like while they show content.
        public static void Remember(IntPtr h, string title)
        {
            Request(h, title, false, delegate(IntPtr w, Bitmap b) { if (b != null) b.Dispose(); });
        }
    }
}
