using HarmonyLib;
using Njord.Patches;
using Njord.Core;

namespace Njord.Core
{
    public static class NjordPatchCaller
    {
        private static Harmony harmony;

        public static void ApplyPatches()
        {
            harmony ??= new Harmony("wubarrk.njord");

            NjordDebug.Log("When Njord stirs, the runes awaken…");

            // ZNet Start patch — REQUIRED
            BindRune("Þráð‑Njörðr Rune", typeof(Njord.Patches.Njord_PlayerSpawned_Init),
                "Njord tugs the world‑threads taut; the longship joins the weave.",
                "The Thread‑Rune slips from Njord’s grasp, but the sea waits for no one.");

            BindRune("Njord’s Fang‑Rune", typeof(NjordSeaDogEngine),
                "The deep bares its fangs and drives the longship onward.",
                "The Fang‑Rune cracks, but the sea remembers its path.");

            BindRune("Hrafn‑Skygg Rune", typeof(NjordTheWindsCall),
                "The ravens whisper the winds’ hidden counsel.",
                "The Raven‑Sight Rune dims, yet the sky still watches.");

            BindRune("Stýri‑Hjarta Rune", typeof(Njord.Patches.Patch_Ship_ApplyControlls),
                "The helm‑heart beats in rhythm with mortal will.",
                "The Helm‑Heart falters, but the rudder keeps its vigil.");

            BindRune("Band‑Njörðr Rune", typeof(Njord.Patches.NjordDoodadControlRune),
                "Njord knots the helmsman’s spirit to the vessel’s wyrd.",
                "The Binding Rune slips, yet the helm awaits another hand.");

            BindRune("Leys‑Njörðr Rune", typeof(Njord.Patches.NjordDoodadReleaseRune),
                "Njord loosens the knot; the helm drifts free into quiet waters.",
                "The Loosening Rune fades, but the sea releases its hold.");

            NjordDebug.Log("The longship answers the call of the deep.");
        }


        private static void BindRune(string runeName, System.Type patchType, string successSaga, string failureSaga)
        {
            NjordDebug.Log($"Invoking {runeName}…");

            try
            {
                // Attempt to bind the rune
                harmony.PatchAll(patchType);

                // Success — speak the saga line
                NjordDebug.Log(successSaga);
            }
            catch (System.Exception ex)
            {
                // Failure — speak the mythic fallback
                NjordDebug.Warn($"{failureSaga}");
                NjordDebug.Warn($"Rune‑scribe’s note: {ex.Message}");

                // DO NOT unpatch everything
                // DO NOT throw
                // DO NOT stop the saga
                // We simply let this rune lie dormant
            }
        }
    }
}
