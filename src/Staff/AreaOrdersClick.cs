using System;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using MapControl;
using Noesis;
using Pacific2027.Intent;
using SeaPower;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Staff;

/// <summary>
/// Ctrl + right-click on the map opens the Staff window's order box for the area under the cursor (Korea, Taiwan, the
/// Taiwan Strait...): an order typed there - "pull back all surface fleets to Jeju, all airbases on alert with constant CAP
/// and recon, do not extend CAP or recon beyond fighter coverage" - reaches only the commands in or near that area.
/// A plain right-click is left to the game (courses, orders menus).
/// </summary>
[HarmonyPatch(typeof(CampaignViewModel.CampaignDefaultInteractionState), "MouseAction")]
[HarmonyPriority(Priority.First)]
internal static class AreaOrdersClick
{
    private static RoutedEventArgs _last;

    static bool Prefix(object v, RoutedEventArgs args, GeoPosition mousePosition, ref HitTestResultBehavior __result)
    {
        try
        {
            if (!(args is MouseButtonEventArgs mb) || mb.RightButton != MouseButtonState.Pressed) return true;
            if (!(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) return true;
            if (args == _last || CampaignSession.Sim == null) { __result = HitTestResultBehavior.Stop; return false; }
            _last = args;
            var area = Areas.At(new GeoPoint(mousePosition.Latitude, mousePosition.Longitude));
            CommandWindow.OpenForArea(area?.Id);
            __result = HitTestResultBehavior.Stop;
            return false;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Area orders click: " + ex.Message); return true; }
    }
}
