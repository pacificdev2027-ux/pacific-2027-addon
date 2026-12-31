using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Dynamic Campaign Mod's battle AI fires anti-ship missiles at the place where its side last knew a ship, naming no target.
/// Missiles that keep to the target they were given ("TargetMemory": YJ-12, YJ-15, YJ-18, YJ-21, LRASM, NSM...) lock on to nothing
/// when they were given none, and those that need a target (YJ-20...) fare no better: they flew to an empty spot and vanished there, whatever was near. Such a missile now gets, as it leaves
/// the launcher, the enemy ship its side holds a track on nearest that place. With no such ship near, it flies as before. Both sides'
/// missiles get it. Left alone: missiles that look for a target themselves (Harpoon, YJ-83...), anti-radar missiles, which take any
/// radar when fired this way, and shots at a place on land.
/// </summary>
[HarmonyPatch(typeof(Missile), nameof(Missile.Container_Launch))]
internal static class DatumShots
{
    private const float UnitsPerNm = 27.559496f, WithinNm = 10f;
    private static bool _failedLogged;

    private static bool Applies(AmmunitionParameters ap)
    {
        if (ap._targetType != Ammunition.Target.ASuW) return false;
        if (ap._targetRequired) return ap._guidanceType != AmmunitionParameters.GuidanceType.None; // YJ-20 too, which does not keep its target
        return ap._targetMemory && (ap._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming || ap._guidanceType == AmmunitionParameters.GuidanceType.IRHoming);
    }

    static void Prefix(Missile __instance, ref ObjectBase targetObject, Vector3 bearingOnlyTargetPosition, WeaponSystem weaponSystem)
    {
        if (targetObject != null || !Settings.DatumShots.Value) return;
        try
        {
            var ap = __instance._ap;
            if (ap == null || !Applies(ap)) return;
            var side = weaponSystem?._baseObject?._taskforce;
            if (side == null) return;
            if (TerrainUtils.GetHeightAt(new GeoPosition(bearingOnlyTargetPosition)) > 0f) return; // a strike on land
            ObjectBase best = null;
            float nearest = WithinNm * UnitsPerNm;
            foreach (var ship in Singleton<ObjectsManager>.Instance._listOfAllVesselObjects)
            {
                if (ship == null || ship.IsDestroyed || ship._taskforce == null || side.RelationshipTo(ship._taskforce) != RelationsState.Hostile) continue;
                var known = ship.GetMapVehicle(side)?.KnownUnityPosition; // where its side thinks the ship is, not where it is
                if (!known.HasValue) continue;
                float dx = known.Value.x - bearingOnlyTargetPosition.x, dz = known.Value.z - bearingOnlyTargetPosition.z;
                float off = Mathf.Sqrt(dx * dx + dz * dz);
                if (off >= nearest) continue;
                nearest = off;
                best = ship;
            }
            Plugin.Log.LogInfo($"Datum shot: {ap._ammunitionFileName} of {weaponSystem._baseObject.getUIDAndName()} "
                + (best == null ? $"has no known ship within {WithinNm:0} nm of its aim" : $"given {best.getUIDAndName()}, {nearest / UnitsPerNm:0.0} nm from its aim"));
            if (best != null) targetObject = best;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning("Datum shots: " + e.GetBaseException().Message);
            _failedLogged = true;
        }
    }
}
