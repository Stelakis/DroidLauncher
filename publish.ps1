# Builds dist\DroidLauncher.exe: one self-contained file that runs on any 64-bit Windows 10/11 PC,
# without installing .NET first.
#   -c Release                          optimized build
#   -r win-x64                          for 64-bit Windows
#   --self-contained                    the .NET runtime is packed inside the exe
#   PublishSingleFile                   everything in one .exe
#   IncludeNativeLibrariesForSelfExtract  WPF's native DLLs go inside too (extracted to a temp cache at first start)
#   EnableCompressionInSingleFile       smaller file (starts a little slower)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
dotnet publish "$root\src\DroidLauncher.App\DroidLauncher.App.csproj" -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o "$root\dist"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Get-Item "$root\dist\DroidLauncher.exe" | Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
