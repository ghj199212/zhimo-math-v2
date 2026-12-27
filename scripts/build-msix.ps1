<#
.SYNOPSIS
  Build the Microsoft Store MSIX package for Zhimo Math (unsigned; Store re-signs).
.DESCRIPTION
  Run on Windows (CI windows-latest) after `npm run tauri build -- --no-bundle`
  or a full tauri build. Assembles a staging folder with the Tauri exe,
  generated logo assets and AppxManifest.xml, then calls makeappx pack.
  ASCII-only on purpose: Windows PowerShell 5.1 misreads UTF-8 without BOM.
.PARAMETER IdentityName
  Package identity name from Partner Center (Product identity page).
  Defaults to the placeholder in the manifest (package will not pass Store
  validation until replaced).
.PARAMETER Publisher
  Publisher distinguished name from Partner Center, e.g. CN=xxxx-xxxx-...
.PARAMETER Version
  Four-part version. Defaults to the version in src-tauri/tauri.conf.json + .0
.PARAMETER ExePath
  Path to zhimo-math.exe. Auto-detected under src-tauri/target/release if omitted.
.PARAMETER OutputDir
  Where the .msix is written. Default: dist-msix under repo root.
.PARAMETER SignForLocalTest
  Also create a self-signed cert matching the Publisher and sign the package
  so it can be sideloaded locally for testing. Never use for Store submission.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/build-msix.ps1 `
    -IdentityName "12345GaoHongji.ZhiMoMath" -Publisher "CN=ABCD1234-..."
#>
[CmdletBinding()]
param(
    [string]$IdentityName = "__IDENTITY_NAME__",
    [string]$Publisher = "__PUBLISHER__",
    [string]$Version = "",
    [string]$ExePath = "",
    [string]$OutputDir = "",
    [switch]$SignForLocalTest
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDir) { $OutputDir = Join-Path $root "dist-msix" }

# --- version ---------------------------------------------------------------
if (-not $Version) {
    $conf = Get-Content (Join-Path $root "src-tauri/tauri.conf.json") -Raw | ConvertFrom-Json
    $Version = "$($conf.version).0"
}
if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Version must be four-part, got: $Version" }
Write-Host "Version: $Version"

# --- locate exe -------------------------------------------------------------
if (-not $ExePath) {
    $candidates = Get-ChildItem (Join-Path $root "src-tauri/target") -Recurse -Filter "zhimo-math.exe" -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\deps\\|\\build\\|\\bundle\\' } |
        Sort-Object LastWriteTime -Descending
    if (-not $candidates) { throw "zhimo-math.exe not found. Run 'npm run tauri build' first." }
    $ExePath = $candidates[0].FullName
}
if (-not (Test-Path $ExePath)) { throw "Exe not found: $ExePath" }
Write-Host "Exe: $ExePath"

# --- staging ----------------------------------------------------------------
$stage = Join-Path $OutputDir "staging"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $stage "Assets") | Out-Null
Copy-Item $ExePath (Join-Path $stage "zhimo-math.exe")

python (Join-Path $root "scripts/make-store-assets.py") (Join-Path $stage "Assets")
if ($LASTEXITCODE -ne 0) { throw "make-store-assets.py failed" }

$manifest = Get-Content (Join-Path $root "packaging/msix/AppxManifest.xml") -Raw -Encoding UTF8
$manifest = $manifest.Replace("__IDENTITY_NAME__", $IdentityName).Replace("__PUBLISHER__", $Publisher)
$manifest = $manifest -replace '(\s)Version="\d+\.\d+\.\d+\.\d+"', "`$1Version=`"$Version`""
# Write UTF-8 without BOM; makeappx accepts it.
[IO.File]::WriteAllText((Join-Path $stage "AppxManifest.xml"), $manifest,
    (New-Object Text.UTF8Encoding($false)))

# --- makeappx ---------------------------------------------------------------
$makeappx = Get-Command makeappx.exe -ErrorAction SilentlyContinue
if (-not $makeappx) {
    $kits = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending
    foreach ($kit in $kits) {
        $p = Join-Path $kit.FullName "x64\makeappx.exe"
        if (Test-Path $p) { $makeappx = $p; break }
    }
}
if (-not $makeappx) { throw "makeappx.exe not found. Install the Windows 10/11 SDK." }
$makeappxPath = if ($makeappx -is [string]) { $makeappx } else { $makeappx.Source }

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$msix = Join-Path $OutputDir "zhimo-math_$Version`_x64.msix"
if (Test-Path $msix) { Remove-Item $msix -Force }
& $makeappxPath pack /d $stage /p $msix /o
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed ($LASTEXITCODE)" }
Write-Host "MSIX written: $msix"

# --- optional local test signing -------------------------------------------
if ($SignForLocalTest) {
    if ($Publisher -eq "__PUBLISHER__") {
        throw "SignForLocalTest needs a real -Publisher value to match the cert subject."
    }
    $cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher `
        -KeyUsage DigitalSignature -FriendlyName "ZhimoMath Local Test" `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
    $pfx = Join-Path $OutputDir "local-test.pfx"
    $pwd = ConvertTo-SecureString "zhimo-local-test" -AsPlainText -Force
    Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $pwd | Out-Null
    $signtool = Join-Path (Split-Path $makeappxPath) "signtool.exe"
    & $signtool sign /fd SHA256 /a /f $pfx /p "zhimo-local-test" $msix
    if ($LASTEXITCODE -ne 0) { throw "signtool failed ($LASTEXITCODE)" }
    Write-Host "Signed for LOCAL TEST ONLY. Install the cert to LocalMachine\TrustedPeople first, then Add-AppxPackage."
}
