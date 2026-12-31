using System;
using System.Collections.Generic;
using System.Linq;

namespace Pacific2027.State;

/// <summary>A command node's steering as it was before an intent changed it.</summary>
public sealed class SavedSteering
{
    public int NodeId;
    public string Stance;
    public List<string> Priorities;
    public List<double[]> Limit;
    public bool KeepCarrierBack;
    public List<string> WasLocked = new List<string>();
    /// <summary>True when the intent gave this task force a patrol/hunt mission (cleared again at the end).</summary>
    public bool GaveMission;
}

public sealed class PendingLevel
{
    public int Level;
    public double AtHour;
}

public sealed class Delivery
{
    public string Line;
    public int Rounds;
    public double DueHour;
}

/// <summary>A land-based missile brigade (launchers + missile stock) on the strategic map.</summary>
public sealed class MissileBrigade
{
    public string Id;
    public string Name;
    public string Side;
    public string Nation;
    public double Lat, Lon;
    /// <summary>Missile key (see MissileCatalog) -> rounds in stock.</summary>
    public Dictionary<string, int> Stock = new Dictionary<string, int>();
    public int Launchers;
    /// <summary>Campaign hour when the launchers can fire again.</summary>
    public double ReadyAtHour;
    public bool Destroyed;
    /// <summary>Launch area or base the brigade disperses within.</summary>
    public string Home;
    /// <summary>Campaign hour the enemy located it (after a launch), or null while hidden.</summary>
    public double? RevealedHour;
    public double LastFiredHour = double.NegativeInfinity;
    /// <summary>On the road to a new firing site until this hour (cannot fire, cannot be hit where it was).</summary>
    public double MovingUntilHour = double.NegativeInfinity;
    /// <summary>Bumped on every move, so missiles aimed at the old site miss.</summary>
    public int SiteVersion;
    /// <summary>When the brigade has packed up after firing and leaves its site (it can be hit there until then).</summary>
    public double? MoveAtHour;
    /// <summary>Located and not yet moving since this hour: it packs up some hours later.</summary>
    public double? LocatedSince;
    /// <summary>Missiles have come down on its site: it packs up at once.</summary>
    public bool Struck;
    /// <summary>Where and when the other side last had it located, and the site it was on then (kept after it moves).</summary>
    public double? SeenLat, SeenLon, SeenHour;
    public int SeenSite;

    /// <summary>
    /// Gives each brigade of a side a name of its own. They were numbered anew in each launch area, so two could both be "DF-26B brigade 2".
    /// The first keeps its name; the others take the next free numbers. The same list always gives the same names.
    /// </summary>
    internal static void NameApart(List<MissileBrigade> brigades)
    {
        foreach (var side in brigades.Where(b => b.Name != null).GroupBy(b => b.Side))
        {
            var taken = new HashSet<string>(side.Select(b => b.Name));
            var seen = new HashSet<string>();
            foreach (var b in side)
            {
                if (seen.Add(b.Name)) continue;
                string stem = b.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd();
                int n = 2;
                while (!taken.Add($"{stem} {n}")) n++;
                b.Name = $"{stem} {n}";
                seen.Add(b.Name);
            }
        }
    }
}

/// <summary>A SAM or BMD battery at a base (Patriot, THAAD, HQ-9...), with interceptor stock.</summary>
public sealed class Battery
{
    public string Id;
    public string Name;
    public string Side;
    public string Nation;
    public string BaseId;
    public string Unit;
    public double Lat, Lon;
    /// <summary>Interceptor key -> rounds left.</summary>
    public Dictionary<string, int> Rounds = new Dictionary<string, int>();
    public bool Destroyed;
    public double RepairedAtHour;
    /// <summary>The bought SAM site it belongs to (BaseDefender.Id); 0 = none.</summary>
    public int SiteId;
}

/// <summary>Missiles in flight from one launch at one target.</summary>
public sealed class MissileSalvo
{
    public int Id;
    public string Side;
    public string Missile;
    public int Count;
    /// <summary>Missiles still flying (Count minus those intercepted so far).</summary>
    public int Alive;
    public string FromId;
    public string FromName;
    public double FromLat, FromLon;
    /// <summary>"base", "group", "brigade" or "site" (the target of an Admiralty strike order, TargetId "site" + order id).</summary>
    public string TargetKind;
    public string TargetId;
    public string TargetName;
    public double ToLat, ToLon;
    public double LaunchHour;
    public double ArriveHour;
    /// <summary>Set once defenders have fired at it (interception happens once, at the best meeting point).</summary>
    public bool Engaged;
    /// <summary>Strike this salvo belongs to (several salvos at one target at one time make one strike report).</summary>
    public int StrikeId;
    /// <summary>For counter-battery shots ("brigade" targets): the site version aimed at.</summary>
    public int TargetSite;
    /// <summary>Fired by the player in the Missile strike tab: its result opens a window.</summary>
    public bool Ordered;
}

/// <summary>One defender's shots at one salvo, drawn on the map until the salvo is resolved.</summary>
public sealed class InterceptTrack
{
    public int SalvoId;
    public string Side;
    public string ShooterId;
    public string ShooterName;
    public string Interceptor;
    public int Fired;
    public int Kills;
    public double FromLat, FromLon;
    public double MeetLat, MeetLon;
    public double FiredHour;
    public double MeetHour;
    /// <summary>The place being defended (for grouping labels).</summary>
    public string DefendedName;
}

/// <summary>What a computer's side has saved for base defences.</summary>
public sealed class DefencePurse
{
    /// <summary>The campaign day it was last paid.</summary>
    public double Day;
    public double Points;
}

/// <summary>The outcome of one strike (one or more salvos at one target), kept for the strike log.</summary>
public sealed class StrikeReport
{
    public int StrikeId;
    public string Side;
    public string TargetName;
    public double Hour;
    public int Fired;
    public int Intercepted;
    public int Leaked;
    public int DamagePoints;
    public string Summary;
    public bool Alerted;
    /// <summary>Warhead weight that came down: the salvos of one strike add up for a strike order.</summary>
    public double Weight;
    /// <summary>The target was a missile brigade: the campaign itself writes no report of such a strike.</summary>
    public bool Launchers;
}

/// <summary>What the player asked a commander to achieve, and how it is going.</summary>
public sealed class CommanderIntent
{
    public int Id;
    /// <summary>Co-op: the commands of the player who gave it; it uses only their units and points.</summary>
    public string CoopFor;
    /// <summary>The CommandNode id the intent was given to.</summary>
    public int NodeId;
    /// <summary>Other commanders (CommandNode ids) who joined this intent: one plan, carried out by all of them.</summary>
    public List<int> Members = new List<int>();
    /// <summary>Standing air patrols: which stations ("cap,asw,search"; empty = all three) and how far out (nm; 0 = default).</summary>
    public string PatrolKinds;
    public int RangeNm;
    /// <summary>An area order's scope (Areas id): only the bases and groups in or near it take part. Null = all under the commander.</summary>
    public string ScopeAreaId;
    /// <summary>Standing patrols: searches stay inside our fighters' cover (about 100 nm from a base or deck flying CAP).</summary>
    public bool InsideCover;
    /// <summary>Aircraft the order asks for by type ("p-8", "f-35"...): those squadrons fly it first.</summary>
    public string PreferAircraft;
    /// <summary>Alert orders: how many aircraft to keep armed.</summary>
    public int AlertCount;
    /// <summary>ASW stations reach only this far (0 = the patrol range), and only from bases on the coast when set.</summary>
    public int AswRangeNm;
    public bool AswCoastalOnly;
    public IEnumerable<int> Holders() { yield return NodeId; foreach (var m in Members) yield return m; }
    public bool HeldBy(int nodeId) => NodeId == nodeId || Members.Contains(nodeId);
    public string SideId;
    /// <summary>Air sorties handed to subordinates in the current hour (to cap strikes per pass by loss tolerance).</summary>
    public int SortiesThisHour;
    public double SortieHour;
    public int MissilesFired;
    public string CommanderName;
    /// <summary>Strike, Suppress, Deny, Protect.</summary>
    public string Aim;
    /// <summary>"base", "group" or "area".</summary>
    public string ObjectiveKind;
    public string ObjectiveId;
    public string ObjectiveName;
    public double ObjectiveLat, ObjectiveLon;
    public double RadiusNm;
    /// <summary>Low, Moderate, High.</summary>
    public string LossTolerance;
    public double IssuedHour;
    public double DeadlineHour;
    /// <summary>Step-by-step plan in plain words, written by the commander when the intent is accepted.</summary>
    public List<string> Plan = new List<string>();
    public int Phase;
    /// <summary>Active, Done, Failed, Cancelled.</summary>
    public string Status = "Active";
    public List<string> Log = new List<string>();
    public int AircraftLost;
    public int Sorties;
    public double LastActionHour = double.NegativeInfinity;
    public string Note;
    /// <summary>Free text the player typed, kept so the plan can quote it back.</summary>
    public string PlayerWords;

    // ---- area intents ("strike shore batteries in mainland China") ----
    /// <summary>ShoreBatteries, AirDefences, Airfields, Shipping, Launchers (null for a single-place intent).</summary>
    public string TargetClass;
    /// <summary>MainlandChina, StraitCoast, NorthKorea, RussianFarEast, SouthChinaSea, AnyInReach.</summary>
    public string Region;
    /// <summary>Missiles, Air, Both.</summary>
    public string Means = "Both";
    /// <summary>Targets still to be dealt with (base ids, or brigade ids for launchers).</summary>
    public List<string> Targets = new List<string>();
    public List<string> Silenced = new List<string>();
    /// <summary>Target id -> campaign hour it was last struck (missiles or an air raid).</summary>
    public Dictionary<string, double> LastStruck = new Dictionary<string, double>();
    public int TargetsFound;
    public bool IsArea => TargetClass != null;

    // ---- a standing order to fire at launchers as they are spotted ("fire on any DF-26 with 24 to 48 missiles") ----
    /// <summary>Launchers of this missile type only ("DF-26" covers the DF-26B too); null = any.</summary>
    public string LauncherType;
    /// <summary>Missiles per spotted brigade: hold fire below the first, never more than the second. 0 = no standing order.</summary>
    public int SalvoMin, SalvoMax;
    public bool IsHunt => TargetClass == "Launchers" && SalvoMax > 0;

    /// <summary>Missiles to fire at a brigade with this many launchers when this many could arrive in time: four per launcher
    /// within the ordered limits, or none when the least ordered cannot be reached.</summary>
    public int SalvoFor(int launchers, int ready) =>
        SalvoMax <= 0 || ready < Math.Max(1, SalvoMin) ? 0 : Math.Min(ready, Math.Max(SalvoMin, Math.Min(SalvoMax, 4 * launchers)));

    // ---- staff intents: naval, defensive, logistics, production ----
    /// <summary>Area id (Intent.Areas) for naval / defensive / logistics intents.</summary>
    public string AreaId;
    /// <summary>Steering of each node before the intent changed it, restored when it ends.</summary>
    public List<SavedSteering> Saved = new List<SavedSteering>();
    /// <summary>Tallies for the report: airlifts called, priorities raised, enemy groups seen in the area, etc.</summary>
    public Dictionary<string, int> Tally = new Dictionary<string, int>();
    /// <summary>The loss tolerance the player ordered (LossTolerance is what the commander actually applies, after their traits).</summary>
    public string PlayerLosses;
    /// <summary>The commander's remarks on the order (concerns, recommendations, how their character changes it).</summary>
    public List<string> Remarks = new List<string>();
    public int AircraftAtStart;
    public double ClosedHour;
    /// <summary>The after-action report, written when the intent ends.</summary>
    public string Report;
    public bool IsStaff => Aim == "HuntSubs" || Aim == "Intercept" || Aim == "CloseArea" || Aim == "Protect" || Aim == "ProtectBase" || Aim == "AirPatrols" || Aim == "AirPatrolsAll" || Aim == "Withdraw" || Aim == "Alert" || Aim == "Supply" || Aim == "Production";
}
