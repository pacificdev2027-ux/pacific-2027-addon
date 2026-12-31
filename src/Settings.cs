using System.IO;
using BepInEx;
using BepInEx.Configuration;

namespace Pacific2027;

/// <summary>
/// Player options, in BepInEx\config\local.pacific2027.dcm.cfg. With R.A.T.S. Rigging switched on they also
/// appear as a "Pacific 2027" tab in the game's Options menu (see RiggingBridge).
/// </summary>
internal static class Settings
{
    internal static ConfigEntry<float> AlertDamagePoints;
    internal static ConfigEntry<bool> PauseOnAlert;
    internal static ConfigEntry<bool> ShowInterceptOverlay;
    internal static ConfigEntry<bool> ShowInterceptLabels;
    internal static ConfigEntry<bool> EnemyMissileStrikes;
    internal static ConfigEntry<bool> CommanderIntent;
    internal static ConfigEntry<bool> SkipOpeningDays;
    internal static ConfigEntry<bool> FlawRequired;
    internal static ConfigEntry<bool> PlayerCounterBattery;
    internal static ConfigEntry<bool> ShowMissileUnits;
    internal static ConfigEntry<bool> ShowLauncherRanges;
    internal static ConfigEntry<bool> ShowSensorRings;
    internal static ConfigEntry<bool> ShowLaunchAreas;
    internal static ConfigEntry<bool> LoadoutCardNames;
    internal static ConfigEntry<bool> StrikeLoadoutNames;
    internal static ConfigEntry<bool> StocksOrders;
    internal static ConfigEntry<bool> WingRestock;
    internal static ConfigEntry<bool> ManagerRowSelects;
    internal static ConfigEntry<bool> RightClickOwnUnit;
    internal static ConfigEntry<bool> AswScreen;
    internal static ConfigEntry<bool> LaunchCap;
    internal static ConfigEntry<bool> EnemyInterceptSense;
    internal static ConfigEntry<bool> EnemyRaidEscorts;
    internal static ConfigEntry<bool> SubmarineFightFighters;
    internal static ConfigEntry<bool> DistantFighters;
    internal static ConfigEntry<bool> EnemyShipCover;
    internal static ConfigEntry<bool> CoastalMissilePlaces;
    internal static ConfigEntry<bool> HillsInTheWay;
    internal static ConfigEntry<bool> FightersGuardBases;
    internal static ConfigEntry<bool> LauncherRadars;
    internal static ConfigEntry<bool> MissilesPassOwnShips;
    internal static ConfigEntry<bool> EnemyDestroyerGroups;
    internal static ConfigEntry<bool> EnemyOffensives;
    internal static ConfigEntry<bool> EnemyShipsAirSense;
    internal static ConfigEntry<bool> HideEmptyLoadouts;
    internal static ConfigEntry<bool> HideSpentLoadouts;
    internal static ConfigEntry<bool> FieldFuel;
    internal static ConfigEntry<bool> AddedIslands;
    internal static ConfigEntry<bool> SoryuDecoyRelease;
    internal static ConfigEntry<bool> DeckCrewScale;
    internal static ConfigEntry<bool> LandlessAssault;
    internal static ConfigEntry<bool> TokenGarrison;
    internal static ConfigEntry<bool> ShowIntentsOnMap;
    internal static ConfigEntry<bool> ShowBaseCounts;
    internal static ConfigEntry<bool> SafeHighValueAir;
    internal static ConfigEntry<bool> TankerRebase;
    internal static ConfigEntry<bool> ReturnForFuel;
    internal static ConfigEntry<bool> DryShipsStop;
    internal static ConfigEntry<bool> FuelWarning;
    internal static ConfigEntry<bool> FrontSupportAnytime;
    internal static ConfigEntry<bool> StrikeResults;
    internal static ConfigEntry<bool> DecisionResults;
    internal static ConfigEntry<bool> BaseFlightCircles;
    internal static ConfigEntry<bool> EnemyBuysDefences;
    internal static ConfigEntry<bool> LaunchersEvade;
    internal static ConfigEntry<bool> EnemyShipsStrikeLaunchers;
    internal static ConfigEntry<bool> AlertOnShipHits;
    internal static ConfigEntry<bool> CallMeForWarships;
    internal static ConfigEntry<bool> CommandersFightAir;
    internal static ConfigEntry<bool> CarrierMissileLimits;
    internal static ConfigEntry<bool> AirfieldStockLimits;
    internal static ConfigEntry<bool> AirAssault;
    internal static ConfigEntry<bool> EnemyAircraftLimit;
    internal static ConfigEntry<bool> ShareInterceptors;
    internal static ConfigEntry<bool> BelievableAirLosses;
    internal static ConfigEntry<int> MaxDefenceFields;
    internal static ConfigEntry<bool> FlightsOfFour;
    internal static ConfigEntry<bool> StealthyF35;
    internal static ConfigEntry<bool> StealthInternalOnly;
    internal static ConfigEntry<bool> ExternalLoadsCostStealth;
    internal static ConfigEntry<bool> FighterPairs;
    internal static ConfigEntry<bool> ShooterInRange;
    internal static ConfigEntry<bool> StrikersShootAircraft;
    internal static ConfigEntry<bool> CeaseFireHolds;
    internal static ConfigEntry<bool> FallBackWhileGuiding;
    internal static ConfigEntry<bool> MoveOrdersHold;
    internal static ConfigEntry<bool> BaysClose;
    internal static ConfigEntry<float> CloudPoints, CloudSoftness;
    internal static ConfigEntry<bool> SeaLife, Seabirds;
    internal static ConfigEntry<bool> LostMissileMarks;
    internal static ConfigEntry<bool> IslandMarks;
    internal static ConfigEntry<bool> MenuHotkeys;
    internal static ConfigEntry<bool> MapHints;
    internal static ConfigEntry<bool> WaypointDepth;
    internal static ConfigEntry<bool> WarnCarrierAutoResolve;
    internal static ConfigEntry<bool> HoldingFireReason;
    internal static ConfigEntry<bool> NoseOnTarget;
    internal static ConfigEntry<bool> SonobuoyDropOnPoint;
    internal static ConfigEntry<bool> FormationManagerFollows;
    internal static ConfigEntry<bool> FormationReturnButton;
    internal static ConfigEntry<int> FormationManagerExtraWidth;
    internal static ConfigEntry<bool> ClickSelectsLeader;
    internal static ConfigEntry<bool> DoubleClickLeader;
    internal static ConfigEntry<bool> IdentifyBreaksFormation;
    internal static ConfigEntry<bool> DodgeOverridesCourse;
    internal static ConfigEntry<bool> HarderDodge;
    internal static ConfigEntry<float> EarlyDodgeSeconds;
    internal static ConfigEntry<bool> DodgeWhileGuiding;
    internal static ConfigEntry<bool> SpreadShots;
    internal static ConfigEntry<bool> HoldForSureShots;
    internal static ConfigEntry<float> SureShotMargin;
    internal static ConfigEntry<bool> MissileFates;
    internal static ConfigEntry<bool> DatumShots;
    internal static ConfigEntry<bool> SameRulesForAll;
    internal static ConfigEntry<bool> FreshRadio;
    internal static ConfigEntry<bool> JoinFast;
    internal static ConfigEntry<bool> MastsStayDown;
    internal static ConfigEntry<bool> DodgeKeepsOffLand;
    internal static ConfigEntry<bool> UnaimedMissiles;
    internal static ConfigEntry<bool> StealthStandOff, AirDefenceReach, PairsAtStealth, WarRoom, LandMissilesFirst;
    internal static ConfigEntry<float> DamageNoiseDb;
    internal static ConfigEntry<bool> DamageUnknown;
    internal static ConfigEntry<bool> EnemyChaseLimit;
    internal static ConfigEntry<bool> PatrolsUnderCap;
    internal static ConfigEntry<float> MaxDefenceNm;
    internal static ConfigEntry<int> MaxBattleUnits;
    internal static ConfigEntry<bool> FasterBattles;
    internal static ConfigEntry<bool> ShowRadarCoverage;
    internal static ConfigEntry<bool> LaneChartLand;
    internal static ConfigEntry<bool> ShowBattleRadar;
    internal static ConfigEntry<bool> ShowBattleSonar;
    internal static ConfigEntry<bool> ShowContactAreas;
    internal static ConfigEntry<bool> ShowNoEscape;
    internal static ConfigEntry<bool> ShowWeatherOverlay;
    internal static ConfigEntry<bool> ShowSatellitePasses;
    internal static ConfigEntry<bool> SonobuoyPatterns;
    internal static ConfigEntry<bool> DragSelect;
    internal static ConfigEntry<bool> AirTorpedoSalvo;
    internal static ConfigEntry<bool> AirTorpedoAim;

    /// <summary>Without Rigging: open the config file ourselves.</summary>
    internal static void Load() => Bind(new ConfigFile(Path.Combine(Paths.ConfigPath, Plugin.Id + ".cfg"), saveOnInit: true));

    /// <summary>Binds every option to <paramref name="file"/> (ours, or the one Rigging opens for us).</summary>
    internal static void Bind(ConfigFile file)
    {
        AlertDamagePoints = file.Bind("Missile strikes", "AlertDamagePoints", 20f,
            "Missile strikes on your bases and ships resolve in the background. You get an alert only when one strike " +
            "does at least this much damage (damage points: roughly 1 per aircraft destroyed on the ground, 5 per runway or " +
            "port hit, 10 per ship sunk, 3 per SAM battery knocked out). 0 = alert on every hit.");
        PauseOnAlert = file.Bind("Missile strikes", "PauseOnAlert", true,
            "Stop fast-forward when a strike passes the alert threshold. Off: the alert is only posted.");
        EnemyMissileStrikes = file.Bind("Missile strikes", "EnemyMissileStrikes", true,
            "Let the enemy's missile brigades strike. Off: only you fire missiles (for testing).");
        PlayerCounterBattery = file.Bind("Missile strikes", "PlayerCounterBattery", true,
            "Your staff fires your ballistic missiles at enemy launchers your side has located, while they can still be caught " +
            "on their firing site. Off: only commanders' intents fire your missiles.");
        ShowMissileUnits = file.Bind("Map", "ShowMissileUnits", true,
            "Show your missile brigades and batteries on the map, and the enemy's once located.");
        DeckCrewScale = file.Bind("Battles", "DeckCrewScale", true,
            "The Deck Crew mod sometimes measures a ship many times too big and gives her a giant helicopter crew. Such a reading is replaced by the game's own scale.");
        SoryuDecoyRelease = file.Bind("Battles", "SoryuDecoyRelease", true,
            "Battle: when the JMSDF Fleet mod's Sōryū code fails to start (it does on this game version), lift the hold it puts on the Sōryū's noisemaker ejectors so they fire.");
        LandlessAssault = file.Bind("Battles", "LandlessAssault", true,
            "Landings on islands too small for the battle's land map (the Spratly reefs, Taiping): when neither side's troops can be placed ashore, the fight ashore is settled after the battle with DCM's own ground resolver, so the island can be taken.");
        TokenGarrison = file.Bind("Battles", "TokenGarrison", true,
            "Landings: when your landing takes an island with no defenders left ashore, one battalion stays to hold it and the rest stay aboard, instead of every landing ship nearby being tied up consolidating for 3 days. Islands on a land front are unchanged.");
        HideEmptyLoadouts = file.Bind("Map", "HideEmptyLoadouts", true,
            "Air Ops: combat loadouts a mod lists but never fills (the F-16's and Block III Super Hornet's Strike ERAM and Strike Barracuda) are left out of the choices, instead of launching aircraft with nothing.");
        LoadoutCardNames = file.Bind("Map", "LoadoutCardNames", true,
            "Every loadout has a readable name made from what the aircraft carries (\"Strike · 4× JASSM-ER · extra fuel\"), in Air Ops, at deployment, on flight decks and in messages, instead of the mods' own names and keys (\"JSOWA\").");
        WingRestock = file.Bind("Map", "WingRestock", true,
            "Carriers in a port of ours can have the aircraft they lost replaced for points (her air ops window, or the port's Supply tab).");
        StocksOrders = file.Bind("Map", "StocksOrders", true,
            "Base screen, Stocks tab: an Order supply row - the weapons and fuel caps, Send airlift, and Rush a delivery (points: the next sea delivery sails now with a full half-day's load).");
        StrikeLoadoutNames = file.Bind("Map", "StrikeLoadoutNames", true,
            "Air Ops: a loadout the game names \"Land Attack (...)\" or \"Strike (...)\" counts as a strike loadout even when its key does not start with Strike or LandAttack (the B-2's JASSM), so the flight can be ordered to strike a base.");
        ShowLaunchAreas = file.Bind("Map", "ShowLaunchAreas", false,
            "Draw the enemy's missile launch areas: where their brigades disperse, and how far their missiles reach from there. Off: only brigades your side has located get a reach ring.");
        ShowSensorRings = file.Bind("Map", "ShowSensorRings", false,
            "Draw a ring around each of our airborne early-warning, patrol and recon flights for how far it sees (aircraft for AEW, ships for patrol and recon).");
        ShowLauncherRanges = file.Bind("Map", "ShowLauncherRanges", true,
            "Draw a range ring around each enemy missile brigade your side has located, at its last known position.");
        FlightsOfFour = file.Bind("Battles", "FlightsOfFour", true,
            "Air Ops: fighters readied or launched more than four at a time go up as several flights of four or fewer.");
        PatrolsUnderCap = file.Bind("Commanders", "PatrolsUnderCap", true,
            "Our maritime patrol, AEW and ELINT aircraft fly only where one of our CAPs is up or launching within 100 nm (a field with fighters on the ground doesn't count). Standing patrol orders bring their own CAP, placed out toward the search; a patrol whose CAP goes away is called home. Works with SafeHighValueAir.");
        DodgeOverridesCourse = file.Bind("Battles", "DodgeOverridesCourse", true,
            "Battle: an aircraft of ours given a manual course drops it and evades when a missile is inbound at it.");
        HarderDodge = file.Bind("Battles", "HarderDodge", true,
            "Battle: a missile inbound at one of our aircraft lifts a speed you set for it, and it keeps full speed and the dive for the whole dodge.");
        EarlyDodgeSeconds = file.Bind("Battles", "EarlyDodgeSeconds", 25f,
            "Battle, with HarderDodge: our aircraft begin to dodge when a missile is this many seconds away. 0 = the game's own, later moment.");
        DodgeWhileGuiding = file.Bind("Battles", "DodgeWhileGuiding", true,
            "Battle, with HarderDodge: our aircraft dodge that early even while guiding a missile of their own, which may then lose its target. Off: they keep guiding until the game's own, later moment.");
        FieldFuel = file.Bind("Battles", "FieldFuel", true,
            "Battle: an airfield launches no more aircraft than the jet fuel in its stock can fill, on both sides.");
        AddedIslands = file.Bind("Battles", "AddedIslands", true,
            "Battle: defences and landing troops use the ground the add-on gives small islands missing from the game's map. The ground itself is a terrain file and stays.");
        HideSpentLoadouts = file.Bind("Battles", "HideSpentLoadouts", true,
            "Battle: the flight-deck launch list leaves out loadouts with none left (0). If nothing is left at all, the whole list stays.");
        SpreadShots = file.Bind("Battles", "SpreadShots", true,
            "Battle: our aircraft engaging on their own leave an enemy aircraft alone while two of our missiles are already on their way to it. Attacks you order are not held back.");
        HoldForSureShots = file.Bind("Battles", "HoldForSureShots", true,
            "Battle: our ships, ground launchers and aircraft firing on their own at an aircraft wait until it can hardly outrun the missile any more. Shots you order are not held back.");
        SureShotMargin = file.Bind("Battles", "SureShotMargin", 0.25f,
            "Battle, with HoldForSureShots: 0 = fire only when the target can't outrun the missile, 1 = fire at the game's own full range.");
        DatumShots = file.Bind("Battles", "DatumShots", true,
            "Battle: an anti-ship missile that keeps to the target it was given (YJ-12, YJ-18, YJ-21, LRASM, NSM...) but was fired at a ship's last known place gets the enemy ship tracked nearest to it. Off: it flies to the empty spot and vanishes.");
        JoinFast = file.Bind("Battles", "JoinFast", true,
            "Battle: a large aircraft (P-8, tanker, bomber) joining a formation that is behind it keeps enough speed to turn round. Off: the game slows it until it can't turn, and it flies straight on.");
        FreshRadio = file.Bind("Battles", "FreshRadio", true,
            "Battle: a spoken radio call (Fox 3, contact reports, confirmations) that has waited 4 seconds, or 20 seconds of the battle's clock, is dropped instead of played late. Warnings (hit, missile inbound) are spoken first and dropped after 8 seconds.");
        PairsAtStealth = file.Bind("Battles", "PairsAtStealth", true,
            "Battle: ships and ground launchers firing on their own at a stealth aircraft fire two missiles, not one. Not for your ships whose anti-air salvo is set to One.");
        StealthStandOff = file.Bind("Battles", "StealthStandOff", true,
            "Battle: stealth fighters fire from near their missile's full reach, then turn away instead of closing in, and keep clear of warships with area air defence. Both sides; yours only while they attack on their own with no waypoint set.");
        AirDefenceReach = file.Bind("Battles", "AirDefenceReach", true,
            "Missiles that can't attack aircraft (SM-3...) no longer count as a ship's air defence, and enemy fighters leave aircraft alone only within 80 nm of a warship.");
        UnaimedMissiles = file.Bind("Battles", "UnaimedMissiles", true,
            "Battle: ships on Weapons Tight also defend themselves against an anti-ship missile that has no target yet but comes close to them, and against one aimed at a ship of theirs within 10 nm. Both sides.");
        DodgeKeepsOffLand = file.Bind("Battles", "DodgeKeepsOffLand", true,
            "Battle: a ship or submarine run by the AI that dodges a torpedo turns away from land and shallow water instead of running onto it. Both sides.");
        MastsStayDown = file.Bind("Battles", "MastsStayDown", true,
            "Battle: damage control no longer switches a submarine's mended periscope, radar, ESM and snorkel on by itself.");
        DamageNoiseDb = file.Bind("Battles", "DamageNoiseDb", 20f,
            "Battle: how much louder a submarine is with all her hull strength gone, in dB; less damage counts in proportion (25 % damage at 20 = 5 dB). Both sides. 0 = damage makes no noise.");
        DamageUnknown = file.Bind("Battles", "DamageUnknown", true,
            "Battle: the list of losses opened while the battle runs does not show which enemy ships are damaged, nor an outcome. The report after the battle does.");
        EnemyChaseLimit = file.Bind("Battles", "EnemyChaseLimit", true,
            "Battle: enemy fighters stop chasing aircraft deep into the area of our airfields, unless there is something of theirs to guard.");
        SameRulesForAll = file.Bind("Battles", "SameRulesForAll", true,
            "Battle: the enemy and AI-run allies fight by the same rules as our units: HoldForSureShots, SpreadShots, ShooterInRange, FighterPairs, HarderDodge, StrikersShootAircraft and the limit of four defence fighters up per airfield (FlightsOfFour), each where it is on. Off: only our own units get them.");
        MissileFates = file.Bind("Battles", "MissileFates", true,
            "Battle: the log gets a line for each of our missiles fired at an aircraft and each anti-ship missile: how it ended, and why it lost its guidance.");
        StealthyF35 = file.Bind("Battles", "StealthyF35", false,
            "F-35s fly CAP and other air-to-air missions with missiles in the bays only (no wing pylons). Takes effect after a restart.");
        ExternalLoadsCostStealth = file.Bind("Battles", "ExternalLoadsCostStealth", true,
            "Stealth aircraft of both sides (F-35, J-20) may carry weapons under the wings, but are then seen on radar like an ordinary fighter, on the campaign map and in battle. Commanders prefer the weapon bays. Takes effect after a restart.");
        StealthInternalOnly = file.Bind("Battles", "StealthInternalOnly", true,
            "Only when ExternalLoadsCostStealth is off. Stealth aircraft of both sides (F-35, J-20) are offered only loadouts carried in the weapon bays. Flights already in the air keep their load. Takes effect after a restart.");
        FighterPairs = file.Bind("Battles", "FighterPairs", true,
            "Battle: our aircraft engaging an air target on their own fire two missiles at it instead of one (when they have two left).");
        ShooterInRange = file.Bind("Battles", "ShooterInRange", true,
            "Battle: an aircraft with an air target in range leaves it to a closer friendly fighter only if that fighter can shoot too (in range, target ahead, not dodging), and keeps an attack it has begun.");
        NoseOnTarget = file.Bind("Battles", "NoseOnTarget", true,
            "Battle: an aircraft in missile range of another keeps it inside its launcher's firing arc instead of leading it so far that it can never fire.");
        HoldingFireReason = file.Bind("Battles", "HoldingFireReason", true,
            "Battle: a fighter of ours in range of its target that has not fired for 15 seconds says why.");
        WaypointDepth = file.Bind("Battles", "WaypointDepth", true, "Battle: the label of a submarine's or ship's waypoint also shows how deep the water is there.");
        MenuHotkeys = file.Bind("Battles", "MenuHotkeys", true, "Battle: the right-click menus show the key of each command that has one.");
        MapHints = file.Bind("Battles", "MapHints", true, "Battle map: tooltips on the radar and sonar circles and their switches, and a \"?\" by the drawing tools that lists the add-on's mouse and key shortcuts.");
        WarnCarrierAutoResolve = file.Bind("Commanders", "WarnCarrierAutoResolve", true, "Auto-resolve asks for a second click when a carrier of ours is in the battle.");
        FallBackWhileGuiding = file.Bind("Battles", "FallBackWhileGuiding", true,
            "Battle: an aircraft guiding a missile at an air target obeys a move order that leads away from its target, and Return to Base, at once instead of guiding to the end. It leaves the known air contacts alone until it gets there. The missile flies on by itself and may miss.");
        IslandMarks = file.Bind("Battles", "IslandMarks", true,
            "Battle map: small islands the game's map leaves out when zoomed out (Taiping, the Spratly reefs...) stay visible as a dot of land.");
        LostMissileMarks = file.Bind("Battles", "LostMissileMarks", true,
            "Battle map: a red cross where your anti-ship and cruise missiles were lost short of their target, for ten minutes. Rest the mouse on it to read how many.");
        CloudPoints = file.Bind("Battles", "CloudPoints", 512f,
            "Battle: how many points the Euromod pack's clouds are sampled at along each line of sight, 256 to 1024. More: less shimmer when the clouds move past fast, fewer frames per second. 256: as that mod has it. Only at the game's High quality.");
        SeaLife = file.Bind("Battles", "SeaLife", true,
            "Battle: dolphins, orcas, sperm whales, sharks and schools of fish. Schools and pods also give false sonar contacts, to both sides.");
        Seabirds = file.Bind("Battles", "Seabirds", true, "Battle: gulls and frigatebirds over ships, fishing boats and coasts. Only to look at.");
        CloudSoftness = file.Bind("Battles", "CloudSoftness", 0f,
            "Battle: how much of the clouds' very finest detail is taken away, 0 to 1. Works when CloudPoints is above 256.");
        BaysClose = file.Bind("Battles", "BaysClose", true,
            "Battle: weapon bays of aircraft shut six seconds after the last shot, also while an attack is pending that can't be fired yet. The game leaves them open.");
        MoveOrdersHold = file.Bind("Battles", "MoveOrdersHold", true,
            "Battle: an aircraft you send somewhere starts no attack of its own on aircraft that are not roughly ahead of it (60 degrees to either side) until it gets there. It still dodges. An attack you order, or Weapons Free set after the move, ends that.");
        CeaseFireHolds = file.Bind("Battles", "CeaseFireHolds", true,
            "Battle: an aircraft of ours told to cease fire leaves the air contacts known then alone, until you order an attack on one, set Weapons Free, or it fires at the aircraft (the game let it re-engage at once).");
        StrikersShootAircraft = file.Bind("Battles", "StrikersShootAircraft", true,
            "Battle: our aircraft with air-to-air missiles shoot enemy aircraft in range on their own even while carrying ground-attack weapons (the game leaves AEW, bombers, patrol and strike aircraft to dedicated fighters).");
        IdentifyBreaksFormation = file.Bind("Battles", "IdentifyBreaksFormation", true,
            "Battle: an aircraft you order to identify a contact while it flies in formation breaks off to do it (the game otherwise ignores the order) and rejoins its station afterwards.");
        DoubleClickLeader = file.Bind("Battles", "DoubleClickLeader", true,
            "Battle map: double-clicking any unit of a formation selects the formation's leader.");
        ClickSelectsLeader = file.Bind("Battles", "ClickSelectsLeader", false,
            "Battle map: a single click on any unit of a formation selects the formation's leader (hold Ctrl to select the unit itself).");
        FormationManagerExtraWidth = file.Bind("Battles", "FormationManagerExtraWidth", 180,
            "Battle: pixels added to the formation manager's width so long formation names and the Return button fit (0: the game's width).");
        FormationReturnButton = file.Bind("Battles", "FormationReturnButton", true,
            "Battle: a Return button beside each formation's control-mode dropdown in the formation manager sends every member back to its station.");
        FormationManagerFollows = file.Bind("Battles", "FormationManagerFollows", true,
            "Battle: clicking a unit on the map scrolls the formation manager to its row.");
        ManagerRowSelects = file.Bind("Battles", "ManagerRowSelects", true,
            "Battle: a single click on a unit row in the formation manager selects that unit (on the map too), and stays on its row.");
        EnemyInterceptSense = file.Bind("Battles", "EnemyInterceptSense", true,
            "Enemy commander: does not send fighters after our recon, patrol, AEW or CAP planes while they are over one of our ship groups it knows of, or where it lost fighters lately. Strikes are still met.");
        EnemyShipsAirSense = file.Bind("Battles", "EnemyShipsAirSense", true,
            "Enemy fleet: surface groups do not chase or hunt submarines near a working airfield of ours unless their own fighters are over them. Carrier groups, landings, home defence and blockades are unchanged.");
        EnemyOffensives = file.Bind("Battles", "EnemyOffensives", true,
            "Enemy commander: our ship losses hold its next offensive (new carrier groups, landings) back by a day at most. DCM holds it 2 days after every loss, so in a busy war it never came.");
        EnemyDestroyerGroups = file.Bind("Battles", "EnemyDestroyerGroups", true,
            "Enemy fleet: about every 2 days one home-port restock and one group at sea is a destroyer or cruiser group instead of 054s and 056s.");
        EnemyRaidEscorts = file.Bind("Battles", "EnemyRaidEscorts", true,
            "Enemy commander: an anti-ship raid only launches with its 2 escort fighters lined up first, and a raid at a group it has not located becomes a scout.");
        SubmarineFightFighters = file.Bind("Battles", "SubmarineFightFighters", true,
            "Enemy: in a fight with a hidden submarine that aircraft of ours take part in, airfields of theirs in reach send up to 4 fighters. DCM sends none.");
        LauncherRadars = file.Bind("Battles", "LauncherRadars", true,
            "Battle: launchers guided by a separate radar vehicle (SLM TEL, NASAMS) bring it with them. Without it they cannot fire.");
        CoastalMissilePlaces = file.Bind("Battles", "CoastalMissilePlaces", true,
            "Battle: a coastal anti-ship battery without a clear way over the sea stands on the best low shore within 45 nm on its own side's ground. DCM put some on hillsides, where their missiles flew into the ground.");
        HillsInTheWay = file.Bind("Battles", "HillsInTheWay", true,
            "Battle: a coastal anti-ship battery does not fire a sea-skimming missile at a ship behind high ground; ordered to, it says why.");
        FightersGuardBases = file.Bind("Battles", "FightersGuardBases", true,
            "Battle: fighters on Weapons Free also take on missiles aimed at friendly bases and batteries by themselves. The game does so only for missiles aimed at ships.");
        MissilesPassOwnShips = file.Bind("Battles", "MissilesPassOwnShips", true,
            "Battle: a missile flies past ships of its own side that are not its target, as it already does past the ship that fired it. Both sides.");
        EnemyShipCover = file.Bind("Battles", "EnemyShipCover", true,
            "Enemy commander: a surface group breaking off a fight goes to a near port of its own nation, not to whatever port lies away from the enemy (Chinese destroyers sailed for Vladivostok), and surface groups our airfields can reach get 4 fighters over them.");
        DistantFighters = file.Bind("Battles", "DistantFighters", true,
            "Enemy: when aircraft of yours are in a battle and the enemy's airfields would send nobody, up to 8 fighters come from fields as far as 400 nm away. DCM looks no farther than 250 nm and sends none to a group it thinks strong enough.");
        LaunchCap = file.Bind("Battles", "LaunchCap", true,
            "Battle: Launch CAP in a carrier's or airfield's right-click menu: 4 fighters on CAP over the group, an AEW or recon aircraft and 2 SEAD aircraft if the deck has them; once up, radars on and 20,000 ft.");
        AswScreen = file.Bind("Battles", "AswScreen", true,
            "Battle: ASW Screen in our ships' right-click menu: the group's helicopters (up nearby, or launched from the decks, up to 4) lay a grid of passive sonobuoys ahead of it, buoys 5 nm apart, the first row 10 nm ahead, kept off land.");
        RightClickOwnUnit = file.Bind("Battles", "RightClickOwnUnit", true,
            "Battle: right-clicking one of your own units opens its menu even while another unit (its formation leader) is selected. Shift and Ctrl keep the game's formation joins.");
        SonobuoyDropOnPoint = file.Bind("Battles", "SonobuoyDropOnPoint", true,
            "Battle: our aircraft drop each sonobuoy over its drop point instead of a bomb's free-fall lead short of it (plus up to 4 nm more at high speed-up), so patterns land as planned and don't bunch at the turns.");
        MaxDefenceFields = file.Bind("Battles", "MaxDefenceFields", 3,
            "In a fight you play: how many air fields (besides those whose aircraft are in it) bring their SAM sites and batteries.");
        MaxDefenceNm = file.Bind("Battles", "MaxDefenceNm", 120f,
            "In a fight you play: how far away (nm) those fields may be.");
        FasterBattles = file.Bind("Battles", "FasterBattles", true,
            "In a battle: leave out sighting and shooting checks whose answer is known already (own side, out of reach). Changes nothing in what is seen or fired at.");
        MaxBattleUnits = file.Bind("Battles", "MaxBattleUnits", 60,
            "In a fight you play: how many units it starts with at most, neutrals and shore defences included. Only when there are more: both sides get the same share (one that needs less leaves the rest to the other), the nearest groups come first and the rest stay on the campaign map. 0: no limit.");
        CarrierMissileLimits = file.Bind("Missile war", "CarrierMissileLimits", true,
            "Carriers hold only as many scarce air-launched missiles (JSM, LRASM, YJ-15...) as the campaign's strikes.airDecks says. Both sides alike.");
        AirfieldStockLimits = file.Bind("Missile war", "AirfieldStockLimits", true,
            "Airfields hold about a third of the base mod's weapons for aircraft, and can load scarce missiles (JSM, LRASM, YJ-12...) only while the national stock has them. Both sides alike.");
        EnemyAircraftLimit = file.Bind("Campaign", "EnemyAircraftLimit", true,
            "Enemy aircraft losses are replaced from a limited reserve and a small factory output, not for free for ever.");
        AirAssault = file.Bind("Campaign", "AirAssault", true,
            "Right-click an enemy port or island airfield with a group that has MV-22s or transport helicopters: Air assault. One order does it all.");
        ShareInterceptors = file.Bind("Missile war", "ShareInterceptors", true,
            "When a nation has run out of an interceptor (SM-3, SM-6, PAC-3), its ships and batteries draw on the ally with the most left. Both sides alike.");
        CommandersFightAir = file.Bind("Commanders", "CommandersFightAir", true,
            "Fights against enemy aircraft alone are auto-resolved by your commanders without asking, unless 6 or more come at a group with your warships. The report opens only when you lost something.");
        BelievableAirLosses = file.Bind("Commanders", "BelievableAirLosses", true,
            "Auto-resolved air fights whose fighter losses are far out of line with the two sides' tiers and numbers are fought again with new dice (1 in 20 stands).");
        CallMeForWarships = file.Bind("Commanders", "CallMeForWarships", true,
            "Any fight with one of our warship groups calls you in (unless that commander's Call me for is None), not only the battles the game judges important.");
        AlertOnShipHits = file.Bind("Missile war", "AlertOnShipHits", true,
            "A missile strike that hits our ships always pauses the game and opens a window naming the damaged ships (whatever the damage threshold).");
        LaunchersEvade = file.Bind("Missile strikes", "LaunchersEvade", true,
            "Missile brigades of both sides also move when their site is struck, and 6 to 12 hours after being located. Off: only after firing.");
        EnemyShipsStrikeLaunchers = file.Bind("Missile strikes", "EnemyShipsStrikeLaunchers", true,
            "Enemy ships and submarines fire land-attack missiles at located missile brigades of ours in their reach.");
        EnemyBuysDefences = file.Bind("Missile strikes", "EnemyBuysDefences", true,
            "The enemy buys SAM sites, radars and missile defence for the bases you strike, at your prices and limits.");
        DecisionResults = file.Bind("Campaign", "DecisionResults", true,
            "After you answer a decision paper, a small window says what came of it. Without it the result is only in the message log.");
        BaseFlightCircles = file.Bind("Battles", "BaseFlightCircles", true,
            "Before a battle: aircraft called in from an air base get a symbol, a blue circle (50 nm) and a first course on the map, to be dragged like those of a flight already up.");
        StrikeResults = file.Bind("Missile strikes", "StrikeResults", true,
            "A land-attack strike fired by our ships or submarines, or by you in the Staff window, opens a small window with its result when it lands, unless the campaign opens its own report of it. Strikes on launchers always get the window.");
        DryShipsStop = file.Bind("Commanders", "DryShipsStop", true,
            "Both sides: a ship group with a dry ship stops instead of limping on. An oiler sails to it from the nearest port with fuel, for points, and gives it enough to reach port. The oiler can be found and sunk.");
        FuelWarning = file.Bind("Commanders", "FuelWarning", true,
            "When you order a ship group farther than its fuel lasts, a window says so, with what an oiler will cost.");
        ReturnForFuel = file.Bind("Commanders", "ReturnForFuel", true,
            "Ship groups under your own orders turn for the nearest port that can refuel them while they still have the fuel to get there. Refuelled, they go back to what they were doing. Orders you give them on the way stand. Groups run by a commander already do this.");
        FrontSupportAnytime = file.Bind("Commanders", "FrontSupportAnytime", true,
            "Front support in Air Ops can be given on any front being fought, not only while the Admiralty has an order for it. It gives no reward and runs until recalled.");
        TankerRebase = file.Bind("Commanders", "TankerRebase", true,
            "A rebase to a field beyond the aircraft's reach goes with tankers of ours: they refuel it on the way and return.");
        SafeHighValueAir = file.Bind("Commanders", "SafeHighValueAir", true,
            "Commanders keep maritime patrol, AEW, tanker and transport aircraft out of known enemy air cover (warships' SAMs, fighters, airfields, SAM sites).");
        ShowBaseCounts = file.Bind("Map", "ShowBaseCounts", true,
            "A small badge under each of our bases: aircraft based there (ready) and ships in port.");
        LandMissilesFirst = file.Bind("Map", "LandMissilesFirst", true,
            "A group's strike on land uses missiles that can only hit land first, and those that can also hit ships (Maritime Strike Tomahawk) last. The strike menu says when it would take anti-ship missiles. Both sides alike.");
        WarRoom = file.Bind("Map", "WarRoom", true,
            "While the campaign map is open, show a war room on the second monitor: news of your battles, intelligence reports and both sides' war will. Uses the monitor you chose in the game's own options; without one there, nothing is shown.");
        ShowIntentsOnMap = file.Bind("Map", "ShowIntentsOnMap", true,
            "Draw your commanders' active intents on the map: areas, targets (amber to go, grey silenced) and objectives.");
        ShowInterceptOverlay = file.Bind("Map", "ShowInterceptOverlay", true,
            "Draw salvos in flight and the interceptors fired at them on the strategic map.");
        ShowInterceptLabels = file.Bind("Map", "ShowInterceptLabels", true,
            "Label the intercept lines (one label per salvo and defended place, with the rest in its tooltip).");
        LaneChartLand = file.Bind("Map", "LaneChartLand", true,
            "Logistics, Bases: the small chart of a sea lane shows the land around it and the names of the countries.");
        ShowRadarCoverage = file.Bind("Map", "ShowRadarCoverage", false,
            "Outline what our radars cover together, and what the enemy's known bases and warships cover (also a switch in the map's Layers menu).");
        ShowBattleRadar = file.Bind("Battle", "ShowBattleRadar", true,
            "On the battle map, outline what our radars that are on see together, and what identified enemy units could see (also a switch in the battle map's layer list).");
        ShowNoEscape = file.Bind("Battle", "ShowNoEscape", true,
            "On the battle map, show from how near a torpedo can't be outrun: while you aim one, and round each torpedo in the water (also a switch in the battle map's layer list).");
        ShowBattleSonar = file.Bind("Battle", "ShowBattleSonar", true,
            "On the battle map, outline how far our sonars together hear a submarine just below the thermal layer, and how far identified enemy warships could (also a switch in the battle map's layer list).");
        ShowContactAreas = file.Bind("Battle", "ShowContactAreas", true,
            "On the battle map, show the red areas of the deployment map (where the enemy is believed to be) for the first 5 minutes of real time.");
        ShowWeatherOverlay = file.Bind("Map", "ShowWeatherOverlay", true,
            "Shade dangerous weather on the map whenever there is some: gales, storms, typhoons and monsoon surges at sea " +
            "state 7 or more, with what they do (decks closed, no flying, patrol craft in port, speed caps). Cleared when it passes.");
        ShowSatellitePasses = file.Bind("Map", "ShowSatellitePasses", true,
            "Label each of your surface groups at sea with the next enemy satellite pass over it ('Enemy KH-11 pass in 1.2 h', " +
            "'overhead now - you are seen'), from the campaign's satellite orbits, plus a legend line.");
        DragSelect = file.Bind("Battle", "DragSelect", true,
            "Battle map: Shift + left drag selects every unit of ours in the box (or, with none in it, our missiles in flight). Right-click then moves or attacks with all of them, and any of them has a 'Selected group' menu (join formation, radars, cease fire, return to base).");
        AirTorpedoSalvo = file.Bind("Battle", "AirTorpedoSalvo", true,
            "Battle: an aircraft ordered to drop several torpedoes drops them on one pass, instead of one and then coming round again for each.");
        AirTorpedoAim = file.Bind("Battle", "AirTorpedoAim", true,
            "Battle: aircraft of both sides allow for the parachute when they aim a torpedo, so it is dropped far enough ahead of a moving target.");
        SonobuoyPatterns = file.Bind("Battle", "SonobuoyPatterns", true,
            "In a battle: hold Ctrl+Alt and drag a box on the map (or Ctrl+Alt-click one corner, then click the other) to have " +
            "the selected aircraft - or every ASW aircraft of ours in the air - seed it with passive sonobuoys: field (grid), " +
            "barrier line, circle or zig-zag sweep. Shift when picking the pattern adds it to their routes.");
        SkipOpeningDays = file.Bind("Campaign", "SkipOpeningDays", true,
            "A new campaign starts after its first two days: the first strikes and the answers to them are fought while it loads, with a limit on what each " +
            "side can lose, and you begin with a summary of your forces. Off: the war starts at its first hour. Only matters when you start a new campaign.");
        FlawRequired = file.Bind("Campaign", "FlawRequired", true,
            "Your commander must have a flaw: a new campaign goes on past the Officer step only with one. In co-op every guest picks a strength and a flaw " +
            "too, and time stands still until all have. Off: a flaw is your choice. In co-op the host's setting counts.");
        CommanderIntent = file.Bind("Commanders", "CommanderIntent", true,
            "Let you give a commander an intent (objective, aim, acceptable losses, time window) that they carry out.");
    }
}
