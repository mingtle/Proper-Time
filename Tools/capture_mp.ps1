# Multiplayer check: starts a host and N clients on this PC (loopback only, so no firewall prompt),
# waits, then screenshots every window. Usage: powershell -File Tools/capture_mp.ps1 [-Clients 1] [-WaitSec 12] [-HostArgs "..."]
param([int]$Clients = 1, [int]$WaitSec = 12, [string]$HostArgs = "", [string]$ClientArgs = "", [string]$Prefix = "mp")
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
$names = @("Mate", "Navigator", "Engineer", "Botanist", "Cook")

function Capture($proc, $name) {
    $proc.Refresh()
    $r = New-Object WinCap+RECT
    [WinCap]::GetClientRect($proc.MainWindowHandle, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap ($r.R), ($r.B)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc(); [WinCap]::PrintWindow($proc.MainWindowHandle, $dc, 3) | Out-Null; $g.ReleaseHdc($dc)
    $out = Join-Path $PSScriptRoot "Captures\$name.png"
    $bmp.Save($out); "saved $out"
}

$hostProc = Start-Process -FilePath $exe -ArgumentList "-host -bind 127.0.0.1 -name Captain -world MPTest -pitch 20 -yaw 30 -zoom 35 -windowed -screen-fullscreen 0 -screen-width 1280 -screen-height 720 $HostArgs" -PassThru
Start-Sleep -Seconds 8
$procs = @()
for ($i = 0; $i -lt $Clients; $i++) {
    $procs += Start-Process -FilePath $exe -ArgumentList "-join 127.0.0.1 -name $($names[$i]) -pitch 20 -yaw 200 -zoom 35 -windowed -screen-fullscreen 0 -screen-width 1280 -screen-height 720 $ClientArgs" -PassThru
    Start-Sleep -Seconds 2
}
Start-Sleep -Seconds $WaitSec
Capture $hostProc "$Prefix-host"
for ($i = 0; $i -lt $procs.Count; $i++) { Capture $procs[$i] "$Prefix-client$($i+1)" }
$plog = Join-Path $env:USERPROFILE "AppData\LocalLow\DefaultCompany\Proper Time\Player.log"
Select-String -Path $plog -Pattern "Exception|\[ProperTime\] (Hosting|Joining|Saved)" | Select-Object -First 10 | ForEach-Object { $_.Line }
Get-Process ProperTime -ErrorAction SilentlyContinue | Stop-Process
