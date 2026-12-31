using System;
using System.Collections.Generic;
using System.Linq;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// Munitions production, after the 2027 mod's screen: every missile and interceptor line has a level 0..10
/// (5 = the campaign's normal rate). Raising a level takes 3 days to reach the factories, lowering 1 day.
/// Each level costs upkeep. An emergency buy delivers ten days of normal output the next day (for a small stock at least a few more, <see cref="MissileData.RushMinimum"/>), at a price that
/// doubles with every emergency buy of that line in the last 5 days. The AI sides manage their own levels.
/// </summary>
internal static class Production
{
    internal const int Normal = 5, Max = 10;
    internal const double RaiseLeadDays = 3, LowerLeadDays = 1, EmergencyDays = 10, EmergencyWindowDays = 5;

    internal sealed class Line
    {
        public string Key, Name, Side, Kind, Nation;
        public bool Interceptor;
        public double NormalPerDay;
        /// <summary>What the war began with.</summary>
        public int Start;
        public double PointsPerRound;
        /// <summary>What one rush order brings: ten days of normal output, for a ship's interceptor at least one ship's load, for a missile stock its minimum.</summary>
        public int RushRounds => Math.Max(Math.Max(ShipLoad, Minimum), (int)Math.Ceiling(NormalPerDay * EmergencyDays));
        public int ShipLoad, Minimum;

        /// <summary>The side a line key belongs to (for commander effects), from the data last read.</summary>
        internal static string SideOf(string key) => Sides.TryGetValue(key ?? "", out var s) ? s : null;
        internal static readonly Dictionary<string, string> Sides = new Dictionary<string, string>();
    }

    internal static IEnumerable<Line> Lines(MissileData data)
    {
        foreach (var p in data.Pools.Values)
        {
            Line.Sides["pool:" + p.Id] = p.Side;
            yield return new Line
            {
                Key = "pool:" + p.Id, Name = p.Label, Side = p.Side, Kind = p.Kind, Nation = p.Nation, NormalPerDay = data.DailyProduction(p),
                Start = p.Stock, Minimum = data.RushMinimum(p), PointsPerRound = p.Kind == "irbm" || p.Kind == "glide" ? 6 : p.Ballistic ? 4 : 2,
            };
        }
        foreach (var s in data.InterceptorStocks)
        {
            Line.Sides["int:" + s.Key] = s.Side;
            var def = data.InterceptorFor(s.Ammo);
            bool bmd = def != null && (def.MidcourseNm > 0 || def.BallisticOnly);
            yield return new Line
            {
                Key = "int:" + s.Key, Name = s.Name ?? s.Ammo, Side = s.Side, Kind = "interceptor", Interceptor = true, Nation = s.Nation,
                NormalPerDay = data.DailyProduction(s), Start = s.Stock, PointsPerRound = bmd ? 8 : 3, ShipLoad = s.Rush,
            };
        }
    }

    internal static int Level(AddonState addon, string key) => addon.ProductionLevel.TryGetValue(key, out var l) ? l : Normal;

    internal static double PerDay(AddonState addon, Line line) => line.NormalPerDay * Level(addon, line.Key) / (double)Normal;

    /// <summary>Upkeep in points per day for one line at its current level (rises a little faster than output).</summary>
    internal static double UpkeepPerDay(AddonState addon, Line line) => UpkeepAt(line, Level(addon, line.Key));

    /// <summary>Upkeep in points per day for one line at <paramref name="level"/>.</summary>
    internal static double UpkeepAt(Line line, int level)
    {
        return Staff.CommanderEffects.UpkeepFactor(line.Side) * line.NormalPerDay * line.PointsPerRound * 0.5 * level / Normal * (1 + 0.2 * Math.Max(0, level - Normal));
    }

    /// <summary>Asks for a new level; it takes effect after the lead time (the newest request wins).</summary>
    internal static void Request(AddonState addon, string key, int level, double now)
    {
        level = Math.Max(0, Math.Min(Max, level));
        int current = Level(addon, key);
        if (level == current) { addon.PendingLevels.Remove(key); return; }
        if (addon.PendingLevels.TryGetValue(key, out var asked) && asked.Level == level) return;   // already on its way: asking again must not restart the wait
        var line = Line.SideOf(key);
        double lead = (level > current ? Staff.CommanderEffects.RaiseDays(line, RaiseLeadDays) : Staff.CommanderEffects.LowerDays(line, LowerLeadDays)) * 24;
        addon.PendingLevels[key] = new PendingLevel { Level = level, AtHour = now + lead };
    }

    internal static double EmergencyPrice(AddonState addon, Line line, double now)
    {
        int recent = addon.EmergencyBuys.TryGetValue(line.Key, out var buys) ? buys.Count(h => now - h <= EmergencyWindowDays * 24) : 0;
        return Math.Ceiling((line.ShipLoad > 0 || line.Minimum > line.NormalPerDay * EmergencyDays ? line.RushRounds : line.NormalPerDay * EmergencyDays) * line.PointsPerRound * Math.Pow(2, recent) * Staff.CommanderEffects.RushFactor(line.Side));
    }

    /// <summary>Places a rush order for tomorrow. Returns the rounds ordered (0 if not affordable).</summary>
    internal static int Emergency(AddonState addon, Line line, double now, Func<double, bool> pay)
    {
        int rounds = line.RushRounds;
        if (rounds <= 0 || !pay(EmergencyPrice(addon, line, now))) return 0;
        if (!addon.EmergencyBuys.TryGetValue(line.Key, out var buys)) addon.EmergencyBuys[line.Key] = buys = new List<double>();
        buys.Add(now);
        addon.Deliveries.Add(new Delivery { Line = line.Key, Rounds = rounds, DueHour = now + 24 });
        return rounds;
    }

    /// <summary>Applies due level changes and deliveries; returns the points of upkeep owed by <paramref name="side"/> for <paramref name="dtHours"/>.</summary>
    internal static double Step(AddonState addon, MissileData data, double now, double dtHours, string side)
    {
        foreach (var kv in addon.PendingLevels.Where(p => now >= p.Value.AtHour).ToList())
        {
            addon.ProductionLevel[kv.Key] = kv.Value.Level;
            addon.PendingLevels.Remove(kv.Key);
        }
        foreach (var d in addon.Deliveries.Where(x => now >= x.DueHour).ToList())
        {
            Deliver(addon, d.Line, d.Rounds);
            addon.Deliveries.Remove(d);
        }
        return Lines(data).Where(l => l.Side == side).Sum(l => UpkeepPerDay(addon, l)) * dtHours / 24;
    }

    internal static void Deliver(AddonState addon, string line, int rounds)
    {
        if (line.StartsWith("pool:"))
        {
            var id = line.Substring(5);
            addon.PoolStock.TryGetValue(id, out var n);
            addon.PoolStock[id] = n + rounds;
        }
        else if (line.StartsWith("int:"))
        {
            var key = line.Substring(4);
            addon.InterceptorStock.TryGetValue(key, out var n);
            addon.InterceptorStock[key] = n + rounds;
        }
    }

    /// <summary>Records rounds used (launched or fired as interceptors) for days-of-cover.</summary>
    internal static void Used(AddonState addon, string line, int rounds, double now)
    {
        if (rounds <= 0) return;
        if (!addon.Usage.TryGetValue(line, out var days)) addon.Usage[line] = days = new Dictionary<int, int>();
        int day = (int)Math.Floor(now / 24);
        days.TryGetValue(day, out var n);
        days[day] = n + rounds;
        foreach (var old in days.Keys.Where(d => d < day - 14).ToList()) days.Remove(old);
    }

    /// <summary>Average daily use over the last week (at least a trickle, so cover is finite).</summary>
    internal static double DailyUse(AddonState addon, string line, double now)
    {
        if (!addon.Usage.TryGetValue(line, out var days)) return 0;
        int today = (int)Math.Floor(now / 24);
        return days.Where(kv => kv.Key > today - 7).Sum(kv => kv.Value) / 7.0;
    }

    internal static int Stock(AddonState addon, MissileData data, Line line)
    {
        if (line.Key.StartsWith("pool:") && data.Pools.TryGetValue(line.Key.Substring(5), out var p)) return StrikeAi.Remaining(addon, p);
        if (line.Key.StartsWith("int:") && addon.InterceptorStock.TryGetValue(line.Key.Substring(4), out var n)) return (int)n;
        return 0;
    }

    /// <summary>Days of cover: stock over net daily use (use minus production); infinite when production keeps up.</summary>
    internal static double CoverDays(AddonState addon, MissileData data, Line line, double now)
    {
        double net = DailyUse(addon, line.Key, now) - PerDay(addon, line);
        return net <= 0 ? double.PositiveInfinity : Stock(addon, data, line) / net;
    }

    /// <summary>Less than a fifth of what the war began with.</summary>
    internal static bool NearlyOut(int stock, int start) => start > 0 && stock < 0.2 * start;

    /// <summary>The AI's (and the production intent's) rule: a stock nearly out goes to full output; raise below <paramref name="low"/> days of cover, lower above <paramref name="high"/>, buy in an emergency below 3.</summary>
    internal static void Manage(AddonState addon, MissileData data, string side, double now, double low, double high, Func<double, bool> pay, Action<string> said = null)
    {
        foreach (var line in Lines(data).Where(l => l.Side == side))
        {
            double cover = CoverDays(addon, data, line, now);
            int level = addon.PendingLevels.TryGetValue(line.Key, out var pend) ? pend.Level : Level(addon, line.Key);
            // An empty stock is used by nobody, which looks like cover without end: nearly out counts as short, whatever the use.
            bool nearlyOut = NearlyOut(Stock(addon, data, line), line.Start);
            if (nearlyOut)
            {
                if (level < Max) { Request(addon, line.Key, Max, now); said?.Invoke($"{line.Name}: nearly out, production raised to the maximum."); }
            }
            else if (cover < low && level < Max) { Request(addon, line.Key, level + 1, now); said?.Invoke($"{line.Name}: production raised to {level + 1} ({cover:0} days of cover)."); }
            else if (cover > high && level > Normal) { Request(addon, line.Key, level - 1, now); said?.Invoke($"{line.Name}: production lowered to {level - 1}."); }
            if (cover < 3 && !addon.Deliveries.Any(d => d.Line == line.Key) && Emergency(addon, line, now, pay) > 0)
                said?.Invoke($"{line.Name}: emergency buy, {line.RushRounds} rounds tomorrow.");
        }
    }
}
