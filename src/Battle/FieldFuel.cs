using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using SeaPower;
using SeapowerUI;

namespace Pacific2027.Battle;

/// <summary>
/// An airfield in battle launches no more than its jet fuel allows, on both sides. DCM closes a field only at exactly 0 t and never
/// counts what is launched, so a field with fuel for four aircraft could fly all day. Each launch now takes its loadout's fuel from
/// what the field holds; the launch list counts it like ammunition, and an aborted launch gives it back. Aircraft that came into the
/// battle armed were fuelled in the campaign already.
/// </summary>
internal static class FieldFuel
{
    private static BattlePlan _battle;
    private static readonly Dictionary<FlightDeck, double> Used = new Dictionary<FlightDeck, double>();
    private static readonly Dictionary<Guid, double> PerAircraft = new Dictionary<Guid, double>();
    private static readonly Dictionary<FlightDeck, float> Told = new Dictionary<FlightDeck, float>();
    private static readonly HashSet<string> Failures = new HashSet<string>();
    [ThreadStatic] private static bool _loading;

    private static void Failed(string what, Exception e)
    {
        if (Failures.Add(what)) Plugin.Log.LogWarning($"Field fuel, {what}: {e.GetBaseException().Message}");
    }

    /// <summary>Tonnes left at the field this deck stands for; null when the deck is no campaign airfield.</summary>
    private static double? Left(FlightDeck deck, ObjectBase unit, out string name)
    {
        name = null;
        var plan = BattleSession.Plan;
        var sim = CampaignSession.Sim;
        if (!Settings.FieldFuel.Value || plan == null || sim == null || string.IsNullOrEmpty(unit?._campaignTag)) return null;
        if (!ReferenceEquals(plan, _battle)) { _battle = plan; Used.Clear(); PerAircraft.Clear(); Told.Clear(); }
        var field = plan.Units.FirstOrDefault(u => u.Kind == BattleUnitKind.Field && u.Tag == unit._campaignTag);
        if (field?.BaseId == null) return null;
        name = field.GroupName;
        return Math.Max(0, sim.State.StockOf(field.BaseId).JetFuelT - (Used.TryGetValue(deck, out double t) ? t : 0));
    }

    private static double Tonnes(VehicleTypeOnBoard v, Loadout l) =>
        (CampaignSession.Sim?.Catalog.Aircraft(v._fileName)?.Loadout(l.Name)?.FuelKg ?? 0) / 1000.0;

    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.createLaunchTask))]
    internal static class LaunchPatch
    {
        [HarmonyPriority(Priority.Low)]
        static bool Prefix(FlightDeck __instance, ObjectBase ____baseObject, VehicleTypeOnBoard vehicle, Loadout loadout, LaunchTaskParameters ltp, ref PendingLaunchTask __result, bool __runOriginal)
        {
            if (!__runOriginal || _loading || vehicle == null || loadout == null || ltp == null) return true;
            try
            {
                if (!(Left(__instance, ____baseObject, out string name) is double left)) return true;
                double each = Tonnes(vehicle, loadout);
                if (each <= 0 || each * ltp._launchCount <= left + 1e-6) return true;
                __result = null;
                if (____baseObject.AcceptsOrdersFromPlayer && (!Told.TryGetValue(__instance, out float at) || UnityEngine.Time.realtimeSinceStartup - at > 5f))
                {
                    Told[__instance] = UnityEngine.Time.realtimeSinceStartup;
                    int can = (int)((left + 1e-6) / each);
                    Globals._mainGameViewModel?.RaiseAlert(____baseObject, $"{name}: {left:N0} t of jet fuel left, " + (can > 0 ? $"enough for {can} of these aircraft." : $"and one of these aircraft takes {each:N0} t."));
                }
                return false;
            }
            catch (Exception e) { Failed("launch", e); return true; }
        }

        static void Postfix(FlightDeck __instance, ObjectBase ____baseObject, VehicleTypeOnBoard vehicle, Loadout loadout, LaunchTaskParameters ltp, PendingLaunchTask __result)
        {
            if (__result == null || vehicle == null || loadout == null || ltp == null) return;
            try
            {
                if (Left(__instance, ____baseObject, out _) == null) return;
                double each = Tonnes(vehicle, loadout);
                PerAircraft[__result._uid] = each;
                if (_loading) return;                               // armed, and fuelled, in the campaign
                Used[__instance] = (Used.TryGetValue(__instance, out double t) ? t : 0) + each * ltp._launchCount;
                __instance.UpdateLoadoutsAvailability();
            }
            catch (Exception e) { Failed("launch", e); }
        }
    }

    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.abortLaunchTask))]
    internal static class AbortPatch
    {
        static void Prefix(FlightDeck __instance, Guid uid, out double __state)
        {
            __state = 0;
            try
            {
                if (PerAircraft.TryGetValue(uid, out double each) && __instance.FlightDeckTasks.FirstOrDefault(t => t is PendingLaunchTask && t._uid == uid) is PendingLaunchTask task &&
                    !__instance._flightDeckTasksToRemove.Contains(task))
                    __state = each * task.LaunchCount;
            }
            catch (Exception e) { Failed("abort", e); }
        }

        static void Postfix(FlightDeck __instance, Guid uid, double __state)
        {
            if (__state <= 0) return;
            try
            {
                PerAircraft.Remove(uid);
                Used[__instance] = (Used.TryGetValue(__instance, out double t) ? t : 0) - __state;
                __instance.UpdateLoadoutsAvailability();
            }
            catch (Exception e) { Failed("abort", e); }
        }
    }

    /// <summary>The aircraft the campaign sends into the battle ready on deck.</summary>
    [HarmonyPatch(typeof(FlightDeck), "LoadPreparationTask")]
    internal static class LoadingPatch
    {
        static void Prefix() => _loading = true;
        static void Finalizer() => _loading = false;
    }

    /// <summary>The number behind each loadout in the launch list, which the AI goes by too.</summary>
    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.UpdateLoadoutsAvailability))]
    internal static class CountPatch
    {
        static void Postfix(FlightDeck __instance, ObjectBase ____baseObject)
        {
            try
            {
                if (__instance._vehiclesOnBoard == null || !(Left(__instance, ____baseObject, out _) is double left)) return;
                foreach (var v in __instance._vehiclesOnBoard)
                    foreach (var l in v._loadouts)
                    {
                        double each = Tonnes(v, l);
                        if (each <= 0) continue;
                        int can = (int)((left + 1e-6) / each);
                        var available = Traverse.Create(l).Property("Available").Property("Value");
                        if (can < available.GetValue<int>()) available.SetValue(can);
                    }
            }
            catch (Exception e) { Failed("counts", e); }
        }
    }
}
