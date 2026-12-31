using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pacific2027.Map;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// A sea-skimming missile does not follow the ground, and the game lets a coastal battery fire it straight into a hill. A battery (whose:
/// <see cref="SameRules"/>) no longer picks a target with higher ground in the way, and an order of ours to fire at one is not carried out:
/// a message says why. Missiles that follow the ground or are still high there are not held. Nothing about the missiles is changed.
/// </summary>
internal static class HillsInTheWay
{
    private const float NmPerUnit = 0.036285132f;
    private const double Step = 0.15, Skip = 0.3, KeepSeconds = 15, SayAgain = 20; // nm, nm, s, s

    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static readonly Dictionary<(ObjectBase, ObjectBase), (double At, double Shut)> Looks = new Dictionary<(ObjectBase, ObjectBase), (double, double)>();
    private static readonly Dictionary<ObjectBase, double> Told = new Dictionary<ObjectBase, double>();
    private static int _failures;

    private static void Failed(Exception e) { _failures++; Plugin.Log.LogWarning("Hills in the way: " + e.GetBaseException().Message); }

    private static bool Battery(ObjectBase unit) =>
        _failures < 3 && Settings.HillsInTheWay.Value && unit is LandUnit && !unit.IsDestroyed && CoastalMissiles.Is(unit._obp?._objectIniName);

    private static bool Skims(AmmunitionParameters ap) =>
        ap != null && ap._type == Ammunition.Type.Missile && !ap._terrainFollowFlight && !ap._ballisticLoft && ap._seaSkimmingAltFeet > 0 && ap._seaSkimmingStartDistToTargetUnity > 0;

    /// <summary>How far out the ground first rises into the missile's way, in nm, or -1 when the way is open.</summary>
    private static double Shut(ObjectBase from, GeoPosition to, AmmunitionParameters ap)
    {
        double lat = from._geoPosition._latitude, lon = from._geoPosition._longitude, east = Math.Cos(lat * Math.PI / 180);
        double n = (to._latitude - lat) * 60, e = (to._longitude - lon) * 60 * east, all = Math.Sqrt(n * n + e * e);
        double low = all - ap._seaSkimmingStartDistToTargetUnity * NmPerUnit, metres = ap._seaSkimmingAltFeet * 0.3048;
        for (double d = Math.Max(Skip, low); d < all - 0.5; d += Step)
            if (TerrainUtils.GetRealHeightInMetersAt(new GeoPosition(lat + n / all * d / 60, lon + e / all * d / 60 / east)) > metres) return d;
        return -1;
    }

    /// <summary>Every weapon the battery could use on this ship would hit a hill.</summary>
    private static bool AllShut(ObjectBase unit, ObjectBase ship)
    {
        double now = GameTime.missionElapsedTime;
        if (Looks.TryGetValue((unit, ship), out var look) && now >= look.At && now - look.At < KeepSeconds) return look.Shut >= 0;
        if (Looks.Count > 400) Looks.Clear();
        double shut = -1;
        foreach (var kv in unit.AmmunitionAmountDictionary)
        {
            if (kv.Value < 1 || !unit.AmmunitionNameToAmmunitionDictionary.TryGetValue(kv.Key, out var ammo) || ammo?._ap == null || ammo._ap._targetType != Ammunition.Target.ASuW) continue;
            shut = Skims(ammo._ap) ? Shut(unit, new GeoPosition(ship.transform.position), ammo._ap) : -1;
            if (shut < 0) break;
        }
        Looks[(unit, ship)] = (now, shut);
        return shut >= 0;
    }

    [HarmonyPatch(typeof(AI), "GetPossibleTargetsList")]
    internal static class TargetsPatch
    {
        static void Postfix(AI __instance)
        {
            if (__instance._possibleTargetsWithPriorities.Count == 0) return;
            try
            {
                var unit = BaseObject(__instance);
                if (!Battery(unit) || !SameRules.For(unit)) return;
                foreach (var t in __instance._possibleTargetsWithPriorities.Keys.Where(t => t is Vessel && !t.IsDestroyed && AllShut(unit, t)).ToList())
                    __instance._possibleTargetsWithPriorities.Remove(t);
            }
            catch (Exception e) { Failed(e); }
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.AddEngageTask))]
    internal static class OrderPatch
    {
        static bool Prefix(ObjectBase __instance, EngageTask engageTask)
        {
            if (engageTask == null || engageTask._isAutoAttack || !__instance.IsPlayerObject || !Battery(__instance)) return true;
            try
            {
                var ap = engageTask._ammunition?._ap;
                if (!Skims(ap)) return true;
                var target = engageTask._targetObject;
                double shut = Shut(__instance, target != null ? new GeoPosition(target.transform.position) : engageTask._targetGeoPosition, ap);
                if (shut < 0) return true;
                double now = GameTime.missionElapsedTime;
                if (Told.Count > 100) Told.Clear();
                if (!Told.TryGetValue(__instance, out double at) || now < at || now - at > SayAgain)
                {
                    Told[__instance] = now;
                    Globals._mainGameViewModel?.RaiseAlert(__instance, $"${{Name}}: holding fire, high ground {shut:0.#} nm out is in the way of the missile");
                    Plugin.Log.LogInfo($"Hills in the way: {__instance.getUIDAndName()} does not fire {engageTask._ammoId} at {(target == null ? "a place" : target.getUIDAndName())}, ground {shut:0.0} nm out.");
                }
                return false;
            }
            catch (Exception e) { Failed(e); return true; }
        }
    }
}
