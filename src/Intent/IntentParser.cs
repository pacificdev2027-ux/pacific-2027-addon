using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pacific2027.Intent;

/// <summary>What the staff understood from an order in plain words.</summary>
public sealed class ParsedIntent
{
    /// <summary>"place", "area" (a class of targets in a region) or "staff" (sea area, defence, supply, production); null if not understood.</summary>
    public string Kind;
    public string PlaceId, PlaceName, Aim;              // place
    public string TargetClass, Region, Means = "Both";  // area
    public string LauncherType;                         // area: launchers of one missile type ("DF-26")
    public int SalvoMin, SalvoMax;                      // area: a standing order, this many missiles per spotted brigade (0 = none)
    public string StaffAim, AreaId;                     // staff
    public string ScopeId;                              // patrols from every base: only those in this area
    public string Losses = "Moderate";
    public int Hours = 24;
    public string PatrolKinds;   // "cap,asw,search" for standing air patrols (null = all)
    public int RangeNm;          // how far out they patrol (0 = default)
    public bool InsideCover;     // searches stay inside our fighters' cover
    public string PreferAircraft; // "p-8", "f-35"... asked for by type
    public int AlertCount;        // alert orders: aircraft kept armed
    public int AswRangeNm;        // ASW only out to this (0 = the patrol range)
    public bool AswCoastalOnly;   // ASW only from bases on the coast
    public readonly List<string> Understood = new List<string>();
    public string Problem;
    public bool Ok => Kind != null && Problem == null;
}

/// <summary>
/// Reads an order written in plain words ("Strike the shore batteries in mainland China, missiles only, keep losses low,
/// within 48 hours"; "hunt submarines in the Taiwan Strait"; "keep Guam supplied") into the same intent the panel's
/// choices would make. Rule-based and offline: it looks for target types, places, regions, sea areas, means, loss
/// attitude and time. Game-independent, so it is tested offline; places are passed in as (id, name) pairs.
/// </summary>
public static class IntentParser
{
    /// <summary>The campaign's place names (set when a campaign is loaded).</summary>
    public static PlaceSet Places = PlaceSet.Pacific;
    private static (string Key, string[] Words)[] AreaWords => Places.Areas.Select(a => (a.Id, a.Words)).ToArray();
    private static (string Key, string[] Words)[] RegionWords => Places.Regions.Select(r => (r.Id, r.Words)).ToArray();
    /// <summary>The missile types the enemy's launchers fire, and their families ("DF-26" for DF-26B); set by the panel.</summary>
    public static string[] LauncherTypes = new string[0];

    /// <summary>The names an order may use for these missiles: each one, and its family without the last letter.</summary>
    public static string[] Families(IEnumerable<string> labels) =>
        labels.Where(l => !string.IsNullOrEmpty(l)).SelectMany(l => new[] { Regex.Replace(l, @"(?<=\d)[A-Za-z]$|-[A-Za-z]$", ""), l })
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToArray();

    private static string Bare(string name) => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]", "");

    /// <summary>Whether a missile belongs to the type an order names: DF-26 covers the DF-26B, but not a DF-260.</summary>
    public static bool OfType(string label, string type)
    {
        if (string.IsNullOrEmpty(type)) return true;
        string l = Bare(label ?? ""), t = Bare(type);
        return l.StartsWith(t, StringComparison.Ordinal) && (l.Length == t.Length || !char.IsDigit(l[t.Length]));
    }

    /// <summary>The longest launcher type the order names, however it is written ("DF26", "df-26s").</summary>
    private static string NamedLauncher(string t) => LauncherTypes.Where(x => Bare(x).Length >= 3)
        .Where(x => Regex.IsMatch(t, "(?<![a-z0-9])" + string.Join(@"[-\s]?", Bare(x).Select(c => c.ToString())) + @"('?s)?(?![a-z0-9])"))
        .OrderByDescending(x => Bare(x).Length).FirstOrDefault();

    private const string NotATime = @"(?!\d|\s*-?\s*(h|hr|hrs|hours?|d|days?|weeks?|min|mins|minutes?|nm|nmi|nautical|miles?|mi|km)\b)";
    private const string AtLeast = @"(?:at least|minimum(?: of)?|min(?: of)?|(?:no|not) (?:fewer|less) than)\s+(\d+)" + NotATime;
    private const string AtMost = @"(?:(?:no|not) more than|at most|up to|maximum(?: of)?|max(?: of)?)\s+(\d+)" + NotATime;
    private const string FromTo = @"(?:between\s+(\d+)\s+and\s+(\d+)|(\d+)\s*(?:-|to)\s*(\d+)(?=\s+missiles?\b))" + NotATime;

    /// <summary>How many missiles per target the order asks for ("at least 24 but no more than 48", "24 to 48 missiles").</summary>
    private static (int Min, int Max) Salvo(string t)
    {
        int N(System.Text.RegularExpressions.Group g) => g.Success && int.TryParse(g.Value, out int n) ? Math.Min(n, 500) : 0;
        int min = 0, max = 0;
        var both = Regex.Match(t, FromTo);
        if (both.Success) { min = N(both.Groups[1]) + N(both.Groups[3]); max = N(both.Groups[2]) + N(both.Groups[4]); }
        else
        {
            min = N(Regex.Match(t, AtLeast).Groups[1]);
            max = N(Regex.Match(t, AtMost).Groups[1]);
            if (min == 0 && max == 0) min = max = N(Regex.Match(t, @"(?<![-\d])\b(\d+)\s+missiles?\b").Groups[1]);
        }
        if (min == 0 && max == 0) return (0, 0);
        if (max == 0) max = 2 * min;
        if (min == 0) min = Math.Min(8, max);
        return (Math.Min(min, max), Math.Max(min, max));
    }

    /// <summary>A standing order against launchers: "fire on any DF-26 spotted with at least 24 missiles but no more than 48".</summary>
    private static bool ReadHunt(ParsedIntent p, string t, bool timeGiven)
    {
        string type = NamedLauncher(t);
        if (type == null && First(ClassWords, t) != "Launchers") return false;
        if (!Has(t, "fire", "shoot", "strike", "hit", "attack", "destroy", "hunt", "kill", "engage", "target", "take out", "launch ") || Has(t, "defend", "protect")) return false;
        var (min, max) = Salvo(t);
        bool standing = max > 0 || type != null && Has(t, " any ", "every", "whenever", "as soon as", "spotted", "on sight");
        if (!standing && type == null) return false; // the ordinary list of located launchers
        p.Kind = "area"; p.TargetClass = "Launchers"; p.Means = "Missiles"; p.LauncherType = type;
        p.Region = First(RegionWords, t) ?? "AnyInReach";
        string what = type == null ? "missile launchers" : type + " launchers";
        if (!standing) { p.Understood.Insert(0, $"strike the located {what} {RegionText(p.Region)}, missiles only"); return true; }
        if (max == 0) { min = 8; max = 24; }
        p.SalvoMin = min; p.SalvoMax = max;
        if (!timeGiven) p.Hours = 24 * 30;
        p.Understood.Insert(0, $"fire {(min == max ? min.ToString() : $"{min} to {max}")} missiles at each brigade of {what} we spot {RegionText(p.Region)}, holding fire if fewer than {min} can reach it in time"
                               + (timeGiven ? "" : ", until further orders (30 days)"));
        return true;
    }

    private static bool IsSea(string area) => Places.Area(area)?.Sea ?? true;

    private static readonly (string Class, string[] Words)[] ClassWords =
    {
        ("ShoreBatteries", new[] { "shore batter", "coastal batter", "anti-ship batter", "antiship batter", "coastal defen", "coastal missile", "shore missile", "anti-ship site" }),
        ("AirDefences", new[] { "air defen", "sam site", "sams", "sam batter", "air-defen", "anti-air", "hq-9", "s-400", "s-300", "radar" }),
        ("Launchers", new[] { "launcher", "missile brigade", " tel ", " tels ", "rocket force", "missile site" }),
        ("Shipping", new[] { "shipping", "ships in port", "ships in harbour", "ships in harbor", "fleet in port", "naval base", "harbour", "harbor", "port" }),
        ("Airfields", new[] { "airfield", "air base", "airbase", "runway", "aircraft on the ground", "air bases", "air fields" }),
    };

    private static readonly (string Aim, string[] Words)[] StaffWords =
    {
        ("HuntSubs", new[] { "hunt sub", "submarine", "subs", "asw", "anti-submarine" }),
        ("Intercept", new[] { "intercept", "invasion fleet", "amphibious", "landing force", "surface group", "invasion convoy" }),
        ("CloseArea", new[] { "close the", "close off", "blockade", "deny", "seal", "hold the strait", "keep the enemy out", "keep them out" }),
        ("Supply", new[] { "supplied", "supply", "resupply", "re-supply", "airlift", "convoy", "logistics", "stocked" }),
        ("Production", new[] { "production", "munitions", "build more missiles", "stockpile", "factories", "keep missiles coming", "interceptor stock" }),
        ("Protect", new[] { "defend", "protect", "cover the", "air cover", "guard", "hold the line" }),
    };

    private static readonly (string Aim, string[] Words)[] PlaceAimWords =
    {
        ("Suppress", new[] { "suppress", "sead", "air defen", "take down the defen" }),
        ("Shipping", new[] { "shipping", "ships", "harbour", "harbor", "port" }),
        ("Missiles", new[] { "missiles only", "missile strike only", "only missiles" }),
    };

    private const string KindWord = @"(?:cap|combat air patrols?|fighters?|asw|anti-?submarine|aew|awacs|early warning|recon\w*|search(?:es)?|maritime (?:search|patrol)s?|surveillance)";
    private const string NotKinds = @"\b(?:no|not|without|except(?: for)?|skip|but not)\s+(?:any\s+|the\s+)?" + KindWord + @"(?:\s*(?:,|,?\s*\b(?:and|or|nor)\b)\s*(?:no\s+)?" + KindWord + @")*(?:\s+(?:patrols?|flights?|aircraft))?";
    /// <summary>A part of an order that only names more (or fewer) stations: "and AEW", "no ASW", "recon patrols".</summary>
    private static bool OnlyKinds(string part) =>
        Regex.IsMatch(part.Trim().ToLowerInvariant(), @"^(?:(?:and|or|with|plus|also|but|only|just|constant|standing|a|an|no|not|without|any|patrols?|flights?|orbits?|" + KindWord + @")\b[\s,.]*)+$");

    private static IEnumerable<string> KindsIn(string t)
    {
        if (Has(t, " cap", "combat air", "fighter", "air cover", "air defen")) yield return "cap";
        if (Has(t, "asw", "anti-sub", "antisub", "submarine", " subs")) yield return "asw";
        if (Has(t, "search", "maritime patrol", "surveillance", "recon", "scout")) yield return "search";
        if (Regex.IsMatch(t, @"\b(e-?2d?|e-?7|aew|awacs|early warning|hawkeyes?|wedgetails?)\b")) yield return "aew";
    }

    /// <summary>Standing patrols from every air base under the commander, or from those in one area.</summary>
    private static ParsedIntent EveryBase(ParsedIntent p, string t, bool timeGiven, string scope)
    {
        p.Kind = "staff"; p.StaffAim = "AirPatrolsAll"; p.ScopeId = scope;
        ReadPatrol(p, t, timeGiven);
        bool asw = p.PatrolKinds == null || p.PatrolKinds.Contains("asw"), sea = asw || p.PatrolKinds.Contains("search");
        // Every base: ASW only where there is sea to search (bases on the coast), unless told otherwise.
        p.AswCoastalOnly = asw && (p.AswCoastalOnly || !Has(t, "inland", "all of them asw", "every base asw"));
        // Every base: searches and ASW stay under the base's own fighter screen unless a range says otherwise.
        if (p.RangeNm == 0 && sea) p.InsideCover = true;
        p.Understood.Insert(0, "standing air patrols from every air base under this command" + (scope != null ? " in " + AreaName(scope) : "") + " (" + KindsText(p.PatrolKinds) + PatrolDetails(p) + ")");
        return p;
    }

    /// <summary>Which stations (CAP / ASW / search), how far out, and for how long a standing patrol order runs.</summary>
    private static void ReadPatrol(ParsedIntent p, string t, bool timeGiven)
    {
        var kinds = new List<string>();
        // "no ASW or AEW", "without recon": those are left out.
        string said = Regex.Replace(t, NotKinds, " "), not = string.Join(" ", Regex.Matches(t, NotKinds).Cast<Match>().Select(x => x.Value));
        kinds.AddRange(KindsIn(said));
        if (kinds.Count == 0 && not.Length > 0) kinds.AddRange(new[] { "cap", "asw", "search", "aew" }.Except(KindsIn(" " + not + " ")));
        // "within a combat air patrol screen", "under the CAP": searches stay inside the fighters' screen.
        if (Regex.IsMatch(t, @"(within|inside|under|in)\s+(a|the|our|their)?\s*(combat air patrol|cap|fighter)\s*(screen|umbrella|cover|coverage)")) p.InsideCover = true;
        p.PatrolKinds = kinds.Count == 0 ? null : string.Join(",", kinds);
        int Nm(Match x) { int n = int.Parse(x.Groups["n"].Value); return x.Groups["u"].Value.StartsWith("k") ? (int)Math.Round(n / 1.852) : n; } // at sea "miles" are nautical
        const string unit = @"(?<n>\d+)\s*-?\s*(?<u>nm|nmi|nautical|miles?|mi|km|kilomet)";
        // A range said with ASW ("ASW within 50 nm of their shores") is the ASW stations' own; any other is the patrols'.
        var aswR = Regex.Match(t, @"\b(asw|anti-sub\w*|antisub\w*|submarine\w*)\b[^,.;]*?" + unit
                                  + @"\s*(of|off|from)\s+(their|its|the|our|each)?\s*(own\s+)?(shores?|coasts?|coastline|bases?|themselves|itself|fields?|airfields?|home)");
        if (aswR.Success) p.AswRangeNm = Nm(aswR);
        foreach (Match r in Regex.Matches(t, unit))
            if (!aswR.Success || r.Index != aswR.Groups["n"].Index) { p.RangeNm = Nm(r); break; }
        if (Has(t, "near water", "near the water", "near the sea", "by the sea", "on the coast", "coastal", "their shores", "its shores", "the shore", "shoreline", "if they're near", "if near"))
            p.AswCoastalOnly = true;
        if (!timeGiven && Has(t, "constant", "on alert", "continuous", "always", "standing", "around the clock", "24/7", "permanent", "until further"))
        { p.Hours = 24 * 30; p.Understood.Add("until further orders (30 days)"); }
    }

    /// <summary>An aircraft type the order names ("use P8s", "with the F-35s"), normalised to "p-8", "f-35"...</summary>
    private static string PreferredAircraft(string t)
    {
        var mm = Regex.Match(t, @"\b(p|f|e|mh|sh|kc|ea|fa|f/a|c)-?\s?(\d{1,3})([a-z])?s?\b");
        if (!mm.Success) return null;
        string kind = mm.Groups[1].Value.Replace("/", "");
        return $"{kind}-{mm.Groups[2].Value}";
    }

    private static string PatrolDetails(ParsedIntent p) =>
        ", half of each kind on station" + (p.InsideCover ? ", searches inside the fighter screen" : "") + (p.RangeNm > 0 ? $", out to {p.RangeNm} nm" : "") + (p.AswRangeNm > 0 ? $", ASW within {p.AswRangeNm} nm" : "")
        + (p.AswCoastalOnly ? ", ASW only from bases on the coast" : "");

    private static string KindsText(string kinds)
    {
        var w = (kinds ?? "cap,asw,search,aew").Split(',').Select(k => k == "cap" ? "CAP" : k == "asw" ? "ASW" : k == "aew" ? "AEW" : "search").ToList();
        return w.Count == 1 ? w[0] : string.Join(", ", w.Take(w.Count - 1)) + " and " + w.Last();
    }

    private static readonly string[] CoverWords = { "fighter cover", "fighter coverage", "fighter umbrella", "cap umbrella", "under cap", "inside cap", "within cap", "under the cap", "covered by fighters" };

    /// <summary>
    /// A multi-part order ("pull back all surface fleets to Jeju, all airbases on alert with constant CAP and recon, do not
    /// extend CAP or recon beyond fighter coverage"): split into parts at sentence breaks, semicolons and commas, each part
    /// read as its own intent. A part that only limits the others ("stay within fighter cover") applies to all of them.
    /// </summary>
    public static List<ParsedIntent> ParseMany(string text, IEnumerable<(string Id, string Name)> enemyPlaces,
        IEnumerable<(string Id, string Name)> ownPlaces = null, string hereId = null, string hereName = null)
    {
        var results = new List<ParsedIntent>();
        if (string.IsNullOrWhiteSpace(text)) { results.Add(Parse(text, enemyPlaces, ownPlaces, hereId, hereName)); return results; }
        var enemy = enemyPlaces.ToList();
        var own = (ownPlaces ?? Enumerable.Empty<(string, string)>()).ToList();
        // One standing patrol order for every base ("airbases run CAP and recon, and ASW within 50 nm of their shores") is one
        // sentence about one thing: read it whole rather than split at its commas.
        var whole = Parse(text, enemy, own, hereId, hereName);
        string lower = " " + text.ToLowerInvariant() + " ";
        if (whole.Ok && whole.StaffAim == "AirPatrolsAll" && !Has(lower, "pull ", "withdraw", "strike", "attack", "hunt ", "close the", "supply", "production", "defend ", "keep heavy", " ready"))
        { results.Add(whole); return results; }
        // "Defend Japan with CAP, AEW, no ASW": the later parts only say which patrols.
        var tail = Regex.Split(text, @"[;.,]\s+").Where(x => x.Trim().Length > 0).Skip(1).ToList();
        if (whole.Ok && tail.Count > 0 && (whole.StaffAim == "AirPatrolsAll" || whole.StaffAim == "AirPatrols") && tail.All(OnlyKinds))
        { results.Add(whole); return results; }
        // A standing order against launchers is one order too, unless a part of it is about something else.
        if (whole.Ok && whole.SalvoMax > 0
            && Regex.Split(lower, @"[;.,]\s+|\s+then\s+").Where(x => x.Trim().Length > 2)
                .All(x => ReadHunt(new ParsedIntent(), " " + x + " ", false) || Salvo(" " + x + " ").Max > 0 || !Parse(x, enemy, own, hereId, hereName).Ok && x.Trim().Split(' ').Length <= 4))
        { results.Add(whole); return results; }
        var parts = Regex.Split(text, @"(?:[;.]\s*|,\s+|\s+then\s+|\s+and also\s+)").Select(x => x.Trim()).Where(x => x.Length > 2).ToList();
        bool cover = false;
        foreach (var part in parts)
        {
            string t = " " + part.ToLowerInvariant() + " ";
            bool limitOnly = CoverWords.Any(w => t.Contains(w)) && (Has(t, "do not", "don't", "dont", "never", "no further", "not beyond", "beyond", "within", "inside", "stay", "keep"));
            if (limitOnly) { cover = true; if (!Has(t, " cap ", "patrol", "recon", "search", "asw") || Has(t, "beyond", "do not", "don't", "dont")) continue; }
            var p = Parse(part, enemy, own, hereId, hereName);
            results.Add(p);
        }
        if (results.Count == 0) results.Add(Parse(text, enemy, own, hereId, hereName));
        // Several patrol parts for the same place ("run constant CAP", "use P8 for ASW") become one standing patrol order.
        foreach (var g in results.Where(x => x.Ok && x.StaffAim == "AirPatrols").GroupBy(x => x.PlaceId).Where(g => g.Count() > 1).ToList())
        {
            var keep = g.First();
            var kinds = g.SelectMany(x => (x.PatrolKinds ?? "cap,asw,search,aew").Split(',')).Distinct().ToList();
            keep.PatrolKinds = string.Join(",", new[] { "cap", "asw", "search", "aew" }.Where(kinds.Contains));
            keep.PreferAircraft = g.Select(x => x.PreferAircraft).FirstOrDefault(x => x != null);
            keep.RangeNm = g.Max(x => x.RangeNm);
            keep.Hours = g.Max(x => x.Hours);
            keep.Understood[0] = $"standing air patrols ({KindsText(keep.PatrolKinds)}) from {keep.PlaceName}" + (keep.PreferAircraft != null ? $", {keep.PreferAircraft.ToUpperInvariant()}s first" : "");
            foreach (var x in g.Skip(1)) results.Remove(x);
        }
        if (cover)
            foreach (var p in results.Where(x => x.Kind == "staff" && (x.StaffAim == "AirPatrols" || x.StaffAim == "AirPatrolsAll")))
            { p.InsideCover = true; p.Understood.Add("searches stay inside fighter cover"); }
        return results;
    }

    public static ParsedIntent Parse(string text, IEnumerable<(string Id, string Name)> enemyPlaces,
        IEnumerable<(string Id, string Name)> ownPlaces = null, string hereId = null, string hereName = null)
    {
        var p = new ParsedIntent();
        if (string.IsNullOrWhiteSpace(text)) { p.Problem = "Type an order, e.g. \"strike the shore batteries in mainland China\"."; return p; }
        string t = " " + text.ToLowerInvariant().Replace('’', '\'') + " ";

        // Time allowed.
        var m = Regex.Match(t, @"(?<![a-z\d]|[a-z]-)(\d+)\s*-?\s*(h|hr|hrs|hour|hours|d|day|days|week|weeks)\b");
        if (m.Success)
        {
            int n = int.Parse(m.Groups[1].Value);
            string u = m.Groups[2].Value;
            p.Hours = u.StartsWith("w") ? n * 168 : u.StartsWith("d") ? n * 24 : n;
            p.Understood.Add($"within {p.Hours} h");
        }
        else if (t.Contains(" today") || t.Contains("tonight")) { p.Hours = 12; p.Understood.Add("within 12 h"); }
        else if (t.Contains("this week")) { p.Hours = 168; p.Understood.Add("within a week"); }
        p.Hours = Math.Max(6, Math.Min(24 * 30, p.Hours));

        // Loss attitude.
        if (Has(t, "whatever it takes", "at all costs", "regardless of losses", "aggressive", "press hard", "all out", "all-out", "maximum effort"))
        { p.Losses = "High"; p.Understood.Add("high losses acceptable"); }
        else if (Has(t, "minimi", "low losses", "losses low", "careful", "cautious", "conserve", "don't lose", "do not lose", "limit losses"))
        { p.Losses = "Low"; p.Understood.Add("losses kept low"); }

        // Means.
        if (Has(t, "missiles only", "only missiles", "missile only", "with missiles", "by missile", "missile strike")) p.Means = "Missiles";
        else if (Has(t, "air only", "aircraft only", "only aircraft", "air strikes only", "with aircraft", "by air")) p.Means = "Air";

        // -3. Fire at launchers of a type as they are spotted, with so many missiles.
        if (ReadHunt(p, t, m.Success)) return p;

        // -2. Air orders for this base or deck, in everyday words ("run constant CAP", "use P-8s for ASW", "keep heavy
        //     anti-ship ready"): the commander whose panel this is, unless another place or every base is named.
        string prefer = PreferredAircraft(t);
        bool alertWords = Has(t, " ready", "on alert", "alert ", "standby", "stand by", "armed", "on deck", "scramble");
        bool roleWords = Has(t, "anti-ship", "antiship", "anti ship", "asuw", "strike", "anti-air", "air defence", "air defense", "interceptor");
        bool hereAir = hereId != null && !Has(t, "every ", "all air", "all base", "each air", "theatre", "theater")
            && (ownPlaces == null || !ownPlaces.Any(x => x.Item1 != hereId && PlaceScore(t, x.Item2) > 0));
        if (hereAir && alertWords && roleWords && !Has(t, " cap ", " cap,", " cap."))
        {
            p.Kind = "staff"; p.StaffAim = "Alert"; p.PlaceId = hereId; p.PlaceName = hereName ?? "this base";
            p.PatrolKinds = Has(t, "anti-air", "air defence", "air defense", "interceptor") ? "aa" : "antiship";
            p.AlertCount = Has(t, "heavy", "large", "big", "full", "squadron") ? 8 : 4;
            p.PreferAircraft = prefer;
            if (!m.Success) p.Hours = 24 * 30;
            p.Understood.Insert(0, $"keep {p.AlertCount} aircraft armed on alert at {p.PlaceName} with {(p.PatrolKinds == "aa" ? "air-to-air" : "anti-ship")} loads" + (prefer != null ? $" ({prefer.ToUpperInvariant()} first)" : "") + ", until further orders");
            return p;
        }
        if (hereAir && (Regex.IsMatch(t, @"\b(cap|asw|recon|reconnaissance|search|patrols?|mpa|surveillance)\b") || prefer != null)
            && !Has(t, "hunt ", "close ", "blockade", "strike", "attack", "hit ", "destroy"))
        {
            p.Kind = "staff"; p.StaffAim = "AirPatrols"; p.PlaceId = hereId; p.PlaceName = hereName ?? "this base";
            p.AreaId = First(AreaWords, t);
            if (p.AreaId != null && !IsSea(p.AreaId)) p.AreaId = null;
            ReadPatrol(p, t, m.Success);
            if (p.PatrolKinds == null && prefer != null && Regex.IsMatch(prefer, @"^(p-8|p-3|p-1|mpa)$")) p.PatrolKinds = "asw";
            p.PreferAircraft = prefer;
            p.Understood.Insert(0, $"standing air patrols ({KindsText(p.PatrolKinds)}{(p.RangeNm > 0 ? $", out to {p.RangeNm} nm" : "")}) from {p.PlaceName}"
                + (p.AreaId != null ? $" over {AreaName(p.AreaId)}" : "") + (prefer != null ? $", {prefer.ToUpperInvariant()}s first" : ""));
            return p;
        }

        // -1. Pull groups back to one of our ports ("pull back all surface fleets to Jeju", "withdraw the submarines to Yokosuka").
        bool moveWords = Has(t, "pull back", "withdraw", "fall back", "retire to", "regroup at", "regroup in", "consolidate at", "return to port", "go back to", "pull out to", "pull everything back")
            || Regex.IsMatch(t, @"\b(pull|move|send|bring|sail|recall|redeploy|relocate|concentrate|gather|base)\b.*\b(fleets?|groups?|ships?|destroyers?|frigates?|surface|submarines?|subs|navy|forces)\b.*\b(to|at|in|into)\b");
        if (moveWords)
        {
            var port = (ownPlaces ?? Enumerable.Empty<(string, string)>()).Where(x => !string.IsNullOrEmpty(x.Item2))
                .Select(x => (Id: x.Item1, Name: x.Item2, Score: PlaceScore(t, x.Item2))).Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score).FirstOrDefault();
            if (port.Id != null)
            {
                p.Kind = "staff"; p.StaffAim = "Withdraw"; p.PlaceId = port.Id; p.PlaceName = port.Name;
                p.PatrolKinds = Has(t, "surface", "destroyer", "frigate", "warship") ? "surface" : Has(t, "submarine", " subs") ? "subs" : null;
                if (!m.Success) p.Hours = 24 * 30;
                p.Understood.Insert(0, $"pull {(p.PatrolKinds == "surface" ? "the surface groups" : p.PatrolKinds == "subs" ? "the submarines" : "the groups")} back to {port.Name}, and keep them there");
                return p;
            }
            p.Problem = "Pull back to where? Name one of our ports (e.g. \"pull back to Jeju\").";
            return p;
        }

        // 0. Standing air patrols from every air base under the commander
        // ("all air commanders run constant CAP and ASW within 180 mile range", "every airfield keep CAP up").
        bool patrolWords = Has(t, "standing patrol", "air patrol", "combat air patrol", " cap ", " cap,", " cap.", "asw", "anti-sub", "maritime patrol", "search patrol", "patrols", "keep fighters up", "fighter cover");
        bool allBases = Regex.IsMatch(t, @"\b(airbases|air bases|airfields|air fields|air stations|bases|fields)\b") && !Has(t, "strike", "attack", "hit ", "destroy", "suppress", "bomb")
            || Has(t, "all base", "every base", "on alert", "all airbases", "all air", "every air", "all our air", "all of our air", "all airfield", "every airfield", "all air base", "all airbase", "every base", "all bases",
                            "theater-wide", "theatre-wide", "theater wide", "theatre wide", "all fields", "each air", "all the air");
        if (patrolWords && allBases)
            return EveryBase(p, t, m.Success, First(AreaWords, t));

        // 0a. Standing air patrols from one of our places ("keep CAP and ASW patrols up from Kadena", "standing patrols here").
        if (Has(t, "standing patrol", "air patrol", "combat air patrol", "keep cap", "cap over", "cap up", "asw patrol", "maritime patrol", "search patrol", "keep fighters up", "patrols up", "patrols from"))
        {
            var mineA = (ownPlaces ?? Enumerable.Empty<(string, string)>()).Where(x => !string.IsNullOrEmpty(x.Item2))
                .Select(x => (Id: x.Item1, Name: x.Item2, Score: PlaceScore(t, x.Item2))).Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score).FirstOrDefault();
            if (mineA.Id != null || hereId != null)
            {
                p.Kind = "staff"; p.StaffAim = "AirPatrols"; p.PlaceId = mineA.Id ?? hereId; p.PlaceName = mineA.Name ?? hereName ?? "this base";
                p.AreaId = First(AreaWords, t);
                if (p.AreaId != null && !IsSea(p.AreaId)) p.AreaId = null;
                ReadPatrol(p, t, m.Success);
                p.Understood.Insert(0, $"standing air patrols ({KindsText(p.PatrolKinds)}{(p.RangeNm > 0 ? $", out to {p.RangeNm} nm" : "")}) from {p.PlaceName}" + (p.AreaId != null ? $" over {AreaName(p.AreaId)}" : ""));
                return p;
            }
        }

        // 0b. Patrols named for a place or an area ("defend Japan with CAP", "only CAP over Okinawa", "AEW and CAP at Kadena"):
        //     those patrols and nothing else, no ships and no other flights.
        bool fighters = Regex.IsMatch(t, @"\b(cap|combat air patrols?|fighters?|air cover|aew|awacs|early warning|hawkeyes?)\b");
        if ((fighters || Regex.IsMatch(t, @"\b(asw|recon\w*|air patrols?|surveillance)\b"))
            && !Has(t, "strike", "attack", "hit ", "destroy", "bomb", "suppress", "hunt ", "close ", "blockade", "intercept", "suppl", "stock", "escort", "production"))
        {
            var from = (ownPlaces ?? Enumerable.Empty<(string, string)>()).Where(x => !string.IsNullOrEmpty(x.Item2))
                .Select(x => (Id: x.Item1, Name: x.Item2, Score: PlaceScore(t, x.Item2))).Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score).FirstOrDefault();
            string over = First(AreaWords, t); bool land = over != null && !IsSea(over);
            if (from.Id != null)
            {
                p.Kind = "staff"; p.StaffAim = "AirPatrols"; p.PlaceId = from.Id; p.PlaceName = from.Name; p.AreaId = land ? null : over;
                ReadPatrol(p, t, m.Success);
                p.Understood.Insert(0, $"standing air patrols ({KindsText(p.PatrolKinds)}{(p.RangeNm > 0 ? $", out to {p.RangeNm} nm" : "")}) from {p.PlaceName}" + (p.AreaId != null ? $" over {AreaName(p.AreaId)}" : ""));
                return p;
            }
            if (land || over != null && fighters) return EveryBase(p, t, m.Success, over);
            if (fighters) { p.Problem = $"Patrols where? Name one of our air bases, an area ({Places.Examples(seaOnly: false)}), or say \"all air bases\"."; return p; }
        }

        // 0. Defend one of our own places ("defend White Beach", "defend this base", "protect here").
        if (Has(t, "defend", "protect", "guard", "secure", "hold "))
        {
            var mine = (ownPlaces ?? Enumerable.Empty<(string, string)>()).Where(x => !string.IsNullOrEmpty(x.Item2))
                .Select(x => (Id: x.Item1, Name: x.Item2, Score: PlaceScore(t, x.Item2))).Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score).FirstOrDefault();
            bool here = Has(t, "this base", "the base", " here", "our base", "this airfield", "this port", "this field");
            if (mine.Id != null || (here && hereId != null))
            {
                p.Kind = "staff"; p.StaffAim = "ProtectBase";
                p.PlaceId = mine.Id ?? hereId; p.PlaceName = mine.Name ?? hereName ?? "this base";
                p.Understood.Insert(0, $"defend {p.PlaceName}");
                return p;
            }
        }

        // 1. Staff tasks (naval / defence / supply / production).
        string staff = First(StaffWords, t);
        string area = First(AreaWords, t);
        bool strikeWords = Has(t, "strike", "hit", "attack", "destroy", "bomb", "take out", "knock out", "suppress", "silence", "neutrali");
        if (staff != null && !(strikeWords && staff == "Protect"))
        {
            if (staff == "HuntSubs" && strikeWords && !Has(t, "hunt", "asw", "anti-sub")) { /* "strike submarine pens" is a strike */ }
            else
            {
                p.Kind = "staff"; p.StaffAim = staff; p.AreaId = area;
                bool sea = staff == "HuntSubs" || staff == "Intercept" || staff == "CloseArea";
                if (sea && (area == null || !IsSea(area))) { p.Problem = $"Which sea area? e.g. {Places.Examples(seaOnly: true)}."; return p; }
                if (staff == "Protect" && area == null) { p.Problem = $"Which area? e.g. {Places.Examples(seaOnly: false)}."; return p; }
                if (staff == "CloseArea") { p.Understood.Insert(0, $"close {AreaName(area)} to the enemy"); return p; }
                p.Understood.Insert(0, StaffText(staff) + (area != null ? (staff == "Protect" || staff == "Supply" ? " " : " in ") + AreaName(area) : staff == "Supply" ? " everywhere" : ""));
                return p;
            }
        }

        // 2. A named place ("strike Andersen", "hit Shanghai's port").
        var places = enemyPlaces?.ToList() ?? new List<(string, string)>();
        var place = places.Where(x => !string.IsNullOrEmpty(x.Name))
            .Select(x => (x.Id, x.Name, Score: PlaceScore(t, x.Name)))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).FirstOrDefault();
        string cls = First(ClassWords, t);
        string region = First(RegionWords, t);
        bool plural = Has(t, "all ", "every", "batteries", "sites", "airfields", "air bases", "airbases", "ports", "launchers", "defences", "defenses");
        if (place.Id != null && !(plural && region != null))
        {
            p.Kind = "place"; p.PlaceId = place.Id; p.PlaceName = place.Name;
            p.Aim = First(PlaceAimWords, t) ?? (p.Means == "Missiles" ? "Missiles" : "Strike");
            p.Understood.Insert(0, $"{PlaceAimText(p.Aim)} at {place.Name}");
            return p;
        }

        // 3. A class of targets in a region.
        if (cls != null || (strikeWords && region != null))
        {
            p.Kind = "area"; p.TargetClass = cls ?? "Airfields"; p.Region = region ?? "AnyInReach";
            if (cls == null) p.Understood.Add("(no target type named: airfields assumed)");
            if (p.TargetClass == "Launchers") p.Means = "Missiles";
            p.Understood.Insert(0, $"strike {ClassText(p.TargetClass)} {RegionText(p.Region)}"
                                   + (p.Means == "Missiles" ? ", missiles only" : p.Means == "Air" ? ", air strikes only" : ", missiles and air"));
            return p;
        }

        p.Problem = "I could not tell what to do. Name a target type (shore batteries, air defences, airfields, ports, launchers) and a region, a place, or a task (hunt submarines, close a strait, defend, keep supplied, production).";
        return p;
    }

    public static string Readback(ParsedIntent p) =>
        p.Ok ? "Understood: " + string.Join(", ", p.Understood.Concat(new[] { $"{p.Losses.ToLowerInvariant()} losses acceptable" }.Where(x => p.SalvoMax == 0 && !p.Understood.Any(u => u.Contains("losses"))))) + "." : p.Problem;

    private static bool Has(string t, params string[] words) => words.Any(w => t.Contains(w));

    private static string First((string Key, string[] Words)[] table, string t)
    {
        // Earliest mention wins, longer phrases first at the same position (so "taiwan strait" beats "taiwan").
        (string Key, int At, int Len) best = (null, int.MaxValue, 0);
        foreach (var (key, words) in table)
            foreach (var w in words)
            {
                int at = t.IndexOf(w, StringComparison.Ordinal);
                if (at >= 0 && (at < best.At || at == best.At && w.Length > best.Len)) best = (key, at, w.Length);
            }
        return best.Key;
    }

    private static int PlaceScore(string t, string name)
    {
        string n = name.ToLowerInvariant();
        int paren = n.IndexOf(" (", StringComparison.Ordinal);
        if (paren > 0) n = n.Substring(0, paren);
        if (n.Length < 4) return 0;
        if (Regex.IsMatch(t, @"\b" + Regex.Escape(n) + @"\b")) return n.Length;
        var first = n.Split(' ')[0];
        if (first.Length >= 5 && Regex.IsMatch(t, @"\b" + Regex.Escape(first) + @"\b")) return first.Length - 1;
        // A typo of one letter in a name of five or more ("Busam" for Busan) still counts, a little lower.
        if (first.Length >= 5)
            foreach (Match w in Regex.Matches(t, @"[a-z\-']{5,}"))
                if (w.Value.Length == first.Length && w.Value.Where((c, k) => c != first[k]).Count() == 1) return first.Length - 2;
        return 0;
    }

    private static string AreaName(string id) => Places.Area(id)?.Phrase ?? id.Replace('_', ' ');
    private static string StaffText(string aim) => aim == "HuntSubs" ? "hunt submarines" : aim == "Intercept" ? "intercept enemy surface and amphibious groups"
        : aim == "CloseArea" ? "close to the enemy:" : aim == "Protect" ? "defend" : aim == "Supply" ? "keep supplied:" : "keep munitions production up";
    private static string PlaceAimText(string aim) => aim == "Suppress" ? "suppress the air defences, then strike" : aim == "Shipping" ? "hit the shipping" : aim == "Missiles" ? "missile strike" : "strike";
    private static string ClassText(string c) => c == "ShoreBatteries" ? "the shore batteries" : c == "AirDefences" ? "the air defences" : c == "Launchers" ? "the located missile launchers"
        : c == "Shipping" ? "the ports and shipping" : "the airfields";
    private static string RegionText(string r) => Places.Region(r)?.Phrase ?? "anywhere in reach";
}
