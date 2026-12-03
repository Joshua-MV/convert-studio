<#
.SYNOPSIS
  Installs the Store MSIX build locally (Developer Mode required), tests it as a packaged app, then uninstalls it.

.DESCRIPTION
  Checks the things that only happen in the Store version:
   - the app runs with package identity (Release build, real StoreLicenseProvider, no simulator);
   - FFmpeg runs from the protected package folder and a real conversion succeeds;
   - app data goes to the package's private storage (virtualised %LOCALAPPDATA%);
   - the real Microsoft Store purchase path fails safely while the app isn't associated with Partner Center
     (no Premium without a licence);
   - uninstalling removes the app and its private data.

.PARAMETER Msix
  The package to test (default: newest in artifacts\msix).
#>
param([string]$Msix, [string]$WorkDir = (Join-Path ([IO.Path]::GetTempPath()) "cs-packaged-test"))

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.IO.Compression.FileSystem
$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$results = New-Object System.Collections.Generic.List[object]
function Check([string]$what, [bool]$ok, [string]$detail = "") {
    $results.Add([pscustomobject]@{ Result = $(if ($ok) { "PASS" } else { "FAIL" }); Check = $what; Detail = $detail })
    Write-Host ("[{0}] {1} {2}" -f $(if ($ok) { "PASS" } else { "FAIL" }), $what, $detail)
}

$dev = (Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock" -ErrorAction SilentlyContinue).AllowDevelopmentWithoutDevLicense
if ($dev -ne 1) { throw "Developer Mode is off. Turn it on in Settings > System > For developers." }
if (-not $Msix) { $Msix = (Get-ChildItem (Join-Path $root "artifacts\msix") -Filter *.msix | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName }

# ---- Install (register the unpacked layout; Developer Mode allows unsigned registration)
Get-Process ConvertStudio -ErrorAction SilentlyContinue | Stop-Process -Force
Get-AppxPackage ConvertStudio.* | Remove-AppxPackage -ErrorAction SilentlyContinue
if (Test-Path $WorkDir) { Remove-Item $WorkDir -Recurse -Force }
$layout = Join-Path $WorkDir "layout"; $media = Join-Path $WorkDir "media"
New-Item -ItemType Directory -Force $layout, $media | Out-Null
[IO.Compression.ZipFile]::ExtractToDirectory($Msix, $layout)
Remove-Item (Join-Path $layout "AppxSignature.p7x"), (Join-Path $layout "AppxBlockMap.xml"), (Join-Path $layout "[Content_Types].xml") -ErrorAction SilentlyContinue
Add-AppxPackage -Register (Join-Path $layout "AppxManifest.xml")
$pkg = Get-AppxPackage ConvertStudio.* | Select-Object -First 1
Check "Package installs" ($null -ne $pkg) $pkg.PackageFullName
$pfn = $pkg.PackageFamilyName
$privateData = Join-Path $env:LOCALAPPDATA "Packages\$pfn"

& (Join-Path $root "tools\ffmpeg\ffmpeg.exe") -hide_banner -loglevel error -y -f lavfi -i "testsrc2=s=1280x720:r=30:d=5" -f lavfi -i "sine=d=5" -c:v libopenh264 -b:v 2M -c:a aac -shortest (Join-Path $media "Packaged test.mp4")

# Find the app's real top-level window by title and process (a packaged app can own more than one window).
function Win {
    $ids = @(Get-Process ConvertStudio -ErrorAction SilentlyContinue).Id
    if (-not $ids) { return $null }
    $AE::RootElement.FindAll($Scope::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, "Convert Studio"))) |
        Where-Object { $ids -contains $_.Current.ProcessId } | Select-Object -First 1
}
function Named($w, [string]$name) { @($w.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)))) }
function Like($w, [string]$pattern) { @($w.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like $pattern }) }
function WaitLike([string]$pattern, [int]$s = 15) { $d = (Get-Date).AddSeconds($s); while ((Get-Date) -lt $d) { $w = Win; if ($w) { try { $h = Like $w $pattern; if ($h.Count) { return $h[0] } } catch { } }; Start-Sleep -Milliseconds 300 }; $null }
function Invoke1($w, [string]$name) { $e = Named $w $name | Where-Object { $_.GetCurrentPropertyValue($AE::IsInvokePatternAvailableProperty) } | Select-Object -First 1; if (-not $e) { throw "No '$name'" }; $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 600 }
function Select1($w, [string]$name) { $e = Named $w $name | Where-Object { $_.GetCurrentPropertyValue($AE::IsSelectionItemPatternAvailableProperty) } | Select-Object -First 1; if (-not $e) { throw "No '$name'" }; $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 800 }

try {
    # ---- Launch through the package (gives package identity)
    Start-Process "shell:AppsFolder\$pfn!App"
    $deadline = (Get-Date).AddSeconds(30); while (-not (Win) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
    $proc = Get-Process ConvertStudio | Select-Object -First 1
    Check "Packaged app starts" ($null -ne (Win))
    Check "Runs from the package folder" ($proc.Path -like "$layout*") $proc.Path
    Start-Sleep 6
    $w = Win
    Select1 $w "Settings"
    # Settings content (and the engine details) load in the background; wait for them.
    $version = WaitLike "Version *" 20
    Check "Has package identity (no 'development build' label)" ($null -ne $version -and $version.Current.Name -notlike "*development build*") $(if ($version) { $version.Current.Name })
    Check "No purchase simulator in Store build" ((Like (Win) "Developer (debug builds only)").Count -eq 0)
    Check "Engine verified inside package" ([bool](WaitLike "*FFmpeg n8.1*" 30))
    $w = Win

    # ---- Real Store licensing while not associated with Partner Center
    Select1 $w "Get Premium"
    Start-Sleep 3
    Check "Not Premium without a Store licence" ((Named $w "Get Premium").Count -gt 0 -and (Like $w "Premium is active").Count -eq 0)
    $buy = Named $w "Unlock Premium" | Where-Object { $_.GetCurrentPropertyValue($AE::IsInvokePatternAvailableProperty) } | Select-Object -First 1
    if ($buy -and $buy.Current.IsEnabled) {
        $buy.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        # Unassociated app: the Store either answers with an error or doesn't answer. Either way the user must get a
        # message and the page back within ~45 s, and Premium must stay locked.
        $msg = WaitLike "*Still waiting for the Microsoft Store*" 60
        if (-not $msg) { $msg = WaitLike "*couldn't*" 2 }
        if (-not $msg) { $msg = WaitLike "*haven't been charged*" 2 }   # Store answered "not purchased"
        & (Join-Path $root "tools\capture-window.ps1") -ProcessName ConvertStudio -OutFile (Join-Path $WorkDir "purchase-attempt.png") | Out-Null
        $w = Win
        Check "Purchase attempt gives the user a message" ($null -ne $msg) $(if ($msg) { $msg.Current.Name.Substring(0, [Math]::Min(70, $msg.Current.Name.Length)) })
        Check "Purchase attempt does not unlock Premium" ((Named $w "Get Premium").Count -gt 0)
        $buy = Named $w "Unlock Premium" | Where-Object { $_.GetCurrentPropertyValue($AE::IsInvokePatternAvailableProperty) } | Select-Object -First 1
        if ($msg.Current.Name -like "*Still waiting*") {
            Check "Page is usable again while the Store is slow" ($buy.Current.IsEnabled)
            $buy.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Check "Second click can't start a second purchase" ([bool](WaitLike "*already in progress*" 10))
        }
    }
    else { Check "Purchase button state" $true "disabled (no Store product found), so nothing can be bought" }

    # ---- A real conversion inside the package, via the Windows file picker
    Select1 $w "Convert"
    Invoke1 $w "Browse files"
    # The Windows "Open" dialog: a top-level window, or a window owned by the app's main window.
    $picker = $null; $deadline = (Get-Date).AddSeconds(20)
    $openCond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, "Open")
    while (-not $picker -and (Get-Date) -lt $deadline) {
        $picker = @($AE::RootElement.FindAll($Scope::Children, $openCond)) + @((Win).FindAll($Scope::Children, $openCond)) |
            Where-Object { $_ -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window } | Select-Object -First 1
        if (-not $picker) { Start-Sleep -Milliseconds 400 }
    }
    if (-not $picker) { throw "The Windows file picker didn't appear" }
    # The dialog's controls aren't all exposed to UI Automation when hosted, so fill it in by window messages.
    . (Join-Path $PSScriptRoot "FileDialogDriver.ps1")
    $filled = $false; $deadline = (Get-Date).AddSeconds(15)
    while (-not $filled -and (Get-Date) -lt $deadline) {
        $filled = [FileDialogDriver]::Open([IntPtr]$picker.Current.NativeWindowHandle, (Join-Path $media "Packaged test.mp4"))
        if (-not $filled) { Start-Sleep -Milliseconds 500 }
    }
    Check "File added through the Windows file picker" ([bool](WaitLike "Packaged test.mp4*" 15))
    Start-Sleep 2
    $w = Win
    Invoke1 $w "Convert"
    $done = WaitLike "All * done" 90
    Check "Conversion runs inside the package (FFmpeg from package folder)" ([bool]$done -and (Test-Path (Join-Path $media "Packaged test (1).mp4")))
    Check "Free Store build doesn't use the graphics card" ((Like (Win) "*(hardware)*").Count -eq 0)

    # ---- Private storage
    $local = Join-Path $privateData "LocalState"
    Check "History saved in the package's private storage" (Test-Path (Join-Path $local "history.db"))
    Check "Log written in the package's private storage" (@(Get-ChildItem (Join-Path $local "Logs") -Filter "app-*.log" -ErrorAction SilentlyContinue).Count -gt 0)
}
catch {
    Check "Packaged test step" $false $_.Exception.Message
    try { & (Join-Path $root "tools\capture-window.ps1") -ProcessName ConvertStudio -OutFile (Join-Path $WorkDir "failure.png") | Out-Null } catch { }
}
finally {
    Get-Process ConvertStudio -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep 1
    # ---- Clean uninstall
    Get-AppxPackage ConvertStudio.* | Remove-AppxPackage
    Start-Sleep 2
    Check "Uninstall removes the app" ($null -eq (Get-AppxPackage ConvertStudio.*))
    Check "Uninstall removes the app's private data" (-not (Test-Path $privateData))
    $pass = @($results | Where-Object Result -eq "PASS").Count; $fail = @($results | Where-Object Result -eq "FAIL").Count
    Write-Host "PACKAGED TEST: $pass passed, $fail failed"
}
