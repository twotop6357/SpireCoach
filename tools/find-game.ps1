# Dot-source this file, then call Find-Sts2 to get the Slay the Spire 2 folder from the Steam libraries.
function Find-Sts2 {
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
    $game
}
