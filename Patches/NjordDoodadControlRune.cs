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

            NjordDebug.Auth($"[Helm‑Bind] StartDoodadControl: player={pid} ship={ship.name} isServer={ZNet.instance?.IsServer()} legacyFallback={NjordAuthorityEngine.UseLegacyFallback}");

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

            // The hull's physics are NOT claimed here. If another machine simulates the hull,
            // it hands over on hearing the server's broadcast (NjordAuthorityEngine hand-off
            // note); a claim written from this side while it still simulates is undone by its
            // next packet and starts a tug-of-war that snaps the deck under everyone aboard.
            // The one case that needs no hand-off - a hull nobody holds - is claimed at once.
            if (!NjordAuthorityEngine.ClaimHullIfUnowned(ship))
            {
                ZNetView shipNview = ship.GetComponent<ZNetView>();
                if (shipNview != null && shipNview.IsValid() && !shipNview.IsOwner())
                    NjordDebug.Auth($"[Helm‑Bind] {ship.name} is simulated by peer {shipNview.GetZDO().GetOwner()}; awaiting hand-off.");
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

            // Vanilla keeps a ship under sail after the helm is let go — Ship.CustomFixedUpdate
            // only forces Speed.Stop once m_players is empty. Njord gates propulsion on the
            // tracked controller, so releasing here made the boat coast to a halt the instant
            // the rudder was dropped. Keep the binding while the helmsman is still aboard;
            // NjordSeaDogEngine hands it back the moment they actually step off.
            if (ship.IsPlayerInBoat(player))
            {
                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Debug($"[Helm‑Release] Player {pid} let go of the helm of {ship.name} but is still aboard; the sea keeps her course.");
                return;
            }

            NjordAuthorityEngine.ReleaseHelm(ship, pid);

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[Helm‑Release] Player {pid} released helm of {ship.name}.");
        }
    }
}
