using HarmonyLib;
using UnityEngine;
using Njord.Core;
using System.Collections;

namespace Njord.Patches
{
    [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
    public static class Njord_PlayerSpawned_Init
    {
        [HarmonyPostfix]
        public static void Postfix(Player __instance)
        {
            __instance.StartCoroutine(DelayedNjordInit());
        }

        private static IEnumerator DelayedNjordInit()
        {
            // Wait for world, ships, ZDOs, and ZNetScene to fully settle
            yield return null;
            yield return null;
            yield return null;
            yield return null;

            NjordDebug.Info("🌊 Njord Authority initializing AFTER player spawn…");

            NjordAuthorityEngine.Initialize();

            NjordDebug.Info("🌊 Njord Authority fully initialized.");
        }
    }
}
