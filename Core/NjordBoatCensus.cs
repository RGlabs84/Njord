using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Counts the hulls that exist in the world, bucketed by prefab.
    ///
    /// Server-only: a client's ZDOMan holds only the objects that have been streamed to
    /// it, so a census taken there would be a count of what one player happens to be near.
    ///
    /// The prefab list is discovered from ZNetScene rather than hardcoded, so OdinShip,
    /// OdinShipPlus and anything else that registers a hull are picked up with no code
    /// change - and there is no substring matching anywhere in this path, so the
    /// CargoShip / BigCargoShip / HugeCargoShip and WarShip / TaurusWarShip collisions
    /// cannot bite. A boat is whatever carries a Ship component.
    ///
    /// The sweep is the expensive half of this feature: ZDOMan walks its sector table once
    /// per prefab. That is why it runs on its own long interval, a frame at a time, rather
    /// than sharing the speed table's cadence.
    /// </summary>
    public static class NjordBoatCensus
    {
        private static int _sweepIndex;
        private static bool _running;

        public static void Reset()
        {
            _running    = false;
            _sweepIndex = 0;
        }

        // ─────────────────────────────────────────────────────────────
        // LOOP
        // ─────────────────────────────────────────────────────────────

        public static IEnumerator CensusLoop()
        {
            if (_running)
                yield break;

            _running = true;

            // Let the world finish loading its ZDOs before the first count, or we would
            // publish a census of a half-streamed world and call it a total.
            yield return new WaitForSeconds(30f);

            while (ZNet.instance != null && ZNet.instance.IsServer())
            {
                if (NjordBarrkbotExport.IsEnabled)
                    yield return Plugin.Instance.StartCoroutine(Sweep());

                float interval = Mathf.Clamp(
                    NjordConfig.Barrkbot_CensusInterval != null ? NjordConfig.Barrkbot_CensusInterval.Value : 900f,
                    60f, 86400f);

                yield return new WaitForSeconds(interval);
            }

            _running = false;
        }

        // ─────────────────────────────────────────────────────────────
        // SWEEP
        // ─────────────────────────────────────────────────────────────

        private static IEnumerator Sweep()
        {
            if (ZDOMan.instance == null || ZNetScene.instance == null)
                yield break;

            List<string> prefabs = DiscoverShipPrefabs();
            yield return null;

            if (prefabs.Count == 0)
            {
                NjordDebug.Warn("[Barrkbot] Census found no Ship prefabs in ZNetScene; skipping this sweep.");
                yield break;
            }

            var counts = new Dictionary<string, int>();
            var found  = new List<ZDO>();
            float startedAt = Time.realtimeSinceStartup;

            foreach (string prefab in prefabs)
            {
                found.Clear();
                _sweepIndex = 0;

                // GetAllZDOsWithPrefabIterative returns false until it has walked the whole
                // sector table, budgeting ~400 populated sectors per call. One frame per
                // call keeps a large world from stalling the server tick.
                bool done = false;
                int guard = 0;

                while (!done)
                {
                    done = Step(prefab, found);

                    if (++guard > 100000)
                    {
                        NjordDebug.Warn($"[Barrkbot] Census sweep for {prefab} did not terminate; abandoning it.");
                        break;
                    }

                    if (!done)
                        yield return null;
                }

                if (found.Count > 0)
                    counts[prefab] = found.Count;

                yield return null;
            }

            NjordBarrkbotExport.SetCensus(counts);

            float elapsed = Time.realtimeSinceStartup - startedAt;
            int total = 0;
            foreach (var kvp in counts)
                total += kvp.Value;

            NjordDebug.Info($"[Barrkbot] Census: {total} boat(s) across {counts.Count} prefab(s) in {elapsed:0.0}s.");
        }

        private static bool Step(string prefab, List<ZDO> into)
        {
            try
            {
                if (ZDOMan.instance == null)
                    return true;

                return ZDOMan.instance.GetAllZDOsWithPrefabIterative(prefab, into, ref _sweepIndex);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Census step failed for {prefab}: {e.Message}");
                return true;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // PREFAB DISCOVERY
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Every registered prefab carrying a Ship component. Re-read on each sweep rather
        /// than cached at startup, because mods can register hulls after Njord wakes.
        /// </summary>
        private static List<string> DiscoverShipPrefabs()
        {
            var result = new List<string>();

            try
            {
                ZNetScene scene = ZNetScene.instance;
                if (scene == null)
                    return result;

                foreach (string name in scene.GetPrefabNames())
                {
                    if (string.IsNullOrEmpty(name))
                        continue;

                    GameObject go = scene.GetPrefab(name);
                    if (go == null)
                        continue;

                    if (go.GetComponent<Ship>() == null)
                        continue;

                    result.Add(NjordBarrkbotExport.CleanPrefab(name));
                }
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Ship prefab discovery failed: {e.Message}");
            }

            return result;
        }
    }
}
