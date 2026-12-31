using HarmonyLib;
using SeaPower;

namespace Pacific2027.Map;

/// <summary>
/// The flags come from one settings file, that of the last mod in the list which brings one. Some of those know Taiwan only as
/// "Taiwan", while the ships and the campaign say "RoC": such a ship showed the red MISSING picture. A flag missing under one
/// name is taken from the other.
/// </summary>
[HarmonyPatch(typeof(UI_Parameters), nameof(UI_Parameters.GeneralUI_ReadUIParameters))]
internal static class MissingFlags
{
    private static readonly string[][] SameNation = { new[] { "roc", "taiwan" } };

    static void Postfix()
    {
        try
        {
            // the game's own table, not the property: that one reads the file again when it is empty
            var flags = AccessTools.Field(typeof(UI_Parameters), "_nationToFlagDictionary")?.GetValue(null) as System.Collections.IDictionary;
            Share(flags);
            Share(AccessTools.Field(typeof(UI_Parameters), "_nationToMilitaryMastFlagDictionary")?.GetValue(null) as System.Collections.IDictionary);
            Share(AccessTools.Field(typeof(UI_Parameters), "_nationToCivilMastFlagDictionary")?.GetValue(null) as System.Collections.IDictionary);
        }
        catch (System.Exception e) { Plugin.Log.LogWarning("Flags: " + e.Message); }
    }

    private static void Share(System.Collections.IDictionary table)
    {
        if (table == null) return;
        foreach (var names in SameNation)
        {
            object known = null;
            foreach (var n in names) if (known == null && table.Contains(n)) known = table[n];
            if (known == null) continue;
            foreach (var n in names) if (!table.Contains(n) || table[n] == null) table[n] = known;
        }
    }
}
