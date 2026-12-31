using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using SeaPower;
using SeaPower.LiveMap;
using SeapowerUI;

namespace Pacific2027.Battle;

/// <summary>A switch of ours in the battle map's own list of layers. Its state is kept in our settings.</summary>
internal sealed class BattleLayerSwitch
{
    private readonly int _number;
    private static readonly List<BattleLayerSwitch> All = new List<BattleLayerSwitch>();
    private readonly string _key, _words, _tip;
    private readonly Func<ConfigEntry<bool>> _setting;
    private readonly Action _changed;
    private SeapowerUI.MapLayer _made;

    internal BattleLayerSwitch(int number, string key, string words, string tip, Func<ConfigEntry<bool>> setting, Action changed)
    {
        _number = number; _key = key; _words = words; _tip = tip; _setting = setting; _changed = changed;
        All.Add(this);
    }

    /// <summary>Our switches that are in the list now, with what each one's tooltip says.</summary>
    internal static IEnumerable<(SeapowerUI.MapLayer Layer, string Tip)> Tips() => All.Where(s => s._made != null).Select(s => (s._made, s._tip));

    /// <summary>Puts the switch there if it is missing, and sets it as our settings have it.</summary>
    internal void Add()
    {
        var state = MapDisplayState.Tactical;
        if (_made != null && state.Layers.Contains(_made))
        {
            if (_made.Visible != _setting().Value) _made.Visible = _setting().Value;
            return;
        }
        var words = Singleton<LanguageResourceHandler>.Instance;
        words.LanguageDictionary[(string)AccessTools.Method(typeof(LanguageResourceHandler), "buildKey").Invoke(words, new object[] { "MapLayers", _key })] = _words;
        var entry = Activator.CreateInstance(AccessTools.Inner(typeof(GizmoLayerManager), "Entry"), _number, _key, true);
        var made = (SeapowerUI.MapLayer)typeof(SeapowerUI.MapLayer).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .Invoke(new[] { state, entry, _setting().Value });
        made.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != "Visible") return;
            _setting().Value = made.Visible;
            _changed();
        };
        _made = made;
        state.Layers.Insert(0, made);
    }
}
