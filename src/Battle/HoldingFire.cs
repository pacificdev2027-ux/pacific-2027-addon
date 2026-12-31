using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// A fighter of ours can sit well inside its missile's reach of a target it was told to attack and not fire, with nothing
/// on screen saying why. After 15 seconds of that it now says what it is waiting for, in the message list and the log.
/// </summary>
[HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.HandleEngageTasks))]
internal static class HoldingFire
{
    private const double LookEvery = 3, SayAfter = 15, SayAgainAfter = 60;

    private sealed class Wait { public ObjectBase Target; public double Since = -1, NextLook, NextSay; }

    private static readonly ConditionalWeakTable<ObjectBase, Wait> Waits = new ConditionalWeakTable<ObjectBase, Wait>();
    private static bool _failedLogged;

    static void Postfix(ObjectBase __instance)
    {
        if (!(__instance is Aircraft) || !__instance.IsPlayerObject || !Settings.HoldingFireReason.Value) return;
        try { Look(__instance); }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning("Holding fire: " + e.GetBaseException().Message);
            _failedLogged = true;
        }
    }

    private static void Look(ObjectBase me)
    {
        var target = me._ai?._objectToDestroy;
        if (target == null && !Waits.TryGetValue(me, out _)) return;
        var wait = Waits.GetOrCreateValue(me);
        double now = GameTime.missionElapsedTime;
        if (target == null || target != wait.Target || now < wait.NextLook - LookEvery) // another target, or another battle
        {
            wait.Target = target; wait.Since = -1; wait.NextLook = 0; wait.NextSay = 0;
        }
        if (target == null || now < wait.NextLook) return;
        wait.NextLook = now + LookEvery;
        if (target.IsDestroyed || !target.isAirTarget() || me._alignmentTasks.Any(t => t._isGuidingWeapon)) { wait.Since = -1; return; }

        var system = me._obp._weaponSystems.FirstOrDefault(w => w._executingEngageTask && w._targetObject == target);
        var queued = me._currentEngageTasks.FirstOrDefault(t => t._targetObject == target);
        var ammo = system?._ammoForEngage ?? queued?._ammunition;
        if (ammo?._ap == null || ammo._ap._type != Ammunition.Type.Missile) { wait.Since = -1; return; }
        if (system == null && me is Aircraft plane && plane.EngageTaskBeyondShotRange(queued)) { wait.Since = -1; return; } // closing in for a surer shot

        var reach = me.GetMaxEngagementRanges(target, ammo, requireOpenSensorChannel: false);
        float distance = (target.transform.position - me.transform.position).magnitude;
        if (reach.KinematicRange < distance) { wait.Since = -1; return; } // still flying into range: as it should be
        if (wait.Since < 0) wait.Since = now;
        if (now - wait.Since < SayAfter || now < wait.NextSay) return;
        wait.NextSay = now + SayAgainAfter;

        string why = Why(system, queued, ammo, reach, distance);
        var issues = reach.SensorData.EngagementIssues;
        Plugin.Log.LogInfo($"Holding fire: {me.getUIDAndName()} at {target.getUIDAndName()} with {ammo._ap._displayedName}: {why} "
            + $"[state {(system == null ? "queued" : system._engageState.ToString())}, issues {(issues == null || issues.Count == 0 ? "none" : string.Join("+", issues))}, "
            + $"track {(target.GetMapVehicle(me._taskforce) != null ? "held" : "lost")}, waiting {now - wait.Since:0} s]");
        Globals._mainGameViewModel?.RaiseAlert(me, target, $"Holding {ammo._ap._displayedName}: {why}");
    }

    private static string Why(WeaponSystem system, EngageTask queued, Ammunition ammo, ObjectBase.EngagementRange reach, float distance)
    {
        var issues = reach.SensorData.EngagementIssues;
        if (reach.SensorRange < distance)
            return issues != null && (issues.Contains(ObjectBase.EngagementIssue.Jammed) || issues.Contains(ObjectBase.EngagementIssue.DefensiveJamming))
                ? "radar is jammed, must get closer" : "radar can't lock the target yet";
        if (reach.TerrainRange < distance) return "terrain or the horizon is in the way";
        if (system == null) return "no launcher is free for this shot";
        switch (system._engageState)
        {
            case WeaponSystem.EngageState.PrelaunchSensorAlignment:
            case WeaponSystem.EngageState.PrelaunchSensorCheck: return "radar has no lock";
            case WeaponSystem.EngageState.CheckingAbort: return "radar has no free guidance channel";
            case WeaponSystem.EngageState.OpeningSystem: return "weapon bay not open";
            case WeaponSystem.EngageState.TargetIsNotInFiringArcs:
            case WeaponSystem.EngageState.TargetIsNotInVerticalArc: return "target is outside the firing arc";
            case WeaponSystem.EngageState.LauncherTooLow: return "too low to launch";
            case WeaponSystem.EngageState.LauncherTooHigh: return "too high to launch";
            case WeaponSystem.EngageState.SpeedTooLow: return "too slow to launch";
            case WeaponSystem.EngageState.SpeedTooHigh: return "too fast to launch";
            case WeaponSystem.EngageState.TargetTooClose: return "target is too close";
            case WeaponSystem.EngageState.MissileCanNotReachTarget: return "missile can't turn onto the target from here";
            default: return "waiting (" + system._engageState + ")";
        }
    }
}
