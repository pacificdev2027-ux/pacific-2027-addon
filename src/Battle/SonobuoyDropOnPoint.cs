using System;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// The game releases a sonobuoy at a drop point like a bomb: when the aircraft is still a free-fall lead short of it
/// (about 3 nm from 20,000 ft), plus up to 4 nm more at high time compression. On a straight leg every buoy just shifts
/// back, but at each turn of a pattern the next point is already inside that distance and the buoy falls almost on
/// top of the last. For our aircraft, a sonobuoy drop now waits until the aircraft is over the point (half a nautical
/// mile, plus what it flies in one frame at the current speed-up); the game's own release then fires at once.
/// </summary>
[HarmonyPatch(typeof(AttackAtWaypoint), "OnUpdate")]
internal static class SonobuoyDropOnPoint
{
    private const float OverPointUnits = 13.78f; // half a nautical mile (27.56 game units to the nm)
    private static readonly Action<GoToWaypointTask> FlyOn =
        AccessTools.MethodDelegate<Action<GoToWaypointTask>>(AccessTools.Method(typeof(GoToWaypointTask), "OnUpdate"), virtualCall: false);
    private static bool _failedLogged;

    static bool Prefix(AttackAtWaypoint __instance)
    {
        if (!Settings.SonobuoyDropOnPoint.Value) return true;
        try
        {
            var plane = __instance._baseObject;
            var ap = __instance._ammo?._ap;
            if (plane == null || ap == null || ap._subType != Ammunition.Type.Sonobuoy || __instance.IsAutoAttack
                || !plane.IsAirUnit || !plane.IsPlayerObject || GameTime.IsPaused()) return true;
            var point = __instance._waypointGeoPos;
            if (point == null) return true;
            float distance = (float)plane._geoPosition.GetDistance(point.value);
            float perFrame = plane._velocityInKnots * 0.0076554087f * UnityEngine.Time.deltaTime * Math.Max(1f, GameTime.TimeCompression);
            if (distance <= OverPointUnits + 1.5f * perFrame) return true; // over the point: the game drops it now
            FlyOn(__instance);                                            // not yet: keep flying to it
            return false;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Sonobuoy drop on point: {e.GetBaseException().Message}; the game's own release applies.");
            _failedLogged = true;
            return true;
        }
    }
}
