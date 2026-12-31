using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Missiles;

/// <summary>
/// What each carrier may hold of the scarce air-launched missiles (JSM, LRASM, YJ-15...), from the campaign's
/// "strikes.airDecks". The mods' files price such a missile only in general ammunition points, so a ship could turn her
/// whole magazine into them (an LHD flew 120 JSMs off in one battle). Each group of missiles ("airGroup" of a pool, or "strikes.airGroups") becomes
/// one more counted category of the ship's magazine, beside the points: DCM keeps the count in the campaign and hands it to
/// the battle, and the game counts it there. Ships not listed hold "airDeckDefault" of each group their aircraft carry.
/// Airfields are not touched: they have no such category.
/// </summary>
internal static class DeckMissiles
{
    private sealed class Book
    {
        public string Path;
        public IUnitCatalog Catalog;
        public MissileData Data;
        public readonly ConcurrentDictionary<string, (DeckMagazine Own, DeckMagazine Deck)> Decks = new ConcurrentDictionary<string, (DeckMagazine, DeckMagazine)>();
    }

    private static volatile Book _book;
    private static bool _logged;

    private static void Failed(string where, Exception ex)
    {
        if (!_logged) Plugin.Log.LogWarning($"Carrier missile limits ({where}): {ex}");
        _logged = true;
    }

    private static Book Now => Settings.CarrierMissileLimits.Value ? _book : null;

    private static string GroupOf(Book book, string ammo) =>
        ammo != null && book.Data.AirGroups.TryGetValue(ammo, out var g) ? g : null;

    /// <summary>The counted missiles among these weapons, by group.</summary>
    private static Dictionary<string, int> Groups(Book book, IEnumerable<KeyValuePair<string, int>> weapons)
    {
        var found = new Dictionary<string, int>();
        foreach (var w in weapons ?? Enumerable.Empty<KeyValuePair<string, int>>())
            if (w.Value > 0 && GroupOf(book, w.Key) is string g)
                found[g] = (found.TryGetValue(g, out var n) ? n : 0) + w.Value;
        return found;
    }

    [HarmonyPatch(typeof(CampaignSim), MethodType.Constructor, typeof(CampaignState), typeof(DynamicCampaignMod.Core.Geo.NavGrid), typeof(IUnitCatalog))]
    internal static class BindPatch
    {
        static void Prefix(CampaignState state, IUnitCatalog catalog)
        {
            try
            {
                string path = state?.Definition?.FilePath;
                var old = _book;
                if (old != null && old.Path == path && ReferenceEquals(old.Catalog, catalog)) return;
                var data = MissileData.For(path);
                _book = data == null || data.AirGroups.Count == 0 || data.AirDecks.Count == 0 ? null : new Book { Path = path, Catalog = catalog, Data = data };
            }
            catch (Exception ex) { _book = null; Failed("campaign", ex); }
        }
    }

    /// <summary>The ship's magazine with its counted missiles.</summary>
    [HarmonyPatch(typeof(CarrierWings), nameof(CarrierWings.Capacity))]
    internal static class CapacityPatch
    {
        static void Postfix(ShipSpec spec, Hull hull, ref DeckMagazine __result)
        {
            var book = Now;
            if (book == null || spec?.IniName == null || hull == null || __result == null) return;
            try
            {
                string key = spec.IniName + "|" + hull.Name + "|" + hull.Variant;
                if (!book.Decks.TryGetValue(key, out var known) || !ReferenceEquals(known.Own, __result))
                    book.Decks[key] = known = (__result, Make(book, spec, hull, __result));
                __result = known.Deck;
            }
            catch (Exception ex) { Failed("magazine", ex); }
        }

        private static DeckMagazine Make(Book book, ShipSpec spec, Hull hull, DeckMagazine own)
        {
            var listed = book.Data.AirDeckFor(spec.IniName, hull.Name);
            var deck = new DeckMagazine { Points = listed != null && listed.MaxPoints > 0 ? Math.Min(own.Points, listed.MaxPoints) : own.Points };
            foreach (var s in own.Stores) deck.Stores[s.Key] = s.Value;
            foreach (var type in CarrierWings.Full(spec, hull).Where(g => g.Count > 0).Select(g => g.Aircraft).Distinct())
                foreach (var loadout in book.Catalog.Aircraft(type)?.Loadouts ?? new List<LoadoutSpec>())
                    foreach (var g in Groups(book, loadout.Weapons).Keys)
                        deck.Stores[g] = listed != null && listed.Stores.TryGetValue(g, out var n) ? n : book.Data.AirDeckDefaultFor(g);
            return deck;
        }
    }

    /// <summary>A loadout costs its counted missiles as well as its points.</summary>
    [HarmonyPatch(typeof(CarrierWings), nameof(CarrierWings.Cost))]
    internal static class CostPatch
    {
        static void Postfix(IEnumerable<KeyValuePair<string, int>> weapons, WingDraw __result)
        {
            var book = Now;
            if (book == null || __result == null) return;
            foreach (var g in Groups(book, weapons))
                __result.Stores[g.Key] = (__result.Stores.TryGetValue(g.Key, out var n) ? n : 0) + g.Value;
        }
    }

    /// <summary>An airfield's flights ready at the start of a battle must not give the field a count of its own.</summary>
    [HarmonyPatch(typeof(BattleFields), nameof(BattleFields.AddReady))]
    internal static class FieldPatch
    {
        static void Postfix(FieldMagazine magazine)
        {
            var book = Now;
            if (book == null || magazine == null) return;
            foreach (var g in book.Data.AirGroups.Values.Distinct()) { magazine.Stores.Remove(g); magazine.FullStores.Remove(g); }
        }
    }

    /// <summary>Resupply knows which of a base's stores the counted missiles come from.</summary>
    [HarmonyPatch(typeof(CarrierWings), "Mix")]
    internal static class RefillPatch
    {
        static void Postfix(IUnitCatalog catalog, ShipSpec spec, Hull hull, ref (Dictionary<string, (double Share, double PointsPerRound)> Points, Dictionary<string, string> Categories) __result)
        {
            var book = Now;
            if (book == null || __result.Categories == null) return;
            try
            {
                foreach (var (type, count) in CarrierWings.Full(spec, hull))
                    foreach (var loadout in catalog.Aircraft(type)?.Loadouts ?? new List<LoadoutSpec>())
                        foreach (var w in loadout.Weapons)
                        {
                            if (w.Value <= 0 || !(GroupOf(book, w.Key) is string g) || __result.Categories.ContainsKey(g)) continue;
                            var c = SupplyClasses.Of(catalog.Weapon(w.Key), aircraft: true);
                            if (c != SupplyClass.None) __result.Categories[g] = SupplyClasses.Key(c);
                        }
            }
            catch (Exception ex) { Failed("resupply", ex); }
        }
    }

    /// <summary>Running out of one missile alone does not send a carrier home to rearm.</summary>
    [HarmonyPatch(typeof(CarrierWings), nameof(CarrierWings.MagazineLowest))]
    internal static class LowestPatch
    {
        static void Postfix(ShipSpec spec, Hull hull, ref double __result)
        {
            var book = Now;
            var deck = book == null ? null : CarrierWings.Capacity(spec, hull);
            if (deck == null) return;
            var counted = new HashSet<string>(book.Data.AirGroups.Values);
            __result = deck.Stores.Where(s => s.Value > 0 && !counted.Contains(s.Key))
                .Select(s => (double)CarrierWings.StoreOf(spec, hull, s.Key) / s.Value).Append(CarrierWings.MagazineLevel(spec, hull)).Min();
        }
    }

    /// <summary>A full magazine is left out of the battle's file, which then reads the ship's own: ours has to be written.</summary>
    [HarmonyPatch(typeof(CarrierWings), nameof(CarrierWings.DeckKeys))]
    internal static class BattlePatch
    {
        static void Postfix(ShipSpec spec, Hull hull, List<(string Key, string Value)> __result)
        {
            var book = Now;
            if (book == null || __result == null || __result.Count > 0 || spec == null || hull == null) return;
            try
            {
                var deck = CarrierWings.Tracked(spec, hull) ? CarrierWings.Capacity(spec, hull) : null;
                if (deck == null || ReferenceEquals(deck, spec.DeckOf(hull.Variant))) return;
                string points = Math.Floor(deck.Points).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                __result.Add(("FlightDeck_AmmoCapacity", points + "/" + points));
                var stores = deck.Stores.OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
                if (stores.Count == 0) return;
                __result.Add(("FlightDeck_NumberOfAccountableAmmunitionCategories", stores.Count.ToString()));
                for (int i = 0; i < stores.Count; i++)
                    __result.Add(($"FlightDeck_AccountableAmmunitionCategory_{i + 1}", $"{stores[i].Key},{stores[i].Value}/{stores[i].Value}"));
            }
            catch (Exception ex) { Failed("battle", ex); }
        }
    }

    private sealed class LastMark { public (int Frame, int Kinds, int Counts) At = (-1, 0, 0); public Book Book; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FlightDeck, LastMark> Marked =
        new System.Runtime.CompilerServices.ConditionalWeakTable<FlightDeck, LastMark>();

    /// <summary>In the battle, the loadouts on a deck that counts these missiles need them; the game does the rest.</summary>
    private static void Mark(FlightDeck deck)
    {
        var book = Now;
        if (book == null || deck?._vehiclesOnBoard == null || deck._accountableAmmunition == null) return;
        // Asked for hundreds of times in one frame by the battle AI's look at its airfields: once a frame is enough while the deck holds the same.
        int kinds = 0;
        foreach (var type in deck._vehiclesOnBoard) kinds += type._loadouts.Count + 1;
        var mark = (UnityEngine.Time.frameCount, kinds, deck._accountableAmmunition.Count);
        var last = Marked.GetOrCreateValue(deck);
        if (last.At == mark && ReferenceEquals(last.Book, book)) return;
        last.At = mark; last.Book = book;
        foreach (var type in deck._vehiclesOnBoard)
            foreach (var loadout in type._loadouts)
                foreach (var g in Groups(book, loadout.AmmunitionAmounts))
                    if (deck._accountableAmmunition.ContainsKey(g.Key)) loadout._accountableAmmunition[g.Key] = g.Value;
    }

    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.UpdateLoadoutsAvailability))]
    internal static class AvailablePatch
    {
        static void Prefix(FlightDeck __instance)
        {
            try { Mark(__instance); }
            catch (Exception ex) { Failed("deck", ex); }
        }
    }

    /// <summary>Missiles brought back go into the count again (the game returns only their points).</summary>
    private static void Back(FlightDeck deck, Dictionary<string, int> missiles)
    {
        if (deck == null || missiles == null) return;
        bool any = false;
        foreach (var g in missiles)
            if (deck._accountableAmmunition.TryGetValue(g.Key, out var n)) { deck._accountableAmmunition[g.Key] = n + g.Value; any = true; }
        if (any) deck.UpdateLoadoutsAvailability();
    }

    [HarmonyPatch(typeof(DeSpawn), nameof(DeSpawn.onEnter))]
    internal static class LandedPatch
    {
        static void Prefix(DeSpawn __instance, out Dictionary<string, int> __state)
        {
            __state = null;
            var book = Now;
            try { if (book != null) __state = Groups(book, __instance._flightDeckTask?.Vehicle?.AmmunitionAmountDictionary); }
            catch (Exception ex) { Failed("landing", ex); }
        }

        static void Postfix(DeSpawn __instance, Dictionary<string, int> __state)
        {
            try { Back(__instance._flightDeckTask?._flightDeck, __state); }
            catch (Exception ex) { Failed("landing", ex); }
        }
    }

    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.RecoverAll))]
    internal static class RecoverAllPatch
    {
        static void Prefix(FlightDeck __instance, ObjectBase ____baseObject, bool departing, out Dictionary<string, int> __state)
        {
            __state = null;
            var book = Now;
            if (book == null || (object)____baseObject == null) return;
            try
            {
                __state = Groups(book, ____baseObject._childAircraft
                    .Where(a => a != null && !a.IsDestroyed && (!departing || (!a._externalDestructionNotified && (a is Aircraft { _isInFlight: false } || a is Helicopter { _isInFlight: false }))))
                    .SelectMany(a => a.AmmunitionAmountDictionary).ToList());
            }
            catch (Exception ex) { Failed("recovery", ex); }
        }

        static void Postfix(FlightDeck __instance, Dictionary<string, int> __state)
        {
            try { Back(__instance, __state); }
            catch (Exception ex) { Failed("recovery", ex); }
        }
    }
}
