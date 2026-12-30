<#
.SYNOPSIS
    Sync the embedded UPM package (ZMDebugKit/Packages/com.zm.debugkit) to the pure `upm` branch
    and optionally push `upm` (and version tag) to origin.
.DESCRIPTION
    Uses `git subtree split` directly in the Git object database so it never switches branches in
    the working tree and is 100% safe to run even while Unity Editor has ZMDebugKit open.
    External Unity projects can then install cleanly via:
        https://github.com/ZMteacher/ZMDebugKit-Unity.git#upm
#>
param(
    [switch]$Push,
    [string]$Remote = 'origin',
    [string]$Branch = 'upm',
    [switch]$CreateVersionTag
)

$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Push-Location $repoRoot
try {
    $pkgRel = 'ZMDebugKit/Packages/com.zm.debugkit'
    $manifestPath = Join-Path $repoRoot ($pkgRel -replace '/', '\') | Join-Path -ChildPath 'package.json'
    if (-not (Test-Path $manifestPath)) {
        throw "package.json not found at $manifestPath"
    }

    $manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $pkgName = $manifest.name
    $pkgVer = $manifest.version

    Write-Host "=== Splitting UPM subtree ($pkgName@$pkgVer) from $pkgRel ==="
    $splitSha = (& git subtree split --prefix=$pkgRel HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($splitSha)) {
        throw "git subtree split failed with exit code $LASTEXITCODE"
    }

    & git branch -f $Branch $splitSha
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to update local branch '$Branch' to $splitSha"
    }
    Write-Host "Updated local branch '$Branch' -> $splitSha"

    if ($CreateVersionTag) {
        $tagName = "v$pkgVer"
        & git tag -f $tagName $splitSha
        Write-Host "Updated UPM tag '$tagName' -> $splitSha"
    }

    if ($Push) {
        Write-Host "=== Pushing '$Branch' to '$Remote' ==="
        & git push $Remote "${splitSha}:refs/heads/${Branch}" --force
        if ($LASTEXITCODE -ne 0) {
            throw "git push $Remote $Branch failed with exit code $LASTEXITCODE"
        }
        if ($CreateVersionTag) {
            $tagName = "v$pkgVer"
            & git push $Remote "refs/tags/${tagName}" --force
        }
        Write-Host "SUCCESS: Remote '$Remote/$Branch' is now at $splitSha ($pkgName@$pkgVer)"
    }
} finally {
    Pop-Location
}
