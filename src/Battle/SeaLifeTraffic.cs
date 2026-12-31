using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Battle;

/// <summary>
/// Dolphins, orcas, sperm whales and schools of fish as units of the battle, next to the core's own whales: sonar of either side hears or pings them
/// like those. Which and how many is in the campaign's own sealife.json; a campaign without that file keeps the core's whales alone.
/// </summary>
[HarmonyPatch(typeof(SeaTraffic), nameof(SeaTraffic.Populate))]
internal static class SeaLifeTraffic
{
    internal sealed class Animal { public string Unit; public double Usual, CoastNm; public int Most, MinM, MaxM; }
    private const int Looks = 160;
    private static string _file;
    private static List<Animal> _animals = new List<Animal>();
    private static double _within = 45;

    internal static List<Animal> Read(string text, out double within)
    {
        var root = JObject.Parse(text);
        within = (double?)root["withinNm"] ?? 45;
        return ((JArray)root["animals"]).Select(a => new Animal
        {
            Unit = (string)a["unit"], Usual = (double)a["usual"], Most = (int)a["most"], CoastNm = (double?)a["coastNm"] ?? 0, MinM = (int)a["depthM"][0], MaxM = (int)a["depthM"][1],
        }).ToList();
    }

    private static void Postfix(SeaTraffic __instance, GeoPoint center, Random rng, Func<GeoPoint, double> depth, List<NeutralUnit> __result)
    {
        if (__result == null || Settings.SeaLife?.Value == false) return;
        try
        {
            string campaign = __instance._definition.FilePath, file = string.IsNullOrEmpty(campaign) ? "" : Path.Combine(Path.GetDirectoryName(campaign) ?? "", "sealife.json");
            if (file != _file) { _animals = File.Exists(file) ? Read(File.ReadAllText(file), out _within) : new List<Animal>(); _file = file; }
            Add(__instance, center, new Random(rng.Next()), depth, __result);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Sea life: " + ex.Message); }
    }

    private static void Add(SeaTraffic sea, GeoPoint center, Random rng, Func<GeoPoint, double> depth, List<NeutralUnit> units)
    {
        if (_animals.Count == 0) return;
        var fine = SeaTraffic.Water(sea._nav, depth);
        var spots = new List<(GeoPoint At, double M, double Coast)>();
        for (int i = 0; i < Looks; i++)
        {
            var p = GeoPoint.Offset(center, rng.NextDouble() * 360, _within * Math.Sqrt(rng.NextDouble()));
            if (SeaTraffic.OpenAt(sea._nav, fine, p)) spots.Add((p, depth?.Invoke(p) ?? sea._nav.DepthM(p), sea._nav.CoastDistanceNm(p)));
        }
        int group = units.Count == 0 ? 1 : units.Max(u => u.GroupId) + 1;
        foreach (var a in _animals)
        {
            var good = spots.Where(s => s.M >= a.MinM && s.M <= a.MaxM && (a.CoastNm <= 0 || s.Coast <= a.CoastNm)).ToList();
            double mean = a.Usual * good.Count / Looks * (0.6 + 0.8 * rng.NextDouble());
            int n = Math.Min(a.Most, (int)mean + (rng.NextDouble() < mean - (int)mean ? 1 : 0));
            for (int i = 0; i < n && good.Count > 0; i++)
            {
                int k = rng.Next(good.Count);
                var unit = new NeutralUnit { Kind = NeutralKind.MarineLife, UnitIni = a.Unit, Variant = "Variant1", Position = good[k].At, HeadingDeg = rng.NextDouble() * 360, Wander = true, Telegraph = 1, GroupId = group++ };
                good.RemoveAt(k);
                sea.Wanders(unit, fine, rng);
                units.Add(unit);
            }
        }
    }
}
