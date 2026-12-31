using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Mirror;
using DynamicCampaignMod.UI.Contact;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;
using MapControl;
using Noesis;

namespace Pacific2027.Map;

/// <summary>
/// Aircraft called into a fight from an air base get what a flight already up has on the deployment map: a symbol, the blue circle it may
/// be placed in (the base mod's 50 nm for a flight, round the base) and a first course, all to be dragged. One symbol for each squadron's
/// type: with one for the whole base, aircraft added after its symbol was moved only changed that symbol's label. The battle starts them where the symbol is, with the fuel for the way there used.
/// </summary>
internal static class BaseFlightCircles
{
    private static readonly ConditionalWeakTable<Engagement, Dictionary<string, DeployGroup>> Placed = new ConditionalWeakTable<Engagement, Dictionary<string, DeployGroup>>();
    private static readonly ConditionalWeakTable<DeploymentLayer, Dictionary<string, DeploymentLayer.Item>> Drawn = new ConditionalWeakTable<DeploymentLayer, Dictionary<string, DeploymentLayer.Item>>();
    private static bool _failed;

    private static void Failed(string where, Exception ex)
    {
        if (!_failed) Plugin.Log.LogWarning($"Circles of base flights ({where}): {ex}");
        _failed = true;
    }

    private static string KeyOf(Squadron squadron, string unit, PendingFlight armed) => $"{squadron.Id}|{unit}|{armed?.Id}";
    private static string KeyOf(AirfieldRow r) => KeyOf(r.Squadron, r.UnitIni, r.Armed);

    private static DeployGroup GroupOf(DeploymentViewModel scene, AirfieldRow row)
    {
        string key = KeyOf(row), baseId = row.Squadron.BaseId;
        var groups = Placed.GetOrCreateValue(scene._engagement);
        if (groups.TryGetValue(key, out var group)) return group;
        var state = scene._sim.State; var e = scene._engagement;
        var at = state.Position(state.Base(baseId));
        // A stand-in for the flight that is not up yet; it never enters the campaign.
        var flight = new Flight { Id = -2027, SideId = e.PlayerSideId, Name = state.Base(baseId).name, Position = at };
        group = scene.Group(flight, scene._ourLook);
        group.ZoneNm = Battles.DeployLocked(e) ? 0.0 : Battles.DeployZoneNm(flight);
        group.Waypoint = GeoPoint.Offset(at, GeoPoint.BearingDeg(at, e.Point), Math.Min(60.0, GeoPoint.DistanceNm(at, e.Point)));
        // The base's first symbol starts over it, the next ones beside it, so none hides another.
        int others = groups.Count(g => GeoPoint.DistanceNm(g.Value.Mover.Position, at) < 0.1);
        if (others > 0 && group.ZoneNm > 0) group.Position = GeoPoint.Offset(at, 30 + 60 * ((others - 1) % 6), Math.Min(group.ZoneNm * 0.9, 14 * (1 + (others - 1) / 6)));
        group.Deploy = true;
        return groups[key] = group;
    }

    private static string NameOf(DeploymentViewModel scene, AirfieldRow row) =>
        $"{scene._sim.State.Base(row.Squadron.BaseId).name}: {row.SelectedCount} {scene._sim.Catalog.Aircraft(row.UnitIni).DisplayName}";

    /// <summary>Drawn after the base mod's own groups, whenever a number in the list changes.</summary>
    [HarmonyPatch(typeof(DeploymentLayer), nameof(DeploymentLayer.Refresh))]
    internal static class DrawPatch
    {
        static void Postfix(DeploymentLayer __instance)
        {
            if (_failed || !Settings.BaseFlightCircles.Value || __instance._panel == null) return;
            try
            {
                var scene = __instance._scene; var panel = __instance._panel;
                var items = Drawn.GetOrCreateValue(__instance);
                var called = scene.Airfields.Where(r => r.SelectedCount > 0).GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.First());
                var zoned = new HashSet<string>();
                foreach (var id in called.Keys.Where(k => !items.ContainsKey(k)).ToList())
                {
                    var blue = ModColours.Of(MapColours.Meaning.Ours, GameMapColors.Friendly.A > 0 ? GameMapColors.Friendly : Color.FromArgb(255, 0, 0, 255));
                    var made = __instance.Ours(GroupOf(scene, called[id]), blue);
                    panel.Children.Remove(made.Zone);
                    panel.Children.Insert(0, made.Zone);
                    panel.Children.Add(made.Marker);
                    items[id] = made;
                }
                foreach (var pair in items)
                {
                    var item = pair.Value;
                    bool up = called.TryGetValue(pair.Key, out var row);
                    if (up)
                    {
                        string name = NameOf(scene, row);
                        if (item.Group.Name != name) { item.Group.Name = name; item.Marker.DataContext = null; item.Marker.DataContext = item.Group; }
                    }
                    var seen = up ? Visibility.Visible : Visibility.Collapsed;
                    var map = panel.ParentMap;
                    if (item.Zone.ParentMap == null && map != null) item.Zone.ParentMap = map;
                    if (item.Course.ParentMap == null && map != null) item.Course.ParentMap = map;
                    // squadrons of one base share its circle: drawn once
                    item.Zone.Visibility = up && zoned.Add(row.Squadron.BaseId) ? Visibility.Visible : Visibility.Collapsed;
                    item.Marker.Visibility = item.Waypoint.Visibility = item.Course.Visibility = seen;
                    __instance.Place(item);
                }
                panel.InvalidateMeasure(); panel.InvalidateArrange();
            }
            catch (Exception ex) { Failed("map", ex); }
        }
    }

    [HarmonyPatch(typeof(DeploymentLayer), nameof(DeploymentLayer.Detach))]
    internal static class DetachPatch
    {
        static void Postfix(DeploymentLayer __instance) => Drawn.Remove(__instance);
    }

    /// <summary>An auto-resolve looked at before is worked out again when a base's flight was moved.</summary>
    [HarmonyPatch(typeof(DeploymentViewModel), nameof(DeploymentViewModel.DeploymentKey))]
    internal static class KeyPatch
    {
        static void Postfix(DeploymentViewModel __instance, ref string __result)
        {
            if (!Settings.BaseFlightCircles.Value || !Placed.TryGetValue(__instance._engagement, out var groups)) return;
            foreach (var g in groups)
                __result += FormattableString.Invariant($"|{g.Key}@{g.Value.Position.Lat:F5},{g.Value.Position.Lon:F5}>{g.Value.Waypoint.Lat:F5},{g.Value.Waypoint.Lon:F5}");
        }
    }

    [HarmonyPatch(typeof(Battles), nameof(Battles.AddSortie))]
    internal static class StartPatch
    {
        static void Prefix(BattlePlan plan, out int __state) => __state = plan.Units.Count;

        static void Postfix(BattlePlan plan, AirfieldSortie sortie, int __state)
        {
            if (sortie.Ai || !Settings.BaseFlightCircles.Value || plan.Engagement == null || sortie.Squadron.SideId != plan.Engagement.PlayerSideId) return;
            if (!Placed.TryGetValue(plan.Engagement, out var groups) || !groups.TryGetValue(KeyOf(sortie.Squadron, sortie.UnitIni, sortie.Armed), out var group)) return;
            var field = group.Mover.Position;
            double moved = GeoPoint.DistanceNm(field, group.Position);
            foreach (var u in plan.Units.Skip(__state))
            {
                if (moved > 0.1)
                {
                    u.Position = GeoPoint.Offset(group.Position, GeoPoint.BearingDeg(field, u.Position), GeoPoint.DistanceNm(field, u.Position));
                    if (u.FullFuelNm > 0) u.FuelShare = Math.Max(0.1, u.FuelShare - moved / u.FullFuelNm);
                }
                u.Waypoint = group.Waypoint;
                u.HeadingDeg = Battles.Course(group.Position, group.Waypoint, u.HeadingDeg);
            }
        }
    }
}
