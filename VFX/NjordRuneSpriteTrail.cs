using System.Collections.Generic;
using UnityEngine;
using System.Reflection;
using Njord.Core;

namespace Njord
{
    // Sprite-based rune trail: guarantees rune-shaped glyphs and alpha across render pipelines.
    public static class NjordRuneSpriteTrail
    {
        private const int POOL_INITIAL = 64;
        private const int POOL_MAX = 1024;
        private const float VISIBILITY_MULT = 5f; // default visibility multiplier requested by user

        private static Queue<GameObject> _pool = new Queue<GameObject>();
        private static GameObject _poolRoot;
        private static Sprite[] _runeSprites;  // one per rune type, picked randomly at spawn
        private static Sprite _runeSprite;     // _runeSprites[0], kept for debug quad / fallback
        private static Texture2D _runeTex;
        // pooled debug quad mesh used for unlit fallback rendering when debug is enabled
        private static Mesh _debugQuadMesh;
        private static readonly Dictionary<object, Emitter> _emitters = new Dictionary<object, Emitter>();
        private static readonly Dictionary<object, WakeSampler> _wakeSamplers = new Dictionary<object, WakeSampler>();

        private static bool _inited = false;

        private static void EnsureInit(Color color)
        {
            if (_inited)
                return;
            _inited = true;

            // Build a sprite for each of the 16 rune types so spawns can pick randomly.
            const int RUNE_COUNT = 16;
            _runeSprites = new Sprite[RUNE_COUNT];
            for (int ri = 0; ri < RUNE_COUNT; ri++)
            {
                Texture2D rt = NjordRuneTextureGenerator.GenerateRune(Color.white, ri);
                if (rt == null)
                {
                    // fallback: tiny white square
                    rt = new Texture2D(16, 16, TextureFormat.RGBA32, false);
                    Color[] p = new Color[16 * 16]; for (int i = 0; i < p.Length; i++) p[i] = Color.white;
                    rt.SetPixels(p); rt.Apply(false);
                }
                _runeSprites[ri] = Sprite.Create(rt, new Rect(0, 0, rt.width, rt.height), new Vector2(0.5f, 0.5f), 100f);
            }
            _runeTex    = NjordRuneTextureGenerator.GenerateRune(Color.white, 0); // for debug quad texture
            _runeSprite = _runeSprites[0]; // fallback reference
            NjordDebug.Debug($"[VFX-Sprite] Generated {RUNE_COUNT} rune sprites.");

            // Create pool root and prepopulate pool AFTER sprite exists so pooled renderers get a valid sprite
            _poolRoot = new GameObject("NjordRuneSpritePool");
            Object.DontDestroyOnLoad(_poolRoot);

            // Prepopulate pool
            for (int i = 0; i < POOL_INITIAL; i++)
                _pool.Enqueue(CreatePooledGO());


            NjordDebug.Log("[VFX-Sprite] Initialized rune sprite trail pool.");
        }

        private static GameObject CreatePooledGO()
        {
            GameObject go = new GameObject("NjordRuneSprite");
            go.transform.SetParent(_poolRoot.transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _runeSprite;
            sr.sortingLayerName = "Default";
            sr.sortingOrder = 5000; // render above many things
            sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var fm = go.AddComponent<RuneSprite_Fader>();
            fm.Init(ReturnToPool);

            // Create a disabled debug quad child (MeshFilter + MeshRenderer). This is cheap and
            // reused from the pool to guarantee a visible unlit fallback across render pipelines
            // when debug mode is enabled or sprites aren't visible.
            try
            {
                GameObject dbg = new GameObject("Njord_DebugQuad");
                dbg.transform.SetParent(go.transform, false);
                dbg.transform.localPosition = Vector3.zero;
                dbg.transform.localRotation = Quaternion.identity;
                var mf = dbg.AddComponent<MeshFilter>();
                mf.mesh = GetOrCreateDebugQuadMesh();
                var mr = dbg.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.enabled = false;
                dbg.SetActive(true);
            }
            catch { }

            go.SetActive(false);
            return go;
        }

        private static GameObject GetFromPool()
        {
            if (_pool.Count > 0)
                return _pool.Dequeue();

            if (_pool.Count + 1 <= POOL_MAX)
                return CreatePooledGO();

            return null; // exhausted
        }

        private static void ReturnToPool(GameObject go)
        {
            if (go == null)
                return;
            go.SetActive(false);
            go.transform.SetParent(_poolRoot.transform, false);
            if (_pool.Count < POOL_MAX)
                _pool.Enqueue(go);
            else
                Object.Destroy(go);
        }

        // Create or return a shared quad mesh lying in the XZ plane (normal = +Y). This is used
        // by the pooled debug quad child so it can be rendered with a MeshRenderer as an unlit fallback.
        private static Mesh GetOrCreateDebugQuadMesh()
        {
            if (_debugQuadMesh != null)
                return _debugQuadMesh;

            Mesh m = new Mesh();
            m.name = "Njord_DebugQuadMesh";
            // vertices in XZ plane (y = 0)
            Vector3[] verts = new Vector3[4]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3( 0.5f, 0f, -0.5f),
                new Vector3( 0.5f, 0f,  0.5f),
                new Vector3(-0.5f, 0f,  0.5f)
            };
            int[] tris = new int[6] { 0, 1, 2, 0, 2, 3 };
            Vector2[] uvs = new Vector2[4]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            m.vertices = verts;
            m.triangles = tris;
            m.uv = uvs;
            m.RecalculateNormals();
            m.RecalculateBounds();
            _debugQuadMesh = m;
            return _debugQuadMesh;
        }

        // Spawn a one-off burst of rune sprites at position
        public static void SpawnBurst(Vector3 pos, Color color, int count)
        {
            var cfg = NjordRuntimeConfig.Instance;
            if (!cfg.VFX_Enable)
                return;

            EnsureInit(color);

            float life = 2.5f * VISIBILITY_MULT;
            float baseScale = 0.45f * 2.5f; // make bursts bigger

            for (int i = 0; i < Mathf.Max(1, count); i++)
            {
                var go = GetFromPool();
                if (go == null)
                    continue;

                var sr = go.GetComponent<SpriteRenderer>();
                if (sr != null)
                {
                    sr.sprite = _runeSprites != null ? _runeSprites[Random.Range(0, _runeSprites.Length)] : _runeSprite;
                    sr.color = color;
                }

                go.transform.position = pos + Random.insideUnitSphere * 0.35f;
                go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f);
                go.SetActive(true);

                var fader = go.GetComponent<RuneSprite_Fader>();
                if (fader != null)
                {
                    Vector3 vel = (Random.onUnitSphere + Vector3.back * 1.5f) * 0.4f;
                    fader.Play(vel, life, baseScale, color);
                }
            }
        }

        // Spawn a single rune sprite at a world position (uses the same pool/fader as other spawns)
        public static void SpawnAtWorldPosition(Vector3 pos, Color color)
        {
            var cfg = NjordRuntimeConfig.Instance;
            if (!cfg.VFX_Enable)
                return;

            EnsureInit(color);

            var go = GetFromPool();
            if (go == null)
                return;

            var sr = go.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.sprite = _runeSprites != null ? _runeSprites[Random.Range(0, _runeSprites.Length)] : _runeSprite;
                sr.color = color;
            }

            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f);
            go.SetActive(true);

            var fader = go.GetComponent<RuneSprite_Fader>();
            if (fader != null)
            {
                Vector3 vel = Vector3.back * 0.6f + Random.insideUnitSphere * 0.2f;
                float life = 2.5f;
                float scale = 0.3f;
                fader.Play(vel, life, scale, color);
            }
        }

        // Start continuous trail for a ship — creates an emitter bound to the provided stern transform
        public static void StartTrailForShip(object ship, Transform stern, Color color, float rateMultiplier = 1f)
        {
            if (ship == null || stern == null)
                return;

            var cfg = NjordRuntimeConfig.Instance;
            if (!cfg.VFX_Enable)
                return;

            EnsureInit(color);

            if (_emitters.TryGetValue(ship, out var e) && e != null)
            {
                e.SetActive(true);
                e.UpdateParams(stern, color, rateMultiplier);
                return;
            }

            // Parent the emitter to the ship's root transform, NOT to the stern node.
            // The stern may live under a SpeedWake / WakeMask hierarchy that Valheim toggles
            // inactive at low speed, which propagates to children and silently disables
            // the emitter's MonoBehaviour (isActiveAndEnabled=false) even though _active=true.
            Transform stableParent = stern;
            try
            {
                // Ship is always a MonoBehaviour/Component; its root transform is stable.
                if (ship is UnityEngine.Component comp && comp.transform != null)
                    stableParent = comp.transform;
            }
            catch { }

            GameObject go = new GameObject($"NjordRuneSpriteEmitter_{ship.GetHashCode()}");
            go.transform.SetParent(stableParent, true);

            // Decide whether this emitter should use local telemetry (local-player controlled ship)
            long controller = Njord_ShipControlTracker.GetControllerForShip(ship);
            long localPID = Player.m_localPlayer?.GetPlayerID() ?? 0;
            bool useTelemetry = (controller != 0 && localPID != 0 && controller == localPID);

             var emitter = go.AddComponent<Emitter>();
             emitter.Initialize(stern, color, rateMultiplier, ReturnToPool, _runeSprite, useTelemetry);
             // Position emitter GameObject appropriately for telemetry or legacy mode
             try
             {
                 if (useTelemetry)
                 {
                     // Match the test-trail placement: 1m behind and 0.5m above stern
                     go.transform.position = stern.position - stern.forward * 1.0f + stern.up * 0.5f;
                 }
                  else
                  {
                      float offY2 = 0.25f;
                      float offZ2 = 1.0f;
                      float offX2 = 0f;

                      // Ship-specific trail adjustments
                      if (ship is UnityEngine.Component comp)
                      {
                          string shipName = comp.gameObject.name.Replace("(Clone)", "");
                          if (shipName.Contains("VikingShip_Ashlands"))
                          {
                              // Drakkar: move left 0.55m and back 1.2m
                              offX2 = 0.55f;
                              offZ2 = 2.2f;
                          }
                          else if (shipName.Contains("VikingShip"))
                          {
                              // Longship: move back 1.2m
                              offZ2 = 2.2f;
                          }
                      }

                      go.transform.position = stern.TransformPoint(new Vector3(offX2, -offY2, -offZ2));
                  }
             }
             catch { }
            _emitters[ship] = emitter;

            // The emitter is a child of the ship, so Unity destroys it with the hull on every teardown
            // path (wreck, dismantle, zone unload, logout). What Unity cannot do is drop the _emitters /
            // _wakeSamplers entries keyed on the ship: a stale entry reads as a "null" emitter and keeps
            // the Ship key alive. A component on the ship's own GameObject gets the OnDestroy call and
            // clears the books. (This replaced a Harmony patch on Ship.OnDestroy, which never existed.)
            try
            {
                if (ship is UnityEngine.Component shipComp && shipComp.gameObject != null)
                {
                    var cleanup = shipComp.gameObject.GetComponent<Njord.Patches.NjordShipEmitterCleanup>();
                    if (cleanup == null)
                        cleanup = shipComp.gameObject.AddComponent<Njord.Patches.NjordShipEmitterCleanup>();
                    cleanup.Ship = ship;
                }
            }
            catch { }

             NjordDebug.Log("[VFX-Sprite] Created sprite emitter for ship.");
             // If configured, try to piggyback on any existing wake ParticleSystem to sample positions
             try
             {
                 // Wake sampling disabled - use sprite trail only
             }
            catch { }
        }

        public static void StopTrailForShip(object ship)
        {
            if (ship == null)
                return;

            if (_emitters.TryGetValue(ship, out var e) && e != null)
            {
                e.SetActive(false);
            }
        }

        public static void RemoveEmitterForShip(object ship)
        {
            if (ship == null)
                return;

            if (_emitters.TryGetValue(ship, out var e) && e != null)
            {
                try { if (e.gameObject != null) Object.Destroy(e.gameObject); } catch { }
            }

            _emitters.Remove(ship);
            if (_wakeSamplers.TryGetValue(ship, out var ws) && ws != null)
            {
                try { if (ws.gameObject != null) Object.Destroy(ws.gameObject); } catch { }
                _wakeSamplers.Remove(ship);
            }
        }

        // Dump emitter state to debug log (useful for runtime diagnosis)
        public static void DumpEmitters()
        {
            NjordDebug.Info($"[VFX-Sprite] Emitters: count={_emitters.Count} pool={_pool.Count}");
            foreach (var kv in _emitters)
            {
                var key = kv.Key;
                var e = kv.Value;
                if (e == null)
                {
                    NjordDebug.Info($"[VFX-Sprite] Emitter for {key}: null");
                    continue;
                }

                System.Type et = e.GetType();
                object active = et.GetField("_active", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(e);
                object cachedY = et.GetField("_cachedWaterY", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(e);
                object lastSample = et.GetField("_lastWaterSampleTime", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(e);
                object mask = et.GetField("_waterMask", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(e);
                object useTelemetry = et.GetField("_useTelemetry", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(e);
                object lastSpawnPos = et.GetField("_lastSpawnPos", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(e);

                // Reflect stern reference to detect destroyed/null transforms
                object sternRef = et.GetField("_stern", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(e);
                bool sternAlive = sternRef is UnityEngine.Object uObj ? (uObj != null) : (sternRef != null);

                NjordDebug.Info($"[VFX-Sprite] Emitter for {key}: active={active} enabled={e.isActiveAndEnabled} tele={useTelemetry} cachedY={cachedY} lastSpawnPos={lastSpawnPos} lastSample={lastSample} mask={mask} sternAlive={sternAlive}");
            }
        }

        // Emitter MonoBehaviour: spawns rune sprites at water level as the ship moves
        private class Emitter : MonoBehaviour
        {
            // ── Core state ──────────────────────────────────────────────────────────
            private Transform _stern;
            private Color _color = Color.white;
            private float _life  = 1.2f;
            private float _scale = 0.7f;
            private float _spacing = 0.6f;
            private Vector3 _lastSpawnPos;
            private System.Action<GameObject> _returnToPool;
            private Sprite _sprite;
            private bool _active = true;
            private bool _useTelemetry = false;

            // ── Water Y tracking ────────────────────────────────────────────────────
            private float _cachedWaterY = float.MinValue;
            private float _lastWaterSampleTime = -10f;
            private const float WATER_SAMPLE_INTERVAL = 0.1f;
            private const float WATER_SURFACE_OFFSET  = 0.02f;

            // ── Layer mask (non-telemetry raycasts) ─────────────────────────────────
            private int  _waterMask = 0;
            private bool _usedAllLayersFallback = false;
            private bool _loggedLayerResolution = false;

            // ── Debug rate-limits ───────────────────────────────────────────────────
            private float _lastSpawnDebugLog = -10f;
            private const float SPAWN_DEBUG_LOG_INTERVAL = 1f;
            private bool _debugNotified = false;

            // ───────────────────────────────────────────────────────────────────────
            public void Initialize(Transform stern, Color color, float rateMultiplier,
                                   System.Action<GameObject> returnToPool, Sprite sprite, bool useTelemetry)
            {
                _stern        = stern;
                _useTelemetry = useTelemetry;
                _color        = color;
                _sprite       = sprite;
                _returnToPool = returnToPool;
                _active       = true;

                var cfg  = NjordRuntimeConfig.Instance;
                _life    = 2.5f;
                _scale   = 0.3f * 1.378125f; // 1.25 × 1.05 × 1.05 (+5% again)
                _spacing = 0.6f * 0.833f;   // ÷1.2 (+20% density)

                // Tracking starts at current stern position; first spawn fires once ship moves _spacing meters.
                _lastSpawnPos = _stern != null ? _stern.position : Vector3.zero;

                // Seed water Y for telemetry emitters so first frame has a valid Y.
                if (_useTelemetry && _stern != null)
                {
                    try
                    {
                        float seedY = GetRealisticTelemetryWaterY();
                        _cachedWaterY = seedY;
                        NjordDebug.Debug($"[VFX-Sprite] Telemetry emitter seeded cachedY={seedY:F2}");
                    }
                    catch { }
                }

                // Resolve water layer mask.
                {
                    string configured = null;
                    string resolvedName = null;
                    var candidates = new List<string>();
                    if (!string.IsNullOrEmpty(configured)) candidates.Add(configured);
                    candidates.AddRange(new string[] { "Water", "water", "WaterSurface", "Ocean", "Sea", "SeaWater", "WaterPlane" });
                    foreach (var n in candidates)
                    {
                        if (string.IsNullOrEmpty(n)) continue;
                        int li = LayerMask.NameToLayer(n);
                        if (li >= 0) { _waterMask = 1 << li; resolvedName = n; _usedAllLayersFallback = false; break; }
                    }
                    if (resolvedName == null)
                    {
                        if (NjordConfig.Debug_Enable?.Value == true)
                        { _waterMask = Physics.AllLayers; _usedAllLayersFallback = true; }
                        else
                        { _waterMask = 0; _usedAllLayersFallback = false; }
                    }
                    if (!_loggedLayerResolution)
                    {
                        string used = resolvedName ?? (_usedAllLayersFallback ? "(AllLayers)" : "(none)");
                        NjordDebug.Debug($"[VFX-Sprite] Resolved water layer -> '{used}' mask={_waterMask}");
                        _loggedLayerResolution = true;
                    }
                }

                // Immediate water sample for non-telemetry emitters.
                if (!_useTelemetry && _stern != null)
                {
                    try
                    {
                        int mask = _waterMask;
                        if (mask == 0 && NjordConfig.Debug_Enable?.Value == true)
                            mask = Physics.AllLayers;
                        if (mask != 0)
                        {
                            RaycastHit hit;
                            if (Physics.Raycast(_stern.position, Vector3.down, out hit, 10f, mask) ||
                                Physics.Raycast(_stern.position, Vector3.up,   out hit, 10f, mask))
                            {
                                _cachedWaterY = hit.point.y;
                                NjordDebug.Debug($"[VFX-Sprite] Immediate water sample cachedY={_cachedWaterY:F2}");
                            }
                        }
                    }
                    catch { }
                }
            }

            public void UpdateParams(Transform stern, Color color, float rateMultiplier)
            {
                _stern = stern ?? _stern;
                _color = color;
                _spacing = 0.6f;
            }

            public void SetActive(bool v) { _active = v; }

            private float GetRealisticTelemetryWaterY()
            {
                float sternY = _stern != null ? _stern.position.y : 0f;
                float teleY  = Njord_Telemetry.WaterLevel;
                float boatY  = Njord_Telemetry.BoatY;
                if (float.IsNaN(teleY) || float.IsInfinity(teleY)) return sternY;
                float adjusted = teleY;
                if (_stern != null && !float.IsNaN(boatY) && !float.IsInfinity(boatY) && Mathf.Abs(boatY) > 1e-4f)
                    adjusted = teleY + (sternY - boatY);
                return Mathf.Clamp(adjusted, sternY - 3f, sternY + 3f);
            }

            private void Update()
            {
                if (!_active) return;
                if (_stern == null)
                {
                    _active = false;
                    NjordDebug.Warn("[VFX-Sprite] Emitter stern destroyed; deactivating.");
                    return;
                }

                // ── 1. Update water Y ────────────────────────────────────────────────
                if (_useTelemetry)
                {
                    try
                    {
                        float teleY = Njord_Telemetry.WaterLevel;
                        float boatY = Njord_Telemetry.BoatY;
                        if (!float.IsNaN(teleY) && !float.IsInfinity(teleY))
                        {
                            float adjusted = teleY;
                            if (!float.IsNaN(boatY) && Mathf.Abs(boatY) > 1e-4f)
                                adjusted = teleY + (_stern.position.y - boatY);
                            _cachedWaterY = Mathf.Clamp(adjusted, _stern.position.y - 3f, _stern.position.y + 3f);
                        }
                    }
                    catch { }
                }
                else if (Time.time - _lastWaterSampleTime > WATER_SAMPLE_INTERVAL)
                {
                    _lastWaterSampleTime = Time.time;
                    int mask = _waterMask;
                    if (mask == 0 && NjordConfig.Debug_Enable?.Value == true)
                        mask = Physics.AllLayers;
                    if (mask != 0)
                    {
                        try
                        {
                            RaycastHit hit;
                            if (Physics.Raycast(_stern.position, Vector3.down, out hit, 10f, mask) ||
                                Physics.Raycast(_stern.position, Vector3.up,   out hit, 10f, mask))
                                _cachedWaterY = hit.point.y;
                        }
                        catch { }
                    }
                }

                // Fallback: use stern Y if water never sampled.
                if (_cachedWaterY == float.MinValue)
                    _cachedWaterY = _stern.position.y;

                // ── 2. XZ distance check ─────────────────────────────────────────────
                float dx = _stern.position.x - _lastSpawnPos.x;
                float dz = _stern.position.z - _lastSpawnPos.z;
                if (dx * dx + dz * dz < _spacing * _spacing)
                    return;

                // ── 3. 5-rune wake fan: outer, mid, and center ──────────────────────────
                // Fills the gap between center and edges like a boat's spreading wake.
                const float FAN       = 1.8f;
                const float MID       = FAN * 0.5f;   // 0.9 m — fills the red-line gap
                const float SCALE     = 1.1475f;      // increased by 35% from 0.85f
                const float SCALE_MID = 0.837f;       // increased by 35% from 0.62f - smaller fill runes
                Vector3 waterPos = new Vector3(
                    _stern.position.x,
                    _cachedWaterY + WATER_SURFACE_OFFSET,
                    _stern.position.z);
                Vector3 sternRight = new Vector3(_stern.right.x, 0f, _stern.right.z).normalized;
                // center
                SpawnOneAt(waterPos + sternRight * Random.Range(-0.15f, 0.15f), SCALE);
                // mid port & starboard (gap fill)
                SpawnOneAt(waterPos - sternRight * MID  + sternRight * Random.Range(-0.15f, 0.15f), SCALE_MID);
                SpawnOneAt(waterPos + sternRight * MID  + sternRight * Random.Range(-0.15f, 0.15f), SCALE_MID);
                // outer port & starboard
                SpawnOneAt(waterPos - sternRight * FAN  + sternRight * Random.Range(-0.15f, 0.15f), SCALE);
                SpawnOneAt(waterPos + sternRight * FAN  + sternRight * Random.Range(-0.15f, 0.15f), SCALE);
                _lastSpawnPos = _stern.position;
            }

            public bool TrySpawnAt(Vector3 worldPos)
            {
                if (!_active || _stern == null) return false;
                float dx = worldPos.x - _lastSpawnPos.x;
                float dz = worldPos.z - _lastSpawnPos.z;
                if (dx * dx + dz * dz < _spacing * _spacing) return false;
                if (_useTelemetry)
                {
                    try { worldPos.y = GetRealisticTelemetryWaterY() + WATER_SURFACE_OFFSET; } catch { }
                }
                _lastSpawnPos = worldPos;
                SpawnOneAt(worldPos);
                return true;
            }

            private void SpawnOneAt(Vector3 spawnPos, float scaleMultiplier = 1.0f)
            {
                // Telemetry path: override Y to authoritative water surface so runes
                // burst upward from the waterline, consistent with the non-telemetry path.
                if (_useTelemetry)
                {
                    try
                    {
                        spawnPos.y = GetRealisticTelemetryWaterY() + WATER_SURFACE_OFFSET;
                    }
                    catch { }
                }

                var go = GetFromPool();
                if (go == null)
                    return;

                var sr = go.GetComponent<SpriteRenderer>();
                if (sr != null)
                {
                    sr.sprite = (_runeSprites != null && _runeSprites.Length > 0)
                        ? _runeSprites[Random.Range(0, _runeSprites.Length)]
                        : _sprite;
                    sr.color = _color;
                    if (sr.sprite == null)
                    {
                        NjordDebug.Warn($"[VFX-Sprite] SpawnOneAt: sprite is null for spawned GO at {spawnPos}");
                    }
                    // If debug is enabled, force a known-working sprite material and boost scale to aid visibility
                    try
                    {
                        var cfg = NjordRuntimeConfig.Instance;
                        if (cfg != null && cfg.Debug_Enable)
                        {
                            Shader sh = Shader.Find("Sprites/Default");
                            if (sh != null)
                            {
                                try { sr.material = new Material(sh); } catch { }
                            }
                        }
                    }
                    catch { }
                }

                // Place at requested spawn position; fully random orientation so pieces look chaotic in the air
                go.transform.position = spawnPos;
                go.transform.rotation = Quaternion.Euler(
                    Random.Range(0f, 360f),
                    Random.Range(0f, 360f),
                    Random.Range(0f, 360f));
                go.SetActive(true);

                // Debug diagnostics and force-visible helpers (only when debug enabled)
                try
                {
                    var cfgDbg = NjordRuntimeConfig.Instance;
                    if (cfgDbg != null && cfgDbg.Debug_Enable)
                    {
                        // Rate-limited spawn log
                        if (Time.time - _lastSpawnDebugLog > SPAWN_DEBUG_LOG_INTERVAL)
                        {
                            string spriteNull = (sr == null || sr.sprite == null) ? "(sprite-null)" : "(sprite-ok)";
                            NjordDebug.Info($"[VFX-Sprite] SpawnOneAt: pos={spawnPos} cachedY={_cachedWaterY} {spriteNull} goLayer={go.layer} sortingOrder={(sr!=null?sr.sortingOrder:-1)} active={go.activeSelf}");
                            _lastSpawnDebugLog = Time.time;
                        }

                        // One-time on-screen notification per-emitter to confirm debug spawns
                        if (!_debugNotified)
                        {
                            try { MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft, "Njord VFX debug spawns active"); } catch { }
                            _debugNotified = true;
                        }

                        // Force a known-working sprite material and push sorting/layer to ensure visibility
                        try
                        {
                            if (sr != null)
                            {
                                Shader sh2 = Shader.Find("Sprites/Default");
                                if (sh2 != null)
                                {
                                    try { sr.material = new Material(sh2); } catch { }
                                }
                                sr.sortingOrder = 32767;
                            }
                            go.layer = 0; // Default layer

                                // DEBUG FALLBACK: enable pooled unlit quad and assign rune texture so we can
                                // always confirm a visible marker across render pipelines. The quad is a child
                                // created in CreatePooledGO and reused; we only enable and configure it here.
                                try
                                {
                                    Transform dbg = go.transform.Find("Njord_DebugQuad");
                                    if (dbg != null)
                                    {
                                        var mr = dbg.GetComponent<MeshRenderer>();
                                        var mf = dbg.GetComponent<MeshFilter>();
                                        if (mr != null && mf != null)
                                        {
                                            // ensure material assigned
                                            if (mr.sharedMaterial == null)
                                            {
                                                Shader u = Shader.Find("Unlit/Texture") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
                                                if (u != null)
                                                {
                                                    try
                                                    {
                                                        var mat = new Material(u);
                                                        if (mat.HasProperty("_MainTex"))
                                                        {
                                                            if (_runeTex != null) mat.SetTexture("_MainTex", _runeTex);
                                                        }
                                                        if (mat.HasProperty("_Color")) mat.SetColor("_Color", _color);
                                                        mat.renderQueue = 5000;
                                                        mr.material = mat;
                                                    }
                                                    catch { }
                                                }
                                            }

                                            // size the quad to a sensible value so it's clearly visible. Use runtime config
                                            // as a guide when available (debug spawns get a larger scale).
                                            try
                                            {
                                                var cfg2 = NjordRuntimeConfig.Instance;
                                                float size = Mathf.Max(0.25f, cfg2.Debug_Enable ? 1.5f : 0.6f);
                                                // Debug sphere marker removed to prevent physics collision bugs when Debug_Enable is true.
                                                dbg.localScale = Vector3.one * size;
                                            }
                                            catch { dbg.localScale = Vector3.one * 0.6f; }

                                            mr.enabled = true;
                                            // ensure rendering dominance
                                            try { mr.material.renderQueue = 5000; } catch { }
                                        }
                                    }
                                }
                                catch { }

                        }
                        catch { }
                    }
                }
                catch { }

                var fader = go.GetComponent<RuneSprite_Fader>();
                if (fader != null)
                {
                    // Spray: runes rise from the water surface before fading
                    float upSpeed   = Random.Range(1.5f, 3.5f);
                    float backSpeed = Random.Range(0.2f, 0.7f);
                    float sideSpeed = Random.Range(-0.4f, 0.4f);
                    Vector3 vel = Vector3.up * upSpeed
                                + (-_stern.forward * backSpeed)
                                + (_stern.right    * sideSpeed);
                    fader.Play(vel, _life, _scale * scaleMultiplier, _color);
                }
            }

            
        }

        private class RuneSprite_Fader : MonoBehaviour
        {
            private SpriteRenderer _sr;
            private Vector3 _vel;
            private Vector3 _angularVelocity;   // random tumble, degrees/s per axis
            private float _life;
            private float _age;
            private float _startScale;
            private Color _startColor;
            private System.Action<GameObject> _onFinish;

            // Magical dissolve: very slight gravity keeps a hint of arc,
            // drag decelerates runes to a mid-air hover before they dissolve.
            private const float GRAVITY = -0.35f;
            private const float DRAG    = 2.8f;   // exponential velocity decay (per second)

            public void Init(System.Action<GameObject> onFinish)
            {
                _sr = GetComponent<SpriteRenderer>();
                _onFinish = onFinish;
            }

            public void Play(Vector3 velocity, float life, float startScale, Color color)
            {
                _vel        = velocity;
                _life       = Mathf.Max(0.01f, life);
                _age        = 0f;
                _startScale = Mathf.Max(0.01f, startScale);
                _startColor = color;
                // Random tumble speed for each axis (degrees per second)
                _angularVelocity = new Vector3(
                    Random.Range(-240f, 240f),
                    Random.Range(-240f, 240f),
                    Random.Range(-240f, 240f));
                if (_sr != null)
                {
                    _sr.color = color;
                    _sr.transform.localScale = Vector3.one * _startScale;
                }
            }

            private void Update()
            {
                float dt = Time.deltaTime;
                _age += dt;

                // Drag: exponential velocity decay so runes decelerate to a hover
                _vel *= Mathf.Exp(-DRAG * dt);
                _vel.y += GRAVITY * dt;
                transform.position += _vel * dt;

                // Tumble: spin on all axes while in the air
                transform.Rotate(_angularVelocity * dt, Space.World);

                float t = Mathf.Clamp01(_age / _life);
                if (_sr != null)
                {
                    // Magical dissolve: hold full brightness for 30% of life,
                    // then shimmer-fade to nothing over the remaining 70%.
                    float alpha;
                    if (t < 0.3f)
                    {
                        alpha = 1f;
                    }
                    else
                    {
                        float fadeT = (t - 0.3f) / 0.7f;          // 0→1 over dissolve window
                        fadeT = fadeT * fadeT;                     // ease-in: slow start → fast end
                        alpha = 1f - fadeT;
                        alpha *= 1f + 0.28f * Mathf.Sin(_age * 18f); // shimmer pulse
                        alpha  = Mathf.Clamp01(alpha);
                    }
                    Color c = _startColor;
                    c.a = _startColor.a * alpha;
                    _sr.color = c;

                    // Scale dissolves fully to 0 (vanishes, not shrinks to a dot)
                    float s = t < 0.3f
                        ? _startScale
                        : Mathf.Lerp(_startScale, 0f, (t - 0.3f) / 0.7f);
                    _sr.transform.localScale = Vector3.one * Mathf.Max(0f, s);
                    _sr.transform.localScale = Vector3.one * s;
                }

                if (_age >= _life)
                    _onFinish?.Invoke(this.gameObject);
            }
        }

        // WakeSampler: samples a ParticleSystem under the ship stern and spawns rune sprites at particle positions
        private class WakeSampler : MonoBehaviour
        {
            private ParticleSystem _ps;
            private ParticleSystem.Particle[] _buffer = new ParticleSystem.Particle[512];
            private float _interval = 0.1f;
            private float _last = 0f;
            private Color _color = Color.white;
            private Emitter _emitterRef;

            public void Init(ParticleSystem ps, Color color, float rate, Emitter emitterRef)
            {
                _ps = ps;
                _color = color;
                _interval = Mathf.Max(0.05f, 1f / Mathf.Max(1f, rate));
                _last = Time.time - _interval;
                _emitterRef = emitterRef;
            }

            private void Update()
            {
                try
                {
                    var cfg = NjordRuntimeConfig.Instance;
                    if (!cfg.VFX_Enable || _ps == null || _emitterRef == null)
                        return;

                    if (Time.time - _last < _interval)
                        return;
                    _last = Time.time;

                    int count = _ps.GetParticles(_buffer);
                    if (count <= 0)
                        return;

                    int samples = Mathf.Min(4, count);
                    int step = Mathf.Max(1, count / samples);
                    for (int i = 0; i < count; i += step)
                    {
                        Vector3 worldPos = _ps.transform.TransformPoint(_buffer[i].position);
                        // Ask the emitter to spawn at this particle position while honoring
                        // spacing rules (prevents stacking and keeps trail consistency).
                        try { _emitterRef.TrySpawnAt(worldPos); } catch { }
                    }
                }
                catch { }
            }
        }
    }
}













