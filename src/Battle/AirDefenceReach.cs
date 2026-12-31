using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.BattleAI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// Dynamic Campaign Mod takes a ship's longest anti-air missile as the reach of her air defence, also one that can't attack aircraft: an SM-3
/// gave a destroyer 1,500 nm, and the enemy's fighters left every aircraft in the battle alone as "inside her air defence". Such missiles no longer count.
/// And its fighters stayed out of a listed reach of 260 nm (SM-6) as well: how far from a ship they leave aircraft alone now has a limit.
/// </summary>
internal static class AirDefenceReach
{
    private const double FighterLimitNm = 80;
    private static readonly ConcurrentDictionary<string, bool> Spares = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    private static bool _failed;

    private static void Fail(Exception e)
    {
        if (!_failed) Plugin.Log.LogWarning("Air defence reach: " + e.GetBaseException().Message);
        _failed = true;
    }

    internal static bool SparesAircraft(string ammo) => ammo != null && Spares.GetOrAdd(ammo, a =>
    {
        var ini = SeaPower.Utils.openIniFile("/ammunition", "/" + a + ".ini", logErrors: false);
        string list = ini?.readValue("General", "CanNotAttackTypes", "", performLogging: false) ?? "";
        return list.Split(new[] { "//" }, StringSplitOptions.None)[0].Split(',').Any(t => t.Trim().Equals("Aircraft", StringComparison.OrdinalIgnoreCase));
    });

    [HarmonyPatch(typeof(BattlePictures), nameof(BattlePictures.AawReachOf))]
    internal static class ShipPatch
    {
        static void Postfix(IUnitCatalog catalog, string unitIni, ref double __result)
        {
            if (__result <= 0 || !Settings.AirDefenceReach.Value) return;
            try
            {
                var ammo = catalog.Ship(unitIni).Ammo;
                if (!ammo.Any(e => e.Value > 0 && SparesAircraft(e.Key))) return;
                __result = ammo.Where(e => e.Value > 0 && !SparesAircraft(e.Key)).Select(e => BattlePictures.WeaponOf(catalog, e.Key))
                    .Where(w => w != null && w.Kind == WeaponKind.AntiAir).Select(w => w.RangeNm).DefaultIfEmpty(0).Max();
            }
            catch (Exception e) { Fail(e); }
        }
    }

    /// <summary>Fights settled by the commanders.</summary>
    [HarmonyPatch(typeof(WeaponExchange), nameof(WeaponExchange.Defences))]
    internal static class SettledPatch
    {
        static void Postfix(List<WeaponExchange.Unit> all, Func<string, WeaponSpec> spec)
        {
            if (!Settings.AirDefenceReach.Value) return;
            try
            {
                foreach (var u in all)
                    if (u.Surface && u.SamReachNm > 0 && u.Loaded.Any(w => w.Value > 0 && SparesAircraft(w.Key)))
                        u.SamReachNm = u.Loaded.Where(w => w.Value > 0 && !SparesAircraft(w.Key)).Select(w => spec(w.Key))
                            .Where(w => w != null && w.Aaw && w.Missile && !w.AirLaunched).Select(w => w.RangeNm).DefaultIfEmpty(0).Max();
            }
            catch (Exception e) { Fail(e); }
        }
    }

    [HarmonyPatch(typeof(CapEngagement), nameof(CapEngagement.Rings))]
    internal static class FightersPatch
    {
        static void Postfix(List<(string Name, GeoPoint At, double Nm)> __result)
        {
            if (__result == null || !Settings.AirDefenceReach.Value) return;
            for (int i = 0; i < __result.Count; i++)
                if (__result[i].Nm > FighterLimitNm) __result[i] = (__result[i].Name, __result[i].At, FighterLimitNm);
        }
    }
}
