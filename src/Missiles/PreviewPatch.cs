using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Mission;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// Adds the missile war to the core's strike PREVIEW in the mission panel: the target's missile-defence batteries
/// (they shoot at our stand-off weapons too) and the missiles our brigades could add.
/// </summary>
[HarmonyPatch(typeof(MissionPanelViewModel), "TargetPreview")]
internal static class PreviewPatch
{
    static void Postfix(List<PreviewLine> lines, GeoPoint target)
    {
        try
        {
            var sim = CampaignSession.Sim;
            if (sim == null || lines == null || !AddonState.TryGet(sim.State, out var addon)) return;
            var data = MissileData.For(sim.State.Definition?.FilePath);
            if (data == null) return;
            var at = new Geo(target.Lat, target.Lon);

            var batteries = addon.Batteries.Where(b => !b.Destroyed && b.Side != sim.State.PlayerSideId && Geo.Nm(new Geo(b.Lat, b.Lon), at) <= 25)
                .GroupBy(b => b.Unit).Select(g => $"{g.Count()} × {Intent.IntentViewModel.Pretty(g.Key)}").ToList();
            if (batteries.Count > 0)
                lines.Add(new PreviewLine { Label = "Missile defences", Value = string.Join(", ", batteries) });

            var ours = data.Pools.Values.Where(p => p.Side == sim.State.PlayerSideId)
                .Select(p => (p, n: addon.Brigades.Where(b => !b.Destroyed && b.Side == p.Side && Geo.Nm(new Geo(b.Lat, b.Lon), at) <= p.RangeNm)
                    .Sum(b => b.Stock.TryGetValue(p.Id, out var r) ? r : 0)))
                .Where(x => x.n > 0).Select(x => $"{x.n} × {x.p.Label}").ToList();
            if (ours.Count > 0)
                lines.Add(new PreviewLine { Label = "Our missiles in reach", Value = string.Join(", ", ours) + " (give a commander a Suppress intent to use them first)" });
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Strike preview: " + ex.Message); }
    }
}

/// <summary>
/// The mission panel is 560 wide with labels of 92: its own scroll bar covered the ends of the lines, and "Our missiles in reach"
/// ran into its value. Wider, with room for the bar and for the longest label.
/// </summary>
[HarmonyPatch(typeof(DynamicCampaignMod.UI.Kit.XamlLoader), "Read")]
internal static class MissionPanelWidth
{
    static void Postfix(string fileName, ref string __result)
    {
        if (fileName != "MissionPanel.xaml" || __result == null) return;
        const string size = "Margin=\"8\" Width=\"560\"", body = "<StackPanel Margin=\"0,0,6,0\">";
        if (!__result.Contains(size) || !__result.Contains(body)) { Plugin.Log.LogWarning("Mission panel: not the layout we know, its width stays."); return; }
        int at = __result.IndexOf(body, StringComparison.Ordinal);
        __result = (__result.Substring(0, at) + "<StackPanel Margin=\"0,0,24,0\">" + __result.Substring(at + body.Length))
            .Replace(size, "Margin=\"8\" Width=\"780\"").Replace("<ColumnDefinition Width=\"92\"/>", "<ColumnDefinition Width=\"146\"/>")
            .Replace("ItemsSource=\"{Binding Choices}\" Margin=\"0,0,4,0\"", "ItemsSource=\"{Binding Choices}\" Margin=\"0,0,20,0\"");
    }
}
