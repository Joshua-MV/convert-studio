<#
.SYNOPSIS
  Captures a top-level window (by process name) to a PNG from the actual screen pixels: the window is made
  topmost for a moment, copied from the screen, then returned to normal. (PrintWindow was used before, but it
  renders some WinUI composition layers at half opacity, so captures didn't match what users see.)
#>
param(
    [Parameter(Mandatory)] [string]$ProcessName,
    [Parameter(Mandatory)] [string]$OutFile,
    # Optional size in physical pixels, e.g. 1920 x 1080 for Microsoft Store screenshots (minimum 1366 x 768).
    [int]$Width = 0,
    [int]$Height = 0
)

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win32Capture {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT rect, int size);
}
"@

$p = Get-Process -Name $ProcessName -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { throw "No window for $ProcessName" }
$h = $p.MainWindowHandle
if ([Win32Capture]::IsIconic($h)) { [void][Win32Capture]::ShowWindow($h, 9); Start-Sleep -Milliseconds 600; "(restored minimized window)" }
if ($Width -gt 0 -and $Height -gt 0) {
    # Size the visible frame to exactly Width x Height (the window rect includes an invisible resize border).
    $wr = New-Object Win32Capture+RECT; $fr = New-Object Win32Capture+RECT
    [void][Win32Capture]::GetWindowRect($h, [ref]$wr)
    [void][Win32Capture]::DwmGetWindowAttribute($h, 9, [ref]$fr, 16)
    $extraW = ($wr.Right - $wr.Left) - ($fr.Right - $fr.Left); $extraH = ($wr.Bottom - $wr.Top) - ($fr.Bottom - $fr.Top)
    [void][Win32Capture]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, $Width + $extraW, $Height + $extraH, 0x0014)
    Start-Sleep -Milliseconds 1200
}
$f = New-Object Win32Capture+RECT
[void][Win32Capture]::DwmGetWindowAttribute($h, 9, [ref]$f, 16)
[void][Win32Capture]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0013)   # HWND_TOPMOST, no move/size/activate
# A window that was covered doesn't finish rendering until it is visible; give it time to settle.
Start-Sleep -Milliseconds 3500
$bmp = New-Object System.Drawing.Bitmap ($f.Right - $f.Left), ($f.Bottom - $f.Top)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($f.Left, $f.Top, 0, 0, $bmp.Size)
$g.Dispose()
[void][Win32Capture]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0013)   # HWND_NOTOPMOST
$OutFile = [System.IO.Path]::GetFullPath($OutFile)
$bmp.Save($OutFile, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
"Saved $($bmp.Width)x$($bmp.Height) to $OutFile"
