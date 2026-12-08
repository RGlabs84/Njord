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

            // Authority RPC registration — REQUIRED. The ZNet.Awake hook is the one that
            // reaches a headless dedicated server; the spawn hook is the client fallback.
            BindRune("Þráð‑Njörðr Rune", typeof(Njord.Patches.Njord_ZNet_Awake_Init),
                "Njord tugs the world‑threads taut; the longship joins the weave.",
                "The Thread‑Rune slips from Njord’s grasp, but the sea waits for no one.");

            BindRune("Þráð‑Vakna Rune", typeof(Njord.Patches.Njord_PlayerSpawned_Init),
                "The thread is checked again as the sailor wakes upon the shore.",
                "The Waking Rune goes unread; the thread was already taut.");

            BindRune("Þráð‑Slit Rune", typeof(Njord.Patches.Njord_ZNet_Disconnect_Release),
                "When a thread is cut, Njord frees the helm it held.",
                "The Severing Rune goes unread; a lost helmsman's helm waits for the sea to notice.");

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

            BindRune("Nafn‑Skip Rune", typeof(Njord.Patches.Njord_Ship_Start_ShipName),
                "Njord opens the naming-book; every keel may bear a name.",
                "The Naming Rune goes quiet, yet the hull sails on unnamed.");

            BindRune("Nafn‑Stýri Rune", typeof(Njord.Patches.Njord_ShipControlls_Interact_Rename),
                "The helm listens for a christening.",
                "The Christening Rune slips; the helm hears only orders.");

            BindRune("Nafn‑Sjón Rune", typeof(Njord.Patches.Njord_ShipControlls_GetHoverText),
                "A vessel's name rises to meet the eye.",
                "The Name‑Sight Rune dims; the hull keeps her name to herself.");

            BindRune("Nafn‑Kall Rune", typeof(Njord.Patches.Njord_ShipControlls_GetHoverName),
                "The sea speaks each vessel by name.",
                "The Name‑Call Rune fades; the sea calls her only 'ship'.");

            BindRune("Sögu‑Hrafn Rune", typeof(Njord.Patches.Njord_ZNet_Awake_Barrkbot),
                "The saga‑raven takes wing to carry the fleet's tally ashore.",
                "The Saga‑Raven Rune falls silent; the fleet sails uncounted.");

            BindRune("Heim‑Hrafn Rune", typeof(Njord.Patches.Njord_ZNet_OnDestroy_Barrkbot),
                "The raven returns home and sets down what it saw.",
                "The Homing Rune frays; the last of the tally scatters on the wind.");

            BindRune("Brot\u2011Skip Rune", typeof(Njord.Patches.Njord_WearNTear_Destroy_Wreck),
                "The sea keeps a tally of every hull it swallows.",
                "The Wreck\u2011Rune sinks unread; the drowned go uncounted.");

            BindRune("Höfn‑Vörðr Rune", typeof(Njord.Patches.Njord_ZNetScene_Awake_Harbour),
                "The harbour-warden is written into the world's roll of names.",
                "The Harbour Rune goes unread; the wharf stands empty.");

            BindRune("Höfn‑Kall Rune", typeof(Njord.Patches.Njord_ZNet_Awake_Harbour),
                "Njord calls the Harbourmaster to her post.",
                "The Calling Rune falls quiet; nobody keeps the slipway.");

            BindRune("Höfn‑Lok Rune", typeof(Njord.Patches.Njord_ZNet_OnDestroy_Harbour),
                "The harbour shutters for the night.",
                "The Closing Rune frays; the harbour is left open behind us.");

            BindRune("Kaup‑Njörðr Rune", typeof(Njord.Patches.Njord_Trader_Interact_Harbour),
                "The shipyard opens its books to mortal hands.",
                "The Trade Rune slips; the Harbourmaster has nothing to say.");

            BindRune("Kaup‑Sjón Rune", typeof(Njord.Patches.Njord_Trader_GetHoverText_Harbour),
                "The wharf sign rises to meet the eye.",
                "The Ledger-Sight Rune dims; the sign hangs blank.");

            BindRune("Kaup‑Kall Rune", typeof(Njord.Patches.Njord_Trader_GetHoverName_Harbour),
                "The harbour speaks its keeper's name.",
                "The Name-Call Rune fades; she answers to Haldor's name.");

            BindRune("Búð‑Skuggi Rune", typeof(Njord.Patches.Njord_StoreGui_IsVisible_Harbour),
                "The shop's shadow falls across the helm; hands and eyes go still.",
                "The Shadow Rune thins; the world moves on while the ledger is open.");

            BindRune("Stig‑Skip Rune", typeof(Njord.Patches.Njord_Ship_Start_ShipTier),
                "Every keel remembers the work done to her.",
                "The Refit Rune slips; a rebuilt hull sails as she was born.");

            BindRune("Stig‑Sjón Rune", typeof(Njord.Patches.Njord_ShipControlls_GetHoverText_Tier),
                "A refitted hull wears her stars where the helmsman can see them.",
                "The Star-Sight Rune dims; her work goes uncounted.");

            BindRune("Grunn‑Vörðr Rune", typeof(Njord.Patches.Njord_SnapToGround_Snap_Guard),
                "The ground is finished before anything is set upon it.",
                "The Ground-Warden Rune sleeps; the sand may yet swallow the unwary.");

            BindRune("Tal‑Skips Rune", typeof(Njord.Patches.Njord_Ship_OnTriggerEnter_Dedup),
                "Njord counts each soul aboard but once, however the deck sways.",
                "The Tally Rune falters; the deck-count may drift as the waves toss her.");

            BindRune("Tal‑Lausn Rune", typeof(Njord.Patches.Njord_Ship_OnTriggerExit_Dedup),
                "Njord marks a soul ashore only when the sea truly parts them from her.",
                "The Tally-Rune's release falters; a departure may go unmarked.");

            BindRune("Knarr‑Smíð Rune", typeof(Njord.Patches.Njord_ZNetScene_Awake_Knarr),
                "The unfinished trader's ship is finished at last: the Knarr takes the water.",
                "The Knarr Rune goes unread; the Trailership stays as Odin's shipwrights left her.");

            BindRune("Knarr‑Bók Rune", typeof(Njord.Patches.Njord_ObjectDB_Awake_Knarr),
                "The trader's crate is written into the world's ledger.",
                "The Ledger Rune slips; the trade goods are not to be had.");

            BindRune("Knarr‑Afrit Rune", typeof(Njord.Patches.Njord_ObjectDB_CopyOtherDB_Knarr),
                "The ledger is copied true.",
                "The Copy Rune slips; the menu's ledger lacks the crate.");

            BindRune("Knarr‑Hamar Rune", typeof(Njord.Patches.Njord_Player_OnSpawned_Knarr),
                "The hammer learns the Knarr's price.",
                "The Hammer Rune slips; the Knarr keeps her first price.");

            BindRune("Knarr‑Orð Rune", typeof(Njord.Patches.Njord_Localization_SetupLanguage_Knarr),
                "The Knarr is named in every tongue.",
                "The Word Rune fades; she answers only to her token.");

            BindRune("Knarr‑Lest Rune", typeof(Njord.Patches.Njord_Container_Awake_Knarr),
                "Her hold is dug deep.",
                "The Hold Rune slips; her hold is a longship's.");

            BindRune("Knarr‑Sjón Rune", typeof(Njord.Patches.Njord_Container_GetHoverText_Knarr),
                "Her wares are cried at the hatch.",
                "The Hatch Rune dims; her shop goes unseen.");

            BindRune("Knarr‑Búð Rune", typeof(Njord.Patches.Njord_Container_Interact_Knarr),
                "Her shop opens to the quay.",
                "The Shop Rune slips; her hold is only a hold.");

            BindRune("Knarr‑Lás Rune", typeof(Njord.Patches.Njord_Container_CheckAccess_Knarr),
                "Her trader keeps the key while the shop is open.",
                "The Lock Rune slips; her hold stays open to all.");

            BindRune("Kaup‑Ferð Rune", typeof(Njord.Patches.Njord_Trader_GetHoverText_Trade),
                "The trader eyes the Knarr's crates.",
                "The Voyage Rune dims; the traders do not see her cargo.");

            BindRune("Kaup‑Sala Rune", typeof(Njord.Patches.Njord_Trader_Interact_Trade),
                "Far-carried goods fetch their price.",
                "The Sale Rune slips; the crates stay aboard.");

            // 2.2.0: capsize recovery and tames on deck.
            BindRune("Kollsigling Rune", typeof(Njord.Patches.Njord_Ship_UpdateUpsideDmg_Capsize),
                "A capsized hull is weighed before she is wounded.",
                "The Capsize Rune slips; upside-down hulls take vanilla's damage regardless.");

            BindRune("Dýr‑Sjón Rune", typeof(Njord.Patches.Njord_Tameable_GetHoverText_Board),
                "The tames hear the call to come aboard.",
                "The Beast-Sight Rune dims; no boarding hint on the tames.");

            BindRune("Dýr‑Kyrr Rune", typeof(Njord.Patches.Njord_TameDeck_UpdateAI),
                "A tame on Stay holds her deck while she sails.",
                "The Stillness Rune slips; Stay tames wander the deck.");

            BindRune("Dýr‑Borð Rune", typeof(Njord.Patches.Njord_TameDeck_MoveTo),
                "A tame on Follow keeps to the planks.",
                "The Gunwale Rune slips; tames may walk overboard.");

            BindRune("Dýr‑Stökk Rune", typeof(Njord.Patches.Njord_TameDeck_Jump),
                "No tame leaps the rail.",
                "The Leap Rune slips; tames may jump overboard.");

            BindRune("Dýr‑Hald Rune", typeof(Njord.Core.Njord_ZDO_SetOwner_TameHold),
                "The server holds a tame while it carries her across.",
                "The Holding Rune slips; a tame moved by the server may stand still until the sea next notices it.");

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
