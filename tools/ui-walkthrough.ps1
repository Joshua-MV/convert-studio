<#
.SYNOPSIS
  End-to-end UI test of Convert Studio (Debug build), driven through Windows UI Automation like a real user.

.DESCRIPTION
  Exercises every page: free-tier limits, every simulated purchase outcome (including a double click), the
  Convert/Video/Audio/Image/Compress pages, overwrite prompts, queue controls, history, settings, keyboard
  shortcuts, single-instance hand-off and closing during a conversion. Converted files are checked with ffprobe.
  Afterwards the diagnostic log is scanned for errors and for leaked file names or paths.

  Your settings and history are backed up first and restored at the end.

.PARAMETER WorkDir
  Scratch folder for test media and outputs (created and emptied).
#>
param([Parameter(Mandatory)] [string]$WorkDir)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root "src\ConvertStudio.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\ConvertStudio.exe"
$ffmpeg = Join-Path $root "tools\ffmpeg\ffmpeg.exe"
$ffprobe = Join-Path $root "tools\ffmpeg\ffprobe.exe"
$data = Join-Path $env:LOCALAPPDATA "ConvertStudio"
$log = Join-Path $data ("Logs\app-{0:yyyyMMdd}.log" -f (Get-Date))
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]

$results = New-Object System.Collections.Generic.List[object]
function Skip([string]$what, [string]$why) {
    $results.Add([pscustomobject]@{ Result = "SKIP"; Check = $what; Detail = $why })
    Write-Host ("[SKIP] {0} {1}" -f $what, $why)
}

function Check([string]$what, [bool]$ok, [string]$detail = "") {
    $results.Add([pscustomobject]@{ Result = $(if ($ok) { "PASS" } else { "FAIL" }); Check = $what; Detail = $detail })
    $mark = if ($ok) { "PASS" } else { "FAIL" }
    Write-Host ("[{0}] {1} {2}" -f $mark, $what, $detail)
}

# ------------------------------------------------------------------ UI Automation helpers
function AppProcess { Get-Process ConvertStudio -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1 }
function Window { $p = AppProcess; if (-not $p) { throw "App window not found" }; $AE::FromHandle($p.MainWindowHandle) }

function Named([string]$name, [switch]$Like) {
    # UI Automation can throw a transient COM error while the app is busy; retry a few times.
    for ($attempt = 1; $attempt -le 4; $attempt++) {
        try { return NamedOnce $name -Like:$Like }
        catch { if ($attempt -eq 4) { throw }; Start-Sleep -Milliseconds 400 }
    }
}

function NamedOnce([string]$name, [switch]$Like) {
    $w = Window
    if ($Like) {
        $all = $w.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        return @($all | Where-Object { $_.Current.Name -like $name })
    }
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    return @($w.FindAll($Scope::Descendants, $cond))
}

function WaitFor([string]$name, [int]$seconds = 10, [switch]$Like) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        try { $found = Named $name -Like:$Like; if ($found.Count -gt 0) { return $found[0] } } catch { }
        Start-Sleep -Milliseconds 250
    }
    return $null
}

function WaitGone([string]$name, [int]$seconds = 10, [switch]$Like) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if (-not (AppProcess)) { return $true }   # the app closed (e.g. after "Quit and cancel")
        try { if ((Named $name -Like:$Like).Count -eq 0) { return $true } } catch { }
        Start-Sleep -Milliseconds 250
    }
    return $false
}

function Invokable([string]$name) {
    @(Named $name | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsInvokePatternAvailableProperty) })
}

function Click([string]$name, [int]$index = 0, [int]$wait = 10) {
    $deadline = (Get-Date).AddSeconds($wait)
    while ((Get-Date) -lt $deadline) {
        $items = Invokable $name
        if ($items.Count -gt $index -and $items[$index].Current.IsEnabled) {
            $items[$index].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 400
            return $true
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Couldn't click '$name'"
}

# Presses a button inside a ContentDialog: tries same-named buttons from the newest, and stops once the dialog closes.
function ClickDialog([string]$title, [string]$button) {
    if (-not (WaitFor $title 10)) { throw "Dialog '$title' not shown" }
    $candidates = @(Invokable $button)
    [array]::Reverse($candidates)
    foreach ($c in $candidates) {
        try {
            if (-not $c.Current.IsEnabled) { continue }
            $c.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        } catch {
            # Invoking can fail because the app closed in response; that counts as the dialog going away.
            if (-not (AppProcess)) { return }
            continue
        }
        if (WaitGone $title 3) { Start-Sleep -Milliseconds 400; return }
    }
    throw "Couldn't press '$button' in dialog '$title'"
}

function ClickLike([string]$pattern, [int]$wait = 10) {
    $deadline = (Get-Date).AddSeconds($wait)
    while ((Get-Date) -lt $deadline) {
        $hit = @(Named $pattern -Like | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsInvokePatternAvailableProperty) -and $_.Current.IsEnabled }) | Select-Object -First 1
        if ($hit) { $hit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 500; return }
        Start-Sleep -Milliseconds 250
    }
    throw "Couldn't click '$pattern'"
}

function ClickLast([string]$name) {
    $items = Invokable $name
    if ($items.Count -eq 0) { throw "Couldn't click '$name'" }
    $items[-1].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
}

function SelectItem([string]$name, [switch]$Like) {
    # Use the element that is actually selectable (not a text label with the same name).
    $deadline = (Get-Date).AddSeconds(10); $e = $null
    while (-not $e -and (Get-Date) -lt $deadline) {
        $e = @(Named $name -Like:$Like | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsSelectionItemPatternAvailableProperty) }) | Select-Object -First 1
        if (-not $e) { Start-Sleep -Milliseconds 250 }
    }
    if (-not $e) { throw "Selectable item '$name' not found" }
    $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 500
}

function IsSelected([string]$name) {
    $e = @(Named $name | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsSelectionItemPatternAvailableProperty) }) | Select-Object -First 1
    if (-not $e) { return $false }
    $p = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { return $p.Current.IsSelected }
    return $false
}

function Nav([string]$name) { SelectItem $name; Start-Sleep -Milliseconds 700 }

function ComboSelect([string]$combo, [string]$item, [switch]$Like) {
    # The drop-down itself, not a text label with the same name.
    $deadline = (Get-Date).AddSeconds(10); $c = $null
    while (-not $c -and (Get-Date) -lt $deadline) {
        $c = @(Named $combo | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsExpandCollapsePatternAvailableProperty) }) | Select-Object -First 1
        if (-not $c) { Start-Sleep -Milliseconds 250 }
    }
    if (-not $c) { throw "Combo '$combo' not found" }
    $ec = $c.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    for ($attempt = 1; $attempt -le 4; $attempt++) {
        try { $ec.Expand() } catch { }
        Start-Sleep -Milliseconds 600
        $hit = @(Named $item -Like:$Like | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsSelectionItemPatternAvailableProperty) }) | Select-Object -First 1
        if ($hit) {
            $hit.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 400
            try { $ec.Collapse() } catch { }
            Start-Sleep -Milliseconds 400
            return
        }
        try { $ec.Collapse() } catch { }
        Start-Sleep -Milliseconds 500
    }
    throw "Option '$item' not found in '$combo'"
    Start-Sleep -Milliseconds 400
}

function Expand([string]$name, [switch]$Like) {
    # Use the element that actually supports expand/collapse (not a text label with the same name).
    $deadline = (Get-Date).AddSeconds(10); $e = $null
    while (-not $e -and (Get-Date) -lt $deadline) {
        $e = @(Named $name -Like:$Like | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsExpandCollapsePatternAvailableProperty) }) | Select-Object -First 1
        if (-not $e) { Start-Sleep -Milliseconds 250 }
    }
    if (-not $e) { throw "Expandable '$name' not found" }
    $state = $e.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($state.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) { $state.Expand() }
    Start-Sleep -Milliseconds 500
}

function Toggle([string]$name) {
    # The switch itself, not a text label with the same name.
    $deadline = (Get-Date).AddSeconds(10); $e = $null
    while (-not $e -and (Get-Date) -lt $deadline) {
        $e = @(Named $name | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsTogglePatternAvailableProperty) }) | Select-Object -First 1
        if (-not $e) { Start-Sleep -Milliseconds 250 }
    }
    if (-not $e) { throw "Toggle '$name' not found" }
    $e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Start-Sleep -Milliseconds 500
}

function SetNumber([string]$name, [double]$value) {
    $e = WaitFor $name
    if (-not $e) { throw "NumberBox '$name' not found" }
    $e.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($value)
    Start-Sleep -Milliseconds 500
}

function SetText([string]$name, [string]$text) {
    $e = WaitFor $name
    if (-not $e) { throw "Text box '$name' not found" }
    $p = $null
    if (-not $e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$p)) {
        $edit = $e.FindFirst($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
        $p = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    }
    $p.SetValue($text)
    Start-Sleep -Milliseconds 700
}

function Launch([string[]]$arguments) {
    $quoted = $arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    if ($quoted) { Start-Process $exe -ArgumentList $quoted | Out-Null } else { Start-Process $exe | Out-Null }
}

function StartApp([string[]]$arguments) {
    Get-Process ConvertStudio -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    $readyBefore = @(Select-String -Path $log -Pattern "Engine ready" -SimpleMatch -ErrorAction SilentlyContinue).Count
    Launch $arguments
    $deadline = (Get-Date).AddSeconds(30)
    while (-not (AppProcess) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
    if (-not (WaitFor "Settings" 20)) { throw "App didn't start" }
    # Wait for the media engine (encoder detection) so Convert is enabled.
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline -and @(Select-String -Path $log -Pattern "Engine ready" -SimpleMatch -ErrorAction SilentlyContinue).Count -le $readyBefore) { Start-Sleep -Milliseconds 300 }
    Start-Sleep -Seconds 2
}

function WaitQueueIdle([int]$seconds = 120) {
    # The queue page shows "All N done" or "Finished · …" when nothing is active.
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ((Named "All * done" -Like).Count -gt 0 -or (Named "Finished*" -Like).Count -gt 0) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

function Probe([string]$path, [string]$entries) {
    (& $ffprobe -v error -show_entries $entries -of default=nw=1:nk=1 "file:$path" 2>$null) -join ","
}

function PurchaseRequests { @(Select-String -Path $log -Pattern "Simulated Store purchase request" -SimpleMatch -ErrorAction SilentlyContinue).Count }

# ------------------------------------------------------------------ Setup
Get-Process ConvertStudio -ErrorAction SilentlyContinue | Stop-Process -Force
$backup = Join-Path $WorkDir "_backup"
if (Test-Path $WorkDir) { Get-ChildItem $WorkDir -Force | Remove-Item -Recurse -Force }
New-Item -ItemType Directory -Force $WorkDir, $backup | Out-Null
foreach ($f in "settings.json", "history.db", "history.db-wal", "history.db-shm") {
    $src = Join-Path $data $f
    if (Test-Path $src) { Copy-Item $src (Join-Path $backup $f) }
}
if (Test-Path (Join-Path $data "settings.json")) { Move-Item (Join-Path $data "settings.json") (Join-Path $backup "settings.active.json") -Force }
if (Test-Path (Join-Path $data "presets.json")) { Move-Item (Join-Path $data "presets.json") (Join-Path $backup "presets.active.json") -Force }
$logStart = if (Test-Path $log) { (Get-Content $log).Count } else { 0 }

$in = Join-Path $WorkDir "in"; New-Item -ItemType Directory -Force $in | Out-Null
function Gen($name, [string[]]$a) { & $ffmpeg -hide_banner -loglevel error -y @a (Join-Path $in $name); if ($LASTEXITCODE) { throw "fixture $name" } }
Gen "Holiday in Lisbon.mp4" @("-f","lavfi","-i","testsrc2=s=1920x1080:r=30:d=20","-f","lavfi","-i","sine=d=20","-c:v","libopenh264","-b:v","6M","-c:a","aac","-shortest")
Gen "Long interview.mp4" @("-f","lavfi","-i","testsrc2=s=1920x1080:r=30:d=120","-f","lavfi","-i","sine=d=120","-c:v","libopenh264","-b:v","2M","-c:a","aac","-shortest")
Gen "Morning Light.flac" @("-f","lavfi","-i","sine=f=523:r=48000:d=20","-ac","2","-c:a","flac")
Gen "Logo with transparency.png" @("-f","lavfi","-i","color=c=0xB05A2C@0.6:s=800x600,format=rgba","-frames:v","1")
$holiday = Join-Path $in "Holiday in Lisbon.mp4"
$long = Join-Path $in "Long interview.mp4"
$flac = Join-Path $in "Morning Light.flac"
$png = Join-Path $in "Logo with transparency.png"

try {
    # ============================================================== 1. Free tier
    StartApp @($holiday, $png)
    Check "Free: batch limit explained" ([bool](WaitFor "*free version converts one file at a time*" 20 -Like))
    Check "Free: only one file added" ([bool](WaitFor "1 file" 15))
    Check "Free: premium formats show a lock" ([bool](WaitFor "MKV, Premium" 15))
    Check "Free: conversions don't use the graphics card" ((Named "*(hardware)*" -Like).Count -eq 0 -and (Named "H.264 *" -Like).Count -gt 0)
    Expand "Presets"
    ClickLike "Save current settings as a preset*" 5
    Check "Free: presets explain Premium" ([bool](WaitFor "*Saved presets are part of Premium*" 5 -Like))
    SelectItem "MKV, Premium"
    Check "Free: choosing a locked format explains Premium" ([bool](WaitFor "*MKV output is part of Premium*" 5 -Like))
    Check "Free: locked format is not selected" ((IsSelected "MP4") -and -not (IsSelected "MKV, Premium"))
    Expand "Advanced settings"
    Check "Free: advanced settings marked as Premium" ([bool](WaitFor "Part of Premium" 5))
    Click "Convert"
    Check "Free: single conversion completes" (WaitQueueIdle 60)
    Check "Free: output file created" (Test-Path (Join-Path $in "Holiday in Lisbon (1).mp4"))

    # ============================================================== 2. Purchases (simulated Store)
    Nav "Settings"
    $hw = @(Named "Hardware acceleration" | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsTogglePatternAvailableProperty) }) | Select-Object -First 1
    Check "Free: hardware acceleration switch is locked" ($hw -and -not $hw.Current.IsEnabled)
    Check "Free: locked switch shows Off" ($hw -and $hw.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off)
    $outcomes = @(
        @{ Item = "User cancels"; Expect = "*cancelled. You haven't been charged*"; Name = "cancelled" },
        @{ Item = "Network error"; Expect = "*Store couldn't be reached*"; Name = "network error" },
        @{ Item = "Store server error"; Expect = "*had a problem completing the purchase*"; Name = "server error" }
    )
    foreach ($o in $outcomes) {
        Nav "Settings"
        ComboSelect "Next simulated purchase result" $o.Item
        Nav "Get Premium"
        $before = PurchaseRequests
        Click "Unlock Premium"
        Check "Purchase $($o.Name): clear message" ([bool](WaitFor $o.Expect 10 -Like))
        Check "Purchase $($o.Name): still free" ((Named "Get Premium").Count -gt 0)
        Check "Purchase $($o.Name): one Store request" ((PurchaseRequests) -eq $before + 1)
    }
    Nav "Settings"
    ComboSelect "Next simulated purchase result" "Succeeds"
    Toggle "Simulate offline"
    Nav "Get Premium"
    Click "Unlock Premium"
    Check "Purchase offline: clear message" ([bool](WaitFor "*offline*" 10 -Like))
    Check "Purchase offline: still free" ((Named "Get Premium").Count -gt 0)
    Nav "Settings"; Toggle "Simulate offline"; Nav "Get Premium"

    # Double click: two invocations in quick succession must reach the Store once.
    $before = PurchaseRequests
    $btn = (Invokable "Unlock Premium")[0]
    $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    try { $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { }
    Check "Purchase success: unlocked message" ([bool](WaitFor "*Premium is now unlocked*" 15 -Like))
    Start-Sleep -Seconds 2
    Check "Purchase double click: exactly one Store request" ((PurchaseRequests) -eq $before + 1) "requests: $((PurchaseRequests) - $before)"
    Check "Premium: nav and page update" ((Named "Premium").Count -gt 0 -and (Named "Premium is active").Count -gt 0)
    Check "Premium: buy button gone" ((Invokable "Unlock Premium").Count -eq 0)
    Nav "Settings"
    $hw = @(Named "Hardware acceleration" | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsTogglePatternAvailableProperty) }) | Select-Object -First 1
    Check "Premium: hardware acceleration switch unlocked" ($hw -and $hw.Current.IsEnabled)
    Nav "Premium"
    Click "Restore purchase"
    Check "Premium: restore confirms" ([bool](WaitFor "*Premium is active on this device*" 10 -Like))
    $before = PurchaseRequests
    Click "Restore purchase"
    Start-Sleep 1
    Check "Premium: restore never charges" ((PurchaseRequests) -eq $before)

    # ============================================================== 3. Video page + single-instance hand-off
    Nav "Video"
    Launch @($flac)
    Check "Second launch hands file to running app (and wrong type is explained)" ([bool](WaitFor "*is an audio file*" 15 -Like))
    Start-Sleep 2
    Check "Still a single app process" (@(Get-Process ConvertStudio).Count -eq 1)
    Launch @($holiday)
    Check "Video: file added via hand-off" ([bool](WaitFor "Holiday in Lisbon.mp4*" 15 -Like))
    SelectItem "MKV"
    Expand "Advanced settings"
    ComboSelect "Resolution" "720p"
    Click "Convert"
    Check "Video: conversion completes" (WaitQueueIdle 90)
    $mkv = Join-Path $in "Holiday in Lisbon.mkv"
    Check "Video: MKV created" (Test-Path $mkv)
    if (Test-Path $mkv) { Check "Video: resized to 720p, aspect kept" ((Probe $mkv "stream=width,height") -like "1280,720*") (Probe $mkv "stream=width,height") }

    # Same conversion again: must ask before overwriting.
    Nav "Video"; Launch @($holiday); WaitFor "Holiday in Lisbon.mp4*" 15 -Like | Out-Null
    SelectItem "MKV"
    Click "Convert"
    Check "Overwrite: asks first" ([bool](WaitFor "A file with this name already exists" 10))
    ClickDialog "A file with this name already exists" "Keep both"
    WaitQueueIdle 90 | Out-Null
    Check "Overwrite: Keep both adds a number" (Test-Path (Join-Path $in "Holiday in Lisbon (1).mkv"))
    $stamp = (Get-Item $mkv).LastWriteTimeUtc
    Nav "Video"; Launch @($holiday); WaitFor "Holiday in Lisbon.mp4*" 15 -Like | Out-Null
    SelectItem "MKV"
    Click "Convert"
    ClickDialog "A file with this name already exists" "Replace"
    WaitQueueIdle 90 | Out-Null
    Check "Overwrite: Replace updates the file only after approval" ((Get-Item $mkv).LastWriteTimeUtc -gt $stamp -and -not (Test-Path (Join-Path $in "Holiday in Lisbon (2).mkv")))
    Nav "Video"; Launch @($holiday); WaitFor "Holiday in Lisbon.mp4*" 15 -Like | Out-Null
    SelectItem "MKV"
    Click "Convert"
    ClickDialog "A file with this name already exists" "Cancel"
    Start-Sleep 1
    Check "Overwrite: Cancel converts nothing" ((Named "Holiday in Lisbon.mp4*" -Like).Count -gt 0 -and -not (Test-Path (Join-Path $in "Holiday in Lisbon (2).mkv")))
    Click "Clear all"

    # ---- Saved presets: save MKV + 720p, change settings, apply, delete
    Nav "Video"; Launch @($holiday); WaitFor "Holiday in Lisbon.mp4*" 15 -Like | Out-Null
    Check "Premium: video uses the graphics card" ([bool](WaitFor "*(hardware)*" 5 -Like))
    SelectItem "MKV"
    Expand "Advanced settings"
    ComboSelect "Resolution" "720p"
    Expand "Presets"
    ClickLike "Save current settings as a preset*" 5
    Check "Presets: name prompt shown" ([bool](WaitFor "Save preset" 10))
    SetText "Preset name" "Phone video"
    ClickDialog "Save preset" "Save"
    Check "Presets: saved" ([bool](WaitFor "*Saved*Phone video*" 5 -Like))
    Check "Presets: stored on disk" ((Test-Path (Join-Path $data "presets.json")) -and ((Get-Content (Join-Path $data "presets.json") -Raw) -match "Phone video"))
    SelectItem "MP4"
    ComboSelect "Resolution" "Original"
    Expand "Presets"
    Click "Phone video" 0 5
    Check "Presets: applied message" ([bool](WaitFor "*Applied*Phone video*" 5 -Like))
    Check "Presets: format restored" (IsSelected "MKV")
    Check "Presets: resolution restored" ([bool](WaitFor "*(hardware)*1280*720*" 5 -Like) -or [bool](WaitFor "*720p*" 5 -Like))
    Expand "Presets"
    Expand "Delete a preset"
    Click "Delete Phone video" 0 5
    ClickDialog "Delete preset?" "Delete"
    Check "Presets: deleted" ([bool](WaitFor "*Deleted*Phone video*" 5 -Like) -and -not ((Get-Content (Join-Path $data "presets.json") -Raw) -match "Phone video"))
    Click "Clear all"

    # ============================================================== 4. Audio page (extract from video)
    Nav "Audio"; Launch @($holiday)
    Check "Audio: video accepted for extraction" ([bool](WaitFor "Holiday in Lisbon.mp4*" 15 -Like))
    Click "Convert"
    WaitQueueIdle 60 | Out-Null
    $mp3 = Join-Path $in "Holiday in Lisbon.mp3"
    Check "Audio: MP3 extracted" ((Test-Path $mp3) -and (Probe $mp3 "stream=codec_name") -eq "mp3")

    # ============================================================== 5. Image page (transparency approval)
    Nav "Image"; Launch @($png)
    WaitFor "Logo with transparency.png*" 15 -Like | Out-Null
    SelectItem "JPEG"
    Check "Image: transparency needs a decision" ([bool](WaitFor "Fill with background" 10))
    Check "Image: Convert disabled until decided" (-not (Invokable "Convert")[0].Current.IsEnabled)
    Click "Fill with background"
    Click "Convert"
    WaitQueueIdle 60 | Out-Null
    $jpg = Join-Path $in "Logo with transparency.jpg"
    Check "Image: JPEG created without alpha" ((Test-Path $jpg) -and (Probe $jpg "stream=pix_fmt") -notmatch "a")

    # ============================================================== 6. Compression Studio (target size)
    Nav "Compress"; Launch @($long)
    WaitFor "Long interview.mp4*" 15 -Like | Out-Null
    SetNumber "Target size in megabytes" 8
    Click "Compress"
    WaitQueueIdle 180 | Out-Null
    $out = Get-ChildItem $in -Filter "Long interview*.mp4" | Where-Object Name -ne "Long interview.mp4" | Select-Object -First 1
    $mb = if ($out) { [math]::Round($out.Length / 1MB, 2) } else { 0 }
    Check "Compress: target 8 MB lands close (at most 12% over)" ($mb -gt 6.0 -and $mb -le 8.96) "$mb MB"
    Check "Compress: user told the video was resized to fit" ((Named "*of 8.0 MB target*" -Like).Count -gt 0 -or (Named "*target 8.0 MB*" -Like).Count -gt 0)
    Check "Compress: queue shows savings" ([bool](WaitFor "*saved*" 5 -Like))

    # ============================================================== 7. Queue controls
    Nav "Video"; Launch @($long); WaitFor "Long interview.mp4*" 15 -Like | Out-Null
    SelectItem "WebM"
    Click "Convert"
    WaitFor "Pause" 20 | Out-Null
    Start-Sleep 2
    Click "Pause"
    Check "Queue: pause" ([bool](WaitFor "Paused" 10))
    Click "Resume"
    Check "Queue: resume" ([bool](WaitGone "Paused" 10))
    Click "Cancel"
    Check "Queue: cancel" ([bool](WaitFor "Cancelled" 15))
    Check "Queue: cancelled job leaves no files" (-not (Test-Path (Join-Path $in "Long interview.webm")) -and @(Get-ChildItem $in -Force -Filter ".~cs-*").Count -eq 0)
    Click "Retry"
    Check "Queue: retry restarts" ([bool](WaitFor "Pause" 20))
    Click "Cancel all"
    Check "Queue: cancel all asks first" ([bool](WaitFor "Cancel all conversions?" 10))
    ClickDialog "Cancel all conversions?" "Cancel all"
    Start-Sleep 3
    Click "Clear finished"
    Check "Queue: clear finished empties list" ([bool](WaitFor "Nothing in the queue" 10))

    # ============================================================== 8. History
    Nav "History"
    $rows = (Named "Remove from history").Count
    Check "History: conversions recorded" ($rows -ge 5) "$rows rows"
    SetText "Search history" "Lisbon"
    $filtered = (Named "Remove from history").Count
    Check "History: search filters" ($filtered -ge 1 -and $filtered -lt $rows) "$filtered of $rows"
    SetText "Search history" ""
    # Count from the page summary ("15 conversions"): the list recycles rows, so counting buttons is unreliable.
    function HistoryTotal {
        foreach ($t in @(Named "* conversions*" -Like)) { if ($t.Current.Name -match '^(\d+) conversions') { return [int]$Matches[1] } }
        return -1
    }
    $deadline = (Get-Date).AddSeconds(5)
    while ((HistoryTotal) -ne $rows -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    $totalBefore = HistoryTotal
    Click "Remove from history"
    $deadline = (Get-Date).AddSeconds(5)
    while ((HistoryTotal) -ne $totalBefore - 1 -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    Check "History: remove one entry" ((HistoryTotal) -eq $totalBefore - 1) "$totalBefore -> $(HistoryTotal)"
    Click "Clear history"
    Check "History: clear asks first" ([bool](WaitFor "Clear conversion history?" 10))
    ClickDialog "Clear conversion history?" "Clear history"
    Check "History: cleared" ([bool](WaitFor "No conversions yet" 10))

    # ============================================================== 9. Settings
    Nav "Settings"
    $settingsFile = Join-Path $data "settings.json"
    ComboSelect "Theme" "Dark"
    Check "Settings: theme saved" ((Get-Content $settingsFile -Raw) -match '"Theme":\s*"Dark"')
    ComboSelect "Theme" "Use Windows setting"
    ComboSelect "Simultaneous conversions" "1 at a time"
    Check "Settings: concurrency saved" ((Get-Content $settingsFile -Raw) -match '"MaxConcurrentJobs":\s*1')
    Toggle "Hardware acceleration"
    Check "Settings: hardware off saved" ((Get-Content $settingsFile -Raw) -match '"HardwareAcceleration":\s*"Off"')
    Toggle "Conversion history"
    Check "Settings: history off saved" ((Get-Content $settingsFile -Raw) -match '"HistoryEnabled":\s*false')

    # With hardware off and history off, convert once: software encoder and nothing recorded.
    Nav "Convert"; Launch @($holiday); WaitFor "Holiday in Lisbon.mp4*" 15 -Like | Out-Null
    SelectItem "MOV"
    Start-Sleep 1
    Check "Settings: hardware off plans software encoding" ((Named "H.264 *Mbps*" -Like).Count -gt 0 -and (Named "*(hardware)*" -Like).Count -eq 0)
    Click "Convert"
    WaitQueueIdle 90 | Out-Null
    Check "Settings: conversion with hardware off succeeds" (Test-Path (Join-Path $in "Holiday in Lisbon.mov"))
    Nav "History"
    Check "Settings: history off records nothing" ([bool](WaitFor "No conversions yet" 5))
    Check "History: off banner shown" ([bool](WaitFor "History is turned off" 5))
    Nav "Settings"
    Toggle "Hardware acceleration"; Toggle "Conversion history"
    ComboSelect "Simultaneous conversions" "Automatic*" -Like
    Click "Clean now"
    Check "Settings: clean now reports" ([bool](WaitFor "*Nothing to clean up*" 5 -Like) -or [bool](WaitFor "*temporary file*" 5 -Like))
    $notepadBefore = @(Get-Process notepad -ErrorAction SilentlyContinue).Id
    Click "Licences"
    Start-Sleep 2
    $newNotepad = @(Get-Process notepad -ErrorAction SilentlyContinue | Where-Object { $notepadBefore -notcontains $_.Id })
    Check "Settings: licences open" ($newNotepad.Count -ge 1 -or @(Get-Process notepad -ErrorAction SilentlyContinue).Count -ge 1)
    $newNotepad | Stop-Process -Force -ErrorAction SilentlyContinue

    # ============================================================== 10. Keyboard shortcuts
    Add-Type -AssemblyName System.Windows.Forms
    $navItem = @(Named "Convert" | Where-Object { [bool]$_.GetCurrentPropertyValue($AE::IsSelectionItemPatternAvailableProperty) }) | Select-Object -First 1
    try { $navItem.SetFocus() } catch { }
    Start-Sleep 1
    $focused = $AE::FocusedElement
    if ($focused.Current.ProcessId -ne (AppProcess).Id) {
        # Windows won't let a background script take keyboard focus from another app.
        Skip "Shortcut Ctrl+3 / Ctrl+6" "keyboard focus is held by another app ($($focused.Current.Name)); test manually"
    } else {
        [System.Windows.Forms.SendKeys]::SendWait("^3"); Start-Sleep 1
        Check "Shortcut Ctrl+3 opens Audio" (IsSelected "Audio")
        [System.Windows.Forms.SendKeys]::SendWait("^6"); Start-Sleep 1
        Check "Shortcut Ctrl+6 opens Queue" (IsSelected "Queue")
    }

    # ============================================================== 11. Closing during a conversion
    Nav "Video"; Launch @($long); WaitFor "Long interview.mp4*" 15 -Like | Out-Null
    SelectItem "WebM"
    Click "Convert"
    WaitFor "Pause" 20 | Out-Null
    Start-Sleep 2
    (Window).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Check "Close: warns about running conversions" ([bool](WaitFor "Conversions are still running" 10))
    ClickDialog "Conversions are still running" "Quit and cancel"
    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Process ConvertStudio -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
    Check "Close: app exits" (-not (Get-Process ConvertStudio -ErrorAction SilentlyContinue))
    Check "Close: FFmpeg stopped too" (-not (Get-Process ffmpeg -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root*" }))
    Check "Close: no partial files left" (@(Get-ChildItem $in -Force -Filter ".~cs-*").Count -eq 0 -and -not (Test-Path (Join-Path $in "Long interview.webm")))
    Check "Close: thumbnails cleaned" (@(Get-ChildItem (Join-Path $data "Temp") -File -ErrorAction SilentlyContinue).Count -eq 0)
}
catch {
    Check "Walkthrough step" $false $_.Exception.Message
    try { & (Join-Path $PSScriptRoot "capture-window.ps1") -ProcessName ConvertStudio -OutFile (Join-Path $WorkDir "failure.png") | Out-Null } catch { }
}
finally {
    Get-Process ConvertStudio -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep 1

    # ============================================================== 12. Log scan
    $newLines = @(Get-Content $log | Select-Object -Skip $logStart)
    $errors = @($newLines | Where-Object { $_ -match "\[Error\]" })
    Check "Log: no errors during walkthrough" ($errors.Count -eq 0) ($errors | Select-Object -First 3 | Out-String)
    $leaks = @($newLines | Where-Object { $_ -match "Holiday|Lisbon|Morning|Logo with|Long interview|[A-Za-z]:\\" })
    Check "Log: no file names or paths" ($leaks.Count -eq 0) ($leaks | Select-Object -First 3 | Out-String)

    # Restore the user's settings and history.
    foreach ($f in "history.db", "history.db-wal", "history.db-shm") {
        $b = Join-Path $backup $f
        $target = Join-Path $data $f
        if (Test-Path $b) { Copy-Item $b $target -Force } elseif (Test-Path $target) { Move-Item $target (Join-Path $backup "$f.from-walkthrough") -Force }
    }
    $activePresets = Join-Path $backup "presets.active.json"
    if (Test-Path $activePresets) { Copy-Item $activePresets (Join-Path $data "presets.json") -Force }
    elseif (Test-Path (Join-Path $data "presets.json")) { Move-Item (Join-Path $data "presets.json") (Join-Path $backup "presets.from-walkthrough.json") -Force }
    $active = Join-Path $backup "settings.active.json"
    if (Test-Path $active) { Copy-Item $active (Join-Path $data "settings.json") -Force }
    elseif (Test-Path (Join-Path $data "settings.json")) { Move-Item (Join-Path $data "settings.json") (Join-Path $backup "settings.from-walkthrough.json") -Force }

    $pass = @($results | Where-Object Result -eq "PASS").Count
    $fail = @($results | Where-Object Result -eq "FAIL").Count
    $skip = @($results | Where-Object Result -eq "SKIP").Count
    Write-Host ""
    Write-Host "WALKTHROUGH: $pass passed, $fail failed, $skip skipped"
    $results | Export-Csv (Join-Path $WorkDir "results.csv") -NoTypeInformation
}
