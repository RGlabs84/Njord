using System;
using HarmonyLib;
using Njord.Core;

namespace Njord.Patches
{
    /// <summary>
    /// Counts hulls lost, for the BarrkBOT sailor table.
    ///
    /// The obvious hook is wrong. Unity's OnDestroy on the ship GameObject fires whenever the
    /// GameObject goes away (Ship itself declares no OnDestroy; its only destruction method is the
    /// private OnDestroyed() that WearNTear.Destroy invokes), which includes ordinary zone unload - every player who sailed out of a zone would
    /// register a wreck, and the number would be garbage.
    ///
    /// WearNTear.Destroy is the real one. Every vanilla hull carries a WearNTear (verified
    /// against the prefab list: Raft, Karve, VikingShip, VikingShip_Ashlands, Trailership),
    /// and both routes into Destroy are gated on ZDO ownership - RPC_Damage returns unless
    /// IsOwner, RPC_Remove checks it before calling - so exactly one peer runs it per hull.
    ///
    /// The hitData argument is what separates a wreck from a tidy-up:
    ///   hitData != null  destroyed by a hit: rammed, burned, or eaten. A wreck.
    ///   hitData == null  hammer removal (RPC_Remove) or rot (UpdateWear applies damage
    ///                    with no hit). Dismantling your own boat is not a shipwreck.
    /// </summary>
    [HarmonyPatch(typeof(WearNTear), "Destroy", new Type[] { typeof(HitData), typeof(bool) })]
    public static class Njord_WearNTear_Destroy_Wreck
    {
        [HarmonyPrefix]
        public static void Prefix(WearNTear __instance, HitData hitData)
        {
            try
            {
                if (!NjordBarrkbotExport.IsEnabled)
                    return;

                // No hit means nobody sank her — she was taken apart or she rotted.
                if (hitData == null || __instance == null)
                    return;

                Ship ship = __instance.GetComponent<Ship>();
                if (ship == null)
                    return;

                // Destroy is already owner-only on both paths; this keeps it true even if
                // another mod calls it directly, so a wreck can never be counted twice.
                if (!ship.IsOwner())
                    return;

                string prefab = NjordBarrkbotExport.CleanPrefab(ship.gameObject.name);
                if (prefab.Length == 0)
                    return;

                // Attribution is deliberately narrow. Only a helmsman aboard at the moment
                // she went down gets the wreck; a hull lost with nobody steering is
                // unattributed and stays that way. "Boats wrecked" is funny because it
                // implies blame, which makes a wrong attribution an accusation about a real
                // person in a public channel — an invented culprit is worse than none.
                long controller = Njord_ShipControlTracker.GetControllerForShip(ship);

                string helmsman = null;
                if (controller != 0)
                {
                    Player local = Player.m_localPlayer;
                    if (local != null && local.GetPlayerID() == controller)
                        helmsman = local.GetPlayerName();
                }

                NjordBarrkbotExport.ReportWreck(prefab, controller, helmsman);
            }
            catch (Exception e)
            {
                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Warn($"[Barrkbot] Wreck hook failed: {e.Message}");
            }
        }
    }
}
