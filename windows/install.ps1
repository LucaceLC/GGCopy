# GGCopy installer (per-user, no admin required)
#   powershell -ExecutionPolicy Bypass -File install.ps1
#   powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
#   powershell -ExecutionPolicy Bypass -File install.ps1 -NoAutostart
param(
    [switch]$Uninstall,
    [switch]$NoAutostart,
    [string]$Source = "$PSScriptRoot\..\publish\win-x64\GGCopy.exe"
)

$ErrorActionPreference = "Stop"
$installDir = Join-Path $env:LOCALAPPDATA "Programs\GGCopy"
$exe = Join-Path $installDir "GGCopy.exe"
$desktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
$startMenu = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$uninstKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\GGCopy"

function Remove-GGCopy {
    Get-Process GGCopy -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    Remove-ItemProperty -Path $runKey -Name "GGCopy" -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $desktop "GGCopy.lnk") -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $startMenu "GGCopy.lnk") -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $uninstKey) { Remove-Item -LiteralPath $uninstKey -Recurse -Force }
    if (Test-Path -LiteralPath $installDir) {
        Get-ChildItem -LiteralPath $installDir -File | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
        Remove-Item -LiteralPath $installDir -Force -ErrorAction SilentlyContinue
    }
    Write-Host "GGCopy uninstalled. Settings/history kept in $env:APPDATA\GGCopy" -ForegroundColor Yellow
}

if ($Uninstall) { Remove-GGCopy; return }

if (-not (Test-Path -LiteralPath $Source)) {
    throw "publish output not found: $Source`nRun: powershell -ExecutionPolicy Bypass -File build.ps1 -Publish"
}

Get-Process GGCopy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -LiteralPath $Source -Destination $exe -Force

# Shortcuts
$ws = New-Object -ComObject WScript.Shell
foreach ($dir in @($desktop, $startMenu)) {
    $lnk = $ws.CreateShortcut((Join-Path $dir "GGCopy.lnk"))
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $installDir
    $lnk.IconLocation = "$exe,0"
    $lnk.Description = "GGCopy - 截图与贴图工具 (Ctrl+Shift+A 截图)"
    $lnk.Save()
}

# Launch at login
if (-not $NoAutostart) {
    New-ItemProperty -Path $runKey -Name "GGCopy" -Value "`"$exe`" --autostart" -PropertyType String -Force | Out-Null
}

# Add/Remove Programs entry
New-Item -Path $uninstKey -Force | Out-Null
Set-ItemProperty -Path $uninstKey -Name "DisplayName" -Value "GGCopy"
Set-ItemProperty -Path $uninstKey -Name "DisplayVersion" -Value "0.2.0"
Set-ItemProperty -Path $uninstKey -Name "Publisher" -Value "GGCopy"
Set-ItemProperty -Path $uninstKey -Name "DisplayIcon" -Value "$exe,0"
Set-ItemProperty -Path $uninstKey -Name "UninstallString" -Value "powershell -ExecutionPolicy Bypass -File `"$PSScriptRoot\install.ps1`" -Uninstall"
Set-ItemProperty -Path $uninstKey -Name "InstallLocation" -Value $installDir
Set-ItemProperty -Path $uninstKey -Name "NoModify" -Value 1 -Type DWord
Set-ItemProperty -Path $uninstKey -Name "NoRepair" -Value 1 -Type DWord

Write-Host ""
Write-Host "GGCopy installed:" -ForegroundColor Green
Write-Host "  exe       : $exe"
Write-Host "  desktop   : $(Join-Path $desktop 'GGCopy.lnk')"
Write-Host "  autostart : $(if ($NoAutostart) { 'off' } else { 'on' })"
Write-Host ""
Write-Host "Launching GGCopy..." -ForegroundColor Cyan
Start-Process -FilePath $exe