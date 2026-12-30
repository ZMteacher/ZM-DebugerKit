<#
.SYNOPSIS
    Package ZMDebugKit (com.zm.debugkit) as a standard Unity Package Manager (.tgz) tarball.
.DESCRIPTION
    Validates package.json, .meta integrity, zero third-party DLLs, and produces a standard
    npm/UPM tarball with root directory `package/` installable via Unity Package Manager
    ("Add package from tarball...").
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\ZMDebugKit\Builds')
)

$ErrorActionPreference = 'Stop'

$pkgRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\ZMDebugKit\Packages\com.zm.debugkit'))
if (-not (Test-Path (Join-Path $pkgRoot 'package.json'))) {
    $pkgRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\ZMDebugKit\Assets\ZMPackages\ZMDebuger'))
}
$manifestPath = Join-Path $pkgRoot 'package.json'
if (-not (Test-Path $manifestPath)) {
    throw "package.json not found at $manifestPath"
}

$manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$pkgName = $manifest.name
$pkgVer = $manifest.version
Write-Host "=== Packaging UPM: $pkgName@$pkgVer ==="

# Keep AI~/AI_USAGE_GUIDE.md synced with docs/AI_USAGE_GUIDE.md
$docAiGuide = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\docs\AI_USAGE_GUIDE.md'))
$pkgAiGuide = Join-Path $pkgRoot 'AI~\AI_USAGE_GUIDE.md'
if ((Test-Path $docAiGuide) -and (Test-Path (Split-Path $pkgAiGuide -Parent))) {
    Copy-Item -Path $docAiGuide -Destination $pkgAiGuide -Force
}

# 1. Integrity check (zero DLLs, zero missing .meta outside ~ folders, zero duplicate GUIDs)
$dlls = @(Get-ChildItem -Path $pkgRoot -Recurse -File -Filter '*.dll')
if ($dlls.Count -gt 0) {
    throw "Found forbidden managed DLLs: $($dlls.FullName -join ', ')"
}

$missingMeta = @()
$guidMap = @{}
$dupGuids = @()

Get-ChildItem -Path $pkgRoot -Recurse | ForEach-Object {
    $rel = $_.FullName.Substring($pkgRoot.Length + 1)
    $segments = $rel -split '[\\/]'
    $inTilde = $false
    foreach ($seg in $segments) {
        if ($seg.EndsWith('~') -or $seg.StartsWith('.')) { $inTilde = $true; break }
    }
    if ($inTilde) { return }

    if ($_.Extension -eq '.meta') {
        $m = Select-String -Path $_.FullName -Pattern '^guid:\s*([0-9a-fA-F]+)' | Select-Object -First 1
        if ($m) {
            $g = $m.Matches[0].Groups[1].Value.ToLowerInvariant()
            if ($guidMap.ContainsKey($g)) {
                $dupGuids += "$g -> $($guidMap[$g]) AND $rel"
            } else {
                $guidMap[$g] = $rel
            }
        }
    } else {
        if (-not (Test-Path ($_.FullName + '.meta'))) {
            $missingMeta += $rel
        }
    }
}

if ($missingMeta.Count -gt 0) {
    throw "Missing .meta files:`n  $($missingMeta -join "`n  ")"
}
if ($dupGuids.Count -gt 0) {
    throw "Duplicate GUIDs:`n  $($dupGuids -join "`n  ")"
}
Write-Host "Integrity OK: DLLs=0, MissingMeta=0, DuplicateGuids=0, TrackedGuids=$($guidMap.Count)"

# 2. Stage under package/ and create POSIX gzip tarball
$outDirFull = [System.IO.Path]::GetFullPath($OutputDir)
New-Item -ItemType Directory -Force -Path $outDirFull | Out-Null
$tgzPath = Join-Path $outDirFull "$pkgName-$pkgVer.tgz"
if (Test-Path $tgzPath) { Remove-Item $tgzPath -Force }

$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("zmdebugkit_upm_" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$stagePkg = Join-Path $staging 'package'
New-Item -ItemType Directory -Force -Path $stagePkg | Out-Null

try {
    Copy-Item -Path "$pkgRoot\*" -Destination $stagePkg -Recurse -Force
    # Clean OS junk if any
    Get-ChildItem -Path $stagePkg -Recurse -Force -Include '.DS_Store','Thumbs.db','desktop.ini' | Remove-Item -Force -ErrorAction SilentlyContinue

    & tar -czf $tgzPath -C $staging package
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $tgzPath)) {
        throw "tar failed with exit code $LASTEXITCODE"
    }

    $sizeKiB = [Math]::Round((Get-Item $tgzPath).Length / 1024.0, 1)
    Write-Host "SUCCESS: $tgzPath ($sizeKiB KiB)"
} finally {
    if (Test-Path $staging) {
        Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
}
