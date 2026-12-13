<#
  Removes Spotify Lyrics Overlay: stops it, removes the Windows startup entry, the Spotify launcher task,
  the shortcuts and the program files. Your settings are kept unless you add -RemoveSettings.
#>
param([switch]$RemoveSettings)

$ErrorActionPreference = "SilentlyContinue"
Get-Process -Name "SpotifyLyricsOverlay" | Stop-Process -Force
Start-Sleep -Milliseconds 500

Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "SpotifyLyricsOverlay"
schtasks.exe /Delete /TN "SpotifyLyricsOverlay Launcher" /F 2>$null | Out-Null

Remove-Item (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Spotify Lyrics Overlay.lnk") -Force
Remove-Item (Join-Path ([Environment]::GetFolderPath("Desktop")) "Spotify Lyrics Overlay.lnk") -Force
Remove-Item (Join-Path $env:LOCALAPPDATA "Programs\SpotifyLyricsOverlay") -Recurse -Force

if ($RemoveSettings) { Remove-Item (Join-Path $env:LOCALAPPDATA "SpotifyLyricsOverlay") -Recurse -Force }

Write-Host "Uninstalled." -ForegroundColor Green
if (-not $RemoveSettings) { Write-Host "Your settings were kept in %LOCALAPPDATA%\SpotifyLyricsOverlay (add -RemoveSettings to delete them)." }
