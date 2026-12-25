
# 恢复原来的壁纸、桌面图标和鼠标指针
$bk = Join-Path $env:APPDATA 'MacBookDesktop\backup'
reg import "$bk\desktop.reg" | Out-Null
reg import "$bk\cursors.reg" | Out-Null
reg import "$bk\clsid.reg" | Out-Null
Add-Type @"
using System; using System.Runtime.InteropServices;
public class SP2 {
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern bool SystemParametersInfo(uint a, uint b, string c, uint d);
 [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint a, uint b, IntPtr c, uint d);
 [DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);
}
"@
$wp = (Get-ItemProperty 'HKCU:\Control Panel\Desktop').WallPaper
[SP2]::SystemParametersInfo(20, 0, $wp, 3) | Out-Null
[SP2]::SystemParametersInfo(0x0057, 0, [IntPtr]::Zero, 0) | Out-Null
[SP2]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
Write-Host "已恢复原来的壁纸、图标和指针。"
