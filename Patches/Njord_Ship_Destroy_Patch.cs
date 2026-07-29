using HarmonyLib;
using UnityEngine;
using Njord;

namespace Njord.Patches
{
    // Primary: called when Unity destroys the Ship GameObject
    [HarmonyPatch(typeof(Ship), "OnDestroy")]
    public static class Njord_Ship_Destroy_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(Ship __instance)
        {
            try
            {
                if (__instance != null)
                    NjordRuneVFX.RemoveEmitterForShip(__instance);
            }
            catch { }
        }
    }
}
