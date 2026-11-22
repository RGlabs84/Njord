using System;
using System.Collections.Generic;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Client-side half of the BarrkBOT feed.
    ///
    /// Speed is measured wherever the ship's physics actually run - the ZDO owner, which
    /// Njord's authority engine hands to whoever is at the helm. That is almost never the
    /// dedicated server, so the measurement has to be taken on the sailing peer and routed
    /// to the server, which is the only process that can write to BepInEx/config.
    ///
    /// The owner gate below is what makes the odometer trustworthy. Ship.CustomFixedUpdate
    /// runs on every peer holding the instance, so an ungated accumulator would add distance
    /// once per observer - silently handing a sailor double mileage for having a friend
    /// nearby, and turning a distance leaderboard into a reward for playing in groups.
    /// Exactly one peer owns a ZDO, so exactly one peer accumulates.
    /// </summary>
    public static class NjordSpeedSampler
    {
        private sealed class Pending
        {
            public string Prefab;
            public long   PlayerId;
            public string PlayerName;

            public float  Best;
            public bool   HasCap;
            public float  Cap;

            // The refit tier the hull was carrying when Best was set. A tier-4 Karve and a
            // tier-1 Karve are not the same boat, so a best without one is not comparable
            // to another sailor's.
            public int    Tier;

            // Two counters, because one cannot answer both questions. Observed is every
            // tick we watched a hull being steered; Recorded is the subset fast enough to
            // be eligible for the record. Collapsing them into a single "samples" makes
            // the field mean different things depending on Barrkbot_MinSpeed.
            public int    Observed;
            public int    Recorded;

            public double DistanceMeters;
            public double HelmSeconds;
        }

        // Best seen this session, per prefab, so an unchanged record costs no packet.
        private static readonly Dictionary<string, float> SessionBest = new Dictionary<string, float>();

        // Accumulated since the last flush, keyed by player+prefab so a helm change
        // mid-interval never merges two sailors' mileage into one row.
        private static readonly Dictionary<string, Pending> Outbox = new Dictionary<string, Pending>();

        private static float _lastFlush;

        private const float FlushInterval = 15f;

        public static void Reset()
        {
            SessionBest.Clear();
            Outbox.Clear();
            _lastFlush = 0f;
        }

        // ─────────────────────────────────────────────────────────────
        // SAMPLE
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// One physics tick of one hull we have authority over. <paramref name="maxSpeed"/>
        /// is the cap Njord is enforcing on this tick, or 0 when no cap applies - it travels
        /// with the record so the reader is told the ceiling that was actually in force
        /// rather than inferring it from a config table that may have changed since.
        /// </summary>
        public static void Sample(Ship ship, float speed, float maxSpeed, float dt)
        {
            try
            {
                if (!NjordBarrkbotExport.IsEnabled)
                    return;

                if (ship == null || dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                    return;

                if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 0f)
                    return;

                // Ship.IsOwner reads the cached m_nview, so the cheapest gate on this
                // per-physics-tick path costs no GetComponent. It is also the gate that
                // guarantees a single accumulator - see the class remarks.
                if (!ship.IsOwner())
                    return;

                // A hull nobody is steering can still be shoved along by a wave or a
                // serpent. That is not a sailing record, so it is not a record.
                long controller = Njord_ShipControlTracker.GetControllerForShip(ship);
                if (controller == 0)
                    return;

                string prefab = NjordBarrkbotExport.CleanPrefab(ship.gameObject.name);
                if (prefab.Length == 0)
                    return;

                string key = controller.ToString() + "|" + prefab;

                if (!Outbox.TryGetValue(key, out Pending p))
                {
                    p = new Pending { Prefab = prefab, PlayerId = controller };
                    Outbox[key] = p;
                }

                if (p.PlayerName == null)
                    p.PlayerName = ResolveHelmsman(controller);

                // Counted before the speed floor: this tick was watched either way, and the
                // difference between the two counters is what the floor threw away.
                p.Observed++;
                p.HelmSeconds += dt;

                float minSpeed = NjordConfig.Barrkbot_MinSpeed != null ? NjordConfig.Barrkbot_MinSpeed.Value : 1f;
                if (speed >= minSpeed && speed > 0f)
                {
                    p.Recorded++;
                    p.DistanceMeters += (double)speed * dt;

                    if (speed > p.Best)
                    {
                        p.Best   = speed;
                        p.HasCap = maxSpeed > 0f && !float.IsNaN(maxSpeed) && !float.IsInfinity(maxSpeed);
                        p.Cap    = p.HasCap ? maxSpeed : 0f;
                        p.Tier   = NjordShipTier.Get(ship);
                    }
                }

                Flush(false);
            }
            catch (Exception e)
            {
                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Warn($"[Barrkbot] Sample failed: {e.Message}");
            }
        }

        // ─────────────────────────────────────────────────────────────
        // FLUSH
        // ─────────────────────────────────────────────────────────────

        public static void Flush(bool force)
        {
            if (Outbox.Count == 0)
                return;

            float now = Time.realtimeSinceStartup;
            if (!force && now - _lastFlush < FlushInterval)
                return;

            _lastFlush = now;

            if (ZRoutedRpc.instance == null)
                return;

            foreach (var kvp in Outbox)
            {
                Pending p = kvp.Value;
                if (p == null || (p.Observed <= 0 && p.Recorded <= 0))
                    continue;

                // Only spend a packet on the speed when it beats what we have already told
                // the server. The odometer fields go every time - they are deltas, and a
                // dropped delta is distance the sailor never gets back.
                bool improved = !SessionBest.TryGetValue(p.Prefab, out float known) || p.Best > known;

                if (improved)
                    SessionBest[p.Prefab] = p.Best;

                Send(p, improved);

                p.Observed       = 0;
                p.Recorded       = 0;
                p.Best           = 0f;
                p.HasCap         = false;
                p.Cap            = 0f;
                p.Tier           = 0;
                p.DistanceMeters = 0d;
                p.HelmSeconds    = 0d;
            }
        }

        private static void Send(Pending p, bool improved)
        {
            try
            {
                var pkg = new ZPackage();
                pkg.Write(NjordBarrkbotExport.WireVersion);
                pkg.Write(p.Prefab);
                pkg.Write(improved ? p.Best : 0f);        // 0 = no new best, deltas only
                pkg.Write(improved && p.HasCap);
                pkg.Write(improved ? p.Cap : 0f);
                pkg.Write(improved ? p.Tier : 0);
                pkg.Write(p.PlayerName ?? string.Empty);
                pkg.Write(p.Observed);
                pkg.Write(p.Recorded);
                pkg.Write(p.PlayerId);
                pkg.Write((float)p.DistanceMeters);
                pkg.Write((float)p.HelmSeconds);

                // Untargeted invoke routes to the server, and back to itself on a listen host.
                ZRoutedRpc.instance.InvokeRoutedRPC(NjordBarrkbotExport.RpcSpeedReport, pkg);
            }
            catch (Exception e)
            {
                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Warn($"[Barrkbot] Speed report for {p.Prefab} failed to send: {e.Message}");
            }
        }

        /// <summary>
        /// The helmsman's display name, or null when we cannot resolve it on this peer.
        /// Never a placeholder: a string that reads like a name gets joined on downstream
        /// and confidently attributes the record to the wrong person.
        /// </summary>
        private static string ResolveHelmsman(long controller)
        {
            Player local = Player.m_localPlayer;
            if (local == null)
                return null;

            if (local.GetPlayerID() != controller)
                return null;

            string name = local.GetPlayerName();
            return string.IsNullOrEmpty(name) ? null : name;
        }
    }
}
