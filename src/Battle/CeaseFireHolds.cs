using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The game's Cease Fire only drops the present attack. A fighter on Weapons Tight (or Free) still picks hostile aircraft
/// in range on its own, so a second later it was back on the target it had just been called off. Now an aircraft of ours
/// told to cease fire leaves alone every air contact known at that moment, and whatever it was attacking. A contact is
/// fair game again once we order an attack on it, set Weapons Free, or it fires at that aircraft; new contacts always are.
/// </summary>
internal static class CeaseFireHolds
{
    private sealed class Hold { public HashSet<ObjectBase> Targets = new HashSet<ObjectBase>(); public bool WasFree; public bool Moving; }

    private static readonly Dictionary<ObjectBase, Hold> Holds = new Dictionary<ObjectBase, Hold>();
    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static readonly AccessTools.FieldRef<PatrolZone, List<ObjectBase>> Attached = AccessTools.FieldRefAccess<PatrolZone, List<ObjectBase>>("_attachedUnits");
    private static int _ordered; // above 0 while a cease fire the player gave is being passed on
    private static bool _failedLogged;

    private static void Fail(Exception e)
    {
        if (!_failedLogged) Plugin.Log.LogWarning("Cease fire holds: " + e.GetBaseException().Message);
        _failedLogged = true;
    }

    /// <summary>A cease fire given by the player through the add-on's own menus.</summary>
    internal static void Order(ObjectBase unit)
    {
        _ordered++;
        try { unit.CeaseFire(report: false); }
        finally { _ordered--; }
    }

    /// <summary>The aircraft was ordered away from its targets: it leaves the known contacts alone until it gets there.</summary>
    internal static void FallBack(ObjectBase unit) => Begin(unit, moving: true);

    internal static void EndFallBack(ObjectBase unit)
    {
        if (Holds.TryGetValue(unit, out var hold) && hold.Moving) Holds.Remove(unit);
    }

    /// <summary>Still on its way: a waypoint left (its own, or its leader's), or going home.</summary>
    private static bool OnItsWay(ObjectBase unit)
    {
        var lead = unit.FollowingFormation ? unit.Formation?.LeaderStation?.UnitObject ?? unit : unit;
        return unit.HasWaypoints() || lead.HasWaypoints() || unit.CurrentOrder?.Value?.OrderType == SeaPower.Order.Type.ReturnToBase;
    }

    // Aircraft on a move order given by hand, each with the contacts we have ordered it to attack since.
    private static readonly Dictionary<ObjectBase, HashSet<ObjectBase>> Courses = new Dictionary<ObjectBase, HashSet<ObjectBase>>();
    private const float AheadDegrees = 60f;

    /// <summary>
    /// The player sent the aircraft somewhere. The game lets it pick a new target a second later, and an attack comes before
    /// its waypoints, so it turned off again. Until it gets there it now starts no attack of its own on an aircraft that is
    /// not roughly ahead on its way, also one seen only later. An attack we order, or Weapons Free set afterwards, ends that.
    /// </summary>
    internal static void OnCourse(ObjectBase unit)
    {
        foreach (var gone in Courses.Keys.Where(k => k == null || k.IsDestroyed).ToList()) Courses.Remove(gone);
        Courses[unit] = new HashSet<ObjectBase>();
        Plugin.Log.LogInfo($"Move order: {unit.getUIDAndName()} keeps to its way and starts no attack on aircraft that are not ahead of it.");
    }

    internal static bool OffCourse(ObjectBase unit, ObjectBase target)
    {
        if (Courses.Count == 0 || unit == null || target == null || !target.IsAirUnit || !Courses.TryGetValue(unit, out var allowed)) return false;
        var lead = unit.FollowingFormation ? unit.Formation?.LeaderStation?.UnitObject ?? unit : unit;
        var guide = lead.HasWaypoints() ? lead : unit; // a wingman's own waypoint is only its place beside the leader
        if (!Settings.MoveOrdersHold.Value || !guide.HasWaypoints() || guide.GetLastWaypoint()?._waypointsData.Count > 0) // there, or a loop: a patrol
        {
            Courses.Remove(unit);
            return false;
        }
        if (allowed.Contains(target)) return false;
        Vector3 way = guide.GetCurrentActiveWaypointGeoPos().ToUnity() - guide.transform.position, at = target.transform.position - unit.transform.position;
        way.y = at.y = 0f;
        return Vector3.Angle(way, at) > AheadDegrees;
    }

    private static void Begin(ObjectBase unit, bool moving = false)
    {
        if (!moving && !Settings.CeaseFireHolds.Value || !unit.IsPlayerObject || !unit.IsAirUnit || unit._ai == null || unit._taskforce == null) return;
        foreach (var gone in Holds.Keys.Where(k => k == null || k.IsDestroyed).ToList()) Holds.Remove(gone);
        var hold = new Hold { WasFree = unit._weaponStatus == ObjectBase.WeaponStatus.Free, Moving = moving };
        foreach (var kv in unit._taskforce.PlottingTable.LocalVehicles)
            if (kv.Key != null && !kv.Key.IsDestroyed && kv.Key.IsAirUnit && kv.Key._taskforce != unit._taskforce) hold.Targets.Add(kv.Key);
        if (unit._ai._objectToDestroy != null) hold.Targets.Add(unit._ai._objectToDestroy);
        foreach (var t in unit._ai._objectsToDestroyList) if (t != null) hold.Targets.Add(t);
        if (Holds.TryGetValue(unit, out var old) && !old.Moving) hold.Moving = false; // a cease fire given by hand lasts
        if (old != null) hold.Targets.UnionWith(old.Targets.Where(t => t != null));
        Holds[unit] = hold;
        Plugin.Log.LogInfo($"{(moving ? "Fall back" : "Cease fire")}: {unit.getUIDAndName()} leaves {hold.Targets.Count} known contact(s) alone.");
    }

    /// <summary>The aircraft's hold, with whatever has ended it taken into account; null if it has none.</summary>
    private static Hold Of(ObjectBase unit)
    {
        if (unit == null || Holds.Count == 0 || !Holds.TryGetValue(unit, out var hold)) return null;
        bool free = unit._weaponStatus == ObjectBase.WeaponStatus.Free;
        bool over = hold.Moving ? !Settings.FallBackWhileGuiding.Value || !OnItsWay(unit) : !Settings.CeaseFireHolds.Value;
        if (over || free && !hold.WasFree) { Holds.Remove(unit); return null; }
        hold.WasFree = free;
        if (hold.Moving) return hold; // shot at on the way: it dodges, and does not turn back to fight
        foreach (var threat in unit._threats)
            if (threat is WeaponBase w && w._launchPlatform != null) hold.Targets.Remove(w._launchPlatform); // it shoots at us
        return hold;
    }

    internal static bool Holding(ObjectBase unit, ObjectBase target) => target != null && (Of(unit)?.Targets.Contains(target) == true || OffCourse(unit, target));

    internal static void Release(ObjectBase unit, ObjectBase target)
    {
        if (unit != null && target != null && Holds.TryGetValue(unit, out var hold)) hold.Targets.Remove(target);
        if (unit != null && target != null && Courses.TryGetValue(unit, out var allowed)) allowed.Add(target);
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.CeaseFire))]
    internal static class UnitPatch
    {
        static void Prefix(ObjectBase __instance, bool report, out bool __state)
        {
            __state = report && __instance.IsPlayerObject;
            if (__state) _ordered++;
            if (_ordered == 0) return;
            try { Begin(__instance); }
            catch (Exception e) { Fail(e); }
        }

        static void Finalizer(bool __state) { if (__state) _ordered--; }
    }

    [HarmonyPatch(typeof(UnitFormation), nameof(UnitFormation.CeaseFire))]
    internal static class FormationPatch
    {
        static void Prefix(UnitFormation __instance, bool message, out bool __state)
        {
            __state = message && __instance.LeaderStation?.UnitObject != null && __instance.LeaderStation.UnitObject.IsPlayerObject;
            if (__state) _ordered++;
        }

        static void Finalizer(bool __state) { if (__state) _ordered--; }
    }

    /// <summary>What an aircraft may engage on its own.</summary>
    [HarmonyPatch(typeof(AI), "GetPossibleTargetsList")]
    internal static class TargetsPatch
    {
        static void Postfix(AI __instance)
        {
            if (Holds.Count == 0 && Courses.Count == 0) return;
            try
            {
                var unit = BaseObject(__instance);
                if (unit != null && Courses.ContainsKey(unit))
                    foreach (var t in __instance._possibleTargetsWithPriorities.Keys.Where(t => t != __instance._objectToDestroy && OffCourse(unit, t)).ToList())
                        __instance._possibleTargetsWithPriorities.Remove(t);
                var hold = Of(unit);
                if (hold == null) return;
                foreach (var t in hold.Targets)
                    if (t != __instance._objectToDestroy) __instance._possibleTargetsWithPriorities.Remove(t);
            }
            catch (Exception e) { Fail(e); }
        }
    }

    /// <summary>A CAP station hands its aircraft the threats near it, whatever they were told.</summary>
    [HarmonyPatch(typeof(PatrolZone), "AssignCAPTargets")]
    internal static class CapPatch
    {
        static void Postfix(PatrolZone __instance)
        {
            if (Holds.Count == 0) return;
            try
            {
                foreach (var unit in Attached(__instance))
                {
                    var hold = Of(unit);
                    if (hold != null) unit._ai?._objectsToDestroyList.RemoveAll(t => hold.Targets.Contains(t));
                }
            }
            catch (Exception e) { Fail(e); }
        }
    }

    /// <summary>An attack we order on a contact ends the hold on it, for the whole formation when it attacks together.</summary>
    [HarmonyPatch]
    internal static class AttackPatch
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(AI), nameof(AI.AircraftAttackByClick));
            yield return AccessTools.Method(typeof(AI), nameof(AI.AutoAttackByClick));
        }

        static void Postfix(AI __instance, ObjectBase targetObject)
        {
            if (Holds.Count == 0 && Courses.Count == 0) return;
            try
            {
                var unit = BaseObject(__instance);
                Release(unit, targetObject);
                if (unit?.Formation != null && unit.FollowingFormation)
                    foreach (var s in unit.Formation.Stations)
                        if (s?.UnitObject?._ai != null && (s.UnitObject._ai._objectToDestroy == targetObject || s.UnitObject._ai._objectsToDestroyList.Contains(targetObject)))
                            Release(s.UnitObject, targetObject);
            }
            catch (Exception e) { Fail(e); }
        }
    }

    /// <summary>Weapons Free chosen again after a cease fire, even if it was Free before.</summary>
    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.SetWeaponStatus))]
    internal static class StatusPatch
    {
        static void Postfix(ObjectBase __instance, ObjectBase.WeaponStatus status)
        {
            if (status != ObjectBase.WeaponStatus.Free) return;
            Holds.Remove(__instance);
            Courses.Remove(__instance);
        }
    }
}
