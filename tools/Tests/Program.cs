using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Pacific2027.Missiles;
using Pacific2027.Intent;
using Pacific2027.Battle;
using CoverageDisc = Pacific2027.Map.CoverageOutline.Disc;

// Usage: Tests <converted campaign.json>
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) failures++; }

var data = MissileData.Parse(JObject.Parse(File.ReadAllText(args[0])));
Check(data != null, "campaign has a strikes section");
Check(data.HelicopterMixes.TryGetValue("usn_lcs_independence", out var lcsMixes) && lcsMixes.Count == 2 && lcsMixes.All(m => m["usn_mh-60r_p2"] == "Default,1" && m.Count == 2), "Independence: two helicopter mixes, one MH-60R in each");
Check(data.LandingNavies.Any(l => l.BigShip == "plan_lhd_type_075" && l.BigShare == 0.5 && l.BigFrom == 6), "Taiwan landings: the Type 075 takes a share of the larger ones");
Check(data.Pools.Count >= 60, $"pools parsed: {data.Pools.Count}");
Check(data.Battalions.Count >= 50, $"battalions parsed: {data.Battalions.Count}");
Check(data.Interceptors.Count >= 70, $"interceptors parsed: {data.Interceptors.Count}");
Check(data.BatteryForces.Count == 72, $"battery forces parsed: {data.BatteryForces.Count}");
var unkitted = data.BatteryForces.SelectMany(b => b.Units).Select(u => u.Split(" named ")[0]).Distinct().Where(u => !data.BatteryKits.ContainsKey(u)).ToList();
Check(unkitted.Count == 0, "every battery unit has an interceptor kit" + (unkitted.Count > 0 ? ": missing " + string.Join(", ", unkitted) : ""));
Check(data.MissileOnlyUnits.ContainsKey("thaad_tel") && data.MissileOnlyUnits.All(u => data.BatteryKits.ContainsKey(u.Key) && u.Value.Points > 0 && u.Value.Days > 0), "defences for the missile war only have a price and interceptors");
Check(data.MissileOnlyUnits["thaad_tel"].PerSide == 4 && data.MissileOnlyUnits["pla_sam_site_hq-19"].PerSide == 4, "THAAD and HQ-19: at most four a side");
Check(new[] { "US", "Japan", "South_Korea", "RoC", "Australia", "Philippines" }.All(n => data.StockFor("blue", n, "thaad") != null), "THAAD: every nation of ours has a stock to load from");
var kitAmmo = data.BatteryKits.SelectMany(k => k.Value.Keys).Distinct().Where(a => data.InterceptorFor(a) == null).ToList();
Check(kitAmmo.Count == 0, "every kit interceptor has a definition" + (kitAmmo.Count > 0 ? ": missing " + string.Join(", ", kitAmmo) : ""));
Check(data.InterceptorFor("usn_rim-161d_blk2a")?.Key == "usn_rim-161d", "longest-prefix match picks usn_rim-161d");

var guam = new Geo(13.44, 144.66);
var base61 = new Geo(29.7, 118.3);
var df26 = data.Pools["df-26"];

Defender Ship(string name, Geo at, Dictionary<string, int> mag, bool atTarget = false) =>
    new Defender { Id = name, Name = name, Side = "blue", At = at, Rounds = mag, IsShip = true, AtSea = true, AtTarget = atTarget, RangeOf = _ => 100 };
Defender Battery(string name, Geo at, Dictionary<string, int> mag) =>
    new Defender { Id = name, Name = name, Side = "blue", At = at, Rounds = mag, AtTarget = true };

// 1. No defenders: everything gets through.
var r = Interception.Resolve(data, df26, 8000, 24, base61, guam, new List<Defender>(), new Random(1));
Check(r.Leaked == 24 && r.Killed == 0 && r.Shots.Count == 0, $"no defenders: 24 leak (got {r.Leaked})");

// 2. DF-26 x24 at Guam: two Burkes with SM-3 under the flight path, THAAD and PAC-3 at Guam.
var mid = Geo.Along(base61, guam, 0.55);
var ddg1 = new Dictionary<string, int> { ["usn_rim-161d"] = 8, ["usn_rim-174"] = 8 };
var ddg2 = new Dictionary<string, int> { ["usn_rim-161d"] = 8 };
var thaad = new Dictionary<string, int> { ["thaad"] = 48 };
var pac3 = new Dictionary<string, int> { ["usn_pac3_mse"] = 48 };
var defenders = new List<Defender> { Ship("DDG-86 Shoup", mid, ddg1), Ship("DDG-88 Preble", new Geo(mid.Lat + 0.5, mid.Lon), ddg2),
    Battery("Guam THAAD", guam, thaad), Battery("Guam Patriot", guam, pac3) };
r = Interception.Resolve(data, df26, 8000, 24, base61, guam, defenders, new Random(7));
Console.WriteLine($"      DF-26 x24 at Guam: {r.Killed} killed, {r.Leaked} leaked; shots: " +
    string.Join("; ", r.Shots.Select(s => $"{s.By.Name} {s.Ammo} {s.Fired} fired/{s.Kills} kills{(s.Midcourse ? " (midcourse)" : "")}")));
Check(r.Killed + r.Leaked == 24, "kills + leaks = fired");
Check(r.Shots.Any(s => s.Midcourse && s.Ammo == "usn_rim-161d"), "SM-3 engages in midcourse from ships near the path");
Check(r.Shots.Any(s => s.Ammo == "thaad"), "THAAD engages at the target");
Check(ddg1["usn_rim-161d"] < 8 && thaad["thaad"] < 48, "rounds are spent from the real magazines");
Check(r.Shots.Sum(s => s.Fired) == (8 - ddg1["usn_rim-161d"]) + (8 - ddg1["usn_rim-174"]) + (8 - ddg2["usn_rim-161d"]) + (48 - thaad["thaad"]) + (48 - pac3["usn_pac3_mse"]),
    "every shot recorded matches a round spent");
Check(r.Killed >= 12, $"a layered defence stops most of a 24-missile salvo (stopped {r.Killed})");

// 3. A ballistic-only interceptor (THAAD) never shoots at cruise missiles.
var cj10 = data.Pools["cj-10"];
var thaadOnly = new Dictionary<string, int> { ["thaad"] = 48 };
r = Interception.Resolve(data, cj10, 500, 12, base61, guam, new List<Defender> { Battery("THAAD", guam, thaadOnly) }, new Random(3));
Check(r.Shots.Count == 0 && thaadOnly["thaad"] == 48, "THAAD holds fire against cruise missiles");

// 4. HQ-9B against Tomahawks: cruise threat, area defence at the target.
var tlam = data.Pools["tomahawk"];
var hq9 = new Dictionary<string, int> { ["pla_hq-9b"] = 32 };
var shanghai = new Geo(31.23, 121.47);
r = Interception.Resolve(data, tlam, 480, 16, guam, shanghai,
    new List<Defender> { new Defender { Id = "hq9", Name = "Shanghai HQ-9B", Side = "red", At = shanghai, Rounds = hq9, AtTarget = true } }, new Random(5));
Console.WriteLine($"      Tomahawk x16 at Shanghai: {r.Killed} killed, {r.Leaked} leaked");
Check(r.Killed > 0 && hq9["pla_hq-9b"] < 32, "HQ-9B engages Tomahawks");

// 5. Empty magazines: no shots.
var empty = new Dictionary<string, int> { ["thaad"] = 0 };
r = Interception.Resolve(data, df26, 8000, 6, base61, guam, new List<Defender> { Battery("dry", guam, empty) }, new Random(9));
Check(r.Leaked == 6 && r.Shots.Count == 0, "a battery with no rounds cannot shoot");

// 6. Hits: accuracy 1 always hits, accuracy 0 never.
Check(Interception.Hits(10, 1.0, 1, new Random(1)) == 10 && Interception.Hits(10, 0.0, 1, new Random(1)) == 0, "hit roll bounds");

// 7. Supply: production rates and which national stock a battery reloads from.
Check(Math.Abs(data.DailyProduction(data.Pools["df-26"]) - 0.3) < 1e-9, "DF-26 production uses its perDay (0.3/day)");
Check(data.RushMinimum(data.Pools["jsm"]) == 8 && data.RushMinimum(data.Pools["df-26"]) == 8 && data.RushMinimum(data.Pools["arrw"]) == 2, "a rush order brings at least 8, or a fifth of a very small stock, on either side");
Check(data.Pools.Values.GroupBy(p => p.Side).Count(g => g.Any(p => data.RushMinimum(p) > data.DailyProduction(p) * 10)) == 2, "both sides have stocks whose rush orders grew");
var noPerDay = data.Pools.Values.FirstOrDefault(p => p.PerDay <= 0 && p.Stock > 0);
Check(noPerDay == null || data.DailyProduction(noPerDay) > 0, "stocks without perDay still produce from the weekly share");
Check(data.InterceptorStocks.Count > 0, $"interceptor stocks parsed: {data.InterceptorStocks.Count}");
Check(data.StockFor("blue", "US", "thaad")?.Name == "THAAD", "a US THAAD battery reloads from the US THAAD stock");
Check(data.StockFor("blue", "Japan", "usn_pac3_mse") != null, "a Japanese Patriot battery finds a PAC-3 stock (own or the US supplier's)");
foreach (var k in new[] { "plan_yj-20", "plan_yj_20", "plan_yj-20_sub" })
    Check(data.ShipStockFor("red", "China", k)?.Key == "pool:yj-20", $"Chinese ships load {k} from the national YJ-20 stock");
Check(data.ShipStockFor("red", "China", "plan_yj-18") == null, "other Chinese anti-ship missiles are not limited");
Check(data.ShipStockFor("blue", "US", "usn_rim-161d")?.Pool == null && data.ShipStockFor("blue", "US", "usn_rim-161d") != null, "US ships still load SM-3s from the interceptor stock");
Check(data.AirGroups["usn_jsm"] == "JSM" && data.AirDeckFor("usn_lhd_wasp", "Wasp").Stores["JSM"] == 32 && data.AirDeckFor("usn_cvn_nimitz_2025", "x").Stores["JSM"] == 48, "carriers have a JSM limit");
Check(data.AirDeckFor("usn_lhd_wasp", "Kaga DDH-184") == data.AirDecks["usn_lhd_wasp named Kaga DDH-184"] && data.AirDeckFor("x", "y") == null, "a named ship has her own limits");
Check(new[] { "usn_cvn_nimitz_2025", "usn_cvn_ford_easr", "usn_cvn_ford" }.All(u => data.AirDeckFor(u, "x").Stores["AIM-260"] == 200 && data.AirDeckFor(u, "x").Stores["AIM-424"] == 40 && data.AirDeckFor(u, "x").Stores["Blackbeard"] == 32)
    && data.AirGroups["usn_ahm-xx_blackbeard"] == "Blackbeard" && data.AirDeckDefaultFor("AIM-260") == 60 && data.AirDeckDefaultFor("JSM") == data.AirDeckDefault, "US carriers have AIM-260, AIM-424 and Blackbeard limits");
var loose = data.AirDecks.SelectMany(d => d.Value.Stores.Keys).Where(k => !data.AirGroups.ContainsValue(k)).Distinct().ToList();
Check(loose.Count == 0, "every carrier limit names a known missile group" + (loose.Count > 0 ? ": " + string.Join(", ", loose) : ""));
Check(data.AirfieldWeaponShare == 0.33, "airfields hold a third of the base mod's weapons");
Check(data.FiredPool("blue", "South_Korea", "usn_jsm")?.Id == "jsm" && data.FiredPool("blue", "Japan", "usn_jsm")?.Id == "jsm-jp" && data.FiredPool("blue", "US", "usn_jsm_land")?.Id == "jsm", "South Korean JSMs come from the American stock, Japanese ones from their own");
Check(data.EnemyAircraft != null && data.EnemyAircraft.ReserveShare == 0.5 && data.EnemyAircraft.FactoryShare == 0.002, "enemy aircraft rules parsed");
{
    // 160 J-20s at the start, all replacements taken every six hours for 30 days: the reserve of 80 and 30 days of factory output, no more.
    var jets = new AircraftReserve { Start = 160, Left = 80, At = 0 };
    int joined = 0, week = 0;
    for (double h = 6; h <= 720; h += 6)
    {
        data.EnemyAircraft.Accrue(jets, h);
        int n = (int)Math.Floor(jets.Waiting);
        jets.Waiting -= n;
        joined += n;
        if (h == 168) week = joined;
    }
    Check(week >= 28 && week <= 31, $"J-20 replacements in the first week: {week}");
    Check(joined >= 87 && joined <= 90 && jets.Left < 0.01, $"J-20 replacements in 30 days: {joined}");
    var idle = new AircraftReserve { Start = 160, Left = 80, At = 0 };
    data.EnemyAircraft.Accrue(idle, 2400);
    Check(idle.Waiting < 14 && idle.Left > 60, "aircraft that wait do not pile up");
}
Check(data.CarrierRefill.Price(60) == 60 && data.CarrierRefill.Price(1) == 1 && data.CarrierRefill.DaysFor(0) == 1 && data.CarrierRefill.DaysFor(7) == 1 && data.CarrierRefill.DaysFor(8) == 2 && data.CarrierRefill.DaysFor(23) == 3, "carrier refills: the full price, 8 aircraft a day");
Check(data.AirAssault != null && data.AirAssault.Aircraft["usmc_mv-22b"] == 0.125 && data.AirAssault.RangeNm == 200 && data.AirAssault.Trips == 2 && data.AirAssault.Other == 0.05, "air assault rules parsed");
Check((int)Math.Floor(12 * data.AirAssault.Aircraft["usmc_mv-22b"] + 4 * data.AirAssault.Aircraft["usmc_ch-53k"] + 0.25) == 2, "a Wasp lifts 2 battalions a trip");
Check(data.Pools["yj-20"].Stock == 115 && data.DailyProduction(data.Pools["yj-20"]) < 1, "the YJ-20 stock is limited and slowly built");
var dry = data.BatteryForces.SelectMany(f => f.Units.Select(u => (f.Side, f.Nation, Unit: u.Split(" named ")[0])))
    .Distinct().Where(b => data.BatteryKits.TryGetValue(b.Unit, out var kit) && kit.Keys.All(a => data.StockFor(b.Side, b.Nation, a) == null))
    .Select(b => $"{b.Nation} {b.Unit}").ToList();
Console.WriteLine("      batteries with no national stock to reload from (they fight with what they start with): " + (dry.Count == 0 ? "none" : string.Join(", ", dry)));

// 8. Orders in plain words.
var places = new List<(string, string)> { ("shanghai", "Shanghai"), ("andersen", "Andersen AFB"), ("zhanjiang", "Zhanjiang"), ("yulin", "Yulin (Sanya)"), ("fuzhou", "Fuzhou") };
var ours = new List<(string, string)> { ("white_beach", "White Beach"), ("chiayi", "Chiayi AB"), ("guam", "Guam") };
ParsedIntent P(string s) { var x = IntentParser.Parse(s, places, ours, "white_beach", "White Beach"); Console.WriteLine($"      \"{s}\"\n        -> {IntentParser.Readback(x)}"); return x; }
var a = P("Strike the shore batteries in mainland China, missiles only, minimise losses, within 48 hours");
Check(a.Kind == "area" && a.TargetClass == "ShoreBatteries" && a.Region == "MainlandChina" && a.Means == "Missiles" && a.Losses == "Low" && a.Hours == 48, "shore batteries in mainland China, missiles only, low losses, 48 h");
a = P("take out the air defences along the Fujian coast whatever it takes");
Check(a.Kind == "area" && a.TargetClass == "AirDefences" && a.Region == "StraitCoast" && a.Losses == "High", "air defences on the strait coast, high losses");
a = P("hunt submarines in the Taiwan Strait for 3 days");
Check(a.Kind == "staff" && a.StaffAim == "HuntSubs" && a.AreaId == "taiwan_strait" && a.Hours == 72, "hunt submarines in the Taiwan Strait, 72 h");
a = P("close the Miyako Strait to the enemy");
Check(a.Kind == "staff" && a.StaffAim == "CloseArea" && a.AreaId == "miyako_strait", "close the Miyako Strait");
a = P("intercept the invasion fleet in the Taiwan Strait");
Check(a.Kind == "staff" && a.StaffAim == "Intercept" && a.AreaId == "taiwan_strait", "intercept the invasion fleet");
a = P("keep Guam supplied");
Check(a.Kind == "staff" && a.StaffAim == "Supply" && a.AreaId == "guam", "keep Guam supplied");
a = P("defend Taiwan");
Check(a.Kind == "staff" && a.StaffAim == "Protect" && a.AreaId == "taiwan", "defend Taiwan");
a = P("keep munitions production up");
Check(a.Kind == "staff" && a.StaffAim == "Production", "production");
a = P("hit the shipping in Zhanjiang");
Check(a.Kind == "place" && a.PlaceId == "zhanjiang" && a.Aim == "Shipping", "shipping at a named port");
a = P("suppress Shanghai then strike it");
Check(a.Kind == "place" && a.PlaceId == "shanghai" && a.Aim == "Suppress", "suppress a named place");
a = P("strike all the airfields in North Korea");
Check(a.Kind == "area" && a.TargetClass == "Airfields" && a.Region == "NorthKorea", "airfields in North Korea");
a = P("hunt down located missile launchers anywhere");
Check(a.Kind == "area" && a.TargetClass == "Launchers" && a.Means == "Missiles", "launchers go to missiles");
IntentParser.LauncherTypes = IntentParser.Families(new[] { "DF-26", "DF-26B", "DF-21D", "Iskander-M" });
a = P("tell our batteries to fire on any DF26 spotted with at least 24 missiles but no more than 48.");
Check(a.Ok && a.Kind == "area" && a.TargetClass == "Launchers" && a.LauncherType == "DF-26" && a.SalvoMin == 24 && a.SalvoMax == 48 && a.Hours == 720, "fire on any DF-26 with 24 to 48 missiles, until further orders");
a = P("fire 24 to 48 missiles at every DF-26B we find for 3 days");
Check(a.LauncherType == "DF-26B" && a.SalvoMin == 24 && a.SalvoMax == 48 && a.Hours == 72, "DF-26B only, 24 to 48 missiles, for 3 days");
a = P("shoot at any DF-21D spotted");
Check(a.LauncherType == "DF-21D" && a.SalvoMin == 8 && a.SalvoMax == 24 && a.Hours == 720, "DF-21D is not read as 21 days");
a = P("strike the Iskander launchers");
Check(a.LauncherType == "Iskander" && a.SalvoMax == 0 && a.Hours == 24, "one type, located now, no standing order");
a = P("tell the fleet to strike the airfields in North Korea");
Check(a.TargetClass == "Airfields", "\"tell\" is not a missile TEL");
var hunts = IntentParser.ParseMany("Fire on any DF-26 spotted, at least 24 missiles, no more than 48", places, ours, null, null);
Check(hunts.Count == 1 && hunts[0].SalvoMin == 24 && hunts[0].SalvoMax == 48, "the same order with commas is one order");
hunts = IntentParser.ParseMany("Fire on any DF-26 spotted with at least 24 missiles, hunt submarines in the Taiwan Strait", places, ours, null, null);
Check(hunts.Count == 2 && hunts[0].SalvoMin == 24 && hunts[1].StaffAim == "HuntSubs", "a second task in the same order is kept");
Check(IntentParser.OfType("DF-26B", "DF-26") && IntentParser.OfType("DF-26", "DF26") && !IntentParser.OfType("DF-26", "DF-26B") && !IntentParser.OfType("DF-260", "DF-26"), "DF-26 covers the DF-26B, not the other way round");
var salvo = new Pacific2027.State.CommanderIntent { TargetClass = "Launchers", SalvoMin = 24, SalvoMax = 48 };
Check(salvo.SalvoFor(12, 23) == 0 && salvo.SalvoFor(12, 30) == 30 && salvo.SalvoFor(12, 200) == 48 && salvo.SalvoFor(8, 200) == 32 && salvo.SalvoFor(2, 200) == 24, "salvo size: never under 24, never over 48, four per launcher between");
a = P("do something");
Check(!a.Ok, "nonsense is refused with a hint");
a = P("hunt submarines");
Check(!a.Ok && a.Problem.Contains("sea area"), "a naval task without an area asks which");

a = P("Defend white beach");
Check(a.Kind == "staff" && a.StaffAim == "ProtectBase" && a.PlaceId == "white_beach", "defend one of our bases by name");
a = P("protect this base whatever it takes");
Check(a.Kind == "staff" && a.StaffAim == "ProtectBase" && a.PlaceId == "white_beach" && a.Losses == "High", "defend this base (the screen's base)");
a = P("defend Chiayi");
Check(a.Kind == "staff" && a.StaffAim == "ProtectBase" && a.PlaceId == "chiayi", "defend a base by its short name");
a = P("defend Taiwan");
Check(a.Kind == "staff" && a.StaffAim == "Protect" && a.AreaId == "taiwan", "defend an area still works");
a = P("keep CAP and ASW patrols up from Chiayi over the Taiwan Strait");
Check(a.Kind == "staff" && a.StaffAim == "AirPatrols" && a.PlaceId == "chiayi" && a.AreaId == "taiwan_strait", "standing patrols from a named base over a sea area");
a = P("standing patrols here");
Check(a.Kind == "staff" && a.StaffAim == "AirPatrols" && a.PlaceId == "white_beach", "standing patrols from this base");
a = P("All air commanders run constant CAP, and ASW within 180 mile range");
Check(a.Kind == "staff" && a.StaffAim == "AirPatrolsAll" && a.PatrolKinds == "cap,asw" && a.RangeNm == 180 && a.Hours == 720, "theatre-wide CAP and ASW out to 180 nm, until further orders");
a = P("every airfield keep fighter CAP up for 48 hours");
Check(a.Kind == "staff" && a.StaffAim == "AirPatrolsAll" && a.PatrolKinds == "cap" && a.Hours == 48, "every airfield CAP for 48 h");
{
    var many = IntentParser.ParseMany("pull back all surface fleets to Jeju, all airbases on alert with constant CAP and RECON, do not extend CAP or Recon beyond fighter coverage",
        places, ours.Concat(new[] { ("jeju", "Jeju") }), "white_beach", "White Beach");
    foreach (var x in many) Console.WriteLine("        part -> " + IntentParser.Readback(x));
    Check(many.Count == 2, "three-part order gives two intents (the third only limits them)");
    Check(many[0].Ok && many[0].StaffAim == "Withdraw" && many[0].PlaceId == "jeju" && many[0].PatrolKinds == "surface", "pull back surface fleets to Jeju");
    Check(many.Count > 1 && many[1].Ok && many[1].StaffAim == "AirPatrolsAll" && many[1].PatrolKinds == "cap,search" && many[1].InsideCover && many[1].Hours == 720, "all air bases on alert: CAP and recon, inside fighter cover, until further orders");
}
{
    var pb = IntentParser.Parse("Pull all surface fleets to the Busam", places, ours.Concat(new[] { ("busan", "Busan") }), "white_beach", "White Beach");
    Console.WriteLine("        -> " + IntentParser.Readback(pb));
    Check(pb.Ok && pb.StaffAim == "Withdraw" && pb.PlaceId == "busan" && pb.PatrolKinds == "surface", "pull all surface fleets to the Busam (typo) -> Busan");
}
{
    var bm = IntentParser.ParseMany("Run constant CAP, keep Heavy Anti Ship Ready, Use P8 for ASW", places, ours, "chiayi", "Chiayi AB");
    foreach (var x in bm) Console.WriteLine("        base part -> " + IntentParser.Readback(x));
    Check(bm.Count == 2 && bm.All(x => x.Ok), "base order: two intents, all understood");
    var pat = bm.FirstOrDefault(x => x.StaffAim == "AirPatrols");
    Check(pat != null && pat.PlaceId == "chiayi" && pat.PatrolKinds == "cap,asw" && pat.PreferAircraft == "p-8" && pat.Hours == 720, "constant CAP + P-8 ASW from this base");
    var al = bm.FirstOrDefault(x => x.StaffAim == "Alert");
    Check(al != null && al.PlaceId == "chiayi" && al.PatrolKinds == "antiship" && al.AlertCount == 8, "heavy anti-ship kept ready on alert");
}
foreach (var said in new[] { "Airbases run cap AND recon, and ASW within 50 nm of themselves",
                             "I want airbases to run CAP or combat air patrol and recon. If they're near water I want them to also run ASW within 50 nm of their shores." })
{
    var ab = IntentParser.ParseMany(said, places, ours, null, null);
    foreach (var x in ab) Console.WriteLine("        all-bases -> " + IntentParser.Readback(x));
    Check(ab.Count == 1 && ab[0].Ok && ab[0].StaffAim == "AirPatrolsAll" && ab[0].PatrolKinds == "cap,asw,search" && ab[0].AswRangeNm == 50 && ab[0].AswCoastalOnly,
          "every air base: CAP and recon, ASW within 50 nm from coastal bases: " + said.Substring(0, 30));
}
{
    var ex = IntentParser.ParseMany("give all my bases orders to run CAP, ASW and Recon within a combat air patrol screen", places, ours, null, null);
    Console.WriteLine("        screen -> " + IntentParser.Readback(ex[0]));
    Check(ex.Count == 1 && ex[0].StaffAim == "AirPatrolsAll" && ex[0].InsideCover && ex[0].PatrolKinds == "cap,asw,search", "every base: CAP, ASW and recon within the CAP screen");
}
a = P("all airbases to run CAP 24/7");
Check(a.Kind == "staff" && a.StaffAim == "AirPatrolsAll" && a.PatrolKinds == "cap" && a.Hours == 720, "all airbases CAP 24/7");
a = P("keep ASW patrols from Chiayi out to 120 nm");
Check(a.Kind == "staff" && a.StaffAim == "AirPatrols" && a.PlaceId == "chiayi" && a.PatrolKinds == "asw" && a.RangeNm == 120, "one base, ASW only, 120 nm");

{   // Whole countries, and only the patrols asked for, at theatre staff (no base of its own).
    var mine = def27Bases(args[0]); ParsedIntent T(string s) { var x = IntentParser.ParseMany(s, places, mine, null, null); Console.WriteLine($"      \"{s}\"\n        -> {x.Count}: {IntentParser.Readback(x[0])}"); return x.Count == 1 ? x[0] : new ParsedIntent(); }
    var j = T("Defend japan with CAP"); Check(j.Ok && j.StaffAim == "AirPatrolsAll" && j.ScopeId == "japan" && j.PatrolKinds == "cap" && !j.AswCoastalOnly && !j.InsideCover, "defend Japan with CAP: CAP from the bases in Japan, nothing else");
    j = T("Defend japan"); Check(j.Ok && j.StaffAim == "Protect" && j.AreaId == "japan", "defend Japan");
    j = T("only CAP over Japan, no ASW or AEW"); Check(j.Ok && j.ScopeId == "japan" && j.PatrolKinds == "cap", "no ASW or AEW is heard as no");
    j = T("Defend Japan with CAP, AEW"); Check(j.Ok && j.ScopeId == "japan" && j.PatrolKinds == "cap,aew", "a comma between patrols is one order");
    j = T("patrols from all air bases in Japan without AEW"); Check(j.Ok && j.ScopeId == "japan" && j.PatrolKinds == "cap,asw,search", "all but AEW");
    j = T("defend Kadena with CAP"); Check(j.Ok && j.StaffAim == "AirPatrols" && j.PlaceId == "kadena" && j.PatrolKinds == "cap", "one base with CAP only");
    j = T("run CAP over the Philippines"); Check(j.Ok && j.ScopeId == "philippines", "the Philippines are a country, not the sea");
    j = T("hunt submarines in the Sea of Japan"); Check(j.Ok && j.StaffAim == "HuntSubs" && j.AreaId == "sea_of_japan", "the Sea of Japan is still a sea");
    j = T("run CAP"); Check(!j.Ok && j.Problem.Contains("Japan"), "CAP without a place asks where");
    foreach (var area in PlaceSet.Pacific.Areas.Where(x => !x.Sea)) { var x = IntentParser.Parse("cover " + area.Words[0] + " with CAP", places, mine); Check(x.Ok && x.PatrolKinds == "cap" && (x.ScopeId == area.Id || x.PlaceId != null), "CAP over " + area.Name + (x.PlaceId != null ? ": read as " + x.PlaceName : "")); }
    var japan = PlaceSet.Pacific.Area("japan").Corners; bool In(double la, double lo) { bool c = false; for (int i = 0, k = japan.Length - 1; i < japan.Length; k = i++) if ((japan[i][0] > la) != (japan[k][0] > la) && lo < (japan[k][1] - japan[i][1]) * (la - japan[i][0]) / (japan[k][0] - japan[i][0]) + japan[i][1]) c = !c; return c; }
    var bases = (Newtonsoft.Json.Linq.JArray)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(args[0]))["bases"];
    var inside = bases.Where(b => In((double)b["lat"], (double)b["lon"])).ToList();
    Check(inside.Count == 20 && inside.All(b => (string)b["nation"] is "Japan" or "US"), "Japan holds its 20 bases and none of its neighbours'");
}
static List<(string, string)> def27Bases(string file) => ((Newtonsoft.Json.Linq.JArray)Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file))["bases"]).Where(b => (string)b["side"] == "blue").Select(b => ((string)b["id"], (string)b["name"])).ToList();

Check(!Pacific2027.Staff.FuelRules.MustTurn(0.5, 4000, 1000) && Pacific2027.Staff.FuelRules.MustTurn(0.42, 4000, 1000), "low on fuel: turns for port while it still reaches it with 10 % left");
Check(Pacific2027.Staff.FuelRules.MustTurn(0.1, 4000, 5) && Pacific2027.Staff.FuelRules.MustTurn(0, 4000, 5) && !Pacific2027.Staff.FuelRules.MustTurn(1, double.PositiveInfinity, 9000), "10 % or dry always turns, a nuclear ship never");

Check(Pacific2027.Staff.FuelRules.MaySail(1, true, 0, 3) && !Pacific2027.Staff.FuelRules.MaySail(1, true, 0.5, 90) && !Pacific2027.Staff.FuelRules.MaySail(0.3, false, 0, 90) && !Pacific2027.Staff.FuelRules.MaySail(1, false, 0, 5) && Pacific2027.Staff.FuelRules.MaySail(1, false, 0, 24), "refuelled ships sail again: not half empty, not badly damaged, a day's wait for weapons at most");

// Sonobuoy patterns (box -> per-aircraft drop points).
{
    bool Inside(Pt p, double w, double h) => p.X >= -1e-6 && p.Y >= -1e-6 && p.X <= w + 1e-6 && p.Y <= h + 1e-6;
    double MinGap(List<Pt> pts) { double m = double.MaxValue; for (int i = 0; i < pts.Count; i++) for (int j = i + 1; j < pts.Count; j++) m = Math.Min(m, pts[i].DistanceTo(pts[j])); return m; }
    var one = new List<BuoyPlane> { new BuoyPlane(new Pt(-5, -5), 100) };
    var f1 = SonobuoyGeometry.Plan(BuoyPattern.Field, 10, 10, 3, one);
    Check(f1.Total == 16 && f1.Routes[0].All(p => Inside(p, 10, 10)) && Math.Abs(MinGap(f1.Routes[0]) - 2.5) < 1e-6, $"field 10x10 nm at 3 nm: 4x4 buoys 2.5 nm apart inside the box (got {f1.Total})");
    Check(f1.Routes[0][0].DistanceTo(new Pt(-5, -5)) < f1.Routes[0].Last().DistanceTo(new Pt(-5, -5)), "a route starts at the end nearer the aircraft");
    var three = new List<BuoyPlane> { new BuoyPlane(new Pt(0, 0), 4), new BuoyPlane(new Pt(0, 30), 4), new BuoyPlane(new Pt(0, 15), 4) };
    var f3 = SonobuoyGeometry.Plan(BuoyPattern.Field, 30, 30, 3, three);
    Check(f3.Total <= 12 && f3.Routes.All(r => r.Count <= 4) && f3.SpacingNm > 3, $"too few buoys: the field widens to fit ({f3.Total} buoys, {f3.SpacingNm:0.0} nm), no aircraft over its load");
    Check(f3.Routes[0].Average(p => p.Y) < f3.Routes[2].Average(p => p.Y) && f3.Routes[2].Average(p => p.Y) < f3.Routes[1].Average(p => p.Y), "field strips go to the aircraft nearest them");
    var two = new List<BuoyPlane> { new BuoyPlane(new Pt(45, 5), 8), new BuoyPlane(new Pt(-5, 5), 8) };
    var bar = SonobuoyGeometry.Plan(BuoyPattern.Barrier, 40, 10, 3, two);
    Check(bar.Total == 14 && bar.Routes.SelectMany(r => r).All(p => Math.Abs(p.Y - 5) < 1e-9), $"barrier: 14 buoys on the box's middle line (got {bar.Total})");
    Check(bar.Routes[1].Max(p => p.X) < bar.Routes[0].Min(p => p.X) && bar.Routes.All(r => r.Count <= 8), "barrier split into two segments, west one to the western aircraft");
    var four = Enumerable.Range(0, 4).Select(i => new BuoyPlane(new Pt(10 + 20 * Math.Cos(i * Math.PI / 2), 10 + 20 * Math.Sin(i * Math.PI / 2)), 6)).ToList();
    var ring = SonobuoyGeometry.Plan(BuoyPattern.Circle, 20, 20, 3, four);
    Check(ring.Total >= 3 && ring.Total <= 24 && ring.Routes.SelectMany(r => r).All(p => Math.Abs(p.DistanceTo(new Pt(10, 10)) - 10) < 1e-6) && ring.Aircraft == 4, $"circle: {ring.Total} buoys on a 10 nm ring round the centre, four arcs");
    var sweep = SonobuoyGeometry.Plan(BuoyPattern.Sweep, 40, 20, 3, new List<BuoyPlane> { new BuoyPlane(new Pt(0, 0), 30), new BuoyPlane(new Pt(0, 20), 30) });
    Check(sweep.Routes[0].All(p => p.Y <= 10 + 1e-6) && sweep.Routes[1].All(p => p.Y >= 10 - 1e-6) && sweep.Routes.All(r => r.Count > 0 && r.Count <= 30), $"zig-zag sweep: one lane each ({sweep.Routes[0].Count} + {sweep.Routes[1].Count} buoys)");
    Check(sweep.Routes[0].Select(p => p.Y).Distinct().Count() > 2 && sweep.Routes.SelectMany(r => r).All(p => Inside(p, 40, 20)), "the sweep zig-zags inside the box");
    foreach (var (bw, bh) in new[] { (60.0, 60.0), (90.0, 40.0), (20.0, 70.0), (12.0, 12.0) })
    {
        var p8 = new List<BuoyPlane> { new BuoyPlane(new Pt(-5, -5), 35) };
        var fix = SonobuoyGeometry.PlanAt(BuoyPattern.Field, bw, bh, 5, p8);
        var pts = fix.Routes[0];
        Check(fix.Total <= 35 && fix.Total > 3 && Math.Abs(MinGap(pts) - 5) < 1e-6 && Math.Abs(fix.SpacingNm - 5) < 1e-6
              && Math.Abs((pts.Min(p => p.X) + pts.Max(p => p.X)) / 2 - bw / 2) < 1e-6 && Math.Abs((pts.Min(p => p.Y) + pts.Max(p => p.Y)) / 2 - bh / 2) < 1e-6,
              $"fixed field {bw}x{bh} nm, 35 buoys: {fix.Total} buoys exactly 5 nm apart, in the middle of the box");
        var line = SonobuoyGeometry.PlanAt(BuoyPattern.Barrier, bw * 4, bh * 4, 5, p8);
        Check(line.Total <= 35 && Math.Abs(MinGap(line.Routes[0]) - 5) < 1e-6, $"fixed barrier: {line.Total} buoys exactly 5 nm apart");
        foreach (var other in new[] { BuoyPattern.Circle, BuoyPattern.Sweep })
            Check(SonobuoyGeometry.PlanAt(other, bw * 2, bh * 2, 5, p8) is var o && o.Total > 0 && o.Total <= 35 && o.SpacingNm <= 5 + 1e-6, $"fixed {other}: no wider than 5 nm");
    }
    foreach (int helos in new[] { 1, 2, 4 })
    {
        var fl = Enumerable.Range(0, helos).Select(i => new BuoyPlane(new Pt(3 - i, 0), 12)).ToList();
        var open = SonobuoyGeometry.ScreenAhead(fl, 5, 10, p => true);
        var all = open.SelectMany(r => r).ToList();
        double wide = all.Max(p => p.X) - all.Min(p => p.X), deep = all.Max(p => p.Y) - all.Min(p => p.Y);
        Check(all.Count == 12 * helos && open.All(r => r.Count == 12) && Math.Abs(MinGap(all) - 5) < 1e-6 && Math.Abs(all.Min(p => p.Y) - 10) < 1e-6 && wide >= deep && deep >= 10,
              $"ASW screen, {helos} helicopter(s): {all.Count} buoys, {wide:0} nm wide and {deep:0} deep from 10 nm ahead");
        // A coast from 6 nm right of the course on.
        var coast = SonobuoyGeometry.ScreenAhead(fl, 5, 10, p => p.X < 6);
        Check(coast.SelectMany(r => r).All(p => p.X < 6) && coast.Sum(r => r.Count) == 12 * helos && coast.All(r => r.Count <= 12), $"ASW screen beside a coast, {helos} helicopter(s): no buoy ashore, all used");
        if (helos == 2) Check(open[1].Max(p => p.X) <= open[0].Min(p => p.X) + 1e-6, "ASW screen: the left helicopter takes the left lane");
    }
    Check(SonobuoyGeometry.ScreenShift(10, 0, 0, new Pt(0, 0), 120, 10, 5) == 0, "ASW screen: ships lying still, the grid stays put");
    foreach (double sailed in new[] { 0.0, 3, 7, 12 })
    {
        double row = 10 + SonobuoyGeometry.ScreenShift(10, sailed, 20, new Pt(0, sailed), 120, 10, 5), gap = row - sailed - 20 * (row - sailed) / 120;
        Check(gap >= 10 && gap < 16, $"ASW screen, 20 kn and {sailed} nm sailed since the order: first row {gap:0.0} nm ahead when the helicopter gets there");
    }
    var behind = SonobuoyGeometry.ScreenAhead(one, 5, 10, p => p.Y < 17 || p.Y > 22).SelectMany(r => r).ToList();
    Check(behind.Count > 0 && behind.All(p => p.Y < 17), "ASW screen: no buoy behind a land barrier");
    Check(SonobuoyGeometry.ScreenAhead(one, 5, 10, p => p.Y < 5).All(r => r.Count == 0), "ASW screen: land dead ahead, nothing laid");
    var none = SonobuoyGeometry.Plan(BuoyPattern.Field, 20, 20, 3, new List<BuoyPlane> { new BuoyPlane(new Pt(0, 0), 0) });
    Check(none.Total == 0, "no passive buoys: nothing planned");
    var shares = SonobuoyGeometry.Shares(20, new[] { 4, 30, 6 }, 5);
    Check(shares.Sum() == 20 && shares[0] <= 4 && shares[2] <= 6, $"shares respect each load ({string.Join("/", shares)})");
    var local = SonobuoyGeometry.ToLocal(25.5, 122.25, 25.0, 121.75);
    SonobuoyGeometry.ToGeo(local, 25.0, 121.75, out double rlat, out double rlon);
    Check(Math.Abs(local.Y - 30) < 1e-9 && Math.Abs(rlat - 25.5) < 1e-9 && Math.Abs(rlon - 122.25) < 1e-9, "box frame: 0.5 deg north = 30 nm, round trip to lat/lon");
    Check(Math.Abs(SonobuoyGeometry.SpacingFor(0) - 3) < 1e-9 && Math.Abs(SonobuoyGeometry.SpacingFor(2) - 3.4) < 1e-9, "spacing: 3 nm unknown, 1.7 x passive range");
}

// Place names: built-in Pacific, made from sea regions, and a campaign's own places.json.
{
    Check(PlaceSet.Pacific.Areas.Count == 21 && PlaceSet.Pacific.Regions.Count == 6, "Pacific place names: 21 areas, 6 regions");
    List<double[]> Box(double s0, double w, double n, double e) => new List<double[]> { new[] { s0, w }, new[] { n, w }, new[] { n, e }, new[] { s0, e } };
    var atlantic = PlaceSet.Derive(new (string, string, List<List<double[]>>)[]
    {
        ("giuk_gap", "GIUK Gap", new List<List<double[]>> { Box(58, -40, 68, -5) }),
        ("norwegian_barents", "Norwegian and Barents Seas", new List<List<double[]>> { Box(62, -5, 75, 20), Box(68, 20, 78, 45) }),
    }, new[] { "US", "UK", "Soviet", "Norway" });
    IntentParser.Places = atlantic;
    var none2 = Array.Empty<(string, string)>();
    var x = IntentParser.Parse("hunt submarines in the GIUK gap", none2);
    Check(x.StaffAim == "HuntSubs" && x.AreaId == "giuk_gap", "Atlantic: hunt submarines in the GIUK Gap");
    x = IntentParser.Parse("close the Barents Sea", none2);
    Check(x.StaffAim == "CloseArea" && x.AreaId == "norwegian_barents", "Atlantic: a joint region is found by one of its names");
    x = IntentParser.Parse("strike the airfields in Russia", none2);
    Check(x.Kind == "area" && x.Region == "Nation:Soviet", $"Atlantic: Russia is not read as the US (got {x.Region})");
    x = IntentParser.Parse("hunt submarines in the Taiwan Strait", none2);
    Check(x.Problem != null && x.Problem.Contains("GIUK"), "Atlantic: Pacific places are unknown, and the question names Atlantic ones");
    Check(atlantic.Area("norwegian_barents").Corners.Length >= 5, "a region of two boxes gets one outline round both");
    var own = PlaceSet.Parse("{\"areas\":[{\"id\":\"gulf\",\"name\":\"Persian Gulf\",\"sea\":true,\"words\":[\"gulf\"],\"corners\":[[30,48],[30,57],[24,52]]}],\"regions\":[{\"id\":\"iran\",\"name\":\"Iran\",\"nations\":[\"Iran\"]}]}");
    IntentParser.Places = own;
    x = IntentParser.Parse("hunt submarines in the gulf", none2);
    Check(x.AreaId == "gulf" && own.Region("iran") != null && own.Region(PlaceSet.Anywhere) != null, "places.json: its own areas and regions, plus anywhere in reach");
    bool threw = false; try { PlaceSet.Parse("{\"areas\":[{\"id\":\"a\",\"name\":\"A\",\"corners\":[[1,2]]}]}"); } catch (InvalidDataException) { threw = true; }
    Check(threw, "places.json: an area without three corners is refused");
    IntentParser.Places = PlaceSet.Pacific;
}

{
    int On(int[,] p, int t) { int n = 0; for (int s = 0; s < p.GetLength(0); s++) n += p[s, t]; return n; }
    int By(int[,] p, int s) { int n = 0; for (int t = 0; t < p.GetLength(1); t++) n += p[s, t]; return n; }
    int[] eight = Enumerable.Repeat(2, 8).ToArray();
    var p = MissileSplit.Plan(eight, 4, 0, (s, t) => true, (s, t) => Math.Abs(s - t));
    Check(Enumerable.Range(0, 4).All(t => On(p, t) == 4) && Enumerable.Range(0, 8).All(s => By(p, s) == 2), "missile split: 8 aircraft with 2 each put 4 on each of 4 targets");
    p = MissileSplit.Plan(eight, 3, 0, (s, t) => true, (s, t) => 0);
    Check(Enumerable.Range(0, 3).Select(t => On(p, t)).OrderBy(n => n).SequenceEqual(new[] { 5, 5, 6 }), "missile split: 16 over 3 targets is 6, 5, 5");
    p = MissileSplit.Plan(eight, 4, 2, (s, t) => true, (s, t) => 0);
    Check(Enumerable.Range(0, 4).All(t => On(p, t) == 2) && Enumerable.Range(0, 8).All(s => By(p, s) == 1), "missile split: 2 per target takes one from each aircraft");
    p = MissileSplit.Plan(new[] { 1, 1 }, 5, 1, (s, t) => true, (s, t) => 0);
    Check(Enumerable.Range(0, 5).Sum(t => On(p, t)) == 2, "missile split: never more than the group has");
    p = MissileSplit.Plan(new[] { 4, 4 }, 2, 0, (s, t) => s == 0 && t == 0, (s, t) => 0);
    Check(p[0, 0] == 4 && On(p, 1) == 0 && By(p, 1) == 0, "missile split: a target nobody can hit gets nothing");
}

{
    Pacific2027.State.MissileBrigade B(string name, string side = "red") => new Pacific2027.State.MissileBrigade { Name = name, Side = side };
    var list = new List<Pacific2027.State.MissileBrigade> { B("DF-26B brigade 1"), B("DF-26B brigade 2"), B("DF-26B brigade 3"), B("DF-26B brigade 1"), B("DF-26B brigade 2"), B("DF-26 brigade 1"), B("DF-26 brigade 1", "blue") };
    Pacific2027.State.MissileBrigade.NameApart(list);
    string names = string.Join(",", list.Select(b => b.Name.Replace(" brigade ", ":")));
    Check(names == "DF-26B:1,DF-26B:2,DF-26B:3,DF-26B:4,DF-26B:5,DF-26:1,DF-26:1", "brigade names: each its own number, the first keeps its name");
    Pacific2027.State.MissileBrigade.NameApart(list);
    Check(names == string.Join(",", list.Select(b => b.Name.Replace(" brigade ", ":"))), "brigade names: naming them again changes nothing");
}

{
    bool Is(float a, float b) => Math.Abs(a - b) < 0.001f;
    Check(Is(SureShot.Range(10, 30, 0.25f), 15), "sure shot: a quarter of the way from no-escape to full range");
    Check(Is(SureShot.Range(10, 30, 0), 10) && Is(SureShot.Range(10, 30, 1), 30), "sure shot: margin 0 is no-escape, 1 the game's range");
    Check(Is(SureShot.Range(10, 30, -2), 10) && Is(SureShot.Range(10, 30, 7), 30) && Is(SureShot.Range(10, 30, float.NaN), 10), "sure shot: a margin outside 0 to 1 is cut off");
    Check(Is(SureShot.Range(-1, 30, 0), 30) && Is(SureShot.Range(40, 30, 0), 30) && Is(SureShot.Range(5, 0, 0), 0), "sure shot: no estimate means the game's own range, never more");
}

{
    var d = MissileData.Parse(Newtonsoft.Json.Linq.JObject.Parse("{\"strikes\":{\"pools\":[{\"id\":\"a\",\"side\":\"blue\",\"nation\":\"US\",\"stock\":300,\"airAmmo\":[\"lrasm\"]},{\"id\":\"b\",\"side\":\"blue\",\"nation\":\"Australia\",\"stock\":25,\"airAmmo\":[\"lrasm\"]},{\"id\":\"c\",\"side\":\"blue\",\"nation\":\"US\",\"stock\":9,\"limitShips\":true,\"shipAmmo\":[\"tlam\"]},{\"id\":\"n\",\"side\":\"blue\",\"nation\":\"US\",\"stock\":9,\"shipAmmo\":[\"nsm\"]}]}}"));
    Check(d.FiredPool("blue", "Australia", "LRASM")?.Id == "b" && d.FiredPool(null, "US", "lrasm")?.Id == "a", "fired missiles: from the nation's own stock");
    Check(d.FiredPool("blue", "Japan", "lrasm")?.Id == "a" && d.FiredPool("red", "US", "lrasm") == null, "fired missiles: an ally without one draws on the side's largest, never the enemy's");
    Check(d.FiredPool("blue", "US", "nsm")?.Id == "n" && d.FiredPool("blue", "US", "tlam") == null && d.FiredPool("blue", "US", "x") == null, "fired missiles: ships' too, but not those counted as ships load");
}

{
    // an island with a lake, and a mainland running off the picture
    double Land(double x, double y) => Math.Max(Math.Min(20 - Math.Sqrt((x - 40) * (x - 40) + (y - 50) * (y - 50)), Math.Sqrt((x - 40) * (x - 40) + (y - 50) * (y - 50)) - 6), x - 80);
    var shores = Pacific2027.Map.Coast.Of(Land, 120, 100, 2);
    double Area(System.Collections.Generic.List<(double X, double Y)> l) => l.Select((p, i) => p.X * l[(i + 1) % l.Count].Y - l[(i + 1) % l.Count].X * p.Y).Sum() / 2;
    var areas = shores.Select(l => Math.Abs(Area(l))).OrderBy(a => a).ToList();
    Check(shores.Count == 3 && Math.Abs(areas[0] - Math.PI * 36) < 8 && Math.Abs(areas[1] - Math.PI * 400) < 25 && Math.Abs(areas[2] - 4000) < 120, "lane chart: island, lake and mainland come out as closed shores of the right size");
    var middles = Pacific2027.Map.Coast.Middles(Land, 120, 100, 2);
    Check(middles.Count == 2 && middles[0].X > 95 && middles[1].X > 20 && middles[1].X < 60, "lane chart: one name place for each stretch of land, the widest first");
    Check(Pacific2027.Map.Coast.Of((x, y) => -1, 50, 50, 2).Count == 0 && Pacific2027.Map.Coast.Of((x, y) => 1, 50, 50, 2).Count == 1, "lane chart: all sea and all land");
}

{
    CoverageDisc D(double lat, double lon, double nm) => new CoverageDisc(lat, lon, nm);
    double Nm(double la1, double lo1, double la2, double lo2)
    {
        double r = Math.PI / 180, x = Math.Sin(la1 * r) * Math.Sin(la2 * r) + Math.Cos(la1 * r) * Math.Cos(la2 * r) * Math.Cos((lo1 - lo2) * r);
        return Math.Acos(Math.Max(-1, Math.Min(1, x))) / r * 60;
    }
    var fish = new[] { (40f, 20f), (55f, 14f) };
    float Run(float left, float knots) => Pacific2027.Battle.NoEscape.Reach(fish, left, knots);
    Check(Run(1, 0) == 20 && Math.Abs(Run(1, 30) - 14 * 25 / 55f) < 0.01 && Math.Abs(Run(0.5f, 30) - 7 * 25 / 55f) < 0.01, "no escape: best speed setting, less the target's run, by the fuel left");
    Check(Run(1, 55) == 0 && Run(1, 60) == 0 && Run(-1, 10) == 0, "no escape: none if the target is as fast or the fuel is gone");
    var one = Pacific2027.Map.CoverageOutline.Of(new[] { D(25, 125, 200) });
    Check(one.Count == 1 && one[0].Count == 73 && one[0].All(p => Math.Abs(Nm(p.Lat, p.Lon, 25, 125) - 200) < 0.1), "coverage: one radar is one closed ring at its range");
    Check(Pacific2027.Map.CoverageOutline.Of(new[] { D(25, 125, 200), D(25.5, 125, 50), D(25, 125, 200), D(10, 100, 0) }).Count == 1, "coverage: a ring inside another, a double and one without range draw nothing");
    var two = new[] { D(25, 125, 200), D(25, 128, 150), D(28, 126, 100) };
    var edge = Pacific2027.Map.CoverageOutline.Of(two);
    Check(edge.Count == 3 && edge.SelectMany(l => l).All(p => two.All(d => Nm(p.Lat, p.Lon, d.Lat, d.Lon) > d.Nm - 0.1)), "coverage: overlapping rings keep only their outer edge");
    var ends = edge.SelectMany(l => new[] { l[0], l[l.Count - 1] }).ToList();
    Check(ends.All(e => ends.Count(o => Nm(e.Lat, e.Lon, o.Lat, o.Lon) < 1) == 2), "coverage: the pieces meet, leaving no gaps");
    Check(Pacific2027.Map.CoverageOutline.Of(new[] { D(20, 179, 200), D(20, -179, 200) }).Count == 2, "coverage: works across the date line");
    Check(!Pacific2027.Map.CoverageOutline.NorthIsOpen(two, 0) || !Pacific2027.Map.CoverageOutline.NorthIsOpen(new[] { D(25, 125, 60), D(26, 125, 60) }, 0), "coverage: a label under another ring is left out");
    // blind sectors
    CoverageDisc F(double lat, double lon, params (double, double, double)[] s) => new CoverageDisc(lat, lon, s);
    var bow = Pacific2027.Map.CoverageOutline.Of(new[] { F(25, 125, (30, 90 - 120, 90 + 120)) });   // heading east, deaf astern
    double Way(double la, double lo) => Pacific2027.Map.CoverageOutline.From(25, 125, la, lo).Bearing;
    Check(bow.Count == 1 && bow[0].All(p => { double r = Nm(p.Lat, p.Lon, 25, 125), b = Way(p.Lat, p.Lon); return r < 30.1 && (r < 0.1 || b <= 210.5 || b >= 329.5); })
        && bow[0].Any(p => Nm(p.Lat, p.Lon, 25, 125) < 0.1) && bow[0].Count(p => Nm(p.Lat, p.Lon, 25, 125) > 29.9) > 45, "coverage: a bow sonar's circle is open astern");
    var towed = Pacific2027.Map.CoverageOutline.Of(new[] { F(25, 125, (30, -30, 210), (40, 0, 360)) });
    Check(towed.Count == 1 && towed[0].All(p => Math.Abs(Nm(p.Lat, p.Lon, 25, 125) - 40) < 0.1), "coverage: a towed sonar reaching farther closes the circle");
    var key = Pacific2027.Map.CoverageOutline.Of(new[] { F(25, 125, (30, -30, 210), (10, 0, 360)) });
    Check(key.Count == 1 && key[0].All(p => Nm(p.Lat, p.Lon, 25, 125) > 9.9) && key[0].Any(p => Math.Abs(Way(p.Lat, p.Lon) - 270) < 4 && Nm(p.Lat, p.Lon, 25, 125) < 10.1), "coverage: a short towed sonar leaves only its own circle astern");
    var faces = Pacific2027.Map.CoverageOutline.Of(new[] { F(25, 125, (50, -45, 45), (50, 45, 135), (50, 135, 225), (50, 225, 315)) });
    Check(faces.Count == 1 && faces[0].Count == 73, "coverage: four radar faces make one whole circle");
    var pair = new[] { F(25, 125, (30, -30, 210)), F(25, 124.7, (30, 0, 360)) };
    var joined = Pacific2027.Map.CoverageOutline.Of(pair);
    var tips = joined.SelectMany(l => new[] { l[0], l[l.Count - 1] }).ToList();
    Check(joined.SelectMany(l => l).All(p => Nm(p.Lat, p.Lon, 25, 124.7) > 29.9) && tips.All(e => tips.Count(o => Nm(e.Lat, e.Lon, o.Lat, o.Lon) < 0.3) == 2), "coverage: another ship covers the blind area, without gaps in the line");
    double Off(double la, double lo) => Pacific2027.Map.CoverageOutline.Off(25, 125, 30, -30, 210, la, lo);
    Check(Math.Abs(Off(25.5, 125)) < 0.2 && Off(25, 124.8) > 9 && Off(25, 125.2) < -9 && Math.Abs(Off(24.75, 125 - 0.25 * Math.Tan(Math.PI / 6) / Math.Cos(25 * Math.PI / 180))) < 0.2, "coverage: the tooltip finds the circle and the straight lines");
    var rnd = new Random(1);
    var many = Enumerable.Range(0, 250).Select(_ => D(10 + rnd.NextDouble() * 35, 110 + rnd.NextDouble() * 50, 50 + rnd.NextDouble() * 200)).ToList();
    var clock = System.Diagnostics.Stopwatch.StartNew();
    Pacific2027.Map.CoverageOutline.Of(many);
    Check(clock.ElapsedMilliseconds < 250, $"coverage: 250 radars in {clock.ElapsedMilliseconds} ms");
}

{
    // x east, y north in nm; the ship sails and turns as the rudder says, always wanting to go where "want" points
    (double Least, double X, double Y) Sail(Func<double, double, bool> land, double x, double y, double heading, double want, int seconds)
    {
        double least = 9; int side = 0; double? aim = null;
        for (int t = 0; t < seconds; t++)
        {
            double R(double d) => d * Math.PI / 180;
            double Wrap(double d) => ((d + 540) % 360 + 360) % 360 - 180;
            double rudder = Math.Clamp(Wrap(want - heading), -25, 25);
            var turn = WaterAhead.Turn((a, nm) => !land(x + nm * Math.Sin(R(heading + a)), y + nm * Math.Cos(R(heading + a))), rudder, side);
            if (turn != null) { rudder = Math.Clamp(turn.Value, -25, 25); if (turn != 0) side = Math.Sign(turn.Value); }
            heading += rudder / 25 * 1.2; // 30 knots, 1.2 degrees a second at full rudder
            x += 30.0 / 3600 * Math.Sin(R(heading)); y += 30.0 / 3600 * Math.Cos(R(heading));
            for (double d = 0; d < 1; d += 0.05) for (int a = 0; a < 360; a += 15) if (land(x + d * Math.Sin(R(a)), y + d * Math.Cos(R(a)))) least = Math.Min(least, d);
        }
        return (least, x, y);
    }
    Check(WaterAhead.Turn((_, _) => true, 25, 0) == null, "off land: in open water a dodge is left alone");
    var coast = Sail((_, y) => y > 0, 0, -3, 0, 0, 1800);
    Check(coast.Least > 0.2 && Math.Abs(coast.X) > 5, $"off land: chased straight at a coast she turns and runs along it ({coast.Least:0.00} nm off at the nearest)");
    var close = Sail((_, y) => y > 0, 0, -0.8, 0, 0, 900);
    Check(close.Least > 0, $"off land: warned only 0.8 nm off she still gets round ({close.Least:0.00} nm)");
    var bay = Sail((x, y) => y > 0 || Math.Abs(x) > 1.5 && y > -4, 0, -2, 0, 0, 1800);
    Check(bay.Least > 0 && bay.Y < 0, $"off land: in a bay she finds the way round or out ({bay.Least:0.00} nm)");
    Check(WaterAhead.Turn((a, nm) => nm > 0.3 && Math.Cos(a * Math.PI / 180) < 0, 0, 0) is double back && Math.Abs(back) > 90, "off land: already in the shallows she heads for deep water");
}

{
    double R(double deg) => deg * Math.PI / 180;
    KeepAway.Circle C(double e, double n, double nm, bool around) => new KeepAway.Circle { East = e, North = n, Nm = nm, Around = around };
    // flies from the south to a place beyond a ship; returns the nearest it came to her and whether it got there
    (double Nearest, bool There, int Swings) Fly(double shipE, double shipN, double nm, double goalN)
    {
        double e = 0, n = -150, nearest = 1e9, last = 0; int side = 0, swings = 0;
        for (int i = 0; i < 600; i++)
        {
            double de = -e, dn = goalN - n, way = Math.Sqrt(de * de + dn * dn);
            if (way < 3) return (nearest, true, swings);
            double wanted = Math.Atan2(de, dn) * 180 / Math.PI;
            var h = KeepAway.Heading(new[] { C(shipE - e, shipN - n, nm, true) }, wanted, way, side, out int t);
            if (t != 0) { if (last != 0 && t != last) swings++; last = side = t; }
            e += Math.Sin(R(h ?? wanted)); n += Math.Cos(R(h ?? wanted));
            nearest = Math.Min(nearest, Math.Sqrt((e - shipE) * (e - shipE) + (n - shipN) * (n - shipN)));
        }
        return (nearest, false, swings);
    }
    var head = Fly(0, 0, 60, 150); var off = Fly(20, 0, 60, 150); var over = Fly(0, 0, 60, 5);
    Check(head.There && head.Nearest > 58 && head.Swings == 0, $"stand off: flies round a ship in its way ({head.Nearest:0} nm)");
    Check(off.There && off.Nearest > 58 && off.Swings == 0, $"stand off: round the nearer side ({off.Nearest:0} nm)");
    Check(!over.There && over.Nearest > 58, "stand off: a place over the ship is not flown to");
    Check(KeepAway.Heading(new[] { C(0, 100, 60, false) }, 0, 100, 0, out _) == null, "stand off: closes on a target until it is near enough");
    Check(KeepAway.Heading(new[] { C(0, 50, 60, false) }, 0, 50, 0, out _) is double h1 && Math.Cos(R(h1)) < -0.4, "stand off: turns away from a target too near");
    Check(KeepAway.Heading(new[] { C(0, 50, 60, true) }, 180, 100, 0, out _) == null, "stand off: flying out of a circle is left alone");
    Check(KeepAway.Heading(new[] { C(0, 20, 60, false), C(0, -30, 60, false) }, 0, 50, 0, out _) is double h2 && Math.Abs(h2 - 180) < 1, "stand off: caught between two it leaves the nearer");
}

Check(ThreatCourse.ComesClose(7, 0, 1, 0) && ThreatCourse.ComesClose(7, 2, 3, 0) && ThreatCourse.ComesClose(0.1, -0.1, 1, 0), "unaimed missiles: one coming at a ship is a threat");
Check(!ThreatCourse.ComesClose(-7, 0, 1, 0) && !ThreatCourse.ComesClose(20, 8, 1, 0) && !ThreatCourse.ComesClose(40, 0, 1, 0), "unaimed missiles: one flying away, passing wide or far off is not");

{
    UnitLimit.Group G(int id, int n, int home = 0, bool must = false) => new UnitLimit.Group(id, n, home, must);
    string Who(int room, params UnitLimit.Group[] g) => string.Join(",", UnitLimit.Choose(g, room).OrderBy(x => x));
    Check(Who(40, G(1, 10), G(2, 10)) == "1,2", "unit limit: everyone fits, everyone fights");
    Check(Who(10, G(1, 6), G(2, 6), G(3, 4)) == "1,3", "unit limit: a group too big is passed over, a smaller one behind it comes");
    Check(Who(5, G(1, 4), G(2, 12, must: true)) == "2", "unit limit: the group in contact fights even over the limit");
    Check(Who(8, G(1, 4, home: 2), G(2, 8)) == "2", "unit limit: carrier aircraft do not come without their ship");
    Check(Who(12, G(1, 4, home: 2), G(2, 8), G(3, 1)) == "1,2", "unit limit: ... and bring her when both fit");
    Check(UnitLimit.Share(100, 5, 60) == 40 && UnitLimit.Share(100, 5, 10) == 70 && UnitLimit.Share(100, 90, 60) == 20, "unit limit: equal shares, what one side leaves goes to the other, never under a fifth");
}

{
    Check((JObject.Parse(File.ReadAllText(args[0]))["batteries"]["radars"] as JObject)?.Count == 2, "launcher radars: SLM and NASAMS have theirs");
    var rules = Pacific2027.Opening.OpeningRules.Parse(JObject.Parse(File.ReadAllText(args[0])));
    Check(rules != null && rules.Days == 2 && rules.Ships > 0 && rules.Ships < 0.5 && rules.Aircraft > 0 && rules.Aircraft < 0.5 && rules.Damage < 1, "opening days: the campaign's rules are read");
    Check(Pacific2027.Opening.OpeningRules.Parse(new JObject()) == null, "opening days: a campaign without them starts at its first hour");
    {
        var field = new List<(int, double)> { (24, 1.0), (24, 0.1), (1, 1.0), (10, 1.0) }; var lost = Pacific2027.Opening.OpeningRules.Spread(field, 14, new Random(5));
        Check(lost.Sum() == 14 && lost[2] == 0 && lost[0] <= 12 && lost[3] <= 5 && lost[0] > lost[1], "opening days: aircraft lost on the ground, more near the front, never over half a squadron");
        Check(Pacific2027.Opening.OpeningRules.Spread(field, 500, new Random(5)).SequenceEqual(new[] { 12, 12, 0, 5 }), "opening days: a side cannot lose more on the ground than half its squadrons");
        Check(rules.AircraftLeast > 0 && rules.AircraftLeast < rules.Aircraft, "opening days: least and most aircraft lost");
    }
    int[] Back(int had, double share, params int[] lost) => Pacific2027.Opening.OpeningRules.Return(lost, had, share, x => x).ToArray();
    Check(Back(100, 0.1, 5, 90, 7).Length == 0, "opening days: losses within the limit stay lost");
    Check(string.Join(",", Back(20, 0.1, 5, 90, 7, 3)) == "90,7", "opening days: over the limit the most valuable come back");
}

{
    string tiles = @"D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\original\terrain\data";
    if (Directory.Exists(tiles))
    {
        var t = new Pacific2027.Map.FineTerrain(tiles);
        Check(t.At(33.3617, 126.5292) > 1200 && t.At(33.0, 126.5) < 0 && t.At(35.3606, 138.7274) > 2000, $"terrain: Hallasan {t.At(33.3617, 126.5292):0} m, the sea south of it {t.At(33.0, 126.5):0} m, Fuji {t.At(35.3606, 138.7274):0} m");
        foreach (var (name, lat, lon, b) in new[] { ("Jeju 1", 33.30107, 126.46155, 116.0), ("Jeju 2", 33.30413, 126.47674, 116.0), ("Sasebo", 33.20164, 129.71957, 251.0) })
        {
            double before = Pacific2027.Map.ShoreSites.Cost(t.At, lat, lon, b) ?? -1;
            var s = Pacific2027.Map.ShoreSites.Better(t.At, lat, lon, b, 45, (_, _) => true);
            var p = s ?? (lat, lon);
            Check(Pacific2027.Map.ShoreSites.Cost(t.At, p.Item1, p.Item2, b) <= (name == "Sasebo" ? 60 : Pacific2027.Map.ShoreSites.Good), // islands all round Sasebo: half the arc at best
                $"shore sites: {name} from {t.At(lat, lon):0} m (cost {before:0}) to {t.At(p.Item1, p.Item2):0} m at {p.Item1:0.000} {p.Item2:0.000} (cost {Pacific2027.Map.ShoreSites.Cost(t.At, p.Item1, p.Item2, b):0.0})");
        }
    }
    double? Beach(double la, double lo) => lo < 0 ? 3 + -lo * 600 : -20; // the land climbs to the west
    Check(Pacific2027.Map.ShoreSites.Better(Beach, 0, -0.004, 90, 12, (_, _) => true) == null, "shore sites: a battery already at the shore stays");
    Check(Pacific2027.Map.ShoreSites.Better(Beach, 0, -0.1, 90, 12, (_, _) => false) == null, "shore sites: no free site, no move");
    double? Bay(double la, double lo) => lo < 0 ? 3 + -lo * 600 : lo is > 0.05 and < 0.08 && Math.Abs(la) < 0.2 ? 60 : -20; // a high island 3 nm off the beach
    Check(Pacific2027.Map.ShoreSites.Open(Bay, 0, -0.004, 90, 45) < 0 && Pacific2027.Map.ShoreSites.Open(Beach, 0, -0.004, 90, 45) > 0, "shore sites: high ground across the bay shuts the way");
    var clear = Pacific2027.Map.ShoreSites.Better(Bay, 0, -0.004, 90, 45, (_, _) => true);
    Check(clear != null && Math.Abs(clear.Value.Lat) > 0.2, $"shore sites: the battery moves along the coast until the island is out of the way ({clear?.Lat:0.00})");
}

{
    var ourPaper = new Pacific2027.WarRoom.Paper(); var statePaper = new Pacific2027.WarRoom.Paper { Name = "State", Us = "Our forces", Them = "the intruders", Loyal = true };
    var won = new Pacific2027.WarRoom.BattleFacts { Id = 4, Where = "458 nm from Darwin", Won = true, Theirs = new() { Submarines = 4, Names = { "Improved Kilo-class", "Improved Kilo-class", "Unidentified aircraft" } } };
    var story = Pacific2027.WarRoom.News.Write(won, ourPaper, true); var spin = Pacific2027.WarRoom.News.Write(won, statePaper, false);
    Check(story.Headline == "Allied forces destroy four submarines 458 nm from Darwin" && story.Body.Contains("2 x Improved Kilo-class") && !story.Body.Contains("Unidentified"), "war room: a victory: " + story.Headline + " | " + story.Body);
    Check(!(spin.Headline + spin.Body).Contains("four") && !spin.Body.Contains("Kilo"), "war room: state media keeps its losses to itself: " + spin.Headline + " | " + spin.Body);
    Check(Pacific2027.WarRoom.News.Picture(won, ourPaper, true) == ("submarine", false) && Pacific2027.WarRoom.News.Picture(won, statePaper, false) == ("navy", true), "war room: photos fit the story");
    var bad = new Pacific2027.WarRoom.BattleFacts { Id = 2, Where = "14 nm from Keelung", Lost = true, Ours = new() { Ships = 1, Aircraft = 12 } };
    Check(Pacific2027.WarRoom.News.Write(bad, ourPaper, true).Headline == "One warship and 12 aircraft lost 14 nm from Keelung" && Pacific2027.WarRoom.News.Write(bad, statePaper, false).Body.Contains("one warship and 12 aircraft"), "war room: a defeat in both papers");
    var hit = new Pacific2027.WarRoom.BattleFacts { Id = 1, Where = "Tainan AB (air strike)", StrikeOn = "Tainan AB", StrikeText = "Air strike on Tainan AB: Tainan AB's runway out for 3 h." };
    Check(Pacific2027.WarRoom.News.Write(hit, ourPaper, true).Headline == "Tainan AB hit from the air" && Pacific2027.WarRoom.News.Write(hit, ourPaper, true).Body == "Tainan AB's runway out for 3 h." && Pacific2027.WarRoom.News.Write(hit, statePaper, false).Body.Contains("carried out"), "war room: a strike on our base");
}

{
    var list = File.ReadAllLines(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])), "..", "..", "loadouts", "newer_missiles.txt"));
    string Gets(string a) => Pacific2027.Staff.NewerMissiles.For(a, list)?.New;
    Check(Gets("usn_p-8a") == "usn_agm-84n" && Gets("usaf_f-15e_SE") == "usn_agm-84n" && Gets("usn_fa-18e_blk3") == "usn_agm-84n", "newer Harpoon: US aircraft get the N");
    Check(new[] { "usn_p-3c", "rok_f15k", "rok_kf16", "rok_p-3c", "raaf_p8", "raaf_fa-18f" }.All(a => Gets(a) == "agm-84l"), "newer Harpoon: everybody else gets the L");
    var rule = new Pacific2027.Staff.NewerMissiles.Rule("d", 2008, "l");
    Check(Pacific2027.Staff.NewerMissiles.InYears("0,a|1984,c|1987,d", rule) == "0,a|1984,c|1987,d|2008,l", "newer Harpoon: added to a by-year line");
    Check(Pacific2027.Staff.NewerMissiles.InYears("0,d|2026,lrasm", rule) == "0,d|2008,l|2026,lrasm" && Pacific2027.Staff.NewerMissiles.InYears("0,d|2000,x", rule) == null, "newer Harpoon: a later missile stays");
    var plane = new Dictionary<string, Dictionary<string, string>> { ["WeaponSystems"] = new() { ["X"] = "1" }, ["WeaponSystem2AntiShip"] = new() { ["Station1"] = "d|HARPOON", ["Station2"] = "d", ["Station3"] = "other" } };
    Check(Pacific2027.Staff.NewerMissiles.Apply(plane, rule) == 2 && plane["WeaponSystem2AntiShip"]["Station1"] == "DateBased_P27Newer|HARPOON" && plane["WeaponSystem2AntiShip"]["Station2"] == "DateBased_P27Newer"
        && plane["WeaponSystem2AntiShip"]["Station3"] == "other" && plane["WeaponSystems"]["DateBased_P27Newer"] == "0,d|2008,l", "newer Harpoon: stations changed, rails kept");
    Check(Pacific2027.Staff.NewerMissiles.Apply(plane, rule) == 0, "newer Harpoon: a second reading changes nothing");
}

{
    var list = File.ReadAllLines(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])), "..", "..", "loadouts", "newer_ship_missiles.txt"));
    string Refit(string s, string m, int y = 2027) => Pacific2027.Staff.NewerMissiles.InMagazine(s, m, y, list);
    Check(Refit("usn_ddg_burke", "usn_rgm-84d") == "usn_rgm-84n" && Refit("usn_ssn_virginia", "usn_ugm-84g") == "usn_ugm-84n", "newer ship Harpoon: US ships and submarines get the N");
    Check(Refit("jmsdf_kongo_modern", "usn_rgm-84d\t\t // Block 1C") == "usn_rgm-84l" && Refit("ko_ddh-971", "usn_rgm-84d") == "usn_rgm-84l", "newer ship Harpoon: everybody else gets the L, a remark behind the name does no harm");
    Check(Refit("usn_ddg_burke", "usn_rgm-84d", 1991) == null && Refit("usn_ddg_burke", "usn_rim-66", 2027) == null && Refit("usn_ddg_burke", "usn_rgm-84n") == null, "newer ship Harpoon: older campaigns, other missiles and the N stay");
}

{
    var trip = Pacific2027.Staff.FuelRules.Judge;
    Check(trip(1000, 1200, 0) == Pacific2027.Staff.FuelRules.Trip.RunsDry && trip(1000, 700, 400) == Pacific2027.Staff.FuelRules.Trip.NoWayBack && trip(1000, 500, 300) == Pacific2027.Staff.FuelRules.Trip.Fine && trip(1000, 900, 0) == Pacific2027.Staff.FuelRules.Trip.Fine, "fuel warning: runs dry, no way back, fine");
    double rescue = Pacific2027.Staff.FuelRules.Rescue(4000, 600);
    Check(rescue > 0.3 && rescue < 0.4 && !Pacific2027.Staff.FuelRules.MustTurn(rescue, 4000, 600) && Pacific2027.Staff.FuelRules.Rescue(4000, 9000) == 1, "oiler: enough for port and a little over, never more than full");
}

{
    var book = Newtonsoft.Json.Linq.JObject.Parse("{\"events\":[{\"choices\":[{\"lines\":[{\"text\":\"War will −3\"},{\"text\":\"Points −60\"},{\"text\":\"War will +1 after every battle\"},{\"text\":\"Points −{cost}\"}],\"effects\":[{\"op\":\"warWill\",\"amount\":-3},{\"op\":\"points\",\"amount\":\"{cost}\"},{\"op\":\"chance\",\"then\":[{\"op\":\"points\",\"amount\":-60},{\"op\":\"fuel\",\"amount\":7}]}]}]}]}");
    var c = Pacific2027.Staff.LetterScale.Scale(book, 5, 4)["events"][0]["choices"][0];
    Check((string)c["lines"][0]["text"] == "War will −15" && (string)c["lines"][1]["text"] == "Points −240" && (string)c["lines"][2]["text"] == "War will +1 after every battle" && (string)c["lines"][3]["text"] == "Points −{cost}", "letters: the words say the new figures");
    Check((double)c["effects"][0]["amount"] == -15 && (string)c["effects"][1]["amount"] == "{cost}" && (double)c["effects"][2]["then"][0]["amount"] == -240 && (double)c["effects"][2]["then"][1]["amount"] == 7, "letters: and do them, also the ones that depend on chance");
}

Console.WriteLine(failures == 0 ? "\nAll tests passed." : $"\n{failures} test(s) failed.");
return failures;
