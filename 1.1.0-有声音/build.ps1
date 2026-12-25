# 用 Windows 自带的 .NET Framework 4.x csc 编译，不需要安装 Visual Studio。
# 用法：在本文件夹右键「使用 PowerShell 运行」，或执行：
#   powershell -ExecutionPolicy Bypass -File .\build.ps1
# 生成 MacBookDesktop.exe（与本文件夹同级），不会改动已安装的程序。
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fx 'csc.exe'))) { $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = Join-Path $fx 'csc.exe'
if (-not (Test-Path $csc)) { throw '找不到 csc.exe，请确认已启用 .NET Framework 4.x。' }
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$out = Join-Path $root 'MacBookDesktop.exe'
$files = Get-ChildItem -Path $root -Filter *.cs | Sort-Object Name | ForEach-Object { $_.FullName }
$args2 = @('/nologo','/codepage:65001','/target:winexe','/platform:anycpu','/optimize+',('/out:' + $out),
  '/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:Microsoft.CSharp.dll',
  ('/r:' + $fx + '\System.Runtime.WindowsRuntime.dll'),('/r:' + $fx + '\System.Runtime.dll'),
  ('/r:' + $winmd + '\Windows.Foundation.winmd'),('/r:' + $winmd + '\Windows.Graphics.winmd'),
  ('/r:' + $winmd + '\Windows.Devices.winmd'),('/r:' + $winmd + '\Windows.Networking.winmd')) + $files
& $csc @args2
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }
Write-Host "编译完成：$out"
