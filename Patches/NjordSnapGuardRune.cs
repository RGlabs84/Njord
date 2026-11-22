using System;
using HarmonyLib;
using UnityEngine;
using Njord.Core;

namespace Njord.Patches
{
    /// <summary>
    /// Finishes the ground before anything snaps to it.
    ///
    /// SnapToGround.Snap raycasts the terrain collider and writes the answer into the
    /// object's ZDO, where it persists and replicates. Trader.Start calls it directly, one
    /// frame after the trader is made, WITHOUT the Heightmap.ForceGenerateAll that
    /// SnappAll does - so if that heightmap still has a rebuild queued, the collider being
    /// hit is the surface from BEFORE that zone's terrain edits, and the trader is written
    /// into the ground for everyone. Snap does not deregister her, so her single correction
    /// is whatever drain fires next, and it may be just as early.
    ///
    /// This finishes the one queued rebuild under the object first. It is deliberately not
    /// the SnappAll deferral described in SNAPTOGROUND-AND-REMOTE-ZONE-LOADING-FACTS.md:
    /// deferring the global drain changes where every other mod's and vanilla's objects are
    /// placed, which is a larger promise than Njord needs to make. Njord's own NPC is
    /// covered here and by the harbour watchdog, which checks the question that actually
    /// matters - is she under the ground - after the fact.
    ///
    /// Fail open throughout. An occasional sunken object beats an object never placed.
    /// </summary>
    [HarmonyPatch(typeof(SnapToGround), nameof(SnapToGround.Snap))]
    public static class Njord_SnapToGround_Snap_Guard
    {
        [HarmonyPrefix]
        public static void Prefix(SnapToGround __instance)
        {
            try
            {
                if (__instance == null || ZoneSystem.instance == null)
                    return;

                Heightmap map = Heightmap.FindHeightmap(__instance.transform.position);
                if (map == null || !map.HaveQueuedRebuild())
                    return;

                map.Regenerate();

                if (NjordConfig.Debug_Shipwright != null && NjordConfig.Debug_Shipwright.Value)
                    NjordDebug.Debug($"[SnapGuard] Finished the ground under {__instance.name} before it snapped.");
            }
            catch (Exception e)
            {
                if (NjordConfig.Debug_Shipwright != null && NjordConfig.Debug_Shipwright.Value)
                    NjordDebug.Warn($"[SnapGuard] Stood down: {e.Message}");
            }
        }
    }
}
