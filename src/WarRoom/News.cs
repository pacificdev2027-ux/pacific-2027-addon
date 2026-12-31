using System;
using System.Collections.Generic;
using System.Linq;

namespace Pacific2027.WarRoom;

/// <summary>One side's paper: what it is called and how it speaks of the two sides ("warRoom" in campaign.json).</summary>
internal sealed class Paper
{
    public string Name = "The War Correspondent", Us = "Allied forces", Them = "enemy forces";
    /// <summary>State media: every battle is a success, own losses are left out.</summary>
    public bool Loyal;
}

internal sealed class Losses
{
    public int Ships, Submarines, Aircraft, Other;
    public List<string> Names = new List<string>();
    public bool None => Ships + Submarines + Aircraft + Other == 0;
}

/// <summary>What our side's report of a battle says. Nothing the player has not been told may go in here.</summary>
internal sealed class BattleFacts
{
    public int Id; public DateTime At; public string Where;
    public bool Won, Lost;
    public Losses Ours = new Losses(), Theirs = new Losses();
    /// <summary>For an air or missile strike: the base hit, the report's own line, and whether we were the ones striking.</summary>
    public string StrikeOn, StrikeText; public bool OurStrike;
}

internal sealed class Article { public DateTime At; public string Headline, Body, Photo; }

/// <summary>Turns battle reports into short newspaper articles. The same battle always gives the same words.</summary>
internal static class News
{
    internal static Article Write(BattleFacts f, Paper paper, bool ours)
    {
        string place = Place(f.Where);
        var a = new Article { At = f.At };
        if (f.StrikeOn != null) { Strike(a, f, paper, ours); return a; }
        if (paper.Loyal) { Loyal(a, f, paper, ours, place); return a; }
        var own = ours ? f.Ours : f.Theirs; var other = ours ? f.Theirs : f.Ours; bool won = ours ? f.Won : f.Lost, lost = ours ? f.Lost : f.Won;
        string took = Count(own), dealt = Count(other);
        if (other.None && own.None) { a.Headline = Pick(f.Id, "Inconclusive clash " + place, "Forces trade fire " + place); a.Body = $"{paper.Us} and {paper.Them} met {place}. Neither side is known to have lost anything."; return a; }
        if (lost && !own.None) a.Headline = Pick(f.Id, $"{Cap(took)} lost {place}", $"Heavy day {place}: {took} lost");
        else if (other.None) a.Headline = $"{Cap(took)} lost {place}";
        else if (own.None) a.Headline = Pick(f.Id, $"{paper.Us} destroy {dealt} {place}", $"{Cap(dealt)} destroyed {place}, no losses");
        else a.Headline = won ? $"{paper.Us} win {place}, at a cost" : $"Losses on both sides {place}";
        a.Body = (other.None ? $"{paper.Them} are not known to have lost anything" : $"{paper.Them} lost {dealt}{Names(other)}") + ". " +
                 (own.None ? $"{paper.Us} reported no losses" : $"{paper.Us} lost {took}{Names(own)}") + ".";
        a.Body = Cap(a.Body);
        return a;
    }

    /// <summary>What a story's photo shows: one of the campaign's picture groups, and whether it is of the paper's own side.</summary>
    internal static (string Group, bool Own) Picture(BattleFacts f, Paper paper, bool ours)
    {
        if (f.StrikeOn != null) return paper.Loyal && f.OurStrike == ours ? ("air", true) : ("fire and ruins", false);
        var own = ours ? f.Ours : f.Theirs; var other = ours ? f.Theirs : f.Ours;
        if (paper.Loyal) return (other.Aircraft > other.Ships + other.Submarines ? "air" : "navy", true);
        bool theirs = !other.None; var lost = theirs ? other : own;
        return (lost.Ships > 0 ? "navy" : lost.Submarines > 0 ? "submarine" : lost.Aircraft > 0 ? "air" : "navy", !theirs);
    }

    private static void Strike(Article a, BattleFacts f, Paper paper, bool ours)
    {
        bool byUs = f.OurStrike == ours;
        if (paper.Loyal)
        {
            a.Headline = byUs ? Pick(f.Id, $"Precision strike on {f.StrikeOn}", $"{f.StrikeOn} struck in just response") : Pick(f.Id, $"Reckless raid on {f.StrikeOn} condemned", $"Aggressor's missiles fall on {f.StrikeOn}");
            a.Body = byUs ? $"{paper.Us} carried out a planned strike. A spokesman said every objective had been met." : "A spokesman said the damage was slight and that those responsible would be held to account.";
            return;
        }
        a.Headline = byUs ? $"{paper.Us} strike {f.StrikeOn}" : $"{f.StrikeOn} hit from the air";
        string t = f.StrikeText ?? ""; int colon = t.IndexOf(": ", StringComparison.Ordinal);
        a.Body = Cap(colon >= 0 ? t.Substring(colon + 2) : t);
    }

    private static void Loyal(Article a, BattleFacts f, Paper paper, bool ours, string place)
    {
        var own = ours ? f.Ours : f.Theirs; var other = ours ? f.Theirs : f.Ours;
        if (!other.None)
        {
            a.Headline = Pick(f.Id, $"Decisive blow dealt {place}", $"Invaders routed {place}", $"Heroic victory {place}");
            a.Body = $"{paper.Us} destroyed {Count(other)} in a swift action. A spokesman praised the high morale of all crews." + (own.None ? "" : " No questions about losses were taken.");
        }
        else
        {
            a.Headline = Pick(f.Id, $"Provocation repelled {place}", $"Intruders driven off {place}", $"Vigilant forces hold firm {place}");
            a.Body = $"{paper.Us} expelled {paper.Them} from the area." + (own.None ? "" : " Rumours of losses were called malicious.");
        }
    }

    internal static string Count(Losses l)
    {
        var parts = new List<string>();
        void Add(int n, string one, string many) { if (n > 0) parts.Add(Number(n) + " " + (n == 1 ? one : many)); }
        Add(l.Ships, "warship", "warships"); Add(l.Submarines, "submarine", "submarines"); Add(l.Aircraft, "aircraft", "aircraft"); Add(l.Other, "other unit", "other units");
        return parts.Count == 0 ? "nothing" : parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[parts.Count - 1];
    }

    private static string Names(Losses l)
    {
        // "F-16CM block 50/52 (8th Air Wing (...))" and "FACG-61, Yoon Youngha Class": the part before the unit is enough.
        var groups = l.Names.Where(n => !string.IsNullOrEmpty(n) && !n.StartsWith("Unidentified", StringComparison.OrdinalIgnoreCase))
            .GroupBy(n => { int i = n.IndexOf(" (", StringComparison.Ordinal); return i > 0 ? n.Substring(0, i) : n; }).ToList();
        if (groups.Count == 0) return "";
        return " (" + string.Join("; ", groups.Take(3).Select(g => g.Count() > 1 ? $"{g.Count()} x {g.Key}" : g.Key)) + (groups.Count > 3 ? " and more" : "") + ")";
    }

    internal static string Place(string where)
    {
        if (string.IsNullOrEmpty(where)) return "at sea";
        return char.IsDigit(where[0]) ? where : "near " + where;
    }

    private static readonly string[] Small = { "no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" };
    private static string Number(int n) => n < Small.Length ? Small[n] : n.ToString();
    private static string Pick(int id, params string[] of) => of[(id & 0x7fffffff) % of.Length];
    internal static string Cap(string s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);

    internal static string Ago(DateTime at, DateTime now)
    {
        double h = (now - at).TotalHours;
        return h < 1 ? "within the hour" : h < 48 ? $"{(int)h} h ago" : $"{(int)(h / 24)} days ago";
    }
}
