using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using SeaPower;

namespace Pacific2027.WarRoom;

/// <summary>One class of ship on the war room's Ships page.</summary>
internal sealed class ShipLine
{
    public string Unit, Name, Air, Surface, Active, Passive, Helicopters, Price, Owned;
    public (int Aaw, int Asuw, int Asw) Rating; public (double Aaw, double Asuw, double Asw) Raw;
}

/// <summary>
/// Every class the player's side can order or already has, or the enemy's classes, by kind, best first: ratings, and how far the ship's own radars and sonars reach: radar as the campaign reckons it against a large aircraft and a warship, sonar as on the game's cards.
/// </summary>
internal static class ShipList
{
    private static readonly Dictionary<string, ShipLine> Known = new Dictionary<string, ShipLine>(); private static CampaignDefinition _of;

    private static Dictionary<string, int> Afloat(CampaignState s) =>
        s.TaskForces.Where(t => t.Convoy == null && s.IsPlayerSide(t.SideId)).SelectMany(t => t.Ships).GroupBy(h => h.UnitIni).ToDictionary(g => g.Key, g => g.Count());

    internal static int Key(CampaignState s) { unchecked { int h = 17 + (s.Log?.Version ?? 0); foreach (var u in Afloat(s).OrderBy(u => u.Key, StringComparer.Ordinal)) h = (h * 31 + u.Key.GetHashCode()) * 31 + u.Value; return h; } }

    /// <summary>
    /// The enemy's classes are those it began the war with or can build, as any handbook has them. How many it has is not shown, only how many our own reports say are sunk.
    /// </summary>
    internal static List<(string Kind, List<ShipLine> Rows)> Read(CampaignSim sim, CampaignState s, bool enemy)
    {
        if (_of != s.Definition) { Known.Clear(); _of = s.Definition; }
        var have = enemy ? Sunk(s) : Afloat(s); var cards = s.Definition.catalogue.Where(c => !c.aircraft && !c.ground && s.IsPlayerSide(c.side) != enemy).GroupBy(c => c.unit).ToDictionary(g => g.Key, g => g.ToList());
        var units = enemy ? s.Definition.forces.Where(f => f.type == ForceType.Surface && !s.IsPlayerSide(f.side)).SelectMany(f => f.units).Select(u => ForceDefinition.ParseNamed(u).Unit) : have.Keys;
        var all = new List<(string Kind, ShipLine Row)>();
        foreach (var unit in cards.Keys.Concat(units).Distinct())
        {
            var spec = sim.Catalog.Ship(unit); if (spec == null || spec.Merchant) continue;
            string kind = UnitCategories.OfShip(spec.TypeAbbr); if (kind == "Replenishment" || kind == "Other ships") continue;
            string known = unit + (enemy ? "|enemy" : ""); if (!Known.TryGetValue(known, out var row)) { row = One(sim, spec, unit, enemy ? s : null); if (CardsReady) Known[known] = row; }
            cards.TryGetValue(unit, out var card); have.TryGetValue(unit, out int n); int limit = enemy || card == null || card.Any(c => (c.limit ?? 0) <= 0) ? 0 : card.Sum(c => c.limit ?? 0);
            row.Owned = limit > 0 ? $"{n} / {limit}{(card.Any(c => !string.IsNullOrEmpty(c.pool)) ? "*" : "")}" : $"{n}"; row.Price = card == null ? "–" : $"{sim.Shipyards.CostOf(card[0]):N0}";
            all.Add((kind, row));
        }
        return all.GroupBy(r => r.Kind).OrderBy(g => UnitCategories.OrderOf(g.Key)).Select(g => (g.Key, g.Select(r => r.Row).OrderByDescending(r => r.Rating.Aaw + r.Rating.Asuw + r.Rating.Asw).ThenBy(r => r.Name, StringComparer.Ordinal).ToList())).ToList();
    }

    /// <summary>
    /// The campaign's whole-number ratings put very different ships on the same number: every step there is half as strong again, or more. Here 100 is the strongest class of either side at that job, and the others follow with the square root of
    /// their strength, so that half as strong is 71 and a quarter 50: far enough apart at the top, and small ships do not all end at 1.
    /// </summary>
    internal static void Grade(CampaignState s, List<(string Kind, List<ShipLine> Rows)> ours, List<(string Kind, List<ShipLine> Rows)> theirs)
    {
        var lists = new[] { ours, theirs }; var all = lists.SelectMany(l => l).SelectMany(k => k.Rows).ToList(); if (all.Count == 0) return;
        double a = all.Max(r => r.Raw.Aaw), b = all.Max(r => r.Raw.Asuw), c = all.Max(r => r.Raw.Asw);
        int Of(double raw, double best) => raw <= 0 || best <= 0 ? 0 : Math.Max(1, (int)Math.Round(100 * Math.Sqrt(raw / best)));
        foreach (var r in all) r.Rating = (Of(r.Raw.Aaw, a), Of(r.Raw.Asuw, b), Of(r.Raw.Asw, c));
        int About(int of, ShipLine r, string what) => of == 0 ? 0 : Math.Max(1, Math.Min(100, (int)Math.Round(of * Guess(s, r.Unit, what))));
        foreach (var r in theirs.SelectMany(k => k.Rows)) r.Rating = (About(r.Rating.Aaw, r, "air"), About(r.Rating.Asuw, r, "surface"), About(r.Rating.Asw, r, "subs"));
        foreach (var k in lists.SelectMany(l => l)) k.Rows.Sort((x, y) => { int by = (y.Rating.Aaw + y.Rating.Asuw + y.Rating.Asw).CompareTo(x.Rating.Aaw + x.Rating.Asuw + x.Rating.Asw); return by != 0 ? by : string.CompareOrdinal(x.Name, y.Name); });
    }

    /// <summary>
    /// What we believe of an enemy class is an estimate, as its circles on the battle map are: every rating and range up to 15% too high or too low. The same each time one looks in this campaign, and different in the next.
    /// </summary>
    private static double Guess(CampaignState s, string unit, string what)
    {
        uint h = 2166136261; foreach (char c in $"{s.Definition.id}|{s.GroupSeed}|{unit}|{what}") unchecked { h = (h ^ c) * 16777619; }
        unchecked { h ^= h >> 15; h *= 2246822519; h ^= h >> 13; h *= 3266489917; h ^= h >> 16; }
        return 0.85 + 0.3 * (h / (double)uint.MaxValue);
    }

    /// <summary>What the campaign's rating is made from, before it is rounded: hull with her usual fit, and her aircraft.</summary>
    private static (double, double, double) Strength(IUnitCatalog catalog, ShipSpec spec, string unit)
    {
        if (Ratings.Merchant(spec)) return (0, 0, 0);
        if (spec.Facts == null) { var n = UnitRatings.Class(catalog, unit); return (Ratings.Unscale(n.Aaw, Ratings.ShipAawRef, Ratings.ShipSpread), Ratings.Unscale(n.Asuw, Ratings.ShipAsuwRef, Ratings.ShipSpread), Ratings.Unscale(n.Asw, Ratings.ShipAswRef, Ratings.ShipSpread)); }
        var hull = Ratings.HullRaw(catalog, spec, spec.DefaultLoadout); var wing = Ratings.WingRaw(catalog, spec.AirGroup);
        return (hull.Aaw + wing.Aaw, hull.Asuw + wing.Asuw, hull.Asw + wing.Asw);
    }

    /// <summary>The game reads its unit cards for a while after it has started; until then most classes have none.</summary>
    internal static bool CardsReady
    {
        get
        {
            try { if (_cards) return true; var m = Manager; return _cards = m != null && (bool)HarmonyLib.AccessTools.Property(m.GetType(), "UnitsLoaded").GetValue(m); }
            catch (Exception) { return true; }
        }
    }
    private static bool _cards;
    private static UnityEngine.Object Manager => HarmonyLib.AccessTools.TypeByName("SeaPower.EncyclopedicDataManager") is Type m ? UnityEngine.Object.FindAnyObjectByType(m) : null;


    /// <summary>From our own reports, and only where they were sure of the class.</summary>
    private static Dictionary<string, int> Sunk(CampaignState s) =>
        (s.Log?.Kills ?? new List<LogEntry>()).Where(k => (k.Kind == RecapKind.Ship || k.Kind == RecapKind.Submarine) && !string.IsNullOrEmpty(k.UnitIni) && string.IsNullOrEmpty(k.SeenAs)).GroupBy(k => k.UnitIni).ToDictionary(g => g.Key, g => g.Sum(k => k.Count));

    /// <param name="guess">Set for an enemy class: its ranges are estimates.</param>
    private static ShipLine One(CampaignSim sim, ShipSpec spec, string unit, CampaignState guess)
    {
        string Far(double nm, string what) => nm < 0.5 ? "\u2013" : guess == null ? $"{nm:0} nm" : "~" + About(nm * Guess(guess, unit, what)) + " nm";
        string About(double nm) => nm < 20 ? $"{Math.Max(1, nm):0}" : $"{Math.Round(nm / 5) * 5:0}";
        var gone = FitSensors.Gone(unit, spec.DefaultLoadout); var fit = spec.Facts?.Sensors?.Where(x => !gone.Contains(x.Slot)).ToList() ?? new List<SensorFact>();
        bool sub = sim.Catalog.IsSubmarine(unit); var see = Detection.ShipSensors(spec, sub, airGroup: false);
        var sonar = fit.Where(x => x.Kind == "Sonar" && x.Type != "ActiveIntercept").Select(x => Sonars.TryGetValue(x.Name ?? "", out var nm) ? nm : ((x.ActiveKm ?? 0) / 1.852, (x.PassiveKm ?? 0) / 1.852)).DefaultIfEmpty((0, 0)).ToList();
        return new ShipLine
        {
            Unit = unit, Name = sim.Catalog.DisplayName(unit), Raw = Strength(sim.Catalog, spec, unit),
            Air = Far(sub ? 0 : see.AirNm, "sees aircraft"), Surface = Far(sub ? 0 : see.SurfaceNm, "sees ships"), Active = Far(sonar.Max(x => x.Item1), "active"), Passive = Far(sonar.Max(x => x.Item2), "passive"),
            Helicopters = spec.AirGroup.Count == 0 ? "–" : spec.AirGroup.Sum(a => a.Count).ToString(),
        };
    }

    /// <summary>Active and passive range of every sonar, nautical miles, as the game's own cards give them (passive: against a mix of loud and quiet targets).</summary>
    private static Dictionary<string, (double, double)> Sonars
    {
        get
        {
            if (_sonars != null) return _sonars; var d = new Dictionary<string, (double, double)>(); if (!CardsReady) return d; // slow to read, and not all there yet: the campaign's own figures until then
            var m = Manager; if (m == null) return d;
            foreach (var e in ((System.Collections.IEnumerable)HarmonyLib.AccessTools.Property(m.GetType(), "SensorMuseumEntries").GetValue(m)).OfType<MuseumSonarEntry>()) d[e.IniRef] = (e.ActiveRangeCalculated.InNauticalMiles, e.PassiveRangeCalculated.InNauticalMiles);
            return _sonars = d;
        }
    }
    private static Dictionary<string, (double, double)> _sonars;
}
