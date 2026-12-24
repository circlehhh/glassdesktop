using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MacDesktop
{
    // 事件音效：开始充电、停止充电、低电量、扔进回收站、从回收站还原。
    // 声音全部由代码合成（原创），以 wav 形式放在内存里播放，单独一个 exe 也能响。
    static class SoundFx
    {
        public enum Kind { ChargeStart, ChargeStop, LowBattery, RecycleAdd, RecycleRestore }

        const int Rate = 22050;
        public const int LowBatteryPercent = 20;   // 低电量阈值
        const int LowBatteryResetPercent = 25;     // 电量回到这个值以上（或开始充电）后，下次再降到阈值才会再响

        static readonly Dictionary<Kind, byte[]> wavs = new Dictionary<Kind, byte[]>();
        static readonly Dictionary<Kind, SoundPlayer> players = new Dictionary<Kind, SoundPlayer>();
        static readonly Dictionary<Kind, MemoryStream> streams = new Dictionary<Kind, MemoryStream>();

        static System.Windows.Forms.Timer powerTimer, binTimer;
        static bool powerKnown, lastCharging, lowLatched;
        static Dictionary<string, string> binItems;   // 回收站中项目的 $I 文件路径 -> 原路径
        static bool binBusy;

        public static void Start()
        {
            try
            {
                foreach (Kind k in Enum.GetValues(typeof(Kind))) Build(k);
                powerTimer = new System.Windows.Forms.Timer { Interval = 1000 };
                powerTimer.Tick += delegate { CheckPower(); };
                CheckPower();
                powerTimer.Start();
                binTimer = new System.Windows.Forms.Timer { Interval = 700 };
                binTimer.Tick += delegate { CheckBin(); };
                CheckBin();
                binTimer.Start();
                Paths.LogLine("soundfx started: charging=" + lastCharging + " lowThreshold=" + LowBatteryPercent + "% recycleItems=" + (binItems == null ? -1 : binItems.Count));
            }
            catch (Exception ex) { Paths.LogLine("soundfx start: " + ex.Message); }
        }

        // ---------- 电源 ----------
        static void CheckPower()
        {
            try
            {
                var ps = SystemInformation.PowerStatus;
                bool hasBattery = ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery;
                if (!hasBattery) return;
                bool charging = ps.PowerLineStatus == PowerLineStatus.Online
                    || (ps.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0;
                int pct = ps.BatteryLifePercent >= 0 && ps.BatteryLifePercent <= 1 ? (int)Math.Round(ps.BatteryLifePercent * 100) : -1;
                if (!powerKnown)
                {
                    // 启动时只记录当前状态，不响
                    powerKnown = true;
                    lastCharging = charging;
                    lowLatched = !charging && pct >= 0 && pct <= LowBatteryPercent;
                    return;
                }
                if (charging != lastCharging)
                {
                    lastCharging = charging;
                    Play(charging ? Kind.ChargeStart : Kind.ChargeStop, "charging=" + charging + " battery=" + pct + "%");
                }
                if (charging) lowLatched = false;
                else if (pct >= 0)
                {
                    if (pct <= LowBatteryPercent && !lowLatched)
                    {
                        lowLatched = true;
                        Play(Kind.LowBattery, "battery=" + pct + "%");
                    }
                    else if (pct >= LowBatteryResetPercent) lowLatched = false;
                }
            }
            catch (Exception ex) { Paths.LogLine("soundfx power: " + ex.Message); }
        }

        // ---------- 回收站 ----------
        // 直接读取各盘 $Recycle.Bin\<SID> 下的 $I 文件（只读）。新增 $I = 有东西被扔进回收站；
        // $I 消失且原路径又出现了 = 被还原；$I 消失且原路径不存在 = 被永久删除或清空，不响。
        static Dictionary<string, string> ReadBin()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string sid = WindowsIdentity.GetCurrent().User.Value;
            foreach (var d in DriveInfo.GetDrives())
            {
                string dir;
                try
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                    dir = Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin", sid);
                    if (!Directory.Exists(dir)) continue;
                }
                catch { continue; }
                string[] infos;
                try { infos = Directory.GetFiles(dir, "$I*"); } catch { continue; }
                foreach (var inf in infos)
                {
                    // 这台电脑还原后 $I 文件会残留，只有对应的 $R 还在才说明项目仍在回收站里
                    string r = Path.Combine(dir, "$R" + Path.GetFileName(inf).Substring(2));
                    if (!File.Exists(r) && !Directory.Exists(r)) continue;
                    string orig = ReadOriginalPath(inf);
                    map[inf] = orig ?? "";
                }
            }
            return map;
        }

        static string ReadOriginalPath(string inf)
        {
            try
            {
                byte[] b;
                using (var fs = new FileStream(inf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    b = new byte[fs.Length];
                    int n = 0; while (n < b.Length) { int r = fs.Read(b, n, b.Length - n); if (r <= 0) break; n += r; }
                }
                if (b.Length < 28) return null;
                long ver = BitConverter.ToInt64(b, 0);
                if (ver == 2)
                {
                    int chars = BitConverter.ToInt32(b, 24);
                    return Encoding.Unicode.GetString(b, 28, Math.Min(chars * 2, b.Length - 28)).TrimEnd('\0');
                }
                return Encoding.Unicode.GetString(b, 24, b.Length - 24).TrimEnd('\0');
            }
            catch { return null; }
        }

        static void CheckBin()
        {
            if (binBusy) return;
            binBusy = true;
            try
            {
                var now = ReadBin();
                if (binItems == null) { binItems = now; return; }
                var added = new List<string>();
                var removed = new List<string>();
                foreach (var kv in now) if (!binItems.ContainsKey(kv.Key)) added.Add(kv.Value);
                foreach (var kv in binItems) if (!now.ContainsKey(kv.Key)) removed.Add(kv.Value);
                binItems = now;
                if (added.Count == 0 && removed.Count == 0) return;
                // 刚删除时 $I 可能还没写完，稍后再确认一次消失项的去向
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        if (removed.Count > 0) Thread.Sleep(400);
                        int restored = 0, gone = 0;
                        foreach (var o in removed)
                        {
                            if (!string.IsNullOrEmpty(o) && (File.Exists(o) || Directory.Exists(o))) restored++;
                            else gone++;
                        }
                        if (added.Count > 0) Play(Kind.RecycleAdd, "added=" + added.Count + " [" + string.Join("; ", added.ToArray()) + "]");
                        if (restored > 0) Play(Kind.RecycleRestore, "restored=" + restored);
                        if (gone > 0) Paths.LogLine("soundfx recycle: removed permanently/emptied=" + gone + " (no sound)");
                    }
                    catch (Exception ex) { Paths.LogLine("soundfx recycle eval: " + ex.Message); }
                });
            }
            catch (Exception ex) { Paths.LogLine("soundfx recycle: " + ex.Message); }
            finally { binBusy = false; }
        }

        // ---------- 播放 ----------
        public static void Play(Kind k, string why)
        {
            try
            {
                SoundPlayer p;
                lock (players)
                {
                    if (!players.TryGetValue(k, out p))
                    {
                        var ms = new MemoryStream(wavs[k]);
                        p = new SoundPlayer(ms);
                        p.Load();
                        players[k] = p; streams[k] = ms;
                    }
                }
                p.Play();
                Paths.LogLine("soundfx play " + k + " (" + why + ")");
            }
            catch (Exception ex) { Paths.LogLine("soundfx play " + k + " failed: " + ex.Message); }
        }

        // ---------- 合成 ----------
        // 一个音符：freq 起止频率（可滑音），若干泛音，指数衰减包络
        class Note
        {
            public double Start, Dur, F0, F1, Amp, Decay;
            public double[] Harm = { 1.0, 0.25, 0.06 };
            public bool Noise;
        }

        static void Build(Kind k)
        {
            var notes = new List<Note>();
            switch (k)
            {
                case Kind.ChargeStart: // 上行两音：E5 -> B5
                    notes.Add(new Note { Start = 0.00, Dur = 0.35, F0 = 659.3, F1 = 659.3, Amp = 0.55, Decay = 9 });
                    notes.Add(new Note { Start = 0.13, Dur = 0.55, F0 = 987.8, F1 = 987.8, Amp = 0.55, Decay = 6 });
                    break;
                case Kind.ChargeStop: // 下行两音：B5 -> E5
                    notes.Add(new Note { Start = 0.00, Dur = 0.32, F0 = 987.8, F1 = 987.8, Amp = 0.5, Decay = 9 });
                    notes.Add(new Note { Start = 0.13, Dur = 0.55, F0 = 659.3, F1 = 659.3, Amp = 0.5, Decay = 6 });
                    break;
                case Kind.LowBattery: // 三声偏低的短促提示音
                    for (int i = 0; i < 3; i++)
                        notes.Add(new Note { Start = i * 0.17, Dur = 0.12, F0 = 440, F1 = 440, Amp = 0.55, Decay = 14, Harm = new[] { 1.0, 0.4, 0.2 } });
                    break;
                case Kind.RecycleAdd: // 短促的下落“嗖”声 + 轻落地
                    notes.Add(new Note { Start = 0.00, Dur = 0.28, F0 = 1800, F1 = 500, Amp = 0.35, Decay = 7, Noise = true });
                    notes.Add(new Note { Start = 0.20, Dur = 0.18, F0 = 160, F1 = 110, Amp = 0.6, Decay = 18, Harm = new[] { 1.0, 0.1 } });
                    break;
                case Kind.RecycleRestore: // 上扬的“嗖”声 + 清亮的高音
                    notes.Add(new Note { Start = 0.00, Dur = 0.22, F0 = 500, F1 = 1800, Amp = 0.3, Decay = 4, Noise = true });
                    notes.Add(new Note { Start = 0.16, Dur = 0.45, F0 = 1318.5, F1 = 1318.5, Amp = 0.5, Decay = 7 });
                    break;
            }
            double total = 0;
            foreach (var n in notes) total = Math.Max(total, n.Start + n.Dur);
            total += 0.05;
            int len = (int)(total * Rate);
            var buf = new double[len];
            var rnd = new Random(1234 + (int)k);
            foreach (var n in notes)
            {
                int s0 = (int)(n.Start * Rate), cnt = (int)(n.Dur * Rate);
                double phase = 0, lp = 0;
                for (int i = 0; i < cnt && s0 + i < len; i++)
                {
                    double t = (double)i / Rate, u = (double)i / cnt;
                    double f = n.F0 * Math.Pow(n.F1 / n.F0, u);
                    double attack = Math.Min(1.0, t / 0.006);
                    double env = attack * Math.Exp(-n.Decay * t) * Math.Min(1.0, (cnt - i) / (0.01 * Rate));
                    double v;
                    if (n.Noise)
                    {
                        double w = rnd.NextDouble() * 2 - 1;
                        double alpha = Math.Min(0.95, 2 * Math.PI * f / Rate); // 随频率移动的低通，形成“嗖”声
                        lp += alpha * (w - lp);
                        v = lp * 2.2;
                    }
                    else
                    {
                        phase += 2 * Math.PI * f / Rate;
                        v = 0;
                        for (int h = 0; h < n.Harm.Length; h++) v += n.Harm[h] * Math.Sin(phase * (h + 1));
                    }
                    buf[s0 + i] += v * env * n.Amp;
                }
            }
            double peak = 0;
            foreach (var x in buf) peak = Math.Max(peak, Math.Abs(x));
            double g = peak > 0 ? 0.8 / peak : 1;
            wavs[k] = ToWav(buf, g);
        }

        static byte[] ToWav(double[] buf, double g)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            int dataLen = buf.Length * 2;
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + dataLen); w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(dataLen);
            foreach (var x in buf) w.Write((short)Math.Round(Math.Max(-1, Math.Min(1, x * g)) * 32767));
            w.Flush();
            return ms.ToArray();
        }

        public static void Export(string dir)
        {
            Directory.CreateDirectory(dir);
            foreach (Kind k in Enum.GetValues(typeof(Kind)))
            {
                if (!wavs.ContainsKey(k)) Build(k);
                File.WriteAllBytes(Path.Combine(dir, k + ".wav"), wavs[k]);
            }
        }
    }
}
