using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// An error in one launcher's update ends the game's whole frame: every unit after it stands still for that frame, and the game warns of
/// "Repeated Exceptions". Seen on 30 Dec 2026 in a battle off Yonaguni (NullReferenceException, 254 times). Here the error stays with that launcher:
/// its order is ended, and dropped from the unit's list when it fails again or has no weapon, so the unit goes on with its other targets.
/// What was missing goes to the log, once for each launcher and place, to find the cause.
/// </summary>
[HarmonyPatch(typeof(WeaponSystemLauncher), "OnUpdate")]
internal static class LauncherGuard
{
    private const int MostNotes = 40;
    private static readonly HashSet<string> Told = new HashSet<string>();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<EngageTask, object> FailedOnce = new System.Runtime.CompilerServices.ConditionalWeakTable<EngageTask, object>();

    [HarmonyPriority(Priority.Last)]
    static Exception Finalizer(WeaponSystemLauncher __instance, Exception __exception)
    {
        if (__exception == null) return null;
        try { Note(__instance, __exception); } catch (Exception ex) { Plugin.Log.LogWarning("Launcher error, details: " + ex.Message); }
        try { Clear(__instance); } catch (Exception ex) { if (Told.Add("clear")) Plugin.Log.LogWarning("Launcher error, ending its order: " + ex); }
        return null;
    }

    private static void Clear(WeaponSystemLauncher w)
    {
        if (!w._executingEngageTask) return;
        var order = w._takenEngageTask;
        bool drop = order != null && (order._ammunition?._ap == null || FailedOnce.TryGetValue(order, out _));
        if (order != null && !drop) FailedOnce.Add(order, order);
        try { if (drop) w._baseObject?.RemoveEngageTask(order); }
        finally { w.EndEngageTask(); }
    }

    private static void Note(WeaponSystemLauncher w, Exception ex)
    {
        if (Told.Count >= MostNotes) return;
        var frame = new StackTrace(ex, false).GetFrame(0);
        string where = frame == null ? "?" : $"{frame.GetMethod()?.Name} IL {frame.GetILOffset()}, native {frame.GetNativeOffset()}";
        var unit = w._baseObject;
        string section = w._vwp?._sectionName ?? "?";
        if (!Told.Add($"{(unit == null ? 0 : unit.GetInstanceID())}|{section}|{where}")) return;
        string Of(UnityEngine.Object o) => ReferenceEquals(o, null) ? "null" : o == null ? "removed" : "ok";
        string Is(object o) => o == null ? "null" : "ok";
        var ammo = w._ammoForEngage;
        var target = w._targetObject;
        Plugin.Log.LogWarning($"Launcher error held back: {(unit == null ? "no unit" : unit.getUIDAndName())} {section} ({w._systemName}), {ex.GetType().Name} at {where}. " +
            $"Engaging {w._executingEngageTask}, state {w._engageState}, weapon {(ammo?._ap == null ? Is(ammo) + "/no figures" : ammo._ap._ammunitionFileName)}, " +
            $"target {(target == null ? Of(target) : target.getUIDAndName() + (target.IsDestroyed ? " (destroyed)" : ""))}, order {Is(w._takenEngageTask)}, " +
            $"mount {Is(w._vwp?._mount)}/{Of(w._vwp?._mountObject)}, magazine {Is(w._vwp?._associatedMagazine)}, sensors {w._vwp?._associatedSensors?.Count}/{Nulls(w._vwp?._associatedSensors)} null, " +
            $"search {w._vwp?._associatedSearchSensors?.Count}/{Nulls(w._vwp?._associatedSearchSensors)} null, unit destroyed {unit?.IsDestroyed}.\n{ex.StackTrace}");
    }

    private static int Nulls(List<SensorSystem> all)
    {
        int n = 0;
        if (all != null) foreach (var s in all) if (s == null) n++;
        return n;
    }
}
