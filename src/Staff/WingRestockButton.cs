using System;
using System.Collections.Generic;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.AirBase;
using DynamicCampaignMod.UI.Kit;
using HarmonyLib;
using Noesis;

namespace Pacific2027.Staff;

/// <summary>The carrier's air ops window: her lost aircraft and how many of each to order, above the launch controls, while she lies in a port of ours.
/// The same list as on the port's Supply tab, for this group only.</summary>
internal static class WingRestockButton
{
    private static readonly List<WeakReference<WingPickerViewModel>> Shown = new List<WeakReference<WingPickerViewModel>>();

    private static AirOpsViewModel Window(FrameworkElement host)
    {
        for (var e = host; e != null; e = (e.Parent as FrameworkElement) ?? (VisualTreeHelper.GetParent(e) as FrameworkElement))
        {
            if (e.DataContext is AirOpsViewModel o) return o;
            if (e.DataContext is DynamicCampaignMod.UI.Strategy.StripWindowViewModel w && w.Body is AirOpsViewModel b) return b;
        }
        return null;
    }

    private static List<TaskForce> GroupOf(FrameworkElement host)
    {
        var sim = CampaignSession.Sim;
        var tf = sim == null || !Settings.WingRestock.Value ? null : Window(host)?.Group;
        return tf == null || tf.SideId != sim.State.PlayerSideId || tf.AtSea || !WingRestock.HasCarrier(sim, tf) ? null : new List<TaskForce> { tf };
    }

    [HarmonyPatch(typeof(XamlLoader), nameof(XamlLoader.Load))]
    internal static class LoadPatch
    {
        static void Postfix(string fileName, FrameworkElement __result)
        {
            if (__result == null || fileName != "AirOps.xaml") return;
            try
            {
                if (StocksOrdersPanel.Find(__result, e => e.Name == "P2027WingRestock") != null) return;
                Panel parent = null;
                for (var p = StocksOrdersPanel.Find(__result, e => e is TextBlock t && t.Text == "Callsign")?.Parent as FrameworkElement; p != null && parent == null; p = p.Parent as FrameworkElement)
                    if (p is StackPanel s && s.Orientation == Orientation.Vertical && s.Children.Count > 1) parent = s;
                if (parent == null) { Plugin.Log.LogWarning("Wing restock: no launch controls in Air Ops"); return; }
                var panel = (FrameworkElement)XamlLoader.Parse(WingPickerViewModel.Markup);
                var vm = new WingPickerViewModel { Groups = () => GroupOf(panel), Ordered = () => Window(panel)?.Refresh() };
                panel.DataContext = vm;
                panel.Loaded += (s, e) => vm.Refresh();
                parent.Children.Insert(0, panel);
                Shown.Add(new WeakReference<WingPickerViewModel>(vm));
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Wing restock button could not be added: " + ex.Message); }
        }
    }

    /// <summary>The Shipyard's list of orders names the carrier the aircraft are for, not only an airfield.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.UI.Strategy.ProcurementViewModel), "WhatIs")]
    internal static class OrderListPatch
    {
        static void Postfix(BuildOrder order, ref string __result)
        {
            if (order.HullId != 0 && CampaignSession.Sim?.Admiralty.CarrierName(order.HullId) is string ship) __result += ", for " + ship;
        }
    }

    [HarmonyPatch(typeof(AirOpsViewModel), nameof(AirOpsViewModel.Refresh))]
    internal static class RefreshPatch
    {
        static void Postfix()
        {
            for (int i = Shown.Count - 1; i >= 0; i--)
            {
                if (!Shown[i].TryGetTarget(out var vm)) { Shown.RemoveAt(i); continue; }
                try { vm.Refresh(); }
                catch (Exception ex) { Shown.RemoveAt(i); Plugin.Log.LogWarning("Wing restock button: " + ex.Message); }
            }
        }
    }
}
