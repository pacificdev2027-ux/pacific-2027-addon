using System;
using DynamicCampaignMod.Core.Data;
using HarmonyLib;

namespace Pacific2027.Map;

/// <summary>
/// The base mod sorts ships by the letters of their type. Everything that begins with an L is a landing ship to it, so a littoral combat ship
/// (LCS) couldn't cover a sea lane, and stood among the landing ships in the lists. A carrier whose type is written out ("Type 001 Aircraft
/// Carrier") counted as nothing at all.
/// </summary>
[HarmonyPatch(typeof(UnitCategories), nameof(UnitCategories.OfShip), new[] { typeof(string) })]
internal static class ShipKinds
{
    static void Postfix(string typeAbbr, ref string __result)
    {
        if (typeAbbr == null) return;
        if (typeAbbr.Trim().Equals("LCS", StringComparison.OrdinalIgnoreCase)) __result = "Frigates and corvettes";
        else if (__result == "Other ships" && typeAbbr.IndexOf("aircraft carrier", StringComparison.OrdinalIgnoreCase) >= 0) __result = "Carriers";
    }
}
