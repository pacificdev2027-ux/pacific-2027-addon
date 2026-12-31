using System;
using System.Reflection;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;

namespace Pacific2027.Battle;

/// <summary>
/// The game's in-battle Formation Manager (tabs All / Surface / Subs / Air / Helos / Ground).
///
/// 1. Tab kept. The view's TabControl always holds all six TabItems (empty ones are only Collapsed), but the view model's
///    SelectedTabIndex counted only the visible ones - so once a tab is hidden the index and the tab drift apart, and the
///    next refresh or selection puts you on another tab (usually All). Here the index is the tab's place in the full list.
///    Also, a row picked in one tab was pushed to every tab's tree, the hidden All tree included, which could select and
///    scroll a row there and pull the All tab forward: a hidden tab's tree now waits until its tab is shown.
/// 2. Map click follows. Selecting one of our units (the game already hands it to SelectMapObject) used to drop you back
///    on All when the unit was in another tab; now it opens that unit's tab (All stays All), expands its group and
///    scrolls the row into view.
/// </summary>
internal static class FormationManagerFixes
{
    private static readonly FieldInfo SelectedCategory = AccessTools.Field(typeof(FormationManagerViewModel), "_selectedCategory");
    private static readonly FieldInfo ItemCategories = AccessTools.Field(typeof(FormationManagerViewModel), "_itemCategories");
    private static readonly FieldInfo TabOrderField = AccessTools.Field(typeof(FormationManagerViewModel), "TabOrder");
    private static readonly MethodInfo IsCategoryAvailable = AccessTools.Method(typeof(FormationManagerViewModel), "IsCategoryAvailable");
    private static readonly MethodInfo GetCategory = AccessTools.Method(typeof(FormationManagerViewModel), "GetCategory");
    private static readonly MethodInfo Notify = AccessTools.Method(typeof(FormationManagerViewModel), "NotifyPropertyChanged");
    private static readonly PropertyInfo AssociatedObject = AccessTools.DeclaredProperty(typeof(FormationManagerSelectionBehavior).BaseType, "AssociatedObject");
    private static readonly FieldInfo PendingItem = AccessTools.Field(typeof(FormationManagerSelectionBehavior), "_pendingItem");

    private static void Require(object member, string name)
    {
        if (member == null) throw new MissingMemberException("SeapowerUI", name);
    }

    /// <summary>The tab order of the view (same as the XAML's TabItems), as the view model's private enum values.</summary>
    private static Array TabOrder => (Array)TabOrderField.GetValue(null);

    private static int TabIndexOf(object category)
    {
        var order = TabOrder;
        for (int i = 0; i < order.Length; i++)
            if (Equals(order.GetValue(i), category)) return i;
        return -1;
    }

    private static void NotifyTab(FormationManagerViewModel vm) => Notify.Invoke(vm, new object[] { "SelectedTabIndex" });

    /// <summary>The TabControl's index is over all six TabItems, collapsed ones included.</summary>
    [HarmonyPatch(typeof(FormationManagerViewModel), nameof(FormationManagerViewModel.SelectedTabIndex), MethodType.Getter)]
    internal static class TabIndexGetPatch
    {
        static void Prepare()
        {
            Require(SelectedCategory, "FormationManagerViewModel._selectedCategory");
            Require(TabOrderField, "FormationManagerViewModel.TabOrder");
            Require(Notify, "FormationManagerViewModel.NotifyPropertyChanged");
        }

        static bool Prefix(FormationManagerViewModel __instance, ref int __result)
        {
            try
            {
                __result = Math.Max(0, TabIndexOf(SelectedCategory.GetValue(__instance)));
                return false;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Formation manager tab: " + ex.Message); return true; }
        }
    }

    [HarmonyPatch(typeof(FormationManagerViewModel), nameof(FormationManagerViewModel.SelectedTabIndex), MethodType.Setter)]
    internal static class TabIndexSetPatch
    {
        static void Prepare() => Require(IsCategoryAvailable, "FormationManagerViewModel.IsCategoryAvailable");

        static bool Prefix(FormationManagerViewModel __instance, int value)
        {
            try
            {
                var order = TabOrder;
                if (value < 0 || value >= order.Length) return false;
                var category = order.GetValue(value);
                if (Equals(SelectedCategory.GetValue(__instance), category)) return false;
                if ((bool)IsCategoryAvailable.Invoke(__instance, new[] { category }))
                    SelectedCategory.SetValue(__instance, category);
                // Either way tell the view where we are (an empty, hidden tab is refused and the view put back).
                NotifyTab(__instance);
                return false;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Formation manager tab: " + ex.Message); return true; }
        }
    }

    /// <summary>
    /// SelectMapObject (map selection) calls this: the game dropped to All when the unit was outside the open tab.
    /// Open the unit's own tab instead; All stays All, since it shows everything.
    /// </summary>
    [HarmonyPatch(typeof(FormationManagerViewModel), "SelectCategory")]
    internal static class SelectCategoryPatch
    {
        static void Prepare()
        {
            Require(ItemCategories, "FormationManagerViewModel._itemCategories");
            Require(GetCategory, "FormationManagerViewModel.GetCategory");
        }

        static bool Prefix(FormationManagerViewModel __instance, System.ComponentModel.INotifyPropertyChanged item)
        {
            try
            {
                var current = SelectedCategory.GetValue(__instance);
                var all = TabOrder.GetValue(0); // "All" leads the tab order
                if (Equals(current, all)) return false;
                object category = null;
                if (ItemCategories.GetValue(__instance) is System.Collections.IDictionary known && item != null && known.Contains(item))
                    category = known[item];
                category ??= GetCategory.Invoke(null, new object[] { item });
                if (Equals(current, category)) return false;
                SelectedCategory.SetValue(__instance,
                    (bool)IsCategoryAvailable.Invoke(__instance, new[] { category }) ? category : all);
                NotifyTab(__instance);
                return false;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Formation manager tab: " + ex.Message); return true; }
        }
    }

    /// <summary>
    /// Each tab has its own tree and behaviour, all bound to the one SelectedItem. Only the shown tab's tree applies a new
    /// selection; the others keep it pending until their tab is opened. A unit picked on the map has its group expanded
    /// so the game's own pass (next layout) can select and scroll to the unit's row.
    /// </summary>
    /// <summary>A unit picked on the map selects its group's row (folded), not the unit's own row inside it.</summary>
    [HarmonyPatch(typeof(FormationManagerViewModel), nameof(FormationManagerViewModel.SelectMapObject))]
    internal static class MapPicksGroupPatch
    {
        static void Postfix(FormationManagerViewModel __instance, ObjectBase unit, bool __result)
        {
            try
            {
                if (unit != null && unit == RowSelectsUnitPatch.RowPicked) return; // picked from its own row: stay on it
                RowSelectsUnitPatch.RowPicked = null;
                if (__result && unit?.Formation != null && __instance.SelectedItem != (object)unit.Formation)
                    __instance.SelectedItem = unit.Formation;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Formation manager, map pick: " + ex.Message); }
        }
    }

    /// <summary>
    /// A single click on a unit's row selects that unit. The game only selected a group's leader (on a double-click of
    /// the group row); a wingman's row did nothing, and selecting an aircraft from outside its formation is sent on to
    /// the air leader. The unit itself is selected here, and its row stays picked (not folded back to the group's).
    /// </summary>
    [HarmonyPatch(typeof(FormationManagerSelectionBehavior), "OnTreeViewSelectedItemChanged")]
    internal static class RowSelectsUnitPatch
    {
        internal static ObjectBase RowPicked;

        static void Postfix(FormationManagerSelectionBehavior __instance, RoutedPropertyChangedEventArgs<object> e)
        {
            if (!Settings.ManagerRowSelects.Value) return;
            try
            {
                if (!(e?.NewValue is Station station)) return;
                var unit = station.UnitObject;
                if (unit == null || unit.IsDestroyed) return;
                if (AssociatedObject.GetValue(__instance) is TreeView tree && tree.Parent is TabItem tab && !tab.IsSelected) return;
                var render = Singleton<RenderPosition>.Instance;
                if (render == null || render.getSelectedObject() == unit) return; // the map picked it: nothing to do
                RowPicked = unit;
                try { render.switchToObject(unit, performSmoothMove: true, keepCamRotation: true, checkAirLeader: false); }
                finally { RowPicked = null; }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Formation manager, row pick: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(FormationManagerSelectionBehavior), "OnLayoutUpdated")]
    internal static class SelectionLayoutPatch
    {
        static void Prepare()
        {
            Require(AssociatedObject, "FormationManagerSelectionBehavior.AssociatedObject");
            Require(PendingItem, "FormationManagerSelectionBehavior._pendingItem");
        }

        static bool Prefix(FormationManagerSelectionBehavior __instance)
        {
            try
            {
                if (!(PendingItem.GetValue(__instance) is WeakReference<object> pending) || !pending.TryGetTarget(out var target))
                    return true;
                if (!(AssociatedObject.GetValue(__instance) is TreeView tree)) return true;
                if (tree.Parent is TabItem tab && !tab.IsSelected) return false; // hidden tab: keep it pending
                if (target is Station station) ExpandGroupOf(tree, station);
                return true;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Formation manager selection: " + ex.Message); return true; }
        }

        private static void ExpandGroupOf(TreeView tree, Station station)
        {
            foreach (var row in tree.Items)
            {
                if (!(row is UnitFormation group) || !group.Stations.Contains(station)) continue;
                if (tree.ItemContainerGenerator.ContainerFromItem(row) is TreeViewItem container && !container.IsExpanded)
                {
                    container.IsExpanded = true;
                    container.BringIntoView();
                }
                return;
            }
        }
    }
}
