using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Input;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Contact;
using DynamicCampaignMod.UI.Kit;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;

namespace Pacific2027.Staff;

/// <summary>Puts the readable loadout names (LoadoutNames) on every screen that shows a loadout. Keys are never changed.</summary>
internal static class ShownLoadoutNames
{
    private static readonly Dictionary<string, Dictionary<string, string>> Units = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Keys = new(StringComparer.Ordinal);
    private static readonly object Gate = new();
    private static IUnitCatalog _catalog;
    private static bool _failed;

    /// <summary>The aircraft whose loadouts the flight-deck window lists: its rows bind only the key.</summary>
    private static string _deckType;

    internal static bool On => Settings.LoadoutCardNames.Value;

    private static void Failed(Exception e)
    {
        if (_failed) return;
        _failed = true;
        Plugin.Log.LogWarning("Loadout names: " + e);
    }

    private static Dictionary<string, string> Names(string unit)
    {
        var catalog = CampaignSession.Sim?.Catalog;
        if (catalog == null || string.IsNullOrEmpty(unit)) return null;
        lock (Gate)
        {
            if (!ReferenceEquals(catalog, _catalog)) { _catalog = catalog; Units.Clear(); }
            if (Units.TryGetValue(unit, out var known)) return known;
            Dictionary<string, string> made = null;
            try
            {
                var spec = catalog.Aircraft(unit);
                if (spec?.Loadouts != null)
                {
                    made = LoadoutNames.Of(spec.Loadouts.Concat(spec.LaterLoadouts ?? Enumerable.Empty<LoadoutSpec>()), catalog.Weapon, catalog.AmmoName);
                    // Where a stealth aircraft has both kinds, say which keep it stealthy.
                    if (Settings.ExternalLoadsCostStealth.Value && made.Keys.Any(k => InternalOnly.IsExternal(unit, k)))
                        foreach (var k in made.Keys.ToList())
                            if (k != "None" && k != "Empty") made[k] += InternalOnly.IsExternal(unit, k) ? " · not stealthy" : " · stealthy";
                    foreach (var k in made.Keys) Keys.Add(k);
                }
            }
            catch (Exception e) { Failed(e); }
            return Units[unit] = made;
        }
    }

    internal static string Of(string unit, string key)
    {
        if (string.IsNullOrEmpty(key) || key == "None") return key;
        return Names(unit) is { } names && names.TryGetValue(key, out var shown) ? shown : LoadoutNames.Words(key);
    }

    private static readonly Regex Named = new(@"(?<=\(|, |flies |The )([A-Za-z][\w\-]*(?:\([\w\-]+\))?)(?=\)|:| loadout )", RegexOptions.Compiled);

    /// <summary>A line of the campaign's that names a loadout by its key, with the readable name in its place.</summary>
    internal static string InText(string text, string unit = null)
    {
        if (!On || string.IsNullOrEmpty(text)) return text;
        try
        {
            text = text.Replace("needs a strike loadout (Strike, StrikeHeavy, StrikePrecision, LandAttack)", "needs a loadout whose name starts with Strike")
                       .Replace("arm it with a strike loadout (Strike, StrikeHeavy, StrikePrecision, LandAttack)", "arm it with a loadout whose name starts with Strike");
            return Named.Replace(text, m =>
            {
                string key = m.Value;
                lock (Gate) if (!Keys.Contains(key) || LoadoutNames.Role(key) == null) return key;
                return Of(unit ?? UnitIn(text), key);
            });
        }
        catch (Exception e) { Failed(e); return text; }
    }

    private static string UnitIn(string text)
    {
        var catalog = CampaignSession.Sim?.Catalog;
        lock (Gate) return Units.Keys.Select(u => (u, Name: catalog.DisplayName(u))).Where(x => !string.IsNullOrEmpty(x.Name) && text.Contains(x.Name)).OrderByDescending(x => x.Name.Length).Select(x => x.u).FirstOrDefault();
    }

    /// <summary>The game's own text for a loadout, whatever name it gets here (StrikeLoadoutNames goes by it).</summary>
    internal static string Original(string key)
    {
        var words = Singleton<LanguageResourceHandler>.Instance?.LanguageDictionary;
        return words != null && words.TryGetValue("loadoutnames" + key.ToLower(), out var value) ? value : null;
    }

    private static string UnitOf(Loadout l) => string.IsNullOrEmpty(l?.OwnerIni?.getFilePath()) ? null : System.IO.Path.GetFileNameWithoutExtension(l.OwnerIni.getFilePath());

    [HarmonyPatch(typeof(Loadout), nameof(Loadout.DisplayName), MethodType.Getter)]
    internal static class GamePatch
    {
        static void Postfix(Loadout __instance, ref string __result)
        {
            if (!On || __instance.Name == "None" || CampaignSession.Sim == null) return;
            try { if (UnitOf(__instance) is { } unit && Names(unit) != null) __result = Of(unit, __instance.Name); }
            catch (Exception e) { Failed(e); }
        }
    }

    [HarmonyPatch(typeof(FlightDeckViewModel), "GetAvailableLoadouts")]
    internal static class DeckPatch
    {
        static void Prefix(FlightDeckViewModel __instance) => _deckType = __instance.SelectedAircraftType?._fileName ?? _deckType;
    }

    [HarmonyPatch]
    internal static class ConverterPatch
    {
        static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("SeapowerUI.LoadoutNameConverter"), "Convert");
        static bool Prefix(object value, ref object __result)
        {
            if (!On || CampaignSession.Sim == null || !(value is string key) || Names(_deckType)?.ContainsKey(key) != true) return true;
            __result = Of(_deckType, key);
            return false;
        }
    }

    [HarmonyPatch(typeof(CampaignState), nameof(CampaignState.Tell))]
    internal static class TellPatch
    {
        static void Prefix(ref string text) => text = InText(text);
    }

    [HarmonyPatch(typeof(AirOpsList), nameof(AirOpsList.PendingLine))]
    internal static class PendingPatch
    {
        static void Postfix(PendingFlight pending, ref string __result)
        {
            if (On && __result != null && !string.IsNullOrEmpty(pending?.LoadoutName)) __result = __result.Replace(" · " + pending.LoadoutName + " · ", " · " + Of(pending.UnitIni, pending.LoadoutName) + " · ");
        }
    }

    /// <summary>Why a flight may not strike a base, the rail or a site; and the briefing's lines on armed aircraft.</summary>
    [HarmonyPatch]
    internal static class RefusedPatch
    {
        static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredMethods(typeof(BaseStrikes)).Where(m => m.ReturnType == typeof(string) && !m.IsGenericMethod && m.GetParameters().Any(p => p.ParameterType == typeof(Flight)) && m.Name.Contains("Refused"));
        static void Postfix(ref string __result) => __result = InText(__result);
    }

    /// <summary>The deployment screen's loadout box holds the keys themselves. It gets a list of names beside them, picked by place in the list.</summary>
    public sealed class Picker : ICommand, INotifyPropertyChanged
    {
        private readonly AirfieldRow _row;
        internal readonly ICommand Less;
        private readonly List<string> _keys;

        internal Picker(AirfieldRow row, ICommand less)
        {
            _row = row; Less = less;
            _keys = row.Loadouts ?? new List<string>();
            Names = _keys.Select(k => On ? Of(row.UnitIni, k) : k).ToList();
        }

        public List<string> Names { get; }
        public int Index
        {
            get => _keys.IndexOf(_row.SelectedLoadout);
            set { if (value >= 0 && value < _keys.Count && _keys[value] != _row.SelectedLoadout) _row.SelectedLoadout = _keys[value]; }
        }
        public string Current => Index is var i && i >= 0 ? Names[i] : _row.SelectedLoadout == null ? "" : On ? Of(_row.UnitIni, _row.SelectedLoadout) : _row.SelectedLoadout;

        public event PropertyChangedEventHandler PropertyChanged;
        internal void Changed()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Index)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
        }

        public event EventHandler CanExecuteChanged { add { if (Less != null) Less.CanExecuteChanged += value; } remove { if (Less != null) Less.CanExecuteChanged -= value; } }
        public bool CanExecute(object parameter) => Less?.CanExecute(parameter) ?? false;
        public void Execute(object parameter) => Less?.Execute(parameter);
    }

    private static void Wrap(AirfieldRow row)
    {
        try
        {
            if (row.LessCommand is Picker p) p.Changed();
            else row.LessCommand = new Picker(row, row.LessCommand);
        }
        catch (Exception e) { Failed(e); }
    }

    [HarmonyPatch(typeof(AirfieldRow), nameof(AirfieldRow.SelectedLoadout), MethodType.Setter)]
    internal static class RowPatch { static void Postfix(AirfieldRow __instance) => Wrap(__instance); }

    [HarmonyPatch(typeof(DeploymentViewModel), "Stepper")]
    internal static class StepperPatch { static void Postfix(AirfieldRow row) => Wrap(row); }

    [HarmonyPatch(typeof(XamlLoader), "Read")]
    internal static class ScreenPatch
    {
        private const string Box = "ItemsSource=\"{Binding Loadouts}\" SelectedItem=\"{Binding SelectedLoadout, Mode=TwoWay}\"";
        private const string Armed = "<TextBlock Grid.Column=\"4\" Text=\"{Binding SelectedLoadout}\"";
        private const string Width = "<ColumnDefinition Width=\"150\"/>";

        static void Postfix(string fileName, ref string __result)
        {
            if (fileName != "DeploymentScene.xaml" || __result == null) return;
            int row = __result.IndexOf("x:Key=\"AirRowBody\"", StringComparison.Ordinal), box = __result.IndexOf(Box, StringComparison.Ordinal), armed = __result.IndexOf(Armed, StringComparison.Ordinal);
            if (row < 0 || box < row || armed < box) { Plugin.Log.LogWarning("Loadout names: the deployment screen has changed; it shows the short keys."); return; }
            string head = __result.Substring(0, row), body = __result.Substring(row);
            body = body.Replace(Box, "ItemsSource=\"{Binding LessCommand.Names}\" SelectedIndex=\"{Binding LessCommand.Index, Mode=TwoWay}\"").Replace(Armed, "<TextBlock Grid.Column=\"4\" TextTrimming=\"CharacterEllipsis\" Text=\"{Binding LessCommand.Current}\"");
            int w = body.IndexOf(Width, StringComparison.Ordinal), end = body.IndexOf("LessCommand.Names", StringComparison.Ordinal);
            if (w >= 0 && w < end) body = body.Remove(w, Width.Length).Insert(w, "<ColumnDefinition Width=\"215\"/>");
            __result = head + body;
        }
    }
}
