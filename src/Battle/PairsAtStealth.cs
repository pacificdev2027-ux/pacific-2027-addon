using System;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// A ship or ground launcher firing on its own at a stealth aircraft fires two missiles instead of one. The "Saturation" salvo setting comes to one for
/// any fighter. Enemy ships already fire up to two guided missiles, by the game's own rule. The salvo setting "One" and shots ordered by hand are
/// left alone. Only how many are fired changes, no weapon's figures.
/// </summary>
[HarmonyPatch(typeof(AI), "AutoAttackSalvoSize")]
internal static class PairsAtStealth
{
    private const int Pair = 2;
    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static bool _failedLogged;

    static void Postfix(AI __instance, ObjectBase targetObject, Ammunition ammo, ref int __result)
    {
        if (__result >= Pair || !Settings.PairsAtStealth.Value || ammo?._ap == null || ammo._ap._type != Ammunition.Type.Missile) return;
        try
        {
            var shooter = BaseObject(__instance);
            if (shooter == null || shooter.IsDestroyed || shooter.IsAirUnit || !SameRules.For(shooter) || !StealthStandOff.IsStealth(targetObject)) return;
            if (shooter.IsPlayerObject && shooter is Vessel && shooter.TacticalDoctrine.AASalvoSize.ResolvedValue == TacticalDoctrine.PlayerAASalvoSize.One) return;
            if (shooter.getAmmunitionAmountByName(ammo._ap._ammunitionFileName) >= Pair) __result = Pair;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Pairs at stealth aircraft: {e.GetBaseException().Message}; the game's own number applies.");
            _failedLogged = true;
        }
    }
}
