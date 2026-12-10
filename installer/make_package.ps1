# Sons of the Forest Performance Overhaul - builds the portable setup (one EXE, payload embedded).
#   powershell -ExecutionPolicy Bypass -File installer\make_package.ps1 [-Version 0.6.0-beta.3] [-Offline] [-NoScreenshots]
#
# 1. Stages installer\payload\ (git-ignored) from VERIFIED inputs (every file checked against the hashes pinned below):
#      current\      0.6.0-beta.3: build\release\0.6.0-beta.3\{preload,framegen} (release build, no developer code) + AMD FSR SDK 2.4.0 signed DLLs + licenses
#      rollback051\  0.5.1 public rebuild: build\release\0.5.1-public\{preload,framegen} (tag v0.5.1-public) + licenses
#    each with payload\ (game-relative layout), VERSION.txt and SHA256SUMS.txt (checked by the setup before installing).
#    NVIDIA Streamline DLLs are NEVER staged (NVIDIA RTX SDK license): the setup acquires them at install time.
# 2. dotnet publish (.NET 10 SDK: build\dotnet10\dotnet.exe if present, else dotnet on PATH) -> dist\SotfPerfOverhaul-<Version>\SonsOfTheForestPerformanceOverhaul_Setup.exe (single self-contained file).
# 3. README_RU.md / README_EN.md, screenshots\ (setup --screenshot: own window only), SHA256SUMS.txt.
param(
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z.\-]*$')][string]$Version = '0.6.0-beta.3',
    [switch]$Offline,         # restore only from the local NuGet cache (%USERPROFILE%\.nuget\packages)
    [switch]$NoScreenshots
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$out = Join-Path $root "dist\SotfPerfOverhaul-$Version"
$stage = Join-Path $PSScriptRoot 'payload'
$rel = Join-Path $root "build\release\$Version"
$rel051 = Join-Path $root 'build\release\0.5.1-public'
$fsrSdk = Join-Path $root 'third_party\fidelityfx-sdk-2.4.0\FidelityFX-SDK-2.4.0'
function Fail($m) { Write-Host "ERROR: $m" -ForegroundColor Red; exit 1 }
function Sha($p) { (Get-FileHash -Algorithm SHA256 -LiteralPath $p).Hash.ToLower() }
function Utf8($path, $text) { [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding $false)) }
function Put($src, $dst, $sha) {
    if (-not (Test-Path -LiteralPath $src)) { Fail "missing input: $src" }
    if ($sha -and (Sha $src) -ne $sha) { Fail "SHA-256 mismatch (not the verified build): $src" }
    New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null
    Copy-Item -LiteralPath $src -Destination $dst -Force
}
function Sums($dir) {   # "<sha256> *./path" for every file under $dir except SHA256SUMS.txt (LF, no BOM)
    $lines = Get-ChildItem -LiteralPath $dir -Recurse -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object FullName |
        ForEach-Object { "$(Sha $_.FullName) *./$($_.FullName.Substring($dir.Length + 1).Replace('\', '/'))" }
    Utf8 (Join-Path $dir 'SHA256SUMS.txt') (($lines -join "`n") + "`n")
    return $lines
}

# ---------------------------------------------------------------- pinned inputs
$pin = @{
    Preload060 = 'e3c13733296d618d1cd8458059723b3756bfa8739dafac9d6a190c9c14559633'
    FrameGen060 = 'e8842defbee1e8cd7d9deac46a0456de1494513d6bfa1776e254db12c993f0df'
    Manifest060 = 'ac5f95329a3efc76a5761c7b26cee26d75936dad5d51c49ab81d6cc6a8113175'
    Preload051 = '8be94d21d16d7ca439ef2761bc0b90b9550106fa3e62181ecfe17a6578b14e23'
    FrameGen051 = '64290968021c457f994ed8f2717c5a638dbc9216606ecbf648dde0d987f5b1de'
    Manifest051 = '4f237cf6883c65d6cdacaa4a21cfef6840a53be458669adb29f2bc85d2845da5'
}
$amd = @{}
foreach ($line in Get-Content -LiteralPath (Join-Path $PSScriptRoot 'payload_meta\amd_fsr_sdk_2.4.0.sha256')) {
    if ($line -match '^([0-9a-fA-F]{64})\s+\*?(.+)$') { $amd[$Matches[2].Trim()] = $Matches[1].ToLower() }
}
$lic = @(
    @((Join-Path $PSScriptRoot 'docs\licenses\THIRD_PARTY.txt'), 'THIRD_PARTY.txt'),
    @((Join-Path $PSScriptRoot 'docs\licenses\RedLoader_LGPL-2.1_NOTICE.txt'), 'RedLoader_LGPL-2.1_NOTICE.txt'),
    @((Join-Path $PSScriptRoot 'docs\licenses\SotfPerfOverhaul_LICENSE_MIT.txt'), 'SotfPerfOverhaul_LICENSE_MIT.txt'),
    @((Join-Path $PSScriptRoot 'docs\licenses\NVIDIA_RTX_SDKs_LICENSE.txt'), 'NVIDIA_RTX_SDKs_LICENSE.txt'),
    @((Join-Path $PSScriptRoot 'docs\licenses\NVIDIA_Reflex_SDK_LICENSE.txt'), 'NVIDIA_Reflex_SDK_LICENSE.txt'),
    @((Join-Path $PSScriptRoot 'docs\licenses\Streamline_SDK_license_MIT.txt'), 'Streamline_SDK_license_MIT.txt'),
    @((Join-Path $fsrSdk 'Kits\FidelityFX\docs\license.md'), 'AMD_FSR_SDK_license.md'),
    @((Join-Path $fsrSdk '3rdpartynotice.md'), 'AMD_FSR_SDK_3rdpartynotice.md'))

# ---------------------------------------------------------------- stage installer\payload\
if (Test-Path -LiteralPath $stage) { Remove-Item -Recurse -Force -LiteralPath $stage }
$P = '_Redloader\Patchers'
$cur = Join-Path $stage 'current'; $rb = Join-Path $stage 'rollback051'
Put (Join-Path $rel 'preload\SotfPerfOverhaul.Preload.dll') "$cur\payload\$P\SotfPerfOverhaul.Preload.dll" $pin.Preload060
Put (Join-Path $rel 'framegen\SotfPerfOverhaul.FrameGen.dll') "$cur\payload\Mods\SotfPerfOverhaul.FrameGen.dll" $pin.FrameGen060
Put (Join-Path $rel 'framegen\manifest.json') "$cur\payload\Mods\SotfPerfOverhaul.FrameGen\manifest.json" $pin.Manifest060
foreach ($n in 'amd_fidelityfx_loader_dx12.dll', 'amd_fidelityfx_framegeneration_dx12.dll') {
    Put (Join-Path $fsrSdk "Kits\FidelityFX\signedbin\$n") "$cur\payload\$P\SotfPerfOverhaul.ffx\$n" $amd[$n]
}
Put (Join-Path $rel051 'preload\SotfPerfOverhaul.Preload.dll') "$rb\payload\$P\SotfPerfOverhaul.Preload.dll" $pin.Preload051
Put (Join-Path $rel051 'framegen\SotfPerfOverhaul.FrameGen.dll') "$rb\payload\Mods\SotfPerfOverhaul.FrameGen.dll" $pin.FrameGen051
Put (Join-Path $rel051 'framegen\manifest.json')"$rb\payload\Mods\SotfPerfOverhaul.FrameGen\manifest.json" $pin.Manifest051
foreach ($l in $lic) { foreach ($pkg in $cur, $rb) { Put $l[0] "$pkg\payload\$P\SotfPerfOverhaul.licenses\$($l[1])" $null } }
Utf8 "$cur\VERSION.txt" "$Version`n"
Utf8 "$rb\VERSION.txt" "0.5.1`n"
$nv = Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object { $_.Name -like 'sl.*.dll' -or $_.Name -like 'nvngx*' -or $_.FullName -like '*\SotfPerfOverhaul.sl\*' }
if ($nv) { Fail "NVIDIA binaries must never be bundled: $($nv.FullName -join ', ')" }
foreach ($pkg in $cur, $rb) { Sums $pkg | Out-Null }
Write-Host "Staged: $stage"
Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object { Write-Host "  $($_.FullName.Substring($stage.Length + 1))" }

# ---------------------------------------------------------------- publish the single EXE
if (Test-Path -LiteralPath $out) {
    if (-not $out.StartsWith((Join-Path $root 'dist\SotfPerfOverhaul-'))) { Fail "unexpected output path $out" }
    Remove-Item -Recurse -Force -LiteralPath $out
}
New-Item -ItemType Directory -Force $out | Out-Null
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$proj = Join-Path $PSScriptRoot 'SotfPerfInstaller.csproj'
$dotnet = Join-Path $root 'build\dotnet10\dotnet.exe'; if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
$sdk = (& $dotnet --version); if (-not $sdk.StartsWith('10.')) { Fail ".NET 10 SDK required (found $sdk)" }
$pub = @('publish', $proj, '-c', 'Release', '-o', $out, '-nologo')
if ($Offline) {
    & $dotnet restore $proj --source (Join-Path $env:USERPROFILE '.nuget\packages')
    if ($LASTEXITCODE -ne 0) { Fail 'dotnet restore failed' }
    $pub += '--no-restore'
}
& $dotnet @pub
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed' }
$exe = Join-Path $out 'SonsOfTheForestPerformanceOverhaul_Setup.exe'
if (-not (Test-Path -LiteralPath $exe)) { Fail 'setup EXE not produced' }
$extra = Get-ChildItem -LiteralPath $out -File | Where-Object { $_.Name -ne 'SonsOfTheForestPerformanceOverhaul_Setup.exe' }
if ($extra) { Fail "unexpected files next to the EXE (must be a single file): $($extra.Name -join ', ')" }

Copy-Item (Join-Path $PSScriptRoot 'docs\README_RU.md'), (Join-Path $PSScriptRoot 'docs\README_EN.md') $out
if (-not $NoScreenshots) {
    $p = Start-Process -FilePath $exe -ArgumentList @('--screenshot', "`"$(Join-Path $out 'screenshots')`"", '--no-cover') -Wait -PassThru
    if ($p.ExitCode -ne 0) { Fail "screenshot mode failed ($($p.ExitCode))" }
}
$lines = Sums $out
Write-Host "`nDone: $out"
$lines | ForEach-Object { Write-Host "  $_" }
