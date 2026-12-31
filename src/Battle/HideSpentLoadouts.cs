using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;

namespace Pacific2027.Battle;

/// <summary>
/// The flight-deck launch list shows every loadout with how many aircraft it can still arm, also those at 0 (no missiles
/// left aboard, or not in service), which can't be launched. Those are left out, and come back within seconds once there
/// is stock for them again. When nothing at all is left the list stays as it is, so it shows why nothing can fly.
/// </summary>
internal static class HideSpentLoadouts
{
    private static bool _failedLogged;

    // Available is a UniRx ReactiveProperty, which this plugin doesn't reference: read by reflection.
    private static int Left(Loadout l) => Traverse.Create(l).Property("Available").Property("Value").GetValue<int>();

    private static void Failed(Exception e)
    {
        if (!_failedLogged) Plugin.Log.LogWarning("Hide spent loadouts: " + e.GetBaseException().Message);
        _failedLogged = true;
    }

    [HarmonyPatch(typeof(FlightDeckViewModel), "GetAvailableLoadouts")]
    internal static class ListPatch
    {
        // The game fills the list and then announces it; the shorter list is announced once more.
        static void Postfix(FlightDeckViewModel __instance)
        {
            try
            {
                var shown = __instance.DisplayedLoadouts;
                if (!Settings.HideSpentLoadouts.Value || shown == null) return;
                var left = shown.Where(l => l != null && Left(l) > 0).ToList();
                if (left.Count == 0 || left.Count == shown.Count) return;
                AccessTools.PropertySetter(typeof(FlightDeckViewModel), nameof(FlightDeckViewModel.DisplayedLoadouts))
                    .Invoke(__instance, new object[] { new ObservableCollection<Loadout>(left) });
                AccessTools.Method(typeof(FlightDeckViewModel), "NotifyPropertyChanged").Invoke(__instance, new object[] { "DisplayedLoadouts" });
            }
            catch (Exception e) { Failed(e); }
        }
    }

    /// <summary>Every five seconds the window refreshes itself: rebuild the list when a loadout ran out or came back.</summary>
    [HarmonyPatch(typeof(FlightDeckViewModel), "RefreshNightWarnings")]
    internal static class RefreshPatch
    {
        static void Postfix(FlightDeckViewModel __instance)
        {
            try
            {
                if (!Settings.HideSpentLoadouts.Value || __instance.IsLoadoutDropDownOpen) return;
                var shown = __instance.DisplayedLoadouts;
                var all = __instance.SelectedAircraftType?.Loadouts;
                if (shown == null || all == null) return;
                int year = Singleton<SeaPower.Environment>.InstanceExists() ? Singleton<SeaPower.Environment>.Instance.Year : int.MaxValue;
                var offered = all.Where(l => l != null && l.ServiceEntryYear <= year).ToList();
                var want = offered.Where(l => Left(l) > 0).ToList();
                if (want.Count == 0) want = offered;
                if (new HashSet<Loadout>(want).SetEquals(shown)) return;
                AccessTools.Method(typeof(FlightDeckViewModel), "GetAvailableLoadouts").Invoke(__instance, null);
                AccessTools.Method(typeof(FlightDeckViewModel), "UpdateSelectedLoadout").Invoke(__instance, null);
            }
            catch (Exception e) { Failed(e); }
        }
    }
}
