using HarmonyLib;
using UnityEngine;
using Njord.Core;

namespace Njord.Patches
{
    /// <summary>
    /// Every ship registers the rename RPC as she is launched, so any peer can become the
    /// ZDO owner later and still service a rename request.
    /// </summary>
    [HarmonyPatch(typeof(Ship), "Start")]
    public static class Njord_Ship_Start_ShipName
    {
        [HarmonyPostfix]
        public static void Postfix(Ship __instance)
        {
            try
            {
                NjordShipName.RegisterRpc(__instance);
            }
            catch (System.Exception ex)
            {
                NjordDebug.Warn($"[ShipName] Could not bind the naming rune to {__instance?.name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Alt + Use at the helm opens the christening dialog instead of taking the rudder.
    /// Vanilla ShipControlls.Interact ignores its own <c>alt</c> flag, so the slot is free.
    /// </summary>
    [HarmonyPatch(typeof(ShipControlls), nameof(ShipControlls.Interact))]
    public static class Njord_ShipControlls_Interact_Rename
    {
        [HarmonyPrefix]
        public static bool Prefix(ShipControlls __instance, Humanoid character, bool repeat, bool alt, ref bool __result)
        {
            if (!alt || repeat || __instance == null)
                return true;

            Ship ship = __instance.m_ship;
            if (ship == null)
                return true;

            // The rename dialog is local UI, so only the player sitting at this keyboard
            // can open it. Everyone else falls through to vanilla.
            if (character is not Player player || player != Player.m_localPlayer)
                return true;

            if (TextInput.instance == null)
                return true;

            // Same reach and footing rules vanilla enforces before handing over the helm.
            if (player.GetStandingOnShip() != ship || !InUseDistance(__instance, player))
                return true;

            TextInput.instance.RequestText(
                new NjordShipNameReceiver(ship),
                "$hud_rename",
                NjordShipName.MaxLength);

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[ShipName] Christening dialog opened for {ship.name}.");

            __result = false;
            return false;
        }

        internal static bool InUseDistance(ShipControlls controls, Humanoid human)
        {
            if (controls.m_attachPoint == null || human == null)
                return false;

            return Vector3.Distance(human.transform.position, controls.m_attachPoint.position) < controls.m_maxUseRange;
        }
    }

    /// <summary>Shows the vessel's name — and the rename hint — on the helm hover panel.</summary>
    [HarmonyPatch(typeof(ShipControlls), nameof(ShipControlls.GetHoverText))]
    public static class Njord_ShipControlls_GetHoverText
    {
        [HarmonyPostfix]
        public static void Postfix(ShipControlls __instance, ref string __result)
        {
            if (__instance == null || Player.m_localPlayer == null)
                return;

            Ship ship = __instance.m_ship;
            if (ship == null)
                return;

            // Out of reach vanilla returns a bare "$piece_toofar"; leave that alone.
            if (!Njord_ShipControlls_Interact_Rename.InUseDistance(__instance, Player.m_localPlayer))
                return;

            string name = NjordShipName.Get(ship);
            if (!string.IsNullOrEmpty(name))
                __result = $"<color=#E6CC80><b>{name}</b></color>\n{__result}";

            __result += Localization.instance.Localize(
                "\n[<color=yellow><b>$KEY_AltPlace + $KEY_Use</b></color>] $hud_rename");
        }
    }

    /// <summary>Names the vessel in the small hover label under the crosshair.</summary>
    [HarmonyPatch(typeof(ShipControlls), nameof(ShipControlls.GetHoverName))]
    public static class Njord_ShipControlls_GetHoverName
    {
        [HarmonyPostfix]
        public static void Postfix(ShipControlls __instance, ref string __result)
        {
            if (__instance == null)
                return;

            string name = NjordShipName.Get(__instance.m_ship);
            if (!string.IsNullOrEmpty(name))
                __result = name;
        }
    }
}
