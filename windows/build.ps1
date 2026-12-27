# GGCopy Windows build script (PowerShell)
# Usage:
#   pwsh build.ps1                # build + test (Debug)
#   pwsh build.ps1 -Publish       # publish self-contained single-file exe to publish\win-x64
#   pwsh build.ps1 -Publish -FDD  # publish framework-dependent single-file exe to publish\win-x64-fd
param(
    [switch]$Publish,
    [switch]$FDD,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    Write-Host "==> dotnet test" -ForegroundColor Cyan
    if (-not $SkipTests) {
        dotnet test "$root\GGCopy.Tests\GGCopy.Tests.csproj" -nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "tests failed" }
    }

    if ($Publish) {
        if ($FDD) {
            Write-Host "==> publish (framework-dependent single file)" -ForegroundColor Cyan
            dotnet publish "$root\GGCopy.WinForms\GGCopy.csproj" -c Release -r win-x64 --self-contained false `
                -p:PublishSingleFile=true -p:DebugType=none -o "$root\..\publish\win-x64-fd" -nologo -v q
        } else {
            Write-Host "==> publish (self-contained single file)" -ForegroundColor Cyan
            dotnet publish "$root\GGCopy.WinForms\GGCopy.csproj" -c Release -r win-x64 --self-contained true `
                -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
                -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$root\..\publish\win-x64" -nologo -v q
        }
        if ($LASTEXITCODE -ne 0) { throw "publish failed" }
        Write-Host "publish OK" -ForegroundColor Green
    } else {
        Write-Host "==> dotnet build (Release)" -ForegroundColor Cyan
        dotnet build "$root\GGCopy.WinForms\GGCopy.csproj" -c Release -nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "build failed" }
    }
    Write-Host "DONE" -ForegroundColor Green
} finally {
    Pop-Location
}