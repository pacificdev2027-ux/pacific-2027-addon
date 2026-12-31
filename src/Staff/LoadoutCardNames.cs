using System;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Staff;

/// <summary>
/// The Air Ops cards' title: the readable name (LoadoutNames) for the aircraft of the card, not the raw key ("JSOWA").
/// The card is made with its key ("type|loadout") set before its name.
/// </summary>
[HarmonyPatch(typeof(DynamicCampaignMod.UI.AirBase.LoadoutCard), "set_Name")]
internal static class LoadoutCardNames
{
    static void Prefix(DynamicCampaignMod.UI.AirBase.LoadoutCard __instance, ref string value)
    {
        if (!Settings.LoadoutCardNames.Value || string.IsNullOrEmpty(value)) return;
        try
        {
            string key = __instance.Key ?? "";
            int bar = key.IndexOf('|');
            value = ShownLoadoutNames.Of(bar > 0 ? key.Substring(0, bar) : null, value);
        }
        catch (Exception e) { Plugin.Log.LogWarning("Loadout card names: " + e.Message); }
    }
}

/// <summary>
/// The Air Ops screen marks the picked card by comparing the card's title with the loadout key, so with the titles
/// above no card ever showed as picked (the pick itself was taken). Mark it by the card's key instead.
/// </summary>
[HarmonyPatch]
internal static class LoadoutCardPicked
{
    static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(DynamicCampaignMod.UI.AirBase.AirOpsViewModel), "BuildLoadouts");
        yield return AccessTools.Method(typeof(DynamicCampaignMod.UI.AirBase.AirOpsViewModel), "PickLoadout");
    }

    static void Postfix(DynamicCampaignMod.UI.AirBase.AirOpsViewModel __instance)
    {
        try
        {
            string picked = __instance._loadout;
            foreach (var card in __instance.Loadouts)
            {
                if (card.Opacity < 0.99) { card.Selected = false; continue; } // the front-support hold greys them all
                string key = card.Key ?? "";
                int bar = key.IndexOf('|');
                card.Selected = picked != null && (bar >= 0 ? key.Substring(bar + 1) : key) == picked;
            }
        }
        catch (Exception e) { Plugin.Log.LogWarning("Loadout card picked: " + e.Message); }
    }
}
