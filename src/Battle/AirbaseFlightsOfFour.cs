using System;
using System.Collections.Generic;
using System.Reflection;
using DynamicCampaignMod.Core.BattleAI;
using DynamicCampaignMod.Game.Battle;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// In battle, every fighter an airfield scrambles to defend itself joins that airfield's one formation, so the group
/// grows past four: the game launches up to four interceptors at each check and more at the next, and the core's alert
/// scramble can let a whole alert line go at once. For airfields (whose: <see cref="SameRules"/>) the group is kept to four fighters: no further
/// interceptor goes up while four of the field's CAP and intercept fighters are up or launching, and a scramble only
/// lets go of enough to make four. Carriers of both sides are left as they are.
/// </summary>
internal static class AirbaseFlightsOfFour
{
    internal const int Most = 4;
    private static bool _failedLogged;

    private static bool Applies(ObjectBase b) =>
        Settings.FlightsOfFour.Value && b is LandUnit && !b.IsDestroyed && SameRules.For(b) && b._obp?._flightDeck != null;

    /// <summary>The field's fighters on CAP or intercept that are up, plus interceptors already cleared to launch.</summary>
    internal static int UpOrLaunching(ObjectBase b)
    {
        int n = 0;
        var formation = b.Formation;
        if (formation != null)
            foreach (var st in formation.Stations)
                if (st != null && (st.Role == StationRole.CAP || st.Role == StationRole.Intercept) && st.UnitObject != null && !st.UnitObject.IsDestroyed) n++;
        foreach (var t in b._obp._flightDeck.FlightDeckTasks)
        {
            if (t?._ltp == null || t._ltp._missionType != FlightDeckTask.MissionType.Intercept) continue;
            if (t is PendingLaunchTask p && !p.launchAllowed) continue; // still on alert: not going up yet
            n++;
        }
        return n;
    }

    private static void Failed(Exception ex)
    {
        if (_failedLogged) return;
        _failedLogged = true;
        Plugin.Log.LogWarning("Airfield flights of four: " + ex.Message);
    }

    /// <summary>The game's own airfield defence: no interceptor beyond four up.</summary>
    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.FlightDeckLaunchInterceptor))]
    internal static class LaunchPatch
    {
        static bool Prefix(ObjectBase __instance, ref VehicleTypeOnBoard __result)
        {
            try
            {
                if (!Applies(__instance) || UpOrLaunching(__instance) < Most) return true;
                __result = null;
                return false;
            }
            catch (Exception ex) { Failed(ex); return true; }
        }
    }

    /// <summary>The core's alert scramble from a field: only enough to make four.</summary>
    [HarmonyPatch]
    internal static class ScramblePatch
    {
        private static readonly FieldInfo DeckObjects = AccessTools.Field(typeof(BattleSession), "DeckObjects");

        static MethodBase TargetMethod() => AccessTools.Method(typeof(BattleSession), "ApplyDeck");

        static void Prefix(CommandOrder order)
        {
            try
            {
                if (!(order is ScrambleOrder s) || s.Count <= 0) return;
                if (!(DeckObjects?.GetValue(null) is Dictionary<string, ObjectBase> decks) || !decks.TryGetValue(s.DeckTag ?? "", out var b) || b == null || !Applies(b)) return;
                int room = Math.Max(0, Most - UpOrLaunching(b));
                if (s.Count <= room) return;
                Plugin.Log.LogInfo($"Airfield flights of four: {s.DeckName} scrambles {room} of {s.Count} (four fighters up at most).");
                s.Count = room;
            }
            catch (Exception ex) { Failed(ex); }
        }
    }
}
