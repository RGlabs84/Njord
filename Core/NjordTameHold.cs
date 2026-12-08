using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// 2.2.0 tames on deck: the SERVER-side move of a tame, the one write in this feature that must stick on a creature
    /// some client is simulating.
    ///
    /// Ported from GetOffMyLawn's OwnershipHold (Claim / Update / SetOwnerGuard; libs-Tools IMPLEMENTATIONS/GetOffMyLawn.md
    /// section 3, "The Ownership Hold", lines 75-124). The two traps it answers, in short:
    ///  1. Revision race. A moving creature's owner bumps DataRevision ~100-150 times a second, and a receiver drops data
    ///     whose revision is not above its own. A plain SetOwner(server) + SetPosition arrives stale at the owner, and the
    ///     owner's in-flight packets (still saying "mine") then revert the owner field on the server: a statue. So the claim
    ///     jumps DataRevision by 4096 above anything the old owner can have in flight.
    ///  2. The owner must SEE a non-owner frame. ZSyncTransform.OwnerSync moves an owner's instance to the ZDO position only
    ///     on the frame it BECOMES owner again (decompile 1.0.32 ZSyncTransform.cs:127, 133-150). So ownership is handed back
    ///     ~0.75 s later, never in the claim's own send tick, and while held a ZDO.SetOwner prefix stops vanilla's
    ///     ReleaseNearbyZDOS sweep (every 2 s; it treats a server-owned ZDO as abandoned because a dedicated server's own
    ///     reference position is pinned 1000 km away, HEADLESS-AND-EMPTY-SERVER-FACTS.md section 7) from handing it away early.
    ///
    /// Njord's additions, for a creature that is going onto a moving deck:
    ///  - Ship anchor. While a Board move is held the server re-places the tame every frame from the hull ZDO's own position
    ///    and rotation (the hull's owner writes those continuously), so a deck that drifts during the 0.75 s does not leave
    ///    the tame hanging over the water where the deck used to be.
    ///  - Parent sync. A Character whose ZSyncTransform has m_characterParentSync is shown to non-owners RELATIVE to the body
    ///    it stands on: the SyncTransform connection + s_relPosHash (ZSyncTransform.cs:193-222 writes them, SyncPosition
    ///    282-330 reads them, Character.GetRelativePosition gives the parent = the ground body's ZDO). A Board move writes
    ///    those to the hull, an Ashore move clears them exactly as OwnerSync does when a creature steps off (UpdateConnection
    ///    to ZDOID.None, ZSyncTransform.cs:213-216); otherwise a tame set ashore would be drawn on the deck it left.
    ///  - Velocities zeroed: s_velHash (non-owners extrapolate along it, GetOffMyLawn.md line 106) and s_bodyVelHash /
    ///    s_bodyAVelHash (the became-owner snap restores the body's velocity from them, ZSyncTransform.cs:144-148).
    ///  - Stay point. A tame on Stay walks back to a WORLD-fixed patrol point (BaseAI.SetPatrolPoint writes
    ///    s_patrolPoint/s_patrol into the ZDO, BaseAI.cs:276-282; GetPatrolPoint re-reads the ZDO every second, 289-300), so
    ///    a moved Stay tame gets its patrol point moved with it.
    ///
    /// If this server already owns the ZDO (single player, a player-hosted world near the host) there is no race to win:
    /// the live instance is moved owner-side (Rigidbody.position, zero velocity, Physics.SyncTransforms; never
    /// transform.position alone on a non-kinematic body, HEADLESS-AND-EMPTY-SERVER-FACTS.md section 4; AwayFromHome
    /// LivestockPin.cs:578-601), the same branch GetOffMyLawn calls "player-host path" (GetOffMyLawn.md lines 139-142).
    /// </summary>
    public static class NjordTameHold
    {
        /// <summary>Hand-back delay. GetOffMyLawn's default (GetOffMyLawn.md line 107): long enough that the claim and the
        /// hand-back can never share a 50 ms send tick, short enough that the tame is frozen for under a second.</summary>
        public const float HandBackDelay = 0.75f;

        /// <summary>~30 s of a moving owner's revision backlog (OwnershipHold.cs RevisionJump; GetOffMyLawn.md line 103).</summary>
        public const uint RevisionJump = 4096u;
        private const uint RevisionCeiling = uint.MaxValue - 1000000u;   // GetOffMyLawn.md line 121

        private sealed class Hold
        {
            public long PreviousOwner;
            public float Due;
            public ZDOID Ship = ZDOID.None;   // Board: re-anchor to this hull every frame while held
            public Vector3 LocalPos;
            public Quaternion LocalRot = Quaternion.identity;
            public bool ParentSync;
        }

        private static readonly Dictionary<ZDOID, Hold> _holds = new Dictionary<ZDOID, Hold>();
        private static readonly List<ZDOID> _due = new List<ZDOID>();
        private static readonly Dictionary<int, bool> _parentSyncByPrefab = new Dictionary<int, bool>();
        private static bool _releasing;
        private static bool _warnedCeiling;

        public static int Count => _holds.Count;

        public static bool IsHeld(ZDOID id) => _holds.ContainsKey(id);

        public static void Clear()
        {
            _holds.Clear();
            _due.Clear();
            _parentSyncByPrefab.Clear();
            _releasing = false;
        }

        /// <summary>
        /// Move a tame's ZDO to <paramref name="world"/>. Server only. When <paramref name="ship"/> is a hull, the tame is
        /// being put on her deck at <paramref name="localPos"/>/<paramref name="localRot"/> in her space. Returns false if
        /// the ZDO cannot be written (invalid, or already held).
        /// </summary>
        public static bool Move(ZDO zdo, Vector3 world, Quaternion worldRot, ZDO ship, Vector3 localPos, Quaternion localRot)
        {
            if (zdo == null || !zdo.IsValid() || ZDOMan.instance == null)
                return false;

            if (_holds.ContainsKey(zdo.m_uid))
                return false;

            bool parentSync = HasParentSync(zdo.GetPrefab());

            if (zdo.IsOwner())
            {
                // Player-host path: this machine simulates it, so move the body and let OwnerSync write the ZDO. The
                // ZDO is written too, so a reader in this same frame (the reply, a test) already sees the new place.
                MoveLocalInstance(zdo, world, worldRot);
                zdo.SetPosition(world);
                zdo.SetRotation(worldRot);
                WriteStayPoint(zdo, world);
                return true;
            }

            long previous = zdo.GetOwner();

            // 1. claim: OwnerRevision+1, every peer applies an owner change even when it rejects the data.
            zdo.SetOwner(ZDOMan.GetSessionID());

            // 2. jump: above anything the old owner still has in flight (GetOffMyLawn.md lines 100-103).
            if (zdo.DataRevision < RevisionCeiling)
            {
                zdo.DataRevision += RevisionJump;
            }
            else if (!_warnedCeiling)
            {
                _warnedCeiling = true;
                NjordDebug.Warn($"[Tames] ZDO {zdo.m_uid} has DataRevision {zdo.DataRevision}, too close to the uint ceiling to jump; this move may lose the race against its owner.");
            }

            var hold = new Hold
            {
                PreviousOwner = previous,
                Due = Time.time + HandBackDelay,
                Ship = ship != null ? ship.m_uid : ZDOID.None,
                LocalPos = localPos,
                LocalRot = localRot,
                ParentSync = parentSync
            };

            // 3. write, as owner (SetPosition only bumps the revision when IsOwner()).
            WriteHeld(zdo, hold, world, worldRot, ship, first: true);
            WriteStayPoint(zdo, world);

            // 4. hand back LATER (Update), never in this send tick.
            _holds[zdo.m_uid] = hold;
            return true;
        }

        /// <summary>Every frame on the server (NjordTames.Tick): keep held tames on their moving decks, and hand back the
        /// holds that are due. Held ZDOs are re-resolved by id every time: ZDO objects are pooled and a destroyed one can be
        /// recycled for another object within a frame (GetOffMyLawn.md lines 113-115).</summary>
        public static void Update(float now)
        {
            if (_holds.Count == 0)
                return;

            ZDOMan man = ZDOMan.instance;
            if (man == null)
            {
                _holds.Clear();
                return;
            }

            _due.Clear();
            foreach (KeyValuePair<ZDOID, Hold> pair in _holds)
            {
                Hold hold = pair.Value;
                ZDO zdo = man.GetZDO(pair.Key);

                if (zdo == null || !zdo.IsValid() || !zdo.IsOwner())
                {
                    _due.Add(pair.Key);   // destroyed meanwhile, or taken: nothing left to hold
                    continue;
                }

                if (!hold.Ship.IsNone())
                {
                    ZDO ship = man.GetZDO(hold.Ship);
                    if (ship != null && ship.IsValid())
                    {
                        Quaternion r = ship.GetRotation();
                        Vector3 world = ship.GetPosition() + r * hold.LocalPos;
                        if ((zdo.GetPosition() - world).sqrMagnitude > 0.0025f)
                            WriteHeld(zdo, hold, world, r * hold.LocalRot, ship, first: false);
                    }
                }

                if (hold.Due <= now)
                    _due.Add(pair.Key);
            }

            foreach (ZDOID id in _due)
            {
                if (!_holds.TryGetValue(id, out Hold hold))
                    continue;

                _holds.Remove(id);

                ZDO zdo = man.GetZDO(id);
                if (zdo == null || !zdo.IsValid() || !zdo.IsOwner())
                    continue;

                long target = ResolveHandBackTarget(hold.PreviousOwner, zdo.GetPosition());
                _releasing = true;
                try
                {
                    zdo.SetOwner(target);
                }
                finally
                {
                    _releasing = false;
                }
            }
        }

        private static void WriteHeld(ZDO zdo, Hold hold, Vector3 world, Quaternion worldRot, ZDO ship, bool first)
        {
            zdo.SetPosition(world);
            zdo.SetRotation(worldRot);
            zdo.Set(ZDOVars.s_velHash, Vector3.zero);

            if (!first)
                return;

            zdo.Set(ZDOVars.s_bodyVelHash, Vector3.zero);
            zdo.Set(ZDOVars.s_bodyAVelHash, Vector3.zero);

            if (!hold.ParentSync)
                return;

            if (ship != null)
            {
                // Shown on the deck, relative to the hull, by every non-owner (ZSyncTransform.cs:282-330).
                zdo.SetConnection(ZDOExtraData.ConnectionType.SyncTransform, ship.m_uid);
                zdo.Set(ZDOVars.s_attachJointHash, "");
                zdo.Set(ZDOVars.s_relPosHash, hold.LocalPos);
                zdo.Set(ZDOVars.s_relRotHash, hold.LocalRot);
                zdo.Set(ZDOVars.s_velRelHash, Vector3.zero);
            }
            else
            {
                // Off the deck: the same clear OwnerSync performs when the creature no longer stands on a body
                // (ZSyncTransform.cs:213-216).
                zdo.UpdateConnection(ZDOExtraData.ConnectionType.SyncTransform, ZDOID.None);
                zdo.Set(ZDOVars.s_attachJointHash, "");
            }
        }

        /// <summary>A tame on Stay keeps its patrol point in the ZDO (BaseAI.cs:276-282); move it with the tame, or it walks
        /// back to the beach it left (BaseAI.GetPatrolPoint re-reads the ZDO every second, BaseAI.cs:289-300).</summary>
        private static void WriteStayPoint(ZDO zdo, Vector3 world)
        {
            if (zdo.GetBool(ZDOVars.s_patrol))
                zdo.Set(ZDOVars.s_patrolPoint, world);
        }

        private static bool HasParentSync(int prefabHash)
        {
            if (_parentSyncByPrefab.TryGetValue(prefabHash, out bool known))
                return known;

            bool yes = false;
            try
            {
                GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabHash) : null;
                ZSyncTransform sync = prefab != null ? prefab.GetComponent<ZSyncTransform>() : null;
                yes = sync != null && sync.m_characterParentSync;
            }
            catch { }

            _parentSyncByPrefab[prefabHash] = yes;
            return yes;
        }

        /// <summary>
        /// The previous owner if it is still connected and its active area still holds the spot, else the nearest
        /// connected peer whose area does, else 0 (unowned: vanilla's ReleaseNearbyZDOS gives it to the nearest player
        /// within 2 s, as it does any creature a player walks away from). GetOffMyLawn OwnershipHold.ResolveHandBackTarget,
        /// unchanged: handing it back to whoever was simulating it is what keeps its AI state (a Follow target is a local
        /// field, MonsterAI.cs:140) without a hiccup.
        /// </summary>
        private static long ResolveHandBackTarget(long previous, Vector3 position)
        {
            ZNet net = ZNet.instance;
            if (net == null)
                return 0L;

            if (previous != 0L)
            {
                ZNetPeer prev = net.GetPeer(previous);
                if (prev != null && prev.IsReady() && ZNetScene.InActiveArea(position, prev.GetRefPos()))
                    return previous;
            }

            long best = 0L;
            float bestDistance = float.MaxValue;
            foreach (ZNetPeer peer in net.GetPeers())
            {
                if (peer == null || !peer.IsReady())
                    continue;

                Vector3 refPos = peer.GetRefPos();
                if (!ZNetScene.InActiveArea(position, refPos))
                    continue;

                float d = (refPos - position).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = peer.m_uid;
                }
            }

            return best;
        }

        // Character.m_lastGroundBody / m_lastAttachBody are private (decompile 1.0.32 Character.cs:422 and ApplyGroundForce
        // 1939-1988). A tame lifted off a deck still "stands on" it until its next ground contact, and ApplyGroundForce
        // pulls it back to its ship-local spot if that is under 4 m away; forgetting both makes the move clean.
        private static readonly AccessTools.FieldRef<Character, Rigidbody> LastGroundBody =
            SafeRef("m_lastGroundBody");
        private static readonly AccessTools.FieldRef<Character, Rigidbody> LastAttachBody =
            SafeRef("m_lastAttachBody");

        private static AccessTools.FieldRef<Character, Rigidbody> SafeRef(string field)
        {
            try { return AccessTools.FieldRefAccess<Character, Rigidbody>(field); }
            catch { return null; }
        }

        /// <summary>The owner-side move (GetOffMyLawn ServerZdo.MoveLocalInstance; AwayFromHome LivestockPin.cs:576-598).</summary>
        internal static void MoveLocalInstance(ZDO zdo, Vector3 target, Quaternion rot)
        {
            ZNetScene scene = ZNetScene.instance;
            GameObject go = scene != null ? scene.FindInstance(zdo.m_uid) : null;
            if (go == null)
                return;

            Character c = go.GetComponent<Character>();
            if (c != null)
            {
                try
                {
                    if (LastGroundBody != null) LastGroundBody(c) = null;
                    if (LastAttachBody != null) LastAttachBody(c) = null;
                }
                catch { }
            }

            Rigidbody body = go.GetComponent<Rigidbody>();
            if (body != null)
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                body.position = target;
                body.rotation = rot;
            }

            go.transform.position = target;
            go.transform.rotation = rot;
            Physics.SyncTransforms();
        }

        /// <summary>
        /// While a tame is held, nothing but the hold may move its ownership away from this server. The only other
        /// server-side caller of ZDO.SetOwner is ZDOMan.ReleaseNearbyZDOS; incoming client packets go through
        /// SetOwnerInternal and are ordered out by the revision jump instead (GetOffMyLawn.md lines 110-112). Setting the
        /// owner TO the server is always allowed. Bind: BindRune with typeof(Njord.Core.Njord_ZDO_SetOwner_TameHold).
        /// </summary>
        internal static bool AllowSetOwner(ZDO zdo, long uid)
        {
            if (_holds.Count == 0 || _releasing || ZDOMan.instance == null)
                return true;

            if (uid == ZDOMan.GetSessionID())
                return true;

            return !_holds.ContainsKey(zdo.m_uid);
        }
    }

    /// <summary>The hold's ownership guard (GetOffMyLawn OwnershipHold.SetOwnerGuard). ZDO.SetOwner(long) has one overload
    /// (decompile 1.0.32 ZDO.cs:1396). Costs one Count test per call while nothing is held.</summary>
    [HarmonyPatch(typeof(ZDO), nameof(ZDO.SetOwner))]
    public static class Njord_ZDO_SetOwner_TameHold
    {
        private static bool Prefix(ZDO __instance, long uid)
        {
            try
            {
                return NjordTameHold.AllowSetOwner(__instance, uid);
            }
            catch
            {
                return true;
            }
        }
    }
}
