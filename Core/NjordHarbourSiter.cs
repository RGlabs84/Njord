using System.Collections;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Sites the Harbourmaster from a machine that has actually loaded the world spawn.
    ///
    /// WHY NOT ON THE SERVER. Njord used to poll, on the server, for the spawn zone to become
    /// ready. It never did: a dedicated server ghost-generates locations and instantiates
    /// almost nothing, so the readiness check it waited on can only ever be true on a machine
    /// with a player near the temple. It kept reporting "nobody has loaded the zone" while a
    /// player stood on the exact spot, because the player had loaded it and the server had not.
    ///
    /// WHY NOT ON THE START-TEMPLE PREFAB EITHER, which is how Mists of Avalor does it. MoA
    /// hangs its spawner on the StartTemple prefab via Jotunn's PrefabManager, waiting for
    /// ZoneManager.OnVanillaLocationsAvailable. Njord does not reference Jotunn, and the
    /// vanilla route is not equivalent: location prefabs live in ZoneSystem.m_locations behind
    /// a SoftReference that is loaded on demand, NOT in ZNetScene.m_prefabs - so
    /// ZNetScene.GetPrefab("StartTemple") returns null and the hook would silently never fire.
    /// That is the same class of failure as the bug it was meant to fix, so it is not worth
    /// trading one silent no-op for another.
    ///
    /// So the trigger is stated directly instead of implied: watch, on this machine, for the
    /// spawn zone to be loaded and its ground settled. That is exactly the condition siting
    /// needs, it is true precisely when a player is there, and it needs nothing from the
    /// prefab tables at all. The server still decides - the claim below - so two players
    /// arriving together cannot produce two Harbourmasters.
    /// </summary>
    public static class NjordHarbourSiter
    {
        private static bool _attemptedThisSession;
        private static bool _announcedWait;

        /// <summary>A fresh world session may site her again.</summary>
        public static void Forget()
        {
            _attemptedThisSession = false;
            _announcedWait        = false;
        }

        public static IEnumerator WatchForSpawn()
        {
            // A headless server has no ground to measure and must never site.
            if (!NjordRole.CanMeasureGround)
                yield break;

            int waits = 0;

            while (!_attemptedThisSession)
            {
                yield return new WaitForSeconds(5f);

                if (ZNet.instance == null || ZNetScene.instance == null || ZoneSystem.instance == null)
                    continue;

                if (!NjordHarbour.VendorEnabled)
                    continue;

                if (!NjordHarbourSite.TryGetSpawnPoint(out Vector3 spawn))
                    continue;

                if (!_announcedWait)
                {
                    _announcedWait = true;
                    NjordDebug.Log($"[Harbour] Watching for the world spawn {spawn} to load on this "
                                 + "machine; the Harbourmaster is sited by whoever gets there.");
                }

                if (!ZoneSystem.instance.IsZoneLoaded(spawn))
                {
                    // Roughly once a minute, and only in debug logs - this is the normal state
                    // on any world where nobody has reason to revisit the spawn.
                    if ((++waits % 12) == 0)
                        NjordDebug.Info($"[Harbour] Still watching: the spawn zone {spawn} is not loaded here.");
                    continue;
                }

                if (!NjordHarbour.GroundIsSettled(spawn))
                    continue;

                _attemptedThisSession = true;
                yield return Site(spawn);
            }
        }

        /// <summary>Admin path: the claim dance and the siting, for a spot already chosen.</summary>
        public static IEnumerator Site(Vector3 near)
        {
            NjordHarbour.RegisterRpc();

            Vector3 recordedStand;
            string  why;

            if (NjordRole.IsAuthority)
            {
                // A player-host is both halves at once: it decides and it has a body.
                if (!NjordHarbour.TakeClaimLocally(out recordedStand, out why))
                {
                    NjordDebug.Info($"[Harbour] Not siting her here: {why}.");
                    yield break;
                }
            }
            else
            {
                NjordHarbour.RequestClaim();

                float t = 0f;
                while (t < 10f && !NjordHarbour.ClaimAnswered)
                {
                    yield return new WaitForSeconds(0.5f);
                    t += 0.5f;
                }

                if (!NjordHarbour.ClaimGranted)
                {
                    NjordDebug.Log("[Harbour] The server did not grant siting to this machine"
                                 + (string.IsNullOrEmpty(NjordHarbour.ClaimReason)
                                        ? " (no answer)."
                                        : $": {NjordHarbour.ClaimReason}."));
                    yield break;
                }

                recordedStand = NjordHarbour.ClaimStand;
            }

            // A recorded site outranks a fresh search: she has a post, and it is only that she
            // is not standing in it - after her object was destroyed, or a world loaded without
            // her. Re-searching would move her for no reason anyone asked for.
            Vector3 stand;
            if (recordedStand.sqrMagnitude > 0.01f)
            {
                stand = recordedStand;
            }
            else
            {
                NjordHarbourSite.Site site = NjordHarbourSite.FindNear(near);
                if (!site.Found)
                {
                    NjordDebug.Log("[Harbour] No shoreline near the world spawn suits a harbour - "
                                 + "no beach in the waterline band with deep enough water off it. "
                                 + "Place her by hand with njord.harbour.place.");
                    yield break;
                }
                stand = site.Stand;
            }

            // One last check on the ground she will actually stand on, which is not necessarily
            // the spawn's own.
            float settle = 0f;
            while (!NjordHarbour.GroundIsSettled(stand) && settle < 10f)
            {
                yield return new WaitForSeconds(0.5f);
                settle += 0.5f;
            }

            NjordHarbour.SiteHere(stand, "auto");
        }
    }
}
