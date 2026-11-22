using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// The Knarr's floating shop: what is for sale and at what price, and how a deal is settled.
    ///
    /// Follows Valkyrie's Cargo (docs/DESIGN.md 3.4 there; TRAILERSHIP-PLAN.md section 3 here): a deal carries a
    /// nonce and the unit price the buyer saw; the settler refuses a repeat and answers price_changed when the
    /// price moved; the buyer's pack is not touched until the answer; every settled deal has a delivery id that the
    /// buyer applies once and acks, and an owed row until the ack.
    ///
    /// The difference from Valkyrie's Cargo: the hold is in the ship's ZDO, which a client owns, so that client
    /// settles (vanilla's own container RPCs go the same way), and the owed ledger and the nonce ring live in the ZDO
    /// so a change of owner or a restart keeps them.
    ///
    /// Pure parts (encode/decode, the settle order) take plain values so they can be tested off-game.
    /// </summary>
    public static class NjordKnarrShop
    {
        // ZDO keys. Njord_ prefixed: a ZDO key read through another mod's key returns that mod's plausibly shaped
        // value (Valkyrie's Cargo, DECISIONS-WUBARRK.md section 1).
        public const string KeyPrices = "njord_shop";          // "1|prefab:quality=price;prefab:quality=price"
        public const string KeyOwed = "njord_shop_owed";       // rows "id\tbuyer\tcoins\tbase64(item package)" joined by '\n'
        public const string KeyNonces = "njord_shop_nonces";   // last N nonces, comma separated
        public const string KeySeq = "njord_shop_seq";

        public const int NonceRing = 200;

        /// <summary>Uncollected deals the ZDO will hold. Each row is a few hundred bytes, and a ZDO is sent whole
        /// (libs-Tools ZDO-WIRE-LIMITS-FACTS.md), so the ledger is bounded rather than left to grow.</summary>
        public const int OwedCap = 32;
        public const float MooredSpeed = 1.0f;

        public static bool Enabled => NjordKnarr.Enabled && (NjordConfig.Shop_Enable == null || NjordConfig.Shop_Enable.Value);

        public static class Reason
        {
            public const string Malformed = "malformed";
            public const string Closed = "shop_closed";
            public const string Sailing = "not_moored";
            public const string InUse = "hold_in_use";
            public const string Duplicate = "duplicate_nonce";
            public const string NotForSale = "not_for_sale";
            public const string PriceChanged = "price_changed";
            public const string SoldOut = "sold_out";
            public const string CoinsShort = "coins_short";
            public const string HoldFull = "hold_full";
            public const string OwnBoat = "own_boat";
            public const string OwedFull = "owed_full";

            public static string Words(string reason, int price = 0)
            {
                switch (reason)
                {
                    case Closed: return "Her shop is shut.";
                    case Sailing: return "She is under way; wait until she is moored.";
                    case InUse: return "Her hold is open; try again in a moment.";
                    case Duplicate: return "That deal was already made.";
                    case NotForSale: return "That is not for sale.";
                    case PriceChanged: return $"The price changed to {price} coins. Confirm again to buy at that price.";
                    case SoldOut: return "There is not that much left in her hold.";
                    case CoinsShort: return "You do not have the coins.";
                    case HoldFull: return "Her hold has no room for the coins.";
                    case OwnBoat: return "You cannot buy from your own Knarr.";
                    case OwedFull: return "Too many deals on her are still uncollected; collect yours first.";
                    default: return "The deal could not be made.";
                }
            }
        }

        // ─────────────────────────────────────────────────────────────
        // PRICES
        // ─────────────────────────────────────────────────────────────

        public struct Ware : IEquatable<Ware>
        {
            public string Prefab;
            public int Quality;

            public Ware(string prefab, int quality) { Prefab = prefab ?? ""; Quality = Mathf.Max(1, quality); }

            public string Key => Prefab + ":" + Quality.ToString(CultureInfo.InvariantCulture);

            public bool Equals(Ware o) => Prefab == o.Prefab && Quality == o.Quality;
            public override bool Equals(object obj) => obj is Ware w && Equals(w);
            public override int GetHashCode() => (Prefab ?? "").GetHashCode() * 31 + Quality;

            public static Ware Of(ItemDrop.ItemData item) =>
                new Ware(item?.m_dropPrefab != null ? item.m_dropPrefab.name : "", item != null ? item.m_quality : 1);
        }

        public sealed class PriceList
        {
            public bool Open;
            public readonly Dictionary<Ware, int> Prices = new Dictionary<Ware, int>();

            public bool TryPrice(Ware w, out int price) => Prices.TryGetValue(w, out price) && price > 0;
        }

        public static string Encode(PriceList list)
        {
            var sb = new StringBuilder(list.Open ? "1|" : "0|");
            bool first = true;
            foreach (var pair in list.Prices.Where(p => p.Value > 0 && !string.IsNullOrEmpty(p.Key.Prefab)).OrderBy(p => p.Key.Key, StringComparer.Ordinal))
            {
                if (!first) sb.Append(';');
                first = false;
                sb.Append(pair.Key.Key).Append('=').Append(pair.Value.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>Junk-tolerant: a row that does not parse is skipped, never thrown on.</summary>
        public static PriceList Decode(string text)
        {
            var list = new PriceList();
            if (string.IsNullOrEmpty(text))
                return list;

            int bar = text.IndexOf('|');
            list.Open = bar > 0 && text.Substring(0, bar) == "1";
            string rows = bar >= 0 ? text.Substring(bar + 1) : text;

            foreach (string row in rows.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = row.LastIndexOf('=');
                if (eq <= 0) continue;
                string key = row.Substring(0, eq);
                int colon = key.LastIndexOf(':');
                if (colon <= 0) continue;
                if (!int.TryParse(key.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int q)) continue;
                if (!int.TryParse(row.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int price) || price <= 0) continue;
                list.Prices[new Ware(key.Substring(0, colon), q)] = price;
            }
            return list;
        }

        public static PriceList Prices(Ship ship)
        {
            ZDO zdo = Zdo(ship);
            return Decode(zdo != null ? zdo.GetString(KeyPrices, "") : "");
        }

        public static bool IsOpen(Ship ship) => Enabled && NjordKnarr.IsKnarr(ship) && Prices(ship).Open;

        // ─────────────────────────────────────────────────────────────
        // STATE
        // ─────────────────────────────────────────────────────────────

        public static ZDO Zdo(Component c)
        {
            ZNetView nv = c != null ? c.GetComponentInParent<ZNetView>() : null;
            return nv != null && nv.IsValid() ? nv.GetZDO() : null;
        }

        public static long Builder(Ship ship)
        {
            Piece piece = ship != null ? ship.GetComponent<Piece>() : null;
            return piece != null ? piece.GetCreator() : 0L;
        }

        public static bool IsBuilder(Ship ship, long playerId) => playerId != 0L && Builder(ship) == playerId;

        public static bool IsMoored(Ship ship)
        {
            if (ship == null) return false;
            // Across the water only: a Knarr at anchor in a swell bobs up and down faster than she drifts
            // (2026-11-21 autotest in open sea: the shop refused a moored ship on her vertical speed alone).
            Rigidbody body = ship.GetComponent<Rigidbody>();
            if (body == null) return true;
            Vector3 v = body.linearVelocity;
            return new Vector2(v.x, v.z).magnitude < MooredSpeed;
        }

        public static Inventory Hold(Ship ship) => ship != null ? ship.GetComponentInChildren<Container>()?.GetInventory() : null;

        /// <summary>What the hold has of each priced ware.</summary>
        public static int InHold(Inventory hold, Ware w)
        {
            if (hold == null) return 0;
            int n = 0;
            foreach (var item in hold.GetAllItems())
                if (Ware.Of(item).Equals(w)) n += item.m_stack;
            return n;
        }

        // ─────────────────────────────────────────────────────────────
        // NONCES AND THE OWED LEDGER (in the ZDO)
        // ─────────────────────────────────────────────────────────────

        public static List<long> Nonces(string text)
        {
            var list = new List<long>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string s in text.Split(','))
                if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) list.Add(n);
            return list;
        }

        public static string AddNonce(string text, long nonce, int ring = NonceRing)
        {
            var list = Nonces(text);
            list.Add(nonce);
            if (list.Count > ring) list.RemoveRange(0, list.Count - ring);
            return string.Join(",", list.Select(n => n.ToString(CultureInfo.InvariantCulture)));
        }

        public sealed class OwedRow
        {
            public string Id;
            public long Buyer;
            public int Coins;          // what the buyer pays on applying
            public byte[] Package;     // the goods, as an Inventory package
        }

        public static List<OwedRow> DecodeOwed(string text)
        {
            var rows = new List<OwedRow>();
            if (string.IsNullOrEmpty(text)) return rows;
            foreach (string line in text.Split('\n'))
            {
                string[] f = line.Split('\t');
                if (f.Length != 4) continue;
                if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long buyer)) continue;
                if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int coins)) continue;
                byte[] pkg;
                try { pkg = Convert.FromBase64String(f[3]); } catch { continue; }
                rows.Add(new OwedRow { Id = f[0], Buyer = buyer, Coins = coins, Package = pkg });
            }
            return rows;
        }

        public static string EncodeOwed(IEnumerable<OwedRow> rows) =>
            string.Join("\n", rows.Select(r => string.Join("\t", r.Id, r.Buyer.ToString(CultureInfo.InvariantCulture),
                r.Coins.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(r.Package ?? new byte[0]))));

        // ─────────────────────────────────────────────────────────────
        // SETTLE (the hold's ZDO owner)
        // ─────────────────────────────────────────────────────────────

        public sealed class Deal
        {
            public long Nonce;
            public long Buyer;
            public string Prefab;
            public int Quality;
            public int Count;
            public int UnitPriceSeen;
            public int CoinsHave;
        }

        public sealed class Answer
        {
            public bool Ok;
            public string Reason = "";
            public int UnitPrice;          // the price now (for price_changed) or the price paid
            public OwedRow Delivery;       // when Ok
        }

        /// <summary>
        /// Valkyrie's Cargo's Market.Settle order, for a hold: everything is checked before anything moves; then the
        /// goods leave the hold, the coins go in, and an owed row is written for the buyer to apply and ack.
        /// </summary>
        public static Answer Settle(Ship ship, Container container, Deal d)
        {
            var a = new Answer();
            ZDO zdo = Zdo(ship);
            Inventory hold = container != null ? container.GetInventory() : null;

            if (d == null || zdo == null || hold == null || string.IsNullOrEmpty(d.Prefab) || d.Count <= 0 || d.Count > 9999 || d.Nonce == 0)
            { a.Reason = Reason.Malformed; return a; }

            PriceList prices = Decode(zdo.GetString(KeyPrices, ""));
            if (!Enabled || !prices.Open) { a.Reason = Reason.Closed; return a; }
            if (IsBuilder(ship, d.Buyer)) { a.Reason = Reason.OwnBoat; return a; }
            if (!IsMoored(ship)) { a.Reason = Reason.Sailing; return a; }
            if (container.IsInUse()) { a.Reason = Reason.InUse; return a; }
            if (Nonces(zdo.GetString(KeyNonces, "")).Contains(d.Nonce)) { a.Reason = Reason.Duplicate; return a; }

            var ware = new Ware(d.Prefab, d.Quality);
            if (!prices.TryPrice(ware, out int unit)) { a.Reason = Reason.NotForSale; return a; }
            a.UnitPrice = unit;
            if (unit != d.UnitPriceSeen) { a.Reason = Reason.PriceChanged; return a; }
            if (InHold(hold, ware) < d.Count) { a.Reason = Reason.SoldOut; return a; }

            if (DecodeOwed(zdo.GetString(KeyOwed, "")).Count >= OwedCap) { a.Reason = Reason.OwedFull; return a; }

            int total = unit * d.Count;
            if (d.CoinsHave < total) { a.Reason = Reason.CoinsShort; return a; }

            GameObject coinPrefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab("Coins") : null;
            if (coinPrefab == null) { a.Reason = Reason.Malformed; return a; }

            // Take the goods out into a package, stack by stack, keeping each item's own data (crafter, durability).
            var taken = new Inventory("njord_deal", null, 8, 8);
            int left = d.Count;
            foreach (var item in hold.GetAllItems().Where(i => Ware.Of(i).Equals(ware)).ToList())
            {
                if (left <= 0) break;
                int n = Mathf.Min(left, item.m_stack);
                ItemDrop.ItemData part = item.Clone();
                part.m_stack = n;
                taken.AddItem(part);
                hold.RemoveItem(item, n);
                left -= n;
            }

            if (!hold.AddItem(coinPrefab, total))
            {
                // Put everything back exactly as it came out: nothing has been promised yet.
                foreach (var part in taken.GetAllItems().ToList())
                    hold.AddItem(part);
                a.Reason = Reason.HoldFull;
                return a;
            }

            var pkg = new ZPackage();
            taken.Save(pkg);

            long seq = zdo.GetLong(KeySeq, 0L) + 1;
            zdo.Set(KeySeq, seq);

            var row = new OwedRow
            {
                Id = zdo.m_uid.ToString() + "-" + seq.ToString(CultureInfo.InvariantCulture),
                Buyer = d.Buyer,
                Coins = total,
                Package = pkg.GetArray()
            };

            var owed = DecodeOwed(zdo.GetString(KeyOwed, ""));
            owed.Add(row);
            zdo.Set(KeyOwed, EncodeOwed(owed));
            zdo.Set(KeyNonces, AddNonce(zdo.GetString(KeyNonces, ""), d.Nonce));

            a.Ok = true;
            a.Delivery = row;
            return a;
        }

        /// <summary>The buyer has the goods: the row goes. Only the buyer's own row (the id is the ZDO's sequence,
        /// so it cannot be guessed into somebody else's).</summary>
        public static bool Ack(Ship ship, long buyer, string id)
        {
            ZDO zdo = Zdo(ship);
            if (zdo == null) return false;
            var owed = DecodeOwed(zdo.GetString(KeyOwed, ""));
            int before = owed.Count;
            owed.RemoveAll(r => r.Id == id && r.Buyer == buyer);
            if (owed.Count == before) return false;
            zdo.Set(KeyOwed, EncodeOwed(owed));
            return true;
        }

        public static List<OwedRow> OwedTo(Ship ship, long buyer)
        {
            ZDO zdo = Zdo(ship);
            return zdo == null ? new List<OwedRow>() : DecodeOwed(zdo.GetString(KeyOwed, "")).Where(r => r.Buyer == buyer).ToList();
        }

        public static List<ItemDrop.ItemData> Unpack(byte[] package)
        {
            var inv = new Inventory("njord_deal", null, 8, 8);
            if (package != null && package.Length > 0)
                inv.Load(new ZPackage(package));
            return inv.GetAllItems().ToList();
        }
    }
}
