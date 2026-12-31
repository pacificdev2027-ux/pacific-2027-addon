using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;

namespace Pacific2027.Intent;

/// <summary>
/// Named sea and land areas for naval and defensive intents ("hunt submarines in the Taiwan Strait", "cover the Ryukyus").
/// Polygons are [lat, lon] corners, drawn generously so the core's commanders have room to manoeuvre inside them.
/// </summary>
internal static class Areas
{
    internal sealed class Area
    {
        public string Id, Name;
        public bool Sea, Exact;
        public double[][] Corners;
        public List<GeoPoint> Polygon => Corners.Select(c => new GeoPoint(c[0], c[1])).ToList();
        public GeoPoint Centre => new GeoPoint(Corners.Average(c => c[0]), Corners.Average(c => c[1]));
    }

    private static Area[] _all;
    private static object _for; // the campaign definition the names were read for

    /// <summary>The loaded campaign's areas (also sets the order parser's place names).</summary>
    internal static Area[] All { get { Refresh(); return _all; } }
    internal static PlaceSet Places { get { Refresh(); return IntentParser.Places; } }

    private static void Refresh()
    {
        var def = DynamicCampaignMod.Game.Session.CampaignSession.Sim?.State?.Definition;
        if (_all != null && ReferenceEquals(def, _for)) return;
        _for = def;
        IntentParser.Places = PlacesFor(def);
        _all = IntentParser.Places.Areas.Select(a => new Area { Id = a.Id, Name = a.Name, Sea = a.Sea, Exact = a.Exact, Corners = a.Corners }).ToArray();
    }

    internal static PlaceSet PlacesFor(DynamicCampaignMod.Core.Data.CampaignDefinition def)
    {
        if (def == null) return PlaceSet.Pacific;
        try
        {
            string own = string.IsNullOrEmpty(def.FilePath) ? null : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(def.FilePath) ?? "", "places.json");
            if (own != null && System.IO.File.Exists(own)) return PlaceSet.Parse(System.IO.File.ReadAllText(own));
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning("Place names: " + ex.Message + ". Using the built-in ones."); }
        if (def.SeaRegionSet == null || (def.seaRegions ?? "").Contains("pacific")) return PlaceSet.Pacific;
        return PlaceSet.Derive(def.SeaRegionSet.regions.Select(r => (r.id, r.name, r.areas)), def.bases.Select(b => b.nation));
    }

    internal static Area ById(string id) => All.FirstOrDefault(a => a.Id == id);

    /// <summary>Whether <paramref name="p"/> is in the area or within <paramref name="nm"/> of its edge (corners).</summary>
    internal static bool Near(Area a, GeoPoint p, double nm = 60) =>
        a != null && (Inside(a, p) || !a.Exact && a.Polygon.Any(c => GeoPoint.DistanceNm(p, c) <= nm));

    /// <summary>The area under a map point: a land area if it lies on one, else the sea area, else the nearest.</summary>
    internal static Area At(GeoPoint p) => All.FirstOrDefault(a => !a.Sea && Inside(a, p)) ?? All.FirstOrDefault(a => a.Sea && Inside(a, p)) ?? Nearest(p, sea: true);

    /// <summary>The sea (or land) area a point lies in, else the one with the nearest corner or centre.</summary>
    internal static Area Nearest(GeoPoint p, bool sea)
    {
        var pick = All.Where(a => a.Sea == sea).ToList();
        var inside = pick.FirstOrDefault(a => Inside(a, p));
        if (inside != null) return inside;
        return pick.OrderBy(a => a.Polygon.Concat(new[] { a.Centre }).Min(c => GeoPoint.DistanceNm(p, c))).FirstOrDefault();
    }

    internal static bool Inside(Area a, GeoPoint p)
    {
        // Ray casting on lat/lon (fine for these small polygons away from the date line).
        bool inside = false;
        var c = a.Corners;
        for (int i = 0, j = c.Length - 1; i < c.Length; j = i++)
        {
            if ((c[i][0] > p.Lat) != (c[j][0] > p.Lat) &&
                p.Lon < (c[j][1] - c[i][1]) * (p.Lat - c[i][0]) / (c[j][0] - c[i][0]) + c[i][1])
                inside = !inside;
        }
        return inside;
    }
}
