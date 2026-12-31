using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Staff;

/// <summary>
/// The core pays nothing for merchants of the enemy's lane traffic: they only cost the enemy's merchant fleet tonnage. The campaign's
/// "convoyMerchantPoints" makes each one the player sinks pay points as a ship of that value would (the older campaign mod did this by itself).
/// Points only: who won the battle, renown and the value figures stay the core's.
/// </summary>
internal static class MerchantPoints
{
    private static string _file;
    private static double _value;

    private static double Value()
    {
        var path = DynamicCampaignMod.Game.Session.CampaignSession.Sim?.State?.Definition?.FilePath;
        if (path == null) return 0;
        if (path != _file)
        {
            _file = path; _value = 0;
            _value = (double?)JObject.Parse(System.IO.File.ReadAllText(path))["convoyMerchantPoints"] ?? 0;
        }
        return _value;
    }

    /// <summary>Adds the pay for the enemy's lane merchants sunk in this battle to the player's points, and says so in the report.</summary>
    internal static void Add(BattleReport report, BattlePlan plan, ICollection<string> destroyed, IUnitCatalog catalog, double value)
    {
        if (!(value > 0) || report == null || plan?.Engagement == null || destroyed == null) return;
        int sunk = plan.Units.Count(u => u.SideId == plan.Engagement.EnemySideId && !u.Part && destroyed.Contains(u.Tag) && Scoring.LaneTrafficMerchant(catalog, u));
        if (sunk == 0 || !report.Sides.TryGetValue(plan.Engagement.PlayerSideId, out var ours)) return;
        int pay = Scoring.BattlePoints(value * sunk, victory: false, player: true);
        ours.Points += pay;
        report.AfterBattle.Add($"Enemy merchant{(sunk == 1 ? "" : "s")} sunk: {sunk}, worth {pay} of our points.");
    }

    [HarmonyPatch(typeof(Scoring), nameof(Scoring.Report))]
    internal static class ReportPatch
    {
        static void Postfix(BattleReport __result, BattlePlan plan, ICollection<string> destroyed, IUnitCatalog catalog)
        {
            try { Add(__result, plan, destroyed, catalog, Value()); }
            catch (Exception ex) { Plugin.Log.LogWarning("Points for merchants: " + ex.Message); }
        }
    }
}
