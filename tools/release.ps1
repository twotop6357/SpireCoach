# Builds the files of a release into dist\:
#   SpireCoach.zip       mod + overlay + deck data (data\meta.json); the setup wizard downloads this
#   SpireCoachSetup.exe  the setup wizard people run
# Needs the game installed (the mod compiles against it) and data\meta.json.
# Run from a short path such as C:\Projects\SpireCoach; deep folders hit the 260-character path limit.
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1
# It uploads nothing. The command that publishes the release is printed at the end.
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'find-game.ps1')
$game = Find-Sts2

$meta = Join-Path $root 'data\meta.json'
if (-not (Test-Path $meta)) {
    throw 'data\meta.json is missing. Generate it with: dotnet run --project tools/SpireCoach.Generate -- --run (calls the Claude API, billed), then commit it.'
}
$data = Get-Content $meta -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Host "Deck data: game $($data.GameVersion), pools: $(($data.Pools | ForEach-Object { $_.Pool }) -join ', ')"

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = "$($props.Project.PropertyGroup.Version)".Trim()

$dist = Join-Path $root 'dist'
$package = Join-Path $dist 'package'
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $package 'mod') | Out-Null

# Self-contained single files, so people need no .NET runtime installed.
$publish = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none')

$mod = Join-Path $root 'src\SpireCoach.Mod'
dotnet build $mod -c Release "-p:Sts2Dir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Mod build failed.' }
Copy-Item (Join-Path $mod 'bin\Release\net9.0\SpireCoach.dll'), (Join-Path $mod 'bin\Release\net9.0\SpireCoach.json') (Join-Path $package 'mod')

dotnet publish (Join-Path $root 'src\SpireCoach.Overlay') @publish -o (Join-Path $package 'app')
if ($LASTEXITCODE -ne 0) { throw 'Overlay build failed.' }
Set-Content (Join-Path $package 'app\version.txt') $version -Encoding ascii
Copy-Item $meta $package

# tar (bundled with Windows) writes entry names with forward slashes; Windows PowerShell's zip APIs write backslashes.
tar -a -c -f (Join-Path $dist 'SpireCoach.zip') -C $package mod app meta.json
if ($LASTEXITCODE -ne 0) { throw 'Packaging failed.' }

dotnet publish (Join-Path $root 'src\SpireCoach.Setup') @publish -o (Join-Path $dist 'setup')
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed.' }
Move-Item (Join-Path $dist 'setup\SpireCoachSetup.exe') $dist

Write-Host ''
Write-Host "Built v$version in $dist"
Write-Host 'Try it before publishing:  dist\SpireCoachSetup.exe --package dist\SpireCoach.zip'
Write-Host "Publish:  gh release create v$version dist\SpireCoach.zip dist\SpireCoachSetup.exe --title v$version --generate-notes"
