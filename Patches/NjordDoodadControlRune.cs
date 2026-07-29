using HarmonyLib;
using Njord.Core;

namespace Njord.Patches
{
    [HarmonyPatch(typeof(Player), nameof(Player.StartDoodadControl))]
    public static class NjordDoodadControlRune
    {
        static void Postfix(Player __instance, IDoodadController shipControl)
        {
            if (__instance == null || shipControl == null)
                return;

            if (shipControl is not ShipControlls sc)
                return;

            Ship ship = sc.m_ship;
            if (ship == null)
                return;

            long pid = __instance.GetPlayerID();

            if (!NjordAuthorityEngine.UseLegacyFallback && ZNet.instance != null)
            {
                if (ZNet.instance.IsServer())
                {
                    // Server‑authoritative helm claim
                    NjordAuthorityEngine.Server_OnHelmClaim(ship, pid);
                }
                else
                {
                    // Client request to server
                    NjordAuthorityEngine.Client_RequestControl(ship);
                }
            }

            // Local/legacy tracking - always apply locally for immediate response
            Njord_ShipControlTracker.SetControl(ship, pid);

            // Immediately claim ZDO ownership for physics authority
            ZNetView shipNview = ship.GetComponent<ZNetView>();
            if (shipNview != null && shipNview.IsValid())
            {
                shipNview.ClaimOwnership();
                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Debug($"[Helm‑Bind] Claimed ZDO ownership for {ship.name}.");
            }

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[Helm‑Bind] Player {pid} takes helm of {ship.name}.");
        }
    }

    [HarmonyPatch(typeof(ShipControlls), nameof(ShipControlls.OnUseStop))]
    public static class NjordDoodadReleaseRune
    {
        static void Postfix(ShipControlls __instance, Player player)
        {
            if (__instance == null || player == null)
                return;

            Ship ship = __instance.m_ship;
            if (ship == null)
                return;

            long pid     = player.GetPlayerID();
            long current = Njord_ShipControlTracker.GetControllerForShip(ship);

            // Only release if THIS player was actually controlling THIS ship
            if (current != pid)
                return;

            if (!NjordAuthorityEngine.UseLegacyFallback && ZNet.instance != null)
            {
                if (ZNet.instance.IsServer())
                {
                    // Server‑authoritative helm release
                    NjordAuthorityEngine.Server_OnHelmRelease(ship);
                }
                else
                {
                    // Client request to server
                    NjordAuthorityEngine.Client_ReleaseControl(ship);
                }
            }

            // Local/legacy tracking - always apply locally for immediate response
            Njord_ShipControlTracker.ClearControl(ship);

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[Helm‑Release] Player {pid} released helm of {ship.name}.");
        }
    }
}
