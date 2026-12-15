param([Parameter(Mandatory)][string]$RimWorldPath)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $RimWorldPath).Path
$root = Split-Path -Parent $PSScriptRoot
dotnet build "$root/Source/Collections.csproj" -c Release -warnaserror
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

dotnet run --project "$PSScriptRoot/Compatibility/Compatibility.csproj" -c Release "-p:RimWorldPath=$game" -- "$game" "$root/Assemblies/Collections.dll"
if ($LASTEXITCODE -ne 0) { throw 'Installed game compatibility check failed.' }
