using System;
using System.Runtime.CompilerServices;
using Rats.Rigging;

namespace Pacific2027;

/// <summary>
/// Optional start through R.A.T.S. Rigging (the shared library of the R.A.T.S. mods). It honours the Mod Manager
/// tick, adds an "Enable mod" master switch, and gives the settings an in-game "Pacific 2027" tab in Options.
/// Only touched when SeaPowerRigging is loaded, so the add-on still runs without it.
/// </summary>
internal static class RiggingBridge
{
    internal const string Assembly = "SeaPowerRigging";

    internal sealed class Host : RigHost { }

    /// <summary>Starts the add-on through Rigging. Returns false if Rigging could not be used (the caller then starts it alone).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool TryStart(Action install)
    {
        try
        {
            var mod = RigMod.Create(new RigInfo(Plugin.Id, Plugin.Name, Plugin.Version, Plugin.Name, typeof(Plugin).Assembly));
            mod.Start<Host>(Settings.Bind, () => mod.Options.Declare("Pacific 2027", Rows), install);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("R.A.T.S. Rigging could not start the add-on, starting it alone: " + ex.Message);
            return false;
        }
    }

    private static void Rows(OptionsBuilder o)
    {
        o.Header("Missile strikes");
        o.Note("Strikes on your bases and ships play out in the background; defenders in reach always engage.");
        o.Slider("Alert at damage", "Only strikes doing at least this much damage raise an alert (1 per aircraft lost on the ground, " +
                 "5 per runway or port hit, 10 per ship sunk, 3 per battery knocked out).",
            Settings.AlertDamagePoints, 0f, 100f, 5f, v => v <= 0 ? "every hit" : $"{v:0} points");
        o.Check("Stop fast-forward on an alert", Settings.PauseOnAlert, "Off: the alert is only posted to your messages.");
        o.Check("Enemy missile strikes", Settings.EnemyMissileStrikes, "Off: the enemy's brigades hold fire (for testing).");
        o.Check("Our counter-battery fire", Settings.PlayerCounterBattery, "Your staff fires at enemy launchers that give themselves away.");
        o.Header("Map");
        o.Check("Land strikes: keep anti-ship missiles for last", Settings.LandMissilesFirst, "Missiles that can also hit ships (Maritime Strike Tomahawk) are fired at land only when the ordinary land-attack missiles are used up. Both sides alike.");
        o.Check("War room on the second monitor", Settings.WarRoom, "While the campaign map is open: news, intelligence, war will and a table of your fleets. Uses the second monitor chosen in the game's own options.");
        o.Check("Salvos and interceptors", Settings.ShowInterceptOverlay, "Missile flights and the interceptors fired at them.");
        o.Check("Intercept labels", Settings.ShowInterceptLabels, "One label per defended place and interceptor type.");
        o.Check("Missile brigades and batteries", Settings.ShowMissileUnits, "Yours, and the enemy's once located.");
        o.Check("No giant deck crews", Settings.DeckCrewScale, "Battle: the Deck Crew mod sometimes measures a ship many times too big and gives her a giant helicopter crew; this puts the scale right.");
        o.Check("Free the Sōryū's noisemakers", Settings.SoryuDecoyRelease, "Battle: the JMSDF Fleet mod holds the Sōryū's noisemakers when its code fails to start; this lifts the hold.");
        o.Check("Settle landings on tiny islands", Settings.LandlessAssault, "Battle: islands too small for the land map (Mischief, Subi, Fiery Cross, Taiping) are taken by an abstract fight ashore after the battle, instead of the landing never getting ashore.");
        o.Check("Token garrison on empty islands", Settings.TokenGarrison, "Landings: an island taken with nobody ashore is held by 1 battalion; the rest stay aboard and can invade again at once (no 3-day consolidation).");
        o.Check("Hide empty loadouts", Settings.HideEmptyLoadouts, "Air Ops: loadouts that carry nothing (Strike ERAM, Strike Barracuda) are not offered.");
        o.Check("Clear loadout names", Settings.LoadoutCardNames, "Loadouts are named by job, main weapon and extra fuel: \"Strike · 4× JASSM-ER · extra fuel\". Off: the mods' own names.");
        o.Check("Land Attack loadouts can strike bases", Settings.StrikeLoadoutNames, "Air Ops: loadouts named Land Attack or Strike (the B-2's JASSM) can be given Strike a base.");
        o.Check("Restock carrier air wings in port", Settings.WingRestock, "Orders replacements for a carrier's lost aircraft for points, in any port of ours; you pick which and how many, at the price of new ones, and they land aboard a few a day: a list in the carrier's air ops window and on the port's Supply tab.");
        o.Check("Order supply from the Stocks tab", Settings.StocksOrders, "Base screen: caps, Send airlift and Rush a delivery on the Stocks tab.");
        o.Check("AEW and patrol plane reach", Settings.ShowSensorRings, "A ring around each of our early-warning, patrol and recon flights for how far it sees.");
        o.Check("Enemy launcher ranges", Settings.ShowLauncherRanges, "A ring around each located enemy missile brigade showing how far its missiles reach.");
        o.Check("Enemy launch areas", Settings.ShowLaunchAreas, "The enemy's missile launch areas and how far their missiles reach from them (large rings).");
        o.Check("Double-click selects the leader", Settings.DoubleClickLeader, "Battle map: double-clicking any unit of a formation selects its leader.");
        o.Check("Click selects the leader", Settings.ClickSelectsLeader, "Battle map: clicking any unit of a formation selects its leader (Ctrl+click selects the unit itself).");
        o.Check("Fighters in flights of four", Settings.FlightsOfFour, "Air Ops: readying or launching more than four fighters makes several flights of four or fewer (10 -> 4, 3, 3).");
        o.Check("Patrol aircraft only fly under a CAP", Settings.PatrolsUnderCap, "P-3s, P-8s, AEW and ELINT aircraft go up only where one of our CAPs is within 100 nm; patrols bring their own CAP.");
        o.Check("Aircraft always dodge missiles", Settings.DodgeOverridesCourse, "Battle: an aircraft on a manual course drops it and evades when a missile is inbound at it.");
        o.Check("Aircraft dodge harder and sooner", Settings.HarderDodge, "Battle: a missile inbound at one of our aircraft lifts a speed you set for it; it dodges sooner, at full speed and diving.");
        o.Check("Dodge even while guiding a missile", Settings.DodgeWhileGuiding, "Battle: our aircraft dodge early even while guiding a missile of their own, which may then lose its target.");
        o.Check("Airfields launch only what they can fuel", Settings.FieldFuel, "Battle: an airfield launches no more aircraft than the jet fuel in its stock can fill, on both sides.");
        o.Check("Hide loadouts with none left", Settings.HideSpentLoadouts, "Battle: the flight-deck launch list leaves out loadouts showing (0).");
        o.Check("Fighters spread their missiles", Settings.SpreadShots, "Battle: our aircraft leave an enemy aircraft alone while two of our missiles are already on their way to it. Attacks you order are not held back.");
        o.Check("Hold fire for sure shots", Settings.HoldForSureShots, "Battle: our ships and aircraft firing on their own at an aircraft wait until it can hardly outrun the missile. Shots you order are not held back.");
        o.Check("Missiles fired at a last known place find their ship", Settings.DatumShots, "Battle: Missiles that keep to the target they were given (YJ-12, YJ-18, YJ-21, LRASM, NSM...) get the enemy ship tracked nearest to where they were fired. Off: they fly to an empty spot and vanish. Makes enemy missile raids more dangerous.");
        o.Check("The enemy fights by the same rules", Settings.SameRulesForAll, "Battle: sure shots, spread missiles, not waiting on a fighter that can't shoot, missile pairs, harder dodges, strikers shooting aircraft and four defence fighters up per airfield also count for the enemy and AI-run allies. Off: only for our own units.");
        o.Check("Large aircraft join their formation", Settings.JoinFast, "Battle: a P-8, tanker or bomber whose formation is behind it keeps enough speed to turn round and join.");
        o.Check("No late radio calls", Settings.FreshRadio, "Battle: a spoken call such as Fox 3 that has waited too long is dropped instead of played late. Warnings are spoken first, and not repeated while one is waiting.");
        o.Check("Two missiles at stealth aircraft", Settings.PairsAtStealth, "Battle: ships and ground launchers firing on their own at a stealth aircraft fire two missiles. Not for your ships whose anti-air salvo is set to One.");
        o.Check("Stealth fighters stand off", Settings.StealthStandOff, "Battle: stealth fighters fire from far off, turn away instead of closing in, and keep clear of air defence ships. Yours only while they attack on their own with no waypoint set.");
        o.Check("Enemy fighters contest the air near ships", Settings.AirDefenceReach, "Anti-ballistic missiles (SM-3) no longer count as air defence, and enemy fighters leave aircraft alone only within 80 nm of a warship.");
        o.Check("Ships fire at unaimed missiles", Settings.UnaimedMissiles, "Battle: ships on Weapons Tight also shoot at an anti-ship missile that has no target yet but comes close to them, and at one aimed at a ship of theirs within 10 nm.");
        o.Check("Dodging ships keep off land", Settings.DodgeKeepsOffLand, "Battle: a ship or submarine run by the AI that dodges a torpedo turns away from land and shallow water. Both sides.");
        o.Check("Mended masts stay down", Settings.MastsStayDown, "Battle: repairing a submarine's periscope or other mast no longer switches it on by itself.");
        o.Slider("Noise of damage", "Battle: how much louder a submarine is with all her hull strength gone. Less damage counts in proportion: at 20 dB, 25 % damage is 5 dB. Both sides.",
            Settings.DamageNoiseDb, 0f, 40f, 5f, v => v <= 0 ? "none" : $"{v:0} dB");
        o.Check("Enemy damage unknown until the end", Settings.DamageUnknown, "Battle: the list of losses you can open while the battle runs does not show which enemy ships are damaged.");
        o.Check("Enemy: no chasing deep into our side", Settings.EnemyChaseLimit, "Battle: enemy fighters let aircraft go that are nearer to our airfields than to theirs, unless they guard something there.");
        o.Check("Fighters fire missile pairs", Settings.FighterPairs, "Battle: our aircraft engaging an air target on their own fire two missiles instead of one.");
        o.Check("Don't wait on a fighter that can't shoot", Settings.ShooterInRange, "Battle: aircraft with a target in range don't leave it to a closer fighter that is out of range, facing away or dodging, and keep an attack they have begun.");
        o.Check("Fighters keep targets in the firing arc", Settings.NoseOnTarget, "Battle: an aircraft in missile range of a crossing target no longer leads it so far that its launcher can never fire.");
        o.Check("Fighters say why they hold fire", Settings.HoldingFireReason, "Battle: a fighter in range of its target that has not fired for 15 seconds says what it is waiting for.");
        o.Check("Water depth at waypoints", Settings.WaypointDepth, "Battle: the label of a submarine's or ship's waypoint also shows how deep the water is there.");
        o.Check("Hotkeys in the menus", Settings.MenuHotkeys, "Battle: the right-click menus show the key of each command that has one.");
        o.Check("Hints on the battle map", Settings.MapHints, "Battle: rest the mouse on a radar or sonar circle to see whose it is; a ? by the drawing tools lists the add-on's shortcuts.");
        o.Check("Warn before auto-resolving a carrier", Settings.WarnCarrierAutoResolve, "Auto-resolve asks for a second click when one of your carriers is in the battle.");
        o.Check("Fall back even while guiding", Settings.FallBackWhileGuiding, "Battle: an aircraft guiding a missile obeys a move away from its target, or Return to Base, at once. Its missile flies on by itself and may miss.");
        o.Check("Show small islands", Settings.IslandMarks, "Battle map: Taiping, the Spratly reefs and other small islands stay visible as a dot of land when zoomed out.");
        o.Check("Mark lost missiles", Settings.LostMissileMarks, "Battle map: a red cross where your anti-ship and cruise missiles were lost short of their target, for ten minutes.");
        o.Slider("Cloud steadiness", "Battle: less shimmer in the Euromod pack's clouds when they move past fast, for fewer frames per second. Works at the game's High quality.",
            Settings.CloudPoints, 256f, 1024f, 128f, v => v <= 256 ? "as that mod has it" : $"{v / 256:0.#} times as fine");
        o.Check("Sea life", Settings.SeaLife, "Battle: dolphins, orcas, sperm whales, sharks and schools of fish. Large schools and pods give false sonar contacts, to both sides. From the next battle.");
        o.Check("Seabirds", Settings.Seabirds, "Battle: gulls and frigatebirds over ships, fishing boats and coasts. Only to look at.");
        o.Check("Weapon bays close", Settings.BaysClose, "Battle: weapon bays of aircraft shut six seconds after the last shot. The game leaves them open while an attack is pending.");
        o.Check("Move orders come first", Settings.MoveOrdersHold, "Battle: an aircraft you send somewhere does not turn off to attack aircraft that are not ahead of it until it gets there. It still dodges. Ordering an attack, or Weapons Free after the move, ends that.");
        o.Check("Cease fire holds", Settings.CeaseFireHolds, "Battle: an aircraft told to cease fire leaves the known air contacts alone until you order an attack, set Weapons Free, or it is fired at.");
        o.Check("Fighters defend bases from missiles", Settings.FightersGuardBases, "Battle: fighters on Weapons Free also take on missiles aimed at friendly bases and batteries, not only those aimed at ships. Anti-ship missiles at ships: untick the standing order 'Fighters do not engage anti-ship missiles' (Shift+O).");
        o.Check("Coastal batteries mind the hills", Settings.HillsInTheWay, "Battle: a coastal anti-ship battery does not fire into high ground between it and the ship.");
        o.Check("Strike-loaded fighters shoot aircraft", Settings.StrikersShootAircraft, "Battle: our fighters carrying ground-attack weapons still shoot enemy AEW, bombers, patrol and strike aircraft in range on their own.");
        o.Check("Wingmen break off to identify", Settings.IdentifyBreaksFormation, "Battle: a plane in formation ordered to identify a contact breaks off to do it, then rejoins.");
        o.Check("Return button in the formation manager", Settings.FormationReturnButton, "Battle: a Return button beside each formation's dropdown sends every member back to its station.");
        o.Check("Formation manager follows the map", Settings.FormationManagerFollows, "Battle: clicking a unit on the map scrolls the formation manager to its row.");
        o.Check("Click a unit row to select it", Settings.ManagerRowSelects, "Battle: a single click on a unit row in the formation manager selects that unit.");
        o.Check("Right-click own units for their menu", Settings.RightClickOwnUnit, "Battle: right-clicking one of your units opens its menu even while its leader is selected.");
        o.Check("ASW Screen ship command", Settings.AswScreen, "Battle: a ship's menu offers ASW Screen: its helicopters lay a sonobuoy grid ahead of the group, off land.");
        o.Check("Launch CAP deck command", Settings.LaunchCap, "Battle: a carrier's or airfield's menu offers Launch CAP: 4 fighters, AEW/recon and SEAD if available, radars on, 20,000 ft.");
        o.Check("Enemy: no chasing recon over our fleet", Settings.EnemyInterceptSense, "Enemy fighters stop chasing our recon and patrol planes over our ships.");
        o.Check("Enemy: ships avoid our airfields", Settings.EnemyShipsAirSense, "Enemy surface groups stop chasing into the waters off our airfields without fighters over them.");
        o.Check("Enemy: offensives and landings come", Settings.EnemyOffensives, "Your losses no longer put off the enemy's carrier groups and landings for ever. Harder.");
        o.Check("Enemy: destroyer groups return", Settings.EnemyDestroyerGroups, "About every 2 days one enemy restock and one group at sea is a destroyer or cruiser group. Harder.");
        o.Check("Enemy: fighters in submarine fights", Settings.SubmarineFightFighters, "When your aircraft hunt a hidden submarine near enemy airfields, up to 4 enemy fighters come for them. Harder.");
        o.Check("Enemy: ships stay under fighters", Settings.EnemyShipCover, "Enemy surface groups go home to a near port of their own and get 4 fighters over them within reach of your airfields. Harder.");
        o.Check("Enemy: fighters come to battles", Settings.DistantFighters, "When your aircraft are in a battle, 4 to 8 enemy fighters come from airfields up to 400 nm away if none would come otherwise. Harder.");
        o.Check("Place aircraft called from bases", Settings.BaseFlightCircles, "Before a battle: aircraft you call from a base get a blue circle on the map and can be dragged inside it.");
        o.Check("Results of your decisions", Settings.DecisionResults, "After you answer a decision paper, a window says what came of it.");
        o.Check("Enemy: escorted raids only", Settings.EnemyRaidEscorts, "Enemy anti-ship raids wait for an escort; blind raids become scouts.");
        o.Check("Drop sonobuoys over the point", Settings.SonobuoyDropOnPoint, "Battle: our aircraft release each sonobuoy over its drop point, not miles short of it, so patterns keep their spacing.");
        o.Check("Stealth aircraft: wing loads cost stealth", Settings.ExternalLoadsCostStealth, "F-35s and J-20s may carry weapons under the wings, but are then seen on radar like an ordinary fighter (after a restart). Both sides alike.");
        o.Check("Stealth aircraft: bays only", Settings.StealthInternalOnly, "Used when the option above is off: F-35s and J-20s are offered no loadout with weapons under the wings (after a restart). Both sides alike.");
        o.Check("F-35s carry missiles internally", Settings.StealthyF35, "F-35s fly CAP and air-to-air missions with missiles in the bays only, no wing pylons (after a restart).");
        o.Check("Carriers hold limited missiles", Settings.CarrierMissileLimits, "A carrier's JSMs, LRASMs and other scarce missiles are counted and run out. Both sides alike.");
        o.Check("Airfields hold limited weapons", Settings.AirfieldStockLimits, "Airfields store about a third of the weapons, and load JSMs, LRASMs and other scarce missiles only while the national stock lasts. Both sides alike.");
        o.Check("Enemy aircraft run out", Settings.EnemyAircraftLimit, "Enemy losses are replaced from one reserve per type and a small factory output. Off: the base mod's free refills, up to a quarter of a field's strength a day.");
        o.Check("Air assault order", Settings.AirAssault, "Right-click an enemy port or island airfield: MV-22s and transport helicopters fly the group's troops in to take it.");
        o.Check("Allies share interceptors", Settings.ShareInterceptors, "A nation out of SM-3s, SM-6s or PAC-3s draws on the ally with the most left. Its own stock goes first. Both sides alike.");
        o.Check("Commanders settle air fights", Settings.CommandersFightAir, "Fights against aircraft alone are auto-resolved without asking, unless 6 or more come at your warships. The report opens only if you lost something.");
        o.Check("Believable auto-resolved air losses", Settings.BelievableAirLosses, "Wildly lopsided auto-resolved air fights, judged by tier and numbers, are fought again. 1 in 20 stands: luck happens.");
        o.Check("Call me for every fight with our warships", Settings.CallMeForWarships, "Fights with our warship groups call you in instead of being auto-resolved (unless that commander's Call me for is None).");
        o.Check("Pause and pop up when our ships are hit", Settings.AlertOnShipHits, "Any missile strike that damages or sinks our ships pauses the game and opens a window.");
        o.Check("Keep patrol aircraft out of enemy air cover", Settings.SafeHighValueAir, "Commanders don't send P-8s, AEW, tankers or transports into known enemy SAM or fighter cover.");
        o.Check("Launchers move to save themselves", Settings.LaunchersEvade, "Both sides: a missile brigade moves when its site is struck, and 6 to 12 hours after being located. Off: only after firing.");
        o.Check("Enemy ships strike our launchers", Settings.EnemyShipsStrikeLaunchers, "Enemy ships and submarines fire land-attack missiles at located launchers of ours, as yours can at theirs.");
        o.Check("Enemy buys base defences", Settings.EnemyBuysDefences, "The enemy buys SAM sites, radars and missile defence for the bases you strike, at your prices, delivery times and limits.");
        o.Check("Strike results window", Settings.StrikeResults, "A strike fired by our ships or submarines, or by you in the Staff window, opens a small window with its result when it lands, unless the campaign opens its own report. Strikes on launchers always get one.");
        o.Check("Ships return for fuel", Settings.ReturnForFuel, "Ship groups under your own orders turn for port while they still have the fuel to get there, then go back to what they were doing. Orders you give them on the way stand.");
        o.Check("Ships out of fuel stop", Settings.DryShipsStop, "Both sides: they wait for an oiler from the nearest port, which costs points and can be intercepted. Off: they limp on, as in the base mod.");
        o.Check("Fuel warning", Settings.FuelWarning, "A window when an order takes a ship group farther than its fuel lasts.");
        o.Check("Front support without a mission", Settings.FrontSupportAnytime, "Aircraft can be put on any front being fought, not only while the Admiralty has an order for it. They fly each day until you recall them.");
        o.Check("Rebase with tankers", Settings.TankerRebase, "A field beyond the aircraft's reach can be picked when tankers of ours can refuel them on the way. The tankers then return.");
        o.Check("What each base holds", Settings.ShowBaseCounts, "A badge under each of our bases: aircraft based there (ready) and ships in port.");
        o.Check("Intents", Settings.ShowIntentsOnMap, "Your commanders' active intents: areas, targets and objectives.");
        o.Check("Land on the sea lane chart", Settings.LaneChartLand, "Logistics, Bases: the small chart of a sea lane shows coasts and countries.");
        o.Check("Radar coverage", Settings.ShowRadarCoverage, "The edge of what our radars see together (full line aircraft, dashed ships), and in red the enemy's that we know of. Also in the map's Layers menu.");
        o.Check("Dangerous weather", Settings.ShowWeatherOverlay, "Gales, storms, typhoons and monsoon surges (sea state 7+), shaded while they last.");
        o.Check("Enemy satellite passes", Settings.ShowSatellitePasses, "Next enemy satellite pass over each of your surface groups at sea.");
        o.Header("Battle");
        o.Check("Radar coverage in battles", Settings.ShowBattleRadar, "On the battle map: the edge of what our radars that are on see together (full line a fighter flying high, dashed a large ship), and in red the same for enemy units whose type is identified. The enemy's are estimates, off by up to 15% either way. Also in the battle map's layer list.");
        o.Check("Sonar coverage in battles", Settings.ShowBattleSonar, "On the battle map: how far our ships, submarines, dipping helicopters and sonobuoys together hear a submarine 100 m down (green; full line a noisy one, dashed a quiet one), and in orange how far enemy warships whose type is identified could. The enemy's are estimates, off by up to 15% either way. Also in the battle map's layer list.");
        o.Check("Contact areas at battle start", Settings.ShowContactAreas, "On the battle map: the red circles of the deployment map, where the enemy is believed to be, for the first 5 minutes of real time.");
        o.Check("Torpedo no-escape range", Settings.ShowNoEscape, "On the battle map: how near a ship must be for a torpedo to catch it although it turns away at full speed. Shown while you aim a torpedo and as a dotted circle round each one in the water, yours blue, detected enemy ones red (estimates, off by up to 15%). Also in the battle map's layer list.");
        o.Check("Drag select", Settings.DragSelect, "Shift + left drag on the battle map selects every unit of yours in the box; right-click then orders all of them, and their menu's Engage with splits missiles over a box of targets.");
        o.Check("Torpedo salvos from aircraft", Settings.AirTorpedoSalvo, "An aircraft ordered to drop several torpedoes drops them on one pass.");
        o.Check("Torpedo aim allows for the parachute", Settings.AirTorpedoAim, "Aircraft of both sides aim torpedoes further ahead of a moving target, as the parachute slows the fall.");
        o.Check("Sonobuoy patterns", Settings.SonobuoyPatterns, "Ctrl+Alt-drag a box on the battle map: our ASW aircraft lay passive buoys in a field, barrier, circle or zig-zag.");
        o.Header("Commanders");
        o.Check("Commander intent", Settings.CommanderIntent, "The COMMANDER'S INTENT section in the Admiralty Command tab.");
    }
}
