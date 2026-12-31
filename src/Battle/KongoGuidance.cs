using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// The JMSDF Fleet mod hands a Kongo-class ship's SM-2s from her SPY-1 to her SPG-62s (jmsdf_kongo_director_control 1.18). Before
/// a radar takes a missile, NativeChannel.Ready asks whether it sees the target at that range. Two things are wrong with that:
/// it was built when SensorSystem.GetRange returned a class, so on this game version it throws BadImageFormatException, which
/// breaks off the launch and stops the ships' updates; and against a jamming stealth aircraft the answer is always no (the
/// SPY-1 sees a J-20 at under 1 nm), upon which the mod cuts the missile's guidance for good. The ship then counts no missile
/// on the way and fires another every second. The game itself asks no such thing when a radar takes a missile
/// (WeaponBase.ActivateNonLaserGuidanceSystem), so the range is left out here: the radar must be on, working, able to guide the
/// missile, have a free channel and, for an SPG-62, have the target in its sector (CanRetain).
/// </summary>
[HarmonyPatch]
internal static class KongoGuidance
{
    private const string Space = "KongoDirectorControl.Guidance.";

    private static Assembly Mod() => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "KongoDirectorControl");

    static bool Prepare() => Mod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(Mod().GetType(Space + "Allocation", true), "Available") ?? throw new MissingMethodException(Space + "Allocation", "Available");

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        var channel = Mod().GetType(Space + "IChannel", true);
        var ready = AccessTools.Method(channel, "Ready");
        var canRetain = AccessTools.Method(channel, "CanRetain");
        if (ready == null || canRetain == null) throw new MissingMethodException("The Kongo guidance has changed.");
        int changed = 0;
        foreach (var c in code)
        {
            if (c.opcode == OpCodes.Callvirt && c.operand is MethodInfo m && m == ready) { c.operand = canRetain; changed++; }
            yield return c;
        }
        if (changed != 1) throw new InvalidOperationException($"The Kongo guidance asks for the range {changed} times, not once.");
    }
}
