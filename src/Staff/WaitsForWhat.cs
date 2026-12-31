using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>Base screen, Ships tab: "waits for stock" says which stock. The full list stays in the hint on the ammunition bar.</summary>
[HarmonyPatch]
internal static class WaitsForWhat
{
    static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(BaseScreenList), nameof(BaseScreenList.ShipNow));
        yield return AccessTools.Method(typeof(BaseScreenList), nameof(BaseScreenList.ShipBrief));
    }

    static void Postfix(ShipPortTimes t, ref (string Text, bool Ready) __result)
    {
        if (__result.Text != "waits for stock") return;
        string what = Text(t.FuelWaits, t.AmmoWaits ? t.AmmoWaitsFor : null);
        if (what != null) __result = ("waits for " + what, false);
    }

    internal static string Text(bool fuel, string ammo)
    {
        var names = new List<string>();
        if (fuel) names.Add("ship fuel");
        if (ammo != null) names.AddRange(ammo.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries));
        if (names.Count == 0) return null;
        return names.Count <= 2 ? string.Join(" and ", names) : $"{names[0]}, {names[1]} and {names.Count - 2} more";
    }
}
