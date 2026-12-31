using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// An aircraft flying in formation never starts the game's identify task: the game only moves to it from the default
/// state, not from "moving in formation". So a right-click Identify given to a wingman was accepted (voice line and
/// log) but silently did nothing, and its status never changed. When the player orders a wingman to identify, it now
/// breaks off (its station is set to act independently), flies the identification, and rejoins its station when done.
/// </summary>
internal static class IdentifyBreaksFormation
{
    private static readonly HashSet<Aircraft> Released = new HashSet<Aircraft>();

    /// <summary>Lets an aircraft following its formation act on its own, so its identify task can start.</summary>
    internal static void Release(ObjectBase obj)
    {
        if (!Settings.IdentifyBreaksFormation.Value || !(obj is Aircraft plane) || plane._ai?._objectToIdentify == null) return;
        try
        {
            if (!plane.InAirFormation()) return;
            // Formation and UnitActsIndependently are reactive (UniRx) members: reached by reflection.
            var station = FormationOf(plane)?.GetStationForUnit(plane);
            if (station == null) return;
            Traverse.Create(station).Property("UnitActsIndependently").Property("Value").SetValue(true);
            Released.Add(plane);
            Plugin.Log.LogInfo($"Identify: {plane.getUIDAndName()} leaves its formation station to identify a contact.");
        }
        catch (Exception e) { Plugin.Log.LogWarning("Identify breaks formation: " + e.Message); }
    }

    private static UnitFormation FormationOf(ObjectBase o) => Traverse.Create(o).Property("Formation").GetValue<UnitFormation>();

    /// <summary>After identifying, an aircraft we released rejoins its station.</summary>
    internal static void Rejoin(Aircraft plane)
    {
        if (plane == null || !Released.Remove(plane)) return;
        try
        {
            var formation = FormationOf(plane);
            if (plane.IsDestroyed || formation == null || plane._ai?._objectToIdentify != null) return;
            formation.ReturnToFormation(plane, message: true);
        }
        catch (Exception e) { Plugin.Log.LogWarning("Identify rejoin: " + e.Message); }
    }

    [HarmonyPatch]
    internal static class FromRightClick
    {
        static System.Reflection.MethodBase TargetMethod() =>
            AccessTools.Method(AccessTools.TypeByName("SeapowerUI.ViewModels.UnitSelectedState"), "Identify");

        static void Postfix(ObjectBase obj) => Release(obj);
    }

    [HarmonyPatch]
    internal static class FromIdentifyMode
    {
        static System.Reflection.MethodBase TargetMethod() =>
            AccessTools.Method(AccessTools.TypeByName("SeapowerUI.ViewModels.IdentifyState"), "MouseAction");

        private static ObjectBase SourceOf(object state) => Traverse.Create(state).Property("Source").GetValue<ObjectBase>();

        static void Prefix(object __instance, out ObjectBase __state) => __state = SourceOf(__instance)?._ai?._objectToIdentify;

        static void Postfix(object __instance, ObjectBase __state)
        {
            var source = SourceOf(__instance);
            if (source?._ai?._objectToIdentify != null && source._ai._objectToIdentify != __state) Release(source);
        }
    }

    [HarmonyPatch(typeof(AircraftStates.IdentifyAirContact), nameof(AircraftStates.IdentifyAirContact.onExit))]
    internal static class AirDone
    {
        static void Postfix(AircraftStates.IdentifyAirContact __instance) => Rejoin(__instance._aircraft);
    }

    [HarmonyPatch(typeof(AircraftStates.IdentifySurfaceContact), nameof(AircraftStates.IdentifySurfaceContact.onExit))]
    internal static class SurfaceDone
    {
        static void Postfix(AircraftStates.IdentifySurfaceContact __instance) => Rejoin(__instance._aircraft);
    }
}
