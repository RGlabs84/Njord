using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Trade runs: crates of trade goods bought from the Harbourmaster for coins and sold to a trader out of a moored
    /// Knarr's hold, for more the further they were carried.
    ///
    /// The crate is a runtime clone of vanilla's Wood item wearing the Trailership's own braided-crate mesh (Njord
    /// ships no assets). It weighs 40, does not stack (each crate keeps where it was bought, and a stack would
    /// launder a far origin onto near crates) and cannot go through a portal: it has to be shipped.
    ///
    /// Buying is paid client-side, as vanilla StoreGui and Njord's shipyard both are. Selling changes the Knarr's
    /// hold, so it is done by the hold's ZDO owner (<see cref="NjordKnarrNet"/>), the way vanilla's own container
    /// RPCs work.
    /// </summary>
    public static class NjordTrade
    {
        public const string GoodsPrefabName = "Njord_TradeGoods";
        public const string OriginKey = "njord_origin";
        private const string BaseItem = "Wood";
        private const string CrateMeshPath = "ship/visual/Customize/storage/default (4)";
        private const string IconPiece = "piece_chest_wood";

        public const string GoodsToken = "njord_tradegoods";
        public const string GoodsDescriptionToken = "njord_tradegoods_description";

        private static GameObject _prefab;
        private static GameObject _holder;
        private static bool _buildFailed;

        public static GameObject Prefab => _prefab;

        public static bool Enabled => NjordKnarr.Enabled && (NjordConfig.Trade_Enable == null || NjordConfig.Trade_Enable.Value);

        public static int GoodsPrice => NjordConfig.Trade_GoodsPrice != null ? Mathf.Max(1, NjordConfig.Trade_GoodsPrice.Value) : 60;

        public static float SellRadius => NjordConfig.Trade_SellRadius != null ? NjordConfig.Trade_SellRadius.Value : 40f;

        public static IEnumerable<KeyValuePair<string, string>> Words()
        {
            yield return new KeyValuePair<string, string>(GoodsToken, "Trade goods");
            yield return new KeyValuePair<string, string>(GoodsDescriptionToken,
                "A crate of the Harbourmaster's wares. Too heavy and too precious for a portal: carry it in a Knarr's hold to a far trader, " +
                "who pays more the further it has come.");
        }

        public static bool IsGoods(ItemDrop.ItemData item) =>
            item != null && item.m_dropPrefab != null && item.m_dropPrefab.name == GoodsPrefabName;

        // ─────────────────────────────────────────────────────────────
        // THE ITEM
        // ─────────────────────────────────────────────────────────────

        /// <summary>From the ZNetScene.Awake postfix (after the Knarr, whose Trailership source holds the crate
        /// mesh): built once, registered in every ZNetScene and ObjectDB. Drops are networked, so every peer needs it.</summary>
        public static void EnsureRegistered(ZNetScene scene)
        {
            if (scene == null || !NjordKnarr.Enabled)
                return;

            try
            {
                if (_prefab == null && !_buildFailed)
                {
                    _prefab = Build(scene);
                    _buildFailed = _prefab == null;
                }

                if (_prefab == null)
                    return;

                if (!scene.m_prefabs.Contains(_prefab))
                    scene.m_prefabs.Add(_prefab);
                var named = (Dictionary<int, GameObject>)AccessTools.Field(typeof(ZNetScene), "m_namedPrefabs").GetValue(scene);
                named[GoodsPrefabName.GetStableHashCode()] = _prefab;

                RegisterInObjectDB(ObjectDB.instance);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Trade] Could not register the trade goods: {e}");
            }
        }

        /// <summary>From ObjectDB.Awake / CopyOtherDB postfixes, and after the build.</summary>
        public static void RegisterInObjectDB(ObjectDB db)
        {
            if (db == null || _prefab == null)
                return;

            if (!db.m_items.Contains(_prefab))
            {
                db.m_items.RemoveAll(i => i != null && i.name == GoodsPrefabName);
                db.m_items.Add(_prefab);
                AccessTools.Method(typeof(ObjectDB), "UpdateRegisters")?.Invoke(db, null);
            }

            // The icon comes from a piece, and pieces are only reachable once the hammer is in the database.
            ItemDrop drop = _prefab.GetComponent<ItemDrop>();
            var shared = drop.m_itemData.m_shared;
            if (shared.m_icons == null || shared.m_icons.Length == 0 || shared.m_icons[0] == null || shared.m_icons[0].name.StartsWith("wood", StringComparison.OrdinalIgnoreCase))
            {
                Sprite icon = PieceIcon(db, IconPiece);
                if (icon != null)
                    shared.m_icons = new[] { icon };
            }
        }

        private static Sprite PieceIcon(ObjectDB db, string pieceName)
        {
            GameObject hammer = db.GetItemPrefab("Hammer");
            PieceTable table = hammer != null ? hammer.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces : null;
            GameObject piece = table?.m_pieces.FirstOrDefault(p => p != null && p.name == pieceName);
            return piece != null ? piece.GetComponent<Piece>()?.m_icon : null;
        }

        private static GameObject Build(ZNetScene scene)
        {
            GameObject baseItem = scene.GetPrefab(BaseItem);
            GameObject trader = scene.GetPrefab(NjordKnarr.PrefabName);
            // The Knarr replaced the Trailership in this scene already; the deck it carries is the Trailership's.
            Transform crate = trader != null ? trader.transform.Find(CrateMeshPath) : null;

            if (baseItem == null || crate == null)
            {
                NjordDebug.Warn($"[Trade] Cannot build the trade goods: {(baseItem == null ? BaseItem + " is missing" : "the Knarr's crate (" + CrateMeshPath + ") is missing")}.");
                return null;
            }

            MeshFilter crateFilter = crate.GetComponent<MeshFilter>();
            MeshRenderer crateRenderer = crate.GetComponent<MeshRenderer>();
            if (crateFilter == null || crateFilter.sharedMesh == null || crateRenderer == null)
            {
                NjordDebug.Warn("[Trade] The Knarr's crate has no mesh; the trade goods are not built.");
                return null;
            }

            _holder = new GameObject("Njord_TradeHolder");
            _holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_holder);

            GameObject goods = UnityEngine.Object.Instantiate(baseItem, _holder.transform, false);
            goods.name = GoodsPrefabName;

            // The log's visual becomes the crate, at the crate's size on deck.
            MeshFilter filter = goods.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault();
            if (filter != null)
            {
                filter.sharedMesh = crateFilter.sharedMesh;
                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.sharedMaterials = crateRenderer.sharedMaterials;

                filter.transform.localPosition = Vector3.zero;
                filter.transform.localRotation = Quaternion.identity;
                filter.transform.localScale = crate.lossyScale;

                MeshCollider mc = filter.GetComponent<MeshCollider>();
                if (mc != null)
                {
                    mc.sharedMesh = crateFilter.sharedMesh;
                    mc.convex = true;
                }
            }

            ItemDrop drop = goods.GetComponent<ItemDrop>();
            var shared = drop.m_itemData.m_shared;
            shared.m_name = "$" + GoodsToken;
            shared.m_description = "$" + GoodsDescriptionToken;
            shared.m_weight = 40f;
            shared.m_maxStackSize = 1;
            shared.m_teleportable = false;
            shared.m_value = 0;   // never sellable through StoreGui: only out of a Knarr's hold
            shared.m_itemType = ItemDrop.ItemData.ItemType.Material;
            drop.m_itemData.m_dropPrefab = goods;
            drop.m_itemData.m_stack = 1;

            NjordDebug.Log("[Trade] Built the trade goods crate.");
            return goods;
        }

        // ─────────────────────────────────────────────────────────────
        // PRICES
        // ─────────────────────────────────────────────────────────────

        public static string FormatOrigin(Vector3 at) =>
            at.x.ToString("0.#", CultureInfo.InvariantCulture) + "," + at.z.ToString("0.#", CultureInfo.InvariantCulture);

        public static bool TryOrigin(ItemDrop.ItemData item, out Vector2 origin)
        {
            origin = default;
            if (item?.m_customData == null || !item.m_customData.TryGetValue(OriginKey, out string text))
                return false;

            string[] parts = text.Split(',');
            if (parts.Length != 2
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                return false;

            origin = new Vector2(x, z);
            return true;
        }

        /// <summary>What a trader at <paramref name="sellAt"/> pays for this crate. A crate with no origin (spawned,
        /// or from a mod that copied it) pays the floor, as if it had not moved.</summary>
        public static int PriceFor(ItemDrop.ItemData item, Vector3 sellAt)
        {
            float km = 0f;
            if (TryOrigin(item, out Vector2 o))
                km = Vector2.Distance(o, new Vector2(sellAt.x, sellAt.z)) / 1000f;

            return Price(GoodsPrice, km,
                NjordConfig.Trade_FloorMultiplier != null ? NjordConfig.Trade_FloorMultiplier.Value : 0.8f,
                NjordConfig.Trade_PerKm != null ? NjordConfig.Trade_PerKm.Value : 0.6f,
                NjordConfig.Trade_CapMultiplier != null ? NjordConfig.Trade_CapMultiplier.Value : 4f);
        }

        public static int Price(int basePrice, float km, float floor, float perKm, float cap)
        {
            float multiple = Mathf.Min(Mathf.Max(0f, floor + perKm * Mathf.Max(0f, km)), Mathf.Max(0f, cap));
            return Mathf.Max(0, Mathf.RoundToInt(basePrice * multiple));
        }

        // ─────────────────────────────────────────────────────────────
        // BUYING (Harbourmaster, client-side like StoreGui)
        // ─────────────────────────────────────────────────────────────

        public static int Coins(Player player) => player != null ? player.GetInventory().CountItems("$item_coins") : 0;

        /// <summary>Takes the coins and hands over <paramref name="count"/> crates stamped with where they were bought.
        /// A crate that does not fit is set down at the buyer's feet, as vanilla does with a full inventory.</summary>
        public static bool Buy(Player player, Vector3 boughtAt, int count, out string message)
        {
            message = "";
            if (player == null || _prefab == null || !Enabled)
            {
                message = "The Harbourmaster has no trade goods today.";
                return false;
            }

            int cost = GoodsPrice * count;
            if (Coins(player) < cost)
            {
                message = $"{count} crate{(count == 1 ? "" : "s")} cost {cost} coins; you have {Coins(player)}.";
                return false;
            }

            player.GetInventory().RemoveItem("$item_coins", cost);

            int dropped = 0;
            for (int i = 0; i < count; i++)
            {
                ItemDrop.ItemData crate = NewCrate(boughtAt);
                if (!player.GetInventory().AddItem(crate))
                {
                    Vector3 at = player.transform.position + player.transform.forward * 1.2f + Vector3.up;
                    ItemDrop.DropItem(crate, 1, at, Quaternion.identity);
                    dropped++;
                }
            }

            message = $"Bought {count} crate{(count == 1 ? "" : "s")} of trade goods for {cost} coins." +
                      (dropped > 0 ? $" {dropped} would not fit and {(dropped == 1 ? "is" : "are")} at your feet." : "") +
                      " Ship them far in a Knarr's hold.";
            return true;
        }

        public static ItemDrop.ItemData NewCrate(Vector3 boughtAt)
        {
            ItemDrop.ItemData crate = _prefab.GetComponent<ItemDrop>().m_itemData.Clone();
            crate.m_dropPrefab = _prefab;
            crate.m_stack = 1;
            crate.m_customData = new Dictionary<string, string> { [OriginKey] = FormatOrigin(boughtAt) };
            return crate;
        }

        // ─────────────────────────────────────────────────────────────
        // SELLING (out of a moored Knarr's hold)
        // ─────────────────────────────────────────────────────────────

        /// <summary>The Knarr moored nearest a trader, within the sale radius, that has trade goods in her hold.</summary>
        public static Ship KnarrNear(Vector3 traderAt, out int crates, out int coins)
        {
            crates = 0;
            coins = 0;
            Ship best = null;
            float bestDist = float.MaxValue;

            foreach (Ship ship in UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None))
            {
                if (!NjordKnarr.IsKnarr(ship))
                    continue;

                float d = Vector3.Distance(ship.transform.position, traderAt);
                if (d > SellRadius || d >= bestDist)
                    continue;

                Inventory hold = ship.GetComponentInChildren<Container>()?.GetInventory();
                if (hold == null)
                    continue;

                int n = 0, c = 0;
                foreach (ItemDrop.ItemData item in hold.GetAllItems())
                {
                    if (!IsGoods(item))
                        continue;
                    n++;
                    c += PriceFor(item, traderAt);
                }

                if (n == 0)
                    continue;

                best = ship;
                bestDist = d;
                crates = n;
                coins = c;
            }

            return best;
        }

        /// <summary>
        /// Done by the hold's ZDO owner: every crate in the hold is sold to the trader at <paramref name="traderAt"/>,
        /// and the coins are put in the crates' place. Removing a crate always frees a slot and no crate fetches more
        /// than a coin stack holds, so the coins always fit.
        /// </summary>
        public static bool SellFromHold(Ship ship, Vector3 traderAt, out int sold, out int coins, out string why)
        {
            sold = 0;
            coins = 0;
            why = "";

            if (!Enabled) { why = "Trade runs are turned off on this server."; return false; }

            Container container = ship != null ? ship.GetComponentInChildren<Container>() : null;
            Inventory hold = container != null ? container.GetInventory() : null;
            if (hold == null) { why = "She has no hold."; return false; }

            if (Vector3.Distance(ship.transform.position, traderAt) > SellRadius + 2f)
            {
                why = $"Moor her within {SellRadius:0} m of the trader.";
                return false;
            }

            if (!NjordKnarrShop.IsMoored(ship)) { why = "She has to be moored, not sailing."; return false; }
            if (container.IsInUse()) { why = "Someone has her hold open."; return false; }

            GameObject coinPrefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab("Coins") : null;
            if (coinPrefab == null) { why = "There are no coins in this world."; return false; }

            List<ItemDrop.ItemData> crates = hold.GetAllItems().Where(IsGoods).ToList();
            if (crates.Count == 0) { why = "There are no trade goods in her hold."; return false; }

            foreach (ItemDrop.ItemData crate in crates)
            {
                coins += PriceFor(crate, traderAt);
                hold.RemoveItem(crate);
                sold++;
            }

            if (coins > 0 && !hold.AddItem(coinPrefab, coins))
                NjordDebug.Warn($"[Trade] {coins} coins did not fully fit in the hold after selling {sold} crates.");

            return true;
        }
    }
}
