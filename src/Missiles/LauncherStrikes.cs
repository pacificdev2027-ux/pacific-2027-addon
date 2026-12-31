using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// "Strike launchers": our ships and submarines at sea fire land-attack missiles at a located enemy missile brigade. The
/// brigades are the add-on's own, so the core never offered them. The core takes the missiles from the magazines and flies
/// them, and its SAM sites round the target fire at them as they do at a strike on a base; what gets through is settled as
/// any strike on a brigade is: each hit kills a launcher, and all miss if the brigade has moved on meanwhile.
/// </summary>
internal static class LauncherStrikes
{
    private const string Key = "seastrikelaunchers";

    private static MissileBrigade Target(CampaignState state, Salvo salvo, out LauncherShot shot)
    {
        shot = null;
        if (salvo == null || salvo.BaseId != null || salvo.RailNodeId != null || salvo.SiteOrderId != 0) return null;
        var addon = AddonState.For(state);
        if (addon == null || !addon.LauncherShots.TryGetValue(salvo.Id, out shot)) return null;
        string id = shot.BrigadeId;
        return addon.Brigades.FirstOrDefault(b => b.Id == id);
    }

    private static IEnumerable<MissileBrigade> Located(CampaignState state, string side) =>
        AddonState.For(state)?.Brigades.Where(b => !b.Destroyed && b.Side != side && b.RevealedHour.HasValue) ?? Enumerable.Empty<MissileBrigade>();

    private static string Fire(CampaignSim sim, TaskForce group, string brigadeId, int count)
    {
        var state = sim.State;
        if (!state.TaskForces.Contains(group) || group.Ships.Count == 0) return "That group is gone.";
        if (!group.AtSea) return group.Name + " is in port: land-attack missiles are fired at sea.";
        var bde = Located(state, group.SideId).FirstOrDefault(b => b.Id == brigadeId);
        if (bde == null) return "The launchers have moved on: they are no longer located.";
        var at = new GeoPoint(bde.Lat, bde.Lon);
        count = Math.Min(count, sim.Strikes.LoadInReach(group, at).Values.Sum());
        if (count <= 0) return $"{bde.Name} is out of {group.Name}'s land-attack missiles' reach.";
        Shoot(sim, AddonState.For(state), group, bde, count);
        return null;
    }

    /// <summary>
    /// Enemy ships and submarines at sea do the same to located brigades of ours in their reach: one group at a brigade at a
    /// time, with at most half of the land-attack missiles it has, and not again for 12 hours.
    /// </summary>
    internal static void Raid(CampaignSim sim, AddonState addon, double now)
    {
        if (!Settings.EnemyShipsStrikeLaunchers.Value || !Settings.EnemyMissileStrikes.Value) return;
        var state = sim.State;
        if (!Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
        var targets = addon.Brigades.Where(b => !b.Destroyed && state.IsPlayerSide(b.Side) && b.RevealedHour.HasValue && now >= b.MovingUntilHour
            && now >= b.RevealedHour.Value + 0.5 && !addon.LauncherShots.Values.Any(x => x.BrigadeId == b.Id)
            && !addon.Salvos.Any(s => s.TargetKind == "brigade" && s.TargetId == b.Id)).ToList();
        if (targets.Count == 0) return;
        foreach (var group in state.TaskForces.Where(t => !state.IsPlayerSide(t.SideId) && t.AtSea && t.Convoy == null && t.Ships.Count > 0).ToList())
        {
            if (targets.Count == 0) return;
            if (addon.LauncherRaids.TryGetValue(group.Id, out double last) && now - last < 12) continue;
            if (sim.Strikes.LandAttackLoad(group).Count == 0) continue;
            var from = sim.Strikes.FiringPoint(group);
            foreach (var bde in targets.Where(b => b.Side != group.SideId).OrderBy(b => GeoPoint.DistanceNm(from, new GeoPoint(b.Lat, b.Lon))).ToList())
            {
                var at = new GeoPoint(bde.Lat, bde.Lon);
                var load = sim.Strikes.LoadInReach(group, at);
                int count = Math.Min(load.Values.Sum() / 2, Math.Max(4, bde.Launchers));
                if (count < 4) continue;
                // Not at one that will be gone before the slowest of them gets there.
                double knots = load.Keys.Select(k => sim.Catalog.Weapon(k)).Where(w => w != null).Select(w => BaseStrikes.SpeedOf(w)).DefaultIfEmpty(500).Min();
                if (bde.MoveAtHour.HasValue && now + GeoPoint.DistanceNm(from, at) / Math.Max(1, knots) > bde.MoveAtHour.Value) continue;
                Shoot(sim, addon, group, bde, count);
                addon.LauncherRaids[group.Id] = now;
                targets.Remove(bde);
                Plugin.Log.LogInfo($"Launcher raid: {group.Name} ({group.SideId}) fires {count} at {bde.Name}.");
                break;
            }
        }
    }

    private static void Shoot(CampaignSim sim, AddonState addon, TaskForce group, MissileBrigade bde, int count)
    {
        var state = sim.State;
        var before = new HashSet<int>(state.Salvos.Select(s => s.Id));
        sim.Strikes.Launch(group, new GeoPoint(bde.Lat, bde.Lon), bde.Name, null, null, count, null);
        foreach (var s in state.Salvos.Where(s => !before.Contains(s.Id)))
            addon.LauncherShots[s.Id] = new LauncherShot { BrigadeId = bde.Id, Site = bde.SiteVersion };
    }

    [HarmonyPatch(typeof(OrdersMenu), "SeaStrikeEntries")]
    internal static class MenuPatch
    {
        static void Postfix(CampaignSim sim, TaskForce group, List<OrderEntry> entries)
        {
            try
            {
                var state = sim.State;
                if (!Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
                var salvo = entries.LastOrDefault(e => e.Key == "salvo" && e.By == group);
                if (salvo == null) return; // no land-attack missiles aboard
                var sizes = salvo.Children.FirstOrDefault(c => c.Checked == true);
                int wanted = sizes != null && int.TryParse(sizes.Header, out int n) ? n : 2;
                double now = MissileWar.Hour(state);
                var from = sim.Strikes.FiringPoint(group);
                var located = Located(state, group.SideId).ToList();
                var inReach = located.Select(b => (Bde: b, At: new GeoPoint(b.Lat, b.Lon)))
                    .Select(x => (x.Bde, x.At, Load: sim.Strikes.LoadInReach(group, x.At).Values.Sum(), Nm: GeoPoint.DistanceNm(from, x.At)))
                    .Where(x => x.Load > 0).OrderBy(x => x.Nm).ToList();
                string why = !group.AtSea ? group.Name + " is in port: land-attack missiles are fired at sea."
                    : located.Count == 0 ? "No enemy missile brigade is located now. Satellites find some, and those that fire give themselves away."
                    : inReach.Count == 0 ? $"No located enemy missile brigade within {sim.Strikes.LandAttackReachNm(group):N0} nm, the reach of its land-attack missiles." : null;
                var entry = OrdersMenu.In(OrdersMenu.E(group, Key, "Strike launchers", null, why, null, why == null), MissionClass.Strike,
                    "Fires a salvo of land-attack missiles at a located enemy missile brigade; the group keeps its course and mission.");
                if (why == null)
                    foreach (var x in inReach)
                    {
                        int fire = Math.Min(wanted, x.Load);
                        string id = x.Bde.Id;
                        string moving = x.Bde.MoveAtHour.HasValue ? $" · moves in {Math.Max(0, (x.Bde.MoveAtHour.Value - now) * 60):0} min" : "";
                        var child = OrdersMenu.E(group, Key + ":" + id, $"{x.Bde.Name} · {x.Nm:N0} nm · fire {fire}{moving}", () => Fire(sim, group, id, fire),
                            $"Fire {fire} land-attack missiles from its magazines ({x.Load} reach it) at its {x.Bde.Launchers} launchers. Each hit destroys one. SAM sites round it fire back, and the missiles miss if it moves before they arrive.");
                        child.Target = x.At;
                        child.Salvo = fire;
                        entry.Children.Add(child);
                    }
                salvo.Under = salvo.Under.Concat(new[] { Key }).ToArray();
                int rail = entries.FindIndex(e => e.Key == "seastrikerail" && e.By == group);
                if (rail >= 0) entries.Insert(rail, entry); else entries.Add(entry);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Strike launchers, menu: " + e); }
        }
    }

    [HarmonyPatch(typeof(BaseStrikes), nameof(BaseStrikes.Arrive))]
    internal static class ArrivePatch
    {
        [HarmonyPriority(Priority.First)]
        static bool Prefix(BaseStrikes __instance, Salvo salvo, ref string __result, out (BattleReport Last, bool Launchers) __state)
        {
            var state = __instance._state;
            __state = (state.Reports.LastOrDefault(), false);
            LauncherShot shot;
            MissileBrigade bde;
            try { bde = Target(state, salvo, out shot); }
            catch (Exception e) { Plugin.Log.LogWarning("Strike launchers: " + e.Message); return true; }
            if (shot == null) return true;
            __state.Launchers = true;
            state.Salvos.Remove(salvo); // whatever happens next, it does not arrive again
            var addon = AddonState.For(state);
            addon.LauncherShots.Remove(salvo.Id);
            try { __result = Settle(__instance, state, addon, salvo, bde, shot); }
            catch (Exception e) { Plugin.Log.LogWarning("Strike launchers, arrival: " + e); }
            return false;
        }

        /// <summary>
        /// What a strike of our ships or submarines did opens a small window, not only a line in the message list, unless the campaign's own report of it
        /// opens anyway. Strikes on launchers and railways have no such report.
        /// </summary>
        static void Postfix(BaseStrikes __instance, Salvo salvo, string __result, (BattleReport Last, bool Launchers) __state)
        {
            try
            {
                var state = __instance._state;
                if (!Settings.StrikeResults.Value || salvo.GroupId == 0 || string.IsNullOrEmpty(__result)) return;
                if (!state.IsPlayerSide(salvo.SideId) || !Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
                if (!ReferenceEquals(state.Reports.LastOrDefault(), __state.Last)) return;
                ShipHitPopup.Show(__state.Launchers ? "Strike on launchers" : "Strike result", __result.StartsWith(salvo.Name) ? __result : salvo.Name + ": " + __result, null, salvo.Position, results: true);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Strike result window: " + e.Message); }
        }
    }

    private static string Settle(BaseStrikes strikes, CampaignState state, AddonState addon, Salvo salvo, MissileBrigade bde, LauncherShot shot)
    {
        var at = salvo.Position;
        string side = salvo.SideId, holder = bde?.Side;
        var rng = new Random(salvo.Id * 7919 + (int)(state.Now.Ticks / 600000000));
        int down = 0;
        if (holder != null)
        {
            // As the core does for a strike on a base.
            Reveals.Shooter(state, strikes._catalog, salvo, at, holder);
            var spec = strikes._catalog.Weapon(salvo.Weapon);
            var fires = strikes.SitesFire(strikes.SamSitesOver(at, holder), at, salvo.LaunchedFrom, 0.0,
                salvo.SpeedKnots > 0 ? salvo.SpeedKnots : 500.0, spec?.AltitudeFt ?? 0.0, p => BaseStrikes.PkAtMissile(p, spec));
            down = BaseStrikes.Resolve(fires, salvo.Count, rng, out _).Count(d => d);
        }
        // The campaign's own land-based cruise missiles of the side stand in for the ship's in the hit roll.
        var pools = MissileData.For(state.Definition.FilePath).Pools.Values.Where(p => p.Side == side && p.Kind == "cruise" && !p.AntiShip).ToList();
        var pool = pools.FirstOrDefault(p => p.Nation == salvo.Nation) ?? pools.FirstOrDefault() ?? new PoolDef { Side = side, Kind = "cruise" };
        string done = CounterBattery.Hit(addon, new MissileSalvo { Side = side, Alive = salvo.Count - down, TargetId = shot.BrigadeId, TargetSite = shot.Site }, pool, rng, out int points);
        string text = $"{salvo.Name}: {salvo.Count} {strikes._catalog.AmmoName(salvo.Weapon)} at {bde?.Name ?? "launchers"}: {(down > 0 ? down + " shot down, " : "")}{done}.";
        // Into the Staff window's strike log and the news, like the strikes of our launchers.
        addon.Reports.Add(new StrikeReport
        {
            StrikeId = -salvo.Id, Side = side, TargetName = bde?.Name ?? "launchers", Hour = MissileWar.Hour(state), Fired = salvo.Count, Intercepted = down,
            Leaked = CounterBattery.HitsOf(points, bde?.Destroyed == true), DamagePoints = points, Summary = text, Launchers = true,
        });
        if (addon.Reports.Count > 200) addon.Reports.RemoveRange(0, addon.Reports.Count - 200);
        int group = state.TaskForces.Any(t => t.Id == salvo.GroupId) ? salvo.GroupId : 0;
        state.Tell(side, text, MessageKind.Air, MessageLevel.Notice, at, group);
        if (holder != null && holder != side)
            state.Tell(holder, $"Enemy missiles at {bde.Name}: {salvo.Count} came in, {(down > 0 ? down + " shot down, " : "")}{done}.", MessageKind.Air, MessageLevel.Notice, at);
        return text;
    }

    /// <summary>The core draws only salvos whose base, rail or site it knows: ours at launchers get the same picture.</summary>
    [HarmonyPatch(typeof(SalvoView), nameof(SalvoView.Of))]
    internal static class ViewPatch
    {
        static void Postfix(CampaignState state, IUnitCatalog catalog, Salvo salvo, ref SalvoView __result)
        {
            if (__result != null || salvo == null || !SalvoView.Known(state, salvo)) return;
            try
            {
                var bde = Target(state, salvo, out var shot);
                if (shot == null || salvo.Route.Count == 0) return;
                var to = salvo.Route[salvo.Route.Count - 1].Point;
                string ammo = catalog.AmmoName(salvo.Weapon);
                if (!state.IsPlayerSide(salvo.SideId))
                {
                    var seen = salvo.Sighting;
                    string what = seen != null && !seen.Identified ? $"{seen.Count} missiles" : $"{salvo.Count} × {ammo}";
                    __result = new SalvoView { Position = SalvoView.ShownAt(state, salvo), Title = "Enemy missiles", Label = what, Nation = seen != null && !seen.Identified ? null : salvo.Nation };
                    __result.Fields.Add(("Missiles", what));
                    return;
                }
                double min = salvo.SpeedKnots > 0 ? GeoPoint.DistanceNm(salvo.Position, to) / salvo.SpeedKnots * 60 : 0;
                __result = new SalvoView
                {
                    Position = salvo.Position, Target = to, Nation = salvo.Nation, Title = salvo.Name + "'s missiles",
                    Label = $"{salvo.Count} × {ammo} → {bde?.Name ?? "launchers"} in {min:0} min",
                };
                __result.Fields.Add(("Missiles", $"{salvo.Count} × {ammo}"));
                __result.Fields.Add(("At", bde?.Name ?? "launchers"));
            }
            catch (Exception) { }
        }
    }
}
