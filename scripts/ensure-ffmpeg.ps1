param(
    [switch]$Force,
    [switch]$CheckOnly
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$targetDir = Join-Path $repoRoot "tools\ffmpeg\win-x64"
$manifestPath = Join-Path $targetDir "ffmpeg-manifest.json"
$apiUrl = "https://api.github.com/repos/GyanD/codexffmpeg/releases/latest"
$variantName = "full_build-shared"
$variantSuffix = "full_build-shared.zip"

# Remove legacy duplicated ffmpeg folders in bin/
foreach ($legacyDir in @(
    (Join-Path $repoRoot "bin\Debug\net10.0\ffmpeg"),
    (Join-Path $repoRoot "bin\Release\net10.0\ffmpeg")
)) {
    if (Test-Path $legacyDir) {
        if ($CheckOnly) {
            Write-Host "[CheckOnly] Would remove legacy duplicate folder: $legacyDir"
        } else {
            Write-Host "Removing legacy duplicate folder: $legacyDir"
            Remove-Item -Path $legacyDir -Recurse -Force
        }
    }
}

New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

$ffmpegExe = Join-Path $targetDir "ffmpeg.exe"
$ffprobeExe = Join-Path $targetDir "ffprobe.exe"
$ffplayExe = Join-Path $targetDir "ffplay.exe"
$binariesExist = (Test-Path $ffmpegExe) -and (Test-Path $ffprobeExe)

$manifest = $null
if (Test-Path $manifestPath) {
    try {
        $manifest = Get-Content -Path $manifestPath -Raw | ConvertFrom-Json
    } catch {
        $manifest = $null
    }
}

$headers = @{ "User-Agent" = "TelegramHandlerBot-Bootstrapper/1.0" }
Write-Host "Checking latest FFmpeg release at $apiUrl ..."
$release = Invoke-RestMethod -Uri $apiUrl -Headers $headers -TimeoutSec 20
$tagName = [string]$release.tag_name
$asset = $release.assets | Where-Object { $_.name -like "*$variantSuffix" } | Select-Object -First 1

if (-not $asset) {
    throw "Could not find asset ending with '$variantSuffix' in release '$tagName'."
}

$needsUpdate = $Force -or
               (-not $binariesExist) -or
               ($null -eq $manifest) -or
               ($manifest.variant -ne $variantName) -or
               ($manifest.tag -ne $tagName) -or
               (Test-Path $ffplayExe)

$nowUtc = (Get-Date).ToUniversalTime().ToString("o")

if (-not $needsUpdate) {
    Write-Host "FFmpeg $tagName ($variantName) is already installed in $targetDir."
    if (-not $CheckOnly) {
        $manifestObj = [ordered]@{
            tag            = $tagName
            variant        = $variantName
            installedAtUtc = $manifest.installedAtUtc
            lastCheckedUtc = $nowUtc
        }
        $manifestObj | ConvertTo-Json | Set-Content -Path $manifestPath -Encoding UTF8
    }
    exit 0
}

if ($CheckOnly) {
    $currentTag = if ($manifest) { "$($manifest.tag) ($($manifest.variant))" } else { "untracked/static" }
    Write-Host "[CheckOnly] Update available: $currentTag -> $tagName ($variantName, $([math]::Round($asset.size / 1MB, 2)) MB zip)"
    exit 0
}

$stagingRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tgbot-ffmpeg-" + [guid]::NewGuid().ToString("N"))
$stagingBin = Join-Path $stagingRoot "bin"
$zipPath = Join-Path $stagingRoot "ffmpeg.zip"

try {
    New-Item -ItemType Directory -Force -Path $stagingBin | Out-Null

    Write-Host "Downloading $($asset.name) ($([math]::Round($asset.size / 1MB, 2)) MB)..."
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zipPath -Headers $headers -UseBasicParsing -TimeoutSec 300

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        foreach ($entry in $archive.Entries) {
            $normalized = $entry.FullName -replace '\\', '/'
            if ($normalized -notmatch '/bin/[^/]+$') { continue }

            $fileName = [System.IO.Path]::GetFileName($normalized)
            $keep = ($fileName -ieq "ffmpeg.exe") -or
                    ($fileName -ieq "ffprobe.exe") -or
                    ($fileName -ilike "*.dll")
            if (-not $keep) { continue }

            $destPath = Join-Path $stagingBin $fileName
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destPath, $true)
        }
    } finally {
        $archive.Dispose()
    }

    $stagedFfmpeg = Join-Path $stagingBin "ffmpeg.exe"
    $stagedFfprobe = Join-Path $stagingBin "ffprobe.exe"
    if (-not (Test-Path $stagedFfmpeg) -or -not (Test-Path $stagedFfprobe)) {
        throw "Archive did not contain ffmpeg.exe and ffprobe.exe under bin/."
    }

    & $stagedFfmpeg -version | Select-Object -First 1 | ForEach-Object { Write-Host "Verified: $_" }
    if ($LASTEXITCODE -ne 0) {
        throw "Downloaded ffmpeg.exe failed verification with exit code $LASTEXITCODE."
    }

    # Replace existing binaries/DLLs in targetDir (drops ffplay.exe and stale DLLs)
    Get-ChildItem -Path $targetDir -File | Where-Object { $_.Extension -in ".exe", ".dll" } | Remove-Item -Force
    Get-ChildItem -Path $stagingBin -File | Move-Item -Destination $targetDir -Force

    $manifestObj = [ordered]@{
        tag            = $tagName
        variant        = $variantName
        installedAtUtc = $nowUtc
        lastCheckedUtc = $nowUtc
    }
    $manifestObj | ConvertTo-Json | Set-Content -Path $manifestPath -Encoding UTF8

    $totalBytes = (Get-ChildItem -Path $targetDir -File | Measure-Object -Property Length -Sum).Sum
    Write-Host "Installed FFmpeg $tagName ($variantName) into $targetDir ($([math]::Round($totalBytes / 1MB, 2)) MB total)."
} finally {
    if (Test-Path $stagingRoot) {
        Remove-Item -Path $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
