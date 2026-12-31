<#
.SYNOPSIS
  Checks campaigns with DCM's own loader. No arguments: every campaign in mod\dynamic_campaigns, plus the add-on's own tests.
.PARAMETER Bake
  First remake the map files (sectors.bin, land_*.bin). Needed after changing bounds, straits, bases, key cities or land nations.
#>
param(
    [string]$Campaign,
    [switch]$Bake,
    [string]$WorkshopDir = "D:\SteamLibrary\steamapps\workshop\content\1286220",
    [string]$SeaPowerDir = "D:\SteamLibrary\steamapps\common\Sea Power"
)
$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$dotnet = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }
$tool = "$PSScriptRoot\tools\Validate\Validate.csproj"
if ($Bake -and -not $Campaign) { throw "-Bake needs -Campaign <path to campaign.json>." }
$files = @(if ($Campaign) { (Resolve-Path $Campaign).Path } else { Get-ChildItem "$PSScriptRoot\mod\dynamic_campaigns\*\campaign.json" | ForEach-Object { $_.FullName } })

& $dotnet build $tool -c Release -nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "The checker did not build." }
if ($Bake) {
    & $dotnet run --project $tool -c Release --no-build -- --bake $files[0] "$SeaPowerDir\Sea Power_Data\StreamingAssets\original\terrain\data\lowres.raw" "$WorkshopDir\3813157776\editor\world"
    if ($LASTEXITCODE -ne 0) { throw "Baking the map files failed." }
}
# These don't depend on the tests below: they run beside them, and their results are read at the end.
$checker = Start-Job -ArgumentList $dotnet, $tool, $files -ScriptBlock { param($dotnet, $tool, $files) & $dotnet run --project $tool -c Release --no-build -- $files; "checker ended with $LASTEXITCODE" }
function Read-Checker { $l = $checker | Wait-Job | Receive-Job; $checker | Remove-Job; $l | Where-Object { $_ -notmatch "^checker ended with" }; $script:checked = [bool]($l -match "^checker ended with 0$") }
if ($Campaign) { Read-Checker; if (-not $checked) { throw "Campaign check failed: see the FAIL lines above." } }
if (-not $Campaign) {
    & python -I "$PSScriptRoot\tools\mod_update_check.py" # says so when DCM or the game is not the version we tested with
    $override = Start-Job -ArgumentList "$PSScriptRoot\tools\override_check.py" -ScriptBlock { param($script) & python -I $script } # lines of our #!extend files that another mod overrules (does not stop the check)
    & python -I "$PSScriptRoot\tools\check_pictures.py" # units that would show a grey box instead of a picture (does not stop the check)
    & python -I "$PSScriptRoot\tools\unit_descriptions.py" check # units that would show no description (does not stop the check)
    & python -I "$PSScriptRoot\tools\check_units.py" # the core refuses to load a campaign with a unit from a mod that is missing or switched off
    if ($LASTEXITCODE -ne 0) { throw "A unit is not in the game: the campaign would not load." }
    # Co-op: needs a save of the campaign; it is only read.
    $save = Get-ChildItem "$env:USERPROFILE\AppData\LocalLow\Triassic Games\Sea Power\DynamicCampaignMod\saves\local.pacific_2027\*.json" -ErrorAction SilentlyContinue | Where-Object { $_.Name -notlike "*.meta.json" } | Sort-Object LastWriteTime | Select-Object -Last 1
    if ($save) {
        & $dotnet build "$PSScriptRoot\tools\CoopTests\CoopTests.csproj" -c Release -nologo -v q | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "The co-op tests did not build." }
        # The parts don't depend on each other: side by side.
        $env:DCM_DIR = "$WorkshopDir\3813157776" # the commanders' traits
        $jobs = foreach ($part in "data", "1", "2", "3") {
            Start-Job -ArgumentList $dotnet, "$PSScriptRoot\tools\CoopTests\CoopTests.csproj", "$PSScriptRoot\mod\dynamic_campaigns\pacific_2027\campaign.json", $save.FullName, $part -ScriptBlock {
                param($dotnet, $project, $campaign, $save, $part)
                & $dotnet run --no-build --project $project -c Release -- $campaign $save $part
                "part $part ended with $LASTEXITCODE"
            }
        }
        $lines = $jobs | Wait-Job | Receive-Job; $jobs | Remove-Job
        $lines | Select-String "FAIL|tests passed|failed"
        if (@($lines | Select-String "^part \w+ ended with 0$").Count -ne 4) { throw "Co-op tests failed." }
    } else { "Co-op tests skipped: no save of Pacific 2027 to test with." }
    & $dotnet run --project "$PSScriptRoot\tools\Tests\Tests.csproj" -c Release -- "$PSScriptRoot\mod\dynamic_campaigns\pacific_2027\campaign.json" | Select-String "FAIL|tests passed|failed"
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
    $override | Wait-Job | Receive-Job; $override | Remove-Job
    Read-Checker
    if (-not $checked) { throw "Campaign check failed: see the FAIL lines above." }
}
