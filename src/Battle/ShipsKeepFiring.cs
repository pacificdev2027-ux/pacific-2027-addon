using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// Ships under a missile raid stopped firing. When any mod rewrites a method with a transpiler (even one that changes nothing),
/// HarmonyX 2.9 drops a "leave" that stands right before the end of a try block and jumps to just behind the block instead.
/// In HandleEngageTasks one of those means "no launcher is free for this missile, go on with the next task": without it the
/// game takes the first of zero launchers, and the error ends the update of all units still to come, in every frame, for as
/// long as the task waits. Some mods have such a transpiler, and it is active in every campaign.
/// A nop between the leave and the end of the block makes Harmony keep the leave. All transpilers of a method run together,
/// so this also mends it for the other mods, in whatever order they load.
/// </summary>
[HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.HandleEngageTasks))]
internal static class ShipsKeepFiring
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        CodeInstruction last = null;
        foreach (var c in code)
        {
            if (last != null && (last.opcode == OpCodes.Leave || last.opcode == OpCodes.Leave_S) && c.blocks.Count > 0)
                yield return new CodeInstruction(OpCodes.Nop);
            yield return c;
            last = c;
        }
    }
}
