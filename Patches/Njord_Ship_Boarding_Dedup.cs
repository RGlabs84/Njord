using System.Collections.Generic;
using HarmonyLib;
using Njord.Core;

namespace Njord.Patches
{
    /// <summary>
    /// Vanilla's Ship.OnTriggerEnter/OnTriggerExit add/remove a player from m_players on every
    /// trigger callback with no de-dupe. A hull whose deck spans more than one trigger volume -
    /// or a standing player's collider crossing a seam as a wave jostles the deck - fires extra
    /// Enter/Exit pairs for the same player, and since Add never checks Contains first, m_players
    /// drifts instead of settling back to one entry; a surviving stale duplicate can leave
    /// IsPlayerInBoat stuck true long after the player is actually gone.
    ///
    /// Only the 0→1 transition (genuinely boarding) and the 1→0 transition (genuinely departing)
    /// are allowed to touch m_players; every volume in between still updates
    /// Character.InNumShipVolumes, which is already correctly multi-volume-aware, but never
    /// mutates the player list a second time.
    /// </summary>
    internal static class NjordShipBoardingVolumes
    {
        private static readonly Dictionary<Ship, Dictionary<Player, int>> _volumesPerShip = new();

        /// <returns>How many of this ship's volumes the player now overlaps (1 = just boarded).</returns>
        public static int Enter(Ship ship, Player player)
        {
            if (!_volumesPerShip.TryGetValue(ship, out var perPlayer))
            {
                perPlayer = new Dictionary<Player, int>();
                _volumesPerShip[ship] = perPlayer;
            }

            perPlayer.TryGetValue(player, out int count);
            count++;
            perPlayer[player] = count;
            return count;
        }

        /// <returns>How many of this ship's volumes the player still overlaps (0 = fully departed).</returns>
        public static int Exit(Ship ship, Player player)
        {
            if (!_volumesPerShip.TryGetValue(ship, out var perPlayer) ||
                !perPlayer.TryGetValue(player, out int count) || count <= 0)
                return 0;

            count--;
            if (count > 0)
            {
                perPlayer[player] = count;
                return count;
            }

            perPlayer.Remove(player);
            if (perPlayer.Count == 0)
                _volumesPerShip.Remove(ship);

            return 0;
        }
    }

    [HarmonyPatch(typeof(Ship), "OnTriggerEnter", new[] { typeof(UnityEngine.Collider) })]
    public static class Njord_Ship_OnTriggerEnter_Dedup
    {
        static bool Prefix(Ship __instance, UnityEngine.Collider collider)
        {
            Player player = collider.GetComponent<Player>();
            if (player == null)
                return true;

            int count = NjordShipBoardingVolumes.Enter(__instance, player);
            if (count <= 1)
                return true; // genuinely new boarding - let vanilla run exactly as it always has

            // Already aboard via another of this ship's volumes; credit InNumShipVolumes as
            // vanilla's own Character branch would, but skip the redundant m_players.Add.
            ((Character)player).InNumShipVolumes++;

            if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                NjordDebug.Debug($"[Boarding] Suppressed duplicate onboard for {player.GetPlayerName()} on {__instance.name} (volume #{count}).");

            return false;
        }
    }

    [HarmonyPatch(typeof(Ship), "OnTriggerExit", new[] { typeof(UnityEngine.Collider) })]
    public static class Njord_Ship_OnTriggerExit_Dedup
    {
        static bool Prefix(Ship __instance, UnityEngine.Collider collider)
        {
            Player player = collider.GetComponent<Player>();
            if (player == null)
                return true;

            int remaining = NjordShipBoardingVolumes.Exit(__instance, player);
            if (remaining <= 0)
                return true; // genuinely leaving (or never tracked) - let vanilla run as-is

            // Still inside another of this ship's volumes; not a real departure.
            ((Character)player).InNumShipVolumes--;

            if (NjordConfig.Debug_Enable.Value && NjordConfig.Debug_AuthControl.Value)
                NjordDebug.Debug($"[Boarding] Suppressed duplicate overboard for {player.GetPlayerName()} on {__instance.name} (volume #{remaining} remains).");

            return false;
        }
    }
}
