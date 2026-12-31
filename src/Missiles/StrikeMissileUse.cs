using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.State;
using SeaPower;

namespace Pacific2027.Missiles;

/// <summary>
/// Missiles aircraft and ships fire themselves (LRASM, JASSM-ER, JSM, NSM, YJ-12...) had a national stock and a production line that nothing
/// ever drew on: "not used yet" for ever, and a stock that only grew. Every one fired now leaves its stock and counts as use, for both sides:
/// - in a battle fought, each launch, kept until the battle's result is applied (so an abandoned battle costs nothing);
/// - in a battle resolved by the campaign, what the result says each unit fired;
/// - in strikes flown on the campaign map, what the core counts as released.
/// Missiles ships draw from their stock when they load ("limitShips") are counted there, not here.
/// </summary>
internal static class StrikeMissileUse
{
    private static BattlePlan _plan;
    private static double _lastTime;
    private static readonly Dictionary<(string Ammo, string Nation), int> Fired = new Dictionary<(string, string), int>();
    private static bool _failedLogged;

    private static void Failed(string where, Exception ex)
    {
        if (!_failedLogged) Plugin.Log.LogWarning($"Strike missile use ({where}): {ex}");
        _failedLogged = true;
    }

    private static void Spend(CampaignState state, string side, string nation, string ammo, int count)
    {
        if (count <= 0) return;
        var pool = MissileData.For(state.Definition?.FilePath)?.FiredPool(side, nation, ammo);
        if (pool == null) return;
        var addon = AddonState.For(state);
        if (!addon.PoolStock.TryGetValue(pool.Id, out var have)) return; // stocks not counted yet
        addon.PoolStock[pool.Id] = Math.Max(0, have - count);
        Production.Used(addon, "pool:" + pool.Id, count, MissileWar.Hour(state));
        Plugin.Log.LogInfo($"Strike missiles fired: {count} {pool.Label} ({pool.Nation}), {have} -> {addon.PoolStock[pool.Id]} in stock.");
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.Container_Launch))]
    internal static class LaunchPatch
    {
        static void Postfix(Missile __instance, WeaponSystem weaponSystem, bool ____isLaunched)
        {
            try
            {
                var plan = BattleSession.Plan;
                if (plan == null || !____isLaunched) return;
                double now = GameTime.missionElapsedTime;
                if (!ReferenceEquals(plan, _plan) || now < _lastTime) { _plan = plan; Fired.Clear(); } // another battle, or this one from the start
                _lastTime = now;
                string ammo = __instance._ap?._ammunitionFileName;
                if (ammo == null) return;
                var key = (ammo, weaponSystem?._baseObject?._obp?._nation);
                Fired[key] = (Fired.TryGetValue(key, out var n) ? n : 0) + 1;
            }
            catch (Exception ex) { Failed("launch", ex); }
        }
    }

    [HarmonyPatch(typeof(Battles), nameof(Battles.Apply))]
    internal static class BattlePatch
    {
        static void Postfix(CampaignState ____state, BattlePlan plan, IReadOnlyDictionary<string, Dictionary<string, int>> fired, bool autoResolved)
        {
            try
            {
                if (!autoResolved)
                {
                    if (!ReferenceEquals(plan, _plan)) return;
                    foreach (var f in Fired.ToList()) Spend(____state, null, f.Key.Nation, f.Key.Ammo, f.Value);
                    _plan = null;
                    Fired.Clear();
                    return;
                }
                if (fired == null) return;
                var sums = new Dictionary<(string Side, string Nation, string Ammo), int>();
                foreach (var u in plan.Units.Where(u => u.Tag != null).GroupBy(u => u.Tag).Select(g => g.First()))
                {
                    if (!fired.TryGetValue(u.Tag, out var shots) || shots == null) continue;
                    foreach (var s in shots.Where(s => s.Value > 0))
                    {
                        var key = (u.SideId, u.Nation, s.Key);
                        sums[key] = (sums.TryGetValue(key, out var n) ? n : 0) + s.Value;
                    }
                }
                foreach (var s in sums) Spend(____state, s.Key.Side, s.Key.Nation, s.Key.Ammo, s.Value);
            }
            catch (Exception ex) { Failed("battle", ex); }
        }
    }

    [HarmonyPatch(typeof(Recaps), nameof(Recaps.CountWeapons))]
    internal static class MapStrikePatch
    {
        static void Postfix(CampaignState state, string sideId, string ammo, int n, UnitHonours honours)
        {
            try { Spend(state, sideId, honours?.Nation, ammo, n); }
            catch (Exception ex) { Failed("strike", ex); }
        }
    }
}
