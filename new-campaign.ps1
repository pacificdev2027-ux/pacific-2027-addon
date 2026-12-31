<#
.SYNOPSIS
  Makes a new campaign by copying an existing one under a new name, then checks it with DCM's own loader.
.PARAMETER Id
  Folder name: lower-case letters, digits and _ (e.g. north_atlantic_2028). The campaign's own id becomes "p27.<Id>".
.PARAMETER Name
  The name shown in the campaign menu.
.PARAMETER From
  What to copy: one of our campaigns (pacific_2027) or one that ships with Dynamic Campaign Mod
  (atlantic_1972_hold_the_gap, atlantic_1972_red_storm_rising, black_sea_1985_tutorial, east_asia_1985, pacific_1985_red_tide).
.PARAMETER Start
  Start date, e.g. 2028-04-01. Left out: the same as the campaign copied.
.EXAMPLE
  .\new-campaign.ps1 -List
  .\new-campaign.ps1 -Id pacific_2030 -Name "Pacific 2030" -Start 2030-03-01
  .\new-campaign.ps1 -Id atlantic_2028 -Name "Atlantic 2028" -From atlantic_1972_hold_the_gap -Start 2028-04-01
#>
param(
    [string]$Id,
    [string]$Name,
    [string]$From = "pacific_2027",
    [string]$Start,
    [switch]$List,
    [string]$WorkshopDir = "D:\SteamLibrary\steamapps\workshop\content\1286220",
    [string]$CampaignsDir = "$PSScriptRoot\mod\dynamic_campaigns"
)
$ErrorActionPreference = "Stop"
$ours = "$PSScriptRoot\mod\dynamic_campaigns"
$core = "$WorkshopDir\3813157776\dynamic_campaigns"

if ($List) {
    foreach ($d in $ours, $core) {
        if (Test-Path $d) {
            Write-Host $(if ($d -eq $ours) { "Ours:" } else { "Shipped with Dynamic Campaign Mod:" })
            Get-ChildItem $d -Directory | Where-Object { Test-Path "$($_.FullName)\campaign.json" } | ForEach-Object { Write-Host "  $($_.Name)" }
        }
    }
    return
}
if (-not $Id -or -not $Name) { throw "Give -Id and -Name (or -List to see what can be copied)." }
if ($Id -cnotmatch '^[a-z0-9_]+$') { throw "-Id may only hold lower-case letters, digits and _." }
$source = @("$ours\$From", "$core\$From") | Where-Object { Test-Path "$_\campaign.json" } | Select-Object -First 1
if (-not $source) { throw "No campaign called '$From'. Run .\new-campaign.ps1 -List" }
$dest = "$CampaignsDir\$Id"
if (Test-Path $dest) { throw "$dest already exists. Pick another -Id." }
$startText = $null
if ($Start) { $startText = [datetime]::Parse($Start, [Globalization.CultureInfo]::InvariantCulture).ToString("yyyy-MM-ddTHH:mm:ssZ", [Globalization.CultureInfo]::InvariantCulture) }

# Only top-level fields change (two spaces of indent); the rest of the file stays exactly as it was.
$text = [IO.File]::ReadAllText("$source\campaign.json")
function Set-Field([string]$json, [string]$key, [string]$value, [bool]$needed) {
    $rx = New-Object Text.RegularExpressions.Regex ('(?m)^(  "' + $key + '":\s*)"(?:[^"\\]|\\.)*"')
    if (-not $rx.IsMatch($json)) { if ($needed) { throw "campaign.json has no top-level '$key'." }; return $json }
    $quoted = $value | ConvertTo-Json
    return $rx.Replace($json, [Text.RegularExpressions.MatchEvaluator] { param($m) $m.Groups[1].Value + $quoted }, 1)
}
$text = Set-Field $text "id" "p27.$Id" $true
$text = Set-Field $text "name" $Name $true
$text = Set-Field $text "seed" $Name $false
if ($startText) { $text = Set-Field $text "start" $startText $true }

New-Item -ItemType Directory -Force $CampaignsDir | Out-Null
Copy-Item $source $dest -Recurse
[IO.File]::WriteAllText("$dest\campaign.json", $text, (New-Object Text.UTF8Encoding $false))

# The ship-name list carries the campaign's year.
$hulls = "$dest\hull_names.json"
if ((Test-Path $hulls) -and $startText) {
    $names = [IO.File]::ReadAllText($hulls)
    $yearRx = New-Object Text.RegularExpressions.Regex '("year"\s*:\s*)\d+'
    $names = $yearRx.Replace($names, ("$" + "{1}" + $startText.Substring(0, 4)), 1)
    [IO.File]::WriteAllText($hulls, $names, (New-Object Text.UTF8Encoding $false))
}

# The theatre's sea regions file sits beside the campaign folders.
if ($text -match '(?m)^  "seaRegions":\s*"([^"]+)"') {
    $regions = $Matches[1]
    if (-not (Test-Path "$CampaignsDir\$regions")) { Copy-Item (Join-Path (Split-Path $source) $regions) "$CampaignsDir\$regions" }
}

& "$PSScriptRoot\check.ps1" -Campaign "$dest\campaign.json"
Write-Host "`nMade $dest"
Write-Host "Next: edit campaign.json there (see HOW-TO-MAKE-A-CAMPAIGN.md), run .\check.ps1, then .\build.ps1 with the game closed."
