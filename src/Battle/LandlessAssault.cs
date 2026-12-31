using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// The core fights an assault ashore with the land units it can stand on the island in the 3D battle. The Spratly reefs
/// (Mischief, Subi, Fiery Cross) and Taiping are too small for the game's land map, so no unit on either side is placed
/// ("land units left out, no land to stand on"), the battle ends with nobody ashore, and the core reads that as "the
/// landing never got ashore", so the island could never be taken. When the landing force was left out for want of land,
/// the fight ashore is settled with the core's own ground resolver (the one it uses when a battle ends with both sides
/// still ashore), with the landing's battalions against the garrison that was left out, and the fleet's gun support.
/// </summary>
[HarmonyPatch(typeof(Invasions), nameof(Invasions.AshoreFought))]
internal static class LandlessAssault
{
    static bool Prefix(Invasions __instance, BattlePlan plan, Landing landing, ICollection<string> destroyed)
    {
        if (!Settings.LandlessAssault.Value) return true;
        try
        {
            if (plan == null || landing == null || landing.BeachCellId != null) return true;
            var state = __instance._state;
            var b = state.Base(landing.BaseId);
            string attacker = landing.AttackerSideId;
            if (b == null || attacker == null) return true;
            string owner = state.OwnerOf(b.id);
            if (owner == null || owner == attacker) return true;
            var group = state.TaskForces.FirstOrDefault(t => t.Id == landing.TaskForceId);
            if (group == null) return true;
            // Only when none of the landing force stood ashore because there was no land for it.
            if (plan.Units.Any(u => u.Kind == BattleUnitKind.Land && u.SideId == attacker && u.AshoreShipId != 0)) return true;
            string ours = group.Name + " landing force: ";
            if (!plan.LandUnitsLeftOut.Any(s => s.StartsWith(ours, StringComparison.Ordinal))) return true;
            var force = __instance.LandingForce(group);
            if (force.Count == 0 || force.All(f => f.Units.Count == 0)) return true;

            var fighters = new List<PortAssault.Fighter>();
            var byTag = new Dictionary<string, (int Battalion, string Unit)>();
            for (int i = 0; i < force.Count; i++)
                for (int k = 0; k < force[i].Units.Count; k++)
                {
                    string tag = $"p27-a{i}-{k}";
                    byTag[tag] = (i, force[i].Units[k]);
                    fighters.Add(new PortAssault.Fighter { Tag = tag, Attacker = true, Rating = PortAssaultTables.GroundRating(force[i].Units[k]) });
                }

            // The defenders: any the battle did place and did not destroy, and the garrison left out for want of land.
            var spawned = plan.Units.Where(u => u.Kind == BattleUnitKind.Land && !u.Part && u.SideId != attacker && u.Objective && u.Ashore
                                                && !destroyed.Contains(u.Tag)).ToList();
            foreach (var u in spawned)
                fighters.Add(new PortAssault.Fighter { Tag = u.Tag, Attacker = false, Rating = PortAssaultTables.GroundRating(u.UnitIni) });
            string theirs = b.name + ": ";
            var leftOut = plan.LandUnitsLeftOut.Where(s => s.StartsWith(theirs, StringComparison.Ordinal)).Select(s => s.Substring(theirs.Length)).ToList();
            var leftTags = new Dictionary<string, string>();
            for (int j = 0; j < leftOut.Count; j++)
            {
                string tag = $"p27-d{j}";
                leftTags[tag] = leftOut[j];
                fighters.Add(new PortAssault.Fighter { Tag = tag, Attacker = false, Rating = PortAssaultTables.GroundRating(leftOut[j]) });
            }
            int defenders = spawned.Count + leftOut.Count;

            double support = __instance.Support(plan, destroyed, attacker, ours: true);
            double against = __instance.Support(plan, destroyed, attacker, ours: false);
            var (lost, taken, rounds) = PortAssault.Ground(fighters, support, against, (plan.Engagement?.Id ?? 0) * 7919 + 97);

            // Each battalion's strength after the fight, as the core works it out for units that fought in the battle.
            var after = new SortedDictionary<(int Ship, int Index), double>();
            for (int i = 0; i < force.Count; i++)
            {
                var bn = force[i].Battalion;
                var fielded = force[i].Units.Select((unit, k) => (unit, !lost.Contains($"p27-a{i}-{k}")));
                after[(bn.ShipId, bn.Index)] = PortAssault.StrengthAfter(bn.Strength, fielded);
            }
            foreach (var bn in __instance.BattalionsAboard(group).Where(x => !after.ContainsKey((x.ShipId, x.Index))))
                after[(bn.ShipId, bn.Index)] = bn.Strength;
            var byShip = new Dictionary<int, List<double>>();
            foreach (var kv in after)
            {
                if (!byShip.TryGetValue(kv.Key.Ship, out var list)) byShip[kv.Key.Ship] = list = new List<double>();
                if (kv.Value > 0) list.Add(kv.Value);
            }
            var survivors = after.Values.Where(s => s > 0).ToList();
            double left = survivors.Sum();
            int ourLost = lost.Count(t => byTag.ContainsKey(t));
            int theirLost = lost.Count - ourLost;
            string bnText = survivors.Count == 0 ? "no battalions"
                : $"{survivors.Count} battalion{(survivors.Count == 1 ? "" : "s")} (at {100.0 * left / survivors.Count:0} % on average)";
            string ground = $"{b.name} is too small to fight on in the battle, the fight ashore was settled after it: {rounds} round{(rounds == 1 ? "" : "s")}, " +
                            $"{theirLost} of {defenders} defender{(defenders == 1 ? "" : "s")} and {ourLost} of the landing's vehicles destroyed";
            landing.GroundText = ground;
            var report = state.Reports.LastOrDefault(r => r.EngagementId == plan.Engagement.Id);
            __instance.SetWorn(group, byShip);
            Plugin.Log.LogInfo($"Landless assault on {b.name}: {group.Name}, {fighters.Count(f => f.Attacker)} vehicles against {defenders}; " +
                               $"{rounds} rounds, {theirLost} defenders and {ourLost} attackers lost, {(taken ? "taken" : "not taken")}.");

            if (taken && survivors.Count > 0 && defenders == 0) TokenGarrison.MarkUnopposed();
            if (taken && survivors.Count > 0)
            {
                if (report != null) report.Landing = $"{b.name} taken: every defender ashore destroyed ({ground}); the landing has {bnText} left.";
                __instance.Take(b, group, survivors, $"{b.name}: every defender ashore is destroyed ({ground}). {group.Name}'s {bnText} hold it.");
                __instance.SendBack(landing);
                return false;
            }

            // Not taken: the garrison's losses stay down 48 h, as for a fight the battle placed, and the landing stands
            // off to go in again or turns back as the core decides.
            foreach (var t in lost.Where(leftTags.ContainsKey))
                state.LandUnitsLost.Add(new LandUnitLoss { BaseId = b.id, UnitIni = leftTags[t], Until = state.Now.AddHours(48.0) });
            bool again = __instance.StillComing(group, b);
            if (again) __instance.Stand(landing); else __instance.SendBack(landing);
            var task = EnemyLandings.TaskOf(state, group);
            if (task != null)
            {
                if (again) task.FruitlessBeaches = theirLost == 0 ? task.FruitlessBeaches + 1 : 0;
                else if (!task.Landed)
                {
                    task.TurnedBackInBattle ??= "thrown back ashore";
                    task.Homeward = true;
                }
            }
            bool enemy = !state.IsPlayerSide(attacker);
            string who = enemy ? "the enemy landing group" : group.Name;
            int standing = defenders - theirLost;
            string text = survivors.Count == 0
                ? $"The landing at {b.name} is thrown back: none of {who}'s battalions are left ashore ({ground})."
                : $"The assault on {b.name} stalls: {standing} of its defenders still stand ({ground}); {who} has {bnText} left" +
                  (again ? ", and goes in again in 2 h (the defenders destroyed stay down 48 h)." : ", too few to take it.");
            if (report != null) report.Landing = text;
            var msg = state.Tell(attacker, text, MessageKind.Landing, MessageLevel.Notice, state.Position(b));
            if (!again) msg.Stops(FastForwardStop.LandingBeaten);
            if (enemy && state.IsPlayerSide(owner))
                state.Tell(owner, text, MessageKind.Landing, MessageLevel.Notice, state.Position(b));
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Landless assault: " + ex);
            return true;
        }
    }
}
