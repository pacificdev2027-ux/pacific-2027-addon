using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// Battle map: with one unit selected, a right-click on another unit of ours did nothing unless Shift or Ctrl was held
/// (the game's formation-join gestures). Clicking a wingman selects its air leader, so with flights now in formations a
/// right-click on any wingman showed no menu. A plain right-click on one of our own units now opens that unit's menu;
/// Shift and Ctrl keep the game's formation joins, and a tanker's refuel gesture still comes first.
/// </summary>
[HarmonyPatch]
internal static class RightClickOwnUnit
{
    private static Type _state;
    private static MethodInfo _canRefuel, _openMenu;
    private static bool _failedLogged;

    static bool Prepare()
    {
        _state = AccessTools.TypeByName("SeapowerUI.ViewModels.UnitSelectedState");
        if (_state == null) return false;
        _canRefuel = AccessTools.Method(_state, "CanDirectAerialRefuel");
        _openMenu = AccessTools.Method(AccessTools.TypeByName("SeapowerUI.ViewModels.InteractionState"), "OpenContextMenu");
        return AccessTools.Method(_state, "HandleUnit") != null && _openMenu != null;
    }

    static MethodBase TargetMethod() => AccessTools.Method(_state, "HandleUnit");

    private static bool Key(UnityEngine.KeyCode a, UnityEngine.KeyCode b) => UnityEngine.Input.GetKey(a) || UnityEngine.Input.GetKey(b);

    static bool Prefix(object __instance, ObjectBase obj, object hit, ref bool __result)
    {
        if (!Settings.RightClickOwnUnit.Value || obj == null || hit == null) return true;
        try
        {
            if (hit.GetType().Name != "MapUnitViewModel") return true;
            var target = Traverse.Create(hit).Property("Unit").Property("BaseObject").GetValue<ObjectBase>();
            if (target == null || target == obj || target.IsDestroyed || target._taskforce != obj._taskforce) return true;
            if (Key(UnityEngine.KeyCode.LeftControl, UnityEngine.KeyCode.RightControl) ||
                Key(UnityEngine.KeyCode.LeftShift, UnityEngine.KeyCode.RightShift)) return true;
            if (_canRefuel != null && (bool)_canRefuel.Invoke(null, new object[] { obj, target })) return true;
            _openMenu.Invoke(__instance, new object[] { hit, null });
            __result = true;
            return false;
        }
        catch (Exception e)
        {
            if (!_failedLogged) { _failedLogged = true; Plugin.Log.LogWarning("Right-click own unit: " + e.Message); }
            return true;
        }
    }
}

/// <summary>
/// The symbol of one of our units on the battle map has a menu of its own, the one for contacts (friendly, neutral,
/// hostile, "identify yourself"), and the game shows that one unless the unit is the selected one. So a right-click on an
/// aircraft of ours had no Return to Base. A menu asked for one of our units is now always its own, with its orders.
/// </summary>
[HarmonyPatch]
internal static class OwnUnitMenu
{
    static MethodBase TargetMethod() => AccessTools.Method(typeof(SeapowerUI.ViewModels.InteractionState), "OpenContextMenu");

    static void Prefix(ref SeapowerUI.IContextMenuObject o)
    {
        if (Settings.RightClickOwnUnit.Value && o is SeapowerUI.MapUnitViewModel symbol && OrdersOf(symbol) is SeapowerUI.IContextMenuObject own) o = own;
    }

    /// <summary>The orders menu of the unit under this symbol, or null when it is not ours to order.</summary>
    internal static object OrdersOf(SeapowerUI.MapUnitViewModel symbol)
    {
        var unit = symbol.Unit?.BaseObject;
        return unit != null && !unit.IsDestroyed && unit.isUnit() && unit.IsPlayerObject ? unit.ViewModel : null;
    }
}
