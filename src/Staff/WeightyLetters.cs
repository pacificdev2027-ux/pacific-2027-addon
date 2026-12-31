using System;
using System.IO;
using DynamicCampaignMod.Core.Data;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Pacific2027.Missiles;

namespace Pacific2027.Staff;

/// <summary>
/// The letters that ask for a decision move war will by 3 to 8 on a scale of 1000 and points by about 50: nothing anybody would notice. Our campaigns
/// read them with those figures multiplied ("p2027Letters" in the campaign's file). Figures the base mod works out itself (written {cost}) stay.
/// </summary>
[HarmonyPatch(typeof(EventBook), nameof(EventBook.ForCampaign))]
internal static class WeightyLetters
{
    static void Postfix(string campaignFile, ref EventBook __result)
    {
        try
        {
            var data = MissileData.For(campaignFile);
            if (data == null || data.LetterWill == 1 && data.LetterPoints == 1 || __result == EventBook.None || string.IsNullOrEmpty(CommanderBook.Fallback)) return;
            string folder = Path.Combine(CommanderBook.Fallback, "events"), file = Path.Combine(folder, "events.json"), news = Path.Combine(folder, "newspapers.json");
            if (!File.Exists(file)) return;
            var book = LetterScale.Scale(JObject.Parse(File.ReadAllText(file)), data.LetterWill, data.LetterPoints);
            __result = EventBook.Parse(book.ToString(), File.Exists(news) ? File.ReadAllText(news) : null, file);
            Plugin.Log.LogInfo($"Letters: war will x{data.LetterWill}, points x{data.LetterPoints}.");
        }
        catch (Exception e) { Plugin.Log.LogWarning("Weightier letters: " + e.Message); }
    }
}
