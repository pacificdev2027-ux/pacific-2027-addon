using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Start;
using HarmonyLib;
using Noesis;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// What your commander's choices do to the war (about 5 % each). Branch from the career screen; two strengths (the career
/// screen's, and a second picked in the Staff window); one flaw (the career screen's), which must be picked. In co-op each
/// guest adds a strength and a flaw of their own (Coop/Officers.cs). The core treats a player's character
/// as role-play only: these are the add-on's effects, on prices, missiles, interceptors, production, logistics and intel.
/// </summary>
internal static class CommanderEffects
{
    internal const double Step = 0.05;

    internal sealed class Effect
    {
        public string Id, Name, Kind, Text;
    }

    internal static readonly Effect[] Branches =
    {
        new Effect { Id = "surface", Name = "Surface Warfare", Kind = "branch", Text = "Surface ships 5% cheaper; ships' interceptors (SM-2/3/6, ESSM) 5% more likely to kill." },
        new Effect { Id = "aviator", Name = "Naval Aviator", Kind = "branch", Text = "Aircraft 5% cheaper to buy; standing air patrols search 5% farther." },
        new Effect { Id = "submariner", Name = "Submariner", Kind = "branch", Text = "Submarines 5% cheaper; our cruise missiles (Tomahawk and kin) 5% more accurate." },
        new Effect { Id = "asw", Name = "ASW Specialist", Kind = "branch", Text = "Patrol aircraft and ASW helicopters 5% cheaper; submarine-hunting intents send one more group." },
    };

    internal static readonly Effect[] Strengths =
    {
        new Effect { Id = "aggressive", Name = "Aggressive", Kind = "strength", Text = "Our missiles 5% more accurate." },
        new Effect { Id = "cautious", Name = "Cautious", Kind = "strength", Text = "All our interceptors 5% more likely to kill." },
        new Effect { Id = "cool_head", Name = "Cool head", Kind = "strength", Text = "Enemy missiles 5% less accurate against us (decoys, emission control)." },
        new Effect { Id = "opportunist", Name = "Opportunist", Kind = "strength", Text = "Rush orders for munitions 5% cheaper." },
        new Effect { Id = "methodical", Name = "Methodical", Kind = "strength", Text = "Production increases reach the factories in 2 days instead of 3." },
        new Effect { Id = "night_fighter", Name = "Night fighter", Kind = "strength", Text = "Enemy interceptors 5% less likely to stop our missiles." },
        new Effect { Id = "weather_wise", Name = "Weather-wise", Kind = "strength", Text = "Our satellite passes come 5% more often." },
        new Effect { Id = "aviation_enthusiast", Name = "Aviation enthusiast", Kind = "strength", Text = "Aircraft 5% cheaper to buy." },
        new Effect { Id = "missile_adherent", Name = "Missile adherent", Kind = "strength", Text = "Missile and interceptor factories make 5% more." },
        new Effect { Id = "logistician", Name = "Logistician", Kind = "strength", Text = "Munitions upkeep 5% lower; supply convoys 5% cheaper." },
        new Effect { Id = "convoy_man", Name = "Convoy man", Kind = "strength", Text = "Supply convoys 5% cheaper." },
        new Effect { Id = "naval_lineage", Name = "Naval lineage", Kind = "strength", Text = "Major surface combatants (destroyers and up) 5% cheaper." },
        new Effect { Id = "career_officer", Name = "Career officer", Kind = "strength", Text = "No add-on effect (the game's own: renown)." },
        new Effect { Id = "media_personality", Name = "Media personality", Kind = "strength", Text = "No add-on effect (the game's own: war will)." },
    };

    internal static readonly Effect[] Flaws =
    {
        new Effect { Id = "reckless", Name = "Reckless", Kind = "flaw", Text = "All our interceptors 5% less likely to kill (defence neglected)." },
        new Effect { Id = "hesitant", Name = "Hesitant", Kind = "flaw", Text = "Production changes take a day longer to reach the factories." },
        new Effect { Id = "glory_seeker", Name = "Glory seeker", Kind = "flaw", Text = "Escorts and support ships 5% more expensive (capital ships first)." },
        new Effect { Id = "poor_planner", Name = "Poor planner", Kind = "flaw", Text = "Munitions upkeep 5% higher." },
        new Effect { Id = "political", Name = "Political", Kind = "flaw", Text = "Supply convoys 5% more expensive." },
        new Effect { Id = "rigid", Name = "Rigid", Kind = "flaw", Text = "Your staff re-plans intents half as often." },
        new Effect { Id = "old_guard", Name = "Old guard", Kind = "flaw", Text = "The newest classes (shipyard tier 4 and up) 5% more expensive." },
        new Effect { Id = "craven", Name = "Craven", Kind = "flaw", Text = "Our missiles 5% less accurate (fired from too far)." },
        new Effect { Id = "caustic", Name = "Caustic", Kind = "flaw", Text = "Allies' units (other navies of our side) 5% more expensive." },
    };

    private static CampaignState State => CampaignSession.Sim?.State;

    internal static string Background(CampaignState s) => s?.Player?.Background;

    internal static IEnumerable<string> StrengthIds(CampaignState s)
    {
        if (s?.Player?.Trait != null) yield return s.Player.Trait;
        if (s != null && AddonState.TryGet(s, out var addon) && addon.SecondStrength != null && addon.SecondStrength != s.Player?.Trait) yield return addon.SecondStrength;
    }

    internal const string CampaignId = "local.pacific_2027";

    /// <summary>Pacific 2027 and the campaigns made with new-campaign.ps1 (ids starting "p27.").</summary>
    internal static bool IsOurs(string id) => id != null && (id == CampaignId || id.StartsWith("p27.", StringComparison.Ordinal));

    internal static bool Has(CampaignState s, string id) =>
        s?.Player != null && IsOurs(s.Definition?.id) && (Background(s) == id || s.Player.Flaw == id || StrengthIds(s).Contains(id) || Coop.Officers.Traits(s).Contains(id));

    private static bool Player(CampaignState s, string side) => s != null && side != null && s.IsPlayerSide(side);

    // ---------------- the multipliers ----------------

    /// <summary>Hit chance of a salvo fired by <paramref name="side"/>.</summary>
    internal static double Accuracy(string side, Missiles.PoolDef pool)
    {
        var s = State;
        if (s == null) return pool.Accuracy;
        double f = 1;
        if (Player(s, side))
        {
            if (Has(s, "aggressive")) f += Step;
            if (Has(s, "craven")) f -= Step;
            if (Has(s, "submariner") && pool.Kind == "cruise") f += Step;
        }
        else if (Has(s, "cool_head")) f -= Step;
        return Math.Min(0.99, pool.Accuracy * f);
    }

    /// <summary>Kill-chance factor for an interceptor of <paramref name="side"/> (a ship's or not) against a salvo of <paramref name="shooterSide"/>.</summary>
    internal static double PkFactor(string side, bool ship, string shooterSide)
    {
        var s = State;
        if (s == null) return 1;
        double f = 1;
        if (Player(s, side))
        {
            if (Has(s, "cautious")) f += Step;
            if (Has(s, "reckless")) f -= Step;
            if (ship && Has(s, "surface")) f += Step;
        }
        else if (Player(s, shooterSide) && Has(s, "night_fighter")) f -= Step;
        return f;
    }

    internal static double OutputFactor(string side) { var s = State; return Player(s, side) && Has(s, "missile_adherent") ? 1 + Step : 1; }

    internal static double UpkeepFactor(string side)
    {
        var s = State;
        if (!Player(s, side)) return 1;
        return 1 - (Has(s, "logistician") ? Step : 0) + (Has(s, "poor_planner") ? Step : 0);
    }

    internal static double RushFactor(string side) { var s = State; return Player(s, side) && Has(s, "opportunist") ? 1 - Step : 1; }

    /// <summary>Days for a production increase to reach the factories.</summary>
    internal static double RaiseDays(string side, double normal)
    {
        var s = State;
        if (!Player(s, side)) return normal;
        return normal - (Has(s, "methodical") ? 1 : 0) + (Has(s, "hesitant") ? 1 : 0);
    }

    internal static double LowerDays(string side, double normal) { var s = State; return Player(s, side) && Has(s, "hesitant") ? normal + 1 : normal; }

    internal static double ConvoyFactor(string side)
    {
        var s = State;
        if (!Player(s, side)) return 1;
        return 1 - (Has(s, "logistician") ? Step : 0) - (Has(s, "convoy_man") ? Step : 0) + (Has(s, "political") ? Step : 0);
    }

    internal static double SatelliteFactor(string side) { var s = State; return Player(s, side) && Has(s, "weather_wise") ? 1 - Step : 1; }

    internal static double PatrolRangeFactor() { var s = State; return Has(s, "aviator") ? 1 + Step : 1; }

    internal static int ExtraHuntGroups() => Has(State, "asw") ? 1 : 0;

    internal static bool Rigid() => Has(State, "rigid");

    /// <summary>Price factor for a shipyard entry of the player's side.</summary>
    internal static double PriceFactor(CampaignSim sim, CatalogueEntry e)
    {
        var s = sim.State;
        if (e == null || !Player(s, e.side)) return 1;
        double f = 1;
        bool sub = false, mpa = false, carrier = false, major = false;
        try
        {
            if (e.aircraft)
            {
                var a = sim.Catalog.Aircraft(e.unit);
                mpa = a != null && (a.HasRole("MPA") || a.HasRole("ASW"));
            }
            else if (!e.ground)
            {
                sub = sim.Catalog.IsSubmarine(e.unit);
                var ship = sim.Catalog.Ship(e.unit);
                carrier = ship != null && (ship.HasRole("Carrier") || ship.HasRole("CVS") || ship.HasRole("LHD") || ship.HasRole("LHA"));
                major = ship != null && !sub && (carrier || ship.HasRole("CG") || ship.HasRole("DDG") || ship.HasRole("Cruiser") || ship.HasRole("Destroyer") || e.tier >= 2);
            }
        }
        catch { }
        if (e.aircraft)
        {
            if (Has(s, "aviator")) f -= Step;
            if (Has(s, "aviation_enthusiast")) f -= Step;
            if (mpa && Has(s, "asw")) f -= Step;
        }
        else if (!e.ground)
        {
            if (sub && Has(s, "submariner")) f -= Step;
            if (!sub && Has(s, "surface")) f -= Step;
            if (major && Has(s, "naval_lineage")) f -= Step;
            if (!carrier && !major && Has(s, "glory_seeker")) f += Step;
        }
        if (e.tier >= 4 && Has(s, "old_guard")) f += Step;
        string navy = s.Player?.Nation;
        if (navy != null && e.nation != null && e.nation != navy && Has(s, "caustic")) f += Step;
        return f;
    }

    [HarmonyPatch(typeof(Shipyards), nameof(Shipyards.CostOf), new[] { typeof(CatalogueEntry) })]
    internal static class PricePatch
    {
        static void Postfix(Shipyards __instance, CatalogueEntry entry, ref int __result)
        {
            try
            {
                var sim = CampaignSession.Sim;
                if (sim == null || __result <= 0) return;
                double f = PriceFactor(sim, entry);
                if (Math.Abs(f - 1) > 1e-9) __result = Math.Max(1, (int)Math.Round(__result * f));
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Commander price effects: " + ex.Message); }
        }
    }

    /// <summary>
    /// The Officer step of a new campaign shows what the chosen branch, strength and flaw do. The core calls the last two
    /// "for the story only", which is not so in our campaigns.
    /// </summary>
    [HarmonyPatch]
    internal static class CareerScreenPatch
    {
        private static readonly WeakReference<CareerSetupViewModel> Shown = new WeakReference<CareerSetupViewModel>(null);
        // Kept firmly: Noesis hands out short-lived wrappers, so a weak reference to one is lost at once.
        private static TextBlock _effects, _note;
        private static string _coreNote;

        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in new[] { "ChooseBackground", "Character" })
                yield return AccessTools.Method(typeof(CareerSetupViewModel), name) ?? throw new MissingMethodException(nameof(CareerSetupViewModel), name);
        }

        static void Postfix(CareerSetupViewModel __instance)
        {
            Shown.SetTarget(__instance);
            if (Demands(__instance))
            {
                var none = __instance.Flaws.Rows.First(r => r.Id == "");
                none.Name = "Pick a flaw"; none.Enabled = false;
            }
            Update();
            __instance.OnChanged("CanStart"); // the Next button looks again
        }

        /// <summary>This campaign wants a commander with a flaw, and there are some to pick.</summary>
        private static bool Demands(CareerSetupViewModel vm) =>
            Settings.FlawRequired.Value && vm?.Flaws != null && IsOurs(vm._campaign?.id) && vm.Flaws.Rows.Any(r => r.Id == "") && vm.Flaws.Rows.Any(r => r.Id != "" && r.Enabled);

        internal static bool Wanting(CareerSetupViewModel vm) => Demands(vm) && vm._flaw == null;

        internal static void Update()
        {
            try
            {
                if (!Shown.TryGetTarget(out var vm) || _effects == null) return;
                bool ours = IsOurs(vm._campaign?.id);
                _note.Text = ours ? "with real effects in this campaign" : _coreNote;
                var chosen = Branches.Where(x => x.Id == vm._background).Concat(Strengths.Where(x => x.Id == vm._strength)).Concat(Flaws.Where(x => x.Id == vm._flaw));
                _effects.Text = "In this campaign\n" + string.Join("\n", chosen.Select(x => x.Name + ": " + x.Text))
                               + (Wanting(vm) ? "\nPick a flaw to go on." : "")
                               + "\nYou pick a second strength in the Staff window (Your commander) once the war starts.";
                _effects.Visibility = ours ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Officer step: " + ex.Message); }
        }

        /// <summary>The Officer step is done only with a flaw; also when a new strength has just ruled out the one picked.</summary>
        [HarmonyPatch(typeof(StartScreenViewModel), "Right")]
        internal static class StepPatch
        {
            static void Postfix(StartScreenViewModel __instance, StartPage page, ref bool __result)
            {
                if (__result && page == StartPage.Officer && Wanting(__instance.Setup)) __result = false;
            }
        }

        [HarmonyPatch(typeof(StartScreenViewModel), nameof(StartScreenViewModel.Sum), MethodType.Getter)]
        internal static class SumPatch
        {
            static void Postfix(StartScreenViewModel __instance, ref string __result)
            {
                if (__instance.Page == StartPage.Officer && Wanting(__instance.Setup)) __result = "Pick a flaw for your commander";
            }
        }

        [HarmonyPatch(typeof(XamlLoader), nameof(XamlLoader.Load))]
        internal static class ViewPatch
        {
            static void Postfix(string fileName, FrameworkElement __result)
            {
                if (fileName != "OfficerStep.xaml" || __result == null) return;
                try
                {
                    var note = Intent.IntentPanelPatches.Find(__result, e => e is TextBlock t && t.Text == "for the story only") as TextBlock;
                    if (!((note?.Parent as FrameworkElement)?.Parent is Panel page)) { Plugin.Log.LogWarning("Officer step: no character section"); return; }
                    _coreNote = note.Text;
                    var effects = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 14, 0, 0) };
                    page.Children.Add(effects);
                    _note = note;
                    _effects = effects;
                    Update();
                }
                catch (Exception ex) { Plugin.Log.LogWarning("Officer step: " + ex.Message); }
            }
        }
    }

    /// <summary>Lines for the Staff window: what each of your choices does.</summary>
    internal static List<string> Summary(CampaignState s)
    {
        var lines = new List<string>();
        if (s?.Player == null) { lines.Add("No commander of yours in this campaign."); return lines; }
        var b = Branches.FirstOrDefault(x => x.Id == s.Player.Background);
        lines.Add("BRANCH  " + (b == null ? "none" : $"{b.Name}: {b.Text}"));
        foreach (var id in StrengthIds(s))
        {
            var e = Strengths.FirstOrDefault(x => x.Id == id);
            lines.Add("STRENGTH  " + (e == null ? id + ": no add-on effect." : $"{e.Name}: {e.Text}"));
        }
        var fl = Flaws.FirstOrDefault(x => x.Id == s.Player.Flaw);
        lines.Add("FLAW  " + (fl == null ? (s.Player.Flaw ?? "none") : $"{fl.Name}: {fl.Text}"));
        lines.AddRange(Coop.Officers.Lines(s));
        return lines;
    }
}
