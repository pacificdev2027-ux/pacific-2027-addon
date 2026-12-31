using System;
using System.Reflection;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI.ViewModels;

namespace Pacific2027.Battle;

/// <summary>
/// Battle map: double-clicking any unit of a formation selects (and follows) the formation's leader. The game selects
/// on mouse-up and deselects on a double-click, so the unit is remembered from the first click (its mouse-up) and, when
/// the second click of a double-click has left nothing selected, that unit's leader is selected instead. With
/// ClickSelectsLeader on, a single click does the same (Ctrl+click then selects the unit itself).
/// </summary>
internal static class DoubleClickLeader
{
    private static ObjectBase _lastPicked;
    private static float _lastPickedAt = -10f;
    private static int _downClicks;

    private static bool Ctrl() => UnityEngine.Input.GetKey(UnityEngine.KeyCode.LeftControl) || UnityEngine.Input.GetKey(UnityEngine.KeyCode.RightControl);

    private static void Select(ObjectBase unit)
    {
        var leader = unit?.Formation?.LeaderStation?.UnitObject;
        if (leader == null || leader.IsDestroyed) leader = unit;
        if (leader == null || leader.IsDestroyed) return;
        Singleton<RenderPosition>.Instance?.switchToObject(leader, performSmoothMove: true, keepCamRotation: true, checkAirLeader: false);
    }

    /// <summary>Counts the clicks of each left press (the game's own handler sees the same count).</summary>
    [HarmonyPatch]
    internal static class Down
    {
        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(InteractionStateBroker), "MouseEvent")
            ?? throw new MissingMethodException("InteractionStateBroker", "MouseEvent");

        static void Prefix(MouseEventArgs args)
        {
            if (args is MouseButtonEventArgs b && b.ChangedButton == MouseButton.Left && b.ButtonState == MouseButtonState.Pressed)
                _downClicks = b.ClickCount;
        }
    }

    [HarmonyPatch]
    internal static class Up
    {
        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(InteractionStateBroker), "MouseUp")
            ?? throw new MissingMethodException("InteractionStateBroker", "MouseUp");

        static void Prefix(out ObjectBase __state) => __state = Singleton<RenderPosition>.Instance?.getSelectedObject();

        static void Postfix(MouseButtonEventArgs args, ObjectBase __state)
        {
            try
            {
                if (args == null || args.ChangedButton != MouseButton.Left) return;
                var picked = Singleton<RenderPosition>.Instance?.getSelectedObject();
                float now = UnityEngine.Time.unscaledTime;

                if (_downClicks >= 2)
                {
                    // Second click of a double-click: the game has deselected; select the leader of what the first click picked.
                    var first = _lastPicked;
                    _lastPicked = null;
                    if (Settings.DoubleClickLeader.Value && first != null && !first.IsDestroyed && now - _lastPickedAt < 1f && !Ctrl())
                        Select(first);
                    return;
                }

                if (picked != null && picked != __state)
                {
                    _lastPicked = picked;
                    _lastPickedAt = now;
                    if (Settings.ClickSelectsLeader.Value && !Ctrl() && picked.Formation?.LeaderStation?.UnitObject != picked) Select(picked);
                }
                else if (picked != null && picked == __state)
                {
                    // Clicking the unit that was already selected still counts as the first click of a double-click.
                    _lastPicked = picked;
                    _lastPickedAt = now;
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Leader selection: " + ex.Message); }
        }
    }
}
