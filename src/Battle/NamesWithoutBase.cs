using System;
using System.Reflection;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// The core names a flight after its squadron and its base: "17th Fighter Wing (Cheongju AB)". In a battle that is the name of
/// its row in the formation manager and of its map symbol, where the base only takes up room. It is left out of the names
/// written into the mission; nothing but the core's log lines reads them. Brackets with anything but one of the campaign's bases stay.
/// </summary>
[HarmonyPatch]
internal static class NamesWithoutBase
{
    private static bool _failedLogged;

    static MethodBase TargetMethod() => AccessTools.Method(typeof(MissionWriter), "FormationName");

    static void Prefix(ref string group)
    {
        try
        {
            var bases = CampaignSession.Sim?.State?.Definition?.bases;
            if (bases == null || group == null || !group.EndsWith(")")) return;
            foreach (var b in bases)
            {
                string tail = " (" + b.name + ")";
                if (string.IsNullOrEmpty(b.name) || group.Length <= tail.Length || !group.EndsWith(tail, StringComparison.Ordinal)) continue;
                group = group.Substring(0, group.Length - tail.Length);
                return;
            }
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Names without base: {e.GetBaseException().Message}; names left as the core wrote them.");
            _failedLogged = true;
        }
    }
}
