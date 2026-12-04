using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// The transactions themselves: what is for sale, where a hull is handed over, and what
    /// happens when somebody pays.
    ///
    /// Payment is taken client-side, which is exactly what vanilla StoreGui does with coins.
    /// Matching the game's own trust level costs nothing and keeps the buy path simple. The
    /// first-boat grant is the one thing that must not be repeatable, so that one - and only
    /// that one - is decided by the server; see <see cref="NjordFirstBoat"/>.
    /// </summary>
    public static class NjordShipyard
    {
        /// <summary>How far around the delivery point to look for a hull already sitting there.</summary>
        private const float ClearRadius = 9f;

        // ─────────────────────────────────────────────────────────────
        // WHAT IS FOR SALE
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// The hulls she offers. An explicit Vendor_HullList is honoured in the order it is
        /// written; an empty one means every hull registered in this world, so an OdinShip
        /// fleet is on the shelf without Njord needing to know its names.
        /// </summary>
        public static List<string> OfferedHulls()
        {
            var result = new List<string>();

            string list = NjordConfig.Vendor_HullList != null ? NjordConfig.Vendor_HullList.Value : null;

            if (!string.IsNullOrEmpty(list) && list.Trim().Length > 0)
            {
                foreach (string raw in list.Split(','))
                {
                    string name = raw.Trim();
                    if (name.Length == 0)
                        continue;

                    if (!IsHull(name))
                    {
                        NjordDebug.Warn($"[Shipwright] Vendor_HullList names \"{name}\", which is not a hull in this world; skipped.");
                        continue;
                    }

                    if (!result.Contains(name))
                        result.Add(name);
                }

                return result;
            }

            try
            {
                ZNetScene scene = ZNetScene.instance;
                if (scene == null)
                    return result;

                foreach (string name in scene.GetPrefabNames())
                {
                    if (string.IsNullOrEmpty(name))
                        continue;

                    GameObject go = scene.GetPrefab(name);
                    if (go == null || go.GetComponent<Ship>() == null)
                        continue;

                    // Vanilla's Trailership is unfinished (no hull mesh, a helm that throws): it is only for
                    // sale once Njord has finished it as the Knarr.
                    if (name == NjordKnarr.PrefabName && go.GetComponent<NjordKnarrMark>() == null)
                        continue;

                    result.Add(name);
                }

                result.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Shipwright] Could not list the hulls: {e.Message}");
            }

            return result;
        }

        public static bool IsHull(string prefab)
        {
            if (string.IsNullOrEmpty(prefab) || ZNetScene.instance == null)
                return false;

            GameObject go = ZNetScene.instance.GetPrefab(prefab);
            return go != null && go.GetComponent<Ship>() != null;
        }

        /// <summary>
        /// What players call the hull. The vanilla longship and drakkar are both VikingShip
        /// prefabs, and a shop that offers "VikingShip_Ashlands" is a shop nobody reads.
        /// </summary>
        /// <summary>
        /// What to call a hull on screen.
        ///
        /// ASK THE GAME FIRST. Every buildable hull carries a Piece whose m_name is the same
        /// localisation token the hammer shows, so Valheim already knows this boat is a
        /// "Longship" and will say so in the player's own language. The hardcoded pairs below
        /// were doing that job badly and only for the two hulls somebody remembered: vanilla's
        /// Trailership was being sold under its raw prefab id, and every modded hull still is.
        /// </summary>
        public static string DisplayName(string prefab)
        {
            string clean = NjordBarrkbotExport.CleanPrefab(prefab ?? string.Empty);

            string localised = LocalisedName(clean);
            if (!string.IsNullOrEmpty(localised))
                return localised;

            // Fallbacks, in case a hull has no Piece or the world is not up yet.
            string name = clean.ToLowerInvariant();

            if (name == "vikingship_ashlands")
                return "Drakkar";
            if (name == "vikingship")
                return "Longship";

            return clean;
        }

        private static string LocalisedName(string prefabName)
        {
            try
            {
                if (ZNetScene.instance == null || Localization.instance == null)
                    return null;

                GameObject go = ZNetScene.instance.GetPrefab(prefabName);
                if (go == null)
                    return null;

                Piece piece = go.GetComponent<Piece>();
                string token = piece != null ? piece.m_name : null;
                if (string.IsNullOrEmpty(token))
                    return null;

                string text = Localization.instance.Localize(token).Trim();

                // An unresolved token comes back with its own name still in it; that is worse
                // than the prefab id, so it is not an answer.
                return (string.IsNullOrEmpty(text) || text.StartsWith("$") || text.Contains("["))
                    ? null
                    : text;
            }
            catch
            {
                return null;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // DELIVERY
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// A delivery point with nothing already floating in it. The first hull of the day
        /// gets the spot she asked for; the second is walked round the water rather than
        /// born inside the first.
        /// </summary>
        public static Vector3 ResolveLaunchPoint(Vector3 preferred)
        {
            if (IsClear(preferred))
                return preferred;

            for (float radius = 10f; radius <= 30f; radius += 10f)
            {
                for (int i = 0; i < 12; i++)
                {
                    float angle = i * 30f;
                    Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    Vector3 candidate = preferred + dir * radius;
                    candidate.y = preferred.y;

                    if (IsClear(candidate))
                        return candidate;
                }
            }

            // Every berth is taken. Hand her over at the asked-for spot anyway rather than
            // failing the sale - the hulls will shove each other apart, which is untidy but
            // is not a player out of pocket with no boat.
            NjordDebug.Warn("[Shipwright] Every berth at the harbour is occupied; delivering on top of the moorings.");
            return preferred;
        }

        private static bool IsClear(Vector3 point)
        {
            try
            {
                foreach (Collider c in Physics.OverlapSphere(point, ClearRadius))
                {
                    if (c == null)
                        continue;

                    if (c.GetComponentInParent<Ship>() != null)
                        return false;
                }
            }
            catch
            {
                return true;
            }

            return true;
        }

        /// <summary>
        /// Instantiates the hull on this peer, which makes this peer her ZDO owner - right,
        /// because the buyer is the one about to sail her, and Njord's whole authority model
        /// is one owner per hull.
        /// </summary>
        public static Ship SpawnHull(string prefab, Vector3 position, Vector3 facing)
        {
            try
            {
                if (ZNetScene.instance == null)
                    return null;

                GameObject template = ZNetScene.instance.GetPrefab(prefab);
                if (template == null || template.GetComponent<Ship>() == null)
                {
                    NjordDebug.Warn($"[Shipwright] \"{prefab}\" is not a hull this world can build.");
                    return null;
                }

                facing.y = 0f;
                Quaternion rot = facing.sqrMagnitude > 0.01f
                    ? Quaternion.LookRotation(facing.normalized)
                    : Quaternion.identity;

                GameObject go = UnityEngine.Object.Instantiate(template, position, rot);

                // A bought or gifted hull is the buyer's, as if they had built her with the hammer: the Knarr's shop
                // (NjordKnarrShop.IsBuilder) and vanilla's own "built by" both read the piece's creator, and nothing
                // set it, so a bought Knarr could never open her shop (README audit, 2026-11-22).
                Piece piece = go != null ? go.GetComponent<Piece>() : null;
                Player buyer = Player.m_localPlayer;
                if (piece != null && buyer != null)
                {
                    // Vanilla's Piece.SetCreator, minus its crossplay name index (Njord does not reference Splatform):
                    // owner only, and only while no creator is set.
                    try
                    {
                        ZNetView nv = go.GetComponent<ZNetView>();
                        if (nv != null && nv.IsValid() && nv.IsOwner() && piece.GetCreator() == 0L)
                        {
                            HarmonyLib.AccessTools.Field(typeof(Piece), "m_creator").SetValue(piece, buyer.GetPlayerID());
                            nv.GetZDO().Set(ZDOVars.s_creator, buyer.GetPlayerID());
                        }
                    }
                    catch (Exception e) { NjordDebug.Warn($"[Shipwright] Could not mark {prefab} as the buyer's: {e.Message}"); }
                }

                return go != null ? go.GetComponent<Ship>() : null;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Shipwright] Could not launch {prefab}: {e.Message}");
                return null;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // BUYING
        // ─────────────────────────────────────────────────────────────

        public static bool BuyHull(Player player, string prefab, Vector3 launchPoint, Vector3 facing, out string message)
        {
            message = null;

            if (player == null)
            {
                message = NjordText.L("njord_yard_nobody");
                return false;
            }

            NjordShipyardCosts.Cost cost = NjordShipyardCosts.ForHull(prefab);
            if (!cost.IsValid)
            {
                message = NjordText.L("njord_yard_not_for_sale", DisplayName(prefab), cost.ErrorText);
                return false;
            }

            Inventory inventory = player.GetInventory();
            if (!NjordShipyardCosts.CanAfford(inventory, cost))
            {
                message = NjordText.L("njord_yard_cannot_pay", DisplayName(prefab));
                return false;
            }

            Vector3 berth = ResolveLaunchPoint(launchPoint);

            // Payment is taken only once the hull is in the water. A boat that fails to
            // spawn after the timber is gone is the one outcome worth writing code to avoid.
            Ship ship = SpawnHull(prefab, berth, facing);
            if (ship == null)
            {
                message = NjordText.L("njord_yard_launch_failed", DisplayName(prefab));
                return false;
            }

            if (!NjordShipyardCosts.Take(inventory, cost))
            {
                message = NjordText.L("njord_yard_payment_failed");

                if (ZNetScene.instance != null)
                    ZNetScene.instance.Destroy(ship.gameObject);

                return false;
            }

            message = NjordText.L("njord_yard_launched", DisplayName(prefab));
            NjordDebug.Info($"[Shipwright] {player.GetPlayerName()} bought a {prefab} for {NjordShipyardCosts.Describe(cost)}.");

            return true;
        }

        // ─────────────────────────────────────────────────────────────
        // UPGRADING
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// What tier N costs, as a multiple of the hull's own price. A list shorter than the
        /// tier count falls back to the tier number itself, so a truncated config gives the
        /// obvious 2x/3x/4x rather than a free upgrade.
        /// </summary>
        public static float CostMultiplierFor(int targetTier)
        {
            string spec = NjordConfig.Upgrade_CostMultiplier != null ? NjordConfig.Upgrade_CostMultiplier.Value : null;

            if (!string.IsNullOrEmpty(spec))
            {
                string[] parts = spec.Split(',');
                int index = targetTier - 2;   // tier 2 is the first upgrade

                if (index >= 0 && index < parts.Length &&
                    float.TryParse(parts[index].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                    value > 0f && !float.IsInfinity(value))
                {
                    return value;
                }
            }

            return Mathf.Max(1, targetTier);
        }

        public static NjordShipyardCosts.Cost UpgradeCost(Ship ship, out int targetTier)
        {
            targetTier = 0;

            if (ship == null)
                return null;

            int current = NjordShipTier.Get(ship);
            if (current >= NjordShipTier.MaxTier)
                return null;

            targetTier = current + 1;

            string prefab = NjordBarrkbotExport.CleanPrefab(ship.gameObject.name);
            NjordShipyardCosts.Cost baseCost = NjordShipyardCosts.ForHull(prefab);

            return NjordShipyardCosts.Scaled(baseCost, CostMultiplierFor(targetTier));
        }

        public static bool UpgradeShip(Player player, Ship ship, out string message)
        {
            message = null;

            if (!NjordShipTier.UpgradesEnabled)
            {
                message = NjordText.L("njord_yard_no_refit");
                return false;
            }

            if (player == null || ship == null)
            {
                message = NjordText.L("njord_yard_stand_aboard");
                return false;
            }

            int current = NjordShipTier.Get(ship);
            if (current >= NjordShipTier.MaxTier)
            {
                message = NjordText.L("njord_yard_maxed");
                return false;
            }

            NjordShipyardCosts.Cost cost = UpgradeCost(ship, out int targetTier);
            if (cost == null || !cost.IsValid)
            {
                message = NjordText.L("njord_yard_cannot_refit", cost?.ErrorText ?? NjordText.L("njord_cost_no_price"));
                return false;
            }

            Inventory inventory = player.GetInventory();
            if (!NjordShipyardCosts.Take(inventory, cost))
            {
                message = NjordText.L("njord_yard_cannot_pay_refit");
                return false;
            }

            NjordShipTier.Set(ship, targetTier);

            string name = NjordShipName.Get(ship);
            message = string.IsNullOrEmpty(name)
                ? NjordText.L("njord_yard_refitted", NjordShipTier.Stars(targetTier))
                : NjordText.L("njord_yard_refitted_named", name, NjordShipTier.Stars(targetTier));

            NjordDebug.Info($"[Shipwright] {player.GetPlayerName()} refitted a {ship.gameObject.name} to tier {targetTier}.");
            return true;
        }
    }
}
