using System.Collections.Generic;
using UnityEngine;
using Njord.Core;

namespace Njord
{
    public static class Njord_ShipControlTracker
    {
        // ─────────────────────────────────────────────────────────────
        // PUBLIC STATE
        // ─────────────────────────────────────────────────────────────

        public static long CurrentController { get; private set; } = 0;

        // The readout's gate. It used to be a flag written only by control events and by a ship's physics tick, so a helm binding
        // that never got its release left the panel on until some other ship happened to tick. The commonest such binding is the
        // one on a boat that has been destroyed: vanilla's Player.StopDoodadControl calls ShipControlls.OnUseStop only while the
        // controller IsValid(), a destroyed one is not, so the release patch never ran, and with no ship left to tick nothing
        // recomputed the flag (the player dying or logging out left it the same way). Now the HUD asks each frame and the answer
        // is recomputed at most once a frame: one small dictionary, and ships that have left the scene are pruned on the way.
        private static bool _showHud;
        private static int _showHudFrame = -1;

        public static bool ShouldShowHud
        {
            get
            {
                if (_showHudFrame != Time.frameCount)
                    RecalculateHudState();
                return _showHud;
            }
        }

        public static float ReadyTimer { get; private set; } = 0f;
        public const float READY_DELAY = 0.35f;

        public static bool SteeringGateReady { get; private set; } = false;

        // ─────────────────────────────────────────────────────────────
        // INTERNAL CONTROL MAP
        // ─────────────────────────────────────────────────────────────

        private static Dictionary<ZDOID, long> _controlMap;
        private static Dictionary<ZDOID, long> ControlMap
        {
            get
            {
                _controlMap ??= new Dictionary<ZDOID, long>();
                return _controlMap;
            }
        }

        // Njord Wind Angle Tracking (Local, deterministic)
        private static Dictionary<ZDOID, float> _windAngleMap;
        private static Dictionary<ZDOID, float> WindAngleMap
        {
            get
            {
                _windAngleMap ??= new Dictionary<ZDOID, float>();
                return _windAngleMap;
            }
        }

        // Grace Period Timer Tracking
        private static Dictionary<ZDOID, float> _windGraceTimerMap;
        private static Dictionary<ZDOID, float> WindGraceTimerMap
        {
            get
            {
                _windGraceTimerMap ??= new Dictionary<ZDOID, float>();
                return _windGraceTimerMap;
            }
        }

        // Track Previous Zone State
        private static Dictionary<ZDOID, bool> _wasInDeadZoneMap;
        private static Dictionary<ZDOID, bool> WasInDeadZoneMap
        {
            get
            {
                _wasInDeadZoneMap ??= new Dictionary<ZDOID, bool>();
                return _wasInDeadZoneMap;
            }
        }

        public static bool GetShipWasInDeadZone(Ship ship, bool defaultValue)
        {
            if (ship == null) return defaultValue;
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return defaultValue;
            ZDOID id = nview.GetZDO().m_uid;
            
            if (WasInDeadZoneMap.TryGetValue(id, out bool val))
                return val;
            return defaultValue;
        }

        public static void SetShipWasInDeadZone(Ship ship, bool val)
        {
            if (ship == null) return;
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return;
            ZDOID id = nview.GetZDO().m_uid;
            WasInDeadZoneMap[id] = val;
        }

        public static float GetShipGraceTimer(Ship ship)
        {
            if (ship == null) return 0f;
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return 0f;
            ZDOID id = nview.GetZDO().m_uid;
            
            if (WindGraceTimerMap.TryGetValue(id, out float timer))
                return timer;
            return 0f;
        }

        public static void SetShipGraceTimer(Ship ship, float timer)
        {
            if (ship == null) return;
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return;
            ZDOID id = nview.GetZDO().m_uid;
            WindGraceTimerMap[id] = timer;
        }

        public static float GetShipWindAngle(Ship ship)
        {
            if (ship == null) return 0f;
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return 0f;
            ZDOID id = nview.GetZDO().m_uid;
            if (WindAngleMap.TryGetValue(id, out float angle))
                return angle;
            
            float natural = Mathf.DeltaAngle(0f, ship.GetWindAngle());
            WindAngleMap[id] = natural;
            return natural;
        }

        public static void SetShipWindAngle(Ship ship, float angle)
        {
            if (ship == null) return;
            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return;
            ZDOID id = nview.GetZDO().m_uid;
            WindAngleMap[id] = angle;
        }

        // Bindings whose ship has left the scene, collected while walking ControlMap and
        // swept afterwards so we never mutate the dictionary mid-enumeration.
        private static readonly List<ZDOID> _staleShipIds = new List<ZDOID>();

        /// <summary>
        /// The helm binding now outlives the rudder grab, so a ship that sinks or unloads
        /// while we hold it would otherwise pin its entry — and the HUD — forever. Drop
        /// bindings whose ship is no longer in the scene.
        /// </summary>
        private static void PruneVanishedShips()
        {
            if (ZNetScene.instance == null || ControlMap.Count == 0)
                return;

            foreach (var kvp in ControlMap)
            {
                if (ZNetScene.instance.FindInstance(kvp.Key) == null)
                    _staleShipIds.Add(kvp.Key);
            }

            foreach (ZDOID id in _staleShipIds)
            {
                ControlMap.Remove(id);
                WindAngleMap.Remove(id);
                WindGraceTimerMap.Remove(id);
                WasInDeadZoneMap.Remove(id);

                if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                    NjordDebug.Debug($"[Tracker] Pruned binding for vanished ship {id}.");
            }

            _staleShipIds.Clear();
        }

        // Rate-limit noisy per-tick debug logs
        private static float _lastLookupLogTime = -10f;
        private const float LOOKUP_LOG_INTERVAL = 2f;

        // ─────────────────────────────────────────────────────────────
        // LOOKUP
        // ─────────────────────────────────────────────────────────────

        public static long GetControllerForShip(object shipObj)
        {
            if (shipObj == null)
                return 0;

            if (shipObj is not Ship ship)
                return 0;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return 0;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return 0;

            ZDOID id = zdo.m_uid;

            if (ControlMap.TryGetValue(id, out long controller))
            {
                if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value && Time.time - _lastLookupLogTime >= LOOKUP_LOG_INTERVAL)
                {
                    NjordDebug.Debug($"[Tracker] Lookup: {ship.name} ({id}) → controller={controller}");
                    _lastLookupLogTime = Time.time;
                }
                return controller;
            }

            if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value && Time.time - _lastLookupLogTime >= LOOKUP_LOG_INTERVAL)
            {
                NjordDebug.Debug($"[Tracker] Lookup: {ship.name} ({id}) → no entry");
                _lastLookupLogTime = Time.time;
            }

            return 0;
        }

        // ─────────────────────────────────────────────────────────────
        // HUD GATE
        // ─────────────────────────────────────────────────────────────

        private static bool LocalPlayerHasControl()
        {
            if (Player.m_localPlayer == null)
                return false;

            long pid = Player.m_localPlayer.GetPlayerID();
            if (pid == 0)
                return false;

            PruneVanishedShips();

            foreach (var kvp in ControlMap)
            {
                if (kvp.Value == pid)
                {
                    if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                        NjordDebug.Debug($"[Tracker] LocalPlayerHasControl → TRUE (ship {kvp.Key})");

                    return true;
                }
            }

            if (CurrentController == pid)
                CurrentController = 0;

            if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                NjordDebug.Debug("[Tracker] LocalPlayerHasControl → FALSE");

            return false;
        }

        private static void RecalculateHudState()
        {
            bool hasPlayer  = Player.m_localPlayer != null;
            bool hasControl = LocalPlayerHasControl();
            bool hudEnabled = Plugin.HudEnabledByUser.Value;

            bool newState = hasPlayer && hasControl && hudEnabled;

            if (_showHud != newState && NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
            {
                NjordDebug.Debug($"[Tracker] HUD state changed → {newState}  (hasPlayer={hasPlayer}, hasControl={hasControl}, hudEnabled={hudEnabled})");
            }

            _showHud = newState;
            _showHudFrame = Time.frameCount;
        }

        // ─────────────────────────────────────────────────────────────
        // CONTROL EVENTS (AuthorityEngine → Tracker)
        // ─────────────────────────────────────────────────────────────

        public static void SetControl(Ship ship, long playerID)
        {
            if (ship == null)
                return;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return;

            ZDOID id = zdo.m_uid;

            ControlMap[id] = playerID;
            CurrentController = playerID;

            Njord_Telemetry.ClearErrors();

            if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                NjordDebug.Debug($"[Tracker] SetControl: ship={ship.name} ({id}) → player={playerID}");

            RecalculateHudState();
        }

        public static void ClearControl(Ship ship)
        {
            if (ship == null)
                return;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return;

            ZDOID id = zdo.m_uid;

            ControlMap.Remove(id);
            WindAngleMap.Remove(id);

            long localPID = Player.m_localPlayer?.GetPlayerID() ?? 0;

            if (localPID == CurrentController)
            {
                if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                    NjordDebug.Debug($"[Tracker] ClearControl: local player lost control of {ship.name} ({id})");

                CurrentController = 0;
            }
            else
            {
                if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                    NjordDebug.Debug($"[Tracker] ClearControl: removed entry for {ship.name} ({id}), local player unaffected");
            }

            RecalculateHudState();
        }

        // ─────────────────────────────────────────────────────────────
        // READINESS GATE (AuthoritySyncAll → Tracker)
        // ─────────────────────────────────────────────────────────────

        public static void UpdateController(long controller, float dt)
        {
            if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value && Time.time - _lastLookupLogTime >= LOOKUP_LOG_INTERVAL)
                NjordDebug.Debug($"[AuthoritySync] UpdateController: controller={controller}, dt={dt:F4}");

            // Only update CurrentController for the local player or when clearing
            long localPID = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerID() : 0;
            if (controller == 0 || (localPID != 0 && controller == localPID))
                CurrentController = controller;

            if (controller != 0)
            {
                ReadyTimer += dt;
                if (ReadyTimer >= READY_DELAY)
                    SteeringGateReady = true;
            }
            else
            {
                ReadyTimer = 0f;
                SteeringGateReady = false;
            }

            RecalculateHudState();
        }
    }
}
