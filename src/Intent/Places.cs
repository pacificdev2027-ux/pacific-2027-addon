using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Pacific2027.Intent;

/// <summary>A named sea or land area orders can be given for. Corners are [lat, lon].</summary>
public sealed class PlaceArea
{
    [JsonProperty("id")] public string Id;
    [JsonProperty("name")] public string Name;
    /// <summary>The name inside a sentence ("the Taiwan Strait").</summary>
    [JsonProperty("phrase")] public string Phrase;
    [JsonProperty("sea")] public bool Sea;
    /// <summary>Lower-case words that mean this area in a typed order.</summary>
    [JsonProperty("words")] public string[] Words;
    [JsonProperty("corners")] public double[][] Corners;
    /// <summary>A country: only what lies inside the corners belongs to it, not what is merely near (Busan is not in Japan).</summary>
    [JsonProperty("exact")] public bool Exact;
}

/// <summary>A region whose bases can be struck as a class ("shore batteries in mainland China").</summary>
public sealed class PlaceRegion
{
    [JsonProperty("id")] public string Id;
    [JsonProperty("name")] public string Name;
    [JsonProperty("phrase")] public string Phrase;
    [JsonProperty("words")] public string[] Words;
    /// <summary>Which bases belong to it: every test given must pass, and none given means every base.</summary>
    [JsonProperty("nations")] public string[] Nations;
    [JsonProperty("bases")] public string[] Bases;
    [JsonProperty("notBases")] public string[] NotBases;
    [JsonProperty("near")] public double[] Near;
    [JsonProperty("withinNm")] public double WithinNm;
}

/// <summary>
/// The place names the staff understands in one campaign. In order: the campaign folder's own places.json; the built-in
/// Pacific names for a campaign on the Pacific sea regions; otherwise names made from the campaign's sea regions and nations.
/// </summary>
public sealed class PlaceSet
{
    [JsonProperty("areas")] public List<PlaceArea> Areas = new List<PlaceArea>();
    [JsonProperty("regions")] public List<PlaceRegion> Regions = new List<PlaceRegion>();

    public const string Anywhere = "AnyInReach";

    public PlaceRegion Region(string id) => Regions.FirstOrDefault(r => r.Id == id);
    public PlaceArea Area(string id) => Areas.FirstOrDefault(a => a.Id == id);

    /// <summary>Up to four names for "Which area? e.g. ..." questions.</summary>
    public string Examples(bool seaOnly)
    {
        var pick = Areas.Where(a => a.Sea == seaOnly).ToList();
        if (pick.Count == 0) pick = Areas;
        return string.Join(", ", pick.OrderBy(a => a.Exact ? 0 : 1).Take(6).Select(a => a.Phrase));
    }

    /// <summary>Reads a places.json; throws InvalidDataException with the reason when it cannot be used.</summary>
    public static PlaceSet Parse(string json)
    {
        var set = JsonConvert.DeserializeObject<PlaceSet>(json) ?? throw new InvalidDataException("places.json is empty");
        set.Areas = set.Areas ?? new List<PlaceArea>();
        set.Regions = set.Regions ?? new List<PlaceRegion>();
        foreach (var a in set.Areas)
        {
            if (string.IsNullOrEmpty(a.Id) || string.IsNullOrEmpty(a.Name)) throw new InvalidDataException("places.json: an area has no id or name");
            if (a.Corners == null || a.Corners.Length < 3 || a.Corners.Any(c => c == null || c.Length != 2)) throw new InvalidDataException($"places.json: area {a.Id} needs three or more [lat, lon] corners");
        }
        if (set.Regions.Any(r => string.IsNullOrEmpty(r.Id) || string.IsNullOrEmpty(r.Name))) throw new InvalidDataException("places.json: a region has no id or name");
        var twice = set.Areas.Select(a => a.Id).Concat(set.Regions.Select(r => "region " + r.Id)).GroupBy(x => x).FirstOrDefault(g => g.Count() > 1);
        if (twice != null) throw new InvalidDataException($"places.json: {twice.Key} is there twice");
        return set.Finish();
    }

    /// <summary>Names from the campaign's own sea regions (id, name, polygons) and the nations that hold bases.</summary>
    public static PlaceSet Derive(IEnumerable<(string Id, string Name, List<List<double[]>> Polygons)> seas, IEnumerable<string> nations)
    {
        var set = new PlaceSet();
        foreach (var (id, name, polygons) in seas)
        {
            var points = (polygons ?? new List<List<double[]>>()).SelectMany(p => p).Where(c => c != null && c.Length >= 2).ToList();
            var hull = Hull(points);
            if (hull.Length >= 3) set.Areas.Add(new PlaceArea { Id = id, Name = name, Sea = true, Corners = hull });
        }
        foreach (var n in nations.Where(x => !string.IsNullOrEmpty(x)).Distinct())
        {
            string name = NationNames.TryGetValue(n, out var known) ? known.Name : n.Replace('_', ' ');
            var words = known.Words ?? new[] { name.ToLowerInvariant() };
            set.Regions.Add(new PlaceRegion { Id = "Nation:" + n, Name = name, Phrase = "in " + name, Words = words, Nations = new[] { n } });
        }
        return set.Finish();
    }

    // Short names are given with spaces around them, so "us" is not found inside "Russia".
    private static readonly Dictionary<string, (string Name, string[] Words)> NationNames = new Dictionary<string, (string, string[])>
    {
        ["US"] = ("the United States", new[] { " us ", "united states", "american" }),
        ["UK"] = ("the United Kingdom", new[] { " uk ", "united kingdom", "britain", "british" }),
        ["Soviet"] = ("Russia", new[] { "russia", "soviet", "ussr" }),
        ["RoC"] = ("Taiwan", new[] { "taiwan" }),
    };

    private PlaceSet Finish()
    {
        foreach (var a in Areas)
        {
            a.Phrase = a.Phrase ?? "the " + a.Name;
            if (a.Words == null || a.Words.Length == 0) a.Words = NameWords(a.Name);
        }
        foreach (var r in Regions)
        {
            r.Phrase = r.Phrase ?? "in " + r.Name;
            if (r.Words == null || r.Words.Length == 0) r.Words = new[] { r.Name.ToLowerInvariant() };
        }
        if (Region(Anywhere) == null)
            Regions.Add(new PlaceRegion { Id = Anywhere, Name = "Anywhere in reach", Phrase = "anywhere in reach", Words = new[] { "anywhere", "everywhere", "all in reach", "wherever" } });
        return this;
    }

    /// <summary>"Norwegian and Barents Seas" is found by its whole name, and by "norwegian sea" and "barents sea".</summary>
    private static string[] NameWords(string name)
    {
        string n = name.ToLowerInvariant();
        var words = new List<string> { n };
        if (n.Contains(" and "))
        {
            var parts = n.Split(new[] { " and " }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var (part, k) in parts.Select((x, k) => (x.Trim(), k)))
            {
                if (part.EndsWith(" seas")) words.Add(part.Substring(0, part.Length - 1));
                else if (part.Contains(" ")) words.Add(part);
                else if (n.EndsWith(" seas") && k < parts.Length - 1) words.Add(part + " sea");
            }
        }
        return words.Distinct().ToArray();
    }

    /// <summary>The convex outline round a region's polygons.</summary>
    private static double[][] Hull(List<double[]> points)
    {
        var p = points.Select(c => (Lat: c[0], Lon: c[1])).Distinct().OrderBy(c => c.Lon).ThenBy(c => c.Lat).ToList();
        if (p.Count < 3) return new double[0][];
        double Turn((double Lat, double Lon) o, (double Lat, double Lon) a, (double Lat, double Lon) b) =>
            (a.Lon - o.Lon) * (b.Lat - o.Lat) - (a.Lat - o.Lat) * (b.Lon - o.Lon);
        List<(double Lat, double Lon)> Half(IEnumerable<(double Lat, double Lon)> run)
        {
            var h = new List<(double Lat, double Lon)>();
            foreach (var c in run)
            {
                while (h.Count >= 2 && Turn(h[h.Count - 2], h[h.Count - 1], c) <= 0) h.RemoveAt(h.Count - 1);
                h.Add(c);
            }
            h.RemoveAt(h.Count - 1);
            return h;
        }
        return Half(p).Concat(Half(Enumerable.Reverse(p))).Select(c => new[] { c.Lat, c.Lon }).ToArray();
    }

    private static PlaceArea A(string id, string name, string phrase, bool sea, string[] words, params double[] c) => new PlaceArea
    {
        Id = id, Name = name, Phrase = phrase, Sea = sea, Words = words,
        Corners = Enumerable.Range(0, c.Length / 2).Select(k => new[] { c[2 * k], c[2 * k + 1] }).ToArray(),
    };

    private static PlaceArea Country(string id, string name, string phrase, string[] words, params double[] c) { var a = A(id, name, phrase, false, words, c); a.Exact = true; return a; }

    /// <summary>The western Pacific: Pacific 2027 and any campaign on the Pacific sea regions without a places.json.</summary>
    public static readonly PlaceSet Pacific = MakePacific();

    private static PlaceSet MakePacific()
    {
        var islands = new[] { "taiping", "woody_island", "fiery_cross", "subi_reef", "mischief_reef", "pratas", "kinmen", "matsu" };
        var set = new PlaceSet();
        set.Areas.AddRange(new[]
        {
            A("taiwan_strait", "Taiwan Strait", "the Taiwan Strait", true, new[] { "taiwan strait", "the strait", "formosa strait" }, 26.3, 119.6, 25.4, 121.6, 22.3, 120.6, 22.6, 117.6, 24.4, 117.9),
            A("bashi_channel", "Bashi Channel and Luzon Strait", "the Bashi Channel", true, new[] { "bashi", "luzon strait" }, 22.4, 119.8, 22.4, 122.6, 19.0, 122.6, 19.0, 119.8),
            A("miyako_strait", "Miyako Strait", "the Miyako Strait", true, new[] { "miyako" }, 26.4, 124.6, 26.4, 127.0, 24.2, 127.0, 24.2, 124.6),
            A("yonaguni_gap", "Yonaguni gap (east of Taiwan)", "the Yonaguni gap", true, new[] { "yonaguni", "east of taiwan" }, 25.4, 121.8, 25.4, 124.2, 23.0, 124.2, 23.0, 121.8),
            A("east_china_sea", "East China Sea", "the East China Sea", true, new[] { "east china sea" }, 32.5, 122.5, 31.0, 128.5, 26.6, 127.5, 26.6, 120.8, 29.5, 122.0),
            A("philippine_sea", "Philippine Sea (west)", "the Philippine Sea", true, new[] { "philippine sea" }, 27.0, 125.0, 27.0, 135.0, 15.0, 135.0, 15.0, 124.0),
            A("korea_strait", "Korea (Tsushima) Strait", "the Korea Strait", true, new[] { "korea strait", "tsushima" }, 35.6, 128.4, 35.0, 130.6, 33.2, 130.0, 33.6, 127.8),
            A("yellow_sea", "Yellow Sea", "the Yellow Sea", true, new[] { "yellow sea" }, 39.0, 122.0, 38.0, 126.0, 34.0, 126.2, 33.0, 122.5, 36.0, 120.5),
            A("sea_of_japan", "Sea of Japan", "the Sea of Japan", true, new[] { "sea of japan", "east sea" }, 43.0, 132.0, 43.0, 140.0, 36.0, 136.0, 35.5, 130.0, 39.5, 128.5),
            A("south_china_sea", "South China Sea (north)", "the South China Sea", true, new[] { "south china sea" }, 22.0, 113.0, 22.0, 120.0, 14.0, 120.0, 14.0, 112.0),
            A("taiwan", "Taiwan", "Taiwan", false, new[] { "taiwan" }, 25.6, 120.8, 25.3, 122.2, 21.8, 121.0, 22.5, 119.9, 24.5, 119.9),
            A("ryukyus", "Ryukyus and Sakishima", "the Ryukyus", false, new[] { "ryukyu", "okinawa", "sakishima", "ishigaki" }, 28.6, 128.8, 27.0, 129.8, 24.0, 125.6, 23.9, 122.6, 25.0, 122.6),
            A("korea", "South Korea", "South Korea", false, new[] { "south korea", "korea" }, 38.6, 125.6, 38.6, 129.6, 34.4, 129.6, 34.2, 125.6),
            A("kyushu", "Kyushu and western Japan", "Kyushu", false, new[] { "kyushu", "western japan", "sasebo" }, 35.8, 129.4, 35.8, 133.5, 30.8, 132.2, 30.8, 129.4),
            A("luzon", "Northern Luzon and Batanes", "northern Luzon", false, new[] { "luzon", "batanes" }, 21.2, 119.8, 21.2, 122.6, 15.5, 122.6, 15.5, 119.6),
            A("guam", "Guam and the Marianas", "Guam", false, new[] { "guam", "marianas", "andersen", "apra" }, 16.0, 143.8, 16.0, 146.8, 12.6, 146.8, 12.6, 143.8),
            A("hokkaido", "Hokkaido", "Hokkaido", false, new[] { "hokkaido" }, 45.6, 139.4, 45.6, 146.0, 41.2, 146.0, 41.2, 139.4),
            // Whole countries, after their parts: a point belongs to the first area it lies in.
            Country("japan", "Japan", "Japan", new[] { "japan" }, 23.5, 122.6, 25.5, 122.6, 28.5, 127.5, 32.5, 127.8, 34.0, 128.7, 34.9, 129.2, 35.3, 131.0, 37.9, 136.5, 41.5, 138.8, 45.8, 140.5, 45.8, 142.5,
                44.5, 145.4, 43.2, 146.2, 41.5, 143.8, 35.0, 141.5, 32.5, 141.0, 30.5, 132.5, 26.5, 129.0, 24.0, 125.6),
            Country("philippines", "Philippines", "the Philippines", new[] { "philippines", "the filipino" }, 21.4, 119.8, 21.4, 122.6, 13.0, 126.0, 5.0, 127.0, 5.0, 121.0, 7.5, 116.5, 12.5, 118.8, 15.0, 119.3),
            Country("australia", "Australia and Papua New Guinea", "Australia and Papua New Guinea", new[] { "australia", "papua", "new guinea" }, -1.0, 141.0, -1.0, 151.0, -20.0, 155.0, -39.0, 151.0, -39.0, 114.0, -20.0, 112.0, -10.0, 128.0),
            Country("hawaii", "Hawaii", "Hawaii", new[] { "hawaii" }, 23.0, -161.0, 23.0, -154.0, 18.0, -154.0, 18.0, -161.0),
        });
        set.Regions.AddRange(new[]
        {
            new PlaceRegion { Id = "MainlandChina", Name = "Mainland China", Phrase = "in mainland China", Words = new[] { "mainland china", "mainland", "china", "chinese mainland", "prc" }, Nations = new[] { "China" }, NotBases = islands },
            new PlaceRegion { Id = "StraitCoast", Name = "Taiwan Strait coast", Phrase = "on the Taiwan Strait coast", Words = new[] { "strait coast", "coast of the strait", "fujian", "opposite taiwan", "across the strait", "taiwan strait coast" }, Nations = new[] { "China" }, NotBases = islands, Near = new[] { 24.0, 120.9 }, WithinNm = 350 },
            new PlaceRegion { Id = "NorthKorea", Name = "North Korea", Phrase = "in North Korea", Words = new[] { "north korea", "dprk", "pyongyang" }, Nations = new[] { "North_Korea" } },
            new PlaceRegion { Id = "RussianFarEast", Name = "Russian Far East", Phrase = "in the Russian Far East", Words = new[] { "russia", "russian", "far east", "vladivostok", "kamchatka", "sakhalin" }, Nations = new[] { "Soviet" } },
            new PlaceRegion { Id = "SouthChinaSea", Name = "South China Sea islands", Phrase = "on the South China Sea islands", Words = new[] { "south china sea", "spratly", "paracel", "reefs", "islands in the scs" }, Bases = new[] { "taiping", "woody_island", "fiery_cross", "subi_reef", "mischief_reef", "pratas" } },
        });
        return set.Finish();
    }
}
