using System;
using System.Collections.Generic;
using UnityEngine;

namespace Njord.Core
{
    public static class NjordAuthorityEngine
    {
        // Server-only: maps ship ZDOID → controlling playerID (0 = no controller)
        private static readonly Dictionary<ZDOID, long> ServerAuthorityMap = new();

        public static bool UseLegacyFallback { get; private set; } = false;

        private static bool _initialized = false;

        // ─────────────────────────────────────────────────────────────
        // INITIALIZATION
        // ─────────────────────────────────────────────────────────────

        public static void Initialize()
        {
            if (_initialized)
                return;

            try
            {
                if (ZRoutedRpc.instance == null)
                {
                    Njord.NjordDebug.Error("[Authority] ZRoutedRpc not ready; enabling legacy fallback.");
                    UseLegacyFallback = true;
                    return;
                }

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

                _initialized = true;
                Njord.NjordDebug.Info("[Authority] NjordAuthorityEngine initialized (RPC-only, server-authoritative).");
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
            BroadcastAuthorityUpdate(id, playerID);

            // Server player is claiming — claim ZDO ownership for physics authority
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
                nview.ClaimOwnership();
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
            BroadcastAuthorityUpdate(id, 0);

            // Server reclaims ZDO ownership until next helmsman
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid() && !nview.IsOwner())
                nview.ClaimOwnership();
        }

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

        // ─────────────────────────────────────────────────────────────
        // RPC HANDLERS
        // ─────────────────────────────────────────────────────────────

        private static void RPC_RequestControl(long sender, ZDOID shipID, long playerID)
        {
            if (UseLegacyFallback || !IsServer())
                return;

            if (playerID == 0)
                return;

            ServerAuthorityMap[shipID] = playerID;
            BroadcastAuthorityUpdate(shipID, playerID);

            // Transfer ZDO ownership to the requesting peer for physics authority
            var zdo = ZDOMan.instance?.GetZDO(shipID);
            if (zdo != null)
            {
                zdo.SetOwner(sender);
                if (NjordConfig.Debug_Enable.Value)
                    Njord.NjordDebug.Debug($"[Authority] ZDO ownership → peer {sender} for ship {shipID}");
            }
        }

        private static void RPC_ReleaseControl(long sender, ZDOID shipID, long playerID)
        {
            if (UseLegacyFallback || !IsServer())
                return;

            // Only release if this player is actually the current controller
            if (ServerAuthorityMap.TryGetValue(shipID, out long current) && current != playerID)
                return;

            ServerAuthorityMap[shipID] = 0;
            BroadcastAuthorityUpdate(shipID, 0);

            // Server reclaims ZDO ownership until next helmsman
            var zdo = ZDOMan.instance?.GetZDO(shipID);
            if (zdo != null)
            {
                var go = ZNetScene.instance?.FindInstance(zdo);
                if (go != null)
                {
                    var nv = go.GetComponent<ZNetView>();
                    if (nv != null && nv.IsValid())
                    {
                        nv.ClaimOwnership();
                        if (NjordConfig.Debug_Enable.Value)
                            Njord.NjordDebug.Debug($"[Authority] ZDO ownership reclaimed by server for ship {shipID}");
                    }
                }
            }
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

            ZRoutedRpc.instance.InvokeRoutedRPC(
                sender,
                "Njord_AuthorityUpdate",
                shipID,
                controller);
        }

        private static void RPC_AuthorityUpdate(long sender, ZDOID shipID, long controllerID)
        {
            if (UseLegacyFallback)
                return;

            // Resolve ship from ZDOID (read-only, never mutating ZDO)
            var zdo = ZDOMan.instance.GetZDO(shipID);
            if (zdo == null)
                return;

            var go = ZNetScene.instance.FindInstance(zdo);
            if (go == null)
                return;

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
