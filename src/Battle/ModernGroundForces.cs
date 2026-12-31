using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Units;
using HarmonyLib;
using Pacific2027.Missiles;

namespace Pacific2027.Battle;

/// <summary>
/// DCM's battalions are fixed 1980s lists (M113, M60, PT-76, T-55), whatever year the campaign is set in. A campaign can name
/// its own in "strikes.groundForces". Each vehicle is a list of choices: the first the game knows is taken, so a missing mod
/// falls back to the next; a battalion with a vehicle nobody has keeps DCM's list. Other campaigns get DCM's lists back.
/// </summary>
[HarmonyPatch(typeof(Invasions), MethodType.Constructor, new[] { typeof(CampaignState), typeof(IUnitCatalog), typeof(Orders), typeof(Battles) })]
internal static class ModernGroundForces
{
    private static Dictionary<string, BattalionMix> _original;

    static void Postfix(CampaignState state)
    {
        try
        {
            _original ??= new Dictionary<string, BattalionMix>(PortAssaultTables.Mixes);
            foreach (var kv in _original) PortAssaultTables.Mixes[kv.Key] = kv.Value;
            if (!Staff.CommanderEffects.IsOurs(state?.Definition?.id)) return;
            var forces = MissileData.For(state.Definition.FilePath)?.GroundForces;
            if (forces == null) return;
            foreach (var f in forces)
            {
                if (!_original.TryGetValue(f.Mix, out var old)) { Plugin.Log.LogWarning($"Ground forces: DCM has no battalion \"{f.Mix}\"."); continue; }
                var vehicles = f.Vehicles.Select(v => (Unit: Pick(v.Choices, v.Role), v.Count)).ToArray();
                string support = f.Support == null ? old.Support : Pick(f.Support.Choices, f.Support.Role);
                if (vehicles.Length == 0 || vehicles.Any(v => v.Unit == null) || f.Support != null && support == null)
                {
                    Plugin.Log.LogWarning($"Ground forces: {old.Name} keeps the old vehicles, a mod with the new ones is missing.");
                    continue;
                }
                PortAssaultTables.Mixes[f.Mix] = new BattalionMix { Id = old.Id, Name = old.Name, Flag = old.Flag, Support = support, Vehicles = vehicles };
            }
        }
        catch (Exception e) { Plugin.Log.LogWarning("Ground forces: " + e); }
    }

    private static string Pick(List<string> choices, string role)
    {
        string unit = choices.FirstOrDefault(u => UnitCatalog.Unknown(new[] { u }).Count == 0);
        if (unit != null && !PortAssaultTables.Roles.ContainsKey(unit) && Enum.TryParse<GroundRole>(role, out var r)) PortAssaultTables.Roles[unit] = r;
        return unit;
    }
}
