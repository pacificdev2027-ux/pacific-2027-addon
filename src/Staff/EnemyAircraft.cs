using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// The core gives an AI side its lost aircraft back for nothing: a field up to a quarter of its starting strength a day, for
/// ever, and a carrier in a depot port her whole wing. Here each type has one reserve (a share of its starting number) that
/// comes in over some weeks, and after it only what the factories make. The core still decides where and when they join
/// (24 h without a loss, the field supplied and not watched); this only says how many there are.
/// Numbers: "strikes.enemyAircraft" of the campaign file.
/// </summary>
internal static class EnemyAircraft
{
    private static EnemyAircraftDef Rules(CampaignState state, string side) =>
        Settings.EnemyAircraftLimit.Value && state != null && !state.IsPlayerSide(side) && CommanderEffects.IsOurs(state.Definition?.id)
            ? MissileData.For(state.Definition.FilePath)?.EnemyAircraft : null;

    private static string Key(string side, string type) => side + "|" + type;

    private static double Hour(CampaignState state) => (state.Now - new DateTime(2000, 1, 1, 0, 0, 0, state.Now.Kind)).TotalHours;

    /// <summary>Aircraft of the type ready to join now (whole ones), after adding what has come in since the last look.
    /// Nothing comes in while none are missing, and no more than a few days' worth waits.</summary>
    private static AircraftReserve Ready(CampaignState state, EnemyAircraftDef def, string side, string type, Func<int> start)
    {
        var reserves = AddonState.For(state).AircraftReserves;
        double now = Hour(state);
        if (!reserves.TryGetValue(Key(side, type), out var r))
        {
            int n = Math.Max(1, start());
            reserves[Key(side, type)] = r = new AircraftReserve { Start = n, Left = n * def.ReserveShare, At = now };
        }
        def.Accrue(r, now);
        return r;
    }

    private static int CarrierStart(CampaignSimView v, string side, string type) =>
        v.State.TaskForces.Where(t => t.SideId == side).SelectMany(t => t.Ships).Sum(h =>
            v.Catalog.Ship(h.UnitIni) is ShipSpec s && CarrierWings.Tracked(s, h) ? CarrierWings.Full(s, h).Where(g => g.Aircraft == type).Sum(g => g.Count) : 0);

    private struct CampaignSimView { public CampaignState State; public IUnitCatalog Catalog; }

    private static int Start(CampaignSimView v, string side, string type)
    {
        int land = v.State.AiSides.TryGetValue(side, out var ai) ? ai.Squadrons.Values.Where(q => q.Type == type).Sum(q => q.Start) : 0;
        return land + CarrierStart(v, side, type);
    }

    /// <summary>Land fields: for the length of the core's step each squadron's full strength is what it has plus its share of
    /// the aircraft ready, so the core hands out no more than that.</summary>
    [HarmonyPatch(typeof(Cast), nameof(Cast.AircraftBack))]
    internal static class FieldsPatch
    {
        internal sealed class Before
        {
            public List<(SquadronRecord Record, int Start)> Starts = new List<(SquadronRecord, int)>();
            public List<(Squadron Squadron, string Type, int Count)> Had = new List<(Squadron, string, int)>();
            public EnemyAircraftDef Def;
        }

        static void Prefix(Cast __instance, CampaignState ____state, IUnitCatalog ____catalog, string sideId, SideAiState ai, double backHours, out Before __state)
        {
            __state = null;
            var def = Rules(____state, sideId);
            if (def == null) return;
            var before = new Before { Def = def };
            var view = new CampaignSimView { State = ____state, Catalog = ____catalog };
            __instance.CountDetachments(sideId);
            var short_ = new List<(Squadron Q, SquadronRecord R, int Has)>();
            foreach (var q in ____state.Squadrons)
            {
                if (q.SideId != sideId || !ai.Squadrons.TryGetValue(q.Id, out var r)) continue;
                int has = __instance.Aircraft(q);
                if (has < r.Start) short_.Add((q, r, has));
            }
            // Starting numbers are read before any is changed.
            var ready = short_.Select(x => x.R.Type).Distinct().ToDictionary(t => t, t => (int)Math.Floor(Ready(____state, def, sideId, t, () => Start(view, sideId, t)).Waiting));
            __state = before;
            foreach (var (q, r, has) in short_.OrderByDescending(x => (x.R.Start - x.Has) / (double)x.R.Start).ThenBy(x => x.Q.Id))
            {
                before.Starts.Add((r, r.Start));
                before.Had.Add((q, r.Type, q.Airframes.Count));
                var field = ____state.Base(q.BaseId);
                bool open = field != null && ____state.OwnerOf(field.id) == sideId && !Cast.Starved(____state, field) && __instance.PortRefusal(field, aircraft: true) == null
                            && !(ai.FieldLostAt.TryGetValue(field.id, out var lost) && (____state.Now - lost).TotalHours < backHours);
                int give = open ? Math.Min(r.Start - has, ready[r.Type]) : 0;
                ready[r.Type] -= give;
                r.Start = has + give;
            }
        }

        static void Finalizer(CampaignState ____state, string sideId, Before __state)
        {
            if (__state == null) return;
            foreach (var (record, start) in __state.Starts) record.Start = start;
            var reserves = AddonState.For(____state).AircraftReserves;
            foreach (var g in __state.Had.GroupBy(x => x.Type))
            {
                int joined = g.Sum(x => Math.Max(0, x.Squadron.Airframes.Count - x.Count));
                if (joined > 0 && reserves.TryGetValue(Key(sideId, g.Key), out var r)) r.Joined(joined, g.Key);
            }
        }
    }

    /// <summary>Carriers in a depot port: jets beyond those ready, those the side can pay for and a day's number come off again (helicopters come back
    /// free, as ours do). Price and number as for ours: WingRestock.</summary>
    [HarmonyPatch(typeof(Cast), nameof(Cast.RefillWings))]
    internal static class WingsPatch
    {
        static void Prefix(CampaignState ____state, IUnitCatalog ____catalog, string sideId, out List<(ShipSpec Spec, Hull Hull, string Type, int Had)> __state)
        {
            __state = null;
            if (!Ours(____state, sideId)) return;
            __state = new List<(ShipSpec, Hull, string, int)>();
            foreach (var tf in ____state.TaskForces.Where(t => t.SideId == sideId && !t.AtSea))
                foreach (var h in tf.Ships)
                    if (h.Wing != null && ____catalog.Ship(h.UnitIni) is ShipSpec s && CarrierWings.Tracked(s, h))
                        foreach (var g in CarrierWings.Aboard(s, h))
                            if (____catalog.Aircraft(g.Aircraft)?.Helicopter == false) __state.Add((s, h, g.Aircraft, g.Count));
        }

        static void Postfix(CampaignState ____state, IUnitCatalog ____catalog, string sideId, List<(ShipSpec Spec, Hull Hull, string Type, int Had)> __state)
        {
            if (__state == null) return;
            var def = Rules(____state, sideId); // null: replacements without end, but still at a price and a few a day
            var refill = WingRestock.Rules(____state);
            var taken = AddonState.For(____state).WingRefills;
            var today = new Dictionary<int, int>();
            double now = Hour(____state);
            var view = new CampaignSimView { State = ____state, Catalog = ____catalog };
            foreach (var (spec, hull, type, had) in __state)
            {
                int got = CarrierWings.Aboard(spec, hull).Where(g => g.Aircraft == type).Sum(g => g.Count) - had;
                if (got <= 0) continue;
                var r = def == null ? null : Ready(____state, def, sideId, type, () => Start(view, sideId, type));
                var group = ____state.TaskForces.FirstOrDefault(t => t.Ships.Contains(hull));
                bool due = group != null && (____state.Now - group.InPortSince).TotalHours >= 24 && !(taken.TryGetValue(hull.Id, out var at) && now - at < 24);
                int price = WingRestock.PriceOf(____state, ____catalog, sideId, type), room = refill.PerDay - (today.TryGetValue(hull.Id, out var n) ? n : 0);
                int keep = !due ? 0 : Math.Max(0, Math.Min(Math.Min(got, room), ____state.PointsOf(sideId) / price));
                if (r != null) keep = Math.Min(keep, (int)Math.Floor(r.Waiting));
                if (got > keep) CarrierWings.Take(spec, hull, type, got - keep);
                if (keep <= 0) continue;
                r?.Joined(keep, type);
                ____state.Points[sideId] = ____state.PointsOf(sideId) - keep * price;
                today[hull.Id] = refill.PerDay - room + keep;
                Plugin.Log.LogInfo($"Enemy aircraft: {keep} {type} aboard {hull.Name} for {keep * price} points.");
            }
            foreach (var id in today.Keys) taken[id] = now;
        }
    }

    private static bool Ours(CampaignState state, string side) => state != null && !state.IsPlayerSide(side) && CommanderEffects.IsOurs(state.Definition?.id);

    /// <summary>A carrier does not run to port for aircraft that aren't there or can't be paid.</summary>
    [HarmonyPatch(typeof(CarrierWings), nameof(CarrierWings.CanRefillWing))]
    internal static class WorthPatch
    {
        static void Postfix(CampaignState state, IUnitCatalog catalog, TaskForce taskForce, ref bool __result)
        {
            if (!__result || !Ours(state, taskForce.SideId)) return;
            var def = Rules(state, taskForce.SideId);
            var view = new CampaignSimView { State = state, Catalog = catalog };
            string side = taskForce.SideId;
            __result = taskForce.Ships.Any(h => catalog.Ship(h.UnitIni) is ShipSpec s && CarrierWings.Tracked(s, h) && CarrierWings.Full(s, h).Any(g =>
            {
                if (CarrierWings.LostOf(state, s, h, g.Aircraft) <= 0 || catalog.Aircraft(g.Aircraft)?.Helicopter != false) return false;
                if (state.PointsOf(side) < WingRestock.PriceOf(state, catalog, side, g.Aircraft)) return false;
                if (def == null) return true;
                var r = Ready(state, def, side, g.Aircraft, () => Start(view, side, g.Aircraft));
                return r.Waiting + r.Left >= 1;
            }));
        }
    }

    /// <summary>In a port that has them she waits for her aircraft, up to four days.</summary>
    [HarmonyPatch(typeof(AiTask), nameof(AiTask.ReadyToSail))]
    internal static class WaitPatch
    {
        static void Postfix(AiContext context, TaskForce taskForce, ref bool __result)
        {
            if (!__result || taskForce.AtSea || !Ours(context.State, taskForce.SideId) || (context.State.Now - taskForce.InPortSince).TotalHours > 96) return;
            if (AiTask.WingShort(context.Catalog, taskForce) && context.State.Base(taskForce.PortId) is BaseDefinition b && CarrierWings.RefillsAt(context.State, b, taskForce.SideId)
                && CarrierWings.CanRefillWing(context.State, context.Catalog, taskForce)) __result = false;
        }
    }

    /// <summary>Aircraft on their way to a carrier of ours have their places aboard.</summary>
    [HarmonyPatch(typeof(CarrierAir), nameof(CarrierAir.Room))]
    internal static class RoomPatch
    {
        static void Postfix(CampaignState ____state, Hull hull, string type, ref int __result)
        {
            if (__result > 0) __result = Math.Max(0, __result - Admiralty.OnTheirWay(____state, hull, type));
        }
    }

    private static void Joined(this AircraftReserve r, int n, string type)
    {
        r.Waiting -= n;
        Plugin.Log.LogInfo($"Enemy aircraft: {n} {type} replaced; {r.Left:0} left in reserve of {r.Start} at the start.");
    }
}
