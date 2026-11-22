using System;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Finds the Harbourmaster a beach.
    ///
    /// Two points come out of this: where she stands, and where hulls are handed over. The
    /// second is not simply "in front of her" - it is the direction from her feet in which
    /// the ground actually falls away into water, sampled rather than assumed, because a
    /// spawn beach can face any way and a boat delivered onto sand is a boat nobody can
    /// move.
    ///
    /// Every height here comes from a raycast against live colliders, so the search is only
    /// meaningful once the area is loaded. Callers must check that first; a search run
    /// against a half-streamed world would happily pick a spot that does not exist.
    /// </summary>
    public static class NjordHarbourSite
    {
        public struct Site
        {
            public bool    Found;
            public Vector3 Stand;
            public Vector3 Launch;
            public float   Score;
        }

        private const float RadiusMin  = 18f;
        private const float RadiusMax  = 80f;
        private const float RadiusStep = 6f;
        private const int   Bearings   = 24;

        /// <summary>How far out to sea the hull is delivered.</summary>
        private const float LaunchDistance = 14f;

        /// <summary>Her feet must be this far above the waterline, and no further.</summary>
        private const float BeachMin = 0.4f;
        private const float BeachMax = 3.2f;

        /// <summary>The delivery point needs this much water under it.</summary>
        private const float LaunchDepth = 1.8f;

        public static float WaterLevel =>
            ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;

        // ─────────────────────────────────────────────────────────────
        // FLOOR
        // ─────────────────────────────────────────────────────────────

        /// <summary>How far above a spot the floor cast starts, so it can see a deck she is level with.</summary>
        private const float FloorClearance = 2f;

        /// <summary>How far above a spot a hit still counts as its floor rather than its ceiling.</summary>
        private const float FloorHeadroom = 0.5f;

        private static readonly RaycastHit[] FloorHits = new RaycastHit[32];

        private static int _solidMask;

        /// <summary>The same layers ZoneSystem calls solid, read once - the names are stable.</summary>
        private static int SolidMask
        {
            get
            {
                if (_solidMask == 0)
                    _solidMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");

                return _solidMask;
            }
        }

        /// <summary>
        /// What is underfoot at <paramref name="p"/>: the highest static surface there, with
        /// anything a player built counted as surface.
        ///
        /// Vanilla has no call that answers this, which is why the Harbourmaster ended up
        /// under the docks she was posted on. GetGroundHeight raycasts the "terrain" layer
        /// alone, so a dock simply is not there. GetSolidHeight does read the piece layers,
        /// but starts its cast a kilometre up and takes the first hit, so under a roof it
        /// answers with the roof. FindFloor takes the first hit whatever it is, which makes
        /// a moored karve a floor.
        ///
        /// So: the mask vanilla calls solid, cast from just above the spot rather than from
        /// the sky, keeping the highest hit that is neither her own collider nor something
        /// with a rigidbody - a boat is not a floor and neither is a rolling log. Terrain is
        /// asked for separately at the end because its own cast starts six kilometres up,
        /// and so it still answers when she is buried and a cast from her shoulders would
        /// begin inside the hill.
        /// </summary>
        public static bool FloorAt(Vector3 p, Transform ignore, out float y)
        {
            y = 0f;
            bool found = false;

            float ceiling = p.y + FloorHeadroom;
            var origin = new Vector3(p.x, p.y + FloorClearance, p.z);

            int hits = Physics.RaycastNonAlloc(origin, Vector3.down, FloorHits, 2000f,
                                               SolidMask, QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits; i++)
            {
                Collider c = FloorHits[i].collider;

                if (c == null || c.attachedRigidbody != null)
                    continue;

                if (ignore != null && c.transform.IsChildOf(ignore))
                    continue;

                float top = FloorHits[i].point.y;

                // Above her head is the ceiling of this spot, not the floor of it.
                if (top > ceiling)
                    continue;

                if (!found || top > y)
                {
                    y = top;
                    found = true;
                }
            }

            // Buried: nothing within reach above her, but the terrain is over her head.
            if (ZoneSystem.instance != null
                && ZoneSystem.instance.GetGroundHeight(p, out float ground)
                && (!found || ground > y))
            {
                y = ground;
                found = true;
            }

            return found;
        }

        // ─────────────────────────────────────────────────────────────
        // SEARCH
        // ─────────────────────────────────────────────────────────────

        /// <summary>The world spawn, which is where new players arrive and so where she belongs.</summary>
        public static bool TryGetSpawnPoint(out Vector3 spawn)
        {
            spawn = Vector3.zero;

            try
            {
                if (ZoneSystem.instance == null)
                    return false;

                string startLocation = Game.instance != null ? Game.instance.m_StartLocation : "StartTemple";
                if (string.IsNullOrEmpty(startLocation))
                    startLocation = "StartTemple";

                return ZoneSystem.instance.GetLocationIcon(startLocation, out spawn);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not read the world spawn: {e.Message}");
                return false;
            }
        }

        public static Site FindNearSpawn()
        {
            if (!TryGetSpawnPoint(out Vector3 spawn))
            {
                NjordDebug.Warn("[Harbour] The world spawn is not known yet; no site can be chosen.");
                return default;
            }

            return FindNear(spawn);
        }

        public static Site FindNear(Vector3 origin)
        {
            var best = new Site { Score = float.MaxValue };

            if (ZoneSystem.instance == null)
                return best;

            float water = WaterLevel;

            for (float radius = RadiusMin; radius <= RadiusMax; radius += RadiusStep)
            {
                for (int i = 0; i < Bearings; i++)
                {
                    float angle = i * (360f / Bearings);
                    Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    Vector3 p = origin + dir * radius;

                    if (!Evaluate(p, water, out Site candidate))
                        continue;

                    // Nearest wins, with a small penalty for rough ground, so she ends up
                    // on the closest usable beach rather than the flattest one three
                    // hundred metres round the headland.
                    candidate.Score += Vector3.Distance(origin, candidate.Stand);

                    if (candidate.Score < best.Score)
                        best = candidate;
                }

                // A beach at 20m beats a better beach at 60m; stop as soon as a ring has
                // produced anything usable.
                if (best.Found)
                    break;
            }

            if (!best.Found)
                NjordDebug.Warn($"[Harbour] No shoreline found within {RadiusMax:0}m of {origin}. Nothing placed - use njord.harbour.place.");

            return best;
        }

        /// <summary>
        /// One candidate: is this a beach, does it face water, and is the water deep enough
        /// to float a hull.
        /// </summary>
        public static bool Evaluate(Vector3 p, float water, out Site site)
        {
            site = default;

            ZoneSystem zones = ZoneSystem.instance;
            if (zones == null)
                return false;

            if (!zones.IsZoneLoaded(p))
                return false;

            if (!zones.GetGroundHeight(p, out float ground))
                return false;

            if (ground < water + BeachMin || ground > water + BeachMax)
                return false;

            Vector3 stand = new Vector3(p.x, ground, p.z);

            if (zones.IsBlocked(stand))
                return false;

            // Which way is the sea? Sample around her and take the deepest bearing, rather
            // than assuming the water is away from spawn - a spawn beach can face any way,
            // and a hull delivered onto sand is a hull nobody can move.
            float bestDepth = float.MaxValue;
            Vector3 bestLaunch = Vector3.zero;

            for (int i = 0; i < 16; i++)
            {
                float angle = i * (360f / 16f);
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                Vector3 out2 = stand + dir * LaunchDistance;

                if (!zones.IsZoneLoaded(out2))
                    continue;

                if (!zones.GetGroundHeight(out2, out float seabed))
                    continue;

                if (seabed < bestDepth)
                {
                    bestDepth  = seabed;
                    bestLaunch = new Vector3(out2.x, water, out2.z);
                }
            }

            if (bestDepth > water - LaunchDepth)
                return false;

            // Flatness where she actually stands, so she is not placed on a boulder.
            float roughness = 0f;
            for (int i = 0; i < 4; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward;
                if (zones.GetGroundHeight(stand + dir * 2f, out float neighbour))
                    roughness += Mathf.Abs(neighbour - ground);
            }

            site.Found  = true;
            site.Stand  = stand;
            site.Launch = bestLaunch;
            site.Score  = roughness * 4f;

            return true;
        }

        /// <summary>
        /// A delivery point in front of a player, for njord.harbour.place. Falls back to
        /// their own position when there is no water nearby, so the command always leaves
        /// the ledger in a state an admin can see and correct.
        /// </summary>
        public static Vector3 LaunchPointNear(Vector3 stand)
        {
            ZoneSystem zones = ZoneSystem.instance;
            float water = WaterLevel;

            if (zones == null)
                return stand;

            float bestDepth = float.MaxValue;
            Vector3 best = stand;

            for (int i = 0; i < 16; i++)
            {
                float angle = i * (360f / 16f);
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                Vector3 p = stand + dir * LaunchDistance;

                if (!zones.GetGroundHeight(p, out float seabed))
                    continue;

                if (seabed < bestDepth)
                {
                    bestDepth = seabed;
                    best = new Vector3(p.x, water, p.z);
                }
            }

            return best;
        }
    }
}
