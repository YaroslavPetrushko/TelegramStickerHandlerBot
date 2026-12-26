param(
    [switch]$Force,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'

$ReleaseTag = 'v0.2.5.0'
$DownloadUrl = 'https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$TargetDir = Join-Path $RepoRoot 'tools\realesrgan\win-x64'
$ExePath = Join-Path $TargetDir 'realesrgan-ncnn-vulkan.exe'
$ModelsDir = Join-Path $TargetDir 'models'
$ManifestPath = Join-Path $TargetDir 'upscaler-manifest.json'

$RequiredModels = @(
    'realesrgan-x4plus.bin',
    'realesrgan-x4plus.param',
    'realesrgan-x4plus-anime.bin',
    'realesrgan-x4plus-anime.param'
)

function Test-UpscalerInstalled {
    if (-not (Test-Path $ExePath) -or -not (Test-Path $ModelsDir)) {
        return $false
    }
    foreach ($m in $RequiredModels) {
        if (-not (Test-Path (Join-Path $ModelsDir $m))) {
            return $false
        }
    }
    return $true
}

if ((Test-UpscalerInstalled) -and -not $Force) {
    Write-Output "Real-ESRGAN ($ReleaseTag) is already installed at: $TargetDir"
    exit 0
}

if ($CheckOnly) {
    Write-Output "Real-ESRGAN is missing or incomplete at: $TargetDir"
    exit 1
}

$StagingRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tgbot-realesrgan-" + [guid]::NewGuid().ToString('N'))
$ZipPath = Join-Path $StagingRoot 'realesrgan.zip'
$ExtractDir = Join-Path $StagingRoot 'extracted'

try {
    New-Item -ItemType Directory -Force -Path $StagingRoot, $ExtractDir, $TargetDir, $ModelsDir | Out-Null
    Write-Output "Downloading Real-ESRGAN $ReleaseTag from GitHub..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $DownloadUrl -OutFile $ZipPath -Headers @{ 'User-Agent' = 'TelegramHandlerBot/1.0' }

    Write-Output "Extracting Real-ESRGAN portable archive..."
    Expand-Archive -Path $ZipPath -DestinationPath $ExtractDir -Force

    $FoundExe = Get-ChildItem -Path $ExtractDir -Recurse -Filter 'realesrgan-ncnn-vulkan.exe' | Select-Object -First 1
    if (-not $FoundExe) {
        throw 'realesrgan-ncnn-vulkan.exe was not found in the downloaded archive.'
    }

    $SourceDir = $FoundExe.DirectoryName
    Copy-Item -Path $FoundExe.FullName -Destination $ExePath -Force
    Get-ChildItem -Path $SourceDir -Filter '*.dll' -ErrorAction SilentlyContinue | ForEach-Object {
        Copy-Item -Path $_.FullName -Destination (Join-Path $TargetDir $_.Name) -Force
    }

    $SrcModelsDir = Join-Path $SourceDir 'models'
    if (-not (Test-Path $SrcModelsDir)) {
        throw 'models directory was not found in the downloaded archive.'
    }
    Get-ChildItem -Path $SrcModelsDir -File | ForEach-Object {
        Copy-Item -Path $_.FullName -Destination (Join-Path $ModelsDir $_.Name) -Force
    }

    if (-not (Test-UpscalerInstalled)) {
        throw 'Installation verification failed: required executable or model files are missing.'
    }

    $Manifest = @{
        tag = $ReleaseTag
        installedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    } | ConvertTo-Json
    Set-Content -Path $ManifestPath -Value $Manifest -Encoding UTF8

    $TotalMb = [math]::Round(((Get-ChildItem -Path $TargetDir -Recurse -File | Measure-Object -Property Length -Sum).Sum) / 1MB, 2)
    Write-Output "Real-ESRGAN $ReleaseTag installed successfully at $TargetDir ($TotalMb MB)."
}
finally {
    if (Test-Path $StagingRoot) {
        Remove-Item -Path $StagingRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
