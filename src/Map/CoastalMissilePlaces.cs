using System;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using UnityEngine;

namespace Pacific2027.Map;

/// <summary>
/// DCM stands a base's defences on the nearest solid land, whatever its height. Jeju's Harpoons stood 2,270 ft up the mountain,
/// 4 nm from the sea, and their missiles flew into the slope. Once a battle's units stand, each coastal anti-ship battery
/// without a clear way over the sea moves to the best low shore within 45 nm, on its own side's ground. The missiles are not changed. A place under
/// attack from the sea keeps its defences where they are.
/// </summary>
[HarmonyPatch(typeof(Battles), nameof(Battles.PlaceFields))]
internal static class CoastalMissilePlaces
{
    internal static string Folder = null; // the tests set it
    private const double MostNm = 45, HomeNm = 12, ApartNm = 0.4;

    static void Postfix(Battles __instance, BattlePlan plan)
    {
        try
        {
            if (plan?.Engagement == null || !Settings.CoastalMissilePlaces.Value || !Staff.CommanderEffects.IsOurs(__instance._state.Definition?.id)) return;
            FineTerrain terrain = null;
            var state = __instance._state;
            var bases = state.Definition.bases.Select(b => (At: state.Position(b), Owner: state.OwnerOf(b.id))).Where(b => b.Owner != null).ToList();
            var land = plan.Units.Where(u => u.Kind == BattleUnitKind.Land).ToList();
            var fields = plan.Units.Where(u => u.Kind == BattleUnitKind.Field).ToList();
            foreach (var unit in land.Where(u => !u.Objective && CoastalMissiles.Is(u.UnitIni)))
            {
                terrain ??= new FineTerrain(Folder ?? Path.Combine(Application.streamingAssetsPath, "original", "terrain", "data"));
                var from = unit.Position;
                double bearing = GeoPoint.BearingDeg(from, plan.Engagement.Point);
                var parts = land.Where(u => u != unit && u.Part && u.DefenderId != 0 && u.DefenderId == unit.DefenderId).ToList();
                var others = land.Except(parts).Where(u => u != unit).ToList();
                bool OwnGround(GeoPoint p) // the nearest base is not the enemy's
                {
                    if (GeoPoint.DistanceNm(from, p) <= HomeNm || bases.Count == 0) return true;
                    var near = bases[0]; double least = double.MaxValue;
                    foreach (var b in bases) { double d = GeoPoint.DistanceNm(b.At, p); if (d < least) { least = d; near = b; } }
                    return near.Owner == unit.SideId || state.IsPlayerSide(near.Owner) && state.IsPlayerSide(unit.SideId);
                }
                var spot = ShoreSites.Better(terrain.At, from.Lat, from.Lon, bearing, MostNm, (lat, lon) =>
                {
                    var p = new GeoPoint(lat, lon);
                    return OwnGround(p) && others.All(o => GeoPoint.DistanceNm(o.Position, p) >= ApartNm) && !fields.Any(f => BattleFields.OnField(f, p));
                });
                if (spot == null) continue;
                var to = new GeoPoint(spot.Value.Lat, spot.Value.Lon);
                foreach (var part in parts) part.Position = GeoPoint.Offset(to, GeoPoint.BearingDeg(from, part.Position), GeoPoint.DistanceNm(from, part.Position));
                unit.Position = to;
                unit.HeadingDeg = GeoPoint.BearingDeg(to, plan.Engagement.Point);
                Plugin.Log.LogInfo($"Coastal missiles: {unit.GroupName}, {unit.UnitIni} moves {GeoPoint.DistanceNm(from, to):0.0} nm to the shore ({terrain.At(from.Lat, from.Lon):0} m up, now {terrain.At(to.Lat, to.Lon):0} m).");
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Coastal missile places: " + ex.Message); }
    }
}
