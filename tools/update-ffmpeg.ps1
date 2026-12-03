<#
.SYNOPSIS
  Downloads and installs the LGPL FFmpeg build used by Convert Studio, verifies its checksum, and writes the
  integrity manifest that is compiled into the app.

.DESCRIPTION
  Source: https://github.com/BtbN/FFmpeg-Builds (now served from github.com/FFmpeg-Builds/FFmpeg-Builds).
  Only the "lgpl-shared" variant may be used: GPL builds (x264/x265) cannot be shipped in a closed-source app.
  The script refuses any archive whose name does not contain "lgpl-shared" and whose SHA-256 doesn't match the
  release's published checksums.

  After updating FFmpeg, also update THIRD_PARTY_LICENSES.md (version, configure line, source offer) and rerun the
  test suite.

.PARAMETER Branch
  Release branch to install, e.g. "n8.1". Default: n8.1.

.PARAMETER ManifestOnly
  Don't download; just regenerate tools/ffmpeg/ffmpeg-manifest.json from the files already present.
#>
param(
    [string]$Branch = "n8.1",
    [switch]$ManifestOnly
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root "tools\ffmpeg"

function Write-Manifest {
    $files = Get-ChildItem $target -File | Where-Object { $_.Extension -in ".exe", ".dll" -and $_.Name -ne "ffplay.exe" }
    $map = [ordered]@{}
    foreach ($f in $files | Sort-Object Name) { $map[$f.Name] = (Get-FileHash $f.FullName -Algorithm SHA256).Hash }
    $json = $map | ConvertTo-Json
    Set-Content -Path (Join-Path $target "ffmpeg-manifest.json") -Value $json -Encoding utf8
    Write-Host "Wrote integrity manifest for $($map.Count) files."
}

if ($ManifestOnly) { Write-Manifest; return }

$release = Invoke-RestMethod "https://api.github.com/repos/FFmpeg-Builds/FFmpeg-Builds/releases/latest" -Headers @{ "User-Agent" = "ffmpeg-updater" }
$major = $Branch.TrimStart("n")
$asset = $release.assets | Where-Object { $_.name -like "ffmpeg-$Branch-latest-win64-lgpl-shared-$major.zip" } | Select-Object -First 1
if (-not $asset) { throw "No LGPL shared build found for $Branch." }
if ($asset.name -notmatch "lgpl-shared") { throw "Refusing non-LGPL build: $($asset.name)" }
$sums = $release.assets | Where-Object { $_.name -eq "checksums.sha256" } | Select-Object -First 1

$work = Join-Path ([IO.Path]::GetTempPath()) ("ffmpeg-update-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $zip = Join-Path $work $asset.name
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip
    $sumFile = Join-Path $work "checksums.sha256"
    Invoke-WebRequest $sums.browser_download_url -OutFile $sumFile
    $expected = (Select-String -Path $sumFile -Pattern ([regex]::Escape($asset.name))).Line.Split(" ")[0]
    $actual = (Get-FileHash $zip -Algorithm SHA256).Hash
    if ($expected -ne $actual) { throw "Checksum mismatch for $($asset.name)" }
    Write-Host "Checksum verified: $actual"

    Expand-Archive $zip -DestinationPath $work
    $bin = Get-ChildItem $work -Recurse -Directory -Filter bin | Select-Object -First 1
    $licence = Get-ChildItem $work -Recurse -File -Filter LICENSE.txt | Select-Object -First 1

    if (Test-Path $target) { Get-ChildItem $target -File | Remove-Item -Force }
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Copy-Item (Join-Path $bin.FullName "ffmpeg.exe"), (Join-Path $bin.FullName "ffprobe.exe") $target
    Copy-Item (Join-Path $bin.FullName "*.dll") $target
    Copy-Item $licence.FullName (Join-Path $target "LICENSE.txt")
    Set-Content -Path (Join-Path $target "SOURCE.txt") -Encoding utf8 -Value @(
        "Build: $($asset.name)",
        "Release: $($release.tag_name) ($($release.published_at))",
        "SHA-256: $actual",
        "Download: $($asset.browser_download_url)"
    )
    & (Join-Path $target "ffmpeg.exe") -hide_banner -version | Select-Object -First 3 | Add-Content (Join-Path $target "SOURCE.txt")
    Write-Manifest
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
