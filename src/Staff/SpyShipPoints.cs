using System.Collections.Generic;
using System.Reflection.Emit;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Staff;

/// <summary>
/// The core pays 1 point and 5 renown for a sunk spy ship (AGI), which nobody notices. The campaign's "spyShipPoints" and "spyShipRenown" set the
/// player's pay instead; the amounts are swapped where they are used, so the report and the message name them too.
/// </summary>
[HarmonyPatch(typeof(Battles), nameof(Battles.SpiesSunk))]
internal static class SpyShipPoints
{
    private static string _file;
    private static int? _points, _renown;

    internal static (int? Points, int? Renown) Read(string json)
    {
        var o = JObject.Parse(json);
        return ((int?)o["spyShipPoints"], (int?)o["spyShipRenown"]);
    }

    private static void Load()
    {
        var path = CampaignSession.Sim?.State?.Definition?.FilePath;
        if (path == null || path == _file) return;
        _file = path; _points = _renown = null;
        try { (_points, _renown) = Read(System.IO.File.ReadAllText(path)); }
        catch (System.Exception e) { Plugin.Log.LogWarning("Points for spy ships: " + e.Message); }
    }

    internal static int Points(bool player) { Load(); return player && _points is int p ? p : SpyShips.PointsFor(player); }

    internal static int Renown() { Load(); return _renown ?? SpyShips.Renown; }

    internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        var points = AccessTools.Method(typeof(SpyShips), nameof(SpyShips.PointsFor));
        var renown = AccessTools.PropertyGetter(typeof(SpyShips), nameof(SpyShips.Renown));
        int done = 0;
        foreach (var c in code)
        {
            if (c.Calls(points)) { c.opcode = OpCodes.Call; c.operand = AccessTools.Method(typeof(SpyShipPoints), nameof(Points)); done |= 1; }
            else if (c.Calls(renown)) { c.opcode = OpCodes.Call; c.operand = AccessTools.Method(typeof(SpyShipPoints), nameof(Renown)); done |= 2; }
            yield return c;
        }
        if (done != 3) Plugin.Log?.LogWarning("Points for spy ships: the core's own amounts were not found, so they stay.");
    }
}
