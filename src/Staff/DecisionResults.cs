using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim.Events;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// A decision paper prints what an answer may bring ("1 in 2 chance: ..."), but which way it went was only a quiet line in the
/// message log. The answer now opens a window with everything the campaign reports about it.
/// </summary>
[HarmonyPatch(typeof(CampaignEvents), nameof(CampaignEvents.Answer))]
internal static class DecisionResults
{
    internal sealed class Before { public SideMessage Last; public EventFired Fired; }

    static void Prefix(CampaignEvents __instance, int id, out Before __state)
    {
        __state = null;
        if (!Settings.DecisionResults.Value) return;
        var fired = __instance.Events.Pending.FirstOrDefault(f => f.Id == id && !f.Story && !f.Test);
        if (fired != null) __state = new Before { Last = __instance.State.Messages.LastOrDefault(), Fired = fired };
    }

    static void Postfix(CampaignEvents __instance, string __result, Before __state)
    {
        if (__state == null || __result != null) return;
        try
        {
            var state = __instance.State;
            var news = new List<string>();
            for (int i = state.Messages.Count - 1; i >= 0 && !ReferenceEquals(state.Messages[i], __state.Last); i--)
                if (state.IsPlayerSide(state.Messages[i].SideId) && !string.IsNullOrWhiteSpace(state.Messages[i].Text)) news.Add(state.Messages[i].Text);
            if (news.Count == 0) return;
            // the last message is the answer itself, with what the staff notes on it: it comes first, then the effects in their order
            var lines = new List<string> { news[0] };
            lines.AddRange(news.Skip(1).Reverse());
            if (lines.Count == 1 && __state.Fired.Rolls.Count > 0 && !Noted(__instance, __state.Fired, lines[0])) lines.Add("There is no news of it yet.");
            Missiles.ShipHitPopup.Show("Your decision", string.Join("\n", lines), null, __state.Fired.Place, results: true);
        }
        catch (Exception e) { Plugin.Log.LogWarning("Decision result: " + e.Message); }
    }

    /// <summary>True when the message says more than the title and the answer.</summary>
    private static bool Noted(CampaignEvents events, EventFired fired, string text)
    {
        var e = events.EventOf(fired);
        if (e == null || fired.Choice < 0 || fired.Choice >= e.choices.Count) return true;
        string bare = CampaignEvents.Fill(e.title, fired.Values) + ": " + CampaignEvents.Fill(e.choices[fired.Choice].text, fired.Values) + ".";
        return text.Trim().Length > bare.Trim().Length;
    }
}
