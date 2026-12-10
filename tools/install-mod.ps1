# Builds the SpireCoach mod and copies it into the game's mods folder, and installs the overlay the mod starts.
# Run with the game and the overlay closed:  powershell -ExecutionPolicy Bypass -File tools\install-mod.ps1
# Uninstall: delete the "mods\SpireCoach" folder inside the game folder and "%LOCALAPPDATA%\SpireCoach\app".
$ErrorActionPreference = 'Stop'

$steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam').SteamPath
$libraries = @($steam)
$vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
if (Test-Path $vdf) {
    $libraries += Select-String -Path $vdf -Pattern '"path"\s+"([^"]+)"' |
        ForEach-Object { $_.Matches[0].Groups[1].Value -replace '\\\\', '\' }
}
$game = $libraries |
    ForEach-Object { Join-Path $_ 'steamapps\common\Slay the Spire 2' } |
    Where-Object { Test-Path (Join-Path $_ 'SlayTheSpire2.pck') } |
    Select-Object -First 1
if (-not $game) { throw 'Slay the Spire 2 was not found in any Steam library.' }
if (Get-Process SlayTheSpire2 -ErrorAction SilentlyContinue) { throw 'Close Slay the Spire 2 first, then run this script again.' }
if (Get-Process SpireCoach.Overlay -ErrorAction SilentlyContinue) { throw 'Close the SpireCoach overlay first, then run this script again.' }

$project = Join-Path $PSScriptRoot '..\src\SpireCoach.Mod'
dotnet build $project -c Release "-p:Sts2Dir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Mod build failed.' }

$target = Join-Path $game 'mods\SpireCoach'
New-Item -ItemType Directory -Force $target | Out-Null
$output = Join-Path $project 'bin\Release\net9.0'
Copy-Item (Join-Path $output 'SpireCoach.dll'), (Join-Path $output 'SpireCoach.json') $target -Force
Write-Host "Installed the mod to $target"

# The mod starts the overlay from this folder when the game starts (see OverlayLauncher.cs).
$app = Join-Path $env:LOCALAPPDATA 'SpireCoach\app'
dotnet publish (Join-Path $PSScriptRoot '..\src\SpireCoach.Overlay') -c Release -o $app
if ($LASTEXITCODE -ne 0) { throw 'Overlay build failed.' }
Write-Host "Installed the overlay to $app"
