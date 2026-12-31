using System;
using System.Linq;
using System.Text.RegularExpressions;
using DynamicCampaignMod.UI.AirBase;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Fighters fly in flights of four at most: readying or launching 10 from Air Ops makes three flights (4, 3 and 3),
/// each with its own callsign, instead of one flight of ten.
/// </summary>
[HarmonyPatch(typeof(AirOpsViewModel), "Prepare")]
internal static class FlightsOfFour
{
    internal const int Most = 4;
    private static bool _inside;

    static bool Prefix(AirOpsViewModel __instance, bool launch)
    {
        if (_inside || !Settings.FlightsOfFour.Value) return true;
        try
        {
            int count = __instance._count;
            if (count <= Most || __instance._type == null || __instance._loadout == null || __instance._sim == null) return true;
            if (!StandingAir.KindOf(__instance._sim, __instance._type).Fighter) return true;

            int flights = (count + Most - 1) / Most;
            string first = __instance._callsign ?? "Flight";
            var m = Regex.Match(first, @"^(.*?)\s*(\d+)$");
            string stem = m.Success ? m.Groups[1].Value : first;
            int n = m.Success ? int.Parse(m.Groups[2].Value) : 1;
            int made = 0;
            string type = __instance._type, loadout = __instance._loadout;
            _inside = true;
            for (int k = 0; k < flights; k++)
            {
                int size = count / flights + (k < count % flights ? 1 : 0); // 10 -> 4, 3, 3
                __instance._type = type; __instance._loadout = loadout; __instance._count = size;
                __instance._callsign = $"{stem} {n + k}";
                AccessTools.Method(typeof(AirOpsViewModel), "Prepare").Invoke(__instance, new object[] { launch });
                if (!string.IsNullOrEmpty(__instance.Message)) break; // refused (deck full, not enough armed...): stop here
                made++;
            }
            if (made > 1 && string.IsNullOrEmpty(__instance.Message))
                __instance.Message = $"{made} flights of up to {Most} ({stem} {n} to {stem} {n + made - 1}).";
            return false;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Flights of four: " + ex.Message); return true; }
        finally { _inside = false; }
    }
}
