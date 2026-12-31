using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Contact;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// What airfields can arm. The core gives a field five sorties of EVERY loadout its aircraft have (modern types have a dozen), and counts only
/// classes ("anti-ship missiles"), so 20 F-35s could fly with 120 JSMs of a national stock of 34. For both sides alike:
/// - the weapons stored for aircraft are cut to the campaign's "strikes.airfieldWeaponShare" (not sonobuoys and countermeasures, nor fuel);
///   a campaign already running is brought to it once, and follows when the setting is changed;
/// - missiles with a national stock ("strikes.pools" with "airAmmo") can be loaded only while that stock has them. What aircraft armed or in
///   the air carry is spoken for: the stock itself goes down when they fire (StrikeMissileUse).
/// Ships' reloads in port and carriers' magazines (DeckMissiles) are not touched.
/// </summary>
internal static class AirfieldStocks
{
    private static volatile CampaignState _bound;
    private static double _share = 1;
    private static bool _logged;
    /// <summary>Which aircraft a loadout belongs to: the core asks what a base can arm by loadout alone.</summary>
    private static readonly ConditionalWeakTable<LoadoutSpec, string> TypeOf = new ConditionalWeakTable<LoadoutSpec, string>();
    /// <summary>Counted missiles set aside on a copy of a base's stock while a battle is put together.</summary>
    private static readonly ConditionalWeakTable<BaseStock, Dictionary<string, int>> SetAside = new ConditionalWeakTable<BaseStock, Dictionary<string, int>>();
    /// <summary>Counted missiles that aircraft of other bases take into the battle being put together.</summary>
    [ThreadStatic] private static Dictionary<string, int> _elsewhere;

    private static void Failed(string where, Exception ex)
    {
        if (!_logged) Plugin.Log.LogWarning($"Airfield stocks ({where}): {ex}");
        _logged = true;
    }

    private static CampaignState Current => CampaignSession.Sim?.State ?? _bound;

    private static double ShareFor(CampaignState state) =>
        !Settings.AirfieldStockLimits.Value ? 1 : MissileData.For(state?.Definition?.FilePath)?.AirfieldWeaponShare ?? 1;

    internal static bool IsCut(string key) => key != nameof(SupplyClass.Sonobuoy) && key != nameof(SupplyClass.Countermeasure);

    // ---------------- the cut ----------------

    [HarmonyPatch(typeof(CampaignSim), MethodType.Constructor, typeof(CampaignState), typeof(DynamicCampaignMod.Core.Geo.NavGrid), typeof(IUnitCatalog))]
    internal static class BindPatch
    {
        static void Prefix(CampaignState state)
        {
            _bound = state;
            try { _share = ShareFor(state); } catch (Exception ex) { _share = 1; Failed("campaign", ex); }
        }
    }

    [HarmonyPatch(typeof(Logistics), nameof(Logistics.SetUp))]
    internal static class SetUpPatch
    {
        static void Prefix(CampaignState state)
        {
            try { _share = ShareFor(state); } catch (Exception ex) { _share = 1; Failed("start", ex); }
        }
    }

    [HarmonyPatch(typeof(Logistics), "AddLoad")]
    internal static class AddLoadPatch
    {
        static bool Prefix(BaseStock stock, IUnitCatalog catalog, IEnumerable<KeyValuePair<string, int>> load, int loads, bool aircraft)
        {
            double share = _share;
            if (!aircraft || share >= 1) return true;
            foreach (var w in SupplyClasses.ByClass(catalog, load, true))
                stock.Add(w.Key, IsCut(w.Key) ? (int)Math.Round(w.Value * loads * share) : w.Value * loads);
            return false;
        }
    }

    /// <summary>A new campaign was set up with the share in force.</summary>
    internal static void Begin(CampaignState state, AddonState addon) => addon.AirfieldWeaponShare = ShareFor(state);

    /// <summary>Brings a running campaign's airfields to the share in force.</summary>
    internal static void Settle(CampaignState state, AddonState addon)
    {
        double want = ShareFor(state), have = addon.AirfieldWeaponShare;
        _share = want;
        if (have <= 0 || Math.Abs(want - have) < 1e-6) return;
        double by = want / have;
        foreach (var b in state.Definition.bases.Where(b => b.kind == BaseKind.AirBase))
        {
            // Raised again (the setting switched off), only the goal goes up: the supply brings the rest.
            if (by < 1 && state.Stocks.TryGetValue(b.id, out var stock)) Scale(stock, by);
            if (state.Targets.TryGetValue(b.id, out var target)) Scale(target, by);
        }
        addon.AirfieldWeaponShare = want;
        Plugin.Log.LogInfo($"Airfield weapon stocks brought from {have:P0} to {want:P0} of the base mod's.");
    }

    private static void Scale(BaseStock stock, double by)
    {
        foreach (var key in stock.Ammo.Keys.Where(IsCut).ToList()) stock.Ammo[key] = (int)Math.Round(stock.Ammo[key] * by);
    }

    // ---------------- the national stocks ----------------

    [HarmonyPatch(typeof(DynamicCampaignMod.Game.Units.UnitCatalog), "LoadAircraft")]
    internal static class LoadoutOwners
    {
        static void Postfix(string unitIni, AircraftSpec __result)
        {
            if (__result == null) return;
            foreach (var l in __result.Loadouts.Concat(__result.LaterLoadouts ?? new List<LoadoutSpec>()))
                if (l != null) { TypeOf.Remove(l); TypeOf.Add(l, unitIni); }
        }
    }

    private static void Count(MissileData data, string side, string nation, IEnumerable<KeyValuePair<string, int>> weapons, int times, Dictionary<string, int> into)
    {
        if (weapons == null) return;
        foreach (var w in weapons)
        {
            if (w.Value <= 0 || !data.AirGroups.ContainsKey(w.Key)) continue;
            var pool = data.FiredPool(side, nation, w.Key);
            if (pool != null) into[pool.Id] = (into.TryGetValue(pool.Id, out var n) ? n : 0) + w.Value * times;
        }
    }

    private static string NationOf(CampaignState state, Squadron squadron, string type)
    {
        if (squadron == null) return null;
        var one = squadron.Airframes.FirstOrDefault(a => a.UnitIni == type);
        return one != null ? SquadronRule.NationOf(state, squadron, one) : Flags.OfAircraft(state, squadron, type);
    }

    private static string NationAt(CampaignState state, string baseId, string type) =>
        type == null ? null : NationOf(state, state.Squadrons.FirstOrDefault(s => s.BaseId == baseId && s.Airframes.Any(a => a.UnitIni == type)), type);

    private sealed class Spoken
    {
        public CampaignState State;
        public DateTime Now;
        public int Flights, Pending;
        public Dictionary<string, int> Rounds;
    }

    private static volatile Spoken _spoken;

    /// <summary>Counted missiles on aircraft that are armed or flying.</summary>
    private static Dictionary<string, int> SpokenFor(CampaignState state, MissileData data)
    {
        var known = _spoken;
        if (known != null && ReferenceEquals(known.State, state) && known.Now == state.Now && known.Flights == state.Flights.Count && known.Pending == state.PendingFlights.Count) return known.Rounds;
        var rounds = new Dictionary<string, int>();
        void Add(int squadronId, string side, string type, Dictionary<string, int> weapons)
        {
            if (!weapons.Keys.Any(data.AirGroups.ContainsKey)) return;
            var squadron = state.Squadron(squadronId);
            Count(data, side ?? squadron?.SideId, NationOf(state, squadron, type), weapons, 1, rounds);
        }
        foreach (var f in state.Flights) Add(f.SquadronId, f.SideId, f.UnitIni, f.Weapons);
        foreach (var p in state.PendingFlights) Add(p.SquadronId, null, p.UnitIni, p.Weapons);
        _spoken = new Spoken { State = state, Now = state.Now, Flights = state.Flights.Count, Pending = state.PendingFlights.Count, Rounds = rounds };
        return rounds;
    }

    private static int Of(Dictionary<string, int> counts, string pool) => counts != null && counts.TryGetValue(pool, out var n) ? n : 0;

    /// <summary>Per national stock, what one aircraft with this loadout takes and what is left to load here. Null: nothing it carries is counted.</summary>
    private static List<(PoolDef Pool, int Each, int Left)> Limits(BaseStock stock, LoadoutSpec loadout)
    {
        if (!Settings.AirfieldStockLimits.Value || stock?.BaseId == null || loadout == null || loadout.Weapons.Count == 0) return null;
        var state = Current;
        var data = MissileData.For(state?.Definition?.FilePath);
        if (data == null || !loadout.Weapons.Keys.Any(data.AirGroups.ContainsKey)) return null;
        if (!AddonState.TryGet(state, out var addon) || !addon.Seeded) return null;
        var each = new Dictionary<string, int>();
        Count(data, state.OwnerOf(stock.BaseId), NationAt(state, stock.BaseId, TypeOf.TryGetValue(loadout, out var type) ? type : null), loadout.Weapons, 1, each);
        if (each.Count == 0) return null;
        var spoken = SpokenFor(state, data);
        SetAside.TryGetValue(stock, out var aside);
        return each.Where(e => addon.PoolStock.ContainsKey(e.Key))
            .Select(e => (data.Pools[e.Key], e.Value, Math.Max(0, addon.PoolStock[e.Key] - Of(spoken, e.Key) - Of(aside, e.Key) - Of(_elsewhere, e.Key)))).ToList();
    }

    [HarmonyPatch(typeof(Logistics), nameof(Logistics.CanArm), typeof(BaseStock), typeof(IUnitCatalog), typeof(LoadoutSpec), typeof(int))]
    internal static class CanArmPatch
    {
        static void Postfix(BaseStock stock, LoadoutSpec loadout, ref int __result)
        {
            if (__result <= 0) return;
            try
            {
                var limits = Limits(stock, loadout);
                if (limits != null) foreach (var l in limits) __result = Math.Min(__result, l.Left / l.Each);
            }
            catch (Exception ex) { Failed("arming", ex); }
        }
    }

    [HarmonyPatch(typeof(Logistics), nameof(Logistics.Needs), typeof(BaseStock), typeof(LoadoutSpec), typeof(int))]
    internal static class NeedsPatch
    {
        static void Postfix(BaseStock stock, LoadoutSpec loadout, int count, ref (Dictionary<string, int> Weapons, double FuelT, string Short) __result)
        {
            try
            {
                var limits = Limits(stock, loadout);
                if (limits == null) return;
                foreach (var l in limits.Where(l => l.Left < l.Each * count))
                    __result.Short = (__result.Short == null ? "" : __result.Short + ", ") + $"{l.Pool.Label} in the national stock: {l.Left} of {l.Each * count}";
            }
            catch (Exception ex) { Failed("needs", ex); }
        }
    }

    private static void Aside(BaseStock stock, Dictionary<string, int> rounds)
    {
        if (rounds.Count == 0) return;
        var aside = SetAside.GetOrCreateValue(stock);
        foreach (var r in rounds) aside[r.Key] = Of(aside, r.Key) + r.Value;
    }

    [HarmonyPatch(typeof(Logistics), nameof(Logistics.Reserve))]
    internal static class ReservePatch
    {
        static void Postfix(BaseStock stock, LoadoutSpec loadout, int count)
        {
            if (count <= 0) return;
            try
            {
                var state = Current;
                if (stock?.BaseId == null || state == null || state.Stocks.TryGetValue(stock.BaseId, out var real) && ReferenceEquals(real, stock)) return; // copies only
                var limits = Limits(stock, loadout);
                if (limits != null) Aside(stock, limits.ToDictionary(l => l.Pool.Id, l => l.Each * count));
            }
            catch (Exception ex) { Failed("reserve", ex); }
        }
    }

    [HarmonyPatch(typeof(BaseStock), nameof(BaseStock.Copy))]
    internal static class CopyPatch
    {
        static void Postfix(BaseStock __instance, BaseStock __result)
        {
            if (SetAside.TryGetValue(__instance, out var aside)) Aside(__result, aside);
        }
    }

    /// <summary>What aircraft that take off for this battle from fields other than <paramref name="baseId"/> carry (null: from any field).</summary>
    private static Dictionary<string, int> TakenBy(CampaignState state, MissileData data, IUnitCatalog catalog, BattlePlan plan, string baseId)
    {
        var rounds = new Dictionary<string, int>();
        foreach (var u in plan.Units.Where(u => u.Flight == null && u.Armed == null && u.Squadron?.BaseId != null && u.Airframe != null && u.Squadron.BaseId != baseId))
            Count(data, u.SideId, NationOf(state, u.Squadron, u.UnitIni), catalog.Aircraft(u.UnitIni)?.Loadout(u.LoadoutName)?.Weapons, 1, rounds);
        return rounds;
    }

    [HarmonyPatch(typeof(Battles), "AddSortie")]
    internal static class SortiePatch
    {
        static void Prefix(CampaignState ____state, IUnitCatalog ____catalog, BattlePlan plan, AirfieldSortie sortie)
        {
            try
            {
                var data = Settings.AirfieldStockLimits.Value ? MissileData.For(____state.Definition?.FilePath) : null;
                if (data != null) _elsewhere = TakenBy(____state, data, ____catalog, plan, sortie.Squadron.BaseId);
            }
            catch (Exception ex) { Failed("sorties", ex); }
        }

        static void Finalizer() => _elsewhere = null;
    }

    /// <summary>The battle screen: what is picked at the other fields is spoken for here.</summary>
    [HarmonyPatch(typeof(DeploymentViewModel), "LeftFor")]
    internal static class LeftForPatch
    {
        static void Postfix(DeploymentViewModel __instance, AirfieldRow row, CampaignSim ____sim, BaseStock __result)
        {
            try
            {
                var state = ____sim.State;
                var data = Settings.AirfieldStockLimits.Value ? MissileData.For(state.Definition?.FilePath) : null;
                if (data == null) return;
                var rounds = new Dictionary<string, int>();
                foreach (var r in __instance.Airfields.Where(r => r != row && r.Armed == null && r.Squadron.BaseId != row.Squadron.BaseId && r.SelectedCount > 0 && r.SelectedLoadout != null))
                    Count(data, r.Squadron.SideId, NationOf(state, r.Squadron, r.UnitIni), ____sim.Catalog.Aircraft(r.UnitIni)?.Loadout(r.SelectedLoadout)?.Weapons, r.SelectedCount, rounds);
                Aside(__result, rounds);
            }
            catch (Exception ex) { Failed("battle screen", ex); }
        }
    }

    /// <summary>
    /// Airfields in a battle rearm and launch from a magazine like a carrier's: it gets a count of these missiles too (the game does the rest, see
    /// DeckMissiles.Mark). What the national stock has left is shared between a side's fields in the battle.
    /// </summary>
    [HarmonyPatch(typeof(Battles), nameof(Battles.PlaceFields))]
    internal static class FieldsPatch
    {
        static void Postfix(CampaignState ____state, IUnitCatalog ____catalog, BattlePlan plan)
        {
            if (!Settings.AirfieldStockLimits.Value || plan == null) return;
            try
            {
                var state = ____state;
                var data = MissileData.For(state.Definition?.FilePath);
                if (data == null || !AddonState.TryGet(state, out var addon) || !addon.Seeded) return;
                var uses = new List<(BattleUnit Field, string Group, string Pool)>();
                foreach (var field in plan.Units.Where(u => u.Kind == BattleUnitKind.Field && u.Magazine != null && u.BaseId != null))
                    foreach (var type in state.Squadrons.Where(s => s.SideId == field.SideId && BattleFields.FieldOf(state.Definition, s.BaseId)?.id == field.BaseId)
                                 .SelectMany(s => s.Airframes.Select(a => (Type: a.UnitIni, Squadron: s))).GroupBy(x => (x.Type, x.Squadron)).Select(g => g.Key))
                        foreach (var ammo in (____catalog.Aircraft(type.Type)?.Loadouts ?? new List<LoadoutSpec>()).SelectMany(l => l.Weapons.Where(w => w.Value > 0).Select(w => w.Key)).Distinct())
                            if (data.AirGroups.TryGetValue(ammo, out var group) && data.FiredPool(field.SideId, NationOf(state, type.Squadron, type.Type), ammo) is PoolDef pool && addon.PoolStock.ContainsKey(pool.Id))
                                uses.Add((field, group, pool.Id));
                if (uses.Count == 0) return;
                var spoken = SpokenFor(state, data);
                var taken = TakenBy(state, data, ____catalog, plan, null);
                foreach (var field in uses.Distinct().ToList().GroupBy(u => (u.Field, u.Group)))
                {
                    int left = 0;
                    foreach (var u in field)
                    {
                        int all = Math.Max(0, addon.PoolStock[u.Pool] - Of(spoken, u.Pool) - Of(taken, u.Pool));
                        var sharing = uses.Where(x => x.Pool == u.Pool).Select(x => x.Field).Distinct().ToList();
                        left += all / sharing.Count + (sharing.IndexOf(u.Field) < all % sharing.Count ? 1 : 0);
                    }
                    // Aircraft that stand there armed have theirs aboard, and the game takes them out of the count as they launch.
                    foreach (var ready in field.Key.Field.ParkedReady)
                        left += (____catalog.Aircraft(ready.UnitIni)?.Loadout(ready.LoadoutName)?.Weapons ?? new Dictionary<string, int>())
                            .Where(w => data.AirGroups.TryGetValue(w.Key, out var g) && g == field.Key.Group).Sum(w => w.Value) * ready.Airframes.Count;
                    field.Key.Field.Magazine.Stores[field.Key.Group] = left;
                    field.Key.Field.Magazine.FullStores[field.Key.Group] = left;
                }
            }
            catch (Exception ex) { Failed("battle", ex); }
        }
    }

    /// <summary>Air Ops: a loadout's card says what the nation has left of its counted missiles.</summary>
    [HarmonyPatch(typeof(AirOpsList), nameof(AirOpsList.WeaponsLine))]
    internal static class CardPatch
    {
        static void Postfix(LoadoutSpec loadout, ref string __result)
        {
            if (!Settings.AirfieldStockLimits.Value) return;
            try
            {
                var state = Current;
                var data = MissileData.For(state?.Definition?.FilePath);
                if (data == null || !loadout.Weapons.Keys.Any(data.AirGroups.ContainsKey) || !AddonState.TryGet(state, out var addon) || !addon.Seeded) return;
                string type = TypeOf.TryGetValue(loadout, out var t) ? t : null;
                var squadron = state.Squadrons.FirstOrDefault(s => s.SideId == state.PlayerSideId && s.Airframes.Any(a => a.UnitIni == type));
                var each = new Dictionary<string, int>();
                Count(data, state.PlayerSideId, NationOf(state, squadron, type), loadout.Weapons, 1, each);
                var spoken = SpokenFor(state, data);
                foreach (var id in each.Keys.Where(addon.PoolStock.ContainsKey))
                    __result += $" · national stock: {Math.Max(0, addon.PoolStock[id] - Of(spoken, id))} {data.Pools[id].Label}";
            }
            catch (Exception ex) { Failed("card", ex); }
        }
    }
}
