using HarmonyLib;
using UnityEngine;
using Njord.Core;
using Njord;

namespace Njord.Patches
{
    [HarmonyPatch(typeof(Ship), "ApplyControlls")]
    public static class Patch_Ship_ApplyControlls
    {
        // Signature‑agnostic postfix — SAFE on Unity 6000
        [HarmonyPostfix]
        public static void Postfix(Ship __instance)
        {
            if (__instance == null)
                return;

            float dt = Time.fixedDeltaTime;

            var shipType  = __instance.GetType();
            var rudderFld = AccessTools.Field(shipType, "m_rudder")
                           ?? AccessTools.Field(shipType, "m_rudderValue");

            float vanilla = 0f;
            if (rudderFld != null)
                vanilla = (float)rudderFld.GetValue(__instance);

            float mult  = NjordRuntimeConfig.Instance.SteeringMultiplier;
            float njord = vanilla * mult;

            Njord_Telemetry.ReportRudder(vanilla, njord, mult);
        }
    }
}

