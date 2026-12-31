using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Game.Battle;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// What is only to be looked at: the rest of a pod or school around an animal that is a unit, dolphins at the bow of a ship under way, small shoals and
/// sharks in shallow water, gulls and frigatebirds over ships, fishing boats and coasts. Nothing here is a unit; sensors and weapons do not know of it.
/// All of it is drawn from the models in assets/models/sealife, only near the camera, and moves by a clock of its own that never runs faster than four
/// times normal, so that nothing buzzes about at high time compression.
/// </summary>
[HarmonyPatch(typeof(RenderPosition), nameof(RenderPosition.OnUpdate))]
internal static class SeaLife
{
    private const float M = 1f / 67.2f;              // a metre in the game's units
    private const float Cell = 8f;                   // about 540 m
    private const float BirdsTo = 22f, PodsTo = 26f, FishTo = 7f;
    private const int Poses = 12;

    private sealed class Model
    {
        public readonly Mesh[] Pose = new Mesh[Poses]; public Mesh Glide; public Material Skin; public float Beat;
        public Mesh At(double t, float shift = 0) { int k = (int)((t * Beat + shift) % 1.0 * Poses); return Pose[k < 0 ? 0 : k % Poses]; }
    }
    private struct Bird { public float R, H, W, Ph, X, Z, Size; public bool Frigate; }
    private struct Swimmer { public Vector3 Off; public float R, W, Ph, Every, Size; }
    private sealed class Flock { public Bird[] Birds; public float Until; }
    private sealed class Pod { public Swimmer[] Rest; public MeshFilter[] Own; public float[] Was; }
    private sealed class Water { public Vector3 At; public Bird[] Birds; public Swimmer[] Fish, Sharks; public float Deep; }

    private static readonly Dictionary<string, Model> Models = new Dictionary<string, Model>();
    private static readonly Dictionary<ObjectBase, Flock> Flocks = new Dictionary<ObjectBase, Flock>();
    private static readonly Dictionary<ObjectBase, Pod> Pods = new Dictionary<ObjectBase, Pod>();
    private static readonly Dictionary<ObjectBase, Pod> Riders = new Dictionary<ObjectBase, Pod>();
    private static readonly Dictionary<(int, int), Water> Cells = new Dictionary<(int, int), Water>();
    private static readonly List<ObjectBase> Near = new List<ObjectBase>();
    private static double _t;
    private static float _look, _splash;
    private static int _layer = -1, _drawn;
    private static Effect _spray;
    private static bool _failed, _on;

    private static void Postfix()
    {
        if (_failed) return;
        try { Frame(); }
        catch (Exception ex) { _failed = true; Plugin.Log.LogWarning("Sea life is off for this session: " + ex); }
    }

    private static void Frame()
    {
        bool animals = Settings.SeaLife.Value, birds = Settings.Seabirds.Value;
        if (!BattleSession.Active || !(animals || birds)) { if (_on) Clear(); return; }
        var cam = CameraManager.Main;
        if (cam == null) return;
        _on = true; _drawn = 0;
        float dt = Mathf.Min(GameTime.deltaTime, Time.unscaledDeltaTime * 4f);
        if (GameTime.IsPaused()) dt = 0;
        _t += dt;
        var eye = cam.transform.position;
        if (Time.unscaledTime > _look) { _look = Time.unscaledTime + 1f; Look(eye); }
        if (_layer < 0) return;
        int sea = Singleton<SeaPower.Environment>.Instance.SeaState;
        bool fly = birds && sea <= 7;
        foreach (var u in Near)
        {
            if (u == null || u.IsDestroyed) continue;
            float far = Flat(u.transform.position - eye);
            if (u is Biologic b) { if (animals && far < PodsTo) DrawPod(b, dt); }
            else if (u is Vessel v)
            {
                if (fly && far < BirdsTo) DrawFlock(v);
                if (animals && far < PodsTo * 0.6f) DrawRiders(v, dt, sea);
            }
        }
        if (eye.y < 12f) Around(eye, animals, fly);
    }

    private static void Clear()
    {
        _on = false; _look = 0; _layer = -1;
        Flocks.Clear(); Pods.Clear(); Riders.Clear(); Cells.Clear(); Near.Clear();
    }

    private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

    private static void Look(Vector3 eye)
    {
        Near.Clear();
        foreach (var u in Singleton<ObjectsManager>.Instance._listOfAllUnits)
            if (u != null && !u.IsDestroyed && (u is Vessel || u is Biologic) && Flat(u.transform.position - eye) < PodsTo + 4f) Near.Add(u);
        if (_layer < 0 && Near.Count > 0)
        {
            var r = Near[0]._obp?._visibleObjectsParent?.GetComponentInChildren<MeshRenderer>(true);
            if (r != null) _layer = r.gameObject.layer;
        }
        if (Cells.Count > 300) Cells.Clear();
        foreach (var gone in Flocks.Keys.Concat(Pods.Keys).Concat(Riders.Keys).Where(u => u == null || u.IsDestroyed).ToList()) { Flocks.Remove(gone); Pods.Remove(gone); Riders.Remove(gone); }
    }

    private static Model Get(string name)
    {
        if (Models.TryGetValue(name, out var m) && m.Pose[0] != null && m.Skin != null) return m;
        string folder = "assets/models/sealife/" + name + "/", root = folder + name + ".obj";
        var res = Singleton<ResourceLoader>.Instance;
        m = new Model { Skin = res.getMaterialResource(folder + name + "_mat.ini"), Beat = name == "gull" ? 2.6f : name == "frigatebird" ? 1.8f : name == "fish" ? 1.6f : name == "dolphin" ? 1.3f : name == "shark" ? 0.7f : name == "orca" ? 0.6f : 0.22f };
        for (int i = 0; i < Poses; i++) m.Pose[i] = res.getMeshResource(root, "pose_" + i.ToString("00"));
        if (name == "gull" || name == "frigatebird") m.Glide = res.getMeshResource(root, "glide");
        if (m.Pose.Any(p => p == null) || m.Skin == null) throw new Exception("the model " + name + " is not complete");
        return Models[name] = m;
    }

    private static void Draw(Model m, Mesh mesh, Vector3 at, Quaternion turn, float size)
    {
        if (++_drawn > 260) return;
        Graphics.DrawMesh(mesh, Matrix4x4.TRS(at, turn, Vector3.one * size), m.Skin, _layer);
    }

    // ----- birds -----------------------------------------------------------------------------------------------

    private static Bird NewBird(System.Random r, bool frigate, float wide, float low, float high)
    {
        float R(float a, float b) => a + (b - a) * (float)r.NextDouble();
        float radius = R(0.45f, 1f) * wide * M * (frigate ? 1.6f : 1f), speed = (frigate ? 9f : 8f) * R(0.85f, 1.2f) * M;
        return new Bird { R = radius, H = R(low, high) * M * (frigate ? 3f : 1f), W = speed / radius * (r.Next(3) == 0 ? -1 : 1), Ph = R(0, 6.28f), X = R(-0.35f, 0.35f) * wide * M, Z = R(-0.35f, 0.35f) * wide * M, Size = R(0.9f, 1.15f), Frigate = frigate };
    }

    private static Vector3 Path(in Bird b, double t)
    {
        double a = b.Ph + b.W * t;
        float r = b.R * (1f + 0.25f * (float)Math.Sin(a * 0.37 + b.Ph));
        return new Vector3(b.X + r * (float)Math.Cos(a), b.H * (1f + 0.22f * (float)Math.Sin(a * 0.53 + b.Ph * 2)), b.Z + r * 0.8f * (float)Math.Sin(a));
    }

    private static void DrawBird(in Bird b, Vector3 round, Vector3 drift)
    {
        var m = Get(b.Frigate ? "frigatebird" : "gull");
        Vector3 p = Path(b, _t), way = (Path(b, _t + 0.15) - p) / 0.15f + drift;
        if (way.sqrMagnitude < 1e-9f) way = Vector3.forward;
        // a while on spread wings, a while beating them; the big ones hardly beat at all
        bool glide = Math.Sin(_t * 0.55 + b.Ph * 3) > (b.Frigate ? -0.75 : 0.1);
        Draw(m, glide ? m.Glide : m.At(_t, b.Ph), round + p, Quaternion.LookRotation(way) * Quaternion.Euler(0, 0, Mathf.Sign(b.W) * (glide ? 24f : 14f)), b.Size);
    }

    private static void DrawFlock(Vessel v)
    {
        if (!Flocks.TryGetValue(v, out var f) || Time.unscaledTime > f.Until)
        {
            var r = new System.Random(v.UniqueID * 7919 + 11);
            float coast = CoastNm(v.transform.position);
            bool boat = (v._obp._objectIniName ?? "").StartsWith("civ_fv");
            int n = boat ? 8 + r.Next(6) : coast < 3 ? 3 + r.Next(4) : coast < 15 ? 1 + r.Next(4) : r.Next(3) == 0 ? 1 + r.Next(2) : 0;
            float wide = Mathf.Clamp(v._obp._length * 0.45f, 22f, 95f);
            bool warm = Math.Abs(v._geoPosition._latitude) < 26 && coast < 15;
            f = new Flock { Until = Time.unscaledTime + 90, Birds = Enumerable.Range(0, n).Select(i => NewBird(r, warm && i % 4 == 3, wide, boat ? 6 : 14, boat ? 24 : 42)).ToArray() };
            Flocks[v] = f;
        }
        var drift = v.transform.forward * v._velocityInKnots * 0.0076554f;
        var at = v.transform.position; at.y = 0;
        foreach (var b in f.Birds) DrawBird(b, at, drift);
    }

    private static float Height(Vector3 at) => TerrainUtils.GetHeightAt(Utils.worldPositionFromUnityToLongLat(at, Globals._currentCenterTile)) / M;

    /// <summary>How far the nearest land is, looked for in eight directions; 99 = none within 15 miles.</summary>
    private static float CoastNm(Vector3 at)
    {
        foreach (float nm in new[] { 0.6f, 1.5f, 3f, 6f, 10f, 15f })
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4 + nm;
                if (Height(at + new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * nm * 27.56f) > 1f) return nm;
            }
        return 99;
    }

    // ----- pods and schools ------------------------------------------------------------------------------------

    /// <summary>Height (metres) and slope of an animal that comes up every so often: a leap, or for the big ones a roll of the back.</summary>
    private static float Rise(double t, float every, float lasts, float start, float high, out float slope)
    {
        float s = (float)(t % every);
        if (s < lasts) { float x = s / lasts; slope = 4 * high * (1 - 2 * x) / lasts; return start + 4 * high * x * (1 - x); }
        float q = (s - lasts) / (every - lasts) * Mathf.PI;
        slope = -0.8f * Mathf.Sin(2 * q) * Mathf.PI / (every - lasts);
        return start - 0.8f * Mathf.Sin(q) * Mathf.Sin(q);
    }

    private static Swimmer[] Company(System.Random r, int n, float side, float along, float every)
    {
        float R(float a, float b) => a + (b - a) * (float)r.NextDouble();
        return Enumerable.Range(0, n).Select(i => new Swimmer { Off = new Vector3(R(-side, side), R(-2, 1), R(-along, along * 0.5f) - 2f), Ph = R(0, 100), Every = every * R(0.75f, 1.4f), Size = R(0.82f, 1.06f) }).ToArray();
    }

    private static Swimmer[] Ring(System.Random r, int n, float near, float far, float speed, float up)
    {
        float R(float a, float b) => a + (b - a) * (float)r.NextDouble();
        return Enumerable.Range(0, n).Select(i => { float q = R(near, far); return new Swimmer { R = q * M, W = -speed / q, Ph = i * 6.283f / n + R(-0.2f, 0.2f), Off = new Vector3(0, R(-up, up), 0), Size = R(0.75f, 1.05f) }; }).ToArray();
    }

    private static void DrawRing(Model m, Swimmer[] ring, Vector3 round, float limit)
    {
        foreach (var s in ring)
        {
            float a = s.Ph + (float)(s.W * _t % 6.283185307), rr = s.R * (1 + 0.15f * Mathf.Sin(a * 2 + s.Ph));
            var p = round + new Vector3(rr * Mathf.Cos(a), s.Off.y * M, rr * Mathf.Sin(a));
            if (p.y > limit) p.y = limit;
            Draw(m, m.At(_t, s.Ph), p, Quaternion.LookRotation(new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a)) * Mathf.Sign(s.W)), s.Size);
        }
    }

    private static void DrawPod(Biologic b, float dt)
    {
        string kind = b._obp._objectIniName ?? "";
        string name = kind == "bio_dolphin" ? "dolphin" : kind == "bio_orca" ? "orca" : kind == "bio_sperm_whale" ? "sperm_whale" : kind == "bio_fish_school" ? "fish" : null;
        if (name == null) return;
        var m = Get(name);
        if (!Pods.TryGetValue(b, out var pod))
        {
            var r = new System.Random(b.UniqueID * 104729 + 5);
            pod = new Pod { Rest = name == "dolphin" ? Company(r, 6 + r.Next(6), 13, 20, 8) : name == "orca" ? Company(r, 3 + r.Next(3), 26, 34, 13) : name == "sperm_whale" ? Company(r, r.Next(3), 45, 60, 30) : Ring(r, 12, 9, 27, 1.6f, 9) };
            pod.Own = b._obp._visibleObjectsParent.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh == m.Pose[0]).ToArray();
            pod.Was = new float[pod.Rest.Length];
            Pods[b] = pod;
        }
        foreach (var f in pod.Own) if (f != null) f.sharedMesh = m.At(_t);
        var at = b.transform.position;
        if (name == "fish") { DrawRing(m, pod.Rest, at, -2.5f * M); return; }
        Swim(m, name, pod, at, b.transform.eulerAngles.y, Mathf.Max(b._velocityInKnots * 0.514f, 2f), Mathf.Clamp01((11f + at.y / M) / 5f), dt);
    }

    private static void Swim(Model m, string name, Pod pod, Vector3 at, float yaw, float speed, float up, float dt)
    {
        var turn = Quaternion.Euler(0, yaw, 0);
        for (int i = 0; i < pod.Rest.Length; i++)
        {
            var s = pod.Rest[i];
            float slope = 0, y = -1.6f;
            if (name == "dolphin") y = Rise(_t + s.Ph, s.Every, 1.25f, -0.55f, 1.9f, out slope);
            else if (name == "orca") y = Rise(_t + s.Ph, s.Every, 4.2f, -1.7f, 1.75f, out slope);
            float wander = Mathf.Sin((float)(_t * 0.21 % 6.283185307) + s.Ph), height = Mathf.Lerp(at.y / M + s.Off.y, y, up);
            var p = at + turn * new Vector3(s.Off.x + 1.5f * wander, 0, s.Off.z + 2.5f * Mathf.Sin((float)(_t * 0.13 % 6.283185307) + s.Ph * 2)) * M;
            p.y = height * M;
            Draw(m, m.At(_t, s.Ph), p, turn * Quaternion.Euler(-Mathf.Atan2(slope * up, speed) * Mathf.Rad2Deg, 4f * Mathf.Cos((float)(_t * 0.21 % 6.283185307) + s.Ph), 0), s.Size);
            if (name == "dolphin" && dt > 0 && pod.Was[i] != 0 && pod.Was[i] < 0 != height < 0) Spray(p);
            pod.Was[i] = height;
        }
    }

    private static void DrawRiders(Vessel v, float dt, int sea)
    {
        float knots = v._velocityInKnots;
        if (knots < 7 || knots > 27 || sea > 6) return;
        // now and then, for four minutes out of fourteen, and only with some ships
        double turn = (_t / 60 + v.UniqueID * 3.7) % 14;
        if (turn > 4 || v.UniqueID % 5 > 1) return;
        if (!Riders.TryGetValue(v, out var pod))
        {
            var r = new System.Random(v.UniqueID * 31 + 3);
            float half = v._obp._length / 2, beam = Mathf.Clamp(v._obp._length * 0.06f, 3f, 14f);
            bool deep = Height(v.transform.position) < -40f;
            pod = new Pod { Rest = deep ? Company(r, 3 + r.Next(3), 1, 1, 6) : new Swimmer[0] };
            for (int i = 0; i < pod.Rest.Length; i++) pod.Rest[i].Off = new Vector3((i % 2 == 0 ? 1 : -1) * (beam * 0.35f + 2 + 1.7f * i), -1, half + 3 + 3.5f * (float)r.NextDouble() - 2.2f * i);
            pod.Was = new float[pod.Rest.Length];
            Riders[v] = pod;
        }
        if (pod.Rest.Length == 0) return;
        float up = Mathf.Clamp01((float)Math.Min(turn, 4 - turn) * 4);
        var at = v.transform.position; at.y = -14f * M;
        Swim(Get("dolphin"), "dolphin", pod, at, v.transform.eulerAngles.y, knots * 0.514f, up, dt);
    }

    private static void Spray(Vector3 at)
    {
        if (Time.unscaledTime < _splash) return;
        _splash = Time.unscaledTime + 0.25f;
        if (_spray == null)
        {
            _spray = (Effect)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Effect));
            _spray._name = "dolphin"; _spray._isAvailable = true; _spray._scale = Vector3.one * 0.12f;
        }
        if (_spray._singleEffect == null) _spray._singleEffect = Silent(Singleton<ResourceLoader>.Instance.getGameObjectResource("effects/splashes/emitters/splash_tiny", true)); // again after a scene change
        if (_spray._singleEffect == null) return;
        at.y = 0;
        Singleton<EffectsManager>.Instance.spawnEffect(new EffectParameters(_spray) { _position = at });
    }

    /// <summary>A copy of an effect without its sound: the game's splash is that of a shell, and a pod at the bow would play it four times a second.</summary>
    private static GameObject Silent(GameObject effect)
    {
        if (effect == null) return null;
        var store = new GameObject("Pacific2027 dolphin splash"); store.SetActive(false);   // nothing below it starts
        var copy = UnityEngine.Object.Instantiate(effect, store.transform); copy.name = "p27_dolphin_splash";
        foreach (var c in copy.GetComponentsInChildren<PlaySoundDistanceBased>(true)) UnityEngine.Object.DestroyImmediate(c);
        foreach (var c in copy.GetComponentsInChildren<AudioSource>(true)) UnityEngine.Object.DestroyImmediate(c);
        return copy;
    }

    // ----- shallow water and coasts ----------------------------------------------------------------------------

    private static void Around(Vector3 eye, bool animals, bool fly)
    {
        int cx = Mathf.FloorToInt(eye.x / Cell), cz = Mathf.FloorToInt(eye.z / Cell), made = 0;
        for (int i = -2; i <= 2; i++)
            for (int k = -2; k <= 2; k++)
            {
                var key = (cx + i, cz + k);
                if (!Cells.TryGetValue(key, out var c)) { if (made++ > 0) continue; c = Fill(key); if (c == null) continue; Cells[key] = c; }
                float far = Vector3.Distance(c.At, eye);
                if (fly && c.Birds != null && far < BirdsTo) foreach (var b in c.Birds) DrawBird(b, c.At, Vector3.zero);
                if (!animals || far > FishTo) continue;
                if (c.Fish != null) DrawRing(Get("fish"), c.Fish, new Vector3(c.At.x, -c.Deep * M, c.At.z), -1.8f * M);
                if (c.Sharks != null) DrawRing(Get("shark"), c.Sharks, new Vector3(c.At.x, -c.Deep * 0.6f * M, c.At.z), -0.32f * M);
            }
    }

    private static Water Fill((int X, int Z) key)
    {
        var r = new System.Random(key.X * 73856093 ^ key.Z * 19349663);
        var c = new Water { At = new Vector3((key.X + 0.2f + 0.6f * (float)r.NextDouble()) * Cell, 0, (key.Z + 0.2f + 0.6f * (float)r.NextDouble()) * Cell) };
        float here = Height(c.At);
        if (here < -13000) return null; // the ground there is not loaded yet
        int land = here > 0.5f ? 1 : 0; float top = Mathf.Max(here, 0);
        for (int i = 0; i < 4; i++) { float h = Height(c.At + new Vector3(i < 2 ? -0.4f : 0.4f, 0, i % 2 == 0 ? -0.4f : 0.4f) * Cell); if (h > 0.5f) land++; top = Mathf.Max(top, h); }
        if (land > 0 && land < 5 && top < 250)
        {
            bool warm = Math.Abs(Utils.worldPositionFromUnityToLongLat(c.At, Globals._currentCenterTile)._latitude) < 26;
            c.Birds = Enumerable.Range(0, 3 + r.Next(5)).Select(i => NewBird(r, warm && i % 3 == 2, 90, top + 12, top + 40)).ToArray();
        }
        if (here > -4) return c;
        double chance = here > -40 ? 0.8 : here > -200 ? 0.45 : 0.12;
        c.Deep = Mathf.Min(4 + 5 * (float)r.NextDouble(), -here * 0.5f);
        if (r.NextDouble() < chance) c.Fish = Ring(r, 2 + r.Next(3), 7, 16, 1.2f, Mathf.Min(1.5f, c.Deep * 0.3f));
        if (r.NextDouble() < (here > -40 ? 0.35 : 0.08)) c.Sharks = Ring(r, 1 + r.Next(3), 15, 32, 1.1f, c.Deep * 0.6f);
        return c;
    }
}
