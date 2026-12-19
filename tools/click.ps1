param([int]$X, [int]$Y, [string]$Button = "left", [int]$Count = 1, [int]$DelayMs = 120)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class MouseHelper {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
}
"@
[MouseHelper]::SetCursorPos($X, $Y) | Out-Null
Start-Sleep -Milliseconds 120
$down = if ($Button -eq 'right') { 0x0008 } else { 0x0002 }
$up = if ($Button -eq 'right') { 0x0010 } else { 0x0004 }
for ($i = 0; $i -lt $Count; $i++) {
  [MouseHelper]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 45
  [MouseHelper]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
  if ($i -lt $Count - 1) { Start-Sleep -Milliseconds $DelayMs }
}
