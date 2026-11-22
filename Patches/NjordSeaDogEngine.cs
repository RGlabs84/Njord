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

        // How long the controlling player must be off the boat before Njord hands the helm
        // back. Riding out a frame or two of trigger flicker keeps a wave-jostled deck from
        // dropping the helm mid-voyage.
        private const float OFF_BOAT_RELEASE_DELAY = 0.5f;
        private static readonly Dictionary<Ship, float> _offBoatTimers = new Dictionary<Ship, float>();

        // Backstop only. The hull's physics normally reach the helmsman because the machine
        // that was simulating it hands them over on hearing the server's broadcast (see
        // NjordAuthorityEngine.HandOffHullIfOwner) - a claim written from THIS side while
        // that machine still simulates is undone by its next packet, and the two sides trade
        // the hull back and forth, each swap a hard snap of the deck, until timing luck ends
        // it. So this side only claims after it has lacked the hull for a full second, long
        // past any hand-off that is going to arrive: by then nobody is writing to it and the
        // claim is uncontested. Shortening this does not speed up a hand-off; it starts a fight.
        private const float RECLAIM_GRACE_DELAY = 1.0f;
        private static readonly Dictionary<Ship, float> _reclaimGraceTimers = new Dictionary<Ship, float>();

        // A machine that simulates a hull with people aboard and no record of who steers it
        // (a late joiner, most likely) asks the server rather than contesting the helmsman
        // unknowingly. One small RPC per hull at this interval, only while in that state.
        private const float STATE_QUERY_INTERVAL = 2f;
        private static readonly Dictionary<Ship, float> _stateQueryTimers = new Dictionary<Ship, float>();

        // Transition-only ownership/control trace (Debug_AuthControl). Logged on change, never
        // per tick, so it can stay on during a long session without flooding the log or
        // perturbing timing in the very path it is observing.
        private static readonly Dictionary<Ship, bool> _traceLastControlling = new Dictionary<Ship, bool>();
        private static readonly Dictionary<Ship, bool> _traceLastOwner = new Dictionary<Ship, bool>();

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

            // Whether this machine simulates the hull. Everything that pushes the hull is
            // gated on it, as vanilla's own CustomFixedUpdate is: a force applied to a hull
            // another machine simulates only fights the sync that will overwrite it.
            bool ownsHull = nview is ZNetView ownerNview && ownerNview.IsValid() && ownerNview.IsOwner();

            if (__instance is Ship traceShip)
            {
                _traceLastControlling.TryGetValue(traceShip, out bool wasControlling);
                if (playerIsControlling != wasControlling)
                {
                    NjordDebug.Auth($"[SeaDog] {traceShip.name} controlling {wasControlling} -> {playerIsControlling} (controller={controller}, localPID={localPID}, t={Time.fixedTime:0.00})");
                    _traceLastControlling[traceShip] = playerIsControlling;
                }

                _traceLastOwner.TryGetValue(traceShip, out bool wasOwner);
                if (ownsHull != wasOwner)
                {
                    NjordDebug.Auth($"[SeaDog] {traceShip.name} IsOwner {wasOwner} -> {ownsHull} (t={Time.fixedTime:0.00})");
                    _traceLastOwner[traceShip] = ownsHull;
                }
            }

            // ─────────────────────────────────────────────────────────────
            // HELM LIFETIME
            // Njord holds the helm binding after the rudder is dropped so the ship keeps
            // her way, exactly as vanilla does. This is where we give it back: once the
            // helmsman is genuinely off the boat, release and let her coast to a stop.
            // ─────────────────────────────────────────────────────────────
            bool localAboard = false;

            if (playerIsControlling && __instance is Ship helmShip)
            {
                localAboard = helmShip.IsPlayerInBoat(Player.m_localPlayer);

                if (localAboard)
                {
                    _offBoatTimers.Remove(helmShip);
                }
                else
                {
                    _offBoatTimers.TryGetValue(helmShip, out float offBoat);
                    offBoat += fixedDeltaTime;

                    if (offBoat >= OFF_BOAT_RELEASE_DELAY)
                    {
                        _offBoatTimers.Remove(helmShip);
                        NjordAuthorityEngine.ReleaseHelm(helmShip, localPID);
                        return;
                    }

                    _offBoatTimers[helmShip] = offBoat;
                }
            }

            Njord_ShipControlTracker.UpdateController(controller, fixedDeltaTime);

            // ─────────────────────────────────────────────────────────────
            // HULL HAND-OFF (the side that simulates the hull)
            // If someone on another machine holds the helm of a hull this machine simulates,
            // give it to them - the way vanilla's Ship.UpdateOwner gives a hull to the crew
            // when its owner steps off. The broadcast handler does this the moment it hears
            // of the helmsman; this catches a helmsman whose player object loaded here later.
            // ─────────────────────────────────────────────────────────────
            bool isServer = ZNet.instance != null && ZNet.instance.IsServer();

            if (ownsHull && controller != 0 && !playerIsControlling && __instance is Ship handoffShip)
            {
                if (NjordAuthorityEngine.HandOffHullIfOwner(handoffShip, controller))
                    ownsHull = false;
            }

            // Simulating a hull with people aboard and no idea who steers it: ask, so that if
            // there is a helmsman we hand over instead of contesting them without knowing.
            if (ownsHull && controller == 0 && !isServer && __instance is Ship askShip)
            {
                if (askShip.HasPlayerOnboard())
                {
                    _stateQueryTimers.TryGetValue(askShip, out float sinceQuery);
                    sinceQuery += fixedDeltaTime;

                    if (sinceQuery >= STATE_QUERY_INTERVAL)
                    {
                        sinceQuery = 0f;
                        NjordAuthorityEngine.Client_RequestAuthorityState(askShip);
                    }

                    _stateQueryTimers[askShip] = sinceQuery;
                }
                else
                {
                    _stateQueryTimers.Remove(askShip);
                }
            }
            else if (__instance is Ship quietShip)
            {
                _stateQueryTimers.Remove(quietShip);
            }

            // ─────────────────────────────────────────────────────────────
            // RECLAIM BACKSTOP (the side that holds the helm)
            // Normally the hull arrives by hand-off within a round-trip. Only after a full
            // RECLAIM_GRACE_DELAY without it - the previous simulator gone, unloaded, or
            // otherwise never going to answer - does the helmsman claim it outright, by
            // which point nobody else is writing to it. Requires being aboard: once we step
            // off, vanilla hands the hull to a remaining passenger, and clawing it back would
            // be a tug-of-war over physics authority during the release window.
            // ─────────────────────────────────────────────────────────────
            bool readyToReclaim = false;

            if (playerIsControlling && localAboard && __instance is Ship graceShip)
            {
                if (ownsHull)
                {
                    _reclaimGraceTimers.Remove(graceShip);
                }
                else
                {
                    _reclaimGraceTimers.TryGetValue(graceShip, out float grace);
                    grace += fixedDeltaTime;
                    _reclaimGraceTimers[graceShip] = grace;
                    readyToReclaim = grace >= RECLAIM_GRACE_DELAY;
                }
            }

            if (playerIsControlling && localAboard && readyToReclaim && !ownsHull && __instance is Ship claimShip && nview is ZNetView shipNview && shipNview.IsValid())
            {
                shipNview.ClaimOwnership();
                _reclaimGraceTimers.Remove(claimShip);
                NjordDebug.Auth($"[SeaDog] {claimShip.name} claimed ZDO ownership outright after {RECLAIM_GRACE_DELAY:0.00}s without a hand-off (t={Time.fixedTime:0.00}).");
                ownsHull = true;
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

            // A refit puts more drive behind the same sail.
            if (__instance is Ship tieredShip)
                accel = Safe(accel * NjordShipTier.AccelFactor(tieredShip));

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
            // PROPULSION
            // Only the helmsman drives the hull, and only once this machine simulates it -
            // the same gate vanilla's CustomFixedUpdate puts on every force it applies. In
            // the round-trip between taking the helm and receiving the hull, thrust would
            // only push a copy that the real simulation overwrites next packet.
            // ─────────────────────────────────────────────────────────────
            if (playerIsControlling && ownsHull)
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

                Vector3 vel = body.linearVelocity;
                float speed = vel.magnitude;

                if (maxSpeed > 0f && speed > maxSpeed && speed > 0.0001f)
                {
                    Vector3 clamped = vel.normalized * maxSpeed;
                    body.linearVelocity = clamped;

                    if (debug && logThisTick)
                        NjordDebug.Debug($"[SeaDog][Limiter] {shipInstance.name} {speed:0.00} → {maxSpeed:0.00}");

                    // Record what the hull actually did, not what it wanted to do. The
                    // clamp is the reason the boat never reaches the pre-clamp figure, so
                    // reporting it would put every record above its own stated ceiling.
                    speed = maxSpeed;
                }

                // Deliberately outside the maxSpeed > 0f gate: a hull with no cap in force
                // is precisely the one whose real top speed nobody has ever measured.
                NjordSpeedSampler.Sample(shipInstance, speed, maxSpeed, fixedDeltaTime);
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

