<#
.SYNOPSIS
  Builds the Pacific 2027 add-on and installs it as a local mod folder in Sea Power.
.DESCRIPTION
  Local mods are folders directly under "Sea Power_Data\StreamingAssets"; the in-game Mods menu lists them
  next to Workshop items. Switch the mod on there once (below Dynamic Campaign Mod), then restart the game.
.EXAMPLE
  .\build.ps1             # Release build + install
  .\build.ps1 -NoInstall  # build only
#>
param(
    [string]$SeaPowerDir = "D:\SteamLibrary\steamapps\common\Sea Power",
    [string]$Configuration = "Release",
    [switch]$NoInstall
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$dotnet = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

& $dotnet build "$root\src\Pacific2027.csproj" -c $Configuration -nologo -v q "-p:SeaPowerDir=$SeaPowerDir"
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
$out = "$root\src\bin\$Configuration\netstandard2.1"

if ($NoInstall) { Write-Host "Built: $out\Pacific2027.dll"; return }

$dest = Join-Path $SeaPowerDir "Sea Power_Data\StreamingAssets\Pacific2027Addon"
$installed = Join-Path $dest "Pacific2027.dll"
if (Get-Process -Name "Sea Power" -ErrorAction SilentlyContinue) {
    if (Test-Path $installed) { throw "Sea Power is running and has the add-on loaded: quit the game, then run this again." }
    Write-Warning "Sea Power is running: the new build takes effect after you restart the game."
}

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item "$out\Pacific2027.dll", "$out\Pacific2027.pdb" $dest -Force
# A file at the same path as a base-game one is read INSTEAD of it, so its "#!extend" extends nothing: those go in mod\overrides.
$base = Join-Path (Split-Path $dest) "original"
foreach ($d in "aircraft", "vessels", "ammunition", "land_units") {
    Get-ChildItem "$root\mod\$d" -Filter *.ini -ErrorAction SilentlyContinue | Where-Object { (Test-Path "$base\$d\$($_.Name)") -and (Select-String -Path $_.FullName -Pattern "^#!extend" -Quiet) } |
        ForEach-Object { throw "$d\$($_.Name) hides the base game's file: move it to mod\overrides\$d" }
}
# Mod data (info file now; the campaign folder later) is copied as-is from .\mod
Copy-Item "$root\mod\*" $dest -Recurse -Force
# Files taken out of .\mod since the last install are removed from the game folder too (only our own folder).
$keep = @{}
Get-ChildItem "$root\mod" -Recurse -File | ForEach-Object { $keep[$_.FullName.Substring(("$root\mod").Length + 1).ToLowerInvariant()] = $true }
Get-ChildItem $dest -Recurse -File | Where-Object { $_.Extension -notin '.dll', '.pdb' } | ForEach-Object {
    $rel = $_.FullName.Substring($dest.Length + 1).ToLowerInvariant()
    if (-not $keep.ContainsKey($rel)) { Remove-Item $_.FullName -Force; Write-Host "Removed stale $rel" }
}
Write-Host "Installed to $dest"
Get-ChildItem $dest -Recurse -File | ForEach-Object { "  " + $_.FullName.Substring($dest.Length + 1) }
