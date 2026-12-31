using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// About half of all contacts have nothing but aircraft on the enemy side, and most stopped the player. Such a fight is now
/// settled by the commanders with everything of ours in reach, unless it is a big raid (6 or more aircraft) at a group with
/// our warships or a landing, or a commander in it has "Call me for" set to Every battle. The report opens by itself only
/// when we lost something; otherwise it waits in the battle list. Option: Commanders / CommandersFightAir.
/// </summary>
internal static class AirFights
{
    private const int BigRaid = 6;
    private static bool _joining;

    [HarmonyPatch(typeof(CommandBattles), nameof(CommandBattles.LeaveToCommanders))]
    internal static class LeavePatch
    {
        static void Postfix(CampaignSim sim, Engagement engagement, ref bool __result)
        {
            if (__result || !Settings.CommandersFightAir.Value) return;
            try
            {
                if (!Routine(sim, engagement)) return;
                var before = new HashSet<BattleReport>(sim.State.Reports);
                string how;
                _joining = true;
                try { how = CommandBattles.Settle(sim, engagement); }
                finally { _joining = false; }
                if (how == null) return; // it could not be settled: the player gets it as before
                __result = true;
                foreach (var r in sim.State.Reports.Where(r => !before.Contains(r) && (r.Player == null || r.Player.Lost.Count == 0))) r.Seen = true;
                sim.OnCommanderSettled(engagement, how);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Air fights: " + ex); }
        }
    }

    /// <summary>While one of these fights is settled, our own units in reach fight too, not only the commanders'.</summary>
    [HarmonyPatch(typeof(CommandBattles), nameof(CommandBattles.Commanders))]
    internal static class JoinPatch
    {
        static void Postfix(ref bool __result) { if (_joining) __result = false; }
    }

    private static bool Routine(CampaignSim sim, Engagement e)
    {
        if (sim == null || e == null || e.Landing != null || e.Insertion != null) return false;
        var state = sim.State;
        if (!CommandBattles.PlayersBattle(state, e) || CommandBattles.Call(state, e) == CallMe.Every) return false;
        if (e.Contacts.Any(m => m.SideId == e.EnemySideId && !(m is Flight))) return false;
        var deployment = ContactDefaults.Preset(sim, e);
        if (ContactDefaults.Empty(deployment)) return false;
        // Who would really be in it: enemy ships or air defences in reach make it more than an air fight.
        var plan = ContactDefaults.Plan(sim, e, deployment, standDown: false);
        var theirs = plan.Units.Where(u => u.SideId == e.EnemySideId && BattleExit.Fights(u)).ToList();
        if (theirs.Count == 0 || theirs.Any(u => u.Kind != BattleUnitKind.Aircraft)) return false;
        return theirs.Count < BigRaid || !plan.Units.Any(u => u.SideId == e.PlayerSideId && u.Kind == BattleUnitKind.Ship);
    }
}

/// <summary>
/// One run of the core's dice could have 2 J-11Bs shoot down 4 Super Hornets. An auto-resolved result in which fighters lost
/// far more than the enemy fighters there could be expected to claim - judged only by the campaign's own tiers and the
/// numbers on each side - is fought again with new dice, for both sides alike; if every run is as bad, the fighters lost beyond belief broke off
/// and come home. 1 in 20 stands as it fell: luck happens.
/// Ships and air defences claim what they claim: where the other side has any, only what its aircraft shot down is judged.
/// Option: Commanders / BelievableAirLosses.
/// </summary>
internal static class BelievableAir
{
    private const int Tries = 12;
    private const double Luck = 0.05;

    [HarmonyPatch(typeof(ContactDefaults), nameof(ContactDefaults.FightAsIs))]
    internal static class FightPatch
    {
        static void Postfix(CampaignSim sim, BattlePlan plan, int seed, bool fightToEnd, ref AutoResolve.Outcome __result)
        {
            if (!Settings.BelievableAirLosses.Value || __result == null) return;
            try { __result = Better(sim, plan, seed, fightToEnd, __result, out _, true); }
            catch (Exception ex) { Plugin.Log.LogWarning("Believable air losses: " + ex); }
        }
    }

    /// <summary>The player's own AUTO-RESOLVE plays its rounds in a viewer from a seed: give it a seed that holds up.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.UI.CampaignUI), "StartViewer")]
    internal static class ViewerPatch
    {
        static void Prefix(BattlePlan plan, ref int seed, bool fightToEnd)
        {
            if (!Settings.BelievableAirLosses.Value || plan?.Engagement == null) return;
            try
            {
                var sim = DynamicCampaignMod.Game.Session.CampaignSession.Sim;
                if (sim == null || !Judged(plan)) return;
                Better(sim, plan, seed, fightToEnd, Run(sim, plan, seed, fightToEnd), out seed);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Believable air losses (viewer): " + ex); }
        }
    }

    private static AutoResolve.Outcome Run(CampaignSim sim, BattlePlan plan, int seed, bool toEnd) =>
        WeaponExchange.Start(plan, sim.Catalog, seed, new ViewerOrders { FightToEnd = toEnd }).Finish();

    private static AutoResolve.Outcome Better(CampaignSim sim, BattlePlan plan, int seed, bool toEnd, AutoResolve.Outcome first, out int used, bool spare = false)
    {
        used = seed;
        double worst = Excess(sim, plan, first);
        if (worst <= 0.01 || new Random(seed ^ 0x2027).NextDouble() < Luck) return first;
        var best = first;
        int tries = 0;
        while (worst > 0.01 && tries < Tries)
        {
            int next = unchecked(seed + ++tries * 104729);
            var again = Run(sim, plan, next, toEnd);
            double x = Excess(sim, plan, again);
            if (x >= worst) continue;
            worst = x; best = again; used = next;
        }
        int Lost(AutoResolve.Outcome o) => o.Log?.Events.Count(e => e.Kind == LogEventKind.Lost && o.Log.Units.Any(u => u.Id == e.Unit && u.Kind == BattleUnitKind.Aircraft && u.SideId == plan.Engagement.PlayerSideId)) ?? 0;
        int spared = spare && worst > 0.01 ? Spare(sim, plan, best) : 0;
        Plugin.Log.LogInfo($"Air fight fought again {tries}x: our aircraft lost {Lost(first)} -> {Lost(best)}{(spared > 0 ? $" ({spared} broke off, both sides)" : worst > 0.01 ? " (still lopsided)" : "")}.");
        return best;
    }

    private static bool OnlyAircraft(BattlePlan plan, string side)
    {
        var units = plan.Units.Where(u => u.SideId == side && BattleExit.Fights(u)).ToList();
        return units.Count > 0 && units.All(u => u.Kind == BattleUnitKind.Aircraft);
    }

    private static bool Judged(BattlePlan plan) => plan.Units.Any(u => u.Kind == BattleUnitKind.Aircraft);

    private static bool IsFighter(CampaignSim sim, LogUnit u, string side) =>
        u.SideId == side && u.Kind == BattleUnitKind.Aircraft && AirSafety.Fighter(sim, u.UnitIni);

    /// <summary>The fighters of <paramref name="side"/> lost, last first; where the other side has ships or air defences, only
    /// those its aircraft brought down.</summary>
    private static List<LogUnit> LostFighters(CampaignSim sim, BattlePlan plan, AutoResolve.Outcome o, string side, string foe)
    {
        var units = o.Log.Units.ToDictionary(u => u.Id);
        var lost = o.Log.Events.Where(e => e.Kind == LogEventKind.Lost && units.ContainsKey(e.Unit)).Select(e => units[e.Unit])
            .Where(u => IsFighter(sim, u, side)).Reverse().ToList();
        if (lost.Count == 0 || OnlyAircraft(plan, foe)) return lost;
        var by = new Dictionary<int, int>(); // who hit it last
        foreach (var s in o.Log.Salvos)
            foreach (var r in s.Results.Where(r => r.Fate == RoundFate.Hit)) by[r.Target] = s.Shooter;
        return lost.Where(u => by.TryGetValue(u.Id, out int s) && units.TryGetValue(s, out var shooter) && shooter.Kind == BattleUnitKind.Aircraft).ToList();
    }

    /// <summary>How far a result goes beyond belief, in enemy fighters' worth; 0 or less is believable.</summary>
    private static double Excess(CampaignSim sim, BattlePlan plan, AutoResolve.Outcome o) =>
        Math.Max(SideExcess(sim, plan, o, plan.Engagement.PlayerSideId, plan.Engagement.EnemySideId),
                 SideExcess(sim, plan, o, plan.Engagement.EnemySideId, plan.Engagement.PlayerSideId));

    private static double SideExcess(CampaignSim sim, BattlePlan plan, AutoResolve.Outcome o, string side, string foe)
    {
        if (o.Log == null) return 0;
        var lost = LostFighters(sim, plan, o, side, foe);
        if (lost.Count == 0) return 0;
        // Only the enemy fighters that fought: those that fired or were shot down, not the ones that stood by at a field near it.
        var fought = new HashSet<int>(o.Log.Salvos.Select(s => s.Shooter).Concat(o.Log.Events.Where(e => e.Kind == LogEventKind.Lost).Select(e => e.Unit)));
        var foes = o.Log.Units.Where(u => fought.Contains(u.Id) && IsFighter(sim, u, foe)).Select(u => Tier(sim, u.UnitIni)).ToList();
        // A lone loss is weighed like any other: all the fighters there together must be worth one claim
        // (two J-20s may down an F-22; two Su-30MKKs and a J-10 hardly ever do).
        if (foes.Count == 0) return lost.Count == 1 ? 0 : lost.Count;
        return lost.Sum(u => { int t = Tier(sim, u.UnitIni); return 1 / foes.Average(f => Claims(f - t)); }) - foes.Count;
    }

    /// <summary>When no run of the dice is believable, the fighters lost beyond belief broke off instead: they come home, and the
    /// report shows the missiles at them as misses.</summary>
    private static int Spare(CampaignSim sim, BattlePlan plan, AutoResolve.Outcome o)
    {
        int spared = 0;
        foreach (var (side, foe) in new[] { (plan.Engagement.PlayerSideId, plan.Engagement.EnemySideId), (plan.Engagement.EnemySideId, plan.Engagement.PlayerSideId) })
            while (SideExcess(sim, plan, o, side, foe) > 0.01)
            {
                var u = LostFighters(sim, plan, o, side, foe).OrderByDescending(x => Tier(sim, x.UnitIni)).First();
                if (u.Virtual)
                {
                    int k = o.AirWingLost.FindIndex(w => w.SideId == side && w.UnitIni == u.UnitIni && w.CarrierTag == u.CarrierTag);
                    if (k < 0) break;
                    o.AirWingLost.RemoveAt(k);
                    o.AircraftLost--;
                }
                else if (!o.Destroyed.Remove(u.Tag)) break;
                o.Log.Events.RemoveAll(e => e.Kind == LogEventKind.Lost && e.Unit == u.Id);
                foreach (var r in o.Log.Salvos.SelectMany(s => s.Results).Where(r => r.Fate == RoundFate.Hit && r.Target == u.Id))
                {
                    r.Fate = RoundFate.Missed;
                    r.Target = -1;
                    r.Power = 0;
                }
                spared++;
            }
        return spared;
    }

    /// <summary>How many of ours one enemy fighter may claim, by how many campaign tiers it is above (or below) them.</summary>
    private static double Claims(int gap) => gap >= 3 ? 4 : gap == 2 ? 2 : gap == 1 ? 1.5 : gap == 0 ? 1 : gap == -1 ? 0.5 : gap == -2 ? 0.25 : 0.1;

    private static int Tier(CampaignSim sim, string unit)
    {
        var entries = sim.State.Definition.catalogue?.Where(c => c.aircraft && c.unit == unit).ToList();
        return entries == null || entries.Count == 0 ? 1 : entries.Max(c => c.tier);
    }
}
