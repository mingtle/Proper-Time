# Launches the built demo with arguments, waits, and saves a screenshot of its window (PrintWindow,
# so it works even when another window is on top).
# Usage: powershell -File Tools/capture.ps1 -Name shot1 -GameArgs "-landed -pitch 10" [-WaitSec 10] [-Keep]
param([string]$Name, [string]$GameArgs = "", [int]$WaitSec = 10, [switch]$Keep, [switch]$Native)
# 기본: 1280x720 창으로 띄운다 (전체 화면이 사용자의 화면을 덮지 않게). -Native 이면 실제 기본 화면 설정 그대로
if (-not $Native) { $GameArgs = ("$GameArgs -windowed -screen-fullscreen 0 -screen-width 1280 -screen-height 720").Trim() }
Add-Type -AssemblyName System.Drawing
if (-not ("WinCap" -as [type])) {
Add-Type @"
using System; using System.Runtime.InteropServices;
public class WinCap { [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
public struct RECT { public int L,T,R,B; } }
"@
}
[WinCap]::SetProcessDPIAware() | Out-Null
Get-Process ProperTime -ErrorAction SilentlyContinue | Stop-Process
Start-Sleep -Milliseconds 500
$proj = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $proj "Builds\Windows\ProperTime.exe"
$out = Join-Path $PSScriptRoot "Captures\$Name.png"
if ($GameArgs) { $proc = Start-Process -FilePath $exe -ArgumentList $GameArgs -PassThru } else { $proc = Start-Process -FilePath $exe -PassThru }
$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt $deadline) { $proc.Refresh(); if ($proc.MainWindowHandle -ne 0) { break }; Start-Sleep -Milliseconds 300 }
Start-Sleep -Seconds $WaitSec
$r = New-Object WinCap+RECT
[WinCap]::GetClientRect($proc.MainWindowHandle, [ref]$r) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R), ($r.B)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$dc = $g.GetHdc(); [WinCap]::PrintWindow($proc.MainWindowHandle, $dc, 3) | Out-Null; $g.ReleaseHdc($dc)
$bmp.Save($out)
"saved $out"
$plog = Join-Path $env:USERPROFILE "AppData\LocalLow\DefaultCompany\Proper Time\Player.log"
Select-String -Path $plog -Pattern "Exception|\[ProperTime\] (Map|Cruise|Loaded system [^S])" | Select-Object -First 8 | ForEach-Object { $_.Line }
if (-not $Keep) { Stop-Process -Id $proc.Id }
