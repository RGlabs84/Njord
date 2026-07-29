using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Njord.Core;
using Njord;

namespace Njord.Patches
{
    [HarmonyPatch]
    public static class NjordSeaDogEngine
    {
        private static float _telemetryTimer = 0f;
        private const float TELEMETRY_INTERVAL = 0.2f;

        private static float _prevNjordSpeed   = 0f;
        private static float _prevVanillaSpeed = 0f;

        // Rate-limit per-tick debug logs
        private static float _lastTickLog = -10f;
        private const float TICK_LOG_INTERVAL = 2f;

        private static readonly Dictionary<Ship, float> _lastDebugLog = new Dictionary<Ship, float>();

        static MethodBase TargetMethod()
        {
            var shipType = AccessTools.TypeByName("Ship");
            if (shipType == null)
            {
                NjordDebug.Error("NjordSeaDogEngine: Ship type not found.");
                return null;
            }

            var method = AccessTools.Method(shipType, "CustomFixedUpdate");
            if (method == null)
                NjordDebug.Error("NjordSeaDogEngine: CustomFixedUpdate not found on Ship.");

            return method;
        }

        public static float Safe(float v)
        {
            return (float.IsNaN(v) || float.IsInfinity(v)) ? 0f : v;
        }

        static void Prefix(object __instance, float fixedDeltaTime)
        {
            if (__instance == null || fixedDeltaTime <= 0f)
                return;

            bool debug = NjordConfig.Debug_Enable.Value;
            bool logThisTick = debug && (Time.fixedTime - _lastTickLog >= TICK_LOG_INTERVAL);
            if (logThisTick)
            {
                NjordDebug.Debug($"[SeaDog] Tick dt={fixedDeltaTime:0.000}");
                _lastTickLog = Time.fixedTime;
            }

            var shipType = __instance.GetType();

            var nviewField = AccessTools.Field(shipType, "m_nview");
            var nview = nviewField?.GetValue(__instance);
            if (nview == null)
                return;

            var isValid = AccessTools.Method(nview.GetType(), "IsValid");
            if (isValid != null && !(bool)isValid.Invoke(nview, null))
                return;

            if (AccessTools.Field(shipType, "m_body")?.GetValue(__instance) is not Rigidbody body)
                return;

            if (body == null || float.IsNaN(body.mass) || body.mass <= 0f)
                return;

            var lastDepth = AccessTools.Field(shipType, "m_lastDepth");
            if (lastDepth != null && (float)lastDepth.GetValue(__instance) <= -9000f)
                return;

            long controller = Njord_ShipControlTracker.GetControllerForShip(__instance);
            long localPID = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerID() : 0;
            bool playerIsControlling = controller != 0 && localPID != 0 && controller == localPID;

            Njord_ShipControlTracker.UpdateController(controller, fixedDeltaTime);

            // ZDO ownership safety net: if local player is the controller, ensure we own the ship ZDO
            if (playerIsControlling && nview is ZNetView shipNview && shipNview.IsValid() && !shipNview.IsOwner())
            {
                shipNview.ClaimOwnership();
                if (logThisTick)
                    NjordDebug.Debug("[SeaDog] ZDO ownership reclaimed for locally controlled ship.");
            }

            // ─────────────────────────────────────────────────────────────
            // 1. NJORD WIND DYNAMIC LOGIC (Reads vanilla wind data first)
            // ─────────────────────────────────────────────────────────────
            float naturalAngle = 0f;
            float targetAngle = 0f;
            float windThrottle = 1f;
            float newAngle = 0f;
            float vanillaFactor = 1f;

            if (__instance is Ship njordShip)
            {
                var cfg = NjordRuntimeConfig.Instance;
                float currentWindAngle = Njord_ShipControlTracker.GetShipWindAngle(njordShip);

                if (cfg.Wind_SystemEnable)
                {
                    naturalAngle = Mathf.DeltaAngle(0f, njordShip.GetWindAngle());
                    targetAngle = naturalAngle;

                    if (cfg.Wind_AlwaysFull)
                    {
                        targetAngle = 0f;
                    }
                    else
                    {
                        float absAngle = Mathf.Abs(naturalAngle);
                        bool inDeadZone = absAngle > 130f;

                        bool wasInDeadZone = Njord_ShipControlTracker.GetShipWasInDeadZone(njordShip, inDeadZone);
                        float graceTimer = Njord_ShipControlTracker.GetShipGraceTimer(njordShip);

                        if (inDeadZone != wasInDeadZone)
                        {
                            graceTimer = 0f;
                            Njord_ShipControlTracker.SetShipWasInDeadZone(njordShip, inDeadZone);
                        }
                        else
                        {
                            graceTimer += fixedDeltaTime;
                        }
                        Njord_ShipControlTracker.SetShipGraceTimer(njordShip, graceTimer);

                        float idealTarget = naturalAngle;

                        if (inDeadZone && cfg.Wind_NoDeadZone)
                        {
                            var rudderProp = AccessTools.Field(shipType, "m_rudder") ?? AccessTools.Field(shipType, "m_rudderValue");
                            float rudder = rudderProp != null ? (float)rudderProp.GetValue(__instance) : 0f;

                            float escapeAngle = 115f;
                            if (rudder > 0.05f) idealTarget = -escapeAngle;
                            else if (rudder < -0.05f) idealTarget = escapeAngle;
                            else idealTarget = naturalAngle > 0 ? escapeAngle : -escapeAngle;
                        }
                        else if (!inDeadZone && cfg.Wind_BlendToFull)
                        {
                            idealTarget = 0f;
                        }

                        if (graceTimer < cfg.Wind_GracePeriodDelay)
                        {
                            targetAngle = naturalAngle;
                        }
                        else
                        {
                            targetAngle = idealTarget;
                        }
                    }

                    // Rotate smoothly using DeltaAngle to prevent spinning
                    newAngle = Mathf.MoveTowardsAngle(currentWindAngle, targetAngle, cfg.Wind_BlendRate * fixedDeltaTime);
                    Njord_ShipControlTracker.SetShipWindAngle(njordShip, newAngle);
                    
                    Njord_Telemetry.WindUIBlend = newAngle; // Reuse this for telemetry

                    // Throttle forward multiplier
                    float absNewAngle = Mathf.Abs(newAngle);
                    if (absNewAngle > 130f)
                    {
                        windThrottle = 0f;
                    }
                    else if (absNewAngle > 90f)
                    {
                        windThrottle = Mathf.Lerp(0.75f, 0f, (absNewAngle - 90f) / 40f);
                    }
                    else
                    {
                        windThrottle = Mathf.Lerp(1f, 0.75f, absNewAngle / 90f);
                    }
                }
                else
                {
                    // System OFF: Read vanilla wind influence BEFORE we zero it out!
                    vanillaFactor = njordShip.GetWindAngleFactor();
                }
            }

            // ─────────────────────────────────────────────────────────────
            // 2. VANILLA SAIL FORCE NULLIFICATION
            // ─────────────────────────────────────────────────────────────
            AccessTools.Field(shipType, "m_sailForceFactor")?.SetValue(__instance, 0f);
            AccessTools.Field(shipType, "m_sailForceOffset")?.SetValue(__instance, 0f);
            AccessTools.Field(shipType, "m_backwardForce")?.SetValue(__instance, 0f);
            AccessTools.Field(shipType, "m_sailForce")?.SetValue(__instance, Vector3.zero);

            // ─────────────────────────────────────────────────────────────
            // 3. BASE SPEED & ACCELERATION CALCULATION
            // ─────────────────────────────────────────────────────────────
            var getSpeed = AccessTools.Method(shipType, "GetSpeedSetting");
            string speedStr = getSpeed?.Invoke(__instance, null)?.ToString() ?? "Stop";

            NjordSailState state = speedStr switch
            {
                "Back" => NjordSailState.Backward,
                "Half" => NjordSailState.Half,
                "Full" => NjordSailState.Full,
                "Slow" => NjordSailState.Forward,
                "Stop" => NjordSailState.Forward,
                _      => NjordSailState.Forward
            };

            string shipName = NjordBoatController.GetShipPrefabName(__instance);

            float baseline = NjordBoatController.GetBaseline(state, shipName);
            if (speedStr == "Stop")
                baseline = 0f;

            baseline = Safe(baseline);

            float accel = NjordBoatController.ApplyAcceleration(baseline, fixedDeltaTime);
            accel = Safe(accel);

            float mult = NjordBoatController.GetSailMult(state);
            mult = Safe(mult);

            // Apply wind throttle only to Half and Full sails. Paddling ("Slow") ignores wind.
            if (speedStr == "Half" || speedStr == "Full")
            {
                var cfg = NjordRuntimeConfig.Instance;
                if (cfg.Wind_SystemEnable)
                    mult *= windThrottle;
                else
                    mult *= vanillaFactor;
            }

            float forwardForce = Safe(accel * mult * 0.85f);
            float reverseForce = Safe(NjordBoatController.GetReverseForce(fixedDeltaTime));

            const float maxForce = 2000f;
            forwardForce = Mathf.Clamp(forwardForce, 0f, maxForce);
            reverseForce = Mathf.Clamp(reverseForce, 0f, maxForce);

            if (__instance is Ship shipForLog)
            {
                var cfgLog = NjordRuntimeConfig.Instance;
                if (cfgLog.Debug_Enable && cfgLog.Debug_PhysicsWind)
                {
                    if (!_lastDebugLog.TryGetValue(shipForLog, out float lastLogTime) || Time.time - lastLogTime > 1f)
                    {
                        _lastDebugLog[shipForLog] = Time.time;
                        string sysState = cfgLog.Wind_SystemEnable ? "ON " : "OFF";
                        NjordDebug.Info($"[Physics] {shipName} | mode={speedStr} | baseline={baseline:F1} | accel={accel:F1} | mult={mult:F2} | fwForce={forwardForce:F1}");
                        if (cfgLog.Wind_SystemEnable)
                        {
                            NjordDebug.Info($"[Wind] Sys:{sysState} | AlwaysFull:{cfgLog.Wind_AlwaysFull} | NatAngle:{naturalAngle:F1}° | TgtAngle:{targetAngle:F1}° | CurAngle:{newAngle:F1}° | Throttle:{windThrottle:F2}");
                        }
                    }
                }
            }

            var transformProp = AccessTools.Property(shipType, "transform");
            Transform tf = transformProp?.GetValue(__instance) as Transform;
            if (tf == null)
                return;

            // ─────────────────────────────────────────────────────────────
            // FIX: Propulsion must be server-authoritative
            // Only the controlling player applies propulsion
            // ─────────────────────────────────────────────────────────────
            if (playerIsControlling)
            {
                Vector3 propulsion = state switch
                {
                    NjordSailState.Backward => -tf.forward * reverseForce,
                    NjordSailState.Forward or NjordSailState.Half or NjordSailState.Full => tf.forward * forwardForce,
                    _ => Vector3.zero
                };

                if (propulsion.sqrMagnitude > 0.0001f)
                    body.AddForce(propulsion * body.mass * fixedDeltaTime, ForceMode.Impulse);
            }

            // ─────────────────────────────────────────────────────────────
            // HARD SPEED CAP
            // ─────────────────────────────────────────────────────────────
            if (__instance is Ship shipInstance)
            {
                float maxSpeed = NjordShipSpeed.GetMaxSpeedForShip(shipInstance);
                if (maxSpeed > 0f)
                {
                    Vector3 vel = body.linearVelocity;
                    float speed = vel.magnitude;

                    if (speed > maxSpeed && speed > 0.0001f)
                    {
                        Vector3 clamped = vel.normalized * maxSpeed;
                        body.linearVelocity = clamped;

                        if (debug && logThisTick)
                            NjordDebug.Debug($"[SeaDog][Limiter] {shipInstance.name} {speed:0.00} → {maxSpeed:0.00}");
                    }
                }
            }

            // ─────────────────────────────────────────────────────────────
            // VFX (Runs on all clients to sync trails, crashproofed)
            // ─────────────────────────────────────────────────────────────
            if (__instance is Ship vfxShip)
            {
                try
                {
                    NjordSeaDogEngineVFXTriggers.Process(
                        vfxShip,
                        state,
                        speedStr,
                        controller,
                        Time.time,
                        tf,
                        debug,
                        NjordRuntimeConfig.Instance
                    );
                }
                catch (System.Exception ex)
                {
                    NjordDebug.Error($"[VFX] Exception in NjordSeaDogEngineVFXTriggers.Process: {ex}");
                }
            }

            if (!playerIsControlling || __instance is not Ship ship)
                return;

            if (debug && logThisTick)
                NjordDebug.Debug($"[SeaDog] Controlled ship tick: speedState={speedStr}, vel={ship.GetSpeed():0.0}");

            // ─────────────────────────────────────────────────────────────
            // TELEMETRY
            // ─────────────────────────────────────────────────────────────
            _telemetryTimer += fixedDeltaTime;
            if (_telemetryTimer >= TELEMETRY_INTERVAL)
            {
                _telemetryTimer = 0f;

                Vector3 pos = ship.transform.position;
                WaterVolume vol = null;
                float waterLevel = Floating.GetWaterLevel(pos, ref vol);
                float depth = pos.y - waterLevel - ship.m_waterLevelOffset;
                bool floating = depth <= ship.m_disableLevel;

                // HP
                var wt = ship.GetComponent<WearNTear>();
                if (wt != null)
                {
                    var wntType = typeof(WearNTear);
                    var nviewFieldWnt = AccessTools.Field(wntType, "m_nview");
                    var wntNview = nviewFieldWnt?.GetValue(wt) as ZNetView;

                    if (wntNview != null && wntNview.IsValid())
                    {
                        float maxHp = Mathf.Max(1f, Safe(wt.m_health));
                        float currHp = wntNview.GetZDO().GetFloat(ZDOVars.s_health, maxHp);

                        currHp = Mathf.Max(0f, Safe(currHp));
                        Njord_Telemetry.SetHP(currHp, maxHp);
                    }
                    else
                    {
                        Njord_Telemetry.SetHP(0f, 1f);
                    }
                }
                else
                {
                    Njord_Telemetry.SetHP(0f, 1f);
                }

                float currNjordSpeed   = Safe(ship.GetSpeed());
                float currVanillaSpeed = Safe(baseline);

                Njord_Telemetry.UpdateBasic(
                    ship,
                    waterLevel,
                    depth,
                    floating,
                    Njord_ShipControlTracker.ReadyTimer,
                    Njord_ShipControlTracker.SteeringGateReady
                );

                // Telemetry updated inline during physics

                Njord_Telemetry.UpdateSpeed(
                    _prevNjordSpeed,
                    currNjordSpeed,
                    _prevVanillaSpeed,
                    currVanillaSpeed
                );

                _prevNjordSpeed   = currNjordSpeed;
                _prevVanillaSpeed = currVanillaSpeed;
            }

        }
    }
}

