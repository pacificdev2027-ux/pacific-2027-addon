using System;
using HarmonyLib;
using Noesis;
using SeapowerUI;

namespace Pacific2027.Battle;

/// <summary>
/// Clicking a unit on the battle map selects its row in the formation manager, but the game's BringIntoView does not
/// move the window's scroll area, so a row off-screen was highlighted where you could not see it. Once the game has
/// selected the row, scroll the nearest scroll area so the row sits in view (a third of the way down).
/// A row clicked in the manager itself is already under the mouse: there the list is held where it was for a moment,
/// against this scroll and the game's own (after a double click on one group, one on the next could throw the list far down).
/// </summary>
[HarmonyPatch(typeof(FormationManagerSelectionBehavior), "OnLayoutUpdated")]
internal static class FormationManagerScroll
{
    private static readonly AccessTools.FieldRef<FormationManagerSelectionBehavior, WeakReference<object>> Pending =
        AccessTools.FieldRefAccess<FormationManagerSelectionBehavior, WeakReference<object>>("_pendingItem");
    private static readonly AccessTools.FieldRef<FormationManagerSelectionBehavior, TreeViewItem> Selected =
        AccessTools.FieldRefAccess<FormationManagerSelectionBehavior, TreeViewItem>("_selectedTreeViewItem");
    private static bool _failedLogged;
    private static ScrollViewer _held; // the list just clicked in, and where it stood
    private static float _heldAt, _heldUntil;

    private static ScrollViewer AreaOf(DependencyObject item)
    {
        for (DependencyObject p = VisualTreeHelper.GetParent(item); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is ScrollViewer s && s.ScrollableHeight > 0) return s;
        return null;
    }

    private static bool Hold()
    {
        if (_held == null) return false;
        if (UnityEngine.Time.realtimeSinceStartup > _heldUntil) { _held = null; return false; }
        float to = Math.Min(_heldAt, _held.ScrollableHeight);
        if (Math.Abs(_held.VerticalOffset - to) > 1f) _held.ScrollToVerticalOffset(to);
        return true;
    }

    [HarmonyPatch(typeof(FormationManagerSelectionBehavior), "OnPreviewMouseLeftButtonDown")]
    internal static class ClickPatch
    {
        static void Prefix(MouseButtonEventArgs e)
        {
            _held = null;
            if (!Settings.FormationManagerFollows.Value) return;
            try
            {
                DependencyObject row = e?.Source as DependencyObject;
                while (row != null && !(row is TreeViewItem)) row = VisualTreeHelper.GetParent(row);
                if (row == null || (_held = AreaOf(row)) == null) return;
                _heldAt = _held.VerticalOffset;
                _heldUntil = UnityEngine.Time.realtimeSinceStartup + 0.8f;
            }
            catch (Exception ex) { _held = null; Failed(ex); }
        }
    }

    /// <summary>The mouse wheel lets go of the list at once.</summary>
    [HarmonyPatch(typeof(FormationManagerWindowWheelScrollBehavior), "OnPreviewMouseWheel")]
    internal static class WheelPatch
    {
        static void Prefix() => _held = null;
    }

    private static void Failed(Exception e)
    {
        if (!_failedLogged) { _failedLogged = true; Plugin.Log.LogWarning("Formation manager scroll: " + e.Message); }
    }

    static void Prefix(FormationManagerSelectionBehavior __instance, out bool __state) => __state = Pending(__instance) != null;

    static void Postfix(FormationManagerSelectionBehavior __instance, bool __state)
    {
        try { if (Hold()) return; }
        catch (Exception e) { _held = null; Failed(e); }
        if (!__state || !Settings.FormationManagerFollows.Value || Pending(__instance) != null) return;
        try
        {
            var item = Selected(__instance);
            if (item == null) return;
            var sv = AreaOf(item);
            if (sv == null) return;
            Vector4 at = new Vector4(0f, 0f, 1f, 1f) * item.TransformToVisual(sv);
            float rowHeight = Math.Min(item.ActualHeight, 60f);
            if (at.Y >= 0f && at.Y + rowHeight <= sv.ViewportHeight) return;
            float target = sv.VerticalOffset + at.Y - sv.ViewportHeight / 3f;
            sv.ScrollToVerticalOffset(Math.Max(0f, Math.Min(target, sv.ScrollableHeight)));
        }
        catch (Exception e) { Failed(e); }
    }
}
