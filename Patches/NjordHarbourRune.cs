using System;
using HarmonyLib;
using UnityEngine;
using Njord.Core;
using Njord.HUD;

namespace Njord.Patches
{
    /// <summary>
    /// Registers the Harbourmaster prefab into every ZNetScene, on every peer.
    ///
    /// ZNetScene is rebuilt with each world while the prefab behind it is not, so this runs
    /// per world rather than once per process. A client needs the registration as much as
    /// the server does: without it, GetPrefab cannot turn her saved ZDO back into an NPC and
    /// she simply is not there.
    /// </summary>
    [HarmonyPatch(typeof(ZNetScene), "Awake")]
    public static class Njord_ZNetScene_Awake_Harbour
    {
        [HarmonyPostfix]
        public static void Postfix(ZNetScene __instance)
        {
            try
            {
                NjordHarbourPrefab.EnsureRegistered(__instance);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] The Harbourmaster could not be added to the world: {e.Message}");
            }
        }
    }

    /// <summary>Brings the harbour and the grant ledger up with the network layer, dedicated servers included.</summary>
    [HarmonyPatch(typeof(ZNet), "Awake")]
    public static class Njord_ZNet_Awake_Harbour
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            if (Plugin.Instance == null)
                return;

            // The RPCs are registered inside the coroutine, not here: ZRoutedRpc is built
            // during ZNet.Awake, so a postfix cannot assume it already exists.
            Plugin.Instance.StartCoroutine(NjordHarbour.InitWhenReady());
        }
    }

    [HarmonyPatch(typeof(ZNet), "OnDestroy")]
    public static class Njord_ZNet_OnDestroy_Harbour
    {
        [HarmonyPrefix]
        public static void Prefix()
        {
            NjordShipwrightPanel.Close();
            NjordKnarrShopPanel.Close();
            NjordFirstBoat.Shutdown();
            NjordHarbour.Shutdown();
            NjordCapsize.Shutdown();
            NjordTames.Shutdown();
            NjordHarbourSiter.Forget();
            NjordRole.Forget();
        }
    }

    /// <summary>
    /// Her shop, in place of Haldor's.
    ///
    /// Returning false skips StoreGui entirely - it counts coins, and Njord's prices are
    /// timber. Every other trader on the server is untouched.
    /// </summary>
    [HarmonyPatch(typeof(Trader), nameof(Trader.Interact))]
    public static class Njord_Trader_Interact_Harbour
    {
        [HarmonyPrefix]
        public static bool Prefix(Trader __instance, Humanoid character, bool hold, ref bool __result)
        {
            if (hold || !NjordHarbourPrefab.IsHarbourmaster(__instance))
                return true;

            // The panel is local UI, so only the player at this keyboard opens it.
            if (character is not Player player || player != Player.m_localPlayer)
            {
                __result = false;
                return false;
            }

            NjordShipwrightPanel.Open(__instance);

            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(Trader), nameof(Trader.GetHoverText))]
    public static class Njord_Trader_GetHoverText_Harbour
    {
        [HarmonyPostfix]
        public static void Postfix(Trader __instance, ref string __result)
        {
            if (!NjordHarbourPrefab.IsHarbourmaster(__instance))
                return;

            try
            {
                __result = NjordHarbourPrefab.VendorName
                         + Localization.instance.Localize("\n[<color=yellow><b>$KEY_Use</b></color>] ")
                         + NjordText.L("njord_hover_shipyard");
            }
            catch
            {
                __result = NjordHarbourPrefab.VendorName;
            }
        }
    }

    [HarmonyPatch(typeof(Trader), nameof(Trader.GetHoverName))]
    public static class Njord_Trader_GetHoverName_Harbour
    {
        [HarmonyPostfix]
        public static void Postfix(Trader __instance, ref string __result)
        {
            if (NjordHarbourPrefab.IsHarbourmaster(__instance))
                __result = NjordHarbourPrefab.VendorName;
        }
    }

    /// <summary>
    /// Makes the shipwright panel count as an open shop.
    ///
    /// Vanilla asks StoreGui.IsVisible() in all eight places that decide whether the player
    /// may move, look, swing, or see a cursor. Answering yes here gets every one of them
    /// right at once, and behaves identically to the shop players already know - which is a
    /// great deal better than Njord reimplementing input blocking and getting seven of the
    /// eight. Nothing in vanilla dereferences the trader behind that answer.
    /// </summary>
    [HarmonyPatch(typeof(StoreGui), nameof(StoreGui.IsVisible))]
    public static class Njord_StoreGui_IsVisible_Harbour
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (NjordShipwrightPanel.IsOpen || NjordKnarrShopPanel.IsOpen)
                __result = true;
        }
    }
}
