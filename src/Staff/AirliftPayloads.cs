using System;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Staff;

/// <summary>
/// The core knows the payload of only a few transports (the C-141 at 30 t, anything else 15 t). The campaign's
/// "airliftPayloads" table (tonnes per airframe) gives the real loads: C-17A 77 t, Y-20 66 t, Il-76 48 t, KC-130J 19 t.
/// </summary>
[HarmonyPatch(typeof(Airlift), nameof(Airlift.PayloadT))]
internal static class AirliftPayloadPatch
{
    private static string _file;
    private static JObject _table;

    static void Postfix(string unitIni, ref double __result)
    {
        try
        {
            var path = CampaignSession.Sim?.State?.Definition?.FilePath;
            if (path == null || unitIni == null) return;
            if (path != _file)
            {
                _file = path;
                _table = JObject.Parse(System.IO.File.ReadAllText(path))["airliftPayloads"] as JObject;
            }
            if (_table?[unitIni] is JToken t && t.Type is JTokenType.Integer or JTokenType.Float) __result = (double)t;
        }
        catch (Exception ex) { _table = null; Plugin.Log.LogWarning("Airlift payloads: " + ex.Message); }
    }
}
