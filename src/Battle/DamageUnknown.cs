using System;
using DynamicCampaignMod.Game.Battle;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;

namespace Pacific2027.Battle;

/// <summary>
/// "End mission" opens a list of losses while the battle still runs, and one can go back to it. It named every enemy ship and submarine
/// that was damaged, also those nobody has seen hit, and its outcome counted them. Until the battle is over it now lists only what is
/// destroyed and gives no outcome. The battle report afterwards shows everything.
/// </summary>
internal static class DamageUnknown
{
    private static bool _failed;

    private static bool Running => Settings.DamageUnknown.Value && BattleSession.Active && Singleton<MissionManager>.InstanceExists() && !Singleton<MissionManager>.Instance.MissionEnded;

    [HarmonyPatch(typeof(MissionDebriefViewModel), MethodType.Constructor)]
    internal static class ListPatch
    {
        static void Postfix(MissionDebriefViewModel __instance)
        {
            if (_failed || !Running) return;
            try { __instance.EnemyTaskForceStatus.RemoveAll(u => u.IsDamaged && !u.IsDestroyed); }
            catch (Exception e) { _failed = true; Plugin.Log.LogWarning("Enemy damage hidden: " + e.GetBaseException().Message); }
        }
    }

    [HarmonyPatch]
    internal static class OutcomePatch
    {
        static System.Reflection.MethodBase TargetMethod() =>
            AccessTools.Method("SeapowerUI.MissionResultConverter:Convert") ?? throw new MissingMethodException("SeapowerUI.MissionResultConverter", "Convert");

        static void Postfix(ref object __result) { if (Running) __result = "Not known until it is over"; }
    }
}
