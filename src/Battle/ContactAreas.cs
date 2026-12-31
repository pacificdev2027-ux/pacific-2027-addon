using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using MapControl;
using SeaPower.LiveMap;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The red areas of the deployment map ("somewhere within 30 nm") on the battle map too, for the first five minutes of real time after the battle
/// has loaded: that map is gone by then, and the battle starts without any contact. They stay where they were at the start. Taken at the launch by
/// the base mod's own sums, so they show only what the deployment map showed, not where the enemy really is.
/// </summary>
internal sealed class ContactAreas : MapRenderable
{
    private const float SecondsShown = 300f; // of real time, a paused battle counts too
    private const byte AlwaysVisible = 4;    // the game's own layer of that name

    private static readonly ContactAreas Layer = new ContactAreas();
    private static readonly List<(double Lat, double Lon, double Nm)> Areas = new List<(double, double, double)>();
    private static readonly List<MapHints.Edge> Lines = new List<MapHints.Edge>();
    private static BattlePlan _plan;
    private static float _until; // 0: the battle has not loaded yet
    private static bool _drawn, _failed;

    private static bool Showing => _plan != null && ReferenceEquals(_plan, BattleSession.Plan) && Areas.Count > 0 && Settings.ShowContactAreas.Value && _until > 0f && Time.realtimeSinceStartup < _until;

    internal static IReadOnlyList<MapHints.Edge> Edges => Showing ? Lines : (IReadOnlyList<MapHints.Edge>)Array.Empty<MapHints.Edge>();

    protected override void Render(MapRenderContext ctx)
    {
        if (!_drawn) return;
        var stroke = ctx.Palette.Stroke(MapColor.Hostile, 1.5f, 0.7f);
        var fill = ctx.Palette.Fill(MapColor.Hostile);
        fill.A = fill.NightA = 0.15f;
        foreach (var a in Areas)
        {
            var circle = new EllipseGeometry { CenterLat = a.Lat, CenterLon = a.Lon, SemiMajorAxis = (float)(a.Nm / 60), SemiMinorAxis = (float)(a.Nm / 60) };
            ctx.Ellipse(AlwaysVisible).GizmoLayer(AlwaysVisible).Fill(in fill).Stroke(in stroke).Pickable(false).Geometry(in circle);
        }
    }

    private static void Failed(string where, Exception ex)
    {
        if (!_failed) Plugin.Log.LogWarning($"Contact areas in battle ({where}): {ex}");
        _failed = true;
    }

    private static void Take(BattlePlan plan)
    {
        Areas.Clear(); Lines.Clear(); _until = 0f; _plan = plan;
        var sim = CampaignSession.Sim;
        var e = plan?.Engagement;
        if (sim == null || e == null || plan.TestBattle) return;
        var intel = sim.State.IntelOf(e.PlayerSideId);
        bool fog = sim.State.Definition.fogOfWar;
        foreach (var enemy in sim.Battles.InReach(e, e.EnemySideId))
        {
            // the same choice as the deployment map's: only what our sensors hold as a contact
            Contact c = null;
            if (fog && (!intel.Contacts.TryGetValue(enemy.Id, out c) || ContactMarkers.HeldAsDatum(intel, enemy.Id))) continue;
            var (centre, nm) = ContactBriefing.Believed(sim, e, enemy, c);
            if (nm <= 0) continue;
            string kind = enemy is Flight ? "aircraft" : sim.Battles.IsSubmarineGroup(enemy) ? "submarines" : "surface group";
            string name = c == null || c.Identified ? $"{enemy.Nation} {kind}" : ContactBriefing.Unidentified(c.Kind, c.Count);
            Areas.Add((centre.Lat, centre.Lon, nm));
            Lines.Add(new MapHints.Edge(centre.Lat, centre.Lon, nm, (0, 360), "contact area " + enemy.Id,
                $"{name}: {ContactBriefing.AreaStatus(sim.State.Now, c, nm)}\nFrom the campaign map, as it was when the battle began. Shown for the first 5 minutes."));
        }
    }

    [HarmonyPatch(typeof(BattleSession), nameof(BattleSession.Launch))]
    internal static class LaunchPatch
    {
        static void Prefix(BattlePlan plan)
        {
            if (BattleSession.Active) return; // the base mod ignores a second launch
            try { Take(plan); } catch (Exception ex) { Areas.Clear(); Lines.Clear(); Failed("launch", ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), "Update")]
    internal static class TickPatch
    {
        static void Postfix(SceneMapViewModel __instance)
        {
            if (_failed || _plan == null || Areas.Count == 0) return;
            try
            {
                if (_until == 0f && BattleSession._loadDone && ReferenceEquals(_plan, BattleSession.Plan)) _until = Time.realtimeSinceStartup + SecondsShown;
                bool show = Showing, there = __instance.Sources.Contains(Layer);
                if (show && !there) { _drawn = true; __instance.Sources.Add(Layer); Layer.MarkDirty(); }
                else if (!show && there) { _drawn = false; Layer.MarkDirty(); __instance.Sources.Remove(Layer); }
            }
            catch (Exception ex) { Failed("map", ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), nameof(SceneMapViewModel.Dispose))]
    internal static class DisposePatch
    {
        static void Prefix(SceneMapViewModel __instance)
        {
            try { if (__instance.Sources.Contains(Layer)) __instance.Sources.Remove(Layer); } catch (Exception ex) { Failed("end", ex); }
        }
    }
}
