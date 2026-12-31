using System;
using System.Linq;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// The JMSDF Fleet mod's Sōryū code (js_soryu_tcm) first puts a gate on every launcher's update, holding the Sōryū's two
/// noisemaker ejectors until the rest of its setup is done. On this game version the rest fails ("TCM initialization
/// failed; only the Soryu decoy launchers are held: MissingMethodException") and the gate is never lifted, so the
/// Sōryū's noisemakers could be ordered but never fired. When that mod has failed to start, its gate is removed, and
/// the ejectors work as the game's own noisemakers.
/// </summary>
[HarmonyPatch(typeof(Submarine), "init")]
internal static class SoryuDecoyRelease
{
    private static bool _checked;

    static void Postfix()
    {
        if (_checked || !Settings.SoryuDecoyRelease.Value) return;
        _checked = true;
        try
        {
            var hooks = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name == "js_soryu_tcm")
                .Select(a => a.GetTypes().FirstOrDefault(t => t.Name == "Hooks"))
                .FirstOrDefault(t => t != null);
            if (hooks == null) return;
            bool ready = Traverse.Create(hooks).Field("Ready").GetValue<bool>();
            if (ready) return;
            var gate = AccessTools.Method(typeof(WeaponSystemLauncher), "OnUpdate", Type.EmptyTypes);
            new Harmony(Plugin.Id + ".soryu").Unpatch(gate, HarmonyPatchType.Prefix, "local.js.fleet.soryu.tcm");
            Plugin.Log.LogInfo("Sōryū noisemakers: the JMSDF Fleet mod's Sōryū code failed to start on this game version and held the noisemaker ejectors; its hold is removed.");
        }
        catch (Exception e) { Plugin.Log.LogWarning("Sōryū noisemakers: " + e.Message); }
    }
}
