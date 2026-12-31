using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// Radio calls are spoken one after another from a queue in which nothing ever goes stale, so in a busy fight, or at high game speed,
/// "Fox 3" came after the missile had hit. A call that has waited too long is now dropped. Warnings (abandon ship, hit, missile
/// inbound, bingo) are spoken first, only the newest of the same warning from the same unit, and are dropped later than the rest:
/// a battery under shell fire called "we're hit" every few seconds and held up everyone else. Only the voice: the text messages
/// are untouched. With the game's simultaneous voiceovers on, its own order applies and only the age limits are ours.
/// </summary>
[HarmonyPatch(typeof(VoiceMessage), nameof(VoiceMessage.OnUpdate))]
internal static class FreshRadio
{
    private const float RealSeconds = 4f;
    private const float UrgentSeconds = 8f;
    private const double GameSeconds = 20.0;
    private const int Urgent = 2;

    private static readonly FieldInfo Pending = AccessTools.Field(typeof(VoiceMessage), "_pendingMessages");
    private static readonly FieldInfo Clock = AccessTools.Field(typeof(VoiceMessage), "_voiceClock");
    private static readonly Type Call = AccessTools.Inner(typeof(VoiceMessage), "VoiceTransmission");
    private static readonly FieldInfo Submitted = AccessTools.Field(Call, "SubmittedAt");
    private static readonly FieldInfo Priority = AccessTools.Field(Call, "Priority");
    private static readonly FieldInfo Owner = AccessTools.Field(Call, "Owner");
    private static readonly FieldInfo Key = AccessTools.Field(Call, "Key");
    private static readonly FieldInfo Simultaneous = AccessTools.Field(typeof(VoiceMessage), "_simultaneousVoiceovers");
    private static readonly ConditionalWeakTable<object, object> Seen = new ConditionalWeakTable<object, object>();
    private static bool _failed;

    internal static bool Stale(int priority, float waited, double gameWaited) =>
        priority > Urgent ? waited > RealSeconds || gameWaited > GameSeconds : waited > UrgentSeconds;

    /// <summary>Warnings to the front in the order they came; of the same warning from the same unit only the newest stays.</summary>
    private static void WarningsFirst(IList waiting)
    {
        var said = new HashSet<string>();
        for (int i = waiting.Count - 1; i >= 0; i--)
            if ((int)Priority.GetValue(waiting[i]) <= Urgent && !said.Add(Owner.GetValue(waiting[i]) + "|" + Key.GetValue(waiting[i]))) waiting.RemoveAt(i);
        int front = 0;
        for (int i = 0; i < waiting.Count; i++)
        {
            var call = waiting[i];
            if ((int)Priority.GetValue(call) > Urgent) continue;
            if (i != front) { waiting.RemoveAt(i); waiting.Insert(front, call); }
            front++;
        }
    }

    static void Prefix(VoiceMessage __instance)
    {
        if (_failed || !Settings.FreshRadio.Value || VoiceMessage.Suspended) return;
        try
        {
            var waiting = (IList)Pending.GetValue(__instance);
            if (waiting.Count == 0) return;
            float clock = (float)Clock.GetValue(__instance);
            double now = GameTime.missionElapsedTime;
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                var call = waiting[i];
                double since = now;
                if (Seen.TryGetValue(call, out var t)) since = (double)t; else Seen.Add(call, now);
                if (Stale((int)Priority.GetValue(call), clock - (float)Submitted.GetValue(call), now - since)) waiting.RemoveAt(i);
            }
            if (waiting.Count > 1 && !(bool)Simultaneous.GetValue(__instance)) WarningsFirst(waiting);
        }
        catch (Exception e) { _failed = true; Plugin.Log.LogWarning("Fresh radio calls: " + e.GetBaseException().Message); }
    }
}
