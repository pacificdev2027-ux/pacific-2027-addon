using System;
using System.Linq;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// Aircraft (whose: <see cref="SameRules"/>) engaging on their own leave an enemy aircraft alone while two missiles of their side are already on their way
/// to it (or about to be fired at it by their aircraft), and take another target or keep their missiles. The game's own check
/// lets more pile up on one aircraft. When those missiles miss or are defeated, the target is free to be engaged again.
/// Attacks ordered by hand are never held back. Only who shoots at what changes; no weapon's figures are touched.
/// </summary>
[HarmonyPatch(typeof(AI), "CheckIfAlreadyHandled")]
internal static class SpreadShots
{
    internal const int Enough = 2;
    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static bool _failedLogged;

    private static bool IsMissile(Ammunition ammo) => ammo?._ap != null && ammo._ap._type == Ammunition.Type.Missile;

    /// <summary>Missiles of <paramref name="shooter"/>'s side in flight to the target, plus those our aircraft in range of it are about to fire.</summary>
    internal static int Committed(ObjectBase shooter, ObjectBase target)
    {
        int n = target._incomingWeapons.Count(w => w != null && !w.IsDestroyed && !w.IsDefeatedShot && w._ap != null
                                                   && w._ap._type == Ammunition.Type.Missile && w._taskforce == shooter._taskforce);
        foreach (var other in shooter._taskforce._taskforceAircraft)
        {
            if (other == null || other.IsDestroyed) continue;
            var orders = other._currentEngageTasks.Where(t => t != null && t._targetObject == target && IsMissile(t._ammunition)
                                                              && !(other is Aircraft plane && plane.EngageTaskBeyondShotRange(t))).ToList(); // still closing in: no shot yet
            var firing = other._obp._weaponSystems.FirstOrDefault(s => s._executingEngageTask && s._targetObject == target && IsMissile(s._ammoForEngage));
            var ammo = orders.Count > 0 ? orders[0]._ammunition : firing?._ammoForEngage;
            if (ammo == null) continue;
            float distance = (target.transform.position - other.transform.position).magnitude;
            if (distance > other.GetMaxRangeForAmmo(ammo, target)) continue; // still flying out to it: no shot yet
            if (SameRules.For(other) && !ShooterInRange.CanShoot(other, target, distance)) continue; // facing away or dodging: it would block the others for nothing
            n += Math.Max(orders.Sum(t => Math.Max(0, t._shotsToFire)), firing != null ? 1 : 0);
        }
        return n;
    }

    static void Postfix(AI __instance, ObjectBase targetObject, bool shareWeaponsLink, ref bool __result)
    {
        // Not sharing: the target is one the player ordered this aircraft to attack.
        if (__result || !shareWeaponsLink || !Settings.SpreadShots.Value || targetObject == null) return;
        try
        {
            if (!targetObject.IsAirUnit) return;
            var me = BaseObject(__instance);
            if (me == null || me.IsDestroyed || !SameRules.For(me) || !(me is Aircraft) || me._taskforce == null) return;
            if (Committed(me, targetObject) >= Enough) __result = true;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Spread shots: {e.GetBaseException().Message}; the game's own rule applies.");
            _failedLogged = true;
        }
    }
}
