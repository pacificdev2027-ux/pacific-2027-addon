using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// Ships reload their scarce interceptors (SM-3, SM-6, HHQ-9 and the rest of the campaign's interceptor stocks) only as far
/// as their nation's stock allows. The core refills a ship's magazine from the base's surface-to-air pool, in port and from
/// replenishment ships alike (Logistics.SupplyShips), 6 rounds an hour, what the ship lacks most first. Rounds the nation
/// does not have are shown to it as already aboard while it loads, so those 6 go to what can be had (a ship short of SM-3s
/// otherwise never got her Tomahawks); what it did load is taken out of the national stock.
/// The core also rehearses the loading of a whole port on copies of its ships to tell when they are full (Logistics.Trial,
/// from DCM 1.0.6): those draw on a copy of the national stock, never on the stock itself.
/// </summary>
[HarmonyPatch(typeof(Logistics), "SupplyShips")]
internal static class ShipReloadPatch
{
    private const int PerHour = 6; // the core's own rounds an hour for one ship

    [ThreadStatic] private static Dictionary<string, double> _rehearsal;
    [ThreadStatic] private static Dictionary<string, int> _rehearsalPools;

    internal sealed class Loading
    {
        public Hull Hull;
        public string Key;
        public InterceptorStockDef Stock;
        public int Before, Hidden;
    }

    internal sealed class Before
    {
        public AddonState Addon;
        public MissileData Data;
        public Dictionary<string, double> National;
        public Dictionary<string, int> Pools;
        public bool Real;
        public List<Loading> Loads = new List<Loading>();
    }

    static void Prefix(Logistics __instance, TaskForce taskForce, out Before __state)
    {
        __state = null;
        var b = new Before();
        try
        {
            var state = __instance._state;
            var data = MissileData.For(state.Definition?.FilePath);
            if (data == null || taskForce == null) return;
            if (Supply.Outfitting(state)) return; // the opening outfit is free of the national reserve
            b.Addon = AddonState.For(state);
            b.Data = data;
            b.Real = _rehearsal == null && state.TaskForces.Contains(taskForce);
            b.National = b.Real ? b.Addon.InterceptorStock : _rehearsal ?? new Dictionary<string, double>(b.Addon.InterceptorStock);
            b.Pools = b.Real ? b.Addon.PoolStock : _rehearsalPools ?? new Dictionary<string, int>(b.Addon.PoolStock);
            var left = new Dictionary<string, int>();
            foreach (var hull in taskForce.Ships)
                foreach (var (key, need, st) in Wants(__instance, data, taskForce, hull))
                {
                    string pile = st.Pool == null && Settings.ShareInterceptors.Value ? st.Side + "|" + st.Ammo : st.Key;
                    if (!left.TryGetValue(pile, out int have)) have = Available(data, b.National, b.Pools, st);
                    int give = Math.Min(Math.Min(need, PerHour), have);
                    left[pile] = have - give;
                    var l = new Loading { Hull = hull, Key = key, Stock = st, Before = Logistics.Aboard(hull, key), Hidden = need - give };
                    b.Loads.Add(l);
                    if (l.Hidden > 0) hull.Ammo[key] = l.Before + l.Hidden;
                }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Ship reload (before): " + ex.Message); }
        if (b.Loads.Count > 0) __state = b;
    }

    // A finalizer, so that what was shown as aboard is taken off again even if the core's loading failed.
    static void Finalizer(Logistics __instance, Before __state)
    {
        if (__state == null) return;
        try
        {
            foreach (var l in __state.Loads)
            {
                int after = Math.Max(l.Before, Logistics.Aboard(l.Hull, l.Key) - l.Hidden);
                if (l.Hidden > 0) l.Hull.Ammo[l.Key] = after;
                int added = after - l.Before;
                if (added <= 0) continue;
                double now = MissileWar.Hour(__instance._state);
                if (l.Stock.Pool != null)
                {
                    __state.Pools[l.Stock.Pool] = Math.Max(0, Available(__state.Data, null, __state.Pools, l.Stock) - added);
                    if (__state.Real) Production.Used(__state.Addon, l.Stock.Key, added, now);
                    continue;
                }
                Supply.Spend(__state.Data, __state.National, l.Stock, added, (from, n) => { if (__state.Real) Production.Used(__state.Addon, "int:" + from.Key, n, now); });
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Ship reload (after): " + ex.Message); }
    }

    /// <summary>The core's rehearsal of a port's loading (absent before DCM 1.0.6) works on its own copy of the national stock.</summary>
    [HarmonyPatch]
    internal static class RehearsalPatch
    {
        static readonly MethodInfo Method = AccessTools.Method(typeof(Logistics), "Trial", new[] { typeof(string) });
        static bool Prepare() => Method != null;
        static MethodBase TargetMethod() => Method;

        static void Prefix(Logistics __instance)
        {
            try
            {
                var addon = AddonState.For(__instance._state);
                _rehearsalPools = new Dictionary<string, int>(addon.PoolStock);
                _rehearsal = new Dictionary<string, double>(addon.InterceptorStock);
            }
            catch (Exception ex) { _rehearsal = null; _rehearsalPools = null; Plugin.Log.LogWarning("Ship reload (rehearsal): " + ex.Message); }
        }

        static void Finalizer() { _rehearsal = null; _rehearsalPools = null; }
    }

    /// <summary>"Waiting for stock" names the scarce interceptor when the port's own shelves are not what is empty.</summary>
    [HarmonyPatch(typeof(Logistics), nameof(Logistics.Schedules))]
    internal static class WaitingPatch
    {
        static void Postfix(Logistics __instance, Dictionary<TaskForce, PortSchedule> __result)
        {
            try
            {
                foreach (var kv in __result)
                {
                    if (kv.Value != null) NameShips(__instance, kv.Key, kv.Value);
                    if (kv.Value == null || kv.Value.WaitingFor != null || !kv.Value.Ships.Any(s => s.AmmoWaits)) continue;
                    var names = Short(__instance, kv.Key);
                    if (names.Count > 0) kv.Value.WaitingFor = string.Join(", ", names) + (Settings.ShareInterceptors.Value ? " in any allied stock" : " in the national stock");
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Ship reload (waiting): " + ex.Message); }
        }
    }

    /// <summary>Each waiting ship names the scarce interceptors it lacks, after what the port's own shelves lack.</summary>
    private static void NameShips(Logistics logistics, TaskForce group, PortSchedule schedule)
    {
        foreach (var s in schedule.Ships.Where(s => s.AmmoWaits && s.Ship != null))
        {
            var had = (s.AmmoWaitsFor ?? "").Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries);
            var all = had.Concat(Short(logistics, group, s.Ship)).Distinct().ToList();
            if (all.Count > had.Length) s.AmmoWaitsFor = string.Join(", ", all);
        }
    }

    /// <summary>The scarce interceptors this group (or one ship of it) lacks and its nation has none left of.</summary>
    internal static List<string> Short(Logistics logistics, TaskForce group, Hull only = null)
    {
        var state = logistics._state;
        var data = MissileData.For(state.Definition?.FilePath);
        if (data == null || group == null || Supply.Outfitting(state)) return new List<string>();
        var addon = AddonState.For(state);
        return group.Ships.Where(h => only == null || h == only).SelectMany(h => Wants(logistics, data, group, h)).Where(w => Available(data, addon.InterceptorStock, addon.PoolStock, w.Stock) <= 0)
            .Select(w => w.Stock.Name ?? w.Stock.Ammo).Distinct().ToList();
    }

    private static List<(string Key, int Need, InterceptorStockDef Stock)> Wants(Logistics logistics, MissileData data, TaskForce group, Hull hull)
    {
        var list = new List<(string, int, InterceptorStockDef)>();
        var spec = logistics._catalog.Ship(hull.UnitIni);
        if (spec == null) return list;
        foreach (var e in Logistics.FullLoad(spec, hull))
        {
            int need = e.Value - Logistics.Aboard(hull, e.Key);
            if (need <= 0) continue;
            var st = data.ShipStockFor(group.SideId, hull.Nation ?? group.Nation, e.Key);
            if (st != null) list.Add((e.Key, need, st));
        }
        return list;
    }

    private static int Available(MissileData data, Dictionary<string, double> national, Dictionary<string, int> pools, InterceptorStockDef st) =>
        st.Pool != null ? (pools.TryGetValue(st.Pool, out var n) ? Math.Max(0, n) : 0) : Supply.Available(data, national, st);

    /// <summary>
    /// Ships that join the war later (built, replaced, convoy escorts, reinforcement groups, hidden submarines) arrive with full magazines. What a
    /// missile stock limits ("limitShips") comes out of that stock too, and they sail without what it does not have.
    /// </summary>
    [HarmonyPatch]
    internal static class NewShipsPatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var (type, name) in new[] { (typeof(Shipyards), "DeliverShip"), (typeof(Shipyards), "Replace"), (typeof(DynamicCampaignMod.Core.Sim.Supply), "AddEscort"), (typeof(DynamicCampaignMod.Core.AI.Cast), "Make"), (typeof(DynamicCampaignMod.Core.AI.HiddenSubs), "Make") })
            {
                var m = AccessTools.Method(type, name);
                if (m != null) yield return m;
                else Plugin.Log.LogWarning($"New ships and missile stocks: {type.Name}.{name} not found.");
            }
        }

        static void Prefix(CampaignState ____state, out HashSet<int> __state) =>
            __state = new HashSet<int>(____state.TaskForces.SelectMany(t => t.Ships).Select(h => h.Id));

        static void Postfix(CampaignState ____state, HashSet<int> __state, object[] __args)
        {
            try
            {
                var data = MissileData.For(____state.Definition?.FilePath);
                if (data == null || Supply.Outfitting(____state)) return;
                // A convoy gets its escort before it is on the map itself.
                var groups = ____state.TaskForces.Concat(__args.OfType<TaskForce>()).Distinct().ToList();
                foreach (var t in groups)
                    foreach (var h in t.Ships.Where(x => !__state.Contains(x.Id))) Draw(____state, data, t, h);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("New ships and missile stocks: " + ex.Message); }
        }

        private static void Draw(CampaignState state, MissileData data, TaskForce group, Hull hull)
        {
            var addon = AddonState.For(state);
            foreach (var key in hull.Ammo.Keys.ToList())
            {
                var st = data.ShipStockFor(group.SideId, hull.Nation ?? group.Nation, key);
                if (st?.Pool == null || hull.Ammo[key] <= 0) continue;
                int full = hull.Ammo[key], have = Available(data, null, addon.PoolStock, st), take = Math.Min(full, have);
                hull.Ammo[key] = take;
                addon.PoolStock[st.Pool] = have - take;
                Production.Used(addon, st.Key, take, MissileWar.Hour(state));
                Plugin.Log.LogInfo($"New ship {hull.Name}: {take} of {full} {st.Name}, {have - take} left in {st.Nation}'s stock.");
            }
        }
    }

    /// <summary>Rounds of this national stock aboard the side's ships now.</summary>
    internal static int Aboard(CampaignState state, InterceptorStockDef st) =>
        state.TaskForces.Where(t => t.SideId == st.Side).SelectMany(t => t.Ships)
            .Where(h => (h.Nation ?? st.Nation) == st.Nation).Sum(h => Keys(h, st).Sum(k => h.Ammo.TryGetValue(k, out var n) ? n : 0));

    private static IEnumerable<string> Keys(Hull hull, InterceptorStockDef st) =>
        hull.Ammo.Keys.Where(k => k.StartsWith(st.Ammo, StringComparison.Ordinal)).ToList();
}
