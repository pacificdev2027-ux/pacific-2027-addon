using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Orders, Strike: every enemy base, rail junction and depot in reach is listed, the nearest first. The core's lists end at the eighth, so from the
/// South China Sea a submarine's Tomahawks could not be sent to Zhanjiang or Yulin though they reach them.
/// </summary>
[HarmonyPatch]
internal static class AllTargets
{
    private const int Most = 100;

    static IEnumerable<MethodBase> TargetMethods() => new[] { "SeaStrikeEntries", "StrikeEntry", "RailEntry" }.Select(n => (MethodBase)AccessTools.Method(typeof(OrdersMenu), n));

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code, MethodBase original)
    {
        var all = code.ToList();
        int changed = 0;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].opcode != OpCodes.Ldc_I4_8) continue;
            // Take(8), OrderedFirst(.., 8) or Math.Max(0, 8 - n)
            var after = all.Skip(i + 1).Take(5).ToList();
            bool calls = after.Count > 0 && after[0].operand is MethodInfo m && (m.Name == "Take" || m.Name == "OrderedFirst");
            int less = after.FindIndex(c => c.opcode == OpCodes.Sub);
            bool rest = less >= 0 && less + 1 < after.Count && after[less + 1].operand is MethodInfo max && max.Name == "Max";
            if (!calls && !rest) continue;
            all[i].opcode = OpCodes.Ldc_I4; all[i].operand = Most;
            changed++;
        }
        if (changed == 0) Plugin.Log.LogWarning("All strike targets: nothing to change in " + original.Name);
        return all;
    }
}
