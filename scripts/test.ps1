#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('x64', 'x86')]
    [string[]]$Architecture = @('x64', 'x86')
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'The WPF regression tests require Windows.' }

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'test/Regression/Regression.csproj'
$samples = Join-Path $root 'test/models'
& "$PSScriptRoot/restore-build-deps.ps1" -IfMissing

# Keep the installed development link and any previous release package untouched.
$temp = [IO.Path]::GetTempPath()
$name = 'ThreeDViewer-tests-' + [guid]::NewGuid().ToString('N')
$work = (New-Item -ItemType Directory -Path (Join-Path $temp $name)).FullName
try {
    & "$PSScriptRoot/build.ps1" -OutputDirectory $work
    $archive = Join-Path $work 'QuickLook.Plugin.ThreeDViewer.qlplugin'
    $unpacked = Join-Path $work 'unpacked'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $unpacked)

    foreach ($target in $Architecture) {
        $platform = $target.ToLowerInvariant()
        $runner = Join-Path $work $platform
        Write-Host "Building $platform regression host"
        # Platform also separates the intermediate assemblies used by incremental builds.
        & dotnet build $project -c Release "-p:Platform=$platform" "-p:PlatformTarget=$platform" -o $runner
        if ($LASTEXITCODE -ne 0) { throw "$platform regression host build failed ($LASTEXITCODE)." }
        & "$runner/Regression.exe" --package $unpacked $samples $platform
        if ($LASTEXITCODE -ne 0) { throw "$platform regression failed ($LASTEXITCODE)." }
    }
} finally {
    if ((Resolve-Path -LiteralPath $work).Path -eq (Join-Path $temp $name)) {
        Remove-Item -LiteralPath $work -Recurse
    }
}
