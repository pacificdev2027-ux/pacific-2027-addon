using System;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// Our aircraft always dodge a missile coming at them. A manual course (OrderSetCourse) puts a unit in the game's
/// PlayerOverride state, which has the same priority as AdvancedMissileEvasion, so the dodge could never take over
/// and the aircraft flew straight on into the missile. When a missile is inbound at one of our aircraft that is
/// under a manual course, the override is dropped so the game's own evasion takes over; afterwards the aircraft
/// carries on with its order as usual.
/// </summary>
[HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.CheckForThreateningMissile))]
internal static class DodgeOverridesCourse
{
    private static bool _failedLogged;

    static void Postfix(ObjectBase __instance)
    {
        if (!Settings.DodgeOverridesCourse.Value) return;
        try
        {
            if (!(__instance is Aircraft aircraft) || !aircraft._playerCommandOverride || !aircraft.IsPlayerObject || aircraft.IsDestroyed) return;
            var missile = aircraft.ThreateningMissile;
            if (missile == null || missile.IsDestroyed || missile.CurrentTarget != aircraft) return;
            aircraft._playerCommandOverride = false;
            Plugin.Log.LogInfo($"Missile inbound: {aircraft.name} drops its manual course to evade.");
        }
        catch (Exception ex)
        {
            if (!_failedLogged) Plugin.Log.LogWarning("Dodge overrides course: " + ex.Message);
            _failedLogged = true;
        }
    }
}
