using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.BottomBar;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// The bottom bar shows a group's fuel as its emptiest ship's, so one dry ship in four read "0 % (out)" for them all.
/// A group with a dry ship now shows how many are empty and when its oiler arrives (or the speed it limps at).
/// </summary>
[HarmonyPatch(typeof(BottomBarViewModel), "TaskForceFields")]
internal static class FuelReadout
{
    static void Postfix(TaskForce taskForce, List<BarField> fields)
    {
        try
        {
            if (taskForce == null || taskForce.Convoy != null || !Logistics.OutOfFuel(taskForce)) return;
            var field = fields?.FirstOrDefault(f => f.Label == "Fuel");
            if (field == null) return;
            int dry = taskForce.Ships.Count(s => s.Fuel <= 0.0), all = taskForce.Ships.Count;
            field.Value = all == 1 ? "empty" : dry == all ? "all empty" : $"{dry} of {all} ships empty";
            if (!FuelRescue.On) { field.Value += $", {Logistics.LimpKnots:0} kn at most"; return; }
            field.Value += ", stopped";
            // It goes nowhere: an old course may still be set until the clock runs.
            fields.RemoveAll(f => f.Label == "Arrives" || f.Label == "Course" || f.Label == "Weather ahead");
            var speed = fields.FirstOrDefault(f => f.Label == "Speed");
            if (speed != null) speed.Value = "0 kn";
            var (brief, whole) = FuelRescue.Waiting(taskForce);
            fields.Add(new BarField { Label = "Arrives", Value = brief, Whole = whole });
        }
        catch (Exception e) { Plugin.Log.LogWarning("Fuel readout: " + e.Message); }
    }
}
