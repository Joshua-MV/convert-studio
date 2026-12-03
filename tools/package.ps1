<#
.SYNOPSIS
  Builds the Microsoft Store MSIX package for Convert Studio.

.DESCRIPTION
  1. Refuses to build a Store submission while the development placeholder identity or Store ID is present
     (purchases would never unlock). Use -LocalTest to build a local test package anyway.
  2. Verifies the Release build contains no development purchase code (verify-release.ps1).
  3. Regenerates the FFmpeg integrity manifest.
  4. Publishes an unsigned MSIX per architecture to artifacts\msix. The Store signs packages on ingestion.

.PARAMETER Platforms
  Architectures to build. Default: x64. ARM64 requires an ARM64 FFmpeg build.

.PARAMETER LocalTest
  Allow the placeholder identity/Store ID, for local sideload testing only. Never submit such a package.
#>
param(
    [string[]]$Platforms = @("x64"),
    [switch]$LocalTest
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$env:PATH = "C:\Program Files\dotnet;" + $env:PATH
$out = Join-Path $root "artifacts\msix"

# ---- Store readiness: real identity and Premium Store ID must be filled in.
$manifest = Get-Content (Join-Path $root "src\ConvertStudio.App\Package.appxmanifest") -Raw
$policy = Get-Content (Join-Path $root "src\ConvertStudio.Core\Licensing\entitlement-policy.json") -Raw | ConvertFrom-Json
$problems = @()
if ($manifest -match 'Name="ConvertStudio\.Development"' -or $manifest -match 'CN=Convert Studio Development') {
    $problems += "Package.appxmanifest still has the development Identity Name/Publisher. Copy them from Partner Center > Product identity."
}
$storeIdOk = ($policy.premiumStoreId -match '^[A-Za-z0-9]{12}$') -and ($policy.premiumStoreId -notmatch 'PLACEHOLDER')
if (-not $storeIdOk) {
    $problems += "entitlement-policy.json premiumStoreId is not a real 12-character Store ID. Copy it from the Premium add-on in Partner Center."
}
if ($problems.Count -gt 0) {
    if ($LocalTest) {
        foreach ($p in $problems) { Write-Warning "$p (allowed with -LocalTest; do NOT submit this package)" }
    }
    else {
        foreach ($p in $problems) { Write-Host "NOT READY: $p" -ForegroundColor Red }
        throw "Not ready for Store submission. Fix the above, or use -LocalTest for a local test package."
    }
}

# ---- Release build must not contain development purchase code.
& (Join-Path $PSScriptRoot "verify-release.ps1")
if ($LASTEXITCODE -ne 0) { throw "Release verification failed" }
& (Join-Path $PSScriptRoot "update-ffmpeg.ps1") -ManifestOnly

New-Item -ItemType Directory -Force $out | Out-Null
foreach ($platform in $Platforms) {
    $rid = if ($platform -eq "ARM64") { "win-arm64" } else { "win-x64" }
    $staging = (Join-Path ([IO.Path]::GetTempPath()) ("cs-msix-" + [guid]::NewGuid().ToString("N"))) + "\"
    $dotnetArgs = @(
        "publish", (Join-Path $root "src\ConvertStudio.App\ConvertStudio.App.csproj"),
        "-c", "Release", "-p:Platform=$platform", "-r", $rid,
        "-p:WindowsPackageType=MSIX", "-p:GenerateAppxPackageOnBuild=true",
        "-p:AppxPackageSigningEnabled=false", "-p:AppxPackageDir=$staging", "-nologo", "-v", "q"
    )
    & dotnet @dotnetArgs
    if ($LASTEXITCODE -ne 0) { throw "Packaging failed for $platform" }
    $msix = Get-ChildItem $staging -Recurse -Filter *.msix | Select-Object -First 1
    if (-not $msix) { throw "No MSIX produced for $platform" }
    $dest = Join-Path $out $msix.Name
    Copy-Item $msix.FullName $dest -Force
    Remove-Item $staging -Recurse -Force
    "{0}  ({1:N1} MB)" -f $dest, ((Get-Item $dest).Length / 1MB)
}
