using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Kit;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Noesis;
using SeaPower;

namespace Pacific2027.Map;

/// <summary>
/// Pictures for units whose mod ships none (e.g. the Korean P-3CK, rok_p-3c): when the core finds no
/// ui/profiles/&lt;unit&gt;.png, try (1) the campaign's own "unitImages" mapping ("profile:usn_p-3c"), (2) the same
/// type under other nations' prefixes (usn_p-3c for rok_p-3c), (3) the name with version suffixes trimmed
/// (usn_ssn_los_angeles_flt3_2026 → usn_ssn_los_angeles_flt3). The first picture the game can load is used.
/// </summary>
[HarmonyPatch(typeof(UnitImages), nameof(UnitImages.Profile))]
internal static class UnitPictures
{
    private static readonly string[] Prefixes =
    {
        "usn_", "usaf_", "usa_", "usmc_", "us_", "jmsdf_", "jasdf_", "jp_", "rok_", "ko_", "roc_", "raaf_", "ran_", "aus_",
        "rn_", "raf_", "plan_", "plaaf_", "planaf_", "pla_", "wp_", "rfn_", "su_", "fr_", "ger_", "nato_",
    };

    private static readonly Dictionary<string, TextureSource> Found = new Dictionary<string, TextureSource>();
    private static string _mappingFor;
    private static Dictionary<string, string> _mapping = new Dictionary<string, string>();

    static void Postfix(string unitIni, ref TextureSource __result)
    {
        if (__result != null || string.IsNullOrEmpty(unitIni)) return;
        try
        {
            string key = unitIni.ToLowerInvariant().Replace("/", "_");
            if (Found.TryGetValue(key, out var cached)) { __result = cached; return; }
            TextureSource tex = null;
            foreach (var candidate in Candidates(key))
            {
                tex = Singleton<ResourceLoader>.Instance.getNoesisTextureSourceResource("ui/profiles/" + candidate + ".png", suppressError: true, preMultipliedAlpha: true);
                if (tex != null) break;
            }
            Found[key] = tex;
            __result = tex;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Unit picture for " + unitIni + ": " + ex.Message); }
    }

    /// <summary>The unit's picture for the add-on's own screens; found the same way.</summary>
    internal static UnityEngine.Texture2D Texture(string unitIni)
    {
        if (string.IsNullOrEmpty(unitIni)) return null;
        string key = unitIni.ToLowerInvariant().Replace("/", "_");
        foreach (var c in new[] { key }.Concat(Candidates(key)))
        {
            var t = Singleton<ResourceLoader>.Instance.getTexture2dResource("ui/profiles/" + c + ".png", suppressError: true, preMultipliedAlpha: true);
            if (t != null) return t;
        }
        return null;
    }

    private static IEnumerable<string> Candidates(string unit)
    {
        var seen = new HashSet<string> { unit };
        IEnumerable<string> Yield(string c) { if (!string.IsNullOrEmpty(c) && seen.Add(c)) yield return c; }

        Mapping().TryGetValue(unit, out var mapped);
        if (mapped != null)
            foreach (var c in Yield(mapped.StartsWith("profile:") ? mapped.Substring(8) : mapped)) yield return c;

        // Trim version suffixes: a_b_c_d -> a_b_c -> a_b
        var parts = unit.Split('_');
        for (int n = parts.Length - 1; n >= 2; n--)
            foreach (var c in Yield(string.Join("_", parts.Take(n)))) yield return c;

        // Same type, other nations: rok_p-3c -> usn_p-3c, ...
        int us = unit.IndexOf('_');
        if (us > 0)
        {
            string type = unit.Substring(us + 1);
            var typeParts = type.Split('_');
            for (int n = typeParts.Length; n >= 1; n--)
            {
                string t = string.Join("_", typeParts.Take(n));
                foreach (var p in Prefixes)
                    foreach (var c in Yield(p + t)) yield return c;
            }
        }
    }

    private static Dictionary<string, string> Mapping()
    {
        var path = CampaignSession.Sim?.State?.Definition?.FilePath;
        if (path == _mappingFor) return _mapping;
        _mappingFor = path;
        _mapping = new Dictionary<string, string>();
        try
        {
            if (path != null && File.Exists(path) && JObject.Parse(File.ReadAllText(path))["unitImages"] is JObject map)
                foreach (var kv in map.Properties())
                    _mapping[kv.Name.ToLowerInvariant()] = ((string)kv.Value)?.ToLowerInvariant();
        }
        catch { }
        return _mapping;
    }
}
