using System;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Staff;

/// <summary>
/// A stealth aircraft with weapons under its wings is seen like an ordinary fighter: it gets the radar size this game gives the F/A-18E, on the
/// campaign map and in battle, for the whole flight (the pylons stay when the weapons are gone). The game itself has one radar size per type,
/// whatever it carries. Which loadouts: <see cref="InternalOnly.IsExternal"/>.
/// </summary>
internal static class ExternalLoads
{
    /// <summary>The ordinary fighter whose radar size counts.</summary>
    private const string Ordinary = "usn_fa-18e";
    private static bool _failedLogged;

    internal static bool Seen(string aircraft, string loadout) => Settings.ExternalLoadsCostStealth.Value && InternalOnly.IsExternal(aircraft, loadout);

    /// <summary>The game sees it smaller than the ordinary fighter.</summary>
    internal static bool Stealthy(string aircraft) => new SensorData("aircraft", aircraft)._maxRCS < new SensorData("aircraft", Ordinary)._maxRCS;

    /// <summary>Fights settled by the commanders.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.WeaponExchange), nameof(DynamicCampaignMod.Core.Sim.WeaponExchange.Defences))]
    internal static class SettledPatch
    {
        static void Postfix(System.Collections.Generic.List<DynamicCampaignMod.Core.Sim.WeaponExchange.Unit> all, IUnitCatalog catalog)
        {
            try
            {
                foreach (var u in all)
                    if (u.Kind == DynamicCampaignMod.Core.Sim.WeaponExchange.Kind.Aircraft && Seen(u.AircraftIni ?? u.Battle?.UnitIni, u.Loadout?.Name ?? u.Battle?.LoadoutName ?? u.Battle?.Flight?.LoadoutName))
                        u.RcsM2 = Math.Max(u.RcsM2, catalog.Aircraft(Ordinary)?.RcsM2 ?? TargetSignature.ReferenceAircraft.RcsM2);
            }
            catch (Exception e) { Failed(e); }
        }
    }

    private static void Failed(Exception e) { if (_failedLogged) return; _failedLogged = true; Plugin.Log.LogWarning("External loads and stealth: " + e.Message); }

    [HarmonyPatch(typeof(Detection), nameof(Detection.SignatureOf), typeof(Mover))]
    internal static class MapPatch
    {
        static void Postfix(Mover mover, IUnitCatalog ____catalog, ref TargetSignature __result)
        {
            if (!(mover is Flight f) || !Seen(f.UnitIni, f.LoadoutName)) return;
            try
            {
                double size = ____catalog.Aircraft(Ordinary)?.RcsM2 ?? TargetSignature.ReferenceAircraft.RcsM2;
                if (size > __result.RcsM2) __result = new TargetSignature(size, __result.VidNm, __result.Low);
            }
            catch (Exception e) { Failed(e); }
        }
    }

    /// <summary>Air Ops says so on the loadout's card.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.UI.AirBase.AirOpsViewModel), "BuildLoadouts")]
    internal static class CardPatch
    {
        static void Postfix(DynamicCampaignMod.UI.AirBase.AirOpsViewModel __instance)
        {
            try
            {
                foreach (var card in __instance.Loadouts)
                {
                    int bar = card.Key?.IndexOf('|') ?? -1; const string note = "NOT STEALTHY: ";
                    if (bar > 0 && card.Weapons != null && !card.Weapons.StartsWith(note) && Seen(card.Key.Substring(0, bar), card.Key.Substring(bar + 1))) card.Weapons = note + card.Weapons;
                }
            }
            catch (Exception e) { Failed(e); }
        }
    }

    [HarmonyPatch(typeof(AircraftLoader), nameof(AircraftLoader.loadAircraftFromInternalResources))]
    internal static class BattlePatch
    {
        static void Postfix(AircraftParameters ap, string aircraftIniName, string loadoutVariant)
        {
            if (!Seen(aircraftIniName, loadoutVariant)) return;
            try
            {
                var own = ap?._baseObject?.getSensorData(); if (own == null) return;
                var ordinary = new SensorData("aircraft", Ordinary); if (ordinary._maxRCS <= own._maxRCS) return;
                own._size = ordinary._size; own._maxRCS = ordinary._maxRCS; own._minRCS = ordinary._minRCS;
            }
            catch (Exception e) { Failed(e); }
        }
    }
}
