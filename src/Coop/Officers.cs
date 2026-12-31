using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.Staff;
using Pacific2027.State;

namespace Pacific2027.Coop;

/// <summary>The commanders of the players in the running co-op game. Time stands still until everyone has a flaw.</summary>
internal static class Officers
{
    private static AddonState Addon(CampaignState s) => CoopGame.Playing && s != null && CommanderEffects.IsOurs(s.Definition?.id) && AddonState.TryGet(s, out var a) ? a : null;

    /// <summary>The strengths and flaws of the guests who play now.</summary>
    internal static IEnumerable<string> Traits(CampaignState s)
    {
        var a = Addon(s); if (a == null) return Enumerable.Empty<string>();
        return a.CoopSeats.Keys.Where(k => k != 0 && a.CoopOfficers.ContainsKey(k)).SelectMany(k => OfficerRules.Traits(a.CoopOfficers[k]));
    }

    internal static bool Missing(CampaignState s, int slot)
    {
        var a = Addon(s); if (a == null || !Settings.FlawRequired.Value || !a.CoopSeats.ContainsKey(slot)) return false;
        return slot == 0 ? s.Player != null && PlayerCommander.Flaw(Commanders.Book(s), s.Player) == null : !a.CoopOfficers.ContainsKey(slot);
    }

    /// <summary>The players who still have to pick.</summary>
    internal static List<int> Waiting(CampaignState s) => Addon(s) is AddonState a ? a.CoopSeats.Keys.Where(k => Missing(s, k)).OrderBy(k => k).ToList() : new List<int>();

    /// <summary>The player at this PC still has to pick.</summary>
    internal static bool Mine(CampaignState s) => CoopGame.Playing && CoopGame.Session.Now == CoopSession.Stage.Running && Missing(s, CoopGame.Session.Slot);

    private static HashSet<string> Taken(CampaignState s)
    {
        var taken = new HashSet<string>(CommanderEffects.StrengthIds(s).Concat(Traits(s))); if (s.Player?.Flaw != null) taken.Add(s.Player.Flaw);
        return taken;
    }

    private static Func<string, string, bool> Excludes(CampaignState s)
    {
        var book = Commanders.Book(s);
        return (x, y) => book.Trait(x)?.excludes?.Contains(y) == true || book.Trait(y)?.excludes?.Contains(x) == true;
    }

    /// <summary>The strengths this player can pick; none for the host, who has one from the career screen.</summary>
    internal static List<string> Strengths(CampaignState s) => CoopGame.AsGuest
        ? OfficerRules.Free(CommanderEffects.Strengths.Where(e => !e.Text.StartsWith("No add-on")).Select(e => e.Id), Taken(s), null, null) : new List<string>();

    internal static List<string> Flaws(CampaignState s, string strength) =>
        OfficerRules.Free(CommanderEffects.Flaws.Select(e => e.Id), Taken(s), CoopGame.AsGuest ? strength : s.Player?.Trait, Excludes(s));

    internal static void Take(CampaignState s, string strength, string flaw)
    {
        if (!Mine(s) || flaw == null || (CoopGame.AsGuest && strength == null)) { CoopGame.Say(CoopGame.AsGuest ? "Pick a strength and a flaw first." : "Pick a flaw first."); return; }
        if (!Flaws(s, strength).Contains(flaw) || (CoopGame.AsGuest && !Strengths(s).Contains(strength))) { CoopGame.Say("Another player has just taken that. Pick again."); return; }
        if (CoopGame.AsGuest) AddonState.For(s).CoopOfficers[CoopGame.Session.Slot] = OfficerRules.Write(strength, flaw); else s.Player.Flaw = flaw;
    }

    /// <summary>For the Staff window: the guests' commanders.</summary>
    internal static IEnumerable<string> Lines(CampaignState s)
    {
        var a = Addon(s); if (a == null) yield break;
        foreach (int slot in a.CoopSeats.Keys.Where(k => k != 0).OrderBy(k => k))
        {
            string who = CoopGame.Session.NameOf(slot).ToUpperInvariant();
            if (!a.CoopOfficers.TryGetValue(slot, out var officer)) { if (Missing(s, slot)) yield return who + "  has not picked yet"; continue; }
            foreach (var e in OfficerRules.Traits(officer).Select(t => CommanderEffects.Strengths.Concat(CommanderEffects.Flaws).FirstOrDefault(x => x.Id == t)).Where(e => e != null))
                yield return $"{who}, {e.Kind.ToUpperInvariant()}  {e.Name}: {e.Text}";
        }
    }
}
