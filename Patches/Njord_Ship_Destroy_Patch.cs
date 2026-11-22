using UnityEngine;

namespace Njord.Patches
{
    /// <summary>
    /// Clears a ship's rune-trail emitter bookkeeping when the ship GameObject is torn down.
    ///
    /// This file used to declare [HarmonyPatch(typeof(Ship), "OnDestroy")]. No such method exists on
    /// Ship, on any build: Unity's OnDestroy is a magic callback resolved by name at runtime, not a
    /// member Ship declares, and the only destruction method Ship has is the private OnDestroyed()
    /// that WearNTear.Destroy invokes when the hull is BROKEN - which never fires on zone unload,
    /// logout or scene change. The patch class was also never handed to NjordPatchCaller.BindRune,
    /// so it was dead code rather than a load failure; refcheck (2026-09-09, Valheim 1.0.7) still
    /// reported it as a missing Harmony target, and a future Harmony.PatchAll() over the assembly
    /// would have thrown on it and taken every other rune down with it.
    ///
    /// A MonoBehaviour's own OnDestroy is the hook that fires on every teardown path, so the cleanup
    /// lives here instead of behind a Harmony target. NjordRuneSpriteTrail.StartTrailForShip attaches
    /// one of these to the ship's GameObject the first time it builds an emitter for that ship.
    /// </summary>
    public sealed class NjordShipEmitterCleanup : MonoBehaviour
    {
        // The key NjordRuneVFX / NjordRuneSpriteTrail file the emitter under. It is the Ship component
        // at every call site today, but the VFX API is typed object, so this is too.
        internal object Ship;

        private void OnDestroy()
        {
            try
            {
                if (Ship != null)
                    NjordRuneVFX.RemoveEmitterForShip(Ship);
            }
            catch { }
        }
    }
}
