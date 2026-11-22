using HarmonyLib;
using UnityEngine;
using Njord.Core;

namespace Njord
{
    public static class NjordBoatController
    {
        // ─────────────────────────────────────────────────────────────
        // PREFAB NAME
        // ─────────────────────────────────────────────────────────────
        public static string GetShipPrefabName(object ship)
        {
            if (ship is not Component c)
                return "Unknown";

            return c.gameObject.name.Replace("(Clone)", "").Trim();
        }

        // ─────────────────────────────────────────────────────────────
        // BASELINE FORCE (forward only)
        // ─────────────────────────────────────────────────────────────
        public static float GetBaseline(NjordSailState state, string shipName)
        {
            var cfg = NjordRuntimeConfig.Instance;
            if (cfg == null)
                return 0f;

            // FIX: Baseline is ALWAYS BaseForwardForce for forward states
            return state switch
            {
                NjordSailState.Forward => cfg.BaseForwardForce,
                NjordSailState.Half    => cfg.BaseForwardForce,
                NjordSailState.Full    => cfg.BaseForwardForce,
                _                      => 0f
            };
        }

        // ─────────────────────────────────────────────────────────────
        // ACCELERATION
        // ─────────────────────────────────────────────────────────────
        public static float ApplyAcceleration(float baseline, float dt)
        {
            var cfg = NjordRuntimeConfig.Instance;
            if (cfg == null)
                return 0f;

            float accel = baseline * cfg.AccelerationMultiplier;
            if (float.IsNaN(accel) || float.IsInfinity(accel))
                return 0f;

            return accel;
        }

        // ─────────────────────────────────────────────────────────────
        // SAIL MULTIPLIER
        // ─────────────────────────────────────────────────────────────
        public static float GetSailMult(NjordSailState state)
        {
            var cfg = NjordRuntimeConfig.Instance;
            if (cfg == null)
                return 1f;

            return state switch
            {
                NjordSailState.Forward => cfg.SailForwardForce,
                NjordSailState.Half    => cfg.HalfSailForce,
                NjordSailState.Full    => cfg.FullSailForce,
                _                      => 1f
            };
        }

        // ─────────────────────────────────────────────────────────────
        // REVERSE FORCE
        // ─────────────────────────────────────────────────────────────
        public static float GetReverseForce(float dt)
        {
            var cfg = NjordRuntimeConfig.Instance;
            if (cfg == null)
                return 0f;

            float force = cfg.BaseReverseForce * cfg.ReverseKick;
            if (float.IsNaN(force) || float.IsInfinity(force))
                return 0f;

            return force;
        }
    }
}

