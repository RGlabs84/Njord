using HarmonyLib;
using Njord.Core;

namespace Njord.Patches
{
    /// <summary>
    /// 2.2.0. Vanilla's upside-down damage: Ship.UpdateUpsideDmg(float dt) runs on the hull's owner only and hits her for
    /// m_upsideDownDmg (20 blunt) every m_upsideDownDmgInterval (1 s) while transform.up.y &lt; 0
    /// (decompile 1.0.32 Ship.cs:320, 433-448). Njord KEEPS that damage by default: the panic before she is righted is
    /// meant to cost something (owner, 2026-12-07). Capsize_BlockUpsideDamage (server-synced) skips it.
    /// </summary>
    [HarmonyPatch(typeof(Ship), "UpdateUpsideDmg", new System.Type[] { typeof(float) })]
    public static class Njord_Ship_UpdateUpsideDmg_Capsize
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            // Fail open: a missing config entry means vanilla behaviour.
            return !(NjordConfig.Capsize_BlockUpsideDamage != null && NjordConfig.Capsize_BlockUpsideDamage.Value);
        }
    }
}
