#Requires -Version 7.0
[CmdletBinding()]
param([switch]$IfMissing)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
$deps = Join-Path $root 'artefacts/deps'

function Install-ArchiveFiles {
    param([string]$Uri, [string]$Sha256, [hashtable]$Entries)

    if ($IfMissing) {
        $missing = $Entries.Values | Where-Object { -not (Test-Path -LiteralPath (Join-Path $deps $_) -PathType Leaf) }
        if (-not $missing) { return }
    }

    $file = [IO.Path]::GetFileName($Uri)
    Write-Host "Restoring $file"
    $timeouts = @{ TimeoutSec = 120 }
    # Recent PowerShell versions time connection setup and stalled reads separately.
    if ((Get-Command Invoke-WebRequest).Parameters.ContainsKey('OperationTimeoutSeconds')) {
        $timeouts.OperationTimeoutSeconds = 45
    }
    $download = [IO.Path]::GetTempFileName()
    try {
        for ($attempt = 1; $attempt -le 3; $attempt++) {
            try {
                Invoke-WebRequest -Uri $Uri -OutFile $download @timeouts
                break
            } catch {
                if ($attempt -eq 3) { throw }
                Write-Warning "Retrying $file after a download error: $($_.Exception.Message)"
            }
        }
        if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $Sha256) {
            throw "SHA-256 mismatch for $Uri"
        }

        $archive = [IO.Compression.ZipFile]::OpenRead($download)
        try {
            foreach ($source in $Entries.Keys) {
                $entry = $archive.GetEntry($source)
                if ($null -eq $entry) { throw "Missing $source in $Uri" }

                $target = Join-Path $deps $Entries[$source]
                New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
            }
        } finally {
            $archive.Dispose()
        }
    } finally {
        Remove-Item -LiteralPath $download
    }
}

$nuget = 'https://api.nuget.org/v3-flatcontainer'
Install-ArchiveFiles -Uri "$nuget/assimpnet/5.0.0-beta1/assimpnet.5.0.0-beta1.nupkg" `
    -Sha256 '39152894FAECC95912F692DAADE7C75FB780C4A87694267D5B1CD1388EF2DA7E' -Entries @{
        'lib/net40/AssimpNet.dll' = 'AssimpNet.dll'
        'runtimes/win-x64/native/assimp.dll' = 'x64/assimp.dll'
        'runtimes/win-x86/native/assimp.dll' = 'x86/assimp.dll'
    }
Install-ArchiveFiles -Uri "$nuget/helixtoolkit.wpf/2.24.0/helixtoolkit.wpf.2.24.0.nupkg" `
    -Sha256 'E22632DEC9A97BC77B29CC1A3F2077FA1DEDF65B771F6BFD9A77522F93730606' -Entries @{
        'lib/net462/HelixToolkit.Wpf.dll' = 'HelixToolkit.Wpf.dll'
    }
Install-ArchiveFiles -Uri 'https://github.com/QL-Win/QuickLook/releases/download/4.2.2/QuickLook-4.2.2.zip' `
    -Sha256 '4730D085E81A7C3F7D09E528958FC9298A0F5B23DF4DE219441F5376F3386796' -Entries @{
        'QuickLook.Common.dll' = 'QuickLook.Common.dll'
    }
