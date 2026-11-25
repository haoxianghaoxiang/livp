param([string]$Out)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;using System.Runtime.InteropServices;
public class Cap {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
}
'@
[Cap]::SetProcessDPIAware() | Out-Null
$bmp = New-Object System.Drawing.Bitmap 2560,1600
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen(0,0,0,0,(New-Object System.Drawing.Size 2560,1600))
$bmp.Save($Out)
$bmp.Dispose()
Write-Host "OK"
