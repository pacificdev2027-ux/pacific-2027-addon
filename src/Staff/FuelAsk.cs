using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;
using Noesis;
using Pacific2027.State;
using SeapowerUI;

namespace Pacific2027.Staff;

/// <summary>
/// An order that takes a ship group farther than its fuel lasts opens a window: how far the fuel goes, and what an oiler will cost. The order stands
/// unless it is taken back there; ships low on fuel then no longer turn for port by themselves.
/// </summary>
internal static class FuelAsk
{
    /// <summary>In AddonState.FuelReturns: the player knows and wants it so.</summary>
    internal const int Accepted = 3;
    /// <summary>Set while the add-on itself gives orders.</summary>
    internal static bool Quiet;

    private sealed class Before { public GroupMission Mission; public List<RoutePoint> Route; public string Port; public GeoPoint? PortAt; }
    private static (TaskForce Group, Before Was, string Text)? _due;
    private static Window _window;

    private static Before Now(Mover mover) => Quiet || !(mover is TaskForce tf) ? null : new Before { Mission = tf.Mission, Route = tf.Route.ToList(), Port = tf.DestinationPortId, PortAt = tf.DestinationPortOrderedAt };

    private static void Look(TaskForce tf, Before was)
    {
        try
        {
            var sim = CampaignSession.Sim; var state = sim?.State;
            if (was == null || Quiet || state == null || !Settings.FuelWarning.Value || !FuelRescue.On || Coop.CoopGame.Playing || Opening.OpeningDays.Rolling) return;
            if (!state.IsPlayerSide(tf.SideId) || !tf.AtSea || tf.Convoy != null || !state.TaskForces.Contains(tf) || state.Command != null && state.Command.Automatic(tf.Id)) return;
            var addon = AddonState.For(state);
            if (FuelRescue.IsOiler(addon, tf.Id)) return;
            var kind = tf.Mission?.Kind;
            if (kind == MissionKind.ReturnToPort || kind == MissionKind.Rendezvous) return;
            double burn = Logistics.BurnFactor(tf);
            var fuel = tf.Ships.Select(h => (Hull: h, Spec: sim.Catalog.Ship(h.UnitIni))).Where(x => x.Spec != null && !x.Spec.Nuclear && x.Spec.EnduranceNm > 0).Select(x => x.Hull.Fuel * x.Spec.EnduranceNm / burn).ToList();
            if (fuel.Count == 0) return;
            double left = fuel.Min(), way = FuelRescue.WayNm(tf);
            var end = tf.Route.Count == 0 ? tf.Position : tf.Route[tf.Route.Count - 1].Point;
            var port = sim.Missions.PortsOf(tf).OrderBy(b => GeoPoint.DistanceNm(end, state.Position(b))).FirstOrDefault();
            double back = port == null || tf.DestinationPortId != null ? 0 : GeoPoint.DistanceNm(end, state.Position(port));
            var trip = FuelRules.Judge(left, way, back);
            addon.FuelReturns.TryGetValue(tf.Id, out int done);
            if (trip == FuelRules.Trip.Fine) { if (done == Accepted) addon.FuelReturns.Remove(tf.Id); return; }
            addon.FuelReturns[tf.Id] = Accepted;
            if (done == Accepted) return; // asked before
            string text = $"{tf.Name} has fuel for about {left:N0} nm at its speed. "
                + (trip == FuelRules.Trip.RunsDry ? $"This order is {way:N0} nm: it runs dry on the way."
                    : $"This order is {way:N0} nm, and from there it is {back:N0} nm to the nearest port of ours ({port?.name}): it would run dry before it gets back.")
                + $"\n\nOut of fuel, it stops. An oiler then has to sail to it from the nearest port, for {FuelRescue.Price(state)} points (you have {state.PointsOf(tf.SideId)}), and the enemy can sink it on the way.";
            _due = (tf, was, text);
        }
        catch (Exception e) { Plugin.Log.LogWarning("Fuel warning: " + e.Message); }
    }

    private static void TakeBack(TaskForce tf, Before was)
    {
        tf.Mission = was.Mission; tf.Route.Clear(); tf.Route.AddRange(was.Route);
        tf.DestinationPortId = was.Port; tf.DestinationPortOrderedAt = was.PortAt;
        var state = CampaignSession.Sim?.State;
        if (state != null) AddonState.For(state).FuelReturns.Remove(tf.Id);
    }

    private static void Close()
    {
        try { if (_window != null) WindowHostCommands.CloseWindowCommand.Execute(_window, CampaignView.Instance); } catch { }
        _window = null;
    }

    private static void Open(TaskForce tf, Before was, string text)
    {
        Close();
        var view = XamlLoader.Parse(@"
<Border xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Background=""#FF242629"" Padding=""16"" Width=""480"">
  <StackPanel>
    <TextBlock Text=""Not enough fuel"" FontSize=""16"" FontWeight=""Bold"" Foreground=""#FFF0A030""/>
    <TextBlock x:Name=""B"" FontSize=""13"" Foreground=""#FFD7D7D7"" TextWrapping=""Wrap"" Margin=""0,8,0,0""/>
    <StackPanel Orientation=""Horizontal"" Margin=""0,14,0,0"">
      <Button x:Name=""Back"" Content=""Cancel the order"" Padding=""12,5"" Background=""#FF393D40"" Foreground=""#FFD7D7D7"" BorderBrush=""#FFF0A030"" BorderThickness=""1""/>
      <Button x:Name=""Go"" Content=""Go anyway"" Margin=""10,0,0,0"" Padding=""12,5"" Background=""#FF393D40"" Foreground=""#FFD7D7D7"" BorderBrush=""#FF3F4147"" BorderThickness=""1""/>
    </StackPanel>
  </StackPanel>
</Border>");
        if (view.FindName("B") is TextBlock b) b.Text = text;
        if (view.FindName("Back") is Button back) back.Click += (_, __) => { TakeBack(tf, was); Close(); };
        if (view.FindName("Go") is Button go) go.Click += (_, __) => Close();
        _window = new Window { Header = "Fuel", Content = view, CanResize = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _window.DataContext = _window;
        WindowHostCommands.OpenWindowCommand.Execute(_window, CampaignView.Instance);
    }

    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.Missions), nameof(DynamicCampaignMod.Core.Sim.Missions.Course))]
    internal static class CoursePatch
    {
        static void Prefix(Mover mover, out Before __state) => __state = Now(mover);
        static void Postfix(Mover mover, string __result, Before __state) { if (__result == null && mover is TaskForce tf) Look(tf, __state); }
    }

    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.Missions), "Assign")]
    internal static class MissionPatch
    {
        static void Prefix(TaskForce taskForce, out Before __state) => __state = Now(taskForce);
        static void Postfix(TaskForce taskForce, string __result, bool ____quiet, bool ____checking, Before __state) { if (__result == null && !____quiet && !____checking) Look(taskForce, __state); }
    }

    /// <summary>Runs each frame: the window opens after the click that gave the order is over.</summary>
    [HarmonyPatch(typeof(OrdersMenu), nameof(OrdersMenu.Frame))]
    internal static class FramePatch
    {
        static void Postfix()
        {
            if (!(_due is var (tf, was, text))) return;
            _due = null;
            try { Open(tf, was, text); } catch (Exception e) { Plugin.Log.LogWarning("Fuel window: " + e.Message); }
        }
    }
}
