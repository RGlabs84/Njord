using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// 2.2.0 capsize recovery. A hull on her side or upside down "panics" for Capsize_PanicSeconds, then Njord rights her.
    ///
    /// Who decides what (studio rule 3, server authoritative):
    ///  - THE SERVER decides she is capsized and orders the right. Every 0.5 s it reads the rotation of every hull ZDO around
    ///    each connected player (the ZDO, not an instance: a dedicated server has no instances near players, it pins its own
    ///    reference position at 1e6 - libs-Tools HEADLESS-AND-EMPTY-SERVER-FACTS.md section 7). The hull's owner writes that
    ///    rotation into the ZDO every time her transform moves (ZSyncTransform, decompile 1.0.32 ZSyncTransform.cs:226-229).
    ///  - THE OWNER (the machine simulating her, the only one whose physics count: Ship.CustomFixedUpdate returns for
    ///    non-owners, Ship.cs:316) carries the order out, but only after checking in its OWN instance that she really is
    ///    capsized. A forged or stale order on an upright hull does nothing.
    ///  - Everybody else is told by the server ("Njord_CapsizeNews") when it sees her go over and when it sees her come back
    ///    upright after its order: one sender (the server), one truth (the ZDO), no client broadcasts.
    ///
    /// Vanilla's upside-down damage is left alone here (Patches/NjordCapsizeRune.cs, Capsize_BlockUpsideDamage). It only
    /// hits while up.y &lt; 0 (Ship.UpdateUpsideDmg, Ship.cs:433-448); Njord's "capsized" (up.y &lt; 0.15) also covers a hull
    /// lying on her side, which vanilla never damages.
    /// </summary>
    public static class NjordCapsize
    {
        public const string RpcRight = "Njord_RightShip";
        public const string RpcNews  = "Njord_CapsizeNews";

        /// <summary>Up vector's y below this = capsized (on her side or worse). Server and owner use the same line.</summary>
        public const float CapsizedUpY = 0.15f;
        /// <summary>A tracked hull must come up past this to count as upright again (hysteresis, so a hull rolling about
        /// on her beam ends does not restart her panic clock every half second).</summary>
        public const float UprightUpY = 0.5f;

        private const float ScanInterval = 0.5f;
        private const float ResendInterval = 3f;
        private const float ScanRadius = 160f;     // a little past vanilla's active area (2 zones of 64 m round a player)
        private const float NewsRadius = 30f;
        private const float LiftMetres = 0.75f;

        private const int NewsOver = 0;
        private const int NewsRighted = 1;

        private sealed class Watch
        {
            public float Since;          // server clock (Time.time) when the server first saw her capsized
            public float LastOrder = -999f;
            public bool Ordered;
            public Vector3 LastPos;
        }

        private static readonly Dictionary<ZDOID, Watch> _watch = new Dictionary<ZDOID, Watch>();
        private static readonly HashSet<ZDOID> _seen = new HashSet<ZDOID>();
        private static readonly List<ZDOID> _drop = new List<ZDOID>();
        private static readonly List<ZDO> _scratch = new List<ZDO>();
        private static readonly HashSet<int> _hulls = new HashSet<int>();

        private static ZNetScene _scene;
        private static float _timer;
        private static bool _rpcRegistered;
        private static bool _tickFailedOnce;

        // Ship.m_speed is private (decompile 1.0.32 Ship.cs:111); the mod is not built against a publicized assembly.
        private static readonly FieldInfo SpeedField = AccessTools.Field(typeof(Ship), "m_speed");

        // ─────────────────────────────────────────────────────────────
        // REGISTRATION (every peer, the server included)
        // ─────────────────────────────────────────────────────────────

        public static void RegisterRpc()
        {
            if (_rpcRegistered || ZRoutedRpc.instance == null)
                return;

            try
            {
                ZRoutedRpc.instance.Register<ZDOID>(RpcRight, RPC_RightShip);
                ZRoutedRpc.instance.Register<ZDOID, Vector3, int>(RpcNews, RPC_News);
                _rpcRegistered = true;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Capsize] Could not register the capsize RPCs: {e.Message}");
            }
        }

        public static void Shutdown()
        {
            _rpcRegistered = false;
            _scene = null;
            _hulls.Clear();
            _watch.Clear();
            _seen.Clear();
            _drop.Clear();
            _scratch.Clear();
            _timer = 0f;
            _tickFailedOnce = false;
        }

        // ─────────────────────────────────────────────────────────────
        // SERVER: the watch
        // ─────────────────────────────────────────────────────────────

        public static void Tick(float dt)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() ||
                ZDOMan.instance == null || ZNetScene.instance == null || ZRoutedRpc.instance == null)
                return;

            if (NjordConfig.Capsize_AutoRight == null || !NjordConfig.Capsize_AutoRight.Value)
            {
                if (_watch.Count > 0) _watch.Clear();   // switched off: forget every clock, a re-enable starts fresh
                return;
            }

            _timer += dt;
            if (_timer < ScanInterval)
                return;
            _timer = 0f;

            try
            {
                // Lazily, and again for every new ZNetScene: the Knarr is swapped in by a ZNetScene.Awake postfix
                // (same reason as NjordBoatUpkeep.Tick).
                if (_scene != ZNetScene.instance)
                    BuildHullList(ZNetScene.instance);
                if (_hulls.Count == 0)
                    return;

                Scan();
                _tickFailedOnce = false;
            }
            catch (Exception e)
            {
                if (!_tickFailedOnce)
                    NjordDebug.Warn($"[Capsize] The capsize watch failed: {e.Message}");
                _tickFailedOnce = true;
            }
        }

        /// <summary>Every prefab with a Ship component is a hull: vanilla, Ashlands-ready and modded alike
        /// (the same test as NjordBoatUpkeep.Initialize).</summary>
        private static void BuildHullList(ZNetScene scene)
        {
            _scene = scene;
            _hulls.Clear();
            _watch.Clear();
            foreach (GameObject prefab in scene.m_prefabs)
            {
                if (prefab != null && prefab.GetComponent<Ship>() != null)
                    _hulls.Add(prefab.name.GetStableHashCode());
            }
            NjordDebug.Debug($"[Capsize] Watching {_hulls.Count} hull type(s).");
        }

        private static void Scan()
        {
            float now = Time.time;
            float panic = Mathf.Clamp(NjordConfig.Capsize_PanicSeconds != null ? NjordConfig.Capsize_PanicSeconds.Value : 3.5f, 1f, 30f);
            _seen.Clear();

            // Around every connected player (ZNetPeer.GetRefPos is the player's reference position), as NjordBoatUpkeep does.
            foreach (ZNetPeer peer in ZNet.instance.GetPeers())
            {
                if (peer != null && peer.IsReady())
                    ScanNear(peer.GetRefPos(), now, panic);
            }
            // A listen host is not one of its own peers.
            if (!ZNet.instance.IsDedicated() && Player.m_localPlayer != null)
                ScanNear(Player.m_localPlayer.transform.position, now, panic);

            // Gone, or out of everybody's range: forget her quietly. Righted ones were removed in Judge.
            _drop.Clear();
            foreach (ZDOID id in _watch.Keys)
                if (!_seen.Contains(id))
                    _drop.Add(id);
            foreach (ZDOID id in _drop)
                _watch.Remove(id);
            _drop.Clear();
        }

        private static void ScanNear(Vector3 centre, float now, float panic)
        {
            _scratch.Clear();
            int area = Mathf.Max(1, Mathf.CeilToInt(ScanRadius / ZoneSystem.c_ZoneSize));
            ZDOMan.instance.FindSectorObjects(ZoneSystem.GetZone(centre), new SimulationDistance(area, 0, classic: true), _scratch);

            float radiusSqr = ScanRadius * ScanRadius;
            for (int i = 0; i < _scratch.Count; i++)
            {
                ZDO zdo = _scratch[i];
                if (zdo == null || !zdo.IsValid() || !_hulls.Contains(zdo.GetPrefab()))
                    continue;
                if ((zdo.GetPosition() - centre).sqrMagnitude > radiusSqr)
                    continue;
                if (_seen.Contains(zdo.m_uid))
                    continue;   // two players near the same hull
                Judge(zdo, now, panic);
            }
            _scratch.Clear();
        }

        private static void Judge(ZDO zdo, float now, float panic)
        {
            ZDOID id = zdo.m_uid;
            float upY = (zdo.GetRotation() * Vector3.up).y;
            _watch.TryGetValue(id, out Watch w);

            if (upY < CapsizedUpY)
            {
                _seen.Add(id);
                if (w == null)
                {
                    w = new Watch { Since = now, LastPos = zdo.GetPosition() };
                    _watch[id] = w;
                    NjordDebug.Log($"[Capsize] A hull at {zdo.GetPosition():F0} has capsized (up {upY:0.00}); righting her in {panic:0.0} s.");
                    Broadcast(id, zdo.GetPosition(), NewsOver);
                    return;
                }

                w.LastPos = zdo.GetPosition();
                if (now - w.Since >= panic && now - w.LastOrder >= ResendInterval)
                {
                    w.LastOrder = now;
                    w.Ordered = true;
                    Order(zdo);
                }
                return;
            }

            if (w == null)
                return;   // upright and never watched

            if (upY < UprightUpY)
            {
                _seen.Add(id);   // half up: keep her clock, but give no order (the owner would refuse it anyway)
                return;
            }

            // She is upright again. Left out of _seen, so the sweep after the scan forgets her.
            if (w.Ordered)
            {
                NjordDebug.Log($"[Capsize] The hull at {zdo.GetPosition():F0} is upright again after {now - w.Since:0.0} s.");
                Broadcast(id, zdo.GetPosition(), NewsRighted);
            }
            else
            {
                NjordDebug.Debug($"[Capsize] The hull at {zdo.GetPosition():F0} came upright by herself.");
            }
            _watch.Remove(id);
        }

        /// <summary>The order goes to the ZDO owner, the one machine whose physics move her.</summary>
        private static void Order(ZDO zdo)
        {
            long owner = zdo.GetOwner();
            if (owner == 0L)
            {
                NjordDebug.Debug($"[Capsize] Nobody simulates the hull at {zdo.GetPosition():F0}; the order waits.");
                return;
            }

            if (owner == ZDOMan.GetSessionID())
            {
                // This machine (a host or single player) simulates her: no wire, same checks.
                TryRight(zdo.m_uid, "server's own hull");
                return;
            }

            // An owner whose session has died (HEADLESS-AND-EMPTY-SERVER-FACTS.md section 3) has no peer: the RPC goes
            // nowhere and the next re-send (every 3 s) tries again once vanilla's Ship.UpdateOwner (Ship.cs:682) or the
            // zone system has handed her to someone live.
            ZRoutedRpc.instance.InvokeRoutedRPC(owner, RpcRight, zdo.m_uid);
            NjordDebug.Debug($"[Capsize] Ordered owner {owner} to right the hull at {zdo.GetPosition():F0}.");
        }

        private static void Broadcast(ZDOID id, Vector3 pos, int kind)
        {
            try
            {
                // Everybody (0): ZRoutedRpc.InvokeRoutedRPC also handles it here on the server/host (ZRoutedRpc.cs:130-132).
                ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, RpcNews, id, pos, kind);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Capsize] Could not send the capsize news: {e.Message}");
            }
        }

        // ─────────────────────────────────────────────────────────────
        // SENDER CHECK
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Only the server's orders and news are taken. A routed RPC carries the sender's ZDOMan session id
        /// (ZRoutedRpc.cs:124), which for the server is the m_uid its clients know it by (libs-Tools
        /// ROUTED-RPC-SENDER-AND-COMPANION-LINK-FACTS.md section 1). That id is whatever the sending game wrote, and a
        /// vanilla server relays without checking it (same sheet), so this check stops honest misroutes and client
        /// broadcasts, not a hacked client. The real guard is TryRight's own look at the hull: a forged order on an
        /// upright hull does nothing, and on a capsized one it only does early what the server was about to do.
        /// </summary>
        private static bool FromServer(long sender)
        {
            if (ZNet.instance == null)
                return false;
            if (ZNet.instance.IsServer())
                return sender == ZDOMan.GetSessionID();
            ZNetPeer server = ZNet.instance.GetServerPeer();
            return server != null && sender == server.m_uid;
        }

        // ─────────────────────────────────────────────────────────────
        // OWNER: carrying out the order
        // ─────────────────────────────────────────────────────────────

        private static void RPC_RightShip(long sender, ZDOID id)
        {
            try
            {
                if (!FromServer(sender))
                {
                    NjordDebug.Debug($"[Capsize] Ignored a right order for {id} from {sender}: not the server.");
                    return;
                }
                TryRight(id, "server's order");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Capsize] A right order could not be carried out: {e.Message}");
            }
        }

        /// <summary>Rights the hull if, and only if, this machine owns her and she is capsized in this machine's own instance.</summary>
        private static bool TryRight(ZDOID id, string via)
        {
            if (ZDOMan.instance == null || ZNetScene.instance == null)
                return false;

            ZDO zdo = ZDOMan.instance.GetZDO(id);
            if (zdo == null)
                return false;

            GameObject go = ZNetScene.instance.FindInstance(id);
            Ship ship = go != null ? go.GetComponent<Ship>() : null;
            ZNetView nview = go != null ? go.GetComponent<ZNetView>() : null;
            Rigidbody body = go != null ? go.GetComponent<Rigidbody>() : null;
            if (ship == null || nview == null || body == null || !nview.IsValid())
            {
                NjordDebug.Debug($"[Capsize] No hull instance for {id} here ({via}).");
                return false;
            }
            if (!nview.IsOwner())
            {
                NjordDebug.Debug($"[Capsize] Not the owner of {id} ({via}); the server will re-send to the owner.");
                return false;
            }

            Transform t = ship.transform;
            if (t.up.y >= CapsizedUpY)
            {
                NjordDebug.Debug($"[Capsize] {id} is not capsized here (up {t.up.y:0.00}); order ignored ({via}).");
                return false;
            }

            Right(ship, body, nview);
            NjordDebug.Log($"[Capsize] Righted the hull at {t.position:F0} ({via}).");
            return true;
        }

        private static void Right(Ship ship, Rigidbody body, ZNetView nview)
        {
            Transform t = ship.transform;

            // Keep her heading: the bow projected onto the horizontal. A hull standing on her bow or stern has no usable
            // forward, so her beam gives it instead (Unity: forward = right x up).
            Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f)
            {
                Vector3 right = Vector3.ProjectOnPlane(t.right, Vector3.up);
                fwd = right.sqrMagnitude > 0.01f ? Vector3.Cross(right.normalized, Vector3.up) : Vector3.forward;
            }
            Quaternion upright = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            Vector3 pos = body.position + Vector3.up * LiftMetres;

            // Rigidbody, not transform: a transform write on a non-kinematic body is undone on the next physics step
            // (HEADLESS-AND-EMPTY-SERVER-FACTS.md section 4).
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = pos;
            body.rotation = upright;
            t.SetPositionAndRotation(pos, upright);
            Physics.SyncTransforms();

            // Sail struck: she comes up at Stop, not where her sail was (Ship.m_speed, Ship.cs:111; RPC_Stop does the same, 263-266).
            try { SpeedField?.SetValue(ship, Ship.Speed.Stop); } catch { }

            // The owner writes the ZDO (ZSyncTransform would on its next sync, ZSyncTransform.cs:226-229); writing now lets
            // the server's next scan see her upright without waiting on it.
            ZDO zdo = nview.GetZDO();
            if (zdo != null)
            {
                zdo.SetPosition(pos);
                zdo.SetRotation(upright);
            }
        }

        // ─────────────────────────────────────────────────────────────
        // EVERYBODY: the news
        // ─────────────────────────────────────────────────────────────

        private static void RPC_News(long sender, ZDOID id, Vector3 pos, int kind)
        {
            try
            {
                if (!FromServer(sender))
                    return;

                Player me = Player.m_localPlayer;   // null on a dedicated server: nothing to show
                if (me == null)
                    return;

                // The instance, if this machine has one, is where she is now; the ZDO position is half a second old.
                GameObject go = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(id) : null;
                Vector3 at = go != null ? go.transform.position : pos;
                if ((me.transform.position - at).sqrMagnitude > NewsRadius * NewsRadius)
                    return;

                if (kind == NewsOver)
                {
                    me.Message(MessageHud.MessageType.Center, NjordText.L("njord_capsize_over"));
                }
                else if (kind == NewsRighted)
                {
                    me.Message(MessageHud.MessageType.Center, NjordText.L("njord_capsize_righted"));
                    try { NjordRuneVFX.SpawnBurst(at + Vector3.up * 2f, NjordRuntimeConfig.Instance.VFX_Color, 16); } catch { }
                }
            }
            catch (Exception e)
            {
                NjordDebug.Debug($"[Capsize] The capsize news could not be shown: {e.Message}");
            }
        }
    }
}
