using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Base;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// Air defences bought in a base's Defences tab. The core only knows them as SAM sites that fight in battles at the base;
/// here those with an interceptor kit (p2027BatteryKit) also stand as a battery in the missile war, for as long as the site
/// does. Units of a tier marked "missileWarOnly" (p2027DefenceTiers: THAAD, HQ-19) are never in a battle: they
/// become a battery and nothing else.
/// </summary>
internal static class BoughtBatteries
{
    private static MissileData Data(CampaignState state) => state?.Definition == null ? null : MissileData.For(state.Definition.FilePath);
    private static MissileData Data() => Data(CampaignSession.Sim?.State);

    private static DefenceTierDef MissileOnly(string unit) =>
        unit != null && Data() is MissileData d && d.MissileOnlyUnits.TryGetValue(unit, out var tier) ? tier : null;

    /// <summary>A battery for every bought site that has none (also in campaigns begun before this), none for a site that is gone.</summary>
    internal static void Step(CampaignState state, AddonState addon, MissileData data)
    {
        var sites = new HashSet<int>();
        foreach (var place in state.Defenders)
            foreach (var d in place.Value)
            {
                if (!d.Bought || !data.BatteryKits.ContainsKey(d.UnitIni) || state.Base(place.Key) == null) continue;
                sites.Add(d.Id);
                if (addon.Batteries.All(b => b.SiteId != d.Id)) Add(state, addon, data, place.Key, d.UnitIni, d.SideId, d.Id);
            }
        addon.Batteries.RemoveAll(b => b.SiteId != 0 && !sites.Contains(b.SiteId));
    }

    private static Battery Add(CampaignState state, AddonState addon, MissileData data, string baseId, string unit, string side, int siteId)
    {
        var b = state.Base(baseId);
        var at = state.Position(b);
        string name = CampaignSession.Sim?.Invasions?.DefenceName(unit) ?? unit;
        var battery = new Battery { Id = $"bty{addon.NewId()}", Name = $"{name}, {b.name}", Side = side, Nation = b.nation, BaseId = baseId, Unit = unit, Lat = at.Lat, Lon = at.Lon, SiteId = siteId };
        foreach (var ammo in data.BatteryKits[unit].Keys) battery.Rounds[ammo] = 0; // filled from the national stock, a few an hour
        addon.Batteries.Add(battery);
        return battery;
    }

    private static int Standing(CampaignState state, string place, string unit) =>
        AddonState.TryGet(state, out var addon) ? addon.Batteries.Count(b => b.Unit == unit && b.BaseId != null && state.Base(b.BaseId) is BaseDefinition at && (b.BaseId == place || (state.Definition.ColocatedPort(at) ?? at).id == place)) : 0;

    /// <summary>The base or its side has, or has on order, as many of this missile-war unit as it may.</summary>
    internal static bool Enough(Invasions invasions, BaseDefinition b, string unit, out string why)
    {
        why = null;
        if (!(MissileOnly(unit) is DefenceTierDef t)) return false;
        var state = invasions._state;
        if (t.PerSide > 0)
        {
            // One under repair counts too: it comes back.
            string side = state.OwnerOf(b.id);
            int all = (AddonState.TryGet(state, out var addon) ? addon.Batteries.Count(x => x.Unit == unit && x.Side == side) : 0)
                      + state.BuildOrders.Count(o => o.Defence && o.SideId == side && o.UnitIni == unit);
            if (all >= t.PerSide) { why = $"You have {all}, on order included: {t.PerSide} at most"; return true; }
        }
        if (t.PerBase <= 0) return false;
        string place = invasions.PlaceKey(b);
        int have = Standing(state, place, unit) + state.BuildOrders.Count(o => o.Defence && o.BaseId == place && o.UnitIni == unit);
        if (have < t.PerBase) return false;
        why = have == 1 ? "One is here already" : $"{have} are here already";
        return true;
    }

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.PriceOf))]
    internal static class PricePatch
    {
        static void Postfix(string tier, ref (int Points, double Days) __result)
        {
            if (tier != null && Data() is MissileData d && d.DefenceTiers.TryGetValue(tier, out var t)) __result = (t.Points, t.Days);
        }
    }

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.KindOf))]
    internal static class KindPatch
    {
        static void Postfix(string unitIni, ref DefenderKind __result) { if (MissileOnly(unitIni) != null) __result = DefenderKind.Sam; }
    }

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.OfferSub))]
    internal static class OfferTextPatch
    {
        static void Postfix(DefenceOffer offer, ref string __result) { if (MissileOnly(offer?.unit) is DefenceTierDef t) __result = t.Text; }
    }

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.StandingSub))]
    internal static class StandingTextPatch
    {
        static void Postfix(string unitIni, ref string __result) { if (MissileOnly(unitIni) is DefenceTierDef t) __result = t.Text; }
    }

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.DefenceRefused))]
    internal static class RefusedPatch
    {
        static void Postfix(Invasions __instance, BaseDefinition b, DefenceOffer offer, ref string __result)
        {
            if (__result == null && b != null && Enough(__instance, b, offer?.unit, out string why)) __result = why;
        }
    }

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.DefenceArrived))]
    internal static class ArrivedPatch
    {
        static bool Prefix(Invasions __instance, BuildOrder order)
        {
            var state = __instance._state;
            var data = Data(state);
            if (order == null || data == null || !data.MissileOnlyUnits.ContainsKey(order.UnitIni)) return true;
            // From here the core must not have it: the game has no such unit to put into a battle.
            try
            {
                var b = state.Base(order.BaseId);
                if (b == null || state.OwnerOf(b.id) != order.SideId || !data.BatteryKits.ContainsKey(order.UnitIni)) return false;
                Add(state, AddonState.For(state), data, b.id, order.UnitIni, order.SideId, 0);
                state.Tell(order.SideId, $"{__instance.DefenceName(order.UnitIni)} ready at {b.name}. Its interceptors come from the national stock over the next hours.", MessageKind.Production, MessageLevel.Routine, state.Position(b));
            }
            catch (Exception e) { Plugin.Log.LogError("Bought battery: " + e); }
            return false;
        }
    }

    /// <summary>
    /// Loading a save, the core refuses it when it has a unit on order that the game has no file for. A THAAD on order is such a unit:
    /// it exists in the missile war only. Without this a campaign could not be loaded until every THAAD had been delivered.
    /// </summary>
    [HarmonyPatch(typeof(CampaignSession), "RefuseUnknownUnits")]
    internal static class LoadPatch
    {
        internal static ICollection<string> Ours;

        static void Prefix(CampaignDefinition definition)
        {
            Ours = null;
            try { Ours = MissileData.For(definition.FilePath)?.MissileOnlyUnits.Keys; }
            catch (Exception e) { Plugin.Log.LogWarning("Units of the missile war: " + e.GetBaseException().Message); }
        }

        static void Finalizer() => Ours = null;
    }

    [HarmonyPatch(typeof(DynamicCampaignMod.Game.Units.UnitCatalog), nameof(DynamicCampaignMod.Game.Units.UnitCatalog.Unknown))]
    internal static class UnknownPatch
    {
        static void Postfix(List<string> __result) { if (LoadPatch.Ours is ICollection<string> ours) __result?.RemoveAll(ours.Contains); }
    }

    /// <summary>The Defences tab lists the batteries of the missile war that are not among the core's SAM sites.</summary>
    [HarmonyPatch(typeof(BaseDefencesPanel), "Build")]
    internal static class PanelPatch
    {
        static void Postfix(BaseDefencesPanel __instance, CampaignState state)
        {
            try
            {
                if (!AddonState.TryGet(state, out var addon)) return;
                string side = state.OwnerOf(__instance._base.id);
                if (!state.IsPlayerSide(side)) return;
                double now = MissileWar.Hour(state);
                var rows = new DefenceGroup { Title = "Missile defence", Note = "against missiles aimed at your bases; takes no place" };
                foreach (var b in addon.Batteries.Where(b => b.SiteId == 0 && b.Side == side && (b.BaseId == __instance._key || b.BaseId == __instance._main.id || b.BaseId == __instance._field?.id)))
                    rows.Rows.Add(__instance.Picture(new DefenceRow
                    {
                        Name = b.Name,
                        Sub = b.Destroyed ? $"out of action, back in {Math.Max(0, (b.RepairedAtHour - now) / 24):0.#} days"
                            : string.Join(", ", b.Rounds.Select(kv => $"{kv.Value} × {MissileWar.AmmoName(__instance._sim, kv.Key)}")),
                    }, b.Unit));
                if (rows.Rows.Count == 0) return;
                if (__instance.Standing.Count == 1 && __instance.Standing[0].Rows.Count == 0 && __instance.Standing[0].Title.Length == 0) __instance.Standing.Clear(); // "Nothing stands here."
                __instance.Standing.Insert(0, rows);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Defences tab: " + e.Message); }
        }
    }
}
