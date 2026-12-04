using System;
using HarmonyLib;
using UnityEngine;
using Njord.Core;
using Njord.HUD;

namespace Njord.Patches
{
    /// <summary>The Knarr (vanilla's Trailership, finished) and the trade goods, into every ZNetScene on every peer.</summary>
    [HarmonyPatch(typeof(ZNetScene), "Awake")]
    public static class Njord_ZNetScene_Awake_Knarr
    {
        [HarmonyPostfix]
        public static void Postfix(ZNetScene __instance)
        {
            NjordKnarr.EnsureRegistered(__instance);
            NjordTrade.EnsureRegistered(__instance);
        }
    }

    [HarmonyPatch(typeof(ObjectDB), "Awake")]
    public static class Njord_ObjectDB_Awake_Knarr
    {
        [HarmonyPostfix]
        public static void Postfix(ObjectDB __instance)
        {
            NjordTrade.RegisterInObjectDB(__instance);
            NjordKnarr.AddToHammer();
        }
    }

    [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
    public static class Njord_ObjectDB_CopyOtherDB_Knarr
    {
        [HarmonyPostfix]
        public static void Postfix(ObjectDB __instance) => NjordTrade.RegisterInObjectDB(__instance);
    }

    /// <summary>The synced config has arrived by the time a player spawns: the recipe follows the server's.</summary>
    [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
    public static class Njord_Player_OnSpawned_Knarr
    {
        [HarmonyPostfix]
        public static void Postfix(Player __instance)
        {
            if (__instance == Player.m_localPlayer)
                NjordKnarr.AddToHammer();
        }
    }

    [HarmonyPatch(typeof(Localization), nameof(Localization.SetupLanguage))]
    public static class Njord_Localization_SetupLanguage_Knarr
    {
        [HarmonyPostfix]
        public static void Postfix(Localization __instance, string language) => NjordKnarr.AddWords(__instance, language);
    }

    /// <summary>The hold's size from the synced config, before Container.Awake builds the inventory.</summary>
    [HarmonyPatch(typeof(Container), "Awake")]
    public static class Njord_Container_Awake_Knarr
    {
        [HarmonyPrefix]
        public static void Prefix(Container __instance) => NjordKnarr.SizeHold(__instance);
    }

    // ─────────────────────────────────────────────────────────────
    // THE SHOP, ON THE HOLD
    // ─────────────────────────────────────────────────────────────

    [HarmonyPatch(typeof(Container), nameof(Container.GetHoverText))]
    public static class Njord_Container_GetHoverText_Knarr
    {
        [HarmonyPostfix]
        public static void Postfix(Container __instance, ref string __result)
        {
            if (!NjordKnarrShop.Enabled || !NjordKnarr.IsKnarr(__instance))
                return;

            Ship ship = __instance.GetComponentInParent<Ship>();
            long me = NjordKnarrClient.LocalId;
            string what;
            if (NjordKnarrShop.IsBuilder(ship, me))
                what = NjordText.L(NjordKnarrShop.IsOpen(ship) ? "njord_hover_shop_open" : "njord_hover_shop_setup");
            else if (NjordKnarrShop.IsOpen(ship))
                what = NjordText.L("njord_hover_browse");
            else
                return;

            try { __result += Localization.instance.Localize("\n[<color=yellow><b>$KEY_AltPlace + $KEY_Use</b></color>] ") + what; }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Container), nameof(Container.Interact))]
    public static class Njord_Container_Interact_Knarr
    {
        [HarmonyPrefix]
        public static bool Prefix(Container __instance, Humanoid character, bool hold, bool alt, ref bool __result)
        {
            if (hold || !NjordKnarrShop.Enabled || !NjordKnarr.IsKnarr(__instance) || character != Player.m_localPlayer)
                return true;

            Ship ship = __instance.GetComponentInParent<Ship>();
            bool builder = NjordKnarrShop.IsBuilder(ship, NjordKnarrClient.LocalId);
            bool open = NjordKnarrShop.IsOpen(ship);

            if (alt && (builder || open))
            {
                NjordKnarrShopPanel.Open(ship, builder);
                __result = true;
                return false;
            }

            // While her shop is open, her hold is her builder's: prices on a public hold mean nothing.
            if (open && !builder)
            {
                character.Message(MessageHud.MessageType.Center, NjordText.L("njord_hover_hold_locked", Localization.instance.Localize("[$KEY_AltPlace + $KEY_Use]")));
                __result = true;
                return false;
            }

            return true;
        }
    }

    /// <summary>Take-all and stack-all go through CheckAccess too; while the shop is open only the builder passes.</summary>
    [HarmonyPatch(typeof(Container), "CheckAccess")]
    public static class Njord_Container_CheckAccess_Knarr
    {
        [HarmonyPostfix]
        public static void Postfix(Container __instance, long playerID, ref bool __result)
        {
            if (!__result || !NjordKnarr.IsKnarr(__instance))
                return;

            Ship ship = __instance.GetComponentInParent<Ship>();
            if (NjordKnarrShop.IsOpen(ship) && !NjordKnarrShop.IsBuilder(ship, playerID))
                __result = false;
        }
    }

    // ─────────────────────────────────────────────────────────────
    // TRADE RUNS, AT ANY TRADER
    // ─────────────────────────────────────────────────────────────

    [HarmonyPatch(typeof(Trader), nameof(Trader.GetHoverText))]
    [HarmonyPriority(Priority.Low)]   // after the Harbourmaster's own hover text, which replaces the result
    public static class Njord_Trader_GetHoverText_Trade
    {
        [HarmonyPostfix]
        public static void Postfix(Trader __instance, ref string __result)
        {
            if (!NjordTrade.Enabled)
                return;

            Ship knarr = NjordTrade.KnarrNear(__instance.transform.position, out int crates, out int coins);
            if (knarr == null)
                return;

            try
            {
                __result += Localization.instance.Localize("\n[<color=yellow><b>$KEY_AltPlace + $KEY_Use</b></color>] ")
                          + NjordText.Count("njord_hover_sell", crates, coins, NjordText.L("njord_knarr"));
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Trader), nameof(Trader.Interact))]
    [HarmonyPriority(Priority.High)]  // before the Harbourmaster's prefix, which takes every plain Use
    public static class Njord_Trader_Interact_Trade
    {
        [HarmonyPrefix]
        public static bool Prefix(Trader __instance, Humanoid character, bool hold, bool alt, ref bool __result)
        {
            if (hold || !alt || !NjordTrade.Enabled || character != Player.m_localPlayer)
                return true;

            Ship knarr = NjordTrade.KnarrNear(__instance.transform.position, out int crates, out _);
            NjordKnarrNet net = NjordKnarrNet.Of(knarr);
            if (net == null || crates == 0)
                return true;

            net.RequestSell(__instance.transform.position);
            __result = true;
            return false;
        }
    }
}
