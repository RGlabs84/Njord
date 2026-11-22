using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Marks a Trader as Njord's Harbourmaster.
    ///
    /// A component rather than a name check, because the instance's name is decided by
    /// Unity ("Njord_Harbourmaster(Clone)") and by anything else that renames it, while a
    /// component either is on the object or is not.
    /// </summary>
    public class NjordHarbourMark : MonoBehaviour
    {
    }

    /// <summary>
    /// Builds the Harbourmaster prefab by cloning Haldor.
    ///
    /// Njord ships no assets - the rune VFX are generated at runtime - so a new NPC has to
    /// be a runtime clone of a vanilla prefab. Haldor is the only sensible base: he already
    /// carries Trader, ZNetView, a collider, the animator with the Stand/Talk/Buy triggers,
    /// and LookAt. We keep every one of them and replace only the name, the dialogue, and
    /// what an interaction does.
    ///
    /// The clone is built once and re-registered into each new ZNetScene, because ZNetScene
    /// is rebuilt with every world while the prefab set behind it is not.
    /// </summary>
    public static class NjordHarbourPrefab
    {
        public const string PrefabName = "Njord_Harbourmaster";
        public const string SourcePrefab = "Haldor";

        private static GameObject _clone;
        private static GameObject _hidden;

        public static int PrefabHash => PrefabName.GetStableHashCode();

        public static GameObject Prefab => _clone;

        // ─────────────────────────────────────────────────────────────
        // REGISTRATION
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Called from a ZNetScene.Awake postfix on every peer. The server needs the prefab
        /// to create her; every client needs it to see her, and they will have it, because
        /// ServerSync pins the minimum version and a connected client therefore has Njord.
        /// </summary>
        public static void EnsureRegistered(ZNetScene scene)
        {
            if (scene == null)
                return;

            try
            {
                if (_clone == null)
                    _clone = Build(scene);

                if (_clone == null)
                    return;

                Register(scene, _clone);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not register the Harbourmaster: {e.Message}");
            }
        }

        private static GameObject Build(ZNetScene scene)
        {
            GameObject source = scene.GetPrefab(SourcePrefab);
            if (source == null)
            {
                NjordDebug.Warn($"[Harbour] {SourcePrefab} is not in this world's prefab list; the Harbourmaster cannot be built.");
                return null;
            }

            // An inactive parent keeps the clone's own Awake/Start from running while we
            // edit it. Instantiating it later without a parent brings it back to life,
            // because Instantiate copies activeSelf rather than activeInHierarchy.
            if (_hidden == null)
            {
                _hidden = new GameObject("NjordHarbourPrefabs");
                _hidden.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_hidden);
            }

            GameObject clone = UnityEngine.Object.Instantiate(source, _hidden.transform);
            clone.name = PrefabName;

            Trader trader = clone.GetComponent<Trader>();
            if (trader == null)
            {
                NjordDebug.Warn("[Harbour] The cloned trader has no Trader component; abandoning the Harbourmaster.");
                UnityEngine.Object.Destroy(clone);
                return null;
            }

            trader.m_name = VendorName;

            // She keeps none of Haldor's trade. Her shop is Njord's own panel, which the
            // Trader.Interact patch opens instead of StoreGui - so an empty item list is
            // not a shop with nothing in it, it is a shop that is never opened.
            // Fresh lists rather than Clear(). Instantiate deep-copies serialized fields,
            // so clearing would be safe - but "would be safe" is doing a lot of work in a
            // sentence whose failure mode is wiping Haldor's entire stock for the world.
            trader.m_items = new List<Trader.TradeItem>();
            trader.m_useItems = new List<Trader.TraderUseItem>();
            trader.m_randomTalkConditionals = new List<Trader.ConditionalDialog>();

            trader.m_randomGreets = new List<string>
            {
                "Fair winds. You'll be wanting a keel under you.",
                "Ah - another one washed up on my beach.",
                "Come in off the water, then."
            };

            trader.m_randomGoodbye = new List<string>
            {
                "Mind the rocks.",
                "Njord keep your keel dry.",
                "Off with you, and don't sink her."
            };

            trader.m_randomTalk = new List<string>
            {
                "Every Viking wants a longship. Most of them want a raft and won't say so.",
                "I've re-nailed more hulls than you've seen sunrises.",
                "A boat is a hole in the water. Mine are better holes.",
                "Name her before you sail her. She'll notice."
            };

            trader.m_randomStartTrade = new List<string>
            {
                "Timber's timber. Show me yours.",
                "Let's see what you're carrying."
            };

            trader.m_randomBuy = new List<string> { "She's yours. Treat her kindly." };
            trader.m_randomSell = new List<string> { "Aye." };
            trader.m_randomGiveItemNo = new List<string> { "I've no use for that." };
            trader.m_randomUseItemAlreadyRecieved = new List<string> { "You've had that from me already." };

            // Haldor's SnapToGround does not come with her.
            //
            // Snap() sets her y from ZoneSystem.GetGroundHeight, which raycasts the "terrain"
            // layer and nothing else, and then writes that y straight into her ZDO. On a beach
            // that is merely redundant, because Njord has already sited her against the same
            // heightmap. On anything a player built it is the whole bug: posted on a dock she
            // is dropped through it onto the seabed underneath, for everyone, and saved there.
            //
            // Nor can she be left to correct herself, because both of her snaps are wrong in
            // the same way. Trader.Start() calls Snap() directly the frame after she is made,
            // and the next SnapToGround.SnappAll() anywhere in the world drains the static
            // list she is still in and does it again. Njord snaps her once itself, in
            // NjordHarbour.SiteHere, against the surfaces that are actually there.
            // See libs-Tools/SNAPTOGROUND-AND-REMOTE-ZONE-LOADING-FACTS.md.
            SnapToGround snap = clone.GetComponent<SnapToGround>();
            if (snap != null)
                UnityEngine.Object.DestroyImmediate(snap);

            if (clone.GetComponent<NjordHarbourMark>() == null)
                clone.AddComponent<NjordHarbourMark>();

            NjordDebug.Info($"[Harbour] Harbourmaster prefab built from {SourcePrefab}.");
            return clone;
        }

        private static void Register(ZNetScene scene, GameObject clone)
        {
            if (!scene.m_prefabs.Contains(clone))
                scene.m_prefabs.Add(clone);

            // m_namedPrefabs is private and is built once in ZNetScene.Awake, so a prefab
            // added afterwards has to be put in by hand or GetPrefab will never find it -
            // and GetPrefab is what turns a saved ZDO back into a Harbourmaster.
            FieldInfo field = AccessTools.Field(typeof(ZNetScene), "m_namedPrefabs");
            if (field == null)
            {
                NjordDebug.Warn("[Harbour] ZNetScene.m_namedPrefabs is gone; the Harbourmaster cannot be looked up by hash.");
                return;
            }

            if (field.GetValue(scene) is Dictionary<int, GameObject> named)
                named[PrefabHash] = clone;
        }

        // ─────────────────────────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────────────────────────

        public static string VendorName
        {
            get
            {
                string name = NjordConfig.Vendor_Name != null ? NjordConfig.Vendor_Name.Value : null;
                return string.IsNullOrEmpty(name) ? "Harbourmaster" : name;
            }
        }

        public static bool IsHarbourmaster(Trader trader)
        {
            return trader != null && trader.GetComponent<NjordHarbourMark>() != null;
        }
    }
}
