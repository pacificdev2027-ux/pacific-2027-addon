<#
.SYNOPSIS
  Converts the Pacific 2027 fork campaign into the add-on's mod folder, bakes its maps and checks it with the core's own loader.
.PARAMETER Bake
  Bake land_cells/land_raster/land_borders and sectors.bin with the core's own bakers (as the Campaign Editor does).
  Needed whenever bases, key cities, straits, land nations or bounds change. Takes a minute or two.
#>
param(
    [string]$WorkshopDir = "D:\SteamLibrary\steamapps\workshop\content\1286220",
    [string]$SeaPowerDir = "D:\SteamLibrary\steamapps\common\Sea Power",
    [switch]$Bake
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$env:PYTHONIOENCODING = "utf-8"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$dotnet = "C:\Program Files\dotnet\dotnet.exe"

$fork = "$WorkshopDir\3820272150\fork_campaigns\pacific_2027\campaign.json"
$core = "$WorkshopDir\3813157776\dynamic_campaigns"
$out  = "$root\mod\dynamic_campaigns"
$campaign = "$out\pacific_2027\campaign.json"

# Keep baked land maps across conversions (the converter only rewrites the JSON files and copies sectors.bin).
$keep = @{}
foreach ($f in "land_cells.bin","land_raster.bin","land_borders.bin","sectors.bin") {
    $p = "$out\pacific_2027\$f"; if (Test-Path $p) { $keep[$f] = [IO.File]::ReadAllBytes($p) }
}

python -I "$PSScriptRoot\convert_campaign.py" $fork $core $out
if ($LASTEXITCODE -ne 0) { throw "Conversion failed." }
foreach ($f in $keep.Keys) { if ($f -ne "sectors.bin" -or $Bake) { [IO.File]::WriteAllBytes("$out\pacific_2027\$f", $keep[$f]) } }

& $dotnet build "$PSScriptRoot\Validate\Validate.csproj" -nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Validator build failed." }
if ($Bake) {
    & $dotnet run --project "$PSScriptRoot\Validate\Validate.csproj" --no-build -- --bake $campaign `
        "$SeaPowerDir\Sea Power_Data\StreamingAssets\original\terrain\data\lowres.raw" "$WorkshopDir\3813157776\editor\world"
    if ($LASTEXITCODE -ne 0) { throw "Bake failed." }
}
& $dotnet run --project "$PSScriptRoot\Validate\Validate.csproj" --no-build -- $campaign
exit $LASTEXITCODE
