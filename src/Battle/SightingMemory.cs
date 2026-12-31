using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using Unity.Collections;
using Unity.Entities;

namespace Pacific2027.Battle;

/// <summary>
/// The game compares every new sighting with every unit it knows, mods included, to find which it could be: about 25 ms in a
/// battle of 130 units, once a game second. The answer depends on nothing but the sighting, and nearly all are the same as one
/// before, so each kind is compared once and then answered from memory, with the same result.
/// </summary>
[HarmonyPatch(typeof(StateClassificationUpdate))]
internal static class SightingMemory
{
    const int Most = 4000;

    readonly struct Key : IEquatable<Key>
    {
        readonly DetectionKind _kind;
        readonly DetectedSignature _seen;
        readonly int _hash;

        internal Key(DetectionKind kind, DetectedSignature seen)
        {
            _kind = kind;
            _seen = seen;
            var bits = seen.Bits;
            ulong h = (ulong)kind * 31 + (ulong)bits.Length;
            for (int i = 0; i < bits.Length; i++) h = (h ^ bits[i]) * 1099511628211UL;
            _hash = (int)(h ^ h >> 32);
        }

        public bool Equals(Key o) => _hash == o._hash && _kind == o._kind && _seen.Equals(o._seen);
        public override bool Equals(object o) => o is Key k && Equals(k);
        public override int GetHashCode() => _hash;
    }

    static readonly Dictionary<Key, ClassInformation> Known = new();
    static readonly List<(Entity Entity, Key Key)> Asked = new();
    static long _seen, _remembered;

    // A new battle: the list of units may be another one.
    [HarmonyPatch("OnStartRunning"), HarmonyPostfix]
    static void Forget() => Known.Clear();

    [HarmonyPatch("OnUpdate"), HarmonyPrefix]
    static void AnswerKnown(StateClassificationUpdate __instance, EntityQuery _____query_130029771_0)
    {
        Asked.Clear();
        if (!DM.EnableSignatures) return;
        if (Known.Count > Most) Known.Clear();
        var em = __instance.EntityManager;
        using var entities = _____query_130029771_0.ToEntityArray(Allocator.Temp);
        using var states = _____query_130029771_0.ToComponentDataArray<StateComponent>(Allocator.Temp);
        using var seen = _____query_130029771_0.ToComponentDataArray<DetectedSignature>(Allocator.Temp);
        for (int i = 0; i < entities.Length; i++)
        {
            var key = new Key(states[i].Kind, seen[i]);
            if (Known.TryGetValue(key, out var answer)) { em.AddComponentData(entities[i], answer); _remembered++; }
            else Asked.Add((entities[i], key));
        }
        long before = _seen;
        _seen += entities.Length;
        if (before / 100000 != _seen / 100000) Plugin.Log.LogInfo($"Sighting memory: {_remembered} of {_seen} answered from memory.");
    }

    // The game has now answered for the ones it was left with.
    [HarmonyPatch("OnUpdate"), HarmonyPostfix]
    static void Learn(StateClassificationUpdate __instance)
    {
        var em = __instance.EntityManager;
        foreach (var (entity, key) in Asked)
            if (em.Exists(entity) && em.HasComponent<ClassInformation>(entity)) Known[key] = em.GetComponentData<ClassInformation>(entity);
    }
}
