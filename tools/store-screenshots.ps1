<#
.SYNOPSIS
  Captures Microsoft Store screenshots (1920 x 1080) of the Debug build into artifacts\screenshots.
  Uses the simulated Premium purchase so the full app is shown; avoid the Settings page (it shows the
  Debug-only developer section).
.PARAMETER Samples
  Folder with media to show (video, audio, image).
#>
param([Parameter(Mandatory)] [string]$Samples)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root "src\ConvertStudio.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\ConvertStudio.exe"
$out = Join-Path $root "artifacts\screenshots"
New-Item -ItemType Directory -Force $out | Out-Null
$capture = Join-Path $PSScriptRoot "capture-window.ps1"
$ui = Join-Path $PSScriptRoot "ui.ps1"

function Start-App([string[]]$arguments) {
    Get-Process ConvertStudio -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep 1
    $quoted = $arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    Start-Process $exe -ArgumentList $quoted | Out-Null
    Start-Sleep 12
}
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class ShotInput {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
}
"@
# Clicks the page title so the window is in mouse mode (no keyboard focus rectangles), then moves the pointer away.
function Settle {
    $h = (Get-Process ConvertStudio | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1).MainWindowHandle
    [void][ShotInput]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003); Start-Sleep -Milliseconds 500
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point 420, 90
    [ShotInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); [ShotInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point 1919, 1079
    [void][ShotInput]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0013); Start-Sleep -Milliseconds 800
}
function Shot([string]$name) { Settle; & $capture -ProcessName ConvertStudio -OutFile (Join-Path $out $name) -Width 1920 -Height 1080 | Out-Null; Write-Host "captured $name" }

# Work on fresh copies so earlier outputs never trigger the "already exists" prompt.
$fresh = Join-Path ([System.IO.Path]::GetTempPath()) ("cs-shots-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory $fresh | Out-Null
foreach ($n in "Holiday in Lisbon.mp4", "Interview take 3.mov", "Morning Light.flac", "Studio portrait.jpg", "Logo with transparency.png") { Copy-Item (Join-Path $Samples $n) $fresh }
$Samples = $fresh
$video = Join-Path $Samples "Holiday in Lisbon.mp4"
$interview = Join-Path $Samples "Interview take 3.mov"
$song = Join-Path $Samples "Morning Light.flac"
$photo = Join-Path $Samples "Studio portrait.jpg"

# 1. Convert page, dark, Premium, mixed files
Start-App @("--dev-purchase", $video, $interview, $song)
Shot "01-convert-dark.png"

# 2. Queue with finished conversions and savings
& $ui -Invoke "Convert 3 files" | Out-Null
Start-Sleep 25
Shot "02-queue-results.png"

# 3. Compression Studio (opened directly, so no navigation focus or tooltip shows)
Start-App @("--dev-purchase", "--page=compress", $video)
Shot "03-compression-studio.png"

# 4. Convert page, light theme
Start-App @("--dev-purchase", "--light", $video, $interview, $song)
Shot "04-convert-light.png"

# 5. Welcome screen, light: drop zone, promises and recent conversions
Start-App @("--dev-purchase", "--light")
Shot "05-welcome-light.png"

# 6. A decision before converting: JPEG can't keep transparency
$logo = Join-Path $Samples "Logo with transparency.png"
Start-App @("--dev-purchase", "--page=image", $logo)
& $ui -Select "JPEG" | Out-Null
Start-Sleep 2
Shot "06-decision.png"

# 7. Video converter with format cards, filtered to "For the web"
Start-App @("--dev-purchase", "--light", "--page=video", $interview)
& $ui -Select "For the web" | Out-Null
Start-Sleep 2
Shot "07-video-formats-light.png"

# (No Premium-page screenshot here: the Debug build shows the simulator's "Test price". Capture it from the
#  published Store app, where the real localised price appears.)

Get-Process ConvertStudio -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item $fresh -Recurse -Force -ErrorAction SilentlyContinue
Get-ChildItem $out -Filter *.png | Select-Object Name, @{n='Size';e={ $img = [System.Drawing.Image]::FromFile($_.FullName); "$($img.Width)x$($img.Height)"; $img.Dispose() }}

