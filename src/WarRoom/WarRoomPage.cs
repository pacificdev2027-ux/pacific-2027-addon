using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.Sim.Events;
using DynamicCampaignMod.Core.State;
using Newtonsoft.Json.Linq;

namespace Pacific2027.WarRoom;

/// <summary>What the war room shows, read from the campaign: only what the player's own reports, intelligence book and war will chart show too.</summary>
internal sealed class WarRoomPage
{
    internal sealed class Report { public string Source, Chip, Words, Age, Text; public bool Warning; public char Grade; }

    public string Date, Side, Enemy, Day;
    public Paper OurPaper, TheirPaper;
    public List<Article> Ours = new List<Article>(), Theirs = new List<Article>();
    public List<Report> Intel = new List<Report>();
    public bool HasWill; public List<double> OurWill, TheirWill;

    /// <summary>The war in four figures, for the top of every page.</summary>
    internal static List<(string Head, string Figure, string More)> Figures(CampaignState s) => s.War == null ? new List<(string, string, string)>() : new List<(string, string, string)>
    {
        ("BATTLES", $"{s.War.Battles}", $"{s.War.Won} won, {s.War.Lost} lost"), ("STRIKES", $"{s.War.Strikes}", ""),
        ("OUR LOSSES", $"{s.War.OurLosses}", ""), ("ENEMY LOSSES", $"{s.War.TheirLosses}", "as far as we know"),
    };

    private static CampaignDefinition _of; private static Paper _ours, _theirs; private static string _forSide;

    /// <summary>Changes when the page would read differently.</summary>
    internal static string Key(CampaignState s) => $"{s.PlayerSideId}|{s.Now:yyyyMMddHH}|{s.Reports.Count}|{s.Reports.LastOrDefault()?.EngagementId}|{s.IntelReports?.Revision}|{Launchers(s).FirstOrDefault()?.At:yyyyMMddHHmm}|{s.Definition?.id}";

    internal static WarRoomPage Read(CampaignState s)
    {
        string us = s.PlayerSideId; var foe = s.Definition.sides.FirstOrDefault(x => x.id != us); var own = s.Definition.sides.FirstOrDefault(x => x.id == us);
        Papers(s.Definition, own, foe); var used = new HashSet<string>();
        var p = new WarRoomPage { Date = $"{s.Now:dddd d MMMM yyyy}", Side = own?.name ?? us, Enemy = foe?.name ?? "Enemy", OurPaper = _ours, TheirPaper = _theirs, Day = $"DAY {WarPapers.DayOfWar(s, s.Now)}" };
        var battles = Enumerable.Reverse(s.Reports).Where(r => r.PlayerSideId == us && r.Player != null).Take(8).Select(Facts);
        foreach (var f in battles.Concat(Launchers(s).Take(8)).OrderByDescending(f => f.At).Take(8))
        {
            var a = News.Write(f, _ours, true); a.Photo = Photo(f, _ours, true); p.Ours.Add(a);
            if (p.Theirs.Count < 5) { a = News.Write(f, _theirs, false); a.Photo = Photo(f, _theirs, false); p.Theirs.Add(a); }
        }
        if (s.IntelReports != null && s.IntelReports.Sides.TryGetValue(us, out var book))
            foreach (var r in Enumerable.Reverse(book.Reports).Take(16))
            {
                char grade = (char)('A' + Math.Max(0, Math.Min(5, (int)r.Reliability)));
                p.Intel.Add(new Report { Warning = r.Notice, Text = r.Text, Source = r.Source, Grade = grade, Chip = $"{grade}{r.Credibility}", Age = News.Ago(r.At, s.Now),
                    Words = $"{Word(IntelBoard.ReliabilityWords, r.Reliability)}, {Word(IntelBoard.CredibilityWords, r.Credibility - 1).ToLowerInvariant()}" });
            }
        if (foe != null && WarWill.On(s)) { p.HasWill = true; p.OurWill = WarWillView.Hourly(s, us); p.TheirWill = WarWillView.Hourly(s, foe.id); }
        return p;

        // One of the game's own news photos, by the campaign's list; none twice on a page.
        string Photo(BattleFacts f, Paper paper, bool ours)
        {
            var (group, mine) = News.Picture(f, paper, ours);
            var files = EventPictures.Files(s.Definition.eventBook, group, EventPictures.SideWord(s, ours == mine ? us : foe?.id));
            for (int i = 0; i < files.Count; i++) { string file = files[((f.Id & 0x7fffffff) + i) % files.Count]; if (used.Add(file)) return EventPictures.PathOf(s.Definition.eventBook, file); }
            return null;
        }
    }

    /// <summary>Our strikes on missile brigades, newest first: the campaign has no battle reports of them, the add-on keeps its own.</summary>
    private static IEnumerable<BattleFacts> Launchers(CampaignState s) =>
        Enumerable.Reverse(State.AddonState.For(s)?.Reports ?? new List<State.StrikeReport>()).Where(r => r.Launchers && r.Side == s.PlayerSideId)
            .Select(r => new BattleFacts { Id = r.StrikeId, At = s.Now.AddHours(r.Hour - Missiles.MissileWar.Hour(s)), Where = r.TargetName, StrikeOn = "launchers of " + r.TargetName, StrikeText = r.Summary, OurStrike = true });

    private static string Word(string[] of, int i) => of[Math.Max(0, Math.Min(of.Length - 1, i))];

    private static BattleFacts Facts(BattleReport r) => new BattleFacts
    {
        Id = r.EngagementId, At = r.At, Where = r.Where, Won = r.Outcome == "Victory", Lost = r.Outcome == "Defeat", Ours = Of(r.Player), Theirs = Of(r.Enemy),
        StrikeOn = r.IsStrike ? r.StrikeOn ?? r.Where : null, StrikeText = r.Strike, OurStrike = r.Striker == r.PlayerSideId,
    };

    private static Losses Of(SideResult s)
    {
        if (s == null) return new Losses();
        int boats = (s.LostKinds ?? "").Count(c => c == 'U');
        return new Losses { Submarines = boats, Ships = Math.Max(0, s.ShipsLost - boats), Aircraft = s.AircraftLost, Other = s.OthersLost, Names = s.Lost };
    }

    private static void Papers(CampaignDefinition d, SideDefinition own, SideDefinition foe)
    {
        if (ReferenceEquals(_of, d) && _forSide == own?.id) return;
        _of = d; _forSide = own?.id; JObject all = null;
        try { if (d.FilePath != null && File.Exists(d.FilePath)) all = JObject.Parse(File.ReadAllText(d.FilePath))["warRoom"] as JObject; }
        catch (Exception ex) { Plugin.Log.LogWarning("War room: the campaign's papers could not be read: " + ex.Message); }
        _ours = One(all, own, false); _theirs = One(all, foe, true);
    }

    private static Paper One(JObject all, SideDefinition side, bool foe)
    {
        var p = side != null && all?[side.id] is JObject o ? o.ToObject<Paper>() : new Paper { Name = foe ? "Enemy state media" : side?.newspaper ?? "The War Correspondent", Us = foe ? "Our forces" : "Allied forces", Them = "enemy forces" };
        p.Loyal = foe; // whoever you play, your own paper tells it straight
        return p;
    }
}
