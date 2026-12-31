using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// "Fall back" means fall back. An aircraft guiding a missile at an air target keeps facing that target whatever it is told:
/// the game skips the usual cease fire for it, and a waypoint behind it only shifts how far off the nose it holds the target;
/// Return to Base waits until the missile is done. Now a move order that leads away from everything the aircraft is attacking
/// (more than 90 degrees off), or Return to Base, ends the guiding, and the aircraft leaves the air contacts known at
/// that moment alone until it gets there (<see cref="CeaseFireHolds"/>), or it would turn straight back into the attack.
/// Its missiles fly on with their own seeker. A waypoint to the side or ahead keeps the missile guided, as in the game.
/// </summary>
internal static class FallBack
{
    private static bool _failedLogged;

    private static void Fail(Exception e)
    {
        if (!_failedLogged) Plugin.Log.LogWarning("Fall back: " + e.GetBaseException().Message);
        _failedLogged = true;
    }

    private static bool Ours(ObjectBase u) => u is Aircraft && !u.IsDestroyed && u.IsPlayerObject && u._ai != null;

    /// <summary>The air targets the aircraft is guiding at, aiming at or going for.</summary>
    private static List<Vector3> Targets(ObjectBase u)
    {
        var list = u._alignmentTasks.Select(t => t?._targetObject).ToList();
        list.Add(u._ai._objectToDestroy);
        return list.Where(t => t != null && !t.IsDestroyed && t.isAirTarget()).Distinct().Select(t => t.transform.position).ToList();
    }

    private static bool Away(Vector3 from, Vector3 to, List<Vector3> targets)
    {
        Vector3 way = to - from;
        way.y = 0f;
        return targets.All(t => { var at = t - from; at.y = 0f; return Vector3.Dot(way, at) < 0f; });
    }

    private static void Break(ObjectBase u, string order, bool hold = true)
    {
        bool guiding = u.HasGuidingAlignment();
        u._ai._objectToDestroy = null;
        u._ai._objectsToDestroyList.Clear();
        u.ClearEngageTasks();
        if (hold) CeaseFireHolds.FallBack(u);
        Plugin.Log.LogInfo($"Fall back: {u.getUIDAndName()} breaks off on your order ({order}{(guiding ? ", was guiding a missile" : "")}).");
    }

    /// <summary>The aircraft an order to this unit moves: the unit, or its whole formation.</summary>
    private static List<ObjectBase> Movers(ObjectBase u)
    {
        if (Globals._passOrdersToFormationMembers && u.FollowingFormation) u = u.Formation?.LeaderStation?.UnitObject ?? u;
        var list = new List<ObjectBase> { u };
        if (u.IsFormationLeader && u.Formation != null)
            list.AddRange(u.Formation.Stations.Select(s => s?.UnitObject).Where(o => o != null && o != u && o.FollowingFormation));
        return list.Where(Ours).ToList();
    }

    [HarmonyPatch]
    internal static class MovePatch
    {
        private static readonly MethodInfo Method = AccessTools.Method(AccessTools.TypeByName("SeapowerUI.ViewModels.UnitSelectedState"), "HandleUnit");
        static bool Prepare() => Method != null;
        static MethodBase TargetMethod() => Method;

        private static bool Plain => !(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));

        static void Prefix(ObjectBase obj, object hit, out Dictionary<ObjectBase, List<Vector3>> __state)
        {
            __state = null;
            try
            {
                if (!Settings.FallBackWhileGuiding.Value && !Settings.MoveOrdersHold.Value || !(obj is Aircraft) || hit == null || hit.GetType().Name != "MapViewModel" || !Plain) return;
                __state = Movers(obj).ToDictionary(u => u, Targets);
            }
            catch (Exception e) { Fail(e); }
        }

        static void Postfix(GeoPosition position, bool __result, Dictionary<ObjectBase, List<Vector3>> __state)
        {
            if (__state == null || !__result) return;
            try
            {
                Vector3 to = position.ToUnity();
                foreach (var kv in __state)
                {
                    if (!Ours(kv.Key)) continue;
                    CeaseFireHolds.EndFallBack(kv.Key); // a new move order: judged afresh
                    if (Settings.MoveOrdersHold.Value) CeaseFireHolds.OnCourse(kv.Key);
                    if (Settings.FallBackWhileGuiding.Value && kv.Value.Count > 0 && Away(kv.Key.transform.position, to, kv.Value)) Break(kv.Key, "move");
                    // The game lets a wingman go on with an attack it has begun. Not while it guides a missile: that is the rule above.
                    else if (Settings.MoveOrdersHold.Value && !kv.Key.HasGuidingAlignment()
                             && (CeaseFireHolds.OffCourse(kv.Key, kv.Key._ai?._objectToDestroy) || kv.Key._alignmentTasks.Any(t => CeaseFireHolds.OffCourse(kv.Key, t?._targetObject)))) Break(kv.Key, "move", hold: false);
                }
            }
            catch (Exception e) { Fail(e); }
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.setOrder), typeof(SeaPower.Order.Type), typeof(ObjectBase), typeof(bool))]
    internal static class HomePatch
    {
        static void Postfix(ObjectBase __instance, SeaPower.Order.Type type, bool displayOrderText)
        {
            if (type != SeaPower.Order.Type.ReturnToBase || !displayOrderText) return;
            try
            {
                if (!Settings.FallBackWhileGuiding.Value || !Ours(__instance)) return;
                // Given by hand (a click or a key this moment), not by the game's own patrol reliefs.
                if (!Input.anyKey && !Input.GetMouseButtonUp(0)) return;
                foreach (var u in Movers(__instance))
                    if (u.Aligning && Targets(u).Count > 0) Break(u, "return to base");
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
