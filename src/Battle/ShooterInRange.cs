using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Before an aircraft engages an air target on its own, the game asks whether a friendly fighter is closer to it and,
/// if one is, holds fire and leaves the target to that fighter. It doesn't ask whether that fighter can reach the target:
/// a fighter that is merely nearer (still out of its own missile range, or carrying only short-range missiles) is enough
/// to hold an F-35 that has the target in range. For aircraft (whose: <see cref="SameRules"/>) that are themselves in range, a closer fighter counts
/// only when it can take the shot itself: target in its range and ahead of it, no missile to dodge, not told to hold fire.
/// </summary>
[HarmonyPatch(typeof(AI), "CloserEligibleShooterExists")]
internal static class ShooterInRange
{
    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static readonly AccessTools.FieldRef<AI, ObjectBase> ObjectToDestroy = AccessTools.FieldRefAccess<AI, ObjectBase>("_objectToDestroy");
    private static bool _failedLogged;

    /// <summary>CurrentOrder is a UniRx ReactiveProperty, which this plugin doesn't reference: read it by reflection.</summary>
    private static bool Returning(ObjectBase unit)
    {
        object prop = Traverse.Create(unit).Property("CurrentOrder").GetValue();
        var order = prop == null ? null : Traverse.Create(prop).Property("Value").GetValue() as Order;
        return order != null && order.OrderType == Order.Type.ReturnToBase;
    }

    private const float AheadDegrees = 75f;

    /// <summary>The fighter is in a position to fire at the target now, not merely near it.</summary>
    internal static bool CanShoot(ObjectBase unit, ObjectBase target, float distance)
    {
        if (Returning(unit) || unit._weaponStatus == ObjectBase.WeaponStatus.Hold || CeaseFireHolds.Holding(unit, target)) return false;
        if (unit is Aircraft plane && plane.ThreateningMissile != null) return false; // it dodges, or is about to
        return Ahead(unit.transform.forward, target.transform.position - unit.transform.position) && unit._ai.IsWithinEngagementRange(target, distance);
    }

    /// <summary>The target is ahead, seen from above.</summary>
    internal static bool Ahead(Vector3 nose, Vector3 way)
    {
        nose.y = way.y = 0f;
        return Vector3.Angle(nose, way) <= AheadDegrees;
    }

    /// <summary>
    /// Once it has a target, a fighter dropped it again as soon as a closer friendly fighter had the same one, able to shoot
    /// or not; an attack ordered by hand too. With an enemy flying through a group the closest changes all the time, and
    /// nobody fired. A fighter that has the target in its range now keeps its attack.
    /// </summary>
    [HarmonyPatch(typeof(AI), "CloserAlliedShooterHolds")]
    internal static class KeepAttack
    {
        static void Postfix(AI __instance, ObjectBase target, ref bool __result)
        {
            if (!__result || !Settings.ShooterInRange.Value || target == null) return;
            try
            {
                var me = BaseObject(__instance);
                if (me == null || me.IsDestroyed || !SameRules.For(me) || !(me is Aircraft)) return;
                if (__instance.IsWithinEngagementRange(target, (target.transform.position - me.transform.position).magnitude)) __result = false;
            }
            catch (Exception e) { Failed(e); }
        }
    }

    private static void Failed(Exception e)
    {
        if (!_failedLogged) Plugin.Log.LogWarning($"Shooter in range: {e.GetBaseException().Message}; the game's own rule applies.");
        _failedLogged = true;
    }

    static void Postfix(AI __instance, ObjectBase target, ref bool __result)
    {
        if (!__result || !Settings.ShooterInRange.Value || target == null) return;
        try
        {
            var me = BaseObject(__instance);
            if (me == null || me.IsDestroyed || !SameRules.For(me) || !(me is Aircraft) || me._taskforce == null) return;
            float mine = (target.transform.position - me.transform.position).magnitude;
            if (!__instance.IsWithinEngagementRange(target, mine)) return; // out of range ourselves: leave it to the closer one

            foreach (var other in me._taskforce._taskforceAircraft)
            {
                if (other == null || other == me || other.IsDestroyed || other._ai == null || !other._currentLoadoutCapabilities.HasAAM) continue;
                float theirs = (target.transform.position - other.transform.position).magnitude;
                if (theirs >= mine) continue;
                var busy = ObjectToDestroy(other._ai);
                if (busy != null && busy != target) continue;
                if (other.GetEngagePriority(target) >= 100) continue;
                if (CanShoot(other, target, theirs)) return; // a closer fighter can really take it
            }
            __result = false; // nobody closer can reach it: we fire
        }
        catch (Exception e) { Failed(e); }
    }
}
