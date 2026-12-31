using System;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using HarmonyLib;

namespace Pacific2027.Map;

/// <summary>
/// The core tells a coastal anti-ship missile battery from a gun or an anti-aircraft piece by its unit name ("_ssm", "hy-",
/// "silkworm"...). The 2027 batteries (Harpoon/NMESIS stand-ins, Type 12, YJ-12/YJ-62, Bal, Bastion, Hsiung Feng) don't
/// match, so they showed - and fought - as anti-aircraft guns. Rate them as anti-ship missile batteries (50 nm).
/// </summary>
[HarmonyPatch(typeof(Invasions), nameof(Invasions.LandRating), new[] { typeof(string) })]
internal static class CoastalMissiles
{
    private static readonly string[] Words = { "harpoon_launcher", "12ssm", "_yj-", "wp_bal", "k300p", "roc_asc", "hsiung", "nsm", "bastion", "brahmos" };

    internal static bool Is(string unitIni) => Words.Any((unitIni ?? "").ToLowerInvariant().Contains);

    static void Postfix(string unitIni, ref (int Aaw, int Asuw) __result)
    {
        try
        {
            if (__result.Asuw < 6 && Is(unitIni)) __result = (0, 6);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Coastal missiles: " + ex.Message); }
    }
}
