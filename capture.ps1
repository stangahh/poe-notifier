# Captures the Path of Exile 2 window (even when occluded) and prints it to stdout as base64 JPEG (full res by default; -MaxWidth to shrink).
# HDR captures come out washed out; -Gamma > 1 deepens blacks/contrast to compensate.
param([double]$Gamma = 1.6, [int]$MaxWidth = 3840, [int]$Quality = 92)
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
}
"@
[void][W]::SetProcessDPIAware()
$p = Get-Process PathOfExileSteam -ErrorAction Stop | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
if (-not $p) { throw "PoE2 window not found" }
$r = New-Object W+RECT
[void][W]::GetClientRect($p.MainWindowHandle, [ref]$r)
$pt = New-Object W+POINT
[void][W]::ClientToScreen($p.MainWindowHandle, [ref]$pt)
$bmp = New-Object System.Drawing.Bitmap $r.R, $r.B
$g = [System.Drawing.Graphics]::FromImage($bmp)
$dc = $g.GetHdc()
$ok = [W]::PrintWindow($p.MainWindowHandle, $dc, 3)  # PW_CLIENTONLY | PW_RENDERFULLCONTENT: works while occluded
$g.ReleaseHdc($dc)
$g.Dispose()
$w = [Math]::Min($MaxWidth, $bmp.Width); $h = [int]($bmp.Height * $w / $bmp.Width)
$out = New-Object System.Drawing.Bitmap $w, $h
$g2 = [System.Drawing.Graphics]::FromImage($out)
$g2.InterpolationMode = 'HighQualityBicubic'
$ia = New-Object System.Drawing.Imaging.ImageAttributes
$ia.SetGamma([single]$Gamma)
$g2.DrawImage($bmp, (New-Object System.Drawing.Rectangle 0, 0, $w, $h), 0, 0, $bmp.Width, $bmp.Height, [System.Drawing.GraphicsUnit]::Pixel, $ia)
$codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
$ep = New-Object System.Drawing.Imaging.EncoderParameters 1
$ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), ([long]$Quality)
$ms = New-Object System.IO.MemoryStream
$out.Save($ms, $codec, $ep)
[Console]::Out.Write([Convert]::ToBase64String($ms.ToArray()))
