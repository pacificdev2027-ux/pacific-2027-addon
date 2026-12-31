using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The game takes a wingman out of its flight when it is sent home, and leaves it on its own when that order is called
/// off by a cease fire. Here it goes back to the flight it left.
/// </summary>
internal static class FlightRestore
{
    private static readonly Dictionary<ObjectBase, UnitFormation> Left = new Dictionary<ObjectBase, UnitFormation>();
    /// <summary>Those whose return was called off, and until when their leader's may be called off as well.</summary>
    private static readonly Dictionary<ObjectBase, float> Back = new Dictionary<ObjectBase, float>();

    private static readonly AccessTools.FieldRef<SeaPower.Order, ObjectBase> Unit = AccessTools.FieldRefAccess<SeaPower.Order, ObjectBase>("_baseUnit");

    private static bool Returning(ObjectBase u) => u.CurrentOrder?.Value?.OrderType == SeaPower.Order.Type.ReturnToBase;

    [HarmonyPatch(typeof(SeaPower.Order), nameof(SeaPower.Order.setOrder))]
    internal static class SentHomePatch
    {
        static void Prefix(SeaPower.Order __instance, SeaPower.Order.Type type)
        {
            try
            {
                if (type != SeaPower.Order.Type.ReturnToBase) return;
                var u = Unit(__instance);
                if (u == null || !u.IsPlayerObject || !u.IsAirUnit || !u.IsFormationWingman) return;
                foreach (var gone in Left.Keys.Where(k => k == null || k.IsDestroyed).ToList()) Left.Remove(gone);
                Left[u] = u.Formation;
                Back.Remove(u);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Flight restore: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.CeaseFire))]
    internal static class CalledOffPatch
    {
        static void Prefix(ObjectBase __instance, out bool __state) =>
            __state = Left.Count > 0 && __instance != null && Left.ContainsKey(__instance) && Returning(__instance);

        static void Postfix(ObjectBase __instance, bool __state)
        {
            if (__state && !Returning(__instance)) Back[__instance] = Time.unscaledTime + 3f;
        }
    }

    /// <summary>A frame later, when the whole flight has had the order, not only its first aircraft.</summary>
    [HarmonyPatch(typeof(InputHandler), "handleGameplayHotkeys")]
    internal static class TickPatch
    {
        static void Prefix()
        {
            if (Back.Count == 0) return;
            foreach (var kv in Back.ToList())
            {
                var u = kv.Key;
                try
                {
                    bool gone = u == null || u.IsDestroyed || !Left.ContainsKey(u) || u.Formation != null || Returning(u);
                    var flight = gone ? null : Left[u];
                    var lead = flight?.LeaderStation?.UnitObject;
                    if (gone || lead == null || lead.IsDestroyed || lead.Formation != flight) { Back.Remove(u); continue; }
                    if (Returning(lead)) { if (Time.unscaledTime > kv.Value) Back.Remove(u); continue; } // the leader does go home
                    Back.Remove(u);
                    Left.Remove(u);
                    if (!UnitFormation.CheckFormationJoin(lead, u)) continue;
                    flight.AddUnit(u);
                    Plugin.Log.LogInfo($"Return to base called off: {u.getUIDAndName()} back in the flight of {lead.getUIDAndName()}.");
                }
                catch (Exception e) { Back.Remove(u); Plugin.Log.LogWarning("Flight restore: " + e.Message); }
            }
        }
    }
}
