using HarmonyLib;
using Njord.Core;

namespace Njord.Patches
{
    /// <summary>
    /// Brings the BarrkBOT export up with the network layer.
    ///
    /// It cannot ride the existing Player.OnSpawned init: a dedicated server never spawns
    /// a player, and the server is the only peer that can write the file. ZNet.Awake runs
    /// on every peer, dedicated ones included.
    /// </summary>
    [HarmonyPatch(typeof(ZNet), "Awake")]
    public static class Njord_ZNet_Awake_Barrkbot
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            if (Plugin.Instance == null)
                return;

            NjordSpeedSampler.Reset();
            Plugin.Instance.StartCoroutine(NjordBarrkbotExport.InitWhenReady());
        }
    }

    /// <summary>
    /// Leaving a world must not carry one world's records into the next: a single client
    /// process can join Wubarrk's Wonderland, disconnect, and host a local test world.
    /// </summary>
    [HarmonyPatch(typeof(ZNet), "OnDestroy")]
    public static class Njord_ZNet_OnDestroy_Barrkbot
    {
        [HarmonyPrefix]
        public static void Prefix()
        {
            // Last chance to hand over what this session measured before the RPC dies.
            NjordSpeedSampler.Flush(true);
            NjordSpeedSampler.Reset();
            NjordBarrkbotExport.Shutdown();
        }
    }
}
