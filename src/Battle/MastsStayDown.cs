using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using UniRx;

namespace Pacific2027.Battle;

/// <summary>
/// Damage control switches every system it has mended back on, and goes on doing so for the rest of the battle. On a submarine that
/// included her masts: a boat that came damaged into a battle showed periscope and ESM as raised at 260 ft, the game never took them
/// in (to it they were not up), and lowered by hand they were on again at once. Mended masts now stay as they were.
/// </summary>
[HarmonyPatch(typeof(Compartments), "RepairSystems")]
internal static class MastsStayDown
{
    private static readonly ReactiveProperty<bool> Nowhere = new ReactiveProperty<bool>();

    /// <summary>The switch the repair may throw: a submarine's mast gives it one that does nothing.</summary>
    internal static ReactiveProperty<bool> Switch(BaseSystem system) =>
        system._isSubmarineMast && Settings.MastsStayDown.Value && !(system is SensorSystem s && s.CurrentStateEnum() == SensorSystem.State.Run) ? Nowhere : system.IsOn;

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        MethodInfo isOn = AccessTools.PropertyGetter(typeof(BaseSystem), nameof(BaseSystem.IsOn)), ours = AccessTools.Method(typeof(MastsStayDown), nameof(Switch));
        int found = 0;
        foreach (var c in code)
        {
            if (c.Calls(isOn)) { c.opcode = OpCodes.Call; c.operand = ours; found++; }
            yield return c;
        }
        if (found == 0) Plugin.Log.LogWarning("Masts stay down: the repair code has changed; nothing patched.");
    }
}
