using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// How far a sonar hears (or, while it pings, gets an echo from) a submarine just below the layer (100 m down where there is none), where the sonar is now: the game's own sums
/// (SonarContactMath) with the water depth, layer and sea noise of the place and the noise of the ship at its speed. The submarines are the
/// two the game rates sonars by, a noisy and a quiet one. Counted outward until contact is first lost: convergence zones beyond that, rain, the
/// blind sector astern (<see cref="BlindSector"/>) and land in the way are left out.
/// </summary>
internal static class SonarReach
{
    private const float MetresPerUnit = 67.200066f, NmPerUnit = 0.036285132f;
    private const float TargetMetres = 100f, FarthestNm = 80f;
    private const float EchoDb = 15f;              // what most submarines' files give for the broad side
    private const float TheirKnots = 15f;          // an enemy ship's: its real speed is not looked at
    private static (SensorData Data, float Knots)[] _boats; // noisy, quiet

    private static (SensorData Data, float Knots)[] Boats
    {
        get
        {
            if (_boats != null) return _boats;
            var own = (Array)AccessTools.PropertyGetter(typeof(PointValueSensorScorer), "RefSubTargets").Invoke(null, null);
            var found = new (SensorData, float)[2];
            foreach (var b in own)
            {
                var t = Traverse.Create(b);
                found[t.Field("Quiet").GetValue<bool>() ? 1 : 0] = (t.Field("Data").GetValue<SensorData>(), t.Field("SpeedKts").GetValue<float>());
            }
            if (found[0].Item1 == null || found[1].Item1 == null) throw new MissingMemberException("PointValueSensorScorer.RefSubTargets");
            return _boats = found;
        }
    }

    /// <summary>Height of the layer there in the game's units: below 0, or above when there is none.</summary>
    internal static float Layer(GeoPosition at)
    {
        var dice = UnityEngine.Random.state; // the game seeds its dice anew to look it up
        try { return Singleton<SeaPower.Environment>.Instance.getLayerHeight(at); }
        finally { UnityEngine.Random.state = dice; }
    }

    /// <summary>In nm: a noisy submarine, a quiet one. For an enemy's sonar what it could do at a usual speed, pinging or not.</summary>
    internal static (float Noisy, float Quiet) Of(SensorSystemSonar system, ObjectBase ship, GeoPosition at, bool own)
    {
        var sp = system._sonar._sp;
        var env = Globals._sonarEnvironmentParameters;
        var sea = Singleton<SeaPower.Environment>.Instance;
        float water = Mathf.Max(-TerrainUtils.GetHeightAt(at) * MetresPerUnit, 0f);
        if (env == null || sea == null || water < 5f) return (0, 0);

        float layer, crossLayer;
        var dice = UnityEngine.Random.state;       // the game seeds its dice anew to look these two up
        try { layer = sea.getLayerHeight(at); crossLayer = sea.getXLayerAttenuation(); }
        finally { UnityEngine.Random.state = dice; }

        float depth = own ? -system.SensorPosition.y * MetresPerUnit
            : sp._type == SonarParameters.SonarType.HullMounted ? 8f : 90f; // as the game rates them
        depth = Mathf.Clamp(depth, 0.5f, water * 0.95f);
        // The layer lies anywhere from 250 to 450 ft, another in each square of the map: a fixed depth would be above it here and below it there.
        float target = layer < 0f ? Mathf.Min(-layer * MetresPerUnit + 10f, water * 0.95f) : Mathf.Min(TargetMetres, water * 0.7f);

        var c = SonarContactData.WithEnv(env);
        c.SonarPosition = new float3(0f, -depth / MetresPerUnit, 0f);
        c.XLayerAttenuation = crossLayer;
        c.SurfaceDuct = sea.getSurfaceDuct(at);
        c.WaterDepthAtSonarM = water;
        c.LayerDepthAtSonarUnity = c.LayerDepthAtTargetUnity = layer;
        c.BounceAbsorptionPerKmDB = (env._bottomLossDB + env._thermoclineLossDB) / (env._skipDistanceFactor * water / 1000f);
        c.AboveLayerBounceAbsorpPerKmDB = SonarAcoustics.AboveLayerLeakRatePerKmDB(env._surfaceLossDB, env._surfaceDuctSkipFactor,
            layer < 0f ? -layer * MetresPerUnit : 0f, c.SurfaceDuct, c.BounceAbsorptionPerKmDB);
        c.HasLOS = true;
        c.ConvergenceEligible = false;
        c.MaxConvergenceZones = sp._maxConvergenceZones;

        float ocean = sea.getOceanNoise(at);
        var sound = ship._sensorData;
        float knots = own ? Mathf.Abs(ship._velocityInKnots) : TheirKnots;
        float Noise(SonarParameters.SonarFrequency band, bool other)
        {
            float around = SonarAcoustics.BandAmbientNoise(band, ocean, env._shippingNoiseLF, env._thermalNoiseHF);
            if (sound == null) return around;
            return SonarAcoustics.LogAddDB(around, SonarAcoustics.OwnNoiseDB(sound._baseNoise, sound._machineryRaftingGeneration, knots, sound._flowNoise, sp._type,
                own ? ship._powerSystemInUse?.AdditionalNoise ?? 0f : 0f, own ? ship._cavitationIntensity : 0f, sound._cavitationNoise, env._towedFlowNoiseReductionDB,
                sp._frequency, other ? band : SonarParameters.SonarFrequency.Undefined, other ? env : null));
        }
        int tier = Mathf.Max(0, sp._signalProcessing + ship._signalProcessingOffset);
        float rejection = SonarAcoustics.ProcessingRejection(tier, env._processingMaxRejection, env._processingTierDecay);
        float need = Mathf.Max(0f, sp._detectionTreshold);

        float ping = 0f;
        if (sp._outputPower > 0f && sp._activeRangeInKm > 0f && (!own || system._sonar.IsActive.Value))
            ping = Farthest(Active(c, sp, env, Noise, rejection), target, need, 0f);
        if (sp._isActiveOnly) return (ping, ping);

        bool buoy = ship is Bomb;
        float Hears((SensorData Data, float Knots) boat) =>
            Mathf.Max(ping, Farthest(Passive(c, sp, env, boat.Data, boat.Knots, Noise, rejection, tier, buoy), target, need, env._tonalCombineFactor));
        return (Hears(Boats[0]), Hears(Boats[1]));
    }

    private static SonarContactData Active(SonarContactData c, SonarParameters sp, SonarEnvironmentParameters env, Func<SonarParameters.SonarFrequency, bool, float> noise, float rejection)
    {
        bool second = sp._secondaryActiveFrequency != SonarParameters.SonarFrequency.Undefined;
        bool low = sp._frequency == SonarParameters.SonarFrequency.LF, middle = sp._frequency == SonarParameters.SonarFrequency.MF;
        var band = second ? sp._secondaryActiveFrequency : low ? SonarParameters.SonarFrequency.MF : sp._frequency;
        c.IsActive = true;
        c.FrequencyKHz = c.CZFrequencyKHz = second ? sp._secondaryActiveFrequencyKHz : low ? 2f : middle ? 8f : sp._frequencyKHz;
        c.TargetNoise = EchoDb;
        c.AmbientNoise = SonarAcoustics.ProcessingEffectiveAmbientDB(noise(band, false), env._processingReferenceNoiseDB, rejection);
        c.SonarGain = sp._activeGain - SonarAcoustics.BandGainReductionDB(SonarAcoustics.BandForFreqKHz(c.FrequencyKHz), active: true);
        c.OutputPower = sp._outputPower;
        c.BottomBounceEligible = band != SonarParameters.SonarFrequency.HF && c.WaterDepthAtSonarM >= env._bottomBounceMinDepthM;
        return c;
    }

    private static SonarContactData Passive(SonarContactData c, SonarParameters sp, SonarEnvironmentParameters env, SensorData boat, float knots,
        Func<SonarParameters.SonarFrequency, bool, float> noise, float rejection, int tier, bool buoy)
    {
        float around = noise(sp._frequency, false);
        c.IsActive = false;
        c.FrequencyKHz = c.CZFrequencyKHz = sp._frequencyKHz;
        c.AmbientNoise = around;
        c.SonarGain = sp._gain - SonarAcoustics.BandGainReductionDB(sp._frequency, active: false);
        c.BottomBounceEligible = c.WaterDepthAtSonarM >= env._bottomBounceMinDepthM;
        float loud = c.TargetNoise = SonarAcoustics.BroadbandTargetSLDB(boat, knots, 0f, 0f, 0f, -1000f, SonarParameters.SonarFrequency.HF);
        var sources = default(FixedList512Bytes<SoundSource>);
        bool gains = SonarAcoustics.HigherBandTierGainEligible(sp._type, buoy);
        for (int i = 0; i < SonarAcoustics.BroadbandBands.Length; i++)
        {
            if (!SonarAcoustics.BroadbandBandHeard(i, sp._broadbandMinFrequencyKHz)) continue;
            var band = SonarAcoustics.BroadbandBands[i];
            float floor = SonarAcoustics.ProcessingEffectiveAmbientDB(band.Bucket == sp._frequency ? around : noise(band.Bucket, true), env._processingReferenceNoiseDB, rejection);
            sources.Add(new SoundSource
            {
                FrequencyKHz = band.CenterKHz,
                IntensityDB = SonarAcoustics.BroadbandBandSLDB(loud, i, boat, knots, 0f, float.MaxValue, env) + boat.NoiseBandMismatchDB(band.Bucket),
                AmbientNoiseDB = floor + SonarAcoustics.AmbientBandShareDB(i, env) - (gains ? 7f * Mathf.Max(0, (int)band.Bucket - Mathf.Max((int)sp._frequency, 1)) : 0f),
                Type = SoundSourceType.Broadband
            });
        }
        if (sp.IsNarrowBandCapable && tier > 0 && sp.CanHearTonals)
        {
            float mismatch = boat.NoiseBandMismatchDB(sp._frequency);
            float machinery = SonarAcoustics.MachineryNarrowbandSL(boat, SonarAcoustics.PowerScaledBaseNoise(boat._baseNoise, knots, boat._machineryRaftingGeneration), 0f, env);
            SonarAcoustics.AddTonalSources(ref sources, boat, knots, SonarAcoustics.PropellerNarrowbandSL(boat, knots) + mismatch, machinery + mismatch, boat.SubmergedPlant,
                SonarAcoustics.NarrowbandNoiseFloorDB(around, tier, rejection, sp._type, buoy, env), sp._tonalMinFrequencyKHz, c.WaterDepthAtSonarM, env);
        }
        c.Sources = sources;
        return c;
    }

    private static float Farthest(SonarContactData c, float targetMetres, float need, float tonal)
    {
        bool Held(float nm)
        {
            var at = c;
            at.TargetPosition = new float3(nm / NmPerUnit, -targetMetres / MetresPerUnit, 0f);
            var r = SonarContactMath.Evaluate(in at);
            return (at.IsActive ? r.SignalExcessDB : SonarAcoustics.CombinedPassiveSE(in r, tonal)) >= need;
        }
        float held = 0f, lost = 0.5f;
        while (lost <= FarthestNm && Held(lost)) { held = lost; lost += lost < 5f ? 0.5f : 1f; }
        if (lost > FarthestNm) return FarthestNm;
        for (int i = 0; i < 4; i++) { float mid = (held + lost) / 2f; if (Held(mid)) held = mid; else lost = mid; }
        return held;
    }
}
