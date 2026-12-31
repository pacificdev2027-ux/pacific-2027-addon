# Making a new campaign

All commands run in PowerShell from this folder (`Pacific2027Addon`). One add-on holds every campaign: each is a folder
in `mod\dynamic_campaigns`, and each shows up as its own entry in the game's campaign menu.

## 1. Copy a starting point

    .\new-campaign.ps1 -List
    .\new-campaign.ps1 -Id pacific_2030 -Name "Pacific 2030" -Start 2030-03-01
    .\new-campaign.ps1 -Id atlantic_2028 -Name "Atlantic 2028" -From atlantic_1972_hold_the_gap -Start 2028-04-01

- **Pacific scenario:** copy `pacific_2027`. Map, bases, modern forces, missile war and stocks all come with it.
- **Another part of the world:** copy one of DCM's own campaigns (Atlantic or Black Sea). Map, bases and sea regions come
  with it, but the forces are 1972 or 1985 ones: replace them with modern units, and rewrite the story, plans and events.
  Copying the tutorial also copies `"tutorial": true`; remove that line.
- An area DCM has no campaign for (the Persian Gulf, say) also needs its own bounds, bases, sea regions file and baked map.

The campaigns that ship with DCM are Bungalow's work. Ask before publishing something built from one.

## 2. Edit `mod\dynamic_campaigns\<id>\campaign.json`

| Section | What it is |
|---|---|
| `description`, `story`, `guide`, `briefingStyle` | Texts: menu, opening, in-game guide |
| `sides`, `sizes`, `victoryPoints`, `warWill` | Who fights, campaign sizes, how it is won |
| `bases`, `keyCities`, `labels`, `territories` | Places on the map |
| `forces`, `p2027BatteryForces`, `patrols` | What each side starts with, and where |
| `catalogue`, `values`, `unitRenames` | What can be bought, prices, names shown |
| `groupTemplates`, `events`, `enemyLandings`, `plans` | What the enemy sends and does over time |
| `strikes`, `p2027BatteryKit` | The missile war: pools, brigades, stocks. Without `strikes` that part is simply off |
| `p2027DefenceTiers` | Prices of extra kinds of defence for `ground.defences` (`points`, `days`, `perBase`, `perSide`: most a side may have in all, `text`). `missileWarOnly`: a battery of the missile war that is never in a battle; it needs a `p2027BatteryKit` entry |
| `p2027EnemyDefences` | What the computer's side spends on base defences: `incomeShare` of its bases' income, saved up to `mostPoints`, `mostPerDay` orders, at bases struck in `strikesOfLastDays`. Without it, it buys none |
| `openingDays` | Days fought before the player starts: `days`, most a side can lose (`shipLosses`, `aircraftLosses`: 0.1 = 10%), least share of aircraft it does lose (`aircraftLossesLeast`, the rest on the ground, mostly near the front), `returnedDamage` of ships over that limit, `situation` (a paragraph for the opening report) and `instead` (the sentence it replaces). Leave it out to start at the first hour |
| `dependencies` | The Workshop mods the units come from |

`hull_names.json` beside it lists ship names per class. Its `year` must match the campaign's start year.
Unit names must exist in the game or an installed mod.

## 3. Place names for typed orders (optional)

Orders such as "hunt submarines in the GIUK Gap" use the campaign's own sea regions and nations automatically; Pacific
campaigns use the built-in Pacific names. For better names, or land areas to defend, put a `places.json` in the campaign folder:

    {
      "areas": [
        { "id": "giuk", "name": "GIUK Gap", "phrase": "the GIUK Gap", "sea": true,
          "words": ["giuk", "iceland gap"], "corners": [[68, -30], [66, -5], [58, -5], [60, -40]] },
        { "id": "iceland", "name": "Iceland", "phrase": "Iceland", "sea": false,
          "words": ["iceland"], "corners": [[67, -25], [67, -13], [63, -13], [63, -25]] }
      ],
      "regions": [
        { "id": "kola", "name": "Kola Peninsula", "phrase": "on the Kola Peninsula", "words": ["kola", "murmansk"],
          "nations": ["Soviet"], "near": [68.5, 35], "withinNm": 200 }
      ]
    }

It replaces the automatic names completely. Corners are [latitude, longitude].

## 4. Check, then install

    .\check.ps1                                                             # every campaign, and the add-on's tests
    .\check.ps1 -Campaign mod\dynamic_campaigns\pacific_2030\campaign.json -Bake
    .\build.ps1                                                             # with Sea Power closed

Use `-Bake` after changing bounds, straits, bases, key cities or land nations. The check says so when a map is out of date.

A change to a campaign mostly reaches games started after it. Never change a campaign's `id` once you have saves in it.
