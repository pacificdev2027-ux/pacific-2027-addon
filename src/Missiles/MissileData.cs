using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Missiles;

/// <summary>A national missile stock and the brigade type that fires it ("strikes.pools").</summary>
public sealed class PoolDef
{
    public string Id, Name, Launcher, Side, Nation, Ammo, Kind;
    public double RangeNm, Evasion, Accuracy = 0.85, Power, ReloadHours = 6;
    public int Stock, RoundsPerLauncher = 1;
    /// <summary>What a war already running gets when this stock is new to it ("joinStock"); a new war starts with the whole stock.</summary>
    public int JoinStock;
    public bool AntiShip, Seeker;
    /// <summary>Set ("limitShips"): ships load the missiles in ShipAmmo only as far as this stock allows.</summary>
    public bool LimitShips;
    public List<string> ShipAmmo = new List<string>();
    /// <summary>The ammunition files aircraft carry this missile as.</summary>
    public List<string> AirAmmo = new List<string>();
    /// <summary>Rounds made per day (production); 0 = from the munitions weekly share.</summary>
    public double PerDay;
    public double PackUpHours = 1, RoadNmPerDay = 200, TargetingMinutes = 30;
    public string Label => string.IsNullOrEmpty(Name) ? Id : Name;
    public bool Ballistic => Kind == "srbm" || Kind == "mrbm" || Kind == "irbm" || Kind == "rocket" || Kind == "glide";
}

/// <summary>What one interceptor type can do ("strikes.interceptors", keyed by ammo prefix).</summary>
public sealed class InterceptorDef
{
    public string Key;
    public Dictionary<string, double> Pk = new Dictionary<string, double>();
    public double RadiusNm, EngageNm, CruiseEngageNm, MidcourseNm;
    public bool PointDefence, BallisticOnly;
    public int Channels;

    public double PkAgainst(string threatClass)
    {
        if (Pk.TryGetValue(threatClass, out var p)) return p;
        if (threatClass == "rocket" && Pk.TryGetValue("srbm", out p)) return p;
        if (threatClass == "highSupersonic" && Pk.TryGetValue("supersonic", out p)) return p * 0.6;
        return 0;
    }
}

/// <summary>A national interceptor stockpile ("strikes.interceptorStocks"): what batteries reload from.</summary>
public sealed class InterceptorStockDef
{
    public string Side, Nation, Ammo, Name;
    public int Stock;
    public double PerDay;
    /// <summary>The starting stock before the campaign's figure was raised: a campaign already running gets the difference once.</summary>
    public int StockWas;
    /// <summary>What one rush order brings at least: a ship's full load.</summary>
    public int Rush;
    /// <summary>Set when ships draw this missile from a national missile stock ("strikes.pools") instead.</summary>
    public string Pool;
    public string Key => Pool != null ? "pool:" + Pool : $"{Side}|{Nation}|{Ammo}";
}

/// <summary>An AI side's replacement aircraft, as shares of the number of each type it started with: one reserve that comes in
/// over ReserveDays, and the factories' output a day. At most WaitingDays' worth waits to join.</summary>
public sealed class EnemyAircraftDef
{
    public double ReserveShare = 0.5, ReserveDays = 20, FactoryShare = 0.002, WaitingDays = 3;

    /// <summary>Moves what is due by <paramref name="now"/> into the aircraft waiting to join.</summary>
    public void Accrue(AircraftReserve r, double now)
    {
        double days = Math.Max(0, now - r.At) / 24;
        r.At = now;
        double reserve = r.Start * ReserveShare / Math.Max(1, ReserveDays), made = r.Start * FactoryShare;
        double room = Math.Max(0, Math.Max(1, (reserve + made) * WaitingDays) - r.Waiting);
        double fromFactory = Math.Min(room, made * days);
        double fromReserve = Math.Min(Math.Min(room - fromFactory, r.Left), reserve * days);
        r.Left -= fromReserve;
        r.Waiting += fromFactory + fromReserve;
    }
}

/// <summary>Replacing a carrier's lost aircraft in port, both sides: the share of an aircraft's price each costs, and how many come aboard a carrier in a day.</summary>
public sealed class CarrierRefillDef
{
    public double PriceShare = 1;
    public int PerDay = 8;

    public int Price(double aircraft) => Math.Max(1, (int)Math.Round(PriceShare * aircraft));

    /// <summary>Days until the next aircraft ordered lands aboard, with so many already on their way to her.</summary>
    public int DaysFor(int onTheirWay) => 1 + onTheirWay / Math.Max(1, PerDay);
}

/// <summary>One AI side's replacements of one aircraft type.</summary>
public sealed class AircraftReserve
{
    /// <summary>The number the side started with.</summary>
    public int Start;
    /// <summary>Still in reserve, and come in but not yet with a squadron.</summary>
    public double Left, Waiting;
    /// <summary>Campaign hour of the last look.</summary>
    public double At;
}

/// <summary>Air assaults: the share of a battalion each aircraft type lifts in one trip, how far and how often they go.</summary>
public sealed class AirAssaultDef
{
    public readonly Dictionary<string, double> Aircraft = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    public double RangeNm, Knots;
    /// <summary>The same for any other transport helicopter.</summary>
    public double Other;
    public int Trips, Most;
}

/// <summary>A carrier's magazine: counted missiles by group, and at most this many ammunition points (0 = the ship's own).</summary>
public sealed class AirDeckDef
{
    public readonly Dictionary<string, int> Stores = new Dictionary<string, int>();
    public double MaxPoints;
}

/// <summary>The 2027 missile war data of one campaign, read from its campaign.json. Null when the campaign has none.</summary>
public sealed class MissileData
{
    public readonly List<InterceptorStockDef> InterceptorStocks = new List<InterceptorStockDef>();
    /// <summary>Per side, the nation whose interceptor stocks its allies may draw on (US for blue, Soviet for red).</summary>
    public readonly Dictionary<string, string> Supplier = new Dictionary<string, string>();
    public double StrikeWeeklyShare = 0.05, LongRangeWeeklyShare = 0.035, InterceptorWeeklyShare = 0.1, LongRangeNm = 500;
    /// <summary>The fewest missiles a rush order brings, but never more than this share of what the war began with (nor less than ten days' output). Both sides.</summary>
    public int RushAtLeast = 8;
    public double RushMostShare = 0.2;
    public double BatteryReloadPerHour = 8, BatteryRepairDays = 10;
    public double SatellitePassHours = 6;
    /// <summary>Full magazine reloads a month a nation buys for batteries whose interceptors have no national stock.</summary>
    public readonly Dictionary<string, double> BoughtReloadsPerMonth = new Dictionary<string, double>();
    public readonly Dictionary<string, PoolDef> Pools = new Dictionary<string, PoolDef>();
    public readonly List<(string Pool, int Count, string Home)> Battalions = new List<(string, int, string)>();
    public readonly Dictionary<string, (string Name, string Side, double Lat, double Lon, double RadiusNm)> Areas =
        new Dictionary<string, (string, string, double, double, double)>();
    /// <summary>Air-launched missiles counted aboard carriers, by ammunition file: the group ("airGroup") they count as.</summary>
    public readonly Dictionary<string, string> AirGroups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>What a carrier's replacement aircraft cost and how fast they come ("strikes.carrierRefill").</summary>
    public CarrierRefillDef CarrierRefill = new CarrierRefillDef();
    /// <summary>How an AI side's lost aircraft are replaced ("strikes.enemyAircraft"); null = the core's free refills.</summary>
    public EnemyAircraftDef EnemyAircraft;
    /// <summary>Which navy carries most of an AI side's landings in an area ("strikes.landingNavies").</summary>
    public readonly List<LandingNavyDef> LandingNavies = new List<LandingNavyDef>();
    /// <summary>Nations with an end to their ships: how many times the catalogue's "limit" of a class may ever come ("strikes.finiteFleets").</summary>
    public readonly Dictionary<string, double> FiniteFleets = new Dictionary<string, double>();
    /// <summary>How many of an aircraft type a country may have ashore ("strikes.aircraftLimits", by country, then unit), as "country|unit".</summary>
    public readonly Dictionary<string, int> AircraftLimits = new Dictionary<string, int>();
    /// <summary>The only helicopter mixes a ship class may carry ("strikes.helicopterMixes", by ship: lines as in airWings).</summary>
    public readonly Dictionary<string, List<Dictionary<string, string>>> HelicopterMixes = new Dictionary<string, List<Dictionary<string, string>>>();
    /// <summary>Ships that change to another class when a running war is loaded ("strikes.replaceUnits").</summary>
    public readonly List<(string From, string To, string Nation)> ReplaceUnits = new List<(string, string, string)>();
    /// <summary>What DCM's battalions are equipped with ("strikes.groundForces", by DCM's battalion id).</summary>
    public readonly List<GroundForceDef> GroundForces = new List<GroundForceDef>();
    /// <summary>Which aircraft fly an air assault, and how ("strikes.airAssault"); null = none in this campaign.</summary>
    public AirAssaultDef AirAssault;
    /// <summary>What a carrier's magazine may hold ("strikes.airDecks", by unit, or "unit named Name" for one ship).</summary>
    public readonly Dictionary<string, AirDeckDef> AirDecks = new Dictionary<string, AirDeckDef>();
    /// <summary>Missiles of each group aboard a carrier that is not listed ("strikes.airDeckDefault").</summary>
    public int AirDeckDefault = 16;
    /// <summary>How much of the base mod's weapon stocks for aircraft an airfield holds ("strikes.airfieldWeaponShare"); 1 = all.</summary>
    public double AirfieldWeaponShare = 1;
    /// <summary>The same for one group ("strikes.airGroups": missiles counted aboard that have no national stock).</summary>
    public readonly Dictionary<string, int> AirGroupDefaults = new Dictionary<string, int>();
    public int AirDeckDefaultFor(string group) => AirGroupDefaults.TryGetValue(group, out var n) ? n : AirDeckDefault;
    public AirDeckDef AirDeckFor(string unit, string name) =>
        AirDecks.TryGetValue(unit + " named " + name, out var d) || AirDecks.TryGetValue(unit, out d) ? d : null;
    public readonly List<InterceptorDef> Interceptors = new List<InterceptorDef>();
    public readonly Dictionary<string, InterceptorDef> TerminalAbm = new Dictionary<string, InterceptorDef>();
    public readonly Dictionary<string, Dictionary<string, int>> BatteryKits = new Dictionary<string, Dictionary<string, int>>();
    /// <summary>Prices of defences the core has no tier for ("p2027DefenceTiers").</summary>
    public readonly Dictionary<string, DefenceTierDef> DefenceTiers = new Dictionary<string, DefenceTierDef>();
    /// <summary>What the computer's side may buy of them ("p2027EnemyDefences"): a share of its bases' daily income, saved up to a limit.</summary>
    public double EnemyDefenceShare, EnemyDefenceMost = 300, EnemyDefenceMemoryDays = 14;
    public int EnemyDefencesPerDay = 2;
    /// <summary>Units for sale that only take part in the missile war, never in a battle.</summary>
    public readonly Dictionary<string, DefenceTierDef> MissileOnlyUnits = new Dictionary<string, DefenceTierDef>();
    public readonly List<(string Name, string Side, string Nation, string Base, List<string> Units)> BatteryForces =
        new List<(string, string, string, string, List<string>)>();
    public readonly Dictionary<string, double> RangeCap = new Dictionary<string, double>();
    /// <summary>Launcher vehicle → the radar vehicles it cannot fire without.</summary>
    internal readonly Dictionary<string, List<string>> LauncherRadars = new Dictionary<string, List<string>>();
    /// <summary>Most a missile's evasion can take off an interceptor's Pk ("strikes.evasionCap").</summary>
    public double EvasionCap = 0.9;
    /// <summary>How far from the target a defender can engage sea-skimming cruise missiles: the radar horizon ("strikes.cruiseHorizonNm").</summary>
    public double CruiseHorizonNm = 25;
    /// <summary>What the decisions in letters count for, times the base mod's figures ("p2027Letters").</summary>
    public double LetterWill = 1, LetterPoints = 1;
    /// <summary>Side → the oiler that sails to a group out of fuel and what it costs ("p2027Oilers").</summary>
    public readonly Dictionary<string, (string Unit, string Nation, int Points)> Oilers = new Dictionary<string, (string, string, int)>();
    public double SupersonicKnots = 700, HighSupersonicKnots = 1984;
    public int RaidDays = 3;

    private static readonly Dictionary<string, MissileData> Cache = new Dictionary<string, MissileData>();

    /// <summary>The data of the campaign file at <paramref name="path"/>, or null if it has no "strikes" section.</summary>
    public static MissileData For(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var d)) return d;
            d = File.Exists(path) ? Parse(JObject.Parse(File.ReadAllText(path))) : null;
            Cache[path] = d;
            return d;
        }
    }

    public static MissileData Parse(JObject root)
    {
        if (!(root["strikes"] is JObject s)) return null;
        var d = new MissileData();
        d.SupersonicKnots = (double?)s["supersonicKnots"] ?? 700;
        d.HighSupersonicKnots = (double?)s["highSupersonicKnots"] ?? 1984;
        d.RaidDays = (int?)s["aiRaidDays"] ?? 3;

        foreach (var p in s["pools"] ?? new JArray())
        {
            var def = new PoolDef
            {
                Id = (string)p["id"], Name = (string)p["name"], Launcher = (string)p["launcher"],
                Side = (string)p["side"], Nation = (string)p["nation"], Ammo = (string)p["ammo"],
                Kind = (string)p["kind"] ?? "cruise", RangeNm = (double?)p["rangeNm"] ?? 0,
                Evasion = (double?)p["evasion"] ?? 0, Accuracy = (double?)p["accuracy"] ?? 0.85,
                Power = (double?)p["power"] ?? 0, ReloadHours = (double?)p["reloadHours"] ?? 6,
                Stock = (int?)p["stock"] ?? 0, JoinStock = (int?)p["joinStock"] ?? (int?)p["stock"] ?? 0, RoundsPerLauncher = Math.Max(1, (int?)p["roundsPerLauncher"] ?? 1),
                AntiShip = (bool?)p["antiShip"] ?? false, Seeker = (bool?)p["seeker"] ?? false,
                PerDay = (double?)p["perDay"] ?? 0, PackUpHours = (double?)p["packUpHours"] ?? 1,
                RoadNmPerDay = (double?)p["roadNmPerDay"] ?? 200, TargetingMinutes = (double?)p["targetingMinutes"] ?? 30,
            };
            def.LimitShips = (bool?)p["limitShips"] ?? false;
            if (p["shipAmmo"] is JArray fits) def.ShipAmmo = fits.Select(x => (string)x).ToList();
            if (def.Id != null) d.Pools[def.Id] = def;
            def.AirAmmo = (p["airAmmo"] ?? new JArray()).Select(x => (string)x).ToList();
            foreach (var a in p["airAmmo"] ?? new JArray()) d.AirGroups[(string)a] = (string)p["airGroup"] ?? def.Label;
        }
        if (s["carrierRefill"] is JObject cr)
            d.CarrierRefill = new CarrierRefillDef { PriceShare = (double?)cr["priceShare"] ?? 1, PerDay = (int?)cr["aircraftPerDay"] ?? 8 };
        if (s["enemyAircraft"] is JObject ea)
            d.EnemyAircraft = new EnemyAircraftDef { ReserveShare = (double?)ea["reserveShare"] ?? 0.5, ReserveDays = (double?)ea["reserveDays"] ?? 20, FactoryShare = (double?)ea["factoryShare"] ?? 0.002, WaitingDays = (double?)ea["waitingDays"] ?? 3 };
        foreach (var n in (s["aircraftLimits"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
            foreach (var u in ((JObject)n.Value).Properties()) d.AircraftLimits[n.Name + "|" + u.Name] = (int)u.Value;
        foreach (var n in (s["helicopterMixes"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
            d.HelicopterMixes[n.Name] = n.Value.OfType<JObject>().Select(m => m.Properties().ToDictionary(x => x.Name, x => (string)x.Value)).ToList();
        foreach (var r in (s["replaceUnits"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>()) d.ReplaceUnits.Add(((string)r["from"], (string)r["to"], (string)r["nation"]));
        foreach (var n in (s["finiteFleets"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>()) d.FiniteFleets[n.Name] = (double)n.Value;
        foreach (var f in (s["groundForces"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
        {
            GroundVehicleDef Vehicle(JToken v) => v == null ? null : new GroundVehicleDef { Choices = v["unit"].Select(u => (string)u).ToList(), Role = (string)v["role"], Count = (int?)v["count"] ?? 1 };
            d.GroundForces.Add(new GroundForceDef { Mix = f.Name, Vehicles = f.Value["vehicles"].Select(Vehicle).ToList(), Support = Vehicle(f.Value["support"]) });
        }
        foreach (var l in (s["landingNavies"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            d.LandingNavies.Add(new LandingNavyDef { South = (double)l["latitudes"][0], North = (double)l["latitudes"][1], West = (double)l["longitudes"][0], East = (double)l["longitudes"][1], Nation = (string)l["nation"], Share = (double?)l["share"] ?? 1,
                BigShip = (string)l["bigShip"]?["unit"], BigShare = (double?)l["bigShip"]?["share"] ?? 0, BigFrom = (int?)l["bigShip"]?["fromBattalions"] ?? 0 });
        if (s["airAssault"] is JObject lift)
        {
            d.AirAssault = new AirAssaultDef { RangeNm = (double?)lift["rangeNm"] ?? 200, Knots = (double?)lift["knots"] ?? 240, Trips = (int?)lift["trips"] ?? 2, Most = (int?)lift["mostBattalions"] ?? 6, Other = (double?)lift["otherTransports"] ?? 0 };
            foreach (var a in (lift["battalionsPerAircraft"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>()) d.AirAssault.Aircraft[a.Name] = (double)a.Value;
        }
        d.AirfieldWeaponShare = Math.Max(0.05, Math.Min(1, (double?)s["airfieldWeaponShare"] ?? 1));
        d.AirDeckDefault = (int?)s["airDeckDefault"] ?? d.AirDeckDefault;
        foreach (var g in (s["airGroups"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
        {
            foreach (var a in g.Value["ammo"] ?? new JArray()) d.AirGroups[(string)a] = g.Name;
            if ((int?)g.Value["default"] is int n) d.AirGroupDefaults[g.Name] = n;
        }
        if (s["airDecks"] is JObject decks)
            foreach (var kv in decks.Properties())
            {
                var deck = new AirDeckDef { MaxPoints = (double?)kv.Value["maxPoints"] ?? 0 };
                foreach (var n in (kv.Value["stores"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>()) deck.Stores[n.Name] = (int)n.Value;
                d.AirDecks[kv.Name] = deck;
            }
        foreach (var b in s["battalions"] ?? new JArray())
            d.Battalions.Add(((string)b["pool"], (int?)b["count"] ?? 1, (string)b["home"]));
        foreach (var a in s["launchAreas"] ?? new JArray())
            d.Areas[(string)a["id"]] = ((string)a["name"], (string)a["side"], (double)a["lat"], (double)a["lon"], (double?)a["radiusNm"] ?? 50);

        var ballisticOnly = new HashSet<string>((root["batteries"]?["ballisticOnly"] as JArray)?.Select(x => (string)x) ?? Enumerable.Empty<string>());
        if (s["interceptors"] is JObject ints)
            foreach (var kv in ints.Properties())
                d.Interceptors.Add(ParseInterceptor(kv.Name, (JObject)kv.Value, ballisticOnly.Contains(kv.Name)));
        // Longest prefix first, so "usn_rim-161d" wins over "usn_rim-161".
        d.Interceptors.Sort((x, y) => y.Key.Length.CompareTo(x.Key.Length));
        if (s["terminalAbm"] is JObject term)
            foreach (var kv in term.Properties())
                d.TerminalAbm[kv.Name] = ParseInterceptor(kv.Name, (JObject)kv.Value, false);
        // Terminal anti-ballistic capability of SAMs listed only there (HQ-9B, S-400's 48N6, PAC-2 GEM-T...): their own
        // ballistic Pk joins the interceptor table; a variant with no entry of its own copies its family's (prefix) entry.
        foreach (var kv in d.TerminalAbm)
        {
            var own = d.Interceptors.FirstOrDefault(i => string.Equals(i.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
            if (own == null)
            {
                var family = d.InterceptorFor(kv.Key);
                own = family == null ? new InterceptorDef { Key = kv.Key } : new InterceptorDef
                {
                    Key = kv.Key, Pk = new Dictionary<string, double>(family.Pk), RadiusNm = family.RadiusNm, EngageNm = family.EngageNm,
                    CruiseEngageNm = family.CruiseEngageNm, MidcourseNm = family.MidcourseNm, PointDefence = family.PointDefence,
                    BallisticOnly = family.BallisticOnly, Channels = family.Channels,
                };
                d.Interceptors.Add(own);
                d.Interceptors.Sort((x, y) => y.Key.Length.CompareTo(x.Key.Length));
            }
            foreach (var pk in kv.Value.Pk)
                if (!own.Pk.ContainsKey(pk.Key)) own.Pk[pk.Key] = pk.Value;
        }
        d.EvasionCap = (double?)s["evasionCap"] ?? 0.9;
        d.CruiseHorizonNm = (double?)s["cruiseHorizonNm"] ?? 25;

        foreach (var st in s["interceptorStocks"] ?? new JArray())
            d.InterceptorStocks.Add(new InterceptorStockDef
            {
                Side = (string)st["side"], Nation = (string)st["nation"], Ammo = (string)st["ammo"], Name = (string)st["name"],
                Stock = (int?)st["stock"] ?? 0, PerDay = (double?)st["perDay"] ?? 0,
                StockWas = (int?)st["stockWas"] ?? 0, Rush = (int?)st["rush"] ?? 0,
            });
        if (s["interceptorSharing"] is JObject sharing)
            foreach (var kv in sharing.Properties())
                if ((string)kv.Value["supplier"] is string sup) d.Supplier[kv.Name] = sup;
        if (s["munitions"] is JObject mun)
        {
            d.StrikeWeeklyShare = (double?)mun["strikeWeeklyShare"] ?? d.StrikeWeeklyShare;
            d.LongRangeWeeklyShare = (double?)mun["longRangeWeeklyShare"] ?? d.LongRangeWeeklyShare;
            d.RushAtLeast = (int?)mun["rushAtLeast"] ?? d.RushAtLeast;
            d.RushMostShare = (double?)mun["rushMostShare"] ?? d.RushMostShare;
            d.InterceptorWeeklyShare = (double?)mun["interceptorWeeklyShare"] ?? d.InterceptorWeeklyShare;
            d.LongRangeNm = (double?)mun["longRangeNm"] ?? d.LongRangeNm;
        }
        if (root["batteries"]?["boughtReloadsPerMonth"] is JObject bought)
            foreach (var kv in bought.Properties()) d.BoughtReloadsPerMonth[kv.Name] = (double)kv.Value;
        if (root["batteries"]?["radars"] is JObject radars)
            foreach (var kv in radars.Properties()) d.LauncherRadars[kv.Name] = kv.Value.Select(x => (string)x).ToList();
        if (root["batteries"]?["rangeNm"] is JObject caps)
            foreach (var kv in caps.Properties()) d.RangeCap[kv.Name] = (double)kv.Value;
        if (root["p2027BatteryKit"] is JObject kits)
            foreach (var kv in kits.Properties())
                d.BatteryKits[kv.Name] = ((JObject)kv.Value).Properties().ToDictionary(x => x.Name, x => (int)x.Value);
        if (root["p2027DefenceTiers"] is JObject tiers)
            foreach (var kv in tiers.Properties())
                d.DefenceTiers[kv.Name] = new DefenceTierDef
                {
                    Points = (int)kv.Value["points"], Days = (double)kv.Value["days"], PerBase = (int?)kv.Value["perBase"] ?? 0, PerSide = (int?)kv.Value["perSide"] ?? 0,
                    Text = (string)kv.Value["text"] ?? "", MissileWarOnly = (bool?)kv.Value["missileWarOnly"] ?? false,
                };
        if (root["p2027Letters"] is JObject letters) { d.LetterWill = (double?)letters["warWill"] ?? 1; d.LetterPoints = (double?)letters["points"] ?? 1; }
        if (root["p2027Oilers"] is JObject oilers)
            foreach (var kv in oilers.Properties()) d.Oilers[kv.Name] = ((string)kv.Value["unit"], (string)kv.Value["nation"], (int?)kv.Value["points"] ?? 0);
        if (root["p2027EnemyDefences"] is JObject enemy)
        {
            d.EnemyDefenceShare = (double?)enemy["incomeShare"] ?? 0;
            d.EnemyDefenceMost = (double?)enemy["mostPoints"] ?? d.EnemyDefenceMost;
            d.EnemyDefenceMemoryDays = (double?)enemy["strikesOfLastDays"] ?? d.EnemyDefenceMemoryDays;
            d.EnemyDefencesPerDay = (int?)enemy["mostPerDay"] ?? d.EnemyDefencesPerDay;
        }
        if (root["ground"]?["defences"] is JObject offers)
            foreach (var o in offers.Properties().SelectMany(n => (JArray)n.Value))
                if ((string)o["tier"] is string tier && d.DefenceTiers.TryGetValue(tier, out var def) && def.MissileWarOnly) d.MissileOnlyUnits[(string)o["unit"]] = def;
        foreach (var f in root["p2027BatteryForces"] ?? new JArray())
            d.BatteryForces.Add(((string)f["name"], (string)f["side"], (string)f["nation"], (string)f["base"],
                (f["units"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>()));
        return d;
    }

    private static InterceptorDef ParseInterceptor(string key, JObject o, bool ballisticOnly)
    {
        var i = new InterceptorDef { Key = key, BallisticOnly = ballisticOnly };
        foreach (var c in new[] { "srbm", "mrbm", "irbm", "glide", "rocket", "subsonic", "supersonic", "highSupersonic" })
            if (o[c] != null) i.Pk[c] = (double)o[c];
        i.RadiusNm = (double?)o["radiusNm"] ?? 0;
        i.EngageNm = (double?)o["engageNm"] ?? (i.RadiusNm >= 50 ? 80 : 15);
        i.CruiseEngageNm = (double?)o["cruiseEngageNm"] ?? 15;
        i.MidcourseNm = (double?)o["midcourseNm"] ?? 0;
        i.PointDefence = (bool?)o["pointDefence"] ?? false;
        i.Channels = (int?)o["channels"] ?? 0;
        return i;
    }

    /// <summary>Rounds of a missile stock made per day: its own "perDay", else the munitions weekly share of its starting stock.</summary>
    public double DailyProduction(PoolDef p) =>
        p.PerDay > 0 ? p.PerDay : p.Stock * (p.RangeNm >= LongRangeNm ? LongRangeWeeklyShare : StrikeWeeklyShare) / 7.0;

    /// <summary>The least a rush order of this missile stock brings; 0 = no more than its ten days' output.</summary>
    public int RushMinimum(PoolDef p) => DailyProduction(p) > 0 ? Math.Min(RushAtLeast, (int)Math.Floor(p.Stock * RushMostShare + 1e-9)) : 0;

    public double DailyProduction(InterceptorStockDef s) => s.PerDay > 0 ? s.PerDay : s.Stock * InterceptorWeeklyShare / 7.0;

    /// <summary>The national stock a battery of <paramref name="nation"/> reloads <paramref name="ammo"/> from: its own nation's, else its side's supplier's.</summary>
    public InterceptorStockDef StockFor(string side, string nation, string ammo)
    {
        InterceptorStockDef Match(string n) => InterceptorStocks
            .Where(x => x.Side == side && x.Nation == n && !string.IsNullOrEmpty(x.Ammo)
                        && (ammo.StartsWith(x.Ammo, StringComparison.OrdinalIgnoreCase) || x.Ammo.StartsWith(ammo, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.Ammo.Length).FirstOrDefault();
        return Match(nation) ?? (Supplier.TryGetValue(side, out var sup) ? Match(sup) : null);
    }

    /// <summary>The national stock a ship loads <paramref name="ammo"/> from: a missile stock that limits ships, else the interceptor stock; null when not limited.</summary>
    /// <summary>
    /// The stock a missile fired by an aircraft or ship comes out of: its own nation's, else (allies fly with American missiles) the side's
    /// largest. Null when it has none, or when ships draw on it as they load ("limitShips"). <paramref name="side"/> null = any.
    /// </summary>
    public PoolDef FiredPool(string side, string nation, string ammo)
    {
        PoolDef best = null;
        foreach (var p in Pools.Values)
        {
            if (p.LimitShips || side != null && p.Side != side) continue;
            if (!p.AirAmmo.Concat(p.ShipAmmo).Contains(ammo, StringComparer.OrdinalIgnoreCase)) continue;
            if (string.Equals(p.Nation, nation, StringComparison.OrdinalIgnoreCase)) return p;
            if (best == null || p.Stock > best.Stock) best = p;
        }
        return best;
    }

    public InterceptorStockDef ShipStockFor(string side, string nation, string ammo)
    {
        var p = Pools.Values.FirstOrDefault(x => x.LimitShips && x.Side == side && x.Nation == nation && x.ShipAmmo.Contains(ammo));
        return p == null ? StockFor(side, nation, ammo)
            : new InterceptorStockDef { Side = p.Side, Nation = p.Nation, Ammo = p.Ammo, Name = p.Label, Stock = p.Stock, PerDay = p.PerDay, Pool = p.Id };
    }

    /// <summary>The interceptor definition for an ammo key (longest matching prefix), or null.</summary>
    public InterceptorDef InterceptorFor(string ammo)
    {
        if (string.IsNullOrEmpty(ammo)) return null;
        foreach (var i in Interceptors)
            if (ammo.StartsWith(i.Key, StringComparison.OrdinalIgnoreCase)) return i;
        return null;
    }

    /// <summary>Threat class used to pick the Pk column: srbm/mrbm/irbm/rocket/glide, or a speed class for cruise missiles.</summary>
    public string ThreatClass(PoolDef pool, double knots)
    {
        if (pool.Ballistic) return pool.Kind;
        if (knots >= HighSupersonicKnots) return "highSupersonic";
        if (knots >= SupersonicKnots) return "supersonic";
        return "subsonic";
    }
}

/// <summary>One battalion's vehicles ("strikes.groundForces").</summary>
public sealed class GroundForceDef { public string Mix; public List<GroundVehicleDef> Vehicles; public GroundVehicleDef Support; }

/// <summary>A vehicle of a battalion: the first choice the game knows is used; the role is what DCM's fights ashore rate.</summary>
public sealed class GroundVehicleDef { public List<string> Choices; public string Role; public int Count; }

/// <summary>An area where one nation of an AI side carries most landings ("strikes.landingNavies").</summary>
public sealed class LandingNavyDef
{
    public double South, North, West, East, Share = 1;
    public string Nation;
    /// <summary>A large ship that takes some of the bigger landings alone ("bigShip": unit, share, fromBattalions).</summary>
    public string BigShip;
    public double BigShare;
    public int BigFrom;
    public bool Covers(double lat, double lon) => lat >= South && lat <= North && lon >= West && lon <= East;
}

/// <summary>What a kind of defence costs, how long it takes and how many a base and a side may have ("p2027DefenceTiers").</summary>
public sealed class DefenceTierDef
{
    public int Points, PerBase, PerSide;
    public double Days;
    public string Text;
    public bool MissileWarOnly;
}
