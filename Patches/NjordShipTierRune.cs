using System;
using HarmonyLib;
using Njord.Core;

namespace Njord.Patches
{
    /// <summary>
    /// Binds the refit rune to every hull as she is launched: the tier RPC so any peer can
    /// become her owner later and still service a refit, and the tier's own stats, which
    /// have to be re-applied on every load because only the tier is persisted, never the
    /// numbers it multiplies.
    /// </summary>
    [HarmonyPatch(typeof(Ship), "Start")]
    public static class Njord_Ship_Start_ShipTier
    {
        [HarmonyPostfix]
        public static void Postfix(Ship __instance)
        {
            try
            {
                NjordShipTier.RegisterRpc(__instance);
                NjordTierState.ApplyTo(__instance);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Tier] Could not bind the refit rune to {__instance?.name}: {e.Message}");
            }
        }
    }

    /// <summary>Shows a refitted hull's stars on the helm hover panel, above her name.</summary>
    [HarmonyPatch(typeof(ShipControlls), nameof(ShipControlls.GetHoverText))]
    public static class Njord_ShipControlls_GetHoverText_Tier
    {
        [HarmonyPostfix]
        public static void Postfix(ShipControlls __instance, ref string __result)
        {
            try
            {
                if (__instance == null || Player.m_localPlayer == null || !NjordShipTier.UpgradesEnabled)
                    return;

                Ship ship = __instance.m_ship;
                if (ship == null)
                    return;

                if (!Njord_ShipControlls_Interact_Rename.InUseDistance(__instance, Player.m_localPlayer))
                    return;

                string stars = NjordShipTier.Stars(ship);
                if (stars.Length == 0)
                    return;

                __result = $"<color=#E6CC80>{stars}</color>\n{__result}";
            }
            catch { }
        }
    }
}
