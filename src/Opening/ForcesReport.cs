using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Report;
using Pacific2027.State;

namespace Pacific2027.Opening;

/// <summary>The paper: the core's own naval message, with one button.</summary>
public sealed class ForcesPaper : PaperViewModel
{
    internal ForcesPaper(Briefing paper, string navy, Action close) : base(PaperPictures.Game)
    {
        Built("buttons"); Heading = "DISPOSITION OF FORCES"; Tone = "Ours";
        MakePaper(paper, navy, null, null, "The report could not be shown."); 
        MainText = "UNDERSTOOD"; MainTip = "Close the report"; MainCommand = Command("Close the forces report", close);
        Note = "Again at any time: Staff, Where are my units"; NoteTip = "The Staff window (left bar) writes it anew from the situation of the moment.";
    }
    public override void Refresh() { }
}

/// <summary>Where the player's units are, how many, and what is damaged: a naval message like the situation report. Comes by itself after the opening days.</summary>
internal static class ForcesReport
{
    private const string Key = "sitrep"; private static readonly HashSet<string> Shown = new HashSet<string>(); private static float _since;

    /// <summary>The report is due and was not shown yet. The first orders wait for it.</summary>
    internal static bool Waiting(out string key)
    {
        key = null; var sim = CampaignSession.Sim; if (sim == null) return false;
        if (!AddonState.TryGet(sim.State, out var addon) || addon.OpeningEnded <= 0 || Missiles.MissileWar.Hour(sim.State) - addon.OpeningEnded > 0.2) return false;
        if (Coop.CoopGame.Playing && Coop.CoopGame.Session.Now != Coop.CoopSession.Stage.Running) return false;
        key = sim.State.GroupSeed + "/" + (Coop.Theaters.MineText(sim.State) ?? ""); return !Shown.Contains(key);
    }

    /// <summary>After the opening days, once the situation report is closed. In co-op every player gets it, for the nations they command.</summary>
    internal static void Tick()
    {
        if (!Waiting(out string key)) { _since = 0; return; }
        // One paper at a time.
        if ((CampaignSession.UI?.OutcomeHolds ?? true) || WindowService.IsOpen(Key) || WindowService.IsOpen("briefing")) { _since = 0; return; }
        if (_since == 0) _since = UnityEngine.Time.unscaledTime; if (UnityEngine.Time.unscaledTime - _since < 1f) return;
        _since = 0; Shown.Add(key); Open();
    }

    internal static void Open()
    {
        try
        {
            var state = CampaignSession.Sim.State;
            WindowService.Show(Key, "SITREP 002", "Paper.xaml", new ForcesPaper(Write(CampaignSession.Sim), PaperViewModel.NavyIdOf(state, state.PlayerSideId), () => WindowService.Close(Key)), CampaignUI.BriefingLayoutNow());
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Forces report: " + ex); }
    }

    /// <summary>Puts it in the Messages panel, to be read again.</summary>
    internal static void File(CampaignSim sim) => sim.State.Tell(sim.State.PlayerSideId, Write(sim).Text(), MessageKind.Admiralty, MessageLevel.Notice).InShort("SITREP 002: where our forces are after the first two days.");

    // ---------------- the text ----------------

    /// <summary>Ship names without the marks the mods put behind them: "Arunta (MH-60R) FFH-151" is "Arunta FFH-151".</summary>
    private static string Plain(string name) => Regex.Replace(name ?? "", @" \([^)]*-[^)]*\)| \[BETA\]| / \w+$", "").Trim();

    private static string List(IEnumerable<string> all, int most) { var l = all.ToList(); return string.Join(", ", l.Take(most)) + (l.Count > most ? $" and {l.Count - most} more" : ""); }

    internal static Briefing Write(CampaignSim sim)
    {
        var state = sim.State; var addon = AddonState.For(state); var def = state.Definition; string me = state.PlayerSideId; var side = def.Side(me);
        string Kind(string unit) { try { return Regex.Replace(sim.Catalog.DisplayName(unit), @" ?\((S-\d+|\d{4}(-\d{4})?)\)", ""); } catch { return unit; } }
        bool Boat(Hull h) { try { return sim.Catalog.IsSubmarine(h.UnitIni); } catch { return false; } }
        string Count(int n, string what) => OpeningDays.Count(n, what);
        string Planes(IEnumerable<(string Unit, int Count)> all) => List(all.GroupBy(x => Kind(x.Unit)).Select(g => (g.Key, N: g.Sum(x => x.Count))).Where(x => x.N > 0).OrderByDescending(x => x.N).Select(x => x.N + " " + x.Key), 8);
        List<(string Unit, int Count)> Wing(TaskForce t) => t.Ships.SelectMany(h => { try { var spec = sim.Catalog.Ship(h.UnitIni); return CarrierWings.Tracked(spec, h) ? CarrierWings.Aboard(spec, h) : new List<(string, int)>(); } catch { return new List<(string, int)>(); } }).ToList();
        string Sea(TaskForce t) => Intent.Areas.Nearest(t.Position, sea: true)?.Name ?? Story.Off(state, t.Position);
        string Hurt(TaskForce t) { int n = t.Ships.Count(h => h.Damage >= 0.05); return n == 0 ? "" : $", {n} damaged"; }

        var groups = state.TaskForces.Where(t => t.SideId == me && t.Convoy == null && t.Ships.Count > 0 && Coop.Theaters.Foreign(state, t) == null).ToList(); var hulls = groups.SelectMany(t => t.Ships).ToList();
        var squadrons = state.Squadrons.Where(q => q.SideId == me && q.Airframes.Count > 0 && q.BaseId != null && state.Base(q.BaseId) != null && Coop.Theaters.ForeignBase(state, q.BaseId) == null).ToList();
        var batteries = addon.Batteries.Where(b => b.Side == me && b.BaseId != null && state.Base(b.BaseId) != null && Coop.Theaters.ForeignBase(state, b.BaseId) == null).ToList();
        int aboard = groups.Sum(t => Wing(t).Sum(x => x.Count)), ashore = squadrons.Sum(q => q.Airframes.Count);

        string hq = !string.IsNullOrWhiteSpace(side?.hq) ? side.hq.ToUpperInvariant() : "FLEET HEADQUARTERS", mine = Coop.Theaters.MineText(state);
        var paper = new Briefing { From = hq, To = mine != null ? mine.ToUpperInvariant() : "ALL COMMANDS", Info = !string.IsNullOrWhiteSpace(side?.command) ? side.command.ToUpperInvariant() : "FILE", Subject = "SITREP 002 - DISPOSITION OF OUR FORCES",
            DateTimeGroup = ContactBriefing.Dtg(state.Now), Closing = hq + " sends.", Department = OrderBriefing.SideNavy(state, me), At = state.Now };

        var sum = new List<string> { $"We have {Count(hulls.Count(h => !Boat(h)), "ship")}, {Count(hulls.Count(Boat), "submarine")} and {ashore + aboard} aircraft ({aboard} of them aboard ship)." };
        if (addon.OpeningEnded > 0 && Missiles.MissileWar.Hour(state) - addon.OpeningEnded < 1)
            foreach (var s in def.sides) if (addon.OpeningLosses.TryGetValue(s.id, out var lost)) sum.Add(state.IsPlayerSide(s.id) ? $"Lost in the first two days: {Plain(lost)}." : $"The enemy lost about {Unnamed(lost)}.");
        if (sum.Count > 1 && addon.OpeningAirLosses.TryGetValue(me, out var air) && air.Length > 0) sum.Add("Aircraft lost by airfield: " + air + ".");
        paper.Add("SUMMARY", sum);

        var hurt = groups.SelectMany(t => t.Ships.Where(h => h.Damage >= 0.05).Select(h => (Ship: h, Group: t))).OrderByDescending(x => x.Ship.Damage).ToList();
        string Where(TaskForce t) => t.PortId != null ? state.Base(t.PortId)?.name : "At sea";
        int heavy = hurt.Count(x => x.Ship.Damage >= 0.5);
        var damage = new List<string> { hurt.Count == 0 ? "No ship is damaged." : $"Damaged ships and submarines: {hurt.Count}, {heavy} of them heavily." };
        damage.AddRange(hurt.GroupBy(x => Where(x.Group)).OrderByDescending(g => g.Count()).Select(g =>
        {
            string Names(bool h) => string.Join(", ", g.Where(x => x.Ship.Damage >= 0.5 == h).Select(x => Plain(x.Ship.Name))); string much = Names(true), little = Names(false);
            return $"{g.Key}: " + string.Join("; ", new[] { much.Length > 0 ? "heavily, " + much : null, little.Length > 0 ? "lightly, " + little : null }.Where(x => x != null)) + ".";
        }));
        paper.Add("DAMAGE", damage);

        var atSea = groups.Where(t => t.PortId == null).ToList();
        paper.Add("SHIPS AT SEA", atSea.Where(t => !t.Ships.All(Boat)).OrderByDescending(t => Wing(t).Sum(x => x.Count)).ThenByDescending(t => t.Ships.Count).Select(t =>
            { var wing = Wing(t); return $"{t.Name}, {Sea(t)}: {Count(t.Ships.Count, "ship")}{Hurt(t)}." + (wing.Sum(x => x.Count) > 0 ? $" Aboard: {Planes(wing)}." : ""); }));
        paper.Add("SUBMARINES AT SEA", atSea.Where(t => t.Ships.All(Boat)).GroupBy(Sea).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}: " + string.Join(", ", g.SelectMany(t => t.Ships).Select(h => Plain(h.Name))) + "."));
        paper.Add("SHIPS IN PORT", groups.Where(t => t.PortId != null).GroupBy(t => t.PortId).OrderByDescending(g => g.Sum(t => t.Ships.Count)).Select(g =>
            { var h = g.SelectMany(t => t.Ships).ToList(); int subs = h.Count(Boat), n = h.Count(x => x.Damage >= 0.05); return $"{state.Base(g.Key)?.name}: " + string.Join(" and ", new[] { h.Count > subs ? Count(h.Count - subs, "ship") : null, subs > 0 ? Count(subs, "submarine") : null }.Where(x => x != null)) + (n > 0 ? $", {n} damaged" : "") + $" ({string.Join("; ", g.Select(t => t.Name).Take(3))}{(g.Count() > 3 ? $"; {g.Count() - 3} more" : "")})."; }));
        paper.Add("AIRCRAFT ASHORE", squadrons.GroupBy(q => q.BaseId).OrderByDescending(g => g.Sum(q => q.Airframes.Count)).Select(g => $"{state.Base(g.Key).name}: {Planes(g.SelectMany(q => q.Airframes).Select(a => (a.UnitIni, 1)))}."));
        if (batteries.Count > 0)
        {
            var no = batteries.Where(b => b.Destroyed).Select(b => state.Base(b.BaseId).name).Distinct().ToList();
            paper.Add("AIR DEFENCE", new[] { $"{batteries.Count} {(batteries.Count == 1 ? "battery" : "batteries")} at {Count(batteries.Select(b => b.BaseId).Distinct().Count(), "base")}." + (no.Count > 0 ? $" Knocked out for now: {batteries.Count(b => b.Destroyed)}, at {string.Join(", ", no)}." : " All are in action.") });
        }
        return paper;
    }

    /// <summary>No names of what the enemy lost: just how many.</summary>
    private static string Unnamed(string lost) { int a = lost.IndexOf(" (", StringComparison.Ordinal), b = lost.LastIndexOf(") and ", StringComparison.Ordinal); return a > 0 && b > a ? lost.Substring(0, a) + lost.Substring(b + 1) : lost; }
}

/// <summary>An order from the Admiralty comes after the report on the forces that are to carry it out.</summary>
[HarmonyLib.HarmonyPatch(typeof(CampaignUI), "ShowBriefing")]
internal static class ReportFirstPatch { private static bool Prefix() => !ForcesReport.Waiting(out _); }
