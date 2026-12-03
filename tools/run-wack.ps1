<#
.SYNOPSIS
  Runs the Windows App Certification Kit (the Store's automated checks) on the Convert Studio MSIX.
  Must be run from an ADMINISTRATOR PowerShell window.

.DESCRIPTION
  The kit installs the package to test it, and Windows only installs signed packages. This script:
   1. creates a temporary self-signed test certificate matching the package Publisher;
   2. trusts it for this machine (LocalMachine\TrustedPeople) and signs a COPY of the package;
   3. runs the certification kit and saves the report next to the package;
   4. ALWAYS removes the certificate again, even if something fails.
  The Store re-signs packages with Microsoft's certificate, so this test signature is never shipped.
#>
param([string]$Msix)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { throw "Run this from an administrator PowerShell window." }

if (-not $Msix) { $Msix = (Get-ChildItem (Join-Path $root "artifacts\msix") -Filter *.msix | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName }
$appcert = "C:\Program Files (x86)\Windows Kits\10\App Certification Kit\appcert.exe"
$signtool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Recurse -Filter signtool.exe | Where-Object FullName -match "\\x64\\" | Sort-Object FullName -Descending | Select-Object -First 1
if (-not (Test-Path $appcert) -or -not $signtool) { throw "Windows SDK App Certification Kit or signtool not found." }

# Publisher must match the package manifest exactly.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($Msix)
$reader = New-Object IO.StreamReader($zip.GetEntry("AppxManifest.xml").Open())
$manifest = [xml]$reader.ReadToEnd(); $reader.Close(); $zip.Dispose()
$publisher = $manifest.Package.Identity.Publisher

$signed = [IO.Path]::ChangeExtension($Msix, ".wack-signed.msix")
Copy-Item $Msix $signed -Force
$cert = $null
try {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $publisher -CertStoreLocation Cert:\CurrentUser\My `
        -FriendlyName "Convert Studio WACK test (temporary)" -NotAfter (Get-Date).AddDays(1) -TextExtension @("2.5.29.19={text}")
    $cer = Join-Path $env:TEMP "cs-wack-test.cer"
    Export-Certificate -Cert $cert -FilePath $cer | Out-Null
    Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
    & $signtool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint $signed
    if ($LASTEXITCODE -ne 0) { throw "Signing failed" }

    $report = [IO.Path]::ChangeExtension($Msix, ".wack-report.xml")
    & $appcert reset | Out-Null
    & $appcert test -appxpackagepath $signed -reportoutputpath $report
    Write-Host ""
    Write-Host "Report: $report"
    $xml = [xml](Get-Content $report)
    Write-Host ("Overall result: " + $xml.REPORT.OVERALL_RESULT) -ForegroundColor Cyan
    foreach ($test in $xml.SelectNodes("//TEST")) {
        $result = $test.SelectSingleNode("RESULT").InnerText
        if ($result -eq "PASS") { continue }
        $optional = if ($test.OPTIONAL -eq "TRUE") { " (optional test; doesn't block certification)" } else { "" }
        Write-Host ("  {0}: {1}{2}" -f $result, $test.NAME, $optional) -ForegroundColor Yellow
    }
}
finally {
    # Always undo the trust change.
    if ($cert) {
        Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $cert.Thumbprint | Remove-Item -ErrorAction SilentlyContinue
        Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)" -ErrorAction SilentlyContinue
        Write-Host "Temporary test certificate removed."
    }
    Remove-Item $signed -ErrorAction SilentlyContinue
    Get-AppxPackage ConvertStudio.* | Remove-AppxPackage -ErrorAction SilentlyContinue
}
