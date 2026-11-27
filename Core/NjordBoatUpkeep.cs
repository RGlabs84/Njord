using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Auto boat repair, ported from Wonderland's boat upkeep loop (StructureUpkeep.UpdateBoats, 0.10.11).
    ///
    /// Server-only, and it works at sea. Every interval it looks at the hulls around each connected
    /// player, and between intervals it walks every hull in the world a frame-budget slice at a time.
    /// A damaged hull is brought back to full one of two ways:
    ///  - a hull a client is simulating is repaired THROUGH that client: vanilla's WearNTear.RPC_Repair,
    ///    run by the owner, sets full health on the authoritative copy and broadcasts RPC_HealthChanged.
    ///    No hammer, no effects. A server write there would be lost, because the owner's WearNTear holds
    ///    the live number and rewrites the ZDO from it;
    ///  - a hull nobody simulates is written by the server, and the owner (if any) is told as well.
    /// No steered/velocity gate: in Wonderland up to 0.10.10 that gate left only beached boats repaired.
    ///
    /// Njord-specific: "full" includes the hull tier. The owner's RPC_Repair already uses the live
    /// WearNTear.m_health, which NjordTierState has raised for the tier. The server-written path has no
    /// instance, so it rebuilds the same number: prefab base x world-level bonus x tier health.
    /// </summary>
    public static class NjordBoatUpkeep
    {
        private static ZNetScene _scene;
        private static readonly Dictionary<int, float> _baseHealth = new Dictionary<int, float>();
        private static readonly Dictionary<int, string> _names = new Dictionary<int, string>();
        private static readonly List<string> _prefabs = new List<string>();

        private static float _timer;
        private static readonly List<ZDO> _scratch = new List<ZDO>();
        private static readonly HashSet<ZDOID> _doneThisPass = new HashSet<ZDOID>();

        // World sweep state: one prefab at a time through ZDOMan's own ~400-sector chunks, the found
        // hulls queued as ZDOIDs (ZDOPool recycles ZDO objects, so a reference kept across frames can
        // become a different object) and visited inside the frame budget.
        private static bool _sweepActive;
        private static int _sweepPrefab;
        private static int _sweepIndex;
        private static readonly Queue<ZDOID> _queue = new Queue<ZDOID>();
        private static readonly Stopwatch _clock = new Stopwatch();

        private const float FrameBudgetMs = 2f;

        public static bool IsEnabled =>
            NjordConfig.BoatRepair_Enable != null && NjordConfig.BoatRepair_Enable.Value;

        public static void Tick(float dt)
        {
            if (!IsEnabled || ZNet.instance == null || !ZNet.instance.IsServer() ||
                ZDOMan.instance == null || ZNetScene.instance == null || ZRoutedRpc.instance == null)
                return;

            // Lazily, and again for every new ZNetScene: the Knarr is swapped in by a ZNetScene.Awake
            // postfix, so a list taken any earlier would miss her.
            if (_scene != ZNetScene.instance)
                Initialize(ZNetScene.instance);

            if (_prefabs.Count == 0)
                return;

            _timer += dt;
            float interval = Mathf.Clamp(NjordConfig.BoatRepair_Interval != null ? NjordConfig.BoatRepair_Interval.Value : 60f, 5f, 600f);
            if (_timer >= interval)
            {
                _timer = 0f;
                _doneThisPass.Clear();
                RepairAroundPlayers();
                if (!_sweepActive)
                {
                    _sweepActive = true;
                    _sweepPrefab = 0;
                    _sweepIndex = 0;
                    _queue.Clear();
                }
            }

            if (_sweepActive)
                RunSweep();
        }

        public static void Reset()
        {
            _scene = null;
            _baseHealth.Clear();
            _names.Clear();
            _prefabs.Clear();
            _timer = 0f;
            _sweepActive = false;
            _queue.Clear();
            _doneThisPass.Clear();
        }

        private static void Initialize(ZNetScene scene)
        {
            Reset();
            _scene = scene;

            foreach (GameObject prefab in scene.m_prefabs)
            {
                if (prefab == null || prefab.GetComponent<Ship>() == null)
                    continue;

                WearNTear wear = prefab.GetComponent<WearNTear>();
                if (wear == null || wear.m_health <= 0f)
                    continue;

                int hash = prefab.name.GetStableHashCode();
                if (_baseHealth.ContainsKey(hash))
                    continue;

                _baseHealth[hash] = wear.m_health;
                _names[hash] = prefab.name;
                _prefabs.Add(prefab.name);
            }

            NjordDebug.Log($"[BoatRepair] Auto boat repair on: {_prefabs.Count} hull type(s): {string.Join(", ", _prefabs)}.");
        }

        // ─────────────────────────────────────────────────────────────
        // NEAR-PLAYER PASS
        // ─────────────────────────────────────────────────────────────

        private static void RepairAroundPlayers()
        {
            float radius = Mathf.Clamp(NjordConfig.BoatRepair_PlayerRadius != null ? NjordConfig.BoatRepair_PlayerRadius.Value : 128f, 16f, 512f);

            foreach (ZNetPeer peer in ZNet.instance.GetPeers())
            {
                if (peer != null && peer.IsReady())
                    RepairNear(peer.GetRefPos(), radius);
            }

            // A listen host is not one of its own peers.
            if (!ZNet.instance.IsDedicated() && Player.m_localPlayer != null)
                RepairNear(Player.m_localPlayer.transform.position, radius);
        }

        private static void RepairNear(Vector3 centre, float radius)
        {
            _scratch.Clear();
            int area = Mathf.Max(1, Mathf.CeilToInt(radius / ZoneSystem.c_ZoneSize));
            // classic: the full square of sectors; 1.0's disc filter drops the corners.
            ZDOMan.instance.FindSectorObjects(ZoneSystem.GetZone(centre), new SimulationDistance(area, 0, classic: true), _scratch);

            float radiusSqr = radius * radius;
            for (int i = 0; i < _scratch.Count; i++)
            {
                ZDO zdo = _scratch[i];
                if (zdo == null || !_baseHealth.ContainsKey(zdo.GetPrefab()))
                    continue;
                if ((zdo.GetPosition() - centre).sqrMagnitude > radiusSqr)
                    continue;
                if (_doneThisPass.Add(zdo.m_uid))
                    RepairBoat(zdo, "near player");
            }
            _scratch.Clear();
        }

        // ─────────────────────────────────────────────────────────────
        // WORLD SWEEP
        // ─────────────────────────────────────────────────────────────

        private static void RunSweep()
        {
            long budgetTicks = (long)(FrameBudgetMs * Stopwatch.Frequency / 1000f);
            _clock.Restart();

            while (_clock.ElapsedTicks < budgetTicks)
            {
                if (_queue.Count > 0)
                {
                    ZDO zdo = ZDOMan.instance.GetZDO(_queue.Dequeue());
                    if (zdo != null && !_doneThisPass.Contains(zdo.m_uid))
                        RepairBoat(zdo, "world sweep");
                    continue;
                }

                if (_sweepPrefab >= _prefabs.Count)
                {
                    _sweepActive = false;
                    return;
                }

                _scratch.Clear();
                bool done = ZDOMan.instance.GetAllZDOsWithPrefabIterative(_prefabs[_sweepPrefab], _scratch, ref _sweepIndex);
                for (int i = 0; i < _scratch.Count; i++)
                    _queue.Enqueue(_scratch[i].m_uid);
                _scratch.Clear();

                if (done)
                {
                    _sweepPrefab++;
                    _sweepIndex = 0;
                }
                else
                {
                    return; // one ~400-sector chunk per frame, like the census
                }
            }
        }

        // ─────────────────────────────────────────────────────────────
        // REPAIR
        // ─────────────────────────────────────────────────────────────

        private static void RepairBoat(ZDO zdo, string via)
        {
            if (zdo == null || !zdo.IsValid() || !_baseHealth.TryGetValue(zdo.GetPrefab(), out float baseHealth))
                return;

            float max = baseHealth * WorldLevelMultiplier() * TierHealth(zdo);
            float current = zdo.GetFloat(ZDOVars.s_health, max);
            if (current >= max - 0.01f)
                return;

            string name = _names.TryGetValue(zdo.GetPrefab(), out string n) ? n : "ship";

            if (IsSimulatedByClient(zdo))
            {
                ZRoutedRpc.instance.InvokeRoutedRPC(zdo.GetOwner(), zdo.m_uid, "RPC_Repair");
                NjordDebug.Info($"[BoatRepair] '{name}' at {zdo.GetPosition():F0}: {current:0} -> {max:0} through its owner ({via}).");
                return;
            }

            zdo.Set(ZDOVars.s_health, max);
            long owner = zdo.GetOwner();
            if (owner != 0L)
                ZRoutedRpc.instance.InvokeRoutedRPC(owner, zdo.m_uid, "RPC_Repair"); // an owner with no instance simply drops it
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, zdo.m_uid, "RPC_HealthChanged", max);
            NjordDebug.Info($"[BoatRepair] '{name}' at {zdo.GetPosition():F0}: {current:0} -> {max:0} written by the server ({via}).");
        }

        /// <summary>A connected client other than this machine owns the hull and has it in its active area.</summary>
        private static bool IsSimulatedByClient(ZDO zdo)
        {
            long owner = zdo.GetOwner();
            if (owner == 0L || owner == ZDOMan.GetSessionID())
                return false;

            ZNetPeer peer = ZNet.instance.GetPeer(owner);
            return peer != null && ZNetScene.InActiveArea(zdo.GetPosition(), peer.GetRefPos());
        }

        /// <summary>
        /// WearNTear.Awake folds the world-level bonus into m_health; a prefab never runs Awake, so its
        /// m_health is the base. Read live: world level is not settled when ZNetScene.Awake fires.
        /// </summary>
        private static float WorldLevelMultiplier()
        {
            if (Game.m_worldLevel <= 0 || Game.instance == null)
                return 1f;
            return 1f + Game.m_worldLevel * Game.instance.m_worldLevelPieceHPMultiplier;
        }

        /// <summary>The same tier NjordTierState applies on a loaded hull, read off the ZDO.</summary>
        private static float TierHealth(ZDO zdo)
        {
            if (!NjordShipTier.UpgradesEnabled)
                return 1f;
            int tier = Mathf.Clamp(zdo.GetInt(NjordShipTier.ZdoKey, NjordShipTier.MinTier), NjordShipTier.MinTier, NjordShipTier.HardMaxTier);
            return NjordShipTier.StatsFor(tier).Health;
        }
    }
}
