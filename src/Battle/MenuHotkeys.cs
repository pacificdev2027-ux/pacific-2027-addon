using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;

namespace Pacific2027.Battle;

/// <summary>
/// The game has keys for return to base (T), cease fire (X), EMCON, radars and rules of engagement, but shows them only in
/// its options. The right-click menus now show the key, as it is bound now, beside each command that has one.
/// </summary>
internal static class MenuHotkeys
{
    /// <summary>Language section and key of a menu line, its key binding, and the binding of the same line in a formation's submenu.</summary>
    private static readonly (string Section, string Key, KeyAction Unit, KeyAction Formation, string Note)[] Lines =
    {
        ("ContextMenu", "Orders_ReturnToBase", KeyAction.AircraftReturnToBase, KeyAction.AircraftReturnToBase, null),
        ("ContextMenu", "EngageWith_CeaseFire", KeyAction.CeaseFire, KeyAction.CeaseFire, null),
        ("ContextMenu", "FormationCeaseFireOrder", KeyAction.CeaseFire, KeyAction.CeaseFire, " twice"),
        ("ContextMenu", "FormationRecallAllOrder", KeyAction.CeaseFire, KeyAction.CeaseFire, " 3 times"),
        ("BottomRow", "EMCON", KeyAction.UnitToggleEmcon, KeyAction.FormationToggleEmcon, null),
        ("ContextMenu", "Sensors_AirSearch", KeyAction.UnitToggleAirSearchRadar, KeyAction.FormationToggleAirSearchRadar, null),
        ("ContextMenu", "Sensors_SurfaceSearch", KeyAction.UnitToggleSurfaceSearchRadar, KeyAction.FormationToggleSurfaceSearchRadar, null),
        ("ContextMenu", "Sensors_ActiveSonar", KeyAction.UnitToggleActiveSonar, KeyAction.FormationToggleActiveSonar, null),
        ("ContextMenu", "Sensors_TowedSonar", KeyAction.UnitToggleTowedSonar, KeyAction.FormationToggleTowedSonar, null),
        ("ContextMenu", "AirDefenceState", KeyAction.UnitCycleROE, KeyAction.FormationCycleROE, ": next"),
        ("ContextMenu", "FormationAirDefenceOrders", KeyAction.FormationCycleROE, KeyAction.FormationCycleROE, ": next"),
    };

    private static string Text(string section, string key) => Singleton<LanguageResourceHandler>.Instance.getText(section, key);

    /// <summary>" (T)" for an action, or nothing when no key is bound to it.</summary>
    internal static string Suffix(KeyAction action, string note = null)
    {
        string k = Settings.MenuHotkeys.Value ? KeyOf(action) : null;
        return k == null ? "" : " (" + k + note + ")";
    }

    /// <summary>"T" or "Shift+T" for an action, or null when no key is bound to it.</summary>
    internal static string KeyOf(KeyAction action)
    {
        var keys = Singleton<InputHandler>.Instance?.InputBindingDict;
        if (keys == null || !keys.ContainsKey(action.ToString())) return null;
        string k = keys[action.ToString()];
        if (string.IsNullOrWhiteSpace(k) || k.Trim().Equals("None", StringComparison.OrdinalIgnoreCase)) return null;
        return k.Replace("LeftShift", "Shift").Replace("LeftControl", "Ctrl").Replace("LeftAlt", "Alt");
    }

    private static void Label(IEnumerable<ContextMenuItem> items, bool formation, int depth)
    {
        if (items == null || depth > 4) return;
        foreach (var item in items)
        {
            if (item == null || !(item.Label is string label)) continue;
            bool inside = formation || label == Text("ContextMenu", "FormationOrders") || label == Text("ContextMenu", "FormationSensorOrders");
            Label(item.Items, inside, depth + 1);
            foreach (var l in Lines)
            {
                // The whole label has to match, so a menu the game keeps is not marked twice.
                if (label != Text(l.Section, l.Key)) continue;
                item.Label = label + Suffix(formation ? l.Formation : l.Unit, l.Note);
                break;
            }
        }
    }

    private static void Mark(TrulyObservableCollection<ContextMenuItem> items, bool formation)
    {
        if (!Settings.MenuHotkeys.Value) return;
        try { Label(items, formation, 0); }
        catch (Exception e) { Plugin.Log.LogWarning("Menu hotkeys: " + e.Message); }
    }

    [HarmonyPatch(typeof(ObjectBaseViewModel), nameof(ObjectBaseViewModel.GetContextMenuItems))]
    internal static class UnitMenuPatch
    {
        static void Postfix(TrulyObservableCollection<ContextMenuItem> __result) => Mark(__result, false);
    }

    [HarmonyPatch(typeof(UnitFormation), nameof(UnitFormation.GetContextMenuItems))]
    internal static class FormationMenuPatch
    {
        static void Postfix(TrulyObservableCollection<ContextMenuItem> __result) => Mark(__result, true);
    }

    /// <summary>With several units drag-selected, the two keys go to all of them; the game itself gives them to one.</summary>
    [HarmonyPatch(typeof(InputHandler), "handleGameplayHotkeys")]
    internal static class GroupKeysPatch
    {
        static void Postfix(InputHandler __instance)
        {
            try
            {
                var active = Singleton<ObjectsManager>.Instance?.getActiveObject();
                if (active == null) return;
                if (__instance.getKeyDown(KeyAction.AircraftReturnToBase)) DragSelect.GroupReturnToBase(active);
                if (__instance.getKeyDown(KeyAction.CeaseFire)) DragSelect.GroupCeaseFire(active);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Group hotkeys: " + e.Message); }
        }
    }
}
