using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MapControl;
using Pacific2027.Map;
using SeaPower;
using SeaPower.LiveMap;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// No-escape circles for torpedoes (<see cref="NoEscape"/>). While one is being aimed the game's own no-escape circle, label and hint are used: it
/// has them only for missiles at aircraft. Round each torpedo in the water a circle shows from where it still runs its target down: ours against
/// what they were sent at, the enemy's that we have detected against the ship or submarine of ours that is selected, else the nearest one.
/// Nothing hidden is given away: an enemy ship that is not identified is taken to make 30 knots, an enemy torpedo's circle is off by up to 15%
/// (<see cref="RangeGuess"/>) and what it is really after is not looked at. Drawing only.
/// </summary>
internal sealed class TorpedoNoEscape : MapRenderable
{
    private const int Number = 31;                 // free in the game's list of map layers
    private const float NmPerUnit = 0.036285132f, UnknownKnots = 30f;
    private const float SecondsBetween = 0.5f;     // of real time

    private static readonly TorpedoNoEscape Layer = new TorpedoNoEscape();
    private static readonly BattleLayerSwitch Switch = new BattleLayerSwitch(Number, "P2027_NOESCAPE", "Torpedo no-escape range",
        "Round each torpedo in the water: a ship inside the circle can't outrun it, even by turning straight away at full speed.\nBlue: your torpedoes, against their target. Red: enemy torpedoes, against your selected ship or submarine, or else the nearest one.\nThe circle shrinks as the torpedo uses up its fuel. No circle: the target is fast enough to get away.\nDecoys and turns can still save a ship inside it. The enemy's are estimates, up to 15% too long or too short.",
        () => Settings.ShowNoEscape, () => _next = 0);
    private static readonly AccessTools.FieldRef<Torpedo, float> FuelLeft = AccessTools.FieldRefAccess<Torpedo, float>("_remainingFuelFraction");
    private static float _next;
    private static int _failures, _aimFailures;

    private readonly List<(List<GeoPosition> Points, bool Own)> _lines = new List<(List<GeoPosition>, bool)>();
    private readonly List<MapHints.Edge> _edges = new List<MapHints.Edge>();

    internal static IReadOnlyList<MapHints.Edge> Edges => Layer._edges;

    protected override void Render(MapRenderContext ctx)
    {
        foreach (var (points, own) in _lines)
        {
            var stroke = ctx.Palette.Stroke(own ? MapColor.WeaponNoEscapeRange : MapColor.Hostile, 1.5f, 0.9f);
            if (own) { stroke.R = stroke.NightR = 0.35f; stroke.G = stroke.NightG = 0.7f; stroke.B = stroke.NightB = 1f; stroke.A = stroke.NightA = 0.9f; }
            stroke.DashLength = 2f; stroke.GapLength = 4f; // dotted, to tell it from the radars and sonars
            ctx.Polyline(64).GizmoLayer(Number).Stroke(in stroke).Pickable(false).Vertices(points);
        }
    }

    // ----- the sums ----------------------------------------------------------------------------------------------

    private static IEnumerable<(float, float)> Speeds(AmmunitionParameters ap, int chosen)
    {
        var all = ap._torpedoSpeedSettings;
        if (all.Count == 0) return new[] { (ap._maxVelocityInKnots, ap._launchRangesInUnity.y) };
        return chosen >= 0 && chosen < all.Count ? new[] { (all[chosen].x, all[chosen].y) } : all.Select(s => (s.x, s.y));
    }

    private static float BestSpeed(ObjectBase target) =>
        Mathf.Max(target is Submarine && target.MaxForwardSpeedSubmergedInKnots > 0f ? target.MaxForwardSpeedSubmergedInKnots : target.MaxForwardSpeedInKnots, 0f);

    private static bool Swims(ObjectBase u) => u != null && (u is Vessel || u is Submarine) && !u.IsDestroyed;

    /// <summary>What we may know of a target: its class's best speed once it is identified (or ours), else a guess.</summary>
    private static (float Knots, string Name) Known(ObjectBase target)
    {
        if (!Swims(target)) return (UnknownKnots, null);
        if (target._taskforce == Globals._playerTaskforce) return (BestSpeed(target), MapHints.NameOf(target));
        var v = Globals._playerTaskforce.PlottingTable.VehicleForObject(target);
        return v != null && v.Identified.Value ? (BestSpeed(target), MapHints.ClassOf(v)) : (UnknownKnots, null);
    }

    private static float FuelOf(Torpedo t) =>
        t._ap._torpedoSpeedSettings.Count > 0 ? FuelLeft(t) : 1f - t._traveledDistance / Mathf.Max(1f, t._ap._launchRangesInUnity.y);

    // ----- in the water ------------------------------------------------------------------------------------------

    private void Refresh()
    {
        bool show = Settings.ShowNoEscape.Value;
        if (!show && _lines.Count == 0) return;
        _lines.Clear();
        _edges.Clear();
        if (show)
        {
            var tf = Globals._playerTaskforce;
            var mine = new List<CoverageOutline.Disc>();
            foreach (var t in Singleton<ObjectsManager>.Instance._listOfAllObjects.OfType<Torpedo>())
            {
                if (!Runs(t) || t._taskforce != tf) continue;
                var (knots, name) = Known(t.CurrentIntendedTargetObject);
                float nm = NoEscape.Reach(Speeds(t._ap, -1), FuelOf(t), knots) * NmPerUnit;
                if (nm <= 0f) continue;
                mine.Add(new CoverageOutline.Disc(t._geoPosition._latitude, t._geoPosition._longitude, nm));
                Hint(t._geoPosition, nm, true, $"Your {MapHints.NameOf(t)}: no-escape range, {nm:0.0} nm\n" + (name != null
                    ? $"Inside it {name} can't outrun the torpedo at its {knots:0} knots."
                    : $"Inside it a ship making {knots:0} knots can't outrun the torpedo (the target's type is not known)."));
            }
            Draw(mine, true);

            var ours = tf._taskforceVessels.Cast<ObjectBase>().Concat(tf._taskforceSubmarines).Where(u => Swims(u) && !u.Disabled && u.gameObject.activeInHierarchy).Distinct().ToList();
            var chosen = Singleton<RenderPosition>.Instance?.getSelectedObject();
            if (chosen != null && !ours.Contains(chosen)) chosen = null;
            var theirs = new List<CoverageOutline.Disc>();
            if (ours.Count > 0)
                foreach (var v in tf.PlottingTable.Vehicles)
                {
                    if (!(v?.BaseObject is Torpedo t) || !Runs(t) || v.CurrentRelationship() != RelationsState.Hostile) continue;
                    var at = v.Position.Value;
                    var prey = chosen ?? ours.OrderBy(u => CoverageOutline.From(at._latitude, at._longitude, u._geoPosition._latitude, u._geoPosition._longitude).Nm).First();
                    float nm = NoEscape.Reach(Speeds(t._ap, -1), FuelOf(t), BestSpeed(prey)) * NmPerUnit * RangeGuess.Of("torpedo|" + t._ap._ammunitionFileName);
                    if (nm <= 0f) continue;
                    theirs.Add(new CoverageOutline.Disc(at._latitude, at._longitude, nm));
                    Hint(at, nm, false, $"Enemy torpedo: no-escape range, {nm:0.0} nm\nInside it {MapHints.NameOf(prey)} can't outrun it at {BestSpeed(prey):0} knots; use decoys and turn.\nOutside it, turn away at full speed." + MapHints.Estimate);
                }
            Draw(theirs, false);
        }
        MarkDirty();
    }

    private static bool Runs(Torpedo t) =>
        t != null && t._ap != null && t._ap._subType != Ammunition.Type.MOSS && t.isLaunched() && !t.IsDestroyed && !t.Disabled && t.gameObject.activeInHierarchy;

    private void Hint(GeoPosition at, float nm, bool own, string text) =>
        _edges.Add(new MapHints.Edge(at._latitude, at._longitude, nm, (0, 360), "no escape " + own, text));

    private void Draw(List<CoverageOutline.Disc> discs, bool own)
    {
        foreach (var l in CoverageOutline.Of(discs))
            if (l.Count > 1) _lines.Add((l.Select(p => new GeoPosition(p.Lat, p.Lon)).ToList(), own));
    }

    // ----- patches -----------------------------------------------------------------------------------------------

    /// <summary>While aiming: the game answers -1, "none", for all but missiles at aircraft.</summary>
    [HarmonyPatch(typeof(AmmunitionParameters), nameof(AmmunitionParameters.NoEscapeRangePrecise))]
    internal static class AimPatch
    {
        static void Postfix(AmmunitionParameters __instance, ObjectBase launcher, ObjectBase targetObject, float maxSearchRange, ref float __result)
        {
            if (_aimFailures > 2 || __instance._type != Ammunition.Type.Torpedo || !Settings.ShowNoEscape.Value || launcher == null || !Swims(targetObject)) return;
            try
            {
                int chosen = launcher._launchSpeedSettings.TryGetValue(__instance._ammunitionFileName, out var set) ? set.Value : -1;
                __result = Mathf.Min(NoEscape.Reach(Speeds(__instance, chosen), 1f, Known(targetObject).Knots), Mathf.Max(0f, maxSearchRange));
            }
            catch (Exception ex) { _aimFailures++; Plugin.Log.LogWarning("Torpedo no-escape range, aiming: " + ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), "Update")]
    internal static class TickPatch
    {
        static void Postfix(SceneMapViewModel __instance)
        {
            if (_failures > 2 || Globals._playerTaskforce == null || Globals._mainGameViewModel == null) return;
            try
            {
                if (!__instance.Sources.Contains(Layer)) { Switch.Add(); __instance.Sources.Add(Layer); _next = 0; }
                if (Time.realtimeSinceStartup < _next) return;
                _next = Time.realtimeSinceStartup + SecondsBetween;
                Switch.Add();
                Layer.Refresh();
            }
            catch (Exception ex) { _failures++; Plugin.Log.LogWarning("Torpedo no-escape range: " + ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), nameof(SceneMapViewModel.Dispose))]
    internal static class DisposePatch
    {
        static void Prefix(SceneMapViewModel __instance)
        {
            try { __instance.Sources.Remove(Layer); Layer._lines.Clear(); Layer._edges.Clear(); } catch (Exception ex) { Plugin.Log.LogWarning("Torpedo no-escape range, end: " + ex.Message); }
        }
    }
}
