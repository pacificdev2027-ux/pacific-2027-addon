using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Pacific2027.Map;
using SeaPower;
using SeapowerUI;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The purple wedge of a jamming unit only shows where it reaches. Resting the mouse on its edge says what it does: how far each identified enemy
/// in it still sees, without jamming and now, and what each of our jammers would do to the nearest of them from where it is, alone and together.
/// The game's own sums from what we know: only identified enemies, their place as the map shows it, nothing of their crew. Its ranges carry the same error as its circle (<see cref="RangeGuess"/>).
/// </summary>
internal static class JamHints
{
    private const float NmPerUnit = 0.036285132f, UnitsPerMetre = 0.0148809375f, HighMetres = 9000f, ShipMetres = 20f, FighterRcs = 5f, ShipRcs = 10000f;
    private const int MostEnemies = 5, MostJammers = 7;

    private static readonly Dictionary<JamConeViewModel, SensorSystemECM> Shown = new Dictionary<JamConeViewModel, SensorSystemECM>();
    private static int _failures;

    internal static string At(double lat, double lon, double reach)
    {
        if (_failures > 2 || Shown.Count == 0) return null;
        try
        {
            foreach (var c in Shown)
            {
                var unit = c.Value?._baseObject;
                if (unit == null || unit.IsDestroyed || !c.Value.Jams.Value || unit._taskforce != Globals._playerTaskforce) continue;
                double mid = c.Key.Heading.Value, half = c.Key.FOV / 2;
                double from = CoverageOutline.Turn(mid - half);
                double Off(double nm) => Math.Abs(CoverageOutline.Off(unit._geoPosition._latitude, unit._geoPosition._longitude, nm, from, from + c.Key.FOV, lat, lon));
                float ships = ShipsNm(c.Value, unit);
                if (Off(c.Key.Range * NmPerUnit) <= reach || ships > 0f && Off(ships) <= reach)
                    return Tell(c.Value, unit, from, from + c.Key.FOV);
            }
        }
        catch (Exception ex) { _failures++; Plugin.Log.LogWarning("Jamming hints: " + ex); }
        return null;
    }

    /// <summary>
    /// How far the jammer reaches ships, nautical miles, or 0 when that is its whole wedge. The game takes the radar horizon from the jammer to the ship's waterline,
    /// not to her mast, so from another ship it is only some 10 to 15 nm.
    /// </summary>
    private static float ShipsNm(SensorSystemECM e, ObjectBase unit)
    {
        if (e == null || unit == null || e._mountObject == null) return 0f;
        float horizon = RadarCalculator.getRadarHorizon(e.SensorPosition.y, 0f);
        return horizon >= e._ecm._ep._maxRange ? 0f : horizon * NmPerUnit;
    }

    private static bool Offensive(SensorSystemECM e) => e?._ecm?._ep != null && e._ecm._ep._type != ECMParameters.ECMType.Defensive;

    private static string Tell(SensorSystemECM jammer, ObjectBase unit, double from, double to)
    {
        var tf = Globals._playerTaskforce;
        var inside = tf.PlottingTable.Vehicles.Where(v => v?.BaseObject != null && !v.BaseObject.IsDestroyed && !(v.BaseObject is WeaponBase) && v.CurrentRelationship() == RelationsState.Hostile)
            .Select(v => (V: v, Way: CoverageOutline.From(unit._geoPosition._latitude, unit._geoPosition._longitude, v.Position.Value._latitude, v.Position.Value._longitude)))
            .Where(x => x.Way.Nm <= jammer._ecm._ep._maxRange * NmPerUnit && CoverageOutline.Covers(from, to, x.Way.Bearing)).OrderBy(x => x.Way.Nm).ToList();
        var active = Ours(tf).SelectMany(u => u._obp._ecmSystems.Where(e => Offensive(e) && e.Jams.Value && e.IsOn.Value && !e.Inoperable.Value && e._mountObject != null)).ToList();
        var known = inside.Where(x => x.V.Identified.Value && x.V.BaseObject._obp?._searchRadarSystems?.Count > 0).Select(x => x.V).ToList();
        int unknown = inside.Count(x => !x.V.Identified.Value);

        var s = new StringBuilder($"{MapHints.NameOf(unit)}, jamming with {jammer.DisplayName.Value}\nShortens how far enemy radars in this wedge see. Bands it works on: {Bands(jammer)}.\nReach: aircraft high up {jammer._ecm._ep._maxRange * NmPerUnit:0} nm, ships {(ShipsNm(jammer, unit) is float s0 && s0 > 0f ? $"{s0:0} nm (dashed line)" : "the same")}.");
        if (known.Count == 0) s.Append("\nNo identified enemy with a radar is in it.");
        else
        {
            s.Append("\n\nEnemy radars see a fighter at 30,000 ft / a large ship:");
            foreach (var v in known.Take(MostEnemies))
            {
                var now = active.Where(e => Aims(e, v)).ToList();
                string air = Change(v, now, true), ship = Change(v, now, false);
                s.Append($"\n  {MapHints.ClassOf(v)}: {air} / {ship}{(air.Contains(Same) || ship.Contains(Same) ? Why(jammer, v) : "")}");
            }
            if (known.Count > MostEnemies) s.Append($"\n  and {known.Count - MostEnemies} more");
        }
        if (unknown > 0) s.Append($"\n{unknown} not identified: effect not known.");
        if (known.Count > 0) s.Append(Compare(known[0], tf));
        s.Append("\n\nJammers aimed at the same enemy add up. The closer one is, the stronger. A ship is below another ship's horizon until they are close: only a jammer up in the air reaches it from afar. Jamming also gives the jammer's own place away.");
        if (known.Count > 0) s.Append(MapHints.Estimate);
        return s.ToString();
    }

    private const string Same = "not shortened";

    /// <summary>Why this jammer does nothing, or not enough, to that enemy.</summary>
    private static string Why(SensorSystemECM e, Vehicle v)
    {
        string no = NoReach(e, v);
        if (no != null) return $" ({no})";
        var bands = v.BaseObject._obp._searchRadarSystems.Select(r => r?._radar?._rp).Where(p => p != null).Select(p => p._frequency).Distinct().ToList();
        var missed = bands.Where(b => !e._ecm._ep._frequencies.Contains(b)).Select(b => b.ToString().Replace("_Band", "")).ToList();
        return missed.Count > 0 ? $" (its {string.Join(", ", missed)} band radar is not one this jammer works on)" : " (too weak from here)";
    }

    private static string Change(Vehicle v, List<SensorSystemECM> by, bool air)
    {
        float free = Sees(v, new List<SensorSystemECM>(), air), now = Sees(v, by, air);
        return free <= 0 ? "no such radar" : now > free * 0.97f ? $"{free:0} nm, {Same}" : $"{free:0} -> {now:0} nm";
    }

    /// <summary>Each of our kinds of jammer against one enemy from where it is now: the best placed of each kind, best first.</summary>
    private static string Compare(Vehicle enemy, Taskforce tf)
    {
        var ours = Ours(tf);
        bool air = Sees(enemy, new List<SensorSystemECM>(), true) > 0;
        float free = Sees(enemy, new List<SensorSystemECM>(), air);
        if (free <= 0) return "";
        var able = ours.SelectMany(u => u._obp._ecmSystems.Where(e => Offensive(e) && !e.Inoperable.Value && e._mountObject != null).Take(1)).ToList();   // the game aims a unit's first one only
        var near = able.Where(e => Reaches(e, enemy)).ToList();
        var kinds = able.GroupBy(e => e._baseObject.ClassNameShort)
            .Select(g => (Name: g.Key, Count: g.Count(), Now: g.Any(e => e.Jams.Value), InReach: g.Any(e => near.Contains(e)), No: g.Select(e => NoReach(e, enemy)).FirstOrDefault(n => n != null),
                          Best: g.Where(e => near.Contains(e)).Select(e => Sees(enemy, new List<SensorSystemECM> { e }, air)).DefaultIfEmpty(free).Min()))
            .OrderBy(k => k.Best).ThenByDescending(k => k.InReach).ToList();
        if (kinds.Count == 0) return "";
        var s = new StringBuilder($"\n\nYour jammers against {MapHints.ClassOf(enemy)}, one alone from where it is now (it sees {(air ? "a fighter" : "a large ship")} at; less is better):");
        foreach (var k in kinds.Take(MostJammers))
            s.Append($"\n  {k.Name}{(k.Count > 1 ? $" ({k.Count})" : "")}{(k.Now ? ", jamming" : "")}: {(!k.InReach ? k.No ?? "out of reach" : k.Best > free * 0.97f ? "no effect" : $"{k.Best:0} nm")}");
        if (near.Count > 1) s.Append($"\n  All in reach together: {Sees(enemy, near, air):0} nm");
        var self = ours.Where(u => !u._obp._ecmSystems.Any(Offensive)).Select(u => u.ClassNameShort).Distinct().OrderBy(n => n).ToList();
        if (self.Count > 0) s.Append($"\nOnly protect themselves against missiles: {string.Join(", ", self.Take(6))}{(self.Count > 6 ? $" and {self.Count - 6} more" : "")}.");
        return s.ToString();
    }

    private static List<ObjectBase> Ours(Taskforce tf) =>
        tf._taskforceVessels.Concat(tf._taskforceSubmarines).Concat(tf._taskforceAircraft).Concat(tf._taskforceHelicopters).Concat(tf._taskforceLandUnits)
            .Distinct().Where(u => u != null && !u.IsDestroyed && !u.Disabled && u.gameObject.activeInHierarchy && u._obp?._ecmSystems?.Count > 0).ToList();

    /// <summary>One of our working jammers has this enemy in its wedge, going by where the map shows the enemy.</summary>
    private static bool Aims(SensorSystemECM e, Vehicle v)
    {
        var at = e._baseObject._geoPosition;
        double way = CoverageOutline.From(at._latitude, at._longitude, v.Position.Value._latitude, v.Position.Value._longitude).Bearing;
        double from = CoverageOutline.Turn(Utils.UnityYawToTrueHeading(e.HeadingOfJam.Value, at) - e._ecm._ep._jamConeFov / 2);
        return Reaches(e, v) && CoverageOutline.Covers(from, from + e._ecm._ep._jamConeFov, way);
    }

    private static Vector3 Place(Vehicle v, float height)
    {
        var p = v.KnownUnityPosition ?? v.BaseObject.transform.position;
        return new Vector3(p.x, height, p.z);
    }

    /// <summary>An enemy aircraft's height is not always known to us: take a usual one, as its circle does.</summary>
    private static float Height(Vehicle v, SensorSystemRadar r) => v.BaseObject.IsAirUnit ? HighMetres * UnitsPerMetre : r.SensorPosition.y;

    private static bool Reaches(SensorSystemECM e, Vehicle v) => NoReach(e, v) == null;

    /// <summary>What keeps the jammer from that enemy, or null. Ship to ship it is nearly always the curve of the earth.</summary>
    private static string NoReach(SensorSystemECM e, Vehicle v)
    {
        var r = v.BaseObject._obp._searchRadarSystems.FirstOrDefault(x => x != null);
        if (r == null) return "it has no radar";
        float height = v.BaseObject.IsAirUnit ? Height(v, r) : Math.Max(0f, v.BaseObject.transform.position.y), d = Vector3.Distance(Place(v, height), e.SensorPosition); // a ship counts at her waterline
        return d > e._ecm._ep._maxRange ? "out of reach" : d > RadarCalculator.getRadarHorizon(e.SensorPosition.y, height) ? "below the horizon" : null;
    }

    /// <summary>How far (nm) the farthest-seeing of its search radars sees a fighter flying high or a large ship against these jammers; 0 = has none for it.</summary>
    private static float Sees(Vehicle v, List<SensorSystemECM> by, bool air)
    {
        var unit = v.BaseObject;
        float best = 0;
        foreach (var r in unit._obp._searchRadarSystems)
        {
            var rp = r?._radar?._rp;
            if (rp == null || rp._role == (air ? RadarParameters.Role.Surface : RadarParameters.Role.Air)) continue;
            float height = Height(v, r), rcs = air ? FighterRcs : ShipRcs;
            float range = RadarCalculator.GetFCRDetectionRange(r.SensorPosition, rcs, rp._waveLength, rp._gainFactor, rp._peakPower, new List<SensorSystemECM>(), rp._frequency, unit._crew, rp._jamResistance) / UnitsPerMetre;
            if (by.Count > 0)
            {
                var at = Place(v, height);
                double Noise(SensorSystemECM e) => e._ecm.StandoffNoiseFactor(at, rp._frequency, rp._jamResistance);
                range = ECM.CombinedJamUnit(Globals._useCombinedJammers ? by.Sum(Noise) : by.Max(Noise), null, rcs, rp._frequency, rp._peakPower, rp._gainFactor, range, null, rp._jamResistance);
            }
            best = Mathf.Max(best, Mathf.Min(rp._maxRange, Mathf.Min(RadarCalculator.getRadarHorizon(height, (air ? HighMetres : ShipMetres) * UnitsPerMetre), range * UnitsPerMetre)));
        }
        return best * NmPerUnit * RangeGuess.Radar(unit);
    }

    private static string Bands(SensorSystemECM e)
    {
        var all = e._ecm._ep._frequencies.Distinct().ToList();
        return all.Count == 0 ? "none" : all.Count >= 9 ? "all" : string.Join(", ", all.Select(f => f.ToString().Replace("_Band", "")));
    }

    [HarmonyPatch(typeof(JamConeViewModel), nameof(JamConeViewModel.SetShown))]
    internal static class ShownPatch
    {
        static void Postfix(JamConeViewModel __instance, bool shown, SensorSystemECM ___ecmSystem)
        {
            if (shown) Shown[__instance] = ___ecmSystem; else Shown.Remove(__instance);
        }
    }

    /// <summary>A dashed line across the wedge: how far it reaches ships.</summary>
    [HarmonyPatch(typeof(JamConeViewModel), "Render")]
    internal static class ShipLinePatch
    {
        private static bool _failed;
        static void Postfix(JamConeViewModel __instance, MapControl.MapRenderContext ctx, SensorSystemECM ___ecmSystem, bool ____shown, byte ____gizmoLayer)
        {
            if (!____shown || _failed) return;
            try
            {
                float nm = ShipsNm(___ecmSystem, ___ecmSystem?._baseObject);
                if (nm <= 0f) return;
                var at = __instance.Location.Value; double from = __instance.Heading.Value - __instance.FOV / 2; int steps = Math.Max(2, (int)(__instance.FOV / 3));
                var line = new List<GeoPosition>(); var disc = new CoverageOutline.Disc(at._latitude, at._longitude, new List<(double, double, double)> { (nm, 0, 360) });
                for (int i = 0; i <= steps; i++) { var p = CoverageOutline.Edge(disc, CoverageOutline.Turn(from + __instance.FOV * i / steps)); line.Add(new GeoPosition(p.Lat, p.Lon)); }
                var stroke = ctx.Palette.Stroke(SeaPower.LiveMap.MapColor.ActiveEcmCone, 2f); stroke.DashLength = 6f; stroke.GapLength = 5f;
                ctx.Polyline(64).GizmoLayer(____gizmoLayer).Stroke(in stroke).Pickable(false).Vertices(line);
            }
            catch (Exception ex) { _failed = true; Plugin.Log.LogWarning("Jamming, reach to ships: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(JamConeViewModel), nameof(JamConeViewModel.Dispose))]
    internal static class GonePatch
    {
        static void Prefix(JamConeViewModel __instance) => Shown.Remove(__instance);
    }
}
