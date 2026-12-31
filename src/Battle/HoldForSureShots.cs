using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Ships, ground launchers and aircraft (whose: <see cref="SameRules"/>) firing on their own open fire at an aircraft from the farthest point a missile
/// could reach it if it hardly turned away. It does turn away, the missile falls short, and the next one is fired, until
/// the magazine is empty. They now wait until the target is about where it can no longer outrun the missile, by the game's own
/// estimate (the one its attack menu uses). Fighters keep closing in meanwhile; a ship may use a longer-ranged missile.
/// Missiles as targets, and shots ordered by hand, are not held. Only when to fire changes, no weapon's figures.
/// </summary>
internal static class HoldForSureShots
{
    private struct Known { public float Range; public double Game; public float Real; }

    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static readonly Dictionary<(int, int, AmmunitionParameters), Known> Cache = new Dictionary<(int, int, AmmunitionParameters), Known>();
    private static bool _failedLogged;

    private static void Failed(Exception e)
    {
        if (!_failedLogged) Plugin.Log.LogWarning($"Hold for sure shots: {e.GetBaseException().Message}; the game's own range applies.");
        _failedLogged = true;
    }

    /// <summary>The distance to open fire from. The estimate is costly, so it is kept a few game seconds and half a real one.</summary>
    private static float RangeFor(ObjectBase shooter, ObjectBase target, Ammunition ammo, float max)
    {
        var key = (shooter.UniqueID, target.UniqueID, ammo._ap);
        double game = GameTime.missionElapsedTime;
        float real = Time.realtimeSinceStartup;
        if (Cache.TryGetValue(key, out var known) && game >= known.Game && (game - known.Game < 3 || real - known.Real < 0.5f))
            return Math.Min(known.Range, max);
        if (Cache.Count > 3000) Cache.Clear();
        float range = SureShot.Range(ammo._ap.NoEscapeRangePrecise(shooter, target, max, 5), max, Settings.SureShotMargin.Value);
        range = Math.Max(range, Math.Min(max, ammo._ap._launchRangesInUnity.x * 1.5f)); // never inside its minimum range
        Cache[key] = new Known { Range = range, Game = game, Real = real };
        return range;
    }

    /// <summary>A fighter with a target beyond shot range flies toward it and does not fire yet.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.EngageTaskBeyondShotRange))]
    internal static class FighterPatch
    {
        static void Postfix(Aircraft __instance, EngageTask task, ref bool __result)
        {
            if (__result || !Settings.HoldForSureShots.Value) return;
            try
            {
                if (task == null || !task._isAutoAttack || !(task._targetObject is Aircraft target) || target.IsDestroyed || !SameRules.For(__instance)) return;
                var ammo = task._ammunition;
                if (ammo?._ap == null || ammo._ap._type != Ammunition.Type.Missile) return;
                float distance = (target.transform.position - __instance.transform.position).magnitude;
                float max = __instance.GetMaxRangeForAmmo(ammo, target);
                __result = distance > (StealthStandOff.Holds(__instance) ? StealthStandOff.FireRange(max) : RangeFor(__instance, target, ammo, max));
            }
            catch (Exception e) { Failed(e); }
        }
    }

    private static ObjectBase _shooter, _target; // while a ship or ground launcher picks a missile for an aircraft
    private static double _distance;

    [HarmonyPatch(typeof(AI), "SelectLauncherAmmoForAutoEngage")]
    internal static class ShipPatch
    {
        static void Prefix(AI __instance, ObjectBase targetObject, double dist)
        {
            _shooter = null;
            if (!Settings.HoldForSureShots.Value || !(targetObject is Aircraft)) return;
            var me = BaseObject(__instance);
            if (me == null || me.IsAirUnit || me._taskforce == null || !SameRules.For(me)) return;
            _shooter = me; _target = targetObject; _distance = dist;
        }

        static void Finalizer() { _shooter = null; _target = null; }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.GetMaxRangeForAmmo))]
    internal static class ShipRangePatch
    {
        static void Postfix(ObjectBase __instance, Ammunition ammo, ObjectBase targetObject, ref float __result)
        {
            if ((object)_shooter == null || (object)__instance != _shooter || (object)targetObject != _target) return;
            if (_distance > __result || ammo?._ap == null || ammo._ap._type != Ammunition.Type.Missile) return; // out of reach anyway
            try { __result = RangeFor(__instance, targetObject, ammo, __result); }
            catch (Exception e) { Failed(e); }
        }
    }
}
