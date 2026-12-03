<#
.SYNOPSIS
  Builds Release and proves the development purchase simulator is not in it.

.DESCRIPTION
  Fails if any Release assembly contains the DevelopmentLicenseProvider type, the DEV_LICENSING developer UI,
  or the debug-only command-line switches. Run before every Store submission.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$env:PATH = "C:\Program Files\dotnet;" + $env:PATH

dotnet build (Join-Path $root "src\ConvertStudio.App\ConvertStudio.App.csproj") -c Release -p:Platform=x64 -r win-x64 -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Release build failed" }

$out = Join-Path $root "src\ConvertStudio.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64"
$failures = @()
foreach ($dll in "ConvertStudio.Core.dll", "ConvertStudio.dll") {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $out $dll))
    $text = [Text.Encoding]::UTF8.GetString($bytes) + [Text.Encoding]::Unicode.GetString($bytes)
    foreach ($marker in "DevelopmentLicenseProvider", "--dev-purchase", "Developer (debug builds only)", "SimulateOffline", "CONVERTSTUDIO_USE_STORE") {
        if ($text.Contains($marker)) { $failures += "$dll contains '$marker'" }
    }
}
if ($failures.Count -gt 0) { $failures | ForEach-Object { Write-Error $_ }; exit 1 }
Write-Host "OK: Release build contains no development purchase code." -ForegroundColor Green
