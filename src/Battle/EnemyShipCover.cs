using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// Why enemy surface groups were met far out with no fighters near them (3 Jun 2027: a Type 055 and two 052Ds off Jeju):
/// 1. A group breaking off a fight goes to the nearest port in the half of the compass away from the enemy. With the enemy between it and
///    every port of China, east of Zhoushan, that was Vladivostok: alone past Jeju, through the Korea Strait and up the Sea of Japan. A
///    group now goes to a port of its own nation that is much nearer, round the enemy if one such port allows it.
/// 2. Only groups on a chase, a landing or a blockade get fighters over them, two at a time and with six hours between. A surface group near
///    our airfields and away from its own now gets four, again two hours after the last ones went up, whatever its job is, the way home included.
/// </summary>
internal static class EnemyShipCover
{
    private const double KeepOffNm = 40.0, HisFieldNm = 400.0, OwnFieldNm = 100.0, AgainHours = 2.0;
    private const int Fighters = 4, MostGroups = 4;
    private static bool _failed;

    private static void Failed(string where, Exception ex)
    {
        if (!_failed) Plugin.Log.LogWarning($"Enemy ships, cover ({where}): {ex}");
        _failed = true;
    }

    /// <summary>Whether a port at that distance is needlessly far when another is this near.</summary>
    internal static bool MuchFarther(double chosenNm, double nearNm) => chosenNm > 1.5 * nearNm + 100.0;

    /// <summary>Its nation's ports, nearest first; those whose way passes close by the enemy come after the others.</summary>
    internal static List<BaseDefinition> HomePorts(CampaignState state, TaskForce group, GeoPoint enemy) =>
        state.Definition.bases.Where(b => b.kind == BaseKind.NavalBase && b.nation == group.Nation && state.OwnerOf(b.id) == group.SideId)
            .OrderBy(b => ContactRings.ToSegmentNm(enemy, group.Position, state.Position(b)) < KeepOffNm ? 1 : 0)
            .ThenBy(b => GeoPoint.DistanceNm(group.Position, state.Position(b))).ToList();

    [HarmonyPatch(typeof(ReturnTask), nameof(ReturnTask.Execute))]
    internal static class PortPatch
    {
        internal static void Prefix(ReturnTask __instance, AiContext context)
        {
            if (_failed || !Settings.EnemyShipCover.Value || __instance.PortId == null || !__instance.Away.HasValue || context?.State == null) return;
            try
            {
                var state = context.State;
                if (!Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
                var group = state.TaskForces.FirstOrDefault(t => t.Id == __instance.MoverId);
                var chosen = state.Base(__instance.PortId);
                if (group == null || !group.AtSea || chosen == null) return;
                double far = GeoPoint.DistanceNm(group.Position, state.Position(chosen));
                foreach (var port in HomePorts(state, group, __instance.Away.Value).Take(3))
                {
                    if (port.id == chosen.id || !MuchFarther(far, GeoPoint.DistanceNm(group.Position, state.Position(port)))) continue;
                    if (context.Orders.SetCourse(group, state.Position(port), append: false) != null || group.DestinationPortId != port.id) continue;
                    __instance.PortId = port.id;
                    __instance.Ordered = true;
                    Plugin.Log.LogInfo($"Enemy ships, cover: {group.Name} goes home to {port.name}, not to {chosen.name} {far:0} nm away.");
                    return;
                }
            }
            catch (Exception ex) { Failed("port", ex); }
        }
    }

    /// <summary>A surface group of theirs that our fighters can reach and that is not close to a field of its own.</summary>
    internal static bool NeedsCover(CampaignState state, IUnitCatalog catalog, string side, TaskForce t)
    {
        if (t.SideId != side || !t.AtSea || t.Convoy != null || t.Ships.Count == 0 || t.Ships.All(s => catalog.IsSubmarine(s.UnitIni)) || Commander.HasCarrier(catalog, t)) return false;
        var (own, his) = EnemyShipsAirSense.FieldsFrom(state, side, t.Position);
        return own > OwnFieldNm && his <= HisFieldNm;
    }

    [HarmonyPatch(typeof(Commander), "Cover", new[] { typeof(SideView), typeof(SideAiState) })]
    internal static class CoverPatch
    {
        internal static void Postfix(Commander __instance, SideView view, SideAiState ai)
        {
            if (_failed || __instance.ForPlayer || !Settings.EnemyShipCover.Value) return;
            try
            {
                var state = __instance._state;
                if (!Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
                var covers = ai.Tasks.OfType<AirMissionTask>().Where(t => t.Mission == AirMission.Cover && t.TargetId != 0).Select(t => t.TargetId).ToHashSet();
                foreach (var group in state.TaskForces.Where(t => !covers.Contains(t.Id) && NeedsCover(state, __instance._catalog, view.SideId, t))
                    .OrderByDescending(t => t.Ships.Count).ThenBy(t => t.Id).ToList())
                {
                    if (covers.Count >= MostGroups) break;
                    if (ai.Covered.TryGetValue(group.Id, out var last) && (state.Now - last).TotalHours < AgainHours || __instance.Costly(ai, group.Position)) continue;
                    if (!__instance.Launch(view, ai, AirRole.AirSuperiority, group.Position, Fighters, AirMission.Cover, group.Id)) continue;
                    ai.Covered[group.Id] = state.Now;
                    covers.Add(group.Id);
                    Plugin.Log.LogInfo($"Enemy ships, cover: fighters go up over {group.Name}.");
                }
            }
            catch (Exception ex) { Failed("fighters", ex); }
        }
    }
}
