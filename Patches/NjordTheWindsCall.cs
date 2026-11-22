using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Njord.Core;

namespace Njord.Patches
{
    [HarmonyPatch(typeof(Hud), "UpdateShipHud")]
    public static class NjordTheWindsCall
    {
        [HarmonyPostfix]
        public static void Postfix(Hud __instance, Player player, float dt)
        {
            if (__instance == null || player == null) return;
            
            Ship ship = player.GetControlledShip();
            if (ship == null) return;

            var cfg = NjordRuntimeConfig.Instance;
            if (cfg == null || !cfg.Wind_SystemEnable) return;

            float currentNjordAngle = Njord_ShipControlTracker.GetShipWindAngle(ship);
            
            // Override vanilla UI rotation
            // Rotate the wind arrow (IconRoot), NOT the outer dial (IndicatorRoot)
            var iconRootField = AccessTools.Field(typeof(Hud), "m_shipWindIconRoot");
            if (iconRootField != null)
            {
                var iconRoot = iconRootField.GetValue(__instance) as RectTransform;
                if (iconRoot != null)
                {
                    iconRoot.localRotation = Quaternion.Euler(0f, 0f, currentNjordAngle);
                }
            }

            Image windIcon = __instance.m_shipWindIcon;
            if (windIcon == null) return;

            float naturalAngle = Mathf.DeltaAngle(0f, ship.GetWindAngle());

            // Re-calculate target angle just for the UI so we know if it's adjusting
            float targetAngle = naturalAngle;
            float absNatural = Mathf.Abs(naturalAngle);
            bool isDeadZone = absNatural > 130f;

            if (cfg.Wind_AlwaysFull)
            {
                targetAngle = 0f;
            }
            else
            {
                float idealTarget = naturalAngle;

                if (isDeadZone && cfg.Wind_NoDeadZone)
                {
                    var rudderProp = AccessTools.Field(typeof(Ship), "m_rudder") ?? AccessTools.Field(typeof(Ship), "m_rudderValue");
                    float rudder = rudderProp != null ? (float)rudderProp.GetValue(ship) : 0f;
                    
                    float escapeAngle = 115f;
                    if (rudder > 0.05f) idealTarget = -escapeAngle;
                    else if (rudder < -0.05f) idealTarget = escapeAngle;
                    else idealTarget = naturalAngle > 0 ? escapeAngle : -escapeAngle;
                }
                else if (!isDeadZone && cfg.Wind_BlendToFull)
                {
                    idealTarget = 0f;
                }

                float graceTimer = Njord_ShipControlTracker.GetShipGraceTimer(ship);
                if (graceTimer < cfg.Wind_GracePeriodDelay)
                {
                    targetAngle = naturalAngle;
                }
                else
                {
                    targetAngle = idealTarget;
                }
            }

            float absCurrent = Mathf.Abs(currentNjordAngle);
            Color targetColor = Color.white;
            
            // Adjusting state - Compare current to TARGET, not natural!
            bool isAdjusting = Mathf.Abs(Mathf.DeltaAngle(currentNjordAngle, targetAngle)) > 2f;

            if (isAdjusting && (cfg.Wind_AlwaysFull || cfg.Wind_NoDeadZone || cfg.Wind_BlendToFull))
            {
                float pulse = (Mathf.Sin(Time.time * 6f) + 1f) / 2f;
                if (isDeadZone)
                {
                    // Flashing Red to warn player they are naturally in the dead zone
                    targetColor = Color.Lerp(new Color(1f, 0.4f, 0.4f, 1f), new Color(1f, 0.1f, 0.1f, 1f), pulse);
                }
                else
                {
                    // Flashing Blue for normal blending
                    targetColor = Color.Lerp(new Color(0.4f, 0.7f, 1f, 1f), new Color(0.1f, 0.3f, 1f, 1f), pulse);
                }
            }
            else if (isDeadZone)
            {
                // Solid Red if naturally in dead zone but not adjusting
                targetColor = new Color(1f, 0.2f, 0.2f, 1f);
            }
            else
            {
                // Active Wind Zone (White -> Blue -> Green)
                if (absCurrent <= 45f)
                {
                    // 0 to 45: Solid Green
                    targetColor = Color.green;
                }
                else if (absCurrent <= 90f)
                {
                    // 45 to 90: Blue to Green
                    float t = (absCurrent - 45f) / 45f; // 0 at 45, 1 at 90
                    targetColor = Color.Lerp(new Color(0.3f, 0.6f, 1f, 1f), Color.green, 1f - t);
                }
                else
                {
                    // 90 to 130: White to Blue
                    float t = (absCurrent - 90f) / 40f; // 0 at 90, 1 at 130
                    targetColor = Color.Lerp(Color.white, new Color(0.3f, 0.6f, 1f, 1f), 1f - t);
                }
            }

            windIcon.color = targetColor;
        }
    }
}

