using System.Collections.Generic;
using UnityEngine;
using Njord.Core;

namespace Njord
{
    // New piggyback-based rune spawner: samples wake ParticleSystems when available,
    // falls back to raycasts, enforces spacing and speed to avoid stacked runes.
    public static class NjordRunePiggyback
    {
        private const int POOL_INITIAL = 64;
        private const int POOL_MAX = 1024;

        private static Queue<GameObject> _pool = new Queue<GameObject>();
        private static GameObject _poolRoot;
        private static Texture2D _runeTex;
        private static Sprite _runeSprite;
        private static Mesh _debugQuadMesh;
        private static bool _inited = false;
        // Orientation mode for spawned runes — useful for runtime toggling when pipeline/orientation differs
        public enum OrientationMode { Flat, FlatInverted, Upright, CameraFacing }
        private static OrientationMode _spawnOrientation = OrientationMode.Flat;

        private static readonly Dictionary<object, Emitter> _emitters = new Dictionary<object, Emitter>();

        private static bool IsDebugEnabled()
        {
            try
            {
                var rc = NjordRuntimeConfig.Instance;
                if (rc != null && rc.Debug_Enable) return true;
            }
            catch { }
            try { if (NjordConfig.Debug_Enable != null && NjordConfig.Debug_Enable.Value) return true; } catch { }
            return false;
        }

        private static void EnsureInit()
        {
            if (_inited) return;
            _inited = true;

            _runeTex = NjordRuneTextureGenerator.GenerateRune(NjordConfig.VFX_Color?.Value ?? new Color(0.3f,0.6f,1f,1f));
            if (_runeTex != null)
            {
                _runeSprite = Sprite.Create(_runeTex, new Rect(0,0,_runeTex.width,_runeTex.height), new Vector2(0.5f,0.5f), 100f);
            }
            else
            {
                Texture2D fb = new Texture2D(16,16,TextureFormat.RGBA32,false);
                Color[] pix = new Color[16*16];
                for (int i=0;i<pix.Length;i++) pix[i] = Color.white;
                fb.SetPixels(pix);
                fb.Apply(false);
                _runeTex = fb;
                _runeSprite = Sprite.Create(_runeTex, new Rect(0,0,fb.width,fb.height), new Vector2(0.5f,0.5f), 100f);
            }

            _poolRoot = new GameObject("NjordRunePiggybackPool");
            Object.DontDestroyOnLoad(_poolRoot);
            for (int i=0;i<POOL_INITIAL;i++) _pool.Enqueue(CreatePooledGO());
        }

        private static Mesh GetOrCreateDebugQuadMesh()
        {
            if (_debugQuadMesh != null) return _debugQuadMesh;
            Mesh m = new Mesh();
            m.name = "Njord_DebugQuadMesh";
            Vector3[] verts = new Vector3[4]
            {
                new Vector3(-0.5f,0f,-0.5f),
                new Vector3(0.5f,0f,-0.5f),
                new Vector3(0.5f,0f,0.5f),
                new Vector3(-0.5f,0f,0.5f)
            };
            int[] tris = new int[6] {0,1,2,0,2,3};
            Vector2[] uvs = new Vector2[4]
            {
                new Vector2(0f,0f), new Vector2(1f,0f), new Vector2(1f,1f), new Vector2(0f,1f)
            };
            m.vertices = verts;
            m.triangles = tris;
            m.uv = uvs;
            m.RecalculateNormals();
            m.RecalculateBounds();
            _debugQuadMesh = m;
            return _debugQuadMesh;
        }

        private static GameObject CreatePooledGO()
        {
            GameObject go = new GameObject("NjordRune");
            go.transform.SetParent(_poolRoot.transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _runeSprite;
            sr.sortingLayerName = "Default";
            sr.sortingOrder = 5000;
            sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // Force a known-working sprite material so runes are visible across pipelines by default
            try
            {
                Shader sh = Shader.Find("Sprites/Default");
                if (sh != null)
                {
                    var mat = new Material(sh);
                    if (mat.HasProperty("_MainTex") && _runeTex != null) mat.SetTexture("_MainTex", _runeTex);
                    sr.material = mat;
                }
            }
            catch { }

            var f = go.AddComponent<RuneFader>();
            f.Init(ReturnToPool);

            // debug quad child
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
            }
            catch { }

            go.SetActive(false);
            return go;
        }

        private static GameObject GetFromPool()
        {
            if (!_inited) EnsureInit();
            if (_pool.Count>0) return _pool.Dequeue();
            if (_pool.Count+1 <= POOL_MAX) return CreatePooledGO();
            return null;
        }

        private static void ReturnToPool(GameObject go)
        {
            if (go==null) return;
            go.SetActive(false);
            go.transform.SetParent(_poolRoot.transform, false);
            if (_pool.Count < POOL_MAX) _pool.Enqueue(go); else Object.Destroy(go);
        }

        // API: spawn a burst (used for control burst)
        public static void SpawnBurst(Vector3 pos, Color color, int count)
        {
            if (!NjordConfig.VFX_Enable.Value) return;
            EnsureInit();
            float life = 2.5f;
            float baseScale = 0.45f * 2.5f;
            for (int i=0;i<Mathf.Max(1,count);i++)
            {
                var go = GetFromPool(); if (go==null) continue;
                var sr = go.GetComponent<SpriteRenderer>(); if (sr!=null) { sr.sprite = _runeSprite; sr.color = color; }
                go.transform.position = pos + Random.insideUnitSphere * 0.35f;
                go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f,360f),0f);
                go.SetActive(true);
                var f = go.GetComponent<RuneFader>(); if (f!=null) { Vector3 vel = (Random.onUnitSphere + Vector3.back*1.5f)*0.4f; f.Play(vel, life, baseScale, color); }
            }
        }

        // Start trail for a ship, creating an Emitter attached to stern
        public static void StartTrailForShip(object ship, Transform stern, Color color, float rateMultiplier = 1f)
        {
            if (ship==null || stern==null) return;
            if (!NjordConfig.VFX_Enable.Value) return;
            EnsureInit();

            if (_emitters.TryGetValue(ship, out var e) && e!=null)
            {
                e.SetActive(true);
                e.UpdateParams(stern,color,rateMultiplier);
                return;
            }

            GameObject go = new GameObject($"NjordRuneEmitter_{ship.GetHashCode()}");
            go.transform.SetParent(stern, true);
            go.transform.position = stern.TransformPoint(new Vector3(0f, -0.25f, -1.0f));
            var emitter = go.AddComponent<Emitter>();
            try
            {
                emitter.Initialize(stern, color, rateMultiplier, ReturnToPool, _runeSprite, _runeTex);
                _emitters[ship] = emitter;
                if (IsDebugEnabled()) { try { NjordDebug.Info($"[VFX-Piggyback] Created emitter for ship {ship} (stern={stern?.name})"); } catch { } }
                if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Created emitter for ship {ship} (stern={stern?.name})"); } catch { } }
            }
            catch (System.Exception ex)
            {
                if (IsDebugEnabled()) { try { Plugin.Log.LogWarning($"[VFX-Piggyback] Failed to initialize emitter for ship {ship}: {ex.Message}"); } catch { } }
                if (IsDebugEnabled()) { try { NjordDebug.Warn($"[VFX-Piggyback] Failed to initialize emitter for ship {ship}: {ex.Message}"); } catch { } }
                try { if (emitter != null && emitter.gameObject != null) Object.Destroy(emitter.gameObject); } catch { }
            }
        }

        public static void StopTrailForShip(object ship)
        {
            if (ship==null) return;
            if (_emitters.TryGetValue(ship, out var e) && e!=null) e.SetActive(false);
        }

        public static void RemoveEmitterForShip(object ship)
        {
            if (ship==null) return;
            if (_emitters.TryGetValue(ship, out var e) && e!=null) { try { if (e.gameObject!=null) Object.Destroy(e.gameObject); } catch {} }
            _emitters.Remove(ship);
        }

        // Dump emitter state for diagnostics
        public static void DumpEmitters()
        {
            try
            {
                // Log to Plugin.Log so dump is visible even when Debug_Enable is false
                if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Emitters: count={_emitters.Count} pool={_pool.Count}"); } catch { } }
                foreach (var kv in _emitters)
                {
                    var key = kv.Key;
                    var e = kv.Value;
                    if (e == null)
                    {
                        if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Emitter for {key}: null"); } catch { } }
                        continue;
                    }
                    if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Emitter for {key}: active={e.isActiveAndEnabled} go={e.gameObject?.name}"); } catch { } }
                }
            }
            catch { }
        }

        // Try spawn at world position (useful for tests)
        public static void SpawnAtWorldPosition(Vector3 pos, Color color)
        {
            // Delegate to unified visual spawner so test trail and wake trail behave identically
            SpawnVisual(pos, color, _runeSprite, _runeTex, null, null);
        }

        // Unified visual spawn: centralize pooling/material/quad/sphere/debug logic so all spawns look identical
        private static void SpawnVisual(Vector3 pos, Color color, Sprite sprite, Texture2D tex, Vector3? velocityOverride, Transform stern)
        {
            if (!NjordConfig.VFX_Enable.Value) return;
            EnsureInit();
            var go = GetFromPool(); if (go==null) return;
            var sr = go.GetComponent<SpriteRenderer>(); if (sr!=null) { sr.sprite = sprite ?? _runeSprite; sr.color = color; sr.sortingLayerName = "Default"; sr.sortingOrder = 32767; }
            go.transform.position = pos;
            // apply configured orientation mode
            try
            {
                switch (_spawnOrientation)
                {
                    case OrientationMode.Flat:
                        go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f,360f), 0f);
                        break;
                    case OrientationMode.FlatInverted:
                        go.transform.rotation = Quaternion.Euler(-90f, Random.Range(0f,360f), 0f);
                        break;
                    case OrientationMode.Upright:
                        go.transform.rotation = Quaternion.Euler(0f, Random.Range(0f,360f), 0f);
                        break;
                    case OrientationMode.CameraFacing:
                        if (Camera.main != null) go.transform.rotation = Quaternion.LookRotation(Camera.main.transform.forward);
                        else go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f,360f), 0f);
                        break;
                    default:
                        go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f,360f), 0f);
                        break;
                }
            }
            catch { go.transform.rotation = Quaternion.Euler(90f, Random.Range(0f,360f), 0f); }
            go.SetActive(true);

            float life = 2.5f;
            float scale = 0.3f * 2.5f;

            Vector3 vel;
            if (velocityOverride.HasValue) vel = velocityOverride.Value;
            else if (stern != null) vel = -stern.forward * Random.Range(0.6f, 1.2f) + stern.right * Random.Range(-0.25f, 0.25f) + stern.up * Random.Range(-0.05f, 0.05f);
            else vel = Vector3.back * 0.6f + Random.insideUnitSphere * 0.2f;

            var f = go.GetComponent<RuneFader>(); if (f!=null) { try { f.Play(vel, life, scale, color); } catch { try { f.Play(vel, life, scale, color); } catch { } } }

            // ensure visible layer/sorting to maximize chance of being seen
            try { go.layer = 0; var sr2 = go.GetComponent<SpriteRenderer>(); if (sr2!=null) sr2.sortingOrder = 32767; } catch { }

            // Debug: enable pooled unlit quad fallback for visibility when requested
            try
            {
                if (IsDebugEnabled())
                {
                    Transform dbg = go.transform.Find("Njord_DebugQuad");
                    if (dbg != null)
                    {
                        var mr = dbg.GetComponent<MeshRenderer>();
                        if (mr != null)
                        {
                            if (mr.sharedMaterial == null)
                            {
                                Shader u = Shader.Find("Unlit/Texture") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
                                if (u != null)
                                {
                                    try
                                    {
                                        var mat = new Material(u);
                                        if (mat.HasProperty("_MainTex") && tex != null) mat.SetTexture("_MainTex", tex);
                                        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
                                        mr.material = mat;
                                    }
                                    catch { }
                                }
                            }
                            dbg.localScale = Vector3.one * 0.3f;
                            mr.enabled = true;
                            try { mr.material.renderQueue = 5000; } catch { }
                                if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Spawned debug quad at {pos}"); } catch { } }
                        }
                    }
                }
            }
            catch { }

            if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] DoSpawn at {pos}"); } catch { } }

            // Debug sphere marker removed to prevent physics collision bugs when Debug_Enable is true.
        }

        // ---------- Nested types ----------
        private class Emitter : MonoBehaviour
        {
            private Transform _stern;
            private Color _color = Color.white;
            private float _spacing = 0.6f;
            private Vector3 _lastSpawnPos = Vector3.zero;
            private System.Action<GameObject> _returnToPool;
            private Sprite _sprite;
            private Texture2D _tex;
            private bool _active = true;
            private ParticleSystem _wakePS;
            private ParticleSystem.Particle[] _buffer = new ParticleSystem.Particle[512];
            private float _wakeInterval = 0.1f;
            private float _lastWake = 0f;
            private float _lastSternTime = 0f;
            private Vector3 _lastSternPos = Vector3.zero;
            private float _minSpeed = 0.5f;
            private float _lastLogTime = -10f;

            public void Initialize(Transform stern, Color color, float rateMultiplier, System.Action<GameObject> returnToPool, Sprite sprite, Texture2D tex)
            {
                _stern = stern; _color = color; _returnToPool = returnToPool; _sprite = sprite; _tex = tex;
                _spacing = 0.6f;
                _wakeInterval = 0.1f;
                _minSpeed = 0.5f;
                // In debug mode, allow a lower min speed so testers can observe trail behavior
                try { if (NjordConfig.Debug_Enable != null && NjordConfig.Debug_Enable.Value) _minSpeed = Mathf.Min(_minSpeed, 0.1f); } catch { }
                // initialize last spawn far away so first spawn allowed
                _lastSpawnPos = _stern != null ? _stern.TransformPoint(new Vector3(0f, -0.25f, -1.0f)) - Vector3.one*1000f : Vector3.zero;
                _lastSternPos = _stern!=null ? _stern.position : Vector3.zero;
                _lastSternTime = Time.time;
                _active = true;

                // find wake ps if configured
                try
                {
                    var pss = _stern.GetComponentsInChildren<ParticleSystem>(true);
                    ParticleSystem chosen = null;
                    foreach (var ps in pss)
                    {
                        if (ps==null) continue;
                        var n = ps.gameObject.name.ToLowerInvariant();
                        if (n.Contains("wake") || n.Contains("trail") || n.Contains("speed") || n.Contains("mask")) { chosen = ps; break; }
                    }
                    if (chosen==null && pss.Length>0) chosen = pss[0];
                    _wakePS = chosen;
                                if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Emitter init: wakePS={( _wakePS!=null ? _wakePS.gameObject.name : "(none)" )}"); } catch { } }
                                // If there is no wake ParticleSystem to piggyback on, disable this emitter
                                // because the sprite-based trail subsystem is the canonical trail emitter
                                // and we don't want duplicate/competing fallback raycast logic.
                                if (_wakePS == null)
                                {
                                    _active = false;
                                    if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] No wake PS found; emitter disabled (sprite trail used instead)"); } catch { } }
                                }
                } catch { }
            }

            public void UpdateParams(Transform stern, Color color, float rateMultiplier)
            {
                _stern = stern ?? _stern; _color = color;
                _spacing = 0.6f;
            }

            public void SetActive(bool v) { _active = v; }

            private void Update()
            {
                if (!_active || _stern==null) return;
                var cfg = NjordRuntimeConfig.Instance;
                // compute stern speed
                float now = Time.time;
                float dt = Mathf.Max(1e-6f, now - _lastSternTime);
                float speed = Vector3.Distance(_stern.position, _lastSternPos) / dt;
                _lastSternPos = _stern.position; _lastSternTime = now;

                // sample wake PS if available
                if (_wakePS != null)
                {
                    if (Time.time - _lastWake < _wakeInterval) return; _lastWake = Time.time;
                    int count = _wakePS.GetParticles(_buffer);
                    if (IsDebugEnabled()) { try { Plugin.Log.LogDebug($"[VFX-Piggyback] Wake sample: count={count} speed={speed} minSpeed={_minSpeed}"); } catch { } }
                    if (count<=0) return;
                    int samples = Mathf.Min(4, count);
                    int step = Mathf.Max(1, count/samples);
                    for (int i=0;i<count;i+=step)
                    {
                        Vector3 worldPos = _wakePS.transform.TransformPoint(_buffer[i].position);
                        // enforce speed gating and spacing
                        if (speed < _minSpeed)
                        {
                            if (Time.time - _lastLogTime > 1f)
                            {
                                if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Skipping wake spawn: speed {speed} < min {_minSpeed}"); } catch { } }
                                _lastLogTime = Time.time;
                            }
                            continue;
                        }
                        TrySpawnAt(worldPos);
                    }
                    return;
                }

                // fallback: spawn based on stern forward motion & raycast sampling for water
                Vector3 spawnOrigin = _stern.TransformPoint(new Vector3(0f, -0.25f, -1.0f));
                Vector3 curPos = spawnOrigin;
                // attempt simple downward raycast for surface
                int mask = 0;
                try { mask = LayerMask.NameToLayer("Water")>=0 ? (1<<LayerMask.NameToLayer("Water")) : 0; } catch { mask = 0; }
                if (mask==0) mask = Physics.AllLayers;
                if (mask!=0)
                {
                    RaycastHit hit; Vector3 origin = spawnOrigin + Vector3.up*2f;
                    if (Physics.Raycast(origin, Vector3.down, out hit, 10f, mask)) curPos.y = hit.point.y + 0.02f;
                }

                // spawn when stern moved forward enough relative to last spawn
                Vector3 moveDelta = curPos - _lastSpawnPos; float forwardDist = Vector3.Dot(moveDelta, _stern.forward);
                while (forwardDist >= _spacing)
                {
                    _lastSpawnPos += _stern.forward * _spacing;
                    Vector3 spawn = _lastSpawnPos; spawn.y = curPos.y;
                    // speed gating
                    if (speed >= _minSpeed) TrySpawnAt(spawn);
                    else
                    {
                        if (Time.time - _lastLogTime > 1f)
                        {
                            if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] Skipping trail spawn: speed {speed} < min {_minSpeed}"); } catch { } }
                            _lastLogTime = Time.time;
                        }
                    }
                    moveDelta = curPos - _lastSpawnPos; forwardDist = Vector3.Dot(moveDelta, _stern.forward);
                }
            }

            // enforce spacing
            public bool TrySpawnAt(Vector3 worldPos)
            {
                if (!_active || _stern==null) return false;
                float dist = Vector3.Distance(worldPos, _lastSpawnPos);
                if (dist < _spacing)
                {
                        if (Time.time - _lastLogTime > 1f) { if (IsDebugEnabled()) { try { Plugin.Log.LogInfo($"[VFX-Piggyback] TrySpawnAt rejected: dist {dist} < spacing {_spacing}"); } catch { } } _lastLogTime = Time.time; }
                    return false;
                }
                _lastSpawnPos = worldPos;
                // Use unified visual spawn so behavior matches SpawnAtWorldPosition
                SpawnVisual(worldPos, _color, _sprite, _tex, null, _stern);
                return true;
            }

            private void DoSpawn(Vector3 pos)
            {
                // This method is now replaced by SpawnVisual. Keep for compatibility if something calls it
                SpawnVisual(pos, _color, _sprite, _tex, null, _stern);
            }
        }

        // Simple fader for pooled rune sprites
        private class RuneFader : MonoBehaviour
        {
            private SpriteRenderer _sr;
            private Vector3 _vel;
            private float _life;
            private float _age;
            private float _startScale;
            private Color _startColor;
            private System.Action<GameObject> _onFinish;

            public void Init(System.Action<GameObject> onFinish)
            {
                _sr = GetComponent<SpriteRenderer>();
                _onFinish = onFinish;
            }

            public void Play(Vector3 velocity, float life, float startScale, Color color)
            {
                _vel = velocity; _life = Mathf.Max(0.01f, life); _age = 0f; _startScale = Mathf.Max(0.01f, startScale); _startColor = color;
                if (_sr!=null) { _sr.color = color; _sr.transform.localScale = Vector3.one * _startScale; }
            }

            private void Update()
            {
                float dt = Time.deltaTime; _age += dt; transform.position += _vel * dt;
                float t = Mathf.Clamp01(_age/_life);
                if (_sr!=null)
                {
                    Color c = _startColor; c.a = Mathf.Lerp(_startColor.a, 0f, t); _sr.color = c; float s = Mathf.Lerp(_startScale, _startScale*0.4f, t); _sr.transform.localScale = Vector3.one * s;
                }
                if (_age >= _life) _onFinish?.Invoke(this.gameObject);
            }
        }
    }
}

