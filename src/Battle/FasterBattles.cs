using System;
using System.Collections.Generic;
using DynamicCampaignMod.Game.Battle;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Work the game does over and over in a campaign battle whose answer is known already, left out. On in campaign battles
/// only. What is seen and what is fired at stays the same; with Verify on, that is counted.
/// </summary>
internal static class FasterBattles
{
    /// <summary>For tests: works out what was left out as well, and counts where the game would have answered otherwise.</summary>
    internal static bool Verify = false;
    internal static bool On => Settings.FasterBattles.Value && BattleSession.Active;

    /// <summary>
    /// Every lookout checks every object once a game second, and asks for the place of both each time. The places are read once a picture here, and
    /// whatever is on the same side or out of reach is left out; the rest goes to the game as before.
    /// </summary>
    [HarmonyPatch(typeof(SensorSystemVisual), nameof(SensorSystemVisual.runVisualScan))]
    internal static class Lookouts
    {
        internal static int LeftOut, Missed;
        private static readonly List<ObjectBase> Objects = new List<ObjectBase>();
        private static readonly List<Vector3> Places = new List<Vector3>();
        private static readonly List<Taskforce> Sides = new List<Taskforce>();
        private static readonly Func<SensorSystemVisual, bool> Underwater = AccessTools.MethodDelegate<Func<SensorSystemVisual, bool>>(AccessTools.Method(typeof(SensorSystemVisual), "IsSensorUnderwater"));
        private static int _frame = -1, _count;

        private static void Gather(List<ObjectBase> all)
        {
            if (_frame == Time.frameCount && _count == all.Count) return;
            _frame = Time.frameCount; _count = all.Count; Objects.Clear(); Places.Clear(); Sides.Clear();
            foreach (var o in all)
            {
                // the game's own conditions that do not depend on who looks
                if (o == null || o._type == ObjectBase.ObjectType.Other || o._type == ObjectBase.ObjectType.Wakebubble || o._isUndetectable || o._sensorData == null) continue;
                Objects.Add(o); Places.Add(o.transform.position); Sides.Add(o._taskforce);
            }
        }

        static bool Prefix(SensorSystemVisual __instance, ObjectBase ____baseObject, float ____absoluteMaxRangeSq)
        {
            if (!On || !__instance._masterSystemCheckDone || DM_Sensors._debugVisual == __instance) return true;
            __instance._detectedObjects.Clear(); __instance._identifiedObjects.Clear();
            if (Underwater(__instance)) return false;
            var all = Singleton<ObjectsManager>.Instance._listOfAllObjects; Gather(all);
            var from = ____baseObject.transform.position; var side = ____baseObject._taskforce;
            for (int i = 0; i < Objects.Count; i++)
                if (Sides[i] != side && (Places[i] - from).sqrMagnitude <= ____absoluteMaxRangeSq && Objects[i] != null) __instance.CheckObjectDetection(Objects[i]);
            if (Verify)
                foreach (var o in all)
                {
                    int at = Objects.IndexOf(o);
                    if (o == null || at >= 0 && Sides[at] != side && (Places[at] - from).sqrMagnitude <= ____absoluteMaxRangeSq) continue;
                    LeftOut++; if (__instance.CheckObjectDetection(o, false, false)) Missed++;
                }
            return false;
        }
    }

    /// <summary>
    /// A battery or vehicle ashore works out in full how it would fight each enemy known anywhere on the map, and only then sees that it is out of
    /// reach. With nothing in reach of its longest weapon that is left out.
    /// </summary>
    [HarmonyPatch(typeof(AI), "AutoAttackOpponentInRange")]
    internal static class Ashore
    {
        internal static int LeftOut, Missed;
        private const float Nm = 27.56f;

        private static bool Near(ObjectBase me, Dictionary<ObjectBase, int> targets)
        {
            float reach = -1; var from = me.transform.position;
            foreach (var t in targets)
            {
                var o = t.Key;
                if (o == null || o.IsDestroyed) continue;
                if (reach < 0) { reach = 0; foreach (var a in me.AmmunitionNameToAmmunitionDictionary.Values) if (a?._ap != null) reach = Mathf.Max(reach, a._ap._launchRangesInUnity.y); reach = reach * 1.1f + Nm; }
                // the game aims ahead of what flies towards it, so that counts from farther out
                float limit = reach + (o.IsAirUnit || o.isWeapon() ? Mathf.Abs(o._velocityInKnots) * Nm / 3600 * 240 : 0);
                if ((o.transform.position - from).sqrMagnitude <= limit * limit) return true;
                var seen = o.GetMapVehicle(me._taskforce)?.KnownUnityPosition; // the game goes by where it is thought to be
                if (seen.HasValue && (seen.Value - from).sqrMagnitude <= limit * limit) return true;
            }
            return false;
        }

        static bool Prefix(ObjectBase ____baseObject, Dictionary<ObjectBase, int> ____possibleTargetsWithPriorities, out int __state)
        {
            __state = -1;
            if (!On || !(____baseObject is LandUnit) || Near(____baseObject, ____possibleTargetsWithPriorities)) return true;
            if (!Verify) { LeftOut++; return false; }
            __state = ____baseObject._currentEngageTasks.Count; LeftOut++;
            return true;
        }
        static void Postfix(ObjectBase ____baseObject, int __state) { if (__state >= 0 && ____baseObject._currentEngageTasks.Count > __state) Missed++; }
    }

    /// <summary>
    /// Once a minute of the battle's clock the campaign mod's commander looks over its airfields, and for each name of a loadout has the game count
    /// anew what every loadout on the field has weapons for: hundreds of counts of hundreds of loadouts in one frame, a stop of a quarter of a
    /// second with two fields. Nothing is taken from the stocks during that look, so each field is counted once in it.
    /// </summary>
    [HarmonyPatch(typeof(BattleSession), "ReadAir")]
    internal static class AirfieldLook
    {
        private static readonly HashSet<FlightDeck> Counted = new HashSet<FlightDeck>();
        private static bool _looking;

        static void Prefix() { Counted.Clear(); _looking = On; }
        static void Finalizer() { _looking = false; Counted.Clear(); }

        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.UpdateLoadoutsAvailability))]
        internal static class CountOnce
        {
            static bool Prefix(FlightDeck __instance) => !_looking || Counted.Add(__instance);
        }
    }
}
