using System.Collections.Generic;
using UnityEngine;
using Njord.Core;

namespace Njord
{
    public static class NjordRuneVFX
    {
        private static bool _initialized;
        private static GameObject _prefab;
        private static Material _material;
        private static Texture2D _runeTex;

        // One persistent burst system (reused for Emit) and one emitter per-ship
        internal static ParticleSystem _burstSystem;
        internal static readonly Dictionary<object, ParticleSystem> _emitters = new();

        // Tunable defaults (fallbacks if runtime config missing)
        private const float DefaultTrailRate = 30f; // particles per second at reference speed
        private const int   DefaultMaxParticles = 400;

        internal static readonly Dictionary<object, float> _lastActive = new();

        public static void DiscoverShaderIfNeeded()
        {
            if (_initialized)
                return;

            _initialized = true;

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug("[VFX] Initializing NjordRuneVFX…");

            var cfg = NjordRuntimeConfig.Instance;

            // Texture selection based on preset
            string preset = "blend";
            Texture2D runeTex;
            switch (preset.ToLowerInvariant())
            {
                case "soft":
                    runeTex = NjordRuneTextureGenerator.GenerateSoftTrail(cfg.VFX_Color);
                    break;
                case "rune":
                    runeTex = NjordRuneTextureGenerator.GenerateRune(cfg.VFX_Color);
                    break;
                case "streak":
                    runeTex = NjordRuneTextureGenerator.GenerateStreak(cfg.VFX_Color);
                    break;
                case "blend":
                default:
                    runeTex = NjordRuneTextureGenerator.GenerateBlend(cfg.VFX_Color);
                    break;
            }

            if (runeTex == null)
            {
                NjordDebug.Error("[VFX] Rune texture generation failed.");
                return;
            }

            _runeTex = runeTex;

            // Use reflection-driven helper to find a glowing additive shader
            _material = NjordRuneVFX_Helper.GetOrCreateRuneMaterial(
                runeTex,
                cfg.VFX_Color
            );

            if (_material == null)
            {
                NjordDebug.Error("[VFX] Failed to create rune material (no suitable shader).");
                return;
            }

            // Force emission tint on material if available
            if (_material.HasProperty("_EmissionColor"))
            {
                Color c = cfg.VFX_Color;
                _material.SetColor("_EmissionColor", c * 3f);
            }

            // Ensure blending setup
            _material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            _material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            _material.SetInt("_ZWrite", 0);
            _material.DisableKeyword("_ALPHATEST_ON");
            _material.EnableKeyword("_ALPHABLEND_ON");
            _material.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            _material.renderQueue = 3000;

            _prefab = BuildPrefab(_material);
            if (_prefab == null)
            {
                NjordDebug.Error("[VFX] Failed to build rune prefab.");
                return;
            }

            // Create a burst system instance used for Emit calls
            GameObject burstGO = Object.Instantiate(_prefab);
            burstGO.name = "NjordRuneVFX_BurstSystem";
            burstGO.SetActive(true);
            _burstSystem = burstGO.GetComponent<ParticleSystem>();
            if (_burstSystem != null)
            {
                var emission = _burstSystem.emission;
                emission.rateOverTime = 0f;
                _burstSystem.Stop();
            }

            // Create a manager object for cleanup ticks
            GameObject mgr = new GameObject("NjordRuneVFX_Manager");
            mgr.AddComponent<NjordRuneVFX_Manager>();
            Object.DontDestroyOnLoad(mgr);

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug("[VFX] NjordRuneVFX initialized successfully.");
        }

        // Spawn a short burst at world position (keeps API compatibility)
        public static void Spawn(Vector3 pos, Color color)
        {
            SpawnBurst(pos, color, 6);
        }

        public static void Spawn(Vector3 pos)
        {
            var cfg = NjordRuntimeConfig.Instance;
            Spawn(pos, cfg.VFX_Color);
        }

        private static GameObject BuildPrefab(Material mat)
        {
            GameObject go = new GameObject("NjordRuneVFX_Particle");

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            // lifetime and size will be overridden per-emitter from runtime config
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startSpeed = 0.6f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startColor = Color.white;
            main.maxParticles = DefaultMaxParticles;

            var emission = ps.emission;
            emission.rateOverTime = 0f; // controlled by code

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 10f;
            shape.radius = 0.15f;
            shape.position = Vector3.zero;
            shape.rotation = Vector3.zero;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            // push particles backward relative to emitter so they form a trailing wake
            vel.x = new ParticleSystem.MinMaxCurve(0f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            vel.z = new ParticleSystem.MinMaxCurve(-1.6f, -0.6f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new GradientColorKey[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            col.color = new ParticleSystem.MinMaxGradient(g);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            var curve = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.2f));
            size.size = curve;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.material = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            // We will control particle color via EmitParams / material tint
            go.SetActive(false);

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug("[VFX] Rune particle prefab constructed.");

            return go;
        }

        // Ensure there is a ParticleSystem emitter for the given ship. Returned system is stopped when created.
        private static ParticleSystem GetOrCreateEmitterForShip(object ship, Transform stern, Color color)
        {
            if (ship == null || stern == null)
                return null;

            if (!_initialized)
                DiscoverShaderIfNeeded();

            if (_prefab == null)
                return null;

            if (_emitters.TryGetValue(ship, out ParticleSystem ps) && ps != null)
                return ps;

            GameObject go = Object.Instantiate(_prefab, stern.position, stern.rotation);
            go.name = $"NjordRuneVFX_Emitter_{ship.GetHashCode()}";

            // Position the emitter relative to the provided transform (commonly the mast/root)
            // but lower it into the water and a bit aft so the visual appears at the hull wake.
            Vector3 worldPos = stern.TransformPoint(new Vector3(0f, -0.6f, -0.6f));
            go.transform.position = worldPos;
            go.transform.rotation = stern.rotation;
            // Parent while preserving world transform so the emitter follows the ship correctly
            go.transform.SetParent(stern, true);
            go.SetActive(true);

            ps = go.GetComponent<ParticleSystem>();
            if (ps == null)
                return null;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            if (renderer != null && _material != null)
            {
                // instantiate a unique material instance per-emitter to allow independent tinting
                renderer.material = new Material(_material);
                var matInst = renderer.material;
                if (matInst.HasProperty("_Color"))
                    matInst.SetColor("_Color", color);
                if (matInst.HasProperty("_TintColor"))
                    matInst.SetColor("_TintColor", color * 2f);
                if (matInst.HasProperty("_EmissionColor"))
                    matInst.SetColor("_EmissionColor", color * 3f);

                // HARD OVERRIDE: replace the renderer material with a freshly-created particle-unlit material
                // that we control, so the generated rune texture alpha is guaranteed to be sampled.
                try
                {
                    Shader forceShader = Shader.Find("Particles/Standard Unlit")
                                       ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                                       ?? Shader.Find("Particles/Alpha Blended");
                    if (forceShader != null)
                    {
                        var forced = new Material(forceShader);
                        // assign rune texture (prefer the generated one)
                        Texture2D texToUse = _runeTex;
                        if (texToUse == null)
                        {
                            try { texToUse = _material?.GetTexture("_MainTex") as Texture2D; } catch { }
                            try { if (texToUse == null) texToUse = _material?.mainTexture as Texture2D; } catch { }
                        }

                        if (texToUse != null)
                        {
                            if (forced.HasProperty("_MainTex")) forced.SetTexture("_MainTex", texToUse);
                            if (forced.HasProperty("_BaseMap")) forced.SetTexture("_BaseMap", texToUse);
                            try { forced.mainTexture = texToUse; } catch { }
                        }

                        // set tint/emission
                        if (forced.HasProperty("_Color")) forced.SetColor("_Color", color);
                        if (forced.HasProperty("_EmissionColor")) forced.SetColor("_EmissionColor", color * 3f);

                        // ensure alpha blending (src alpha) so stroke alpha masks the quad
                        try
                        {
                            forced.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                            forced.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                            forced.SetInt("_ZWrite", 0);
                            forced.DisableKeyword("_ALPHATEST_ON");
                            forced.EnableKeyword("_ALPHABLEND_ON");
                            forced.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                            forced.renderQueue = 3000;
                        }
                        catch { }

                        // apply forced material to renderer
                        renderer.material = forced;
                        matInst = renderer.material;
                    }
                }
                catch { }
            }

            var main = ps.main;
            main.startColor = color;

            // Hardcoded PS defaults (legacy path, not used by sprite trail)
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.6f);
            main.startSize     = new ParticleSystem.MinMaxCurve(0.12f, 1.0f);
            main.maxParticles  = 400;

            // Start stopped; emission will be toggled by StartTrailForShip
            ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            _emitters[ship] = ps;

            _lastActive[ship] = Time.time;

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[VFX] Created emitter for ship {ship}.");

            return ps;
        }

        public static void StartTrailForShip(object ship, Transform stern, Color color, float rateMultiplier = 1f)
        {
            // Delegate to sprite-based trail (guarantees rune glyphs across pipelines)
            try
            {
                NjordRuneSpriteTrail.StartTrailForShip(ship, stern, color, rateMultiplier);
            }
            catch { }
        }

        public static void StopTrailForShip(object ship)
        {
            try
            {
                NjordRuneSpriteTrail.StopTrailForShip(ship);
            }
            catch { }
        }

        public static void SpawnBurst(Vector3 pos, Color color, int count)
        {
            var cfg = NjordRuntimeConfig.Instance;
            if (!cfg.VFX_Enable)
                return;

            // Delegate to sprite-based burst
            try
            {
                NjordRuneSpriteTrail.SpawnBurst(pos, color, count);
            }
            catch { }
        }

        // Immediately remove and destroy any emitter associated with a ship object.
        // Safe to call from Harmony patches or other cleanup hooks.
        public static void RemoveEmitterForShip(object ship)
        {
            if (ship == null)
                return;
            try { NjordRuneSpriteTrail.RemoveEmitterForShip(ship); } catch { }

            // keep particle emitter cleanup as-is for backward-compatibility
            if (_emitters.TryGetValue(ship, out var ps) && ps != null)
            {
                try { if (ps.gameObject != null) Object.Destroy(ps.gameObject); } catch { }
            }

            _emitters.Remove(ship);
            _lastActive.Remove(ship);

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[VFX] Removed emitter for ship {ship} (destroy hook).");
        }
    }
}

namespace Njord
{
    public class NjordRuneVFX_Manager : MonoBehaviour
    {
        private float _timer = 0f;
        private const float CHECK_INTERVAL = 5f;

        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer < CHECK_INTERVAL)
                return;

            _timer = 0f;

            var cfg = NjordRuntimeConfig.Instance;
            float timeout = 15f;

            // iterate over a snapshot of keys to avoid modifying collection during enumeration
            var keys = new List<object>(NjordRuneVFX._emitters.Keys);
            foreach (var ship in keys)
            {
                if (!NjordRuneVFX._emitters.TryGetValue(ship, out var ps) || ps == null)
                {
                    NjordRuneVFX._emitters.Remove(ship);
                    NjordRuneVFX._lastActive.Remove(ship);
                    continue;
                }

                if (!NjordRuneVFX._lastActive.TryGetValue(ship, out float last))
                    last = Time.time;

                if (Time.time - last > timeout)
                {
                    try
                    {
                        if (ps.gameObject != null)
                            Object.Destroy(ps.gameObject);
                    }
                    catch { }

                    NjordRuneVFX._emitters.Remove(ship);
                    NjordRuneVFX._lastActive.Remove(ship);
                    if (NjordConfig.Debug_Enable.Value)
                        NjordDebug.Debug($"[VFX] Cleaned up emitter for ship {ship} after timeout.");
                }
            }
        }
    }
}

