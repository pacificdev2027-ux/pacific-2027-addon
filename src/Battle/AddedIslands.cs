using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// Small islands (Taiping, the Spratly reefs, Pratas and others) are missing from the game's height data, so batteries and landing
/// troops placed there had no ground to stand on and were removed as the battle began. terrain/data/editHeights_*.dat, written by
/// tools/islands/make_islands.py, gives the game that ground; it reads those files itself. The core reads the game's original height data only,
/// so here it learns of the same ground: for landings (Seabed) and for a base's defences (Battles.LandSpots).
/// </summary>
internal static class AddedIslands
{
    private const double Off = 0.008333333767950535, Step = 0.20000000298023224 / 48;
    private const double SpacingNm = 0.16, RunwayNm = 0.25, NearNm = 1.5;
    private static Dictionary<(int, int), double> _heights;
    /// <summary>Set by the test only.</summary>
    internal static string Folder;

    /// <summary>Height in metres by lattice point; empty when the files are missing.</summary>
    private static Dictionary<(int, int), double> Heights
    {
        get
        {
            if (_heights != null) return _heights;
            var found = new Dictionary<(int, int), double>();
            try
            {
                string dir = Folder ?? Path.Combine(UnityEngine.Application.streamingAssetsPath, "Pacific2027Addon");
                if (!Directory.Exists(Path.Combine(dir, "terrain", "data"))) dir = null;
                if (dir != null)
                    foreach (var file in Directory.GetFiles(Path.Combine(dir, "terrain", "data"), "editHeights_*.dat"))
                        foreach (var line in File.ReadAllLines(file))
                        {
                            if (!line.StartsWith("Entry", StringComparison.Ordinal)) continue;
                            var v = line.Substring(line.IndexOf('=') + 1).Split(',');
                            double lat = double.Parse(v[0], CultureInfo.InvariantCulture), lon = double.Parse(v[1], CultureInfo.InvariantCulture);
                            found[(Col(lon), Row(lat))] = double.Parse(v[2], CultureInfo.InvariantCulture);
                        }
                Plugin.Log.LogInfo($"Added islands: {found.Count(h => h.Value >= 1)} points of land.");
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Added islands: " + ex.Message); }
            return _heights = found;
        }
    }

    private static int Col(double lon) => (int)Math.Round((((lon + 180.0 - Off) % 360.0 + 360.0) % 360.0) / Step);
    private static int Row(double lat) => (int)Math.Round((90.0 - lat - Off) / Step);
    private static GeoPoint At((int C, int R) k)
    {
        double lon = k.C * Step - 180.0 + Off;
        return new GeoPoint(90.0 - Off - k.R * Step, lon);
    }

    /// <summary>Ground all round this point: its four lattice corners are land.</summary>
    private static bool Ground(GeoPoint p)
    {
        double c = (((p.Lon + 180.0 - Off) % 360.0 + 360.0) % 360.0) / Step, r = (90.0 - p.Lat - Off) / Step;
        int c0 = (int)Math.Floor(c), r0 = (int)Math.Floor(r);
        for (int i = 0; i <= 1; i++)
            for (int j = 0; j <= 1; j++)
                if (!Heights.TryGetValue((c0 + i, r0 + j), out var h) || h < 1.0) return false;
        return true;
    }

    /// <summary>Landings: the core's fine height window has our islands too.</summary>
    [HarmonyPatch(typeof(Seabed), nameof(Seabed.Load))]
    internal static class SeabedPatch
    {
        private static readonly AccessTools.FieldRef<Seabed, Dictionary<int, short>> Land = AccessTools.FieldRefAccess<Seabed, Dictionary<int, short>>("_land");

        static void Postfix(Seabed __result)
        {
            if (__result == null || !Settings.AddedIslands.Value) return;
            try
            {
                ref var land = ref Land(__result);
                foreach (var h in Heights)
                {
                    // A pixel of the core's data is two lattice steps wide; its centre is a lattice point.
                    if (h.Value < 1.0) continue;
                    var p = At(h.Key);
                    if (GeoPoint.DistanceNm(p, Seabed.PixelCentre(Seabed.PixelX(p.Lon), Seabed.PixelY(p.Lat))) > 0.05) continue;
                    int key = __result.LandKey(p);
                    if (key < 0) continue;
                    land ??= new Dictionary<int, short>();
                    land[key] = (short)h.Value;
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Added islands (landing): " + ex.Message); }
        }
    }

    /// <summary>A base's defences stand on the added ground, clear of the middle where the runway is, closer to it when the island is full.</summary>
    [HarmonyPatch]
    internal static class SpotsPatch
    {
        static System.Reflection.MethodBase TargetMethod() => AccessTools.GetDeclaredMethods(typeof(Battles)).First(m => m.Name == "LandSpots" && m.GetParameters().Length == 6);

        static bool Prefix(GeoPoint around, int count, ref bool onBase, IReadOnlyList<GeoPoint> taken, ref List<GeoPoint> __result)
        {
            if (!Settings.AddedIslands.Value || count <= 0) return true;
            try
            {
                if (!Ground(around)) return true;
                var free = new List<(GeoPoint P, double Nm)>();
                for (int i = -9; i <= 9; i++)
                    for (int j = -9; j <= 9; j++)
                    {
                        double north = i * SpacingNm, east = j * SpacingNm, nm = Math.Sqrt(north * north + east * east);
                        if (nm > NearNm) continue;
                        var p = nm < 0.001 ? around : GeoPoint.Offset(around, Math.Atan2(east, north) * 180.0 / Math.PI, nm);
                        if (Ground(p) && (taken == null || taken.All(q => GeoPoint.DistanceNm(p, q) >= SpacingNm * 0.75))) free.Add((p, nm));
                    }
                if (free.Count == 0) return true;
                __result = free.Where(f => f.Nm >= RunwayNm).OrderBy(f => f.Nm).Concat(free.Where(f => f.Nm < RunwayNm).OrderByDescending(f => f.Nm))
                    .Take(count).Select(f => f.P).ToList();
                onBase = false;
                return false;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Added islands (defences): " + ex.Message); return true; }
        }
    }
}
