param([string]$Action = "hover", [int]$X = 0, [int]$Y = 0, [string]$Out = "")
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @'
using System;using System.Runtime.InteropServices;
public class UIOp {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int dx, int dy, int d, IntPtr e);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
'@
[UIOp]::SetProcessDPIAware() | Out-Null
$p = Get-Process LiveAlbum -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Host "NOT RUNNING"; exit 1 }
[UIOp]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
Start-Sleep -Milliseconds 400
$r = New-Object UIOp+RECT; [UIOp]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null

switch ($Action) {
  "hover" { [UIOp]::SetCursorPos($r.L + $X, $r.T + $Y) | Out-Null; Start-Sleep -Milliseconds 1400 }
  "click" {
    [UIOp]::SetCursorPos($r.L + $X, $r.T + $Y) | Out-Null; Start-Sleep -Milliseconds 250
    [UIOp]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
    [UIOp]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 1600
  }
  "dblclick" {
    [UIOp]::SetCursorPos($r.L + $X, $r.T + $Y) | Out-Null; Start-Sleep -Milliseconds 250
    for ($i=0; $i -lt 2; $i++) {
      [UIOp]::mouse_event(0x0002,0,0,0,[IntPtr]::Zero); [UIOp]::mouse_event(0x0004,0,0,0,[IntPtr]::Zero)
      Start-Sleep -Milliseconds 90
    }
    Start-Sleep -Milliseconds 2200
  }
  "key" { Start-Sleep -Milliseconds 300 }
}

if ($Out -ne "") {
  $rr = New-Object UIOp+RECT; [UIOp]::GetWindowRect($p.MainWindowHandle, [ref]$rr) | Out-Null
  $w = $rr.R - $rr.L; $h = $rr.B - $rr.T
  if ($w -le 0) { $w = 1920; $h = 1080 }
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($rr.L, $rr.T, 0, 0, (New-Object System.Drawing.Size $w, $h))
  $bmp.Save($Out)
}
Write-Host ("done rect " + $r.L + "," + $r.T)
