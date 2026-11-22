using System;
using System.Collections.Generic;
using UnityEngine;

namespace Njord.Core
{
    public static class NjordAuthorityEngine
    {
        // Server-only: maps ship ZDOID → controlling playerID (0 = no controller)
        private static readonly Dictionary<ZDOID, long> ServerAuthorityMap = new();

        // Server-only: maps ship ZDOID → the peer (session ID) that machine controls from, so a
        // helm can be released when its holder's connection drops rather than when it happens to
        // be noticed.
        private static readonly Dictionary<ZDOID, long> ServerControllerPeer = new();

        public static bool UseLegacyFallback { get; private set; } = false;

        // The ZRoutedRpc the handlers are currently registered on. ZNet builds a fresh
        // ZRoutedRpc every time a world is joined, so a one-shot "initialized" flag would
        // leave the handlers bound to a dead instance after any logout-and-rejoin, and the
        // whole authority path would silently go dark for the rest of the process.
        private static ZRoutedRpc _registeredOn;

        // ─────────────────────────────────────────────────────────────
        // INITIALIZATION
        // Must run on every peer that can receive a control RPC - the dedicated server most
        // of all, since it is the arbiter. It is therefore hooked from ZNet.Awake (which runs
        // headless) as well as from Player.OnSpawned; both calls are idempotent per instance.
        // ─────────────────────────────────────────────────────────────

        public static void Initialize()
        {
            try
            {
                if (ZRoutedRpc.instance == null)
                {
                    Njord.NjordDebug.Error("[Authority] ZRoutedRpc not ready; enabling legacy fallback.");
                    UseLegacyFallback = true;
                    return;
                }

                if (ReferenceEquals(_registeredOn, ZRoutedRpc.instance))
                    return;

                ServerAuthorityMap.Clear();
                ServerControllerPeer.Clear();
                UseLegacyFallback = false;

                // Register RPCs with explicit signatures
                ZRoutedRpc.instance.Register(
                    "Njord_RequestControl",
                    new Action<long, ZDOID, long>(RPC_RequestControl));

                ZRoutedRpc.instance.Register(
                    "Njord_ReleaseControl",
                    new Action<long, ZDOID, long>(RPC_ReleaseControl));

                ZRoutedRpc.instance.Register(
                    "Njord_RequestAuthorityState",
                    new Action<long, ZDOID>(RPC_RequestAuthorityState));

                ZRoutedRpc.instance.Register(
                    "Njord_AuthorityUpdate",
                    new Action<long, ZDOID, long>(RPC_AuthorityUpdate));

                ZRoutedRpc.instance.Register(
                    "Njord_AuthoritySyncAll",
                    new Action<long, ZPackage>(RPC_AuthoritySyncAll));

                _registeredOn = ZRoutedRpc.instance;
                Njord.NjordDebug.Log($"[Authority] NjordAuthorityEngine initialized (RPC-only, server-authoritative, isServer={IsServer()}).");
            }
            catch (Exception e)
            {
                Njord.NjordDebug.Error($"[Authority] Initialization failed; enabling legacy fallback. Exception: {e}");
                UseLegacyFallback = true;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // SERVER-SIDE EVENTS
        // ─────────────────────────────────────────────────────────────

        public static void Server_OnHelmClaim(Ship ship, long playerID)
        {
            if (UseLegacyFallback || ship == null)
                return;

            if (!IsServer())
                return;

            if (!TryGetShipZdoID(ship, out var id))
                return;

            ServerAuthorityMap[id] = playerID;
            ServerControllerPeer[id] = ZDOMan.GetSessionID();
            BroadcastAuthorityUpdate(id, playerID);

            // A listen-server host is just another peer where the hull's physics are concerned:
            // if a live client owns it, that client hands over on hearing the broadcast.
            AssignHullIfUnclaimed(id, ZDOMan.GetSessionID());
        }

        public static void Server_OnHelmRelease(Ship ship)
        {
            if (UseLegacyFallback || ship == null)
                return;

            if (!IsServer())
                return;

            if (!TryGetShipZdoID(ship, out var id))
                return;

            ServerAuthorityMap[id] = 0;
            ServerControllerPeer.Remove(id);
            BroadcastAuthorityUpdate(id, 0);
        }

        /// <summary>
        /// A peer's connection is gone. Any helm it held is released and everyone is told, so
        /// the hull is not left bound to a helmsman who can never let go of it. Vanilla's
        /// ZDOMan.ReleaseZDOS reassigns the hull's physics to a nearby peer within two seconds
        /// on its own.
        /// </summary>
        public static void Server_OnPeerLeft(long peerUid)
        {
            if (UseLegacyFallback || !IsServer() || peerUid == 0)
                return;

            _departedShips.Clear();
            foreach (var kvp in ServerControllerPeer)
            {
                if (kvp.Value == peerUid)
                    _departedShips.Add(kvp.Key);
            }

            foreach (ZDOID id in _departedShips)
            {
                ServerAuthorityMap[id] = 0;
                ServerControllerPeer.Remove(id);
                BroadcastAuthorityUpdate(id, 0);
                Njord.NjordDebug.Auth($"[Authority] Peer {peerUid} left; helm of ship {id} released.");
            }

            _departedShips.Clear();
        }

        private static readonly List<ZDOID> _departedShips = new List<ZDOID>();

        // ─────────────────────────────────────────────────────────────
        // CLIENT-SIDE EVENTS
        // ─────────────────────────────────────────────────────────────

        public static void Client_RequestControl(Ship ship)
        {
            if (UseLegacyFallback || ship == null)
                return;

            if (IsServer())
                return;

            if (!TryGetShipZdoID(ship, out var id))
                return;

            long playerID = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerID() : 0;
            if (playerID == 0)
                return;

            Njord.NjordDebug.Auth($"[Authority] Client_RequestControl: sending for player={playerID} shipZDO={id}");

            if (ZRoutedRpc.instance != null)
                ZRoutedRpc.instance.InvokeRoutedRPC("Njord_RequestControl", id, playerID);
        }

        public static void Client_ReleaseControl(Ship ship)
        {
            if (UseLegacyFallback || ship == null)
                return;

            if (IsServer())
                return;

            if (!TryGetShipZdoID(ship, out var id))
                return;

            long playerID = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerID() : 0;
            if (playerID == 0)
                return;

            if (ZRoutedRpc.instance != null)
                ZRoutedRpc.instance.InvokeRoutedRPC("Njord_ReleaseControl", id, playerID);
        }

        /// <summary>
        /// Asks the server who holds this hull's helm. Used by a machine that finds itself
        /// simulating a hull it has no controller record for - a late joiner, or anyone the
        /// broadcast missed - so it can hand over to the real helmsman instead of unknowingly
        /// contesting them. The reply arrives as a targeted Njord_AuthorityUpdate.
        /// </summary>
        public static void Client_RequestAuthorityState(Ship ship)
        {
            if (UseLegacyFallback || ship == null)
                return;

            if (IsServer())
                return;

            if (!TryGetShipZdoID(ship, out var id))
                return;

            if (ZRoutedRpc.instance != null)
                ZRoutedRpc.instance.InvokeRoutedRPC("Njord_RequestAuthorityState", id);
        }

        // ─────────────────────────────────────────────────────────────
        // SHARED RELEASE PATH
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Hands a ship back to the sea: routes the release through the server when we
        /// can, then drops the local tracking entry. Callers must already have confirmed
        /// that <paramref name="playerID"/> is the ship's current controller.
        /// </summary>
        public static void ReleaseHelm(Ship ship, long playerID)
        {
            if (ship == null)
                return;

            if (!UseLegacyFallback && ZNet.instance != null)
            {
                if (ZNet.instance.IsServer())
                    Server_OnHelmRelease(ship);
                else
                    Client_ReleaseControl(ship);
            }

            // Local/legacy tracking - always apply locally for immediate response
            Njord_ShipControlTracker.ClearControl(ship);

            if (NjordConfig.Debug_Enable.Value)
                Njord.NjordDebug.Debug($"[Authority] Helm of {ship.name} released by player {playerID}.");
        }

        // ─────────────────────────────────────────────────────────────
        // HULL HAND-OFF
        //
        // ZDO ownership decides which machine simulates the hull. In Valheim's peer merge
        // (ZDOMan.RPC_ZDOData) a packet with a newer DataRevision replaces the owner
        // unconditionally, and the machine simulating the hull raises DataRevision every
        // tick it writes position. A claim made from any OTHER machine while that one is
        // still simulating is therefore undone by its very next packet, and two machines
        // that both believe they own the hull trade it back and forth at packet cadence -
        // each swap a hard snap of the hull (ZSyncTransform.OwnerSync) under everyone's
        // feet - until one of them, by chance of timing, hears the other's claim first.
        //
        // Vanilla never claims from a live owner. Ship.UpdateOwner has the OWNER set the
        // new owner: its own simulation stops on the spot, its next packet carries both the
        // highest DataRevision and the new owner, and every copy accepts it in one exchange.
        // Njord's hand-off does the same thing for the same reason: the outgoing helmsman's
        // machine transfers the hull; the incoming one only claims when nobody holds it.
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// If this machine simulates <paramref name="ship"/> and <paramref name="controllerID"/>
        /// steers it from another machine, transfer the hull's physics to that machine.
        /// Returns true when a transfer was written.
        /// </summary>
        public static bool HandOffHullIfOwner(Ship ship, long controllerID)
        {
            if (ship == null || controllerID == 0)
                return false;

            if (Player.m_localPlayer != null && controllerID == Player.m_localPlayer.GetPlayerID())
                return false;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid() || !nview.IsOwner())
                return false;

            long peer = ResolveControllerPeer(controllerID);
            if (peer == 0 || peer == ZDOMan.GetSessionID())
                return false;

            nview.GetZDO().SetOwner(peer);
            Njord.NjordDebug.Auth($"[Authority] {ship.name}: handed ZDO ownership to peer {peer} for helmsman {controllerID} (t={Time.fixedTime:0.00}).");
            return true;
        }

        /// <summary>
        /// Claims the hull only when no machine holds it. A hull with a live owner is left for
        /// that owner to hand over - see the hand-off note above. Returns true if claimed.
        /// </summary>
        public static bool ClaimHullIfUnowned(Ship ship)
        {
            if (ship == null)
                return false;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid() || nview.IsOwner())
                return false;

            ZDO zdo = nview.GetZDO();
            if (zdo == null || zdo.HasOwner())
                return false;

            zdo.SetOwner(ZDOMan.GetSessionID());
            Njord.NjordDebug.Auth($"[Authority] {ship.name}: hull was unowned; claimed ZDO ownership (t={Time.fixedTime:0.00}).");
            return true;
        }

        /// <summary>
        /// The session ID of the machine a player is played from - what the hull's owner must
        /// be set to for that player to simulate it. Vanilla's Ship.GetNewOwnerID reads the
        /// same thing off the boarding roll. 0 when that player is not loaded here.
        /// </summary>
        private static long ResolveControllerPeer(long playerID)
        {
            List<Player> players = Player.GetAllPlayers();
            if (players == null)
                return 0;

            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p != null && p.GetPlayerID() == playerID)
                    return p.GetOwner();
            }

            return 0;
        }

        // Server-side counterpart. The server's copy is authoritative for a hull nobody
        // simulates: unowned, server-owned, or owned by a peer that has gone. A live client
        // that owns it hands over itself on hearing the broadcast; forcing the owner here
        // would only make the server's copy flap between the two until it did.
        private static void AssignHullIfUnclaimed(ZDOID shipID, long peerUid)
        {
            if (peerUid == 0)
                return;

            var zdo = ZDOMan.instance?.GetZDO(shipID);
            if (zdo == null)
                return;

            long owner = zdo.GetOwner();
            if (owner == peerUid)
                return;

            bool ownerIsLiveClient =
                owner != 0 &&
                owner != ZDOMan.GetSessionID() &&
                ZNet.instance != null &&
                ZNet.instance.GetPeer(owner) != null;

            if (ownerIsLiveClient)
            {
                Njord.NjordDebug.Auth($"[Authority] Ship {shipID} is simulated by live peer {owner}; leaving the hand-off to it.");
                return;
            }

            zdo.SetOwner(peerUid);
            Njord.NjordDebug.Auth($"[Authority] ZDO ownership → peer {peerUid} for ship {shipID} (previous owner {owner} was not a live client).");
        }

        // ─────────────────────────────────────────────────────────────
        // RPC HANDLERS
        // ─────────────────────────────────────────────────────────────

        private static void RPC_RequestControl(long sender, ZDOID shipID, long playerID)
        {
            Njord.NjordDebug.Auth($"[Authority] RPC_RequestControl received: sender={sender} shipZDO={shipID} playerID={playerID} isServer={IsServer()} legacyFallback={UseLegacyFallback}");

            if (UseLegacyFallback || !IsServer())
                return;

            if (playerID == 0)
                return;

            ServerAuthorityMap[shipID] = playerID;
            ServerControllerPeer[shipID] = sender;
            BroadcastAuthorityUpdate(shipID, playerID);

            AssignHullIfUnclaimed(shipID, sender);
        }

        private static void RPC_ReleaseControl(long sender, ZDOID shipID, long playerID)
        {
            if (UseLegacyFallback || !IsServer())
                return;

            // Only release if this player is actually the current controller
            if (ServerAuthorityMap.TryGetValue(shipID, out long current) && current != playerID)
                return;

            ServerAuthorityMap[shipID] = 0;
            ServerControllerPeer.Remove(shipID);
            BroadcastAuthorityUpdate(shipID, 0);

            // The hull's physics stay with whoever simulates it, exactly as vanilla leaves a
            // ship with its owner when the rudder is let go. Ship.UpdateOwner passes it along
            // if that owner steps off.
        }

        private static void RPC_RequestAuthorityState(long sender, ZDOID shipID)
        {
            if (UseLegacyFallback || !IsServer())
                return;

            long controller = 0;
            ServerAuthorityMap.TryGetValue(shipID, out controller);

            // Respond only to the requesting peer
            if (ZRoutedRpc.instance == null)
                return;

            Njord.NjordDebug.Auth($"[Authority] RPC_RequestAuthorityState from peer {sender} for ship {shipID}: controller={controller}");

            ZRoutedRpc.instance.InvokeRoutedRPC(
                sender,
                "Njord_AuthorityUpdate",
                shipID,
                controller);
        }

        private static void RPC_AuthorityUpdate(long sender, ZDOID shipID, long controllerID)
        {
            Njord.NjordDebug.Auth($"[Authority] RPC_AuthorityUpdate received: sender={sender} shipZDO={shipID} controllerID={controllerID} legacyFallback={UseLegacyFallback}");

            if (UseLegacyFallback)
                return;

            // Resolve ship from ZDOID (read-only, never mutating ZDO)
            var zdo = ZDOMan.instance.GetZDO(shipID);
            if (zdo == null)
            {
                Njord.NjordDebug.Auth($"[Authority] RPC_AuthorityUpdate: no ZDO found for {shipID} - cannot resolve ship.");
                return;
            }

            // A dedicated server hears its own broadcast too (ZRoutedRpc.Everybody loops back
            // locally) but usually has no live instance for a hull far from spawn; that is
            // expected there and harmless - the map it needs is ServerAuthorityMap, not this.
            var go = ZNetScene.instance.FindInstance(zdo);
            if (go == null)
            {
                Njord.NjordDebug.Auth($"[Authority] RPC_AuthorityUpdate: ZDO {shipID} has no live instance on this machine - nothing to apply.");
                return;
            }

            var ship = go.GetComponent<Ship>();
            if (ship == null)
                return;

            if (controllerID != 0)
            {
                Njord_ShipControlTracker.SetControl(ship, controllerID);
            }
            else
            {
                Njord_ShipControlTracker.ClearControl(ship);
            }

            Njord.NjordDebug.Auth($"[Authority] RPC_AuthorityUpdate applied: {ship.name} controller now {controllerID}");

            // If that helmsman sails from another machine and this one simulates the hull,
            // transfer it now rather than on the next physics tick.
            HandOffHullIfOwner(ship, controllerID);
        }

        private static void RPC_AuthoritySyncAll(long sender, ZPackage pkg)
        {
            if (UseLegacyFallback)
                return;

            int count = pkg.ReadInt();
            long localID = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerID() : 0;
            long effectiveController = 0;

            for (int i = 0; i < count; ++i)
            {
                ZDOID shipID = pkg.ReadZDOID();
                long controllerID = pkg.ReadLong();

                if (localID != 0 && controllerID == localID)
                    effectiveController = controllerID;
            }

            // Drives readiness gate only (no ZDO writes)
            Njord_ShipControlTracker.UpdateController(effectiveController, 0f);
        }

        // ─────────────────────────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────────────────────────

        private static bool IsServer()
        {
            return ZNet.instance != null && ZNet.instance.IsServer();
        }

        private static bool TryGetShipZdoID(Ship ship, out ZDOID id)
        {
            id = ZDOID.None;

            if (ship == null)
                return false;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return false;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return false;

            id = zdo.m_uid;
            return true;
        }

        private static void BroadcastAuthorityUpdate(ZDOID shipID, long controllerID)
        {
            if (ZRoutedRpc.instance == null)
                return;

            // Broadcast to everyone; RPC_AuthorityUpdate will decide locally
            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.Everybody,
                "Njord_AuthorityUpdate",
                shipID,
                controllerID);
        }
    }
}
