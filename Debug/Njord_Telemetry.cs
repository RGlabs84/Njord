using UnityEngine;

namespace Njord.Core
{
    public static class Njord_Telemetry
    {
        // ─────────────────────────────────────────────────────────────
        // Vessel + State
        // ─────────────────────────────────────────────────────────────
        public static string VesselName = "Unknown";

        // The player-given name, or null while the hull is still unnamed.
        public static string VesselGivenName = null;

        // Her refit stars, or an empty string for an unupgraded hull.
        public static string VesselTier = "";

        public static bool   GateReady  = false;
        public static bool   IsFloating = false;

        // ─────────────────────────────────────────────────────────────
        // Waterline
        // ─────────────────────────────────────────────────────────────
        public static float WaterLevel     = 0f;
        public static float BoatY          = 0f;
        public static float Depth          = 0f;
        public static float DisableLevel   = 0f;

        // ─────────────────────────────────────────────────────────────
        // Readiness
        // ─────────────────────────────────────────────────────────────
        public static float ReadinessTimer = 0f;
        public static float ReadinessMax   = 0f;

        // ─────────────────────────────────────────────────────────────
        // HP
        // ─────────────────────────────────────────────────────────────
        public static float HPCurrent = 0f;
        public static float HPMax     = 1f;

        // ─────────────────────────────────────────────────────────────
        // Steering
        // ─────────────────────────────────────────────────────────────
        public static float RudderVanilla         = 0f;
        public static float RudderNjord           = 0f;
        public static float SteeringMultiplier    = 1f;
        public static float SteeringGainPerSecond = 0f;

        private static float _lastRudder     = 0f;
        private static float _lastRudderTime = 0f;

        // ─────────────────────────────────────────────────────────────
        // Speed (core)
        // ─────────────────────────────────────────────────────────────
        public static float SpeedCurrent         = 0f;
        public static float SpeedVanillaBaseline = 0f;
        public static float SpeedGainPerSecond   = 0f;

        private static float _lastSpeed     = 0f;
        private static float _lastSpeedTime = 0f;

        // ─────────────────────────────────────────────────────────────
        // Speed (comparison: Njord vs Mortal Craft)
        // ─────────────────────────────────────────────────────────────
        public static float NjordSpeedPrev   = 0f;
        public static float NjordSpeedCurr   = 0f;
        public static float MortalSpeedPrev  = 0f;
        public static float MortalSpeedCurr  = 0f;

        // ─────────────────────────────────────────────────────────────
        // Wind UI
        // ─────────────────────────────────────────────────────────────
        public static float WindUIBlend = 0f;
        public static Color WindUIColor = Color.white;

        // ─────────────────────────────────────────────────────────────
        // ERROR FLAGS
        // ─────────────────────────────────────────────────────────────
        public static bool HasError       = false;
        public static bool DepthError     = false;
        public static bool WaterError     = false;
        public static bool SpeedError     = false;
        public static bool RudderError    = false;

        public static void ClearErrors()
        {
            HasError = DepthError = WaterError = SpeedError = RudderError = false;
        }

        // ─────────────────────────────────────────────────────────────
        // BASIC UPDATE (SeaDog → Telemetry)
        // ─────────────────────────────────────────────────────────────
        public static void UpdateBasic(
            Ship ship,
            float waterLevel,
            float depth,
            bool floating,
            float readinessTimer,
            bool gateReady)
        {
            if (!ship)
                return;

            VesselName      = ship.name.Replace("(Clone)", "").Trim();
            VesselGivenName = NjordShipName.Get(ship);
            VesselTier      = NjordShipTier.Stars(ship);
            GateReady       = gateReady;
            IsFloating      = floating;

            ClearErrors();

            // Water
            if (float.IsNaN(waterLevel) || float.IsInfinity(waterLevel))
            {
                WaterError = true;
                HasError   = true;
                waterLevel = ship.transform.position.y;
            }

            WaterLevel = waterLevel;
            BoatY      = ship.transform.position.y;

            // Depth
            if (float.IsNaN(depth) || float.IsInfinity(depth))
            {
                DepthError = true;
                HasError   = true;
                depth      = 0f;
            }

            Depth        = depth;
            DisableLevel = ship.m_disableLevel;

            ReadinessTimer = readinessTimer;
            ReadinessMax   = Njord_ShipControlTracker.READY_DELAY;

            // Speed gain-per-second (SpeedCurrent is authoritative from UpdateSpeed)
            float now = Time.time;

            if (_lastSpeedTime > 0f)
            {
                float dt = now - _lastSpeedTime;
                if (dt > 0f)
                    SpeedGainPerSecond = (SpeedCurrent - _lastSpeed) / dt;
            }

            _lastSpeed     = SpeedCurrent;
            _lastSpeedTime = now;
        }

        // ─────────────────────────────────────────────────────────────
        // HP UPDATE (SeaDog → Telemetry)
        // ─────────────────────────────────────────────────────────────
        public static void SetHP(float hp, float maxHp)
        {
            HPCurrent = Mathf.Max(0f, hp);
            HPMax     = Mathf.Max(1f, maxHp);
        }

        // ─────────────────────────────────────────────────────────────
        // RUDDER UPDATE
        // ─────────────────────────────────────────────────────────────
        public static void ReportRudder(float vanilla, float njord, float mult)
        {
            if (float.IsNaN(njord))
            {
                RudderError = true;
                HasError    = true;
                njord       = 0f;
            }

            RudderVanilla      = vanilla;
            RudderNjord        = njord;
            SteeringMultiplier = mult;

            float now = Time.time;

            if (_lastRudderTime > 0f)
            {
                float dt = now - _lastRudderTime;
                if (dt > 0f)
                    SteeringGainPerSecond = (njord - _lastRudder) / dt;
            }

            _lastRudder     = njord;
            _lastRudderTime = now;
        }

        // ─────────────────────────────────────────────────────────────
        // WIND UI UPDATE
        // ─────────────────────────────────────────────────────────────
        public static void SetWindUI(float blend, Color color)
        {
            WindUIBlend = Mathf.Clamp01(blend);
            WindUIColor = color;
        }

        // ─────────────────────────────────────────────────────────────
        // VANILLA SPEED BASELINE (optional)
        // ─────────────────────────────────────────────────────────────
        public static void SetVanillaSpeedBaseline(float baseline)
        {
            SpeedVanillaBaseline = baseline;
        }

        // ─────────────────────────────────────────────────────────────
        // SPEED UPDATE (SeaDog → Telemetry)
        // ─────────────────────────────────────────────────────────────
        public static void UpdateSpeed(
            float prevNjord,
            float currNjord,
            float prevMortal,
            float currMortal)
        {
            if (float.IsNaN(currNjord))
            {
                SpeedError = true;
                HasError   = true;
                currNjord  = 0f;
            }

            NjordSpeedPrev  = prevNjord;
            NjordSpeedCurr  = currNjord;
            MortalSpeedPrev = prevMortal;
            MortalSpeedCurr = currMortal;

            // SeaDogEngine is authoritative
            SpeedCurrent         = currNjord;
            SpeedVanillaBaseline = currMortal;

            float now = Time.time;

            if (_lastSpeedTime > 0f)
            {
                float dt = now - _lastSpeedTime;
                if (dt > 0f)
                    SpeedGainPerSecond = (currNjord - _lastSpeed) / dt;
            }

            _lastSpeed     = currNjord;
            _lastSpeedTime = now;
        }
    }
}
