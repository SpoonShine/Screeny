param([int]$X = 1960, [int]$Y = 80, [int]$W = 1320, [int]$H = 860)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class WinPlace {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
}
"@
$p = Get-Process Screeny -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Error "Screeny not running"; exit 1 }
[WinPlace]::ShowWindow($p.MainWindowHandle, 9) | Out-Null
[WinPlace]::SetWindowPos($p.MainWindowHandle, [IntPtr](-1), $X, $Y, $W, $H, 0x0040) | Out-Null
[WinPlace]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
"Placed at $X,$Y ${W}x${H}"
