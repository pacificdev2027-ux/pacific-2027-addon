using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Staff;

/// <summary>
/// Diagnostics: the game shows a bare "MISSING TEXT" when a screen looks up a language key that no language file
/// has (the lookup itself logs nothing). Each such key is written to the log once, so the missing name can be added.
/// </summary>
[HarmonyPatch]
internal static class MissingTextLog
{
    private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);

    static MethodBase TargetMethod() =>
        AccessTools.PropertyGetter(typeof(DictionaryWithFallbacks<string, string>), "Item");

    static void Postfix(object key, object __result)
    {
        try
        {
            if (!(__result is string s) || s != "MISSING TEXT" || !(key is string k)) return;
            lock (Seen)
                if (Seen.Add(k)) Plugin.Log.LogWarning($"Missing text: no language entry for key '{k}'.");
        }
        catch (Exception) { }
    }
}
