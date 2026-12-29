<#
.SYNOPSIS
    Installs local Gemma 4 GGUF model files with GGUF header validation, free-space
    verification, SHA-256 verification, and atomic temp-copy replacement.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SourceGguf,
    [Alias('SourceMmproj')]
    [string]$MmprojSource,
    [string]$DestinationDir,
    [string]$ExpectedSha256,
    [string]$ExpectedMmprojSha256,
    [switch]$SkipMagicCheck,
    [switch]$NoOverwrite
)

$ErrorActionPreference = 'Stop'

function Assert-ValidSha256Format {
    param([string]$Hash, [string]$ParamName)
    if ([string]::IsNullOrWhiteSpace($Hash)) {
        return $null
    }
    $normalized = ($Hash -replace '[\s\-]', '').ToLowerInvariant()
    if ($normalized -notmatch '^[0-9a-f]{64}$') {
        throw "Invalid $ParamName format. Expected 64 hexadecimal characters."
    }
    return $normalized
}

function Test-GgufMagicBytes {
    param([string]$Path)
    $expected = [byte[]]@(0x47, 0x47, 0x55, 0x46) # ASCII "GGUF"
    $buffer = New-Object byte[] 4
    $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
        $read = $stream.Read($buffer, 0, 4)
        if ($read -lt 4) {
            return $false
        }
        for ($i = 0; $i -lt 4; $i++) {
            if ($buffer[$i] -ne $expected[$i]) {
                return $false
            }
        }
        return $true
    }
    finally {
        $stream.Dispose()
    }
}

function Assert-FreeDiskSpace {
    param(
        [string]$DirectoryPath,
        [long]$RequiredBytes
    )

    $fullDir = [System.IO.Path]::GetFullPath($DirectoryPath)
    $root = [System.IO.Path]::GetPathRoot($fullDir)
    if ([string]::IsNullOrWhiteSpace($root)) {
        Write-Warning "Could not determine drive root for '$fullDir'; skipping free-space check."
        return
    }

    try {
        $drive = New-Object System.IO.DriveInfo($root)
        if (-not $drive.IsReady) {
            Write-Warning "Drive '$root' is not ready; skipping free-space check."
            return
        }

        $safetyBytes = [long][math]::Max(64MB, [math]::Ceiling($RequiredBytes * 0.05))
        $needed = $RequiredBytes + $safetyBytes
        if ($drive.AvailableFreeSpace -lt $needed) {
            $availGB = [math]::Round($drive.AvailableFreeSpace / 1GB, 2)
            $needGB = [math]::Round($needed / 1GB, 2)
            throw "Insufficient disk space on '$root'. Available: $availGB GB; required (with buffer): $needGB GB."
        }
    }
    catch {
        if ($_.Exception.Message -like 'Insufficient disk space*') {
            throw
        }
        Write-Warning "Skipping free-space check on '$root': $($_.Exception.Message)"
    }
}

function Install-VerifiedGguf {
    param(
        [string]$SourcePath,
        [string]$DestinationPath,
        [string]$ExpectedHash,
        [bool]$CheckMagic,
        [bool]$BlockOverwrite
    )

    if (-not (Test-Path -LiteralPath $SourcePath -PathType Leaf)) {
        throw "Model file not found: $SourcePath"
    }

    if ($BlockOverwrite -and (Test-Path -LiteralPath $DestinationPath)) {
        throw "Destination file already exists and -NoOverwrite was specified: $DestinationPath"
    }

    if ($CheckMagic -and -not (Test-GgufMagicBytes -Path $SourcePath)) {
        throw "File does not begin with valid GGUF magic bytes (47 47 55 46): $SourcePath"
    }

    $sourceItem = Get-Item -LiteralPath $SourcePath
    Write-Host "Computing SHA-256 of source '$($sourceItem.Name)' ($([math]::Round($sourceItem.Length / 1MB, 1)) MB)..."
    $sourceHash = (Get-FileHash -LiteralPath $SourcePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($ExpectedHash -and ($sourceHash -ne $ExpectedHash)) {
        throw "SHA-256 mismatch for '$SourcePath'. Expected $ExpectedHash, got $sourceHash."
    }

    $destParent = Split-Path -Parent $DestinationPath
    $tempName = "$([System.IO.Path]::GetFileName($DestinationPath)).$([Guid]::NewGuid().ToString('N')).tmp"
    $tempPath = Join-Path $destParent $tempName

    try {
        Write-Host "Copying to temporary file '$tempName'..."
        Copy-Item -LiteralPath $SourcePath -Destination $tempPath -Force

        $tempHash = (Get-FileHash -LiteralPath $tempPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($tempHash -ne $sourceHash) {
            throw "Copy integrity check failed for '$DestinationPath'. Source hash $sourceHash, copied hash $tempHash."
        }

        if ((Test-Path -LiteralPath $DestinationPath) -and (-not $BlockOverwrite)) {
            $backupPath = "$DestinationPath.$([Guid]::NewGuid().ToString('N')).bak"
            [System.IO.File]::Replace($tempPath, $DestinationPath, $backupPath, $true)
            if (Test-Path -LiteralPath $backupPath) {
                Remove-Item -LiteralPath $backupPath -Force -ErrorAction SilentlyContinue
            }
        }
        else {
            [System.IO.File]::Move($tempPath, $DestinationPath)
        }

        Write-Host "Installed: $DestinationPath"
        Write-Host "  Size:   $($sourceItem.Length) bytes ($([math]::Round($sourceItem.Length / 1MB, 1)) MB)"
        Write-Host "  SHA256: $tempHash"
    }
    finally {
        if (Test-Path -LiteralPath $tempPath) {
            Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
        }
    }
}

$normModelHash = Assert-ValidSha256Format -Hash $ExpectedSha256 -ParamName 'ExpectedSha256'
$normMmprojHash = Assert-ValidSha256Format -Hash $ExpectedMmprojSha256 -ParamName 'ExpectedMmprojSha256'

if ([string]::IsNullOrWhiteSpace($DestinationDir)) {
    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $DestinationDir = Join-Path $env:LOCALAPPDATA 'OfflineDesktopAgent/models'
    }
    else {
        $DestinationDir = Join-Path $HOME '.local/share/OfflineDesktopAgent/models'
    }
}
$DestinationDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DestinationDir)

if (-not (Test-Path -LiteralPath $SourceGguf -PathType Leaf)) {
    throw "Model file not found: $SourceGguf"
}
$SourceGguf = (Resolve-Path -LiteralPath $SourceGguf).ProviderPath
$requiredBytes = (Get-Item -LiteralPath $SourceGguf).Length

if (-not [string]::IsNullOrWhiteSpace($MmprojSource)) {
    if (-not (Test-Path -LiteralPath $MmprojSource -PathType Leaf)) {
        throw "Projector file not found: $MmprojSource"
    }
    $MmprojSource = (Resolve-Path -LiteralPath $MmprojSource).ProviderPath
    $requiredBytes += (Get-Item -LiteralPath $MmprojSource).Length
}

New-Item -ItemType Directory -Force -Path $DestinationDir | Out-Null
Assert-FreeDiskSpace -DirectoryPath $DestinationDir -RequiredBytes $requiredBytes

$checkMagic = -not $SkipMagicCheck.IsPresent
Install-VerifiedGguf `
    -SourcePath $SourceGguf `
    -DestinationPath (Join-Path $DestinationDir 'gemma-4-E2B_q4_0-it.gguf') `
    -ExpectedHash $normModelHash `
    -CheckMagic $checkMagic `
    -BlockOverwrite $NoOverwrite.IsPresent

if (-not [string]::IsNullOrWhiteSpace($MmprojSource)) {
    Install-VerifiedGguf `
        -SourcePath $MmprojSource `
        -DestinationPath (Join-Path $DestinationDir 'gemma-4-E2B-it-mmproj.gguf') `
        -ExpectedHash $normMmprojHash `
        -CheckMagic $checkMagic `
        -BlockOverwrite $NoOverwrite.IsPresent
}

Write-Host "The application never downloads weights during normal execution."
