using System;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI;

namespace Pacific2027.Battle;

/// <summary>
/// Formation manager: a small "Return" button beside each formation's control-mode dropdown (Individual / Follow leader
/// / Synchronised) that sends every member back to its station, the same as the formation right-click menu's
/// "Return to formation (all)". The game's row has no place for it, so the add-on puts the dropdown and the button side
/// by side in a small panel where the dropdown was. The game hides the dropdown's cell for ships and submarines, so the
/// button stands beside that cell, not in it, and every formation has one. If the row is not laid out as expected, no button is added.
/// </summary>
[HarmonyPatch(typeof(FormationManagerSelectionBehavior), "OnLayoutUpdated")]
internal static class FormationReturnButton
{
    private const string Mark = "p2027-return";
    private static int _nextFrame;
    private static bool _failedLogged;
    private static readonly System.Collections.Generic.List<WeakReference<FrameworkElement>> Widened = new System.Collections.Generic.List<WeakReference<FrameworkElement>>();

    static void Postfix(FormationManagerSelectionBehavior __instance)
    {
        if (UnityEngine.Time.frameCount < _nextFrame) return;
        _nextFrame = UnityEngine.Time.frameCount + 15;
        try
        {
            var tree = __instance.AssociatedObject;
            if (tree == null) return;
            Widen(tree);
            if (Settings.FormationReturnButton.Value) Visit(tree, 0);
        }
        catch (Exception e)
        {
            if (!_failedLogged) { _failedLogged = true; Plugin.Log.LogWarning("Formation return button: " + e.Message); }
        }
    }

    /// <summary>
    /// The window has a fixed width from the game's layout and cannot be dragged wider, so long formation names were
    /// cut off (and more so with the Return button). Once per window, its first fixed-width ancestor is made wider.
    /// </summary>
    private static void Widen(DependencyObject tree)
    {
        int extra = Settings.FormationManagerExtraWidth.Value;
        if (extra <= 0) return;
        for (DependencyObject p = VisualTreeHelper.GetParent(tree); p != null; p = VisualTreeHelper.GetParent(p))
        {
            if (!(p is FrameworkElement fe) || float.IsNaN(fe.Width) || fe.Width < 200f) continue;
            Widened.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Widened) if (w.TryGetTarget(out var done) && done == fe) return;
            Widened.Add(new WeakReference<FrameworkElement>(fe));
            float to = fe.Width + extra;
            if (!float.IsNaN(fe.MaxWidth) && fe.MaxWidth < to) fe.MaxWidth = to;
            fe.Width = to;
            Plugin.Log.LogInfo($"Formation manager: widened {fe.GetType().Name} to {to:0} px.");
            return;
        }
    }

    private static void Visit(DependencyObject node, int depth)
    {
        if (depth > 40) return;
        if (node is ComboBox box && box.DataContext is UnitFormation && !(box.Tag is string t && t == Mark))
        {
            Wrap(box);
            return;
        }
        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++) Visit(VisualTreeHelper.GetChild(node, i), depth + 1);
    }

    private static void Wrap(ComboBox box)
    {
        box.Tag = Mark;
        if (!(VisualTreeHelper.GetParent(box) is Panel cell) || cell is StackPanel { Tag: Mark }) return;
        // What moves into the panel: the dropdown's own cell (hidden for ships), or the dropdown if it has none.
        FrameworkElement part = box;
        Panel parent = cell;
        if (cell.Children.Count == 1 && VisualTreeHelper.GetParent(cell) is Grid outer) { part = cell; parent = outer; }
        int index = parent.Children.IndexOf(part);
        if (index < 0) return;

        var button = new Button
        {
            Content = "Return", Margin = new Thickness(4f, 0f, 0f, 0f), Padding = new Thickness(6f, 0f, 6f, 0f),
            VerticalAlignment = VerticalAlignment.Stretch, Focusable = false,
            ToolTip = "Return to formation: every member goes back to its station",
            Command = new DelegateCommand(_ =>
            {
                if (part.DataContext is UnitFormation f) f.AllReturnToFormation();
            }),
        };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Tag = Mark,
            HorizontalAlignment = part.HorizontalAlignment, VerticalAlignment = part.VerticalAlignment, Margin = part.Margin,
        };
        Grid.SetColumn(row, Grid.GetColumn(part));
        Grid.SetRow(row, Grid.GetRow(part));
        Grid.SetColumnSpan(row, Grid.GetColumnSpan(part));
        Grid.SetRowSpan(row, Grid.GetRowSpan(part));
        DockPanel.SetDock(row, DockPanel.GetDock(part));

        parent.Children.RemoveAt(index);
        part.Margin = new Thickness(0f);
        row.Children.Add(part);
        row.Children.Add(button);
        parent.Children.Insert(index, row);
    }
}
