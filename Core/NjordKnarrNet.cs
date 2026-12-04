using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// The Knarr's RPCs, on the ship's own ZNetView so a call reaches whichever client owns her ZDO (and so her hold),
    /// the way vanilla's container RPCs do. On the prefab, so every Knarr carries it.
    ///
    ///   Njord_KnarrSell(traderPos)              seller -> owner   sell every crate of trade goods to that trader
    ///   Njord_KnarrSold(sold, coins, why)       owner  -> seller
    ///   Njord_ShopSet(playerId, prices)         builder -> owner  the price list (and open/shut)
    ///   Njord_ShopDeal(package)                 buyer  -> owner   one deal (NjordKnarrShop.Deal)
    ///   Njord_ShopDealt(package)                owner  -> buyer   the answer, with the delivery when settled
    ///   Njord_ShopAck(playerId, id)             buyer  -> owner   the delivery landed: clear the owed row
    ///   Njord_ShopClaim(playerId)               buyer  -> owner   resend everything still owed to me
    /// </summary>
    public class NjordKnarrNet : MonoBehaviour
    {
        private ZNetView _nview;
        private Ship _ship;
        private Container _container;
        private float _lastClaim = -10f;

        private void Awake()
        {
            _nview = GetComponent<ZNetView>();
            _ship = GetComponent<Ship>();
            _container = GetComponentInChildren<Container>();

            if (_nview == null || _nview.GetZDO() == null)
                return;   // the hammer's placement ghost

            _nview.Register<Vector3>("Njord_KnarrSell", RPC_Sell);
            _nview.Register<int, int, string>("Njord_KnarrSold", RPC_Sold);
            _nview.Register<long, string>("Njord_ShopSet", RPC_ShopSet);
            _nview.Register<ZPackage>("Njord_ShopDeal", RPC_ShopDeal);
            _nview.Register<ZPackage>("Njord_ShopDealt", RPC_ShopDealt);
            _nview.Register<long, string>("Njord_ShopAck", RPC_ShopAck);
            _nview.Register<long>("Njord_ShopClaim", RPC_ShopClaim);
        }

        public static NjordKnarrNet Of(Ship ship) => ship != null ? ship.GetComponent<NjordKnarrNet>() : null;

        // ─────────────────────────────────────────────────────────────
        // TRADE RUNS
        // ─────────────────────────────────────────────────────────────

        public void RequestSell(Vector3 traderAt) => _nview.InvokeRPC("Njord_KnarrSell", traderAt);

        private void RPC_Sell(long sender, Vector3 traderAt)
        {
            if (!_nview.IsOwner())
                return;

            bool ok = NjordTrade.SellFromHold(_ship, traderAt, out int sold, out int coins, out string why);
            if (ok)
                NjordDebug.Log($"[Trade] Sold {sold} crate(s) of trade goods from the Knarr's hold for {coins} coins (trader at {traderAt}).");
            _nview.InvokeRPC(sender, "Njord_KnarrSold", ok ? sold : 0, ok ? coins : 0, ok ? "" : why);
        }

        private void RPC_Sold(long sender, int sold, int coins, string why)
        {
            Player p = Player.m_localPlayer;
            if (p == null)
                return;

            if (sold > 0)
                p.Message(MessageHud.MessageType.Center, NjordText.Count("njord_trade_sold", sold, coins));
            else
                p.Message(MessageHud.MessageType.Center, string.IsNullOrEmpty(why) ? NjordText.L("njord_trade_nothing_sold") : NjordText.FromWire(why));

            NjordKnarrClient.LastSale = (sold, coins, why);
        }

        // ─────────────────────────────────────────────────────────────
        // SHOP
        // ─────────────────────────────────────────────────────────────

        public void RequestSetPrices(long playerId, NjordKnarrShop.PriceList list) =>
            _nview.InvokeRPC("Njord_ShopSet", playerId, NjordKnarrShop.Encode(list));

        private void RPC_ShopSet(long sender, long playerId, string prices)
        {
            if (!_nview.IsOwner())
                return;

            // The builder only. The id is the caller's word (TRAILERSHIP-PLAN.md section 3, trust): the same check
            // vanilla's private containers make.
            if (!NjordKnarrShop.IsBuilder(_ship, playerId))
                return;

            _nview.GetZDO().Set(NjordKnarrShop.KeyPrices, NjordKnarrShop.Encode(NjordKnarrShop.Decode(prices)));
        }

        public void RequestDeal(NjordKnarrShop.Deal d)
        {
            var pkg = new ZPackage();
            pkg.Write(1);   // format
            pkg.Write(d.Nonce);
            pkg.Write(d.Buyer);
            pkg.Write(d.Prefab ?? "");
            pkg.Write(d.Quality);
            pkg.Write(d.Count);
            pkg.Write(d.UnitPriceSeen);
            pkg.Write(d.CoinsHave);
            _nview.InvokeRPC("Njord_ShopDeal", pkg);
        }

        private void RPC_ShopDeal(long sender, ZPackage pkg)
        {
            if (!_nview.IsOwner())
                return;

            NjordKnarrShop.Deal d = null;
            try
            {
                if (pkg.ReadInt() == 1)
                    d = new NjordKnarrShop.Deal
                    {
                        Nonce = pkg.ReadLong(),
                        Buyer = pkg.ReadLong(),
                        Prefab = pkg.ReadString(),
                        Quality = pkg.ReadInt(),
                        Count = pkg.ReadInt(),
                        UnitPriceSeen = pkg.ReadInt(),
                        CoinsHave = pkg.ReadInt()
                    };
            }
            catch { d = null; }

            NjordKnarrShop.Answer a = NjordKnarrShop.Settle(_ship, _container, d);
            if (a.Ok)
                NjordDebug.Log($"[Shop] Settled {d.Count} x {d.Prefab} q{d.Quality} at {a.UnitPrice} for buyer {d.Buyer}: delivery {a.Delivery.Id}.");
            _nview.InvokeRPC(sender, "Njord_ShopDealt", PackAnswer(d?.Nonce ?? 0L, a));
        }

        private static ZPackage PackAnswer(long nonce, NjordKnarrShop.Answer a)
        {
            var pkg = new ZPackage();
            pkg.Write(1);
            pkg.Write(nonce);
            pkg.Write(a.Ok);
            pkg.Write(a.Reason ?? "");
            pkg.Write(a.UnitPrice);
            pkg.Write(a.Delivery?.Id ?? "");
            pkg.Write(a.Delivery?.Coins ?? 0);
            pkg.Write(a.Delivery?.Package ?? new byte[0]);
            return pkg;
        }

        private void RPC_ShopDealt(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg.ReadInt() != 1)
                    return;

                long nonce = pkg.ReadLong();
                var a = new NjordKnarrShop.Answer { Ok = pkg.ReadBool(), Reason = pkg.ReadString(), UnitPrice = pkg.ReadInt() };
                string id = pkg.ReadString();
                int coins = pkg.ReadInt();
                byte[] goods = pkg.ReadByteArray();
                if (a.Ok)
                    a.Delivery = new NjordKnarrShop.OwedRow { Id = id, Buyer = NjordKnarrClient.LocalId, Coins = coins, Package = goods };

                NjordKnarrClient.OnAnswer(this, nonce, a);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Shop] Could not read the shop's answer: {e.Message}");
            }
        }

        public void Ack(string id) => _nview.InvokeRPC("Njord_ShopAck", NjordKnarrClient.LocalId, id);

        private void RPC_ShopAck(long sender, long playerId, string id)
        {
            if (_nview.IsOwner())
                NjordKnarrShop.Ack(_ship, playerId, id);
        }

        public void Claim() => _nview.InvokeRPC("Njord_ShopClaim", NjordKnarrClient.LocalId);

        private void RPC_ShopClaim(long sender, long playerId)
        {
            if (!_nview.IsOwner())
                return;

            // One claim every few seconds per hull: a resend is a whole package per row (Valkyrie's Cargo's
            // VCargo_claim was an amplifier until it had a cooldown).
            if (Time.time - _lastClaim < 3f)
                return;
            _lastClaim = Time.time;

            foreach (var row in NjordKnarrShop.OwedTo(_ship, playerId))
                _nview.InvokeRPC(sender, "Njord_ShopDealt", PackAnswer(0L, new NjordKnarrShop.Answer { Ok = true, Delivery = row }));
        }

        public Ship Ship => _ship;
    }

    /// <summary>
    /// The buyer's side of a deal: the inbox of deliveries already applied, and the one place a shop deal touches
    /// the player's pack. Ported from Valkyrie's Cargo's DealApplier and InboxStore: check everything first, remove
    /// (the coins), then add (the goods); roll back the removal if an add fails; ack only what fully landed.
    /// </summary>
    public static class NjordKnarrClient
    {
        public static long LocalId => Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerID() : 0L;

        /// <summary>The panel's last word: (nonce, answer), and the last sale from a hold.</summary>
        public static (long nonce, NjordKnarrShop.Answer answer) LastAnswer;
        public static (int sold, int coins, string why) LastSale;
        public static string LastApplied;

        private static readonly System.Random Rng = new System.Random();

        public static long NewNonce()
        {
            var b = new byte[8];
            lock (Rng) Rng.NextBytes(b);
            long n = BitConverter.ToInt64(b, 0);
            return n == 0 ? 1 : n;
        }

        public static void OnAnswer(NjordKnarrNet net, long nonce, NjordKnarrShop.Answer a)
        {
            LastAnswer = (nonce, a);
            if (!a.Ok || a.Delivery == null || string.IsNullOrEmpty(a.Delivery.Id))
                return;

            if (Inbox.Contains(a.Delivery.Id))
            {
                net.Ack(a.Delivery.Id);   // already applied, the ack was lost: say so again, apply nothing
                return;
            }

            if (Apply(a.Delivery, out string why))
            {
                Inbox.Add(a.Delivery.Id);
                LastApplied = a.Delivery.Id;
                net.Ack(a.Delivery.Id);
                Player.m_localPlayer?.Message(MessageHud.MessageType.Center, NjordText.L("njord_shop_bought_for", a.Delivery.Coins));
            }
            else
            {
                Player.m_localPlayer?.Message(MessageHud.MessageType.Center, NjordText.L("njord_shop_waiting", why));
            }
        }

        /// <summary>Null when the whole delivery can be applied now; else why not, in words.</summary>
        public static string CanApply(NjordKnarrShop.OwedRow row, List<ItemDrop.ItemData> goods)
        {
            Player p = Player.m_localPlayer;
            Inventory inv = p != null ? p.GetInventory() : null;
            if (inv == null) return NjordText.L("njord_shop_not_in_world");
            if (inv.CountItems("$item_coins") < row.Coins) return NjordText.L("njord_shop_need_coins", row.Coins);

            // Room: try the goods in a copy of the pack, after the coins have gone.
            var trial = new Inventory("njord_trial", null, inv.GetWidth(), inv.GetHeight());
            foreach (var item in inv.GetAllItems()) trial.AddItem(item.Clone(), item.m_gridPos);
            trial.RemoveItem("$item_coins", row.Coins);
            foreach (var g in goods)
                if (!trial.AddItem(g.Clone())) return NjordText.L("njord_shop_pack_full");
            return null;
        }

        public static bool Apply(NjordKnarrShop.OwedRow row, out string why)
        {
            List<ItemDrop.ItemData> goods = NjordKnarrShop.Unpack(row.Package);
            why = CanApply(row, goods);
            if (why != null)
                return false;

            Inventory inv = Player.m_localPlayer.GetInventory();
            inv.RemoveItem("$item_coins", row.Coins);

            var added = new List<ItemDrop.ItemData>();
            foreach (var g in goods)
            {
                ItemDrop.ItemData copy = g.Clone();
                if (!inv.AddItem(copy))
                {
                    // Roll back: the goods that went in come out, the coins go back. The row stays owed.
                    foreach (var a in added) inv.RemoveItem(a);
                    GameObject coins = ObjectDB.instance?.GetItemPrefab("Coins");
                    if (coins != null) inv.AddItem(coins, row.Coins);
                    why = NjordText.L("njord_shop_pack_full");
                    return false;
                }
                added.Add(copy);
            }
            return true;
        }

        /// <summary>Delivery ids already applied on this machine: a bounded file, so a redelivery is recognised and
        /// never applied twice (Valkyrie's Cargo's InboxStore).</summary>
        public static class Inbox
        {
            private const int Cap = 500;
            private static List<string> _ids;
            private static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "wubarrk.njord.shop-inbox.txt");

            private static List<string> Ids
            {
                get
                {
                    if (_ids != null) return _ids;
                    _ids = new List<string>();
                    try { if (File.Exists(FilePath)) _ids.AddRange(File.ReadAllLines(FilePath).Where(l => l.Length > 0)); }
                    catch (Exception e) { NjordDebug.Warn($"[Shop] Could not read the inbox: {e.Message}"); }
                    return _ids;
                }
            }

            public static bool Contains(string id) => Ids.Contains(id);

            public static void Add(string id)
            {
                Ids.Add(id);
                if (Ids.Count > Cap) Ids.RemoveRange(0, Ids.Count - Cap);
                try
                {
                    string tmp = FilePath + ".tmp";
                    File.WriteAllLines(tmp, Ids);
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    File.Move(tmp, FilePath);
                }
                catch (Exception e) { NjordDebug.Warn($"[Shop] Could not save the inbox: {e.Message}"); }
            }
        }
    }
}
