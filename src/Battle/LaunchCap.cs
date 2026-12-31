using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// "Launch CAP" in the right-click menu of one of our carriers, or an airfield of ours in battle: 4 fighters on the
/// game's own CAP launch (its air-to-air loadout pick), an AEW or recon aircraft if the deck has one, and 2 SEAD
/// aircraft if any carries a SEAD loadout. They hold CAP over the group; once up, each turns EMCON off with all its
/// radars on and climbs to 20,000 ft.
/// </summary>
internal static class LaunchCap
{
    private const float AltitudeFt = 20000f;
    private const float FeetToUnity = 0.00453571f;   // the game's own factor (ObjectAirVehicleAltitudeViewModel)
    private const int Fighters = 4, Sead = 2;

    [ThreadStatic] private static bool _tagging;
    private static readonly Dictionary<LaunchTaskParameters, float> Tagged = new Dictionary<LaunchTaskParameters, float>();
    private static readonly List<(ObjectBase Unit, float At)> Up = new List<(ObjectBase, float)>();
    private static Runner _runner;

    private static bool HasPlanes(ObjectBase o) =>
        o?._obp?._flightDeck?._vehiclesOnBoard?.Any(v => v != null && v._objectType == ObjectBase.ObjectType.Aircraft && v.Numbers > 0) == true;

    private static int Avail(Loadout l) => Traverse.Create(l).Property("Available").Property("Value").GetValue<int>();

    internal static void Order(ObjectBase deckUnit)
    {
        var deck = deckUnit._obp._flightDeck;
        int fighters = 0, aew = 0, sead = 0;
        _tagging = true;
        try
        {
            for (int i = 0; i < Fighters; i++)
                if (deckUnit.FlightDeckLaunchCAP()) fighters++; else break;

            if (deckUnit.FlightDeckLaunchUnit(ObjectBase.ObjectType.Aircraft, "AEW", ObjectBaseParameters.UnitRoles.AEW, FlightDeckTask.MissionType.AEW) ||
                deckUnit.FlightDeckLaunchUnit(ObjectBase.ObjectType.Aircraft, "Recon", ObjectBaseParameters.UnitRoles.Recon, FlightDeckTask.MissionType.Recon))
                aew = 1;

            foreach (var v in deck._vehiclesOnBoard.Where(v => v != null && v._objectType == ObjectBase.ObjectType.Aircraft && v.Numbers > 0))
            {
                var l = v.Loadouts.FirstOrDefault(x => (x.Name ?? "").StartsWith("SEAD", StringComparison.OrdinalIgnoreCase) && Avail(x) > 0 &&
                                                       x.AmmunitionAmounts != null && x.AmmunitionAmounts.Values.Any(n => n > 0));
                var sq = v.Squadrons.FirstOrDefault(s => s.Numbers > 0 && s.Callsigns.Count > 0);
                if (l == null || sq == null) continue;
                int n = Math.Min(Sead, Math.Min(Avail(l), sq.Numbers));
                if (n < 1 || !deck.CanLaunchVehicle(l, n)) continue;
                var ltp = new LaunchTaskParameters { _missionType = FlightDeckTask.MissionType.SEAD, _launchCount = n };
                if (deck.createLaunchTask(v, l, sq, sq.Callsigns[0], ltp) != null) { sead = n; break; }
            }
        }
        finally { _tagging = false; }

        string msg = fighters + aew + sead == 0
            ? "Launch CAP: nothing ready to launch on this deck."
            : $"Launch CAP: {fighters} fighter(s){(aew > 0 ? ", 1 AEW/recon" : "")}{(sead > 0 ? $", {sead} SEAD" : "")} launching; once up: radars on, {AltitudeFt:N0} ft.";
        Globals._mainGameViewModel?.RaiseAlert(deckUnit, msg);
        Plugin.Log.LogInfo($"{msg} ({deckUnit.getUIDAndName()})");
    }

    private static void Settle(ObjectBase u)
    {
        u.setEMCON(false);
        u.EnableAllRadars();
        Traverse.Create(u).Property("DesiredAltitude").Property("Value").SetValue(AltitudeFt * FeetToUnity);
        u.setPlayerHeightControl(commandOverride: false);
        u.UpdateWaypointsAltitudes();
        u.UpdateAlignmentAltitudes();
    }

    internal sealed class Runner : MonoBehaviour
    {
        private void Update()
        {
            foreach (var k in Tagged.Where(t => Time.time - t.Value > 1800f).Select(t => t.Key).ToList()) Tagged.Remove(k);
            if (Up.Count == 0) { if (Tagged.Count == 0) enabled = false; return; }
            for (int i = Up.Count - 1; i >= 0; i--)
            {
                var (u, at) = Up[i];
                try
                {
                    if (u == null || u.IsDestroyed || Time.time - at > 300f) { Up.RemoveAt(i); continue; }
                    if (Time.time - at < 8f || !SonobuoyPatternTool.Airborne(u)) continue;
                    Up.RemoveAt(i);
                    Settle(u);
                }
                catch (Exception e) { Up.RemoveAt(i); Plugin.Log.LogWarning("Launch CAP: " + e.Message); }
            }
        }
    }

    private static void Run()
    {
        if (_runner == null)
        {
            var go = new GameObject("Pacific2027 launch CAP");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<Runner>();
        }
        _runner.enabled = true;
    }

    /// <summary>Marks the launches the Launch CAP order makes (through the game's own helpers).</summary>
    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.createLaunchTask))]
    internal static class TagPatch
    {
        static void Postfix(LaunchTaskParameters ltp, PendingLaunchTask __result)
        {
            if (_tagging && __result != null && ltp != null) { Tagged[ltp] = Time.time; Run(); }
        }
    }

    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.launchVehicle))]
    internal static class LaunchedPatch
    {
        static void Postfix(LaunchTaskParameters ltp, ObjectBase __result)
        {
            if (ltp == null || __result == null || !Tagged.ContainsKey(ltp)) return;
            Up.Add((__result, Time.time));
            Run();
        }
    }

    [HarmonyPatch(typeof(ObjectBaseViewModel), nameof(ObjectBaseViewModel.GetContextMenuItems))]
    internal static class MenuPatch
    {
        private static readonly AccessTools.FieldRef<ObjectBaseViewModel, ObjectBase> Unit =
            AccessTools.FieldRefAccess<ObjectBaseViewModel, ObjectBase>("_objectBase");

        static void Postfix(ObjectBaseViewModel __instance, TrulyObservableCollection<ContextMenuItem> __result)
        {
            if (!Settings.LaunchCap.Value || __result == null) return;
            try
            {
                var u = Unit(__instance);
                if (u == null || u.IsDestroyed || !u.AcceptsOrdersFromPlayer || !HasPlanes(u)) return;
                __result.Add(SonobuoyPatternTool.MenuItem("Launch CAP", () => Order(u), tip: "Launches 4 fighters, and AEW/recon and SEAD aircraft if there are any: radars on, 20,000 ft."));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Launch CAP menu: " + e.Message); }
        }
    }
}
