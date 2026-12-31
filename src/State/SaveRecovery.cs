using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Pacific2027.Missiles;

namespace Pacific2027.State;

/// <summary>
/// Keel starts the mods one by one while the main menu can already be used. A campaign continued before the add-on's turn came
/// was read without it: its part of the save was dropped, the missile war began anew and the map overlay was never made. This
/// finds that part again in the campaign's saves, and catches up with what the add-on missed on the campaign screen.
/// It also mends a save written in that state: one whose missile war began later than an older save of the same campaign says.
/// </summary>
internal static class SaveRecovery
{
    private const int MostFiles = 12; // each is a few MB to read

    /// <summary>The add-on's state for a campaign that came without one: from its saves when it has been running, else new.</summary>
    internal static AddonState Missing(CampaignState state)
    {
        try
        {
            if (MissileWar.Hour(state) - StartHour(state) < 1) return new AddonState(); // a new campaign
            var found = Find(state, before: double.MaxValue);
            if (found != null) return found;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Looking for the add-on's part of the save: " + ex.Message); }
        return new AddonState();
    }

    /// <summary>What a save brought, or the older state it replaced when the missile war had begun anew half-way through the campaign.</summary>
    internal static AddonState Mended(CampaignState state, AddonState read)
    {
        try
        {
            if (!read.Seeded || read.RestartChecked || read.SeededHour - StartHour(state) < 1) return read;
            read.RestartChecked = true;
            return Find(state, before: read.SeededHour) ?? read; // none older: the add-on joined this campaign half-way
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Checking the add-on's part of the save: " + ex.Message); return read; }
    }

    private static double StartHour(CampaignState state) => (state.Definition.start - MissileWar.Epoch).TotalHours;

    private static AddonState Find(CampaignState state, double before) => Find(Saves.FolderOf(state.Definition), state.GroupSeed, state.Now, before);

    internal static AddonState Find(string folder, int campaign, DateTime at, double before)
    {
        if (!Directory.Exists(folder)) return null;
        var files = new DirectoryInfo(folder).GetFiles("*.json").Where(f => !f.Name.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(MostFiles).ToList();
        (AddonState Addon, DateTime Now, string File) best = default;
        foreach (var file in files)
        {
            try
            {
                using var reader = new JsonTextReader(new StreamReader(file.FullName, Encoding.UTF8)) { DateParseHandling = DateParseHandling.DateTime, DateTimeZoneHandling = DateTimeZoneHandling.Utc };
                var root = JObject.Load(reader);
                var part = root[SavePatches.Key];
                var core = root["State"];
                if (part == null || core == null || (int?)core["GroupSeed"] != campaign) continue; // another campaign
                var now = (DateTime)core["Now"];
                if (now > at.AddMinutes(1)) continue;
                var addon = AddonState.FromJson(part.ToString(Formatting.None));
                if (!addon.Seeded || addon.SeededHour >= before) continue;
                // The latest moment in the campaign; of saves of one moment, the last one written (they come newest first). A part
                // whose own missile war began later is itself a restarted one.
                if (best.Addon == null || addon.SeededHour < best.Addon.SeededHour - 0.5 || (Math.Abs(addon.SeededHour - best.Addon.SeededHour) <= 0.5 && now > best.Now))
                    best = (addon, now, file.Name);
            }
            catch (Exception ex) { Plugin.Log?.LogWarning($"Save {file.Name} could not be searched: {ex.Message}"); }
        }
        if (best.Addon == null) return null;
        Plugin.Log?.LogInfo($"The add-on's part of the campaign was missing or restarted: taken from {best.File} ({best.Now:yyyy-MM-dd HH:mm}Z).");
        return best.Addon;
    }

    /// <summary>Right after the patches: a campaign map that opened before them gets what its opening would have given it.</summary>
    internal static void CatchUp()
    {
        try
        {
            var sim = CampaignSession.Sim;
            if (sim == null) return;
            Plugin.Log.LogInfo("A campaign was loaded before the add-on started: catching up.");
            AddonState.For(sim.State);
            var ui = CampaignSession.UI;
            if (ui == null) { MissileWar.EnsureSeeded(sim); return; } // its map is still to open, with the patches in place
            CampaignOpenedPatch.Postfix();
            Staff.CommandWindowPatches.BarPatch.Postfix(ui);
            Map.InterceptLayerPatches.AttachPatch.Postfix();
            Map.RadarLayer.AttachPatch.Postfix();
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Catching up with the loaded campaign: " + ex); }
    }
}
