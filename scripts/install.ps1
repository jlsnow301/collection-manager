param([string]$RimWorldPath)

$ErrorActionPreference = 'Stop'

# Use the running game's folder unless an install path was supplied.
$games = Get-Process -Name RimWorld,RimWorldWin64 -ErrorAction SilentlyContinue
if (!$RimWorldPath -and $games) {
    $RimWorldPath = ($games | Select-Object -First 1).Path | Split-Path
}

# Ask RimWorld to close normally and wait for it to release the mod DLL.
foreach ($game in $games) {
    [void]$game.CloseMainWindow()
    if (!$game.WaitForExit(30000)) {
        throw 'RimWorld did not exit normally.'
    }
}

# Resolve the repository root so the script works from any directory.
$repoRoot = Split-Path -Parent $PSScriptRoot
dotnet build "$repoRoot/Source/Collections.csproj" -c Release
if ($LASTEXITCODE -ne 0) {
    throw 'Release build failed.'
}

# With no known game folder, leave the Release DLL in the repository.
if (!$RimWorldPath) {
    Write-Host 'Build only: pass -RimWorldPath to install when the game is closed.'
    return
}

# Replace the installed DLL and verify it matches the build.
$dll = "$repoRoot/Assemblies/Collections.dll"
$target = Join-Path $RimWorldPath 'Mods/Collections/Assemblies/Collections.dll'
Copy-Item -LiteralPath $dll -Destination $target -Force
if ((Get-FileHash $dll).Hash -ne (Get-FileHash $target).Hash) {
    throw 'Installed DLL hash mismatch.'
}
Write-Host "Installed $target"
