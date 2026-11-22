using HarmonyLib;
using UnityEngine;
using Njord.Core;
using System.Collections;

namespace Njord.Patches
{
    /// <summary>
    /// Registers the authority RPC handlers the moment ZNet exists. ZNet.Awake constructs
    /// ZRoutedRpc as its third statement and runs on every peer - a headless dedicated
    /// server included, which has no Player and so never reaches the OnSpawned hook below.
    /// Without this, the server never registers Njord_RequestControl and every client's
    /// control request is silently dropped: the server never records a controller, never
    /// broadcasts Njord_AuthorityUpdate, and never transfers ZDO ownership. Two players who
    /// trade the helm are then both left believing they control the hull, and their
    /// ownership reclaim loops fight through the server until one of them leaves the boat.
    /// </summary>
    [HarmonyPatch(typeof(ZNet), "Awake")]
    public static class Njord_ZNet_Awake_Init
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            NjordAuthorityEngine.Initialize();
        }
    }

    /// <summary>
    /// A peer's connection has been torn down - by a clean logout, a timeout, or a crash.
    /// ZNet.Disconnect is the single point every one of those passes through. On the server,
    /// any helm that peer held is released and broadcast, so the hull does not stay bound to
    /// a helmsman who can never let go of it. Vanilla reassigns the hull's physics to a
    /// nearby peer on its own within two seconds (ZDOMan.ReleaseZDOS).
    /// </summary>
    [HarmonyPatch(typeof(ZNet), nameof(ZNet.Disconnect))]
    public static class Njord_ZNet_Disconnect_Release
    {
        [HarmonyPostfix]
        public static void Postfix(ZNetPeer peer)
        {
            if (peer == null || ZNet.instance == null || !ZNet.instance.IsServer())
                return;

            NjordAuthorityEngine.Server_OnPeerLeft(peer.m_uid);
        }
    }

    /// <summary>
    /// Client-side belt and braces: re-run initialization once the world has settled after
    /// spawn. Initialize is idempotent per ZRoutedRpc instance, so this is a no-op when the
    /// Awake hook already did the work.
    /// </summary>
    [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
    public static class Njord_PlayerSpawned_Init
    {
        [HarmonyPostfix]
        public static void Postfix(Player __instance)
        {
            __instance.StartCoroutine(DelayedNjordInit());
        }

        private static IEnumerator DelayedNjordInit()
        {
            // Wait for world, ships, ZDOs, and ZNetScene to fully settle
            yield return null;
            yield return null;
            yield return null;
            yield return null;

            NjordAuthorityEngine.Initialize();
        }
    }
}
