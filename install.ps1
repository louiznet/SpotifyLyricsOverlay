<#
  Installs Spotify Lyrics Overlay for the current user (no administrator rights needed):
    - copies the program to %LOCALAPPDATA%\Programs\SpotifyLyricsOverlay
    - adds a Start menu shortcut
    - starts it (it opens the settings window the first time)
  Options:  -NoLaunch   don't start it afterwards      -DesktopShortcut   also add a desktop shortcut
#>
param(
    [switch]$NoLaunch,
    [switch]$DesktopShortcut
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$exeName = "SpotifyLyricsOverlay.exe"
$source = Join-Path $here $exeName
if (-not (Test-Path $source)) { throw "$exeName was not found next to install.ps1." }

$target = Join-Path $env:LOCALAPPDATA "Programs\SpotifyLyricsOverlay"

# a running copy would keep its file locked
Get-Process -Name "SpotifyLyricsOverlay" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

New-Item -ItemType Directory -Force -Path $target | Out-Null
Get-ChildItem $here -File | Where-Object { $_.Extension -ne ".zip" } | Copy-Item -Destination $target -Force
Get-ChildItem $target -Recurse -File | Unblock-File

$exe = Join-Path $target $exeName
$shell = New-Object -ComObject WScript.Shell

function New-Shortcut($path) {
    $link = $shell.CreateShortcut($path)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $target
    $link.Description = "Spotify Lyrics Overlay"
    $link.Save()
}
New-Shortcut (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Spotify Lyrics Overlay.lnk")
if ($DesktopShortcut) { New-Shortcut (Join-Path ([Environment]::GetFolderPath("Desktop")) "Spotify Lyrics Overlay.lnk") }

Write-Host "Installed to $target" -ForegroundColor Green
Write-Host "Open 'Spotify Lyrics Overlay' from the Start menu any time to reach the settings."
Write-Host "Turn on 'Start with Windows' in General settings so it is always running."
if (-not $NoLaunch) { Start-Process $exe }
