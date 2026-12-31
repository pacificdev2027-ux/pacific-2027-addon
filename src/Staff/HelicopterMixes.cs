using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Pacific2027.Missiles;

namespace Pacific2027.Staff;

/// <summary>
/// DCM offers a ship as many of any one helicopter as she carries in all: a ship built with one Seahawk and two small drones could
/// have three Seahawks. For a class in "strikes.helicopterMixes" only the mixes named there are offered, in the Shipyard, at a
/// refit and in a new career. Other classes keep DCM's own choices.
/// </summary>
internal static class HelicopterMixes
{
    private static MissileData _data;

    private static List<Dictionary<string, string>> Of(string unit) =>
        unit != null && _data != null && _data.HelicopterMixes.TryGetValue(unit, out var mixes) ? mixes : null;

    [HarmonyPatch(typeof(CampaignSim), MethodType.Constructor, typeof(CampaignState), typeof(DynamicCampaignMod.Core.Geo.NavGrid), typeof(IUnitCatalog))]
    internal static class SimPatch
    {
        static void Prefix(CampaignState state) => Bind(state?.Definition);
    }

    /// <summary>The ships picked for a new career, before there is a campaign.</summary>
    [HarmonyPatch(typeof(CareerStarts), "HelicopterChoices")]
    internal static class CareerPatch
    {
        static void Prefix(CampaignDefinition definition) => Bind(definition);
    }

    private static void Bind(CampaignDefinition definition)
    {
        try { _data = MissileData.For(definition?.FilePath); }
        catch (Exception e) { _data = null; Plugin.Log.LogWarning("Helicopter mixes: " + e.Message); }
    }

    [HarmonyPatch(typeof(Helicopters), nameof(Helicopters.ChoicesFor))]
    internal static class ChoicesPatch
    {
        static void Postfix(IUnitCatalog catalog, ShipSpec spec, Hull hull, ref List<HelicopterChoice> __result)
        {
            if (Of(hull?.UnitIni) is not { } mixes) return;
            try
            {
                if (!Helicopters.Eligible(catalog, spec, hull)) return;
                var built = Helicopters.AsBuilt(spec, hull).Where(g => g.Count > 0).ToList();
                var list = new List<HelicopterChoice>();
                foreach (var lines in mixes)
                {
                    var group = AirWings.Counts(lines).Where(g => g.Count > 0).ToList();
                    if (group.Any(g => catalog.Aircraft(g.Aircraft) == null)) continue;
                    var choice = new HelicopterChoice { Lines = new Dictionary<string, string>(lines), Group = group, AsBuilt = Helicopters.Same(group, built), Text = Helicopters.Text(catalog, group) };
                    if (choice.AsBuilt) list.Insert(0, choice); else list.Add(choice);
                }
                // What she is built with must be in the list: it is the price the others are measured against.
                if (list.Count == 0 || !list[0].AsBuilt) { Plugin.Log.LogWarning($"Helicopter mixes: {hull.UnitIni} is built with another mix; DCM's own choices stay."); return; }
                __result = list.Count > 1 ? list : new List<HelicopterChoice>();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Helicopter mixes, choices: " + e.Message); }
        }
    }

    /// <summary>The table of types at a refit.</summary>
    [HarmonyPatch(typeof(Helicopters), nameof(Helicopters.TypesFor))]
    internal static class TypesPatch
    {
        static void Postfix(Hull hull, ref List<string> __result)
        {
            if (Of(hull?.UnitIni) is { } mixes && __result != null) __result = __result.Where(t => mixes.Any(m => m.ContainsKey(t))).ToList();
        }
    }
}
