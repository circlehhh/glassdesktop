using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.Devices.Radios;
using Windows.Foundation;
using Windows.Networking.Connectivity;

namespace MacDesktop
{
    // Wi-Fi / 蓝牙 无线电开关（WinRT Radio），以及附近 Wi-Fi 列表（wlanapi）。
    static class Radios
    {
        static TResult Wait<TResult>(IAsyncOperation<TResult> op)
        {
            int i = 0;
            while (op.Status == AsyncStatus.Started && i++ < 200) Thread.Sleep(50);
            if (op.Status != AsyncStatus.Completed) throw new Exception("async " + op.Status);
            return op.GetResults();
        }

        static Radio Find(RadioKind kind)
        {
            try
            {
                foreach (var r in Wait(Radio.GetRadiosAsync())) if (r.Kind == kind) return r;
            }
            catch (Exception ex) { Paths.LogLine("radio find: " + ex.Message); }
            return null;
        }

        // 1 开, 0 关, -1 没有
        public static int State(RadioKind kind)
        {
            var r = Find(kind);
            if (r == null) return -1;
            return r.State == RadioState.On ? 1 : 0;
        }

        public static bool Set(RadioKind kind, bool on)
        {
            try
            {
                var r = Find(kind);
                if (r == null) return false;
                var access = Wait(Radio.RequestAccessAsync());
                if (access != RadioAccessStatus.Allowed) { Paths.LogLine("radio access " + access); return false; }
                var st = Wait(r.SetStateAsync(on ? RadioState.On : RadioState.Off));
                Paths.LogLine("radio " + kind + " -> " + (on ? "on" : "off") + " result " + st);
                return st == RadioAccessStatus.Allowed;
            }
            catch (Exception ex) { Paths.LogLine("radio set: " + ex.Message); return false; }
        }

        public static string CurrentSsid()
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
    }

    class WifiNet
    {
        public string Ssid;
        public int Signal;
        public bool Secure;
        public bool Connected;
        public bool Saved;
    }

    static class WlanScan
    {
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint v, IntPtr r, out uint neg, out IntPtr h);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr r);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr h, IntPtr r, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanGetAvailableNetworkList(IntPtr h, ref Guid g, uint flags, IntPtr r, out IntPtr list);
        [DllImport("wlanapi.dll", EntryPoint = "WlanScan")] static extern int WlanScanNative(IntPtr h, ref Guid g, IntPtr ssid, IntPtr ie, IntPtr r);
        [DllImport("wlanapi.dll")] static extern int WlanGetProfileList(IntPtr h, ref Guid g, IntPtr r, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        public static int LastError;

        static List<Guid> Interfaces(IntPtr h)
        {
            var res = new List<Guid>();
            IntPtr list;
            if (WlanEnumInterfaces(h, IntPtr.Zero, out list) != 0 || list == IntPtr.Zero) return res;
            int n = Marshal.ReadInt32(list, 0);
            for (int i = 0; i < n; i++)
            {
                IntPtr p = new IntPtr(list.ToInt64() + 8 + i * 532);
                string d = Marshal.PtrToStringUni(new IntPtr(p.ToInt64() + 16)) ?? "";
                if (d.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                res.Add((Guid)Marshal.PtrToStructure(p, typeof(Guid)));
            }
            WlanFreeMemory(list);
            return res;
        }

        public static void RequestScan()
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                uint neg;
                if (WlanOpenHandle(2, IntPtr.Zero, out neg, out h) != 0) return;
                foreach (var g0 in Interfaces(h)) { var g = g0; WlanScanNative(h, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
            }
            catch { }
            finally { if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero); }
        }

        static string Ssid(IntPtr p)
        {
            int len = Marshal.ReadInt32(p, 0);
            if (len <= 0 || len > 32) return "";
            var b = new byte[len];
            Marshal.Copy(new IntPtr(p.ToInt64() + 4), b, 0, len);
            return Encoding.UTF8.GetString(b);
        }

        // 附近可连接的网络。系统关闭定位时 Windows 会拒绝（错误 5），此时 Denied = true，只返回已保存的网络。
        public static bool Denied;
        public static List<WifiNet> List()
        {
            var result = new List<WifiNet>();
            Denied = false;
            IntPtr h = IntPtr.Zero;
            try
            {
                uint neg;
                if (WlanOpenHandle(2, IntPtr.Zero, out neg, out h) != 0) return result;
                string cur = Radios.CurrentSsid();
                foreach (var g0 in Interfaces(h))
                {
                    var g = g0;
                    var saved = new HashSet<string>(StringComparer.Ordinal);
                    IntPtr pl;
                    if (WlanGetProfileList(h, ref g, IntPtr.Zero, out pl) == 0 && pl != IntPtr.Zero)
                    {
                        int n = Marshal.ReadInt32(pl, 0);
                        for (int i = 0; i < n; i++)
                        {
                            IntPtr p = new IntPtr(pl.ToInt64() + 8 + i * 516);
                            saved.Add(Marshal.PtrToStringUni(p) ?? "");
                        }
                        WlanFreeMemory(pl);
                    }
                    IntPtr nl;
                    int rc = WlanGetAvailableNetworkList(h, ref g, 0, IntPtr.Zero, out nl);
                    LastError = rc;
                    if (rc == 0 && nl != IntPtr.Zero)
                    {
                        int m = Marshal.ReadInt32(nl, 0);
                        for (int k = 0; k < m; k++)
                        {
                            IntPtr q = new IntPtr(nl.ToInt64() + 8 + k * 628);
                            string s = Ssid(q);
                            if (s.Length == 0) continue;
                            int sig = Marshal.ReadInt32(q, 540);
                            int flags = Marshal.ReadInt32(q, 616);
                            bool sec = Marshal.ReadInt32(q, 612) != 0;
                            WifiNet ex = result.Find(x => x.Ssid == s);
                            if (ex != null) { if (sig > ex.Signal) ex.Signal = sig; ex.Connected |= (flags & 1) != 0; continue; }
                            result.Add(new WifiNet { Ssid = s, Signal = sig, Secure = sec, Connected = (flags & 1) != 0 || s == cur, Saved = saved.Contains(s) });
                        }
                        WlanFreeMemory(nl);
                    }
                    else
                    {
                        if (rc == 5) Denied = true;
                        foreach (var s in saved)
                        {
                            if (s.Length == 0 || result.Exists(x => x.Ssid == s)) continue;
                            result.Add(new WifiNet { Ssid = s, Signal = -1, Secure = true, Connected = s == cur, Saved = true });
                        }
                    }
                }
            }
            catch (Exception ex) { Paths.LogLine("wlanscan: " + ex.Message); }
            finally { if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero); }
            result.Sort(delegate(WifiNet a, WifiNet b)
            {
                if (a.Connected != b.Connected) return a.Connected ? -1 : 1;
                return b.Signal.CompareTo(a.Signal);
            });
            return result;
        }
    }
}
