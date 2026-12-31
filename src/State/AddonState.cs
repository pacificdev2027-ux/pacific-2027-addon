using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicCampaignMod.Core.State;
using Newtonsoft.Json;
using Pacific2027.Missiles;

namespace Pacific2027.State;

/// <summary>
/// Everything the add-on keeps per campaign. Saved as one JSON block inside the core's save
/// (see SavePatches), so it travels with the save file and needs no side files.
/// Only plain data here: no core types, so the core's save binder is never involved.
/// </summary>
public sealed class AddonState
{
    public const int CurrentVersion = 1;

    public int Version = CurrentVersion;

    /// <summary>Set once the 2027 data (brigades, batteries, stocks) has been seeded for this campaign.</summary>
    public bool Seeded;
    /// <summary>Set once every idle group of ours has been given a first mission at the campaign's start.</summary>
    public bool InitialOrders;
    /// <summary>Set once national interceptor stocks were restored after the opening outfit drained them (0.5.1 fix).</summary>
    public bool OutfitRefunded;
    /// <summary>Interceptors that DCM 1.0.6's port rehearsals used up have been given back (once).</summary>
    public bool RehearsalRefunded;
    /// <summary>Starting stocks raised since this campaign began have been made good (once).</summary>
    public bool ReservesRaised;
    /// <summary>The missile war of this state began after the campaign did, and its older saves were searched for the original.</summary>
    public bool RestartChecked;
    /// <summary>The second strength you picked in the Staff window (the career screen gives the first). Null until picked.</summary>
    public string SecondStrength;
    /// <summary>Set once the second strength is locked in.</summary>
    public double SecondStrengthHour;

    public List<MissileBrigade> Brigades = new List<MissileBrigade>();
    public List<Battery> Batteries = new List<Battery>();
    /// <summary>Interceptor rounds left per ship (group id + unit index key) for ships whose magazines we track.</summary>
    public Dictionary<string, Dictionary<string, int>> ShipInterceptors = new Dictionary<string, Dictionary<string, int>>();
    public List<MissileSalvo> Salvos = new List<MissileSalvo>();
    public List<InterceptTrack> Tracks = new List<InterceptTrack>();
    public List<CommanderIntent> Intents = new List<CommanderIntent>();
    public List<StrikeReport> Reports = new List<StrikeReport>();

    /// <summary>National missile stock per pool id (what brigades reload from).</summary>
    public Dictionary<string, int> PoolStock = new Dictionary<string, int>();
    /// <summary>The share of the base mod's airfield weapon stocks this campaign's fields were set to (1: not cut yet).</summary>
    public double AirfieldWeaponShare = 1;
    /// <summary>Campaign hour of each AI side's last missile raid.</summary>
    public Dictionary<string, double> LastRaidHour = new Dictionary<string, double>();
    /// <summary>Campaign hour the missile war was seeded (opening barrage window).</summary>
    public double SeededHour;

    /// <summary>National interceptor stocks (InterceptorStockDef.Key -> rounds).</summary>
    public Dictionary<string, double> InterceptorStock = new Dictionary<string, double>();
    /// <summary>Fractional production carried between days (pool id or interceptor stock key -> rounds).</summary>
    public Dictionary<string, double> ProductionCarry = new Dictionary<string, double>();
    public double LastProductionHour;
    /// <summary>Per side: enemy base id -> campaign hour it was last seen (satellite pass or own forces nearby).</summary>
    public Dictionary<string, Dictionary<string, double>> Sightings = new Dictionary<string, Dictionary<string, double>>();
    public Dictionary<string, double> LastSatelliteHour = new Dictionary<string, double>();
    public double LastIntsumHour;

    /// <summary>Production level 0..10 per line ("pool:id" or "int:side|nation|ammo"); 5 = the campaign's normal rate.</summary>
    public Dictionary<string, int> ProductionLevel = new Dictionary<string, int>();
    /// <summary>Level changes in the pipeline: line -> (new level, campaign hour it takes effect).</summary>
    public Dictionary<string, PendingLevel> PendingLevels = new Dictionary<string, PendingLevel>();
    /// <summary>Emergency buys: line -> list of campaign hours bought (for the doubling price).</summary>
    public Dictionary<string, List<double>> EmergencyBuys = new Dictionary<string, List<double>>();
    /// <summary>Deliveries due: line -> list of (rounds, hour due).</summary>
    public List<Delivery> Deliveries = new List<Delivery>();
    /// <summary>Rounds used per line per campaign day (last 14 days), for days-of-cover.</summary>
    public Dictionary<string, Dictionary<int, int>> Usage = new Dictionary<string, Dictionary<int, int>>();
    public double UpkeepOwed;
    /// <summary>Strike / intercept tallies since the last intelligence summary, per side.</summary>
    public Dictionary<string, List<string>> IntsumNotes = new Dictionary<string, List<string>>();

    /// <summary>Fighter pairs sent up over our commanders' patrol aircraft, to stand down when the patrol is over.</summary>
    public List<PatrolCap> PatrolCaps = new List<PatrolCap>();

    /// <summary>AI sides' replacement aircraft, by "side|type".</summary>
    public Dictionary<string, AircraftReserve> AircraftReserves = new Dictionary<string, AircraftReserve>();
    /// <summary>Campaign hour an AI side's carrier (by hull id) last took replacement aircraft aboard.</summary>
    public Dictionary<int, double> WingRefills = new Dictionary<int, double>();
    /// <summary>Air assaults ordered or under way.</summary>
    public List<AirAssaultOp> AirAssaults = new List<AirAssaultOp>();
    /// <summary>Ships' missiles in flight at enemy launchers: the core's salvo id -> the brigade and the site aimed at.</summary>
    public Dictionary<int, LauncherShot> LauncherShots = new Dictionary<int, LauncherShot>();

    /// <summary>What the computer's sides have saved for base defences, by side.</summary>
    public Dictionary<string, DefencePurse> DefencePurses = new Dictionary<string, DefencePurse>();

    /// <summary>Campaign hour an enemy ship group (by id) last fired at launchers of ours.</summary>
    public Dictionary<int, double> LauncherRaids = new Dictionary<int, double>();
    /// <summary>Ship groups (by id) sent home for fuel: 1 = when low, 2 = when dry. Forgotten once refuelled.</summary>
    public Dictionary<int, int> FuelReturns = new Dictionary<int, int>();
    /// <summary>What those groups (by id) were doing: they take it up again once refuelled.</summary>
    public Dictionary<int, FuelResume> FuelResumes = new Dictionary<int, FuelResume>();
    /// <summary>Ship groups out of fuel, waiting for an oiler.</summary>
    public List<FuelRescueOp> FuelRescues = new List<FuelRescueOp>();
    /// <summary>Oilers (by group id) on their way back from one.</summary>
    public List<int> OilersHome = new List<int>();
    /// <summary>Groups and flights of ours (by id) told to track or engage one enemy group.</summary>
    public Dictionary<int, ChaseOrder> Chases = new Dictionary<int, ChaseOrder>();
    /// <summary>Rebases that tankers of ours refuel on the way.</summary>
    public List<TankerFerry> Ferries = new List<TankerFerry>();

    /// <summary>Campaign hour the opening days, played before the player got the campaign, ended (0: they were not).</summary>
    public double OpeningEnded;
    /// <summary>Side -> what it lost in the opening days, in words.</summary>
    public Dictionary<string, string> OpeningLosses = new Dictionary<string, string>();
    /// <summary>Aircraft lost in the opening days by airfield, per side.</summary>
    public Dictionary<string, string> OpeningAirLosses = new Dictionary<string, string>();
    /// <summary>For the log: how the losses of the opening days came out.</summary>
    [JsonIgnore] public string OpeningText = "";

    /// <summary>Co-op: ships lent to another command than their nation's (ship id -> command).</summary>
    public Dictionary<int, string> CoopLent = new Dictionary<int, string>();

    /// <summary>Co-op: which share of the commands each player has (player number, 0 is the host -> share).</summary>
    public Dictionary<int, int> CoopSeats = new Dictionary<int, int>();

    /// <summary>Co-op: the guests' commanders (player number -> strength|flaw).</summary>
    public Dictionary<int, string> CoopOfficers = new Dictionary<int, string>();

    /// <summary>Co-op: the side's points by command. They add up to the side's points.</summary>
    public Dictionary<string, int> CoopPurses = new Dictionary<string, int>();

    public int NextId = 1;

    public int NewId() => NextId++;

    // ---- association with the live core state ----

    private static readonly ConditionalWeakTable<CampaignState, AddonState> Table = new ConditionalWeakTable<CampaignState, AddonState>();

    internal static AddonState For(CampaignState state)
    {
        if (state == null) return null;
        if (Table.TryGetValue(state, out var known)) return known;
        var addon = SaveRecovery.Missing(state);
        Attach(state, addon);
        return addon;
    }

    internal static void Attach(CampaignState state, AddonState addon)
    {
        if (state == null || addon == null) return;
        MissileBrigade.NameApart(addon.Brigades);
        Table.Remove(state);
        Table.Add(state, addon);
    }

    internal static bool TryGet(CampaignState state, out AddonState addon)
    {
        addon = null;
        return state != null && Table.TryGetValue(state, out addon);
    }

    internal static readonly JsonSerializerSettings Json = new JsonSerializerSettings
    {
        TypeNameHandling = TypeNameHandling.None,
        NullValueHandling = NullValueHandling.Ignore,
        MissingMemberHandling = MissingMemberHandling.Ignore,
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Formatting = Formatting.None,
    };

    internal string ToJson() => JsonConvert.SerializeObject(this, Json);

    internal static AddonState FromJson(string json)
    {
        var s = JsonConvert.DeserializeObject<AddonState>(json, Json) ?? new AddonState();
        if (s.Version > CurrentVersion)
            throw new InvalidOperationException($"save was written by a newer add-on (state version {s.Version}, this build reads {CurrentVersion})");
        s.Version = CurrentVersion;
        return s;
    }
}

public sealed class AirAssaultOp
{
    public int GroupId;
    public string BaseId, SideId;
    /// <summary>Where the course that brings the group there ends (another course calls the assault off).</summary>
    public double Lat, Lon;
    public int Battalions;
    /// <summary>Campaign hours: the fight is settled, the aircraft are back. 0 = still sailing.</summary>
    public double SettleHour, BackHour;
    public bool Settled;
    public List<AirAssaultLift> Aircraft = new List<AirAssaultLift>();
}

public sealed class TankerFerry
{
    public string Side, Callsign, ToId;
    public int PendingId, FlightId;
    public List<TankerMeet> Meets = new List<TankerMeet>();
}

public sealed class TankerMeet
{
    public double Lat, Lon, FromStartNm;
    public int PendingId, FlightId;
    public string Callsign;
    public bool Done;
}

/// <summary>The orders a ship group had when it turned for port to refuel.</summary>
public sealed class FuelResume
{
    public string PortId;
    /// <summary>The mission's kind by name; null = it had none (a plain course, or holding where it was).</summary>
    public string Kind;
    public double Lat, Lon, AreaNm;
    public int TargetId;
    public string BaseId, SegmentId, CellId;
    public List<FuelPoint> Area;
    /// <summary>The course it was on, and where it turned.</summary>
    public List<FuelPoint> Course = new List<FuelPoint>();
    public double FromLat, FromLon;
}

/// <summary>A ship group that ran dry and the oiler sent to it.</summary>
public sealed class FuelRescueOp
{
    public int GroupId, OilerId;
    public string SideId, PortId;
    public double NextTry;
    /// <summary>The player was told why no oiler sails.</summary>
    public string Told;
    public FuelResume Orders;
}

/// <summary>One enemy group to track (keep it in sight from outside the fight) or to engage.</summary>
public sealed class ChaseOrder { public int TargetId; public bool Engage, Lost; }

public sealed class FuelPoint { public double Lat, Lon; }

public sealed class LauncherShot { public string BrigadeId; public int Site; }

public sealed class AirAssaultLift
{
    public int HullId;
    public string Type;
    public int Count;
}

public sealed class PatrolCap
{
    public double Lat, Lon;
    /// <summary>When a patrol aircraft last worked under it.</summary>
    public DateTime NeededAt;
    /// <summary>The commander's search it flies with (AirMissionTask.Id); 0 = any near it.</summary>
    public int TaskId;
}
