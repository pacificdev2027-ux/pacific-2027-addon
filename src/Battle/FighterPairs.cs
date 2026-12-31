using System;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// When an aircraft engages on its own (weapons free, or self-defence on tight), the game fires one missile per target;
/// only the player's ships get a salvo-size doctrine. Here aircraft (whose: <see cref="SameRules"/>) fire a pair of missiles at an air target when they
/// have two left. Attacks you order by hand keep the game's own keys (Ctrl = 2, Ctrl+Alt = 3, Alt = 4). Only how many
/// rounds are fired per engagement changes; no weapon's own figures are touched.
/// </summary>
[HarmonyPatch(typeof(AI), "AutoAttackSalvoSize")]
internal static class FighterPairs
{
    internal const int Pair = 2;
    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static bool _failedLogged;

    static void Postfix(AI __instance, ObjectBase targetObject, Ammunition ammo, ref int __result)
    {
        if (!Settings.FighterPairs.Value || __result >= Pair) return;
        try
        {
            var shooter = BaseObject(__instance);
            if (shooter == null || shooter.IsDestroyed || !SameRules.For(shooter) || !(shooter is Aircraft)) return;
            if (targetObject == null || !targetObject.isAirTarget()) return;
            if (ammo?._ap == null || ammo._ap._type != Ammunition.Type.Missile) return;
            int left = shooter.getAmmunitionAmountByName(ammo._ap._ammunitionFileName);
            if (left < Pair) return;
            // One is on its way already: a second makes the pair.
            if (Settings.SpreadShots.Value && targetObject.IsAirUnit && shooter._taskforce != null && SpreadShots.Committed(shooter, targetObject) > 0) return;
            __result = Pair;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Fighter pairs: {e.GetBaseException().Message}; aircraft fire singles.");
            _failedLogged = true;
        }
    }
}
