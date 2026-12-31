using System;
using DynamicCampaignMod.Core.State;
using System.Linq;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// Missile and interceptor supply: national stocks grow with daily production; brigades reload from their
/// missile stock (MissileWar.Reload); batteries reload from their nation's interceptor stock (or the side's
/// supplier, US or Russia) at a few rounds an hour, and a knocked-out battery is back in service after ten days.
/// </summary>
internal static class Supply
{
    internal static void Step(DynamicCampaignMod.Core.Sim.CampaignSim sim, AddonState addon, MissileData data, double now)
    {
        if (addon.InterceptorStock.Count == 0)
        {
            foreach (var st in data.InterceptorStocks) addon.InterceptorStock[st.Key] = st.Stock;
            addon.RehearsalRefunded = addon.ReservesRaised = true; // a new campaign: nothing to give back
        }
        // Ships and batteries start the war loaded: their first fill is the opening outfit, not drawn from the reserve.
        // A campaign started before this rule had its reserve drained by that fill: give it back once, while still young.
        if (!addon.OutfitRefunded)
        {
            addon.OutfitRefunded = true;
            if (Outfitting(sim.State))
            {
                addon.ReservesRaised = true; // filled up to today's figure
                foreach (var st in data.InterceptorStocks)
                {
                    addon.InterceptorStock.TryGetValue(st.Key, out var have);
                    if (have < st.Stock) addon.InterceptorStock[st.Key] = st.Stock;
                }
            }
        }
        // DCM 1.0.6 rehearses each port's loading on copies of its ships, and the add-on took those rounds out of the national
        // stocks too, until they were empty. Every stock below its starting level, both sides alike, gets back once what was
        // counted as loaded (ships really loaded very little of it), up to the starting level plus normal production since.
        if (!addon.RehearsalRefunded)
        {
            addon.RehearsalRefunded = addon.ReservesRaised = true; // the refund goes by today's figure
            var back = new System.Collections.Generic.List<string>();
            foreach (var st in data.InterceptorStocks)
            {
                addon.InterceptorStock.TryGetValue(st.Key, out var have);
                int used = addon.Usage.TryGetValue("int:" + st.Key, out var days) ? days.Values.Sum() : 0;
                addon.Usage.Remove("int:" + st.Key); // it counted the rehearsals
                if (have >= st.Stock) continue;
                double fair = Refund(have, used, st.Stock, data.DailyProduction(st), (sim.State.Now - sim.State.Definition.start).TotalDays);
                addon.InterceptorStock[st.Key] = fair;
                Plugin.Log.LogInfo($"Interceptor stock {st.Key}: {have:0} -> {fair:0} ({used} counted as loaded, mostly by port rehearsals).");
                if (st.Side == sim.State.PlayerSideId) back.Add($"{st.Nation?.Replace('_', ' ')} {st.Name} {have:0} to {fair:0}");
            }
            if (back.Count > 0)
                sim.State.Tell(sim.State.PlayerSideId, "National interceptor stocks put right after a counting error: " + string.Join(", ", back) + ".", MessageKind.Supply, MessageLevel.Notice);
        }
        if (!addon.ReservesRaised)
        {
            addon.ReservesRaised = true;
            var more = new System.Collections.Generic.List<string>();
            foreach (var st in data.InterceptorStocks.Where(x => x.StockWas > 0 && x.Stock > x.StockWas))
            {
                addon.InterceptorStock.TryGetValue(st.Key, out var have);
                addon.InterceptorStock[st.Key] = have + st.Stock - st.StockWas;
                if (st.Side == sim.State.PlayerSideId) more.Add($"{st.Nation?.Replace('_', ' ')} {st.Name} +{st.Stock - st.StockWas}");
            }
            if (more.Count > 0)
                sim.State.Tell(sim.State.PlayerSideId, "Interceptors released from the national reserves: " + string.Join(", ", more) + ".", MessageKind.Supply, MessageLevel.Notice);
        }
        foreach (var p in data.Pools.Values) // a stock added to the campaign after this war began
            if (!addon.PoolStock.ContainsKey(p.Id)) addon.PoolStock[p.Id] = p.JoinStock;
        if (addon.LastProductionHour <= 0) addon.LastProductionHour = now;
        double dt = now - addon.LastProductionHour;
        if (dt <= 0) return;
        addon.LastProductionHour = now;
        Upkeep(sim, addon, data, now, dt);

        foreach (var p in data.Pools.Values)
        {
            int made = Make(addon, "pool:" + p.Id, data.DailyProduction(p) * Production.Level(addon, "pool:" + p.Id) / (double)Production.Normal * dt / 24 * Staff.CommanderEffects.OutputFactor(p.Side));
            if (made > 0) { addon.PoolStock.TryGetValue(p.Id, out var n); addon.PoolStock[p.Id] = n + made; }
        }
        foreach (var st in data.InterceptorStocks)
        {
            int made = Make(addon, "int:" + st.Key, data.DailyProduction(st) * Production.Level(addon, "int:" + st.Key) / (double)Production.Normal * dt / 24 * Staff.CommanderEffects.OutputFactor(st.Side));
            if (made > 0) { addon.InterceptorStock.TryGetValue(st.Key, out var n); addon.InterceptorStock[st.Key] = n + made; }
        }

        foreach (var b in addon.Batteries)
        {
            if (Captured(sim.State, b))
            {
                // Lost with its base: no fire and no reloads while the other side holds it, and 10 days to set up again after.
                b.Destroyed = true;
                b.RepairedAtHour = now + 10 * 24;
                foreach (var k in b.Rounds.Keys.ToList()) b.Rounds[k] = 0;
                continue;
            }
            if (b.Destroyed)
            {
                if (b.RepairedAtHour > 0 && now >= b.RepairedAtHour) { b.Destroyed = false; b.RepairedAtHour = 0; }
                continue;
            }
            if (!data.BatteryKits.TryGetValue(b.Unit, out var kit)) continue;
            double allowance = data.BatteryReloadPerHour * dt;
            foreach (var kv in kit)
            {
                b.Rounds.TryGetValue(kv.Key, out var have);
                int need = kv.Value - have;
                if (need <= 0 || allowance < 1) continue;
                var st = data.StockFor(b.Side, b.Nation, kv.Key);
                if (st == null)
                {
                    // No national stock for this interceptor: reloads are bought, a few full magazines a month.
                    data.BoughtReloadsPerMonth.TryGetValue(b.Nation ?? "", out var perMonth);
                    int bought = Make(addon, $"bty:{b.Id}:{kv.Key}", kv.Value * Math.Max(0.5, perMonth) / (30 * 24) * dt);
                    if (bought > 0) b.Rounds[kv.Key] = Math.Min(kv.Value, have + bought);
                    continue;
                }
                int national = Available(data, addon.InterceptorStock, st);
                bool outfit = Outfitting(sim.State);
                int take = (int)Math.Min(Math.Min(need, Math.Floor(allowance)), outfit ? need : national);
                if (take <= 0) continue;
                b.Rounds[kv.Key] = have + take;
                if (outfit) { allowance -= take; continue; }
                Spend(data, addon.InterceptorStock, st, take, (from, n) => Production.Used(addon, "int:" + from.Key, n, now));
                allowance -= take;
            }
        }
    }

    internal static double Refund(double have, int counted, int start, double perDay, double days) =>
        Math.Max(start, Math.Floor(Math.Min(have + counted, start + perDay * Math.Max(0, days))));

    /// <summary>The same missile's other national stocks on that side, the fullest first (none when allies don't share).</summary>
    private static System.Collections.Generic.IEnumerable<InterceptorStockDef> Lenders(MissileData data, System.Collections.Generic.Dictionary<string, double> stocks, InterceptorStockDef st) =>
        !Settings.ShareInterceptors.Value ? Enumerable.Empty<InterceptorStockDef>()
            : data.InterceptorStocks.Where(x => x.Side == st.Side && x.Ammo == st.Ammo && x.Key != st.Key).OrderByDescending(x => Whole(stocks, x)).ToList();

    /// <summary>The battery's base is in the other side's hands.</summary>
    internal static bool Captured(CampaignState state, Battery b)
    {
        string owner = b.BaseId == null ? null : state.OwnerOf(b.BaseId);
        return owner != null && owner != b.Side;
    }

    private static int Whole(System.Collections.Generic.Dictionary<string, double> stocks, InterceptorStockDef st) =>
        stocks.TryGetValue(st.Key, out var n) ? (int)Math.Max(0, Math.Floor(n)) : 0;

    /// <summary>Whole rounds this nation can draw on: its own stock, and its allies' when they share.</summary>
    internal static int Available(MissileData data, System.Collections.Generic.Dictionary<string, double> stocks, InterceptorStockDef st) =>
        Whole(stocks, st) + Lenders(data, stocks, st).Sum(x => Whole(stocks, x));

    /// <summary>Takes rounds out of the nation's own stock first, then the fullest ally's, telling <paramref name="used"/> which stock gave them.</summary>
    internal static void Spend(MissileData data, System.Collections.Generic.Dictionary<string, double> stocks, InterceptorStockDef st, int rounds, Action<InterceptorStockDef, int> used)
    {
        foreach (var from in new[] { st }.Concat(Lenders(data, stocks, st)))
        {
            int n = Math.Min(rounds, Whole(stocks, from));
            if (n <= 0) continue;
            stocks[from.Key] -= n;
            used?.Invoke(from, n);
            rounds -= n;
            if (rounds <= 0) return;
        }
    }

    /// <summary>The first two days of a campaign: magazines filled then are the opening outfit, free of the national reserve.</summary>
    internal static bool Outfitting(CampaignState state) => (state.Now - state.Definition.start).TotalHours < 48;

    /// <summary>Production upkeep in points, charged as whole points come due; AI sides also set their own levels once a day.</summary>
    private static void Upkeep(DynamicCampaignMod.Core.Sim.CampaignSim sim, AddonState addon, MissileData data, double now, double dt)
    {
        var state = sim.State;
        foreach (var side in state.Definition.sides.Select(s => s.id))
        {
            double owed = Production.Step(addon, data, now, dt, side);
            string key = "upkeep:" + side;
            addon.ProductionCarry.TryGetValue(key, out var carry);
            carry += owed;
            int whole = (int)Math.Floor(carry);
            if (whole > 0)
            {
                if (Staff.Economy2027.TryPay(state, side, whole)) carry -= whole;
                else
                {
                    // Cannot pay: the dearest raised line drops one level.
                    var line = Production.Lines(data).Where(l => l.Side == side && Production.Level(addon, l.Key) > Production.Normal)
                        .OrderByDescending(l => Production.UpkeepPerDay(addon, l)).FirstOrDefault();
                    if (line != null)
                    {
                        Production.Request(addon, line.Key, Production.Level(addon, line.Key) - 1, now);
                        if (state.IsPlayerSide(side))
                            state.Tell(side, $"Not enough points for munitions upkeep: {line.Name} production cut by one level.",
                                DynamicCampaignMod.Core.State.MessageKind.Economy, DynamicCampaignMod.Core.State.MessageLevel.Notice);
                    }
                    carry = 0;
                }
            }
            addon.ProductionCarry[key] = carry;

            if (!state.IsPlayerSide(side) && Math.Floor(now / 24) != Math.Floor((now - dt) / 24))
                Production.Manage(addon, data, side, now, 10, 30, cost => Staff.Economy2027.TryPay(state, side, cost));
        }
    }

    /// <summary>Adds fractional production to the carry and returns the whole rounds now finished.</summary>
    private static int Make(AddonState addon, string key, double amount)
    {
        addon.ProductionCarry.TryGetValue(key, out var carry);
        carry += Math.Max(0, amount);
        int whole = (int)Math.Floor(carry);
        addon.ProductionCarry[key] = carry - whole;
        return whole;
    }

    /// <summary>A short "stocks" line for one side, for the intelligence summary.</summary>
    internal static string StocksLine(AddonState addon, MissileData data, string side)
    {
        var interceptors = data.InterceptorStocks.Where(s => s.Side == side)
            .GroupBy(s => s.Name ?? s.Ammo)
            .Select(g => $"{g.Key} {g.Sum(s => addon.InterceptorStock.TryGetValue(s.Key, out var n) ? (int)n : 0)}");
        var missiles = data.Pools.Values.Where(p => p.Side == side)
            .Select(p => (p, n: StrikeAi.Remaining(addon, p)))
            .Where(x => x.n > 0).OrderByDescending(x => x.n).Take(6)
            .Select(x => $"{x.p.Label} {x.n}");
        return $"Interceptors in reserve: {string.Join(", ", interceptors)}. Missiles: {string.Join(", ", missiles)}.";
    }
}
