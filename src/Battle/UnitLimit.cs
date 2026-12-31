using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Contact;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// A fight you play holds at most so many units (options: Battles / MaxBattleUnits). Both sides get the same share. The groups that made the contact
/// always fight, then the nearest; whoever does not fit stays on the campaign map as they were. Fights settled without playing are not limited.
/// </summary>
internal static partial class UnitLimit
{
    private static int Most => Settings.MaxBattleUnits.Value;
    private static bool Wanted => Most > 0;

    // ---------------- while the plan of a played battle is made
    private static Battles _planning; private static int _share, _ashore, _enemies; private static IReadOnlyList<BattleUnit> _placed;

    private static int Size(Mover m) => m is TaskForce t ? t.Ships.Count : m is Flight f ? f.Airframes.Count : 0;

    private static HashSet<int> Fit(CampaignState state, Engagement e, IReadOnlyList<Mover> movers, int room)
    {
        var first = movers.FirstOrDefault(m => m == e.Contacts.FirstOrDefault(c => c.SideId == m.SideId));
        int landing = e.Landing?.TaskForceId ?? 0;
        return Choose(movers.OrderBy(m => e.Contacts.Contains(m) ? 0 : 1)
            .Select(m => new Group(m.Id, Size(m), m is Flight f && f.CarrierHullId != 0 ? state.TaskForces.FirstOrDefault(t => t.Ships.Any(s => s.Id == f.CarrierHullId))?.Id ?? 0 : 0, m == first || m.Id == landing)).ToList(), room);
    }

    private static int TrimSorties(List<AirfieldSortie> sorties, int room)
    {
        int cut = 0;
        foreach (var s in sorties) { int n = Math.Max(0, Math.Min(s.Count, room)); cut += s.Count - n; s.Count = n; room -= n; }
        if (cut > 0) sorties.RemoveAll(s => s.Count <= 0);
        return cut;
    }

    /// <summary>All the enemy would bring by themselves, before any limit.</summary>
    private static int TheirsOf(Battles battles, Engagement e)
    {
        var planning = _planning; _planning = null;
        try { return battles.InReach(e, e.EnemySideId).Sum(Size); } finally { _planning = planning; }
    }

    /// <summary>Takes out of the deployment what is over our share. Returns what stays out, in words.</summary>
    internal static List<string> Trim(Battles battles, Engagement e, Deployment d)
    {
        var state = battles._state; var out_ = new List<string>();
        var movers = d.TaskForces.Cast<Mover>().Concat(d.Flights).OrderBy(m => DynamicCampaignMod.Core.Geo.GeoPoint.DistanceNm(m.Position, e.Point)).ToList();
        int share = Share(Most, battles.LandUnitsNear(e), TheirsOf(battles, e)), total = movers.Sum(Size) + d.Sorties.Sum(s => s.Count);
        if (total <= share) return out_;
        var stay = Fit(state, e, movers, share); int left = share;
        foreach (var m in movers)
        {
            if (stay.Contains(m.Id)) { left -= Size(m); continue; }
            out_.Add(m.Name); d.Placements.Remove(m.Id);
            if (m is TaskForce t) { d.TaskForces.Remove(t); d.DispersedIds.Remove(t.Id); foreach (var s in t.Ships) d.ShipPlacements.Remove(s.Id); }
            else d.Flights.Remove((Flight)m);
        }
        int cut = TrimSorties(d.Sorties, left); if (cut > 0) out_.Add($"{cut} aircraft from airfields");
        return out_;
    }

    /// <summary>Makes the plan of a battle that is played, within the limit.</summary>
    internal static void Begin(Battles battles, Engagement e)
    {
        if (!Wanted || e.Insertion != null) return;
        _ashore = battles.LandUnitsNear(e); _share = Share(Most, _ashore, 0); _enemies = 0; _placed = null; _planning = battles;
    }
    internal static void End() { _planning = null; _placed = null; }

    [HarmonyPatch(typeof(DeploymentViewModel), "PlanOfDeployment")]
    internal static class PlanPatch
    {
        static void Prefix(bool standDown, CampaignSim ____sim, Engagement ____engagement)
        {
            try { if (standDown) Begin(____sim.Battles, ____engagement); }
            catch (Exception ex) { End(); Plugin.Log.LogWarning("Battle limit: " + ex.Message); }
        }
        static void Finalizer() => End();
    }

    /// <summary>The first press of Play battle says who stays out; the second one starts.</summary>
    [HarmonyPatch(typeof(DeploymentViewModel), "Play")]
    internal static class TellPatch
    {
        private static string _told;
        static bool Prefix(DeploymentViewModel __instance, CampaignSim ____sim, Engagement ____engagement)
        {
            try
            {
                if (!Wanted || ____engagement.Insertion != null) return true;
                var staying = Trim(____sim.Battles, ____engagement, __instance.ScreenDeployment());
                string key = ____engagement.Id + __instance.DeploymentKey();
                if (staying.Count == 0 || _told == key) return true;
                _told = key;
                __instance.Message = $"A battle starts with {Most} units at most. Staying out of it, unharmed: {string.Join(", ", staying)}. Press Play battle again to start, or bring fewer to choose for yourself.";
                return false;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Battle limit: " + ex.Message); return true; }
        }
    }

    [HarmonyPatch(typeof(ContactDefaults), nameof(ContactDefaults.Plan))]
    internal static class OursPatch
    {
        static void Prefix(CampaignSim sim, Engagement engagement, Deployment deployment)
        {
            if (_planning == null) return;
            try { var staying = Trim(sim.Battles, engagement, deployment); if (staying.Count > 0) Plugin.Log.LogInfo($"Battle limit {Most}: ours staying out: {string.Join(", ", staying)}."); _share = Share(Most, _ashore, deployment.TaskForces.Sum(Size) + deployment.Flights.Sum(Size) + deployment.Sorties.Sum(s => s.Count)); }
            catch (Exception ex) { Plugin.Log.LogWarning("Battle limit, ours: " + ex.Message); }
        }
        static void Postfix(BattlePlan __result)
        {
            if (_planning == null) return;
            Plugin.Log.LogInfo($"Battle limit {Most}: {__result.Units.Count + __result.Neutrals.Count} units ({string.Join(", ", __result.Units.GroupBy(u => u.SideId).Select(g => g.Key + " " + g.Count()))}, neutral {__result.Neutrals.Count}; {_ashore} ashore), room for the enemy {_share}.");
        }
    }

    [HarmonyPatch(typeof(Battles), nameof(Battles.InReach), typeof(Engagement), typeof(string), typeof(bool))]
    internal static class TheirsPatch
    {
        static void Postfix(Battles __instance, Engagement engagement, string sideId, ref List<Mover> __result)
        {
            if (_planning != __instance || _planning == null || sideId != engagement.EnemySideId) return;
            try
            {
                var stay = Fit(__instance._state, engagement, __result, _share);
                if (stay.Count < __result.Count) __result = __result.Where(m => stay.Contains(m.Id)).ToList();
                _enemies = __result.Sum(Size);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Battle limit, theirs: " + ex.Message); }
        }
    }

    [HarmonyPatch]
    internal static class TheirFieldsPatch
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] { AccessTools.Method(typeof(Battles), nameof(Battles.DefenceSorties)), AccessTools.Method(typeof(Battles), nameof(Battles.EnemySorties)) };
        static void Postfix(Battles __instance, Engagement engagement, List<AirfieldSortie> __result, System.Reflection.MethodBase __originalMethod, object[] __args)
        {
            if (_planning != __instance || _planning == null || __result == null) return;
            if (__originalMethod.Name == nameof(Battles.DefenceSorties) && (string)__args[1] != engagement.EnemySideId) return;
            TrimSorties(__result, _share - _enemies); _enemies += __result.Sum(s => s.Count);
        }
    }

    /// <summary>Convoys and patrols that happen to pass: only while there is room.</summary>
    [HarmonyPatch(typeof(LaneTraffic), nameof(LaneTraffic.For))]
    internal static class PassingPatch
    {
        static void Postfix(IReadOnlyList<BattleUnit> __1, ref List<(TaskForce Group, Placement Placement)> __result)
        {
            if (_planning == null || __result == null) return;
            _placed = __1; // the plan's own list: whoever is added later is in it too
            int room = Most - Most / 10 - Most / 20 - _ashore - __1.Count;
            __result = __result.Where(p => { if (p.Group.Ships.Count > room) return false; room -= p.Group.Ships.Count; return true; }).ToList();
        }
    }

    [HarmonyPatch]
    internal static class NeutralsPatch
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] { AccessTools.Method(typeof(SeaTraffic), nameof(SeaTraffic.Populate)), AccessTools.Method(typeof(AirTraffic), nameof(AirTraffic.Populate)) };
        private static int _seaNeutrals;
        static void Postfix(object __instance, ref List<NeutralUnit> __result)
        {
            if (_planning == null || _placed == null) return;
            // the sea comes first and leaves the airliners their part; then those get what is left
            bool sea = __instance is SeaTraffic; int room = Most - _placed.Count;
            int most = sea ? Math.Max(Most / 10, room - Most / 20) : Math.Max(Most / 20, room - _seaNeutrals);
            if (__result != null && __result.Count > most) __result = __result.Take(most).ToList();
            if (sea) _seaNeutrals = __result?.Count ?? 0;
        }
    }
}
