using System;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>Runs the missile war right after the core has moved its own salvos in each step.</summary>
[HarmonyPatch(typeof(BaseStrikes), nameof(BaseStrikes.FlySalvos))]
internal static class FlySalvosPatch
{
    static void Postfix()
    {
        var sim = CampaignSession.Sim;
        if (sim != null) MissileWar.Step(sim);
    }
}

/// <summary>
/// Our missiles that got through to a base are resolved by the core's own Arrive (runway, aircraft, ships in port,
/// stocks, battle report). Around it we measure the damage, silence the core's own messages and popup when the damage
/// is below the alert threshold, and post one combined message instead.
/// </summary>
[HarmonyPatch(typeof(BaseStrikes), nameof(BaseStrikes.Arrive))]
internal static class ArrivePatch
{
    internal sealed class Snapshot
    {
        public MissileWar.PendingImpact Impact;
        public int Messages, Reports, Aircraft, Ships;
        public double ShipDamage;
        public DateTime RunwayUntil;
        public string BaseId;
    }

    /// <summary>Our missiles whose hits the core is working out right now.</summary>
    internal static MissileWar.PendingImpact Arriving;
    static void Finalizer() => Arriving = null;

    /// <summary>One strike may come from several brigades and missile types: what already came down counts with it.</summary>
    internal static double WholeStrike(CampaignState state, double own)
    {
        if (Arriving == null) return own;
        Arriving.Weight = own;
        var s = Arriving.Salvo;
        return own + AddonState.For(state).Reports.Where(r => r.StrikeId == s.StrikeId && r.Side == s.Side && r.TargetName == s.TargetName).Sum(r => r.Weight);
    }

    static void Prefix(BaseStrikes __instance, Salvo salvo, out Snapshot __state)
    {
        __state = null;
        Arriving = null;
        try
        {
            if (salvo == null || !MissileWar.Impacts.TryGetValue(salvo.Id, out var impact)) return;
            Arriving = impact;
            var state = __instance._state;
            __state = new Snapshot { Impact = impact, BaseId = salvo.BaseId, Messages = state.Messages.Count, Reports = state.Reports.Count };
            Measure(state, salvo.BaseId, out __state.Aircraft, out __state.Ships, out __state.ShipDamage, out __state.RunwayUntil);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Missile impact (before): " + ex.Message); __state = null; }
    }

    static void Postfix(BaseStrikes __instance, Salvo salvo, string __result, Snapshot __state)
    {
        if (__state == null) return;
        try
        {
            var state = __instance._state;
            MissileWar.Impacts.Remove(salvo.Id);
            MissileWar.BatteryDamage.TryGetValue(salvo.Id, out var batteryPoints);
            MissileWar.BatteryDamage.Remove(salvo.Id);
            Measure(state, __state.BaseId, out var aircraft, out var ships, out var shipDamage, out var runway);

            int points = batteryPoints
                         + Math.Max(0, __state.Aircraft - aircraft)
                         + 10 * Math.Max(0, __state.Ships - ships)
                         + (int)Math.Round(10 * Math.Max(0, shipDamage - __state.ShipDamage))
                         + (runway > __state.RunwayUntil && runway > state.Now ? 5 : 0);
            bool alert = points > 0 && points >= Settings.AlertDamagePoints.Value;

            // The core's own messages for this impact: always folded into ours (never pause on their own).
            for (int i = __state.Messages; i < state.Messages.Count; i++)
            {
                var m = state.Messages[i];
                if (m.Kind == MessageKind.Admiralty) continue; // "order carried out" is news of its own
                state.Quiet(m);
                m.Stop = FastForwardStop.None;
            }
            // The battle report window opens for the strikes we ordered ourselves, and for the others only past the threshold.
            bool paper = state.Reports.Skip(__state.Reports).Any(r => r.PlayerSideId == state.PlayerSideId);
            bool ordered = __state.Impact.Salvo.Ordered && Settings.StrikeResults.Value && state.IsPlayerSide(__state.Impact.Salvo.Side);
            if (!alert && !ordered)
                for (int i = __state.Reports; i < state.Reports.Count; i++)
                    state.Reports[i].Seen = true;

            var sim = CampaignSession.Sim;
            if (sim != null)
            {
                var addon = AddonState.For(state);
                MissileWar.Report(sim, addon, __state.Impact.Salvo, __state.Impact.Intercept, __state.Impact.Hits, points,
                    Clean(__result) ?? (__state.Impact.Salvo.TargetKind == "site" ? "the order for it was already over" : null), paper);
                addon.Reports[addon.Reports.Count - 1].Weight = __state.Impact.Weight;
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Missile impact (after): " + ex.Message); }
    }

    private static string Clean(string done)
    {
        if (string.IsNullOrEmpty(done)) return null;
        done = done.Trim().TrimEnd('.');
        int colon = done.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 && colon < 60 ? done.Substring(colon + 2) : done;
    }

    private static void Measure(CampaignState state, string baseId, out int aircraft, out int ships, out double shipDamage, out DateTime runway)
    {
        aircraft = ships = 0; shipDamage = 0; runway = default;
        if (baseId == null) return; // a strike order's target: no aircraft or ships there
        aircraft = state.Squadrons.Where(q => q.BaseId == baseId).Sum(q => q.Airframes.Count);
        var inPort = state.TaskForces.Where(t => t.PortId == baseId).SelectMany(t => t.Ships).ToList();
        ships = inPort.Count;
        shipDamage = inPort.Sum(h => h.Damage);
        state.RunwayDamagedUntil.TryGetValue(baseId, out runway);
    }
}

/// <summary>The salvos of one of our strikes count together for a strike order (it asks for one strike of a set weight).</summary>
[HarmonyPatch(typeof(BaseStrikes), nameof(BaseStrikes.LandedOnSite))]
internal static class SiteWeightPatch
{
    static void Prefix(BaseStrikes __instance, ref double weight) => weight = ArrivePatch.WholeStrike(__instance._state, weight);
}

[HarmonyPatch(typeof(BaseStrikes), nameof(BaseStrikes.RailHit))]
internal static class RailWeightPatch
{
    static void Prefix(BaseStrikes __instance, ref double weight) => weight = ArrivePatch.WholeStrike(__instance._state, weight);
}

[HarmonyPatch(typeof(Admiralty), nameof(Admiralty.OnStrikeLanded))]
internal static class BaseWeightPatch
{
    // An airfield order adds up its strikes itself; a port or depot order wants the weight in one strike.
    static void Prefix(Admiralty __instance, StrikeLanded strike)
    {
        if (ArrivePatch.Arriving == null || strike.Base == null || strike.Site != null || strike.RailNodeId != null) return;
        double whole = ArrivePatch.WholeStrike(__instance._state, strike.Weight);
        if (__instance.TargetKindOf(strike.Base) != LandTargetKind.Airfield) strike.Weight = whole;
    }
}
