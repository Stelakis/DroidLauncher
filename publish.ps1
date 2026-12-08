# Builds the release files in dist\:
#   DroidLauncher.exe                    one self-contained file (runs without installing .NET)
#   DroidLauncher-Setup-<version>.exe    the installer (needs Inno Setup 6: winget install JRSoftware.InnoSetup)
#
# dotnet publish options:
#   -c Release -r win-x64 --self-contained   optimized, 64-bit Windows, .NET runtime packed inside
#   PublishSingleFile                        everything in one .exe
#   IncludeNativeLibrariesForSelfExtract     WPF's native DLLs go inside too (unpacked to a cache at first start)
#   EnableCompressionInSingleFile            smaller file (starts a little slower)
param([switch]$NoInstaller)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = "$root\src\DroidLauncher.App\DroidLauncher.App.csproj"
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

dotnet publish $project -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o "$root\dist"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$iss = "$root\installer\DroidLauncher.iss"
if (-not $NoInstaller -and -not (Test-Path $iss)) {
    Write-Warning "No installer script ($iss); building only the portable exe."
    $NoInstaller = $true
}
if (-not $NoInstaller) {
    $iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw "Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup (or run with -NoInstaller)" }
    & $iscc /Q "/DAppVersion=$version" $iss
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }
}

Get-ChildItem "$root\dist\*.exe" | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
