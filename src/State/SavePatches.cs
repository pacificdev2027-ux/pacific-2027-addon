using System;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Pacific2027.State;

/// <summary>
/// Saves the add-on's state as a "pacific2027" property of the core's save JSON, and strips it out again
/// before the core parses a save, so the core never sees it. Saves made without the add-on load unchanged.
/// </summary>
internal static class SavePatches
{
    internal const string Key = "pacific2027";

    [HarmonyPatch]
    internal static class WritePatch
    {
        static MethodBase TargetMethod() =>
            AccessTools.GetDeclaredMethods(typeof(CampaignSave)).First(m => m.Name == "Write" && m.GetParameters().Length == 2);

        static void Postfix(CampaignState state, ref string __result)
        {
            try
            {
                if (!AddonState.TryGet(state, out var addon) || string.IsNullOrEmpty(__result)) return;
                var root = JObject.Parse(__result);
                root[Key] = JToken.Parse(addon.ToJson());
                __result = root.ToString(Formatting.None);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Could not add the Pacific 2027 state to the save (the core's save is kept as it was): " + ex);
            }
        }
    }

    [HarmonyPatch]
    internal static class ReadPatch
    {
        static MethodBase TargetMethod() =>
            AccessTools.GetDeclaredMethods(typeof(CampaignSave)).First(m => m.Name == "Read" && m.GetParameters().Length == 4);

        static void Prefix(ref string json, out AddonState __state)
        {
            __state = null;
            try
            {
                if (string.IsNullOrEmpty(json) || json.IndexOf(Key, StringComparison.Ordinal) < 0) return;
                var root = JObject.Parse(json);
                var prop = root.Property(Key);
                if (prop == null) return;
                __state = AddonState.FromJson(prop.Value.ToString(Formatting.None));
                prop.Remove();
                json = root.ToString(Formatting.None);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Could not read the Pacific 2027 state from the save; it starts fresh: " + ex.Message);
                __state = null;
            }
        }

        static void Postfix(CampaignState __result, AddonState __state)
        {
            if (__result != null && __state != null) AddonState.Attach(__result, SaveRecovery.Mended(__result, __state));
        }
    }
}
