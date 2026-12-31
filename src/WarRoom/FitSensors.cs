using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.WarRoom;

/// <summary>
/// A ship file lists every sensor any of the ship's fits can carry, and says per fit which are left ashore. The base mod rates each fit with all of them, so a littoral combat ship without her sonar module was rated as if she had it.
/// Here a fit is rated with what it carries.
/// </summary>
[HarmonyPatch(typeof(Ratings), "MakeParts")]
internal static class FitSensors
{
    private static readonly Dictionary<string, HashSet<string>> Known = new Dictionary<string, HashSet<string>>();

    /// <summary>The sensor sections of the ship's file that the fit leaves ashore.</summary>
    internal static HashSet<string> Gone(string unit, string loadout)
    {
        if (string.IsNullOrEmpty(loadout)) loadout = "Default";
        string key = unit + "|" + loadout; if (Known.TryGetValue(key, out var gone)) return gone;
        gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var ini = Utils.openIniFile("/vessels", "/" + unit + ".ini", logErrors: false);
            if (ini != null) foreach (int i in ini.readValue("WeaponSystems", loadout + "_SensorsToRemove", new List<int>(), performLogging: false)) gone.Add("SensorSystem" + i);
        }
        catch (Exception ex) { Plugin.Log.LogDebug($"Sensors of {unit}, {loadout}: {ex.Message}"); }
        return Known[key] = gone;
    }

    static void Prefix(ShipSpec spec, string loadout, out List<SensorFact> __state)
    {
        __state = null; if (spec?.Facts?.Sensors == null) return;
        var gone = Gone(spec.IniName, loadout ?? spec.DefaultLoadout); if (gone.Count == 0) return;
        __state = spec.Facts.Sensors; spec.Facts.Sensors = __state.Where(s => !gone.Contains(s.Slot)).ToList();
    }

    static void Finalizer(ShipSpec spec, List<SensorFact> __state) { if (__state != null) spec.Facts.Sensors = __state; }
}
