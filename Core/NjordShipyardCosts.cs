using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// What a hull costs, and whether you are carrying it.
    ///
    /// Costs are authored as "PREFAB:AMOUNT,PREFAB:AMOUNT" in synced config, so the server
    /// decides prices and every client reads the same table. Prefab names rather than
    /// display names: "DeerHide" is the same string in every language, "$item_deerhide"
    /// is an implementation detail of the item, and "Deer hide" is neither.
    ///
    /// The counting and taking are done against the item's SHARED name, because that is
    /// what <see cref="Inventory.CountItems"/> and <see cref="Inventory.RemoveItem"/> key
    /// on - the same pair vanilla StoreGui uses for coins. Resolving prefab to shared name
    /// needs ObjectDB, which is why nothing here is parsed until it is first asked for.
    ///
    /// A line naming an item this world does not have makes the whole cost INVALID, and an
    /// invalid cost takes its hull out of the shop with a logged reason. The alternative -
    /// skipping the line - would quietly sell a longship for whatever was left of its price.
    /// </summary>
    public static class NjordShipyardCosts
    {
        public sealed class CostLine
        {
            public string Prefab;      // "DeerHide"
            public string SharedName;  // "$item_deerhide" - what Inventory keys on
            public int    Amount;

            /// <summary>Localized name for the shop, falling back to the prefab name.</summary>
            public string Display
            {
                get
                {
                    try
                    {
                        if (Localization.instance != null && !string.IsNullOrEmpty(SharedName))
                            return Localization.instance.Localize(SharedName);
                    }
                    catch { }

                    return Prefab;
                }
            }
        }

        public sealed class Cost
        {
            public readonly List<CostLine> Lines = new List<CostLine>();

            /// <summary>Null when the cost is usable; otherwise why it is not, in English (the log).</summary>
            public string Error;

            /// <summary>The same reason as a 9L key and its words, for the player (<see cref="ErrorText"/>).</summary>
            public string ErrorKey;
            public object[] ErrorWords;

            public bool IsValid => Error == null;

            /// <summary>Why it cannot be bought, in the player's language.</summary>
            public string ErrorText => Error == null ? null : ErrorKey != null ? NjordText.L(ErrorKey, ErrorWords) : Error;

            public void Fail(string key, params object[] words)
            {
                ErrorKey = key;
                ErrorWords = words;
                Error = NjordText.En(key, words);
            }
        }

        // Cleared with the world, because ObjectDB is rebuilt with it. The spec is cached
        // beside the parsed cost so that an admin editing a price - or the server syncing
        // one down mid-session - is picked up on the next draw rather than at the next
        // world load.
        private static readonly Dictionary<string, Cost> Cache =
            new Dictionary<string, Cost>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> CachedSpec =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static void Reset()
        {
            Cache.Clear();
            CachedSpec.Clear();
        }

        // ─────────────────────────────────────────────────────────────
        // PARSING
        // ─────────────────────────────────────────────────────────────

        public static Cost Parse(string spec)
        {
            var cost = new Cost();

            if (string.IsNullOrEmpty(spec) || spec.Trim().Length == 0)
            {
                cost.Fail("njord_cost_none");
                return cost;
            }

            if (ObjectDB.instance == null)
            {
                cost.Fail("njord_cost_no_db");
                return cost;
            }

            foreach (string raw in spec.Split(','))
            {
                string entry = raw.Trim();
                if (entry.Length == 0)
                    continue;

                int colon = entry.LastIndexOf(':');
                if (colon <= 0 || colon == entry.Length - 1)
                {
                    cost.Fail("njord_cost_format", entry);
                    return cost;
                }

                string prefab = entry.Substring(0, colon).Trim();
                string amountText = entry.Substring(colon + 1).Trim();

                if (!int.TryParse(amountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int amount) || amount <= 0)
                {
                    cost.Fail("njord_cost_amount", entry);
                    return cost;
                }

                string shared = ResolveSharedName(prefab);
                if (shared == null)
                {
                    string guess = NearestItemName(prefab);
                    if (guess == null)
                        cost.Fail("njord_cost_no_item", prefab);
                    else
                        cost.Fail("njord_cost_no_item_guess", prefab, guess);
                    return cost;
                }

                cost.Lines.Add(new CostLine { Prefab = prefab, SharedName = shared, Amount = amount });
            }

            if (cost.Lines.Count == 0)
                cost.Fail("njord_cost_none");

            return cost;
        }

        /// <summary>
        /// The closest real item id to one that does not exist.
        ///
        /// Worth the few lines because the ids are not guessable and the near misses are the
        /// rule rather than the exception: the item the game calls "Ancient Bark" has the
        /// prefab id ElderBark, and "Bronze nails" is BronzeNails, plural. Njord shipped both
        /// wrong in its own defaults, and the message said only that the item did not exist -
        /// which is true, unhelpful, and identical whether the id is a typo or a mod that is
        /// not installed. Naming the likely answer turns a dead end into a correction.
        /// </summary>
        private static string NearestItemName(string wanted)
        {
            try
            {
                if (ObjectDB.instance == null || string.IsNullOrEmpty(wanted))
                    return null;

                string want = wanted.ToLowerInvariant();
                string best = null;
                int bestScore = int.MaxValue;

                foreach (GameObject item in ObjectDB.instance.m_items)
                {
                    if (item == null)
                        continue;

                    string name = item.name;
                    string lower = name.ToLowerInvariant();

                    // Only offer something recognisably close, so a wrong guess is never louder
                    // than the plain "does not exist".
                    int score;
                    if (lower == want)                       score = 0;
                    else if (lower == want + "s")            score = 1;   // BronzeNail -> BronzeNails
                    else if (want == lower + "s")            score = 1;
                    else if (lower.Contains(want) || want.Contains(lower)) score = 2 + Mathf.Abs(lower.Length - want.Length);
                    else continue;

                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = name;
                    }
                }

                return bestScore <= 6 ? best : null;
            }
            catch
            {
                return null;
            }
        }

        private static string ResolveSharedName(string prefab)
        {
            try
            {
                GameObject go = ObjectDB.instance.GetItemPrefab(prefab);
                if (go == null)
                    return null;

                ItemDrop drop = go.GetComponent<ItemDrop>();
                if (drop == null || drop.m_itemData == null || drop.m_itemData.m_shared == null)
                    return null;

                return drop.m_itemData.m_shared.m_name;
            }
            catch
            {
                return null;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // LOOKUP
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// The price of one hull, at tier 1. Vanilla hulls have entries of their own; every
        /// other hull - OdinShip, OdinShipPlus, anything else registered later - falls to
        /// the default, which is why a modded fleet is priced rather than unsellable.
        /// </summary>
        public static Cost ForHull(string prefab)
        {
            string key = NjordBarrkbotExport.CleanPrefab(prefab ?? string.Empty);
            string spec = SpecForHull(key);

            if (Cache.TryGetValue(key, out Cost cached) &&
                CachedSpec.TryGetValue(key, out string cachedSpec) &&
                cachedSpec == spec)
                return cached;

            Cost cost = Parse(spec);

            if (!cost.IsValid)
                NjordDebug.Warn($"[Shipwright] {key} is not for sale: {cost.Error} (\"{spec}\").");

            Cache[key]      = cost;
            CachedSpec[key] = spec;

            return cost;
        }

        private static string SpecForHull(string key)
        {
            // Matched the way the speed table matches, so a hull priced here is a hull
            // capped there: the vanilla longship and drakkar are VikingShip prefabs, and
            // Ashlands is tested first because "vikingship" is a substring of it.
            string name = key.ToLowerInvariant();

            if (name.Contains("trailership"))
                return Value(NjordConfig.Vendor_Cost_Knarr);
            if (name.Contains("raft"))
                return Value(NjordConfig.Vendor_Cost_Raft);
            if (name.Contains("karve"))
                return Value(NjordConfig.Vendor_Cost_Karve);
            if (name.Contains("vikingship_ashlands") || name.Contains("drakkar"))
                return Value(NjordConfig.Vendor_Cost_Drakkar);
            if (name.Contains("vikingship") || name.Contains("longship"))
                return Value(NjordConfig.Vendor_Cost_Longship);

            return Value(NjordConfig.Vendor_Cost_Default);
        }

        private static string Value(ServerSync.SyncedConfigEntry<string> entry)
        {
            return entry != null ? entry.Value : string.Empty;
        }

        /// <summary>
        /// The same cost with every amount multiplied and rounded up, for upgrade tiers.
        /// Rounded up rather than down so a x2 upgrade is never cheaper than two hulls'
        /// worth of the cheap lines by rounding error.
        /// </summary>
        public static Cost Scaled(Cost baseCost, float multiplier)
        {
            var scaled = new Cost { Error = baseCost.Error, ErrorKey = baseCost.ErrorKey, ErrorWords = baseCost.ErrorWords };

            if (!baseCost.IsValid)
                return scaled;

            foreach (CostLine line in baseCost.Lines)
            {
                scaled.Lines.Add(new CostLine
                {
                    Prefab     = line.Prefab,
                    SharedName = line.SharedName,
                    Amount     = Mathf.Max(1, Mathf.CeilToInt(line.Amount * multiplier))
                });
            }

            return scaled;
        }

        // ─────────────────────────────────────────────────────────────
        // INVENTORY
        // ─────────────────────────────────────────────────────────────

        public static int Have(Inventory inventory, CostLine line)
        {
            if (inventory == null || line == null)
                return 0;

            try
            {
                return inventory.CountItems(line.SharedName);
            }
            catch
            {
                return 0;
            }
        }

        public static bool CanAfford(Inventory inventory, Cost cost)
        {
            if (inventory == null || cost == null || !cost.IsValid)
                return false;

            foreach (CostLine line in cost.Lines)
            {
                if (Have(inventory, line) < line.Amount)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Takes the whole cost or none of it. The affordability check is repeated here
        /// rather than trusted from the caller, because between the shop drawing a green
        /// line and the player clicking Buy the inventory can have changed - and a partial
        /// take is a player robbed of half a longship.
        /// </summary>
        public static bool Take(Inventory inventory, Cost cost)
        {
            if (!CanAfford(inventory, cost))
                return false;

            try
            {
                foreach (CostLine line in cost.Lines)
                    inventory.RemoveItem(line.SharedName, line.Amount);

                return true;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Shipwright] Could not take payment: {e.Message}");
                return false;
            }
        }

        public static string Describe(Cost cost)
        {
            if (cost == null || !cost.IsValid)
                return "not for sale";

            var sb = new StringBuilder();
            foreach (CostLine line in cost.Lines)
            {
                if (sb.Length > 0)
                    sb.Append(", ");

                sb.Append(line.Amount).Append(' ').Append(line.Display);
            }

            return sb.ToString();
        }
    }
}
