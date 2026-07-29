using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Njord.Core;

namespace Njord
{
    public static class NjordSeaDogEngineVFXTriggers
    {
        public static readonly Dictionary<object, long>   LastController = new();
        public static readonly Dictionary<object, string> LastSpeed      = new();
        public static readonly Dictionary<object, float>  LastVfxTime    = new();
        public static readonly Dictionary<object, float>  LastTrailLog   = new(); // rate-limit trail debug log

        // Cache the ShipControlls (helm/rudder) transform per ship so we don't call
        // GetComponentInChildren every frame. A Unity null-check evicts stale entries.
        private static readonly Dictionary<Ship, Transform> _rudderCache = new Dictionary<Ship, Transform>();

        public static Transform GetStern(Ship ship)
        {
            if (ship == null) return null;

            if (_rudderCache.TryGetValue(ship, out var cached) && cached != null)
                return cached;

            try
            {
                var sc = ship.GetComponentInChildren<ShipControlls>(true);
                if (sc != null)
                {
                    _rudderCache[ship] = sc.transform;
                    return sc.transform;
                }
            }
            catch { }

            // Fallback: ship root transform
            _rudderCache[ship] = ship.transform;
            return ship.transform;
        }

        public static void Process(
            Ship ship,
            NjordSailState state,
            string speedStr,
            long controller,
            float now,
            Transform tf,
            bool debug,
            NjordRuntimeConfig cfg)
        {
            if (!cfg.VFX_Enable)
                return;

            if (!LastVfxTime.TryGetValue(ship, out float lastVfx))
                lastVfx = 0f;

            if (!LastController.TryGetValue(ship, out long prevController))
                prevController = 0;

            if (!LastSpeed.TryGetValue(ship, out string prevSpeed))
                prevSpeed = "Stop";

            // CONTROL RUNE (small burst)
            if (controller != prevController)
            {
                LastController[ship] = controller;

                if (controller != 0)
                {
                    if (debug)
                        NjordDebug.Debug("[SeaDog][VFX] Control change: spawning control burst");

                    LastVfxTime[ship] = now;

                    Transform stern = GetStern(ship);
                    Vector3 pos = stern.position + Vector3.up * 1.2f;

                    NjordRuneVFX.SpawnBurst(pos, cfg.VFX_Color, 8);
                }
                else
                {
                    // Controller released — stop continuous trail for this ship
                    try { NjordRuneVFX.StopTrailForShip(ship); } catch { }
                }
            }

            // BURST on sail state change
            if (speedStr != prevSpeed)
            {
                LastSpeed[ship] = speedStr;

                if (speedStr == "Half" || speedStr == "Full")
                {
                    if (debug)
                        NjordDebug.Debug($"[SeaDog][VFX] Sail state change to {speedStr}: spawning burst");

                    LastVfxTime[ship] = now;

                    Transform stern = GetStern(ship);
                    Vector3 pos = stern.position + Vector3.up * 1.5f;

                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 dir = Random.insideUnitSphere;
                        dir.y = Mathf.Abs(dir.y) + 0.3f;

                        Vector3 burstPos = pos + dir * 0.2f;
                        NjordRuneVFX.SpawnBurst(burstPos, cfg.VFX_Color, 1);
                    }
                }
            }

            // scale rate by boat speed
            float speed = 0f;
            try { speed = ship.GetSpeed(); } catch { speed = 0f; }

            // TRAIL: active at any sail setting except Stop and Back, BUT only if actually moving
            Transform sternForTrail = GetStern(ship);
            bool trailActive = speedStr != "Stop" && speedStr != "Back" && speed > 0.5f;
            if (trailActive)
            {

                float maxSpeed = NjordShipSpeed.GetMaxSpeedForShip(ship);
                float ratio = (maxSpeed > 0f) ? (speed / maxSpeed) : Mathf.Clamp01(speed / 10f);
                // map ratio (0..1) to multiplier (0.5 .. 2.5)
                float rateMultiplier = Mathf.Clamp(0.5f + ratio * 2f, 0.2f, 4f);

                if (debug)
                {
                    LastTrailLog.TryGetValue(ship, out float lastTrailLogTime);
                    if (now - lastTrailLogTime >= 2f)
                    {
                        NjordDebug.Debug($"[SeaDog][VFX] Starting trail for ship {ship} at stern {sternForTrail?.name} rateMul={rateMultiplier:F2}");
                        LastTrailLog[ship] = now;
                    }
                }
                NjordRuneVFX.StartTrailForShip(ship, sternForTrail, cfg.VFX_Color, rateMultiplier);
                LastVfxTime[ship] = now;
            }
            else
            {
                if (debug)
                {
                    LastTrailLog.TryGetValue(ship, out float lastTrailLogTime);
                    if (now - lastTrailLogTime >= 2f)
                    {
                        NjordDebug.Debug($"[SeaDog][VFX] Stopping trail for ship {ship}");
                        LastTrailLog[ship] = now;
                    }
                }
                NjordRuneVFX.StopTrailForShip(ship);
            }
        }
    }
}
