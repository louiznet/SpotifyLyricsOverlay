<#
  Builds the release: SpotifyLyricsOverlay.exe plus install/uninstall scripts, zipped into release\.

    .\build-release.ps1                 small exe; uses the .NET Desktop Runtime (already installed with your SDK)
    .\build-release.ps1 -SelfContained  larger exe that needs nothing installed

  Needs the .NET SDK. Runs the core self-test first and stops if it fails.
#>
param(
    [switch]$SelfContained,
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "src\App\LyricsOverlay.App.csproj"
$stage = Join-Path $root "release\SpotifyLyricsOverlay"
$zip = Join-Path $root "release\SpotifyLyricsOverlay-$Runtime.zip"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "The .NET SDK was not found on PATH." }

Write-Host "1/3  Running the core self-test..." -ForegroundColor Cyan
dotnet run --project (Join-Path $root "tests\CoreSelfTest") -c Release
if ($LASTEXITCODE -ne 0) { throw "The self-test failed, so nothing was built." }

Write-Host "2/3  Building the Windows program..." -ForegroundColor Cyan
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$sc = if ($SelfContained) { "true" } else { "false" }
$publishArgs = @(
    "publish", $project, "-c", "Release", "-r", $Runtime, "--self-contained", $sc,
    "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:DebugType=none", "-p:DebugSymbols=false", "-o", $stage
)
if ($SelfContained) { $publishArgs += "-p:EnableCompressionInSingleFile=true" }
dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$exe = Join-Path $stage "SpotifyLyricsOverlay.exe"
if (-not (Test-Path $exe)) { throw "The build finished but SpotifyLyricsOverlay.exe was not produced." }

Write-Host "3/3  Packaging..." -ForegroundColor Cyan
Copy-Item (Join-Path $root "install.ps1"), (Join-Path $root "uninstall.ps1"), (Join-Path $root "README.md") $stage -Force
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip -Force

$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host ""
Write-Host "Done." -ForegroundColor Green
Write-Host "  Program : $exe  ($size MB)"
Write-Host "  Release : $zip"
Write-Host "To install: run install.ps1 from the release folder (or unzip the release anywhere and run it)."
