using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Njord.Core;
using SharedUI;

namespace Njord.HUD
{
    /// <summary>
    /// The Knarr's shop window: a buyer browses her wares; her builder sets the prices and opens or shuts the shop.
    ///
    /// Drawn like the Shipwright panel and Valkyrie's Cargo's terminal (SharedUI.GiltFrameTheme), and blocks input the
    /// same way: StoreGui.IsVisible answers yes while it is open (Njord_StoreGui_IsVisible_Harbour). The window shows
    /// the hold as this client last loaded it; the price that counts is checked by her ZDO owner on every deal, and a
    /// line whose price moved turns amber until the buyer confirms again (Valkyrie's Cargo, design 3.4 guarantee 3).
    /// </summary>
    public static class NjordKnarrShopPanel
    {
        private const float Width = 560f;
        private const float Height = 560f;
        private const float CloseDistance = 12f;

        private static Ship _ship;
        private static bool _builder;
        private static Rect _rect;
        private static Vector2 _scroll;
        private static string _message;
        private static Action _pending;

        // Buyer: the count typed per ware, and the deal waiting for an answer.
        private static readonly Dictionary<NjordKnarrShop.Ware, string> _counts = new Dictionary<NjordKnarrShop.Ware, string>();
        private static readonly Dictionary<NjordKnarrShop.Ware, int> _amber = new Dictionary<NjordKnarrShop.Ware, int>();
        private static (long nonce, NjordKnarrShop.Ware ware, int count, float at) _waiting;

        // Builder: the price text per ware, and the open switch.
        private static readonly Dictionary<NjordKnarrShop.Ware, string> _priceText = new Dictionary<NjordKnarrShop.Ware, string>();
        private static bool _openDraft;

        public static bool IsOpen => _ship != null;

        public static void Open(Ship ship, bool builder)
        {
            _ship = ship;
            _builder = builder;
            _scroll = Vector2.zero;
            _message = null;
            _pending = null;
            _counts.Clear();
            _amber.Clear();
            _waiting = default;
            NjordKnarrClient.LastAnswer = default;

            _priceText.Clear();
            var prices = NjordKnarrShop.Prices(ship);
            _openDraft = prices.Open;
            foreach (var p in prices.Prices)
                _priceText[p.Key] = p.Value.ToString(CultureInfo.InvariantCulture);

            _rect = new Rect((Screen.width - Width) * 0.5f, (Screen.height - Height) * 0.5f, Width, Height);
        }

        public static void Close()
        {
            _ship = null;
            _pending = null;
        }

        /// <summary>From Plugin.Update.</summary>
        public static void Tick()
        {
            if (!IsOpen)
                return;

            Player player = Player.m_localPlayer;
            if (_ship == null || player == null || player.IsDead()
                || Vector3.Distance(_ship.transform.position, player.transform.position) > CloseDistance
                || Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return;
            }

            // The answer to the deal we sent.
            var last = NjordKnarrClient.LastAnswer;
            if (_waiting.nonce != 0 && last.answer != null && last.nonce == _waiting.nonce)
            {
                if (last.answer.Ok)
                {
                    _amber.Remove(_waiting.ware);
                    _message = $"Bought {_waiting.count} for {last.answer.UnitPrice * _waiting.count} coins.";
                }
                else if (last.answer.Reason == NjordKnarrShop.Reason.PriceChanged)
                {
                    _amber[_waiting.ware] = last.answer.UnitPrice;
                    _message = NjordKnarrShop.Reason.Words(last.answer.Reason, last.answer.UnitPrice);
                }
                else
                {
                    _message = NjordKnarrShop.Reason.Words(last.answer.Reason, last.answer.UnitPrice);
                }
                _waiting = default;
            }
            else if (_waiting.nonce != 0 && Time.time - _waiting.at > 10f)
            {
                _message = "She did not answer. Nothing was taken from you; try again.";
                _waiting = default;
            }
        }

        public static void OnGUI()
        {
            if (!IsOpen)
                return;

            GiltFrameTheme.EnsureBuilt(GiltFrameTheme.Gold);

            string name = NjordShipName.Get(_ship);
            string hull = NjordShipyard.DisplayName(_ship.gameObject.name);
            GiltFrameTheme.DrawWindow(_rect, string.IsNullOrEmpty(name) ? $"{hull}: {(_builder ? "her shop" : "her wares")}" : $"{name}: {(_builder ? "her shop" : "her wares")}");

            Rect body = GiltFrameTheme.Body(_rect);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            if (_builder) DrawSeller();
            else DrawBuyer();

            if (!string.IsNullOrEmpty(_message))
            {
                GUILayout.Space(4f);
                GUILayout.Label(_message, GiltFrameTheme.Key);
            }

            GUILayout.EndVertical();
            GUILayout.EndArea();
            GUI.Label(GiltFrameTheme.FooterLine(_rect), "Esc closes.", GiltFrameTheme.Footer);

            if (_pending != null)
            {
                Action a = _pending;
                _pending = null;
                try { a(); } catch (Exception e) { NjordDebug.Warn($"[Shop] {e.Message}"); }
            }
        }

        // ─────────────────────────────────────────────────────────────
        // BUYER
        // ─────────────────────────────────────────────────────────────

        private static void DrawBuyer()
        {
            Player player = Player.m_localPlayer;
            int coins = NjordTrade.Coins(player);
            var prices = NjordKnarrShop.Prices(_ship);
            Inventory hold = NjordKnarrShop.Hold(_ship);

            GUILayout.Label($"Your coins: {coins}", GiltFrameTheme.Value);
            if (!prices.Open)
            {
                GUILayout.Label("Her shop is shut.", GiltFrameTheme.Note);
                return;
            }
            if (!NjordKnarrShop.IsMoored(_ship))
                GUILayout.Label("She is under way: she sells only while moored.", GiltFrameTheme.Note);

            var owed = NjordKnarrShop.OwedTo(_ship, NjordKnarrClient.LocalId)
                .Where(r => !NjordKnarrClient.Inbox.Contains(r.Id)).ToList();
            if (owed.Count > 0)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{owed.Count} deal{(owed.Count == 1 ? "" : "s")} waiting for you to collect.", GiltFrameTheme.Header);
                if (GUILayout.Button("Collect", GiltFrameTheme.Primary, GUILayout.Width(120f)))
                    _pending = () => NjordKnarrNet.Of(_ship)?.Claim();
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6f);
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));

            bool any = false;
            foreach (var pair in prices.Prices.OrderBy(p => DisplayName(p.Key)))
            {
                int stock = NjordKnarrShop.InHold(hold, pair.Key);
                if (stock <= 0)
                    continue;
                any = true;

                bool amber = _amber.TryGetValue(pair.Key, out int newPrice);
                int unit = amber ? newPrice : pair.Value;

                GUILayout.BeginHorizontal();
                GUILayout.Label($"{DisplayName(pair.Key)}  x{stock}", GiltFrameTheme.Value, GUILayout.Width(250f));

                Color was = GUI.color;
                if (amber) GUI.color = new Color(1f, 0.72f, 0.2f);
                GUILayout.Label($"{unit} c", GiltFrameTheme.Value, GUILayout.Width(70f));
                GUI.color = was;

                if (!_counts.TryGetValue(pair.Key, out string countText)) countText = "1";
                _counts[pair.Key] = GUILayout.TextField(countText, 4, GiltFrameTheme.Field, GUILayout.Width(50f));

                GUI.enabled = _waiting.nonce == 0;
                if (GUILayout.Button(amber ? "Confirm" : "Buy", GiltFrameTheme.Button, GUILayout.Width(90f)))
                {
                    var ware = pair.Key;
                    int count = ParseCount(_counts[pair.Key], stock);
                    int seen = unit;
                    _pending = () => SendDeal(ware, count, seen);
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }

            if (!any)
                GUILayout.Label("Nothing she sells is in her hold.", GiltFrameTheme.Note);

            GUILayout.EndScrollView();
        }

        private static void SendDeal(NjordKnarrShop.Ware ware, int count, int unitSeen)
        {
            NjordKnarrNet net = NjordKnarrNet.Of(_ship);
            Player player = Player.m_localPlayer;
            if (net == null || player == null)
                return;

            int coins = NjordTrade.Coins(player);
            if (coins < unitSeen * count)
            {
                _message = $"That is {unitSeen * count} coins; you have {coins}.";
                return;
            }

            long nonce = NjordKnarrClient.NewNonce();
            _waiting = (nonce, ware, count, Time.time);
            _message = "Asking her...";
            net.RequestDeal(new NjordKnarrShop.Deal
            {
                Nonce = nonce,
                Buyer = NjordKnarrClient.LocalId,
                Prefab = ware.Prefab,
                Quality = ware.Quality,
                Count = count,
                UnitPriceSeen = unitSeen,
                CoinsHave = coins
            });
        }

        private static int ParseCount(string text, int max) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Mathf.Clamp(n, 1, Mathf.Max(1, max)) : 1;

        // ─────────────────────────────────────────────────────────────
        // SELLER
        // ─────────────────────────────────────────────────────────────

        private static void DrawSeller()
        {
            Inventory hold = NjordKnarrShop.Hold(_ship);

            GUILayout.BeginHorizontal();
            _openDraft = GUILayout.Toggle(_openDraft, _openDraft ? "  Shop OPEN: only you can open her hold" : "  Shop shut: her hold is public", GiltFrameTheme.Value);
            GUILayout.EndHorizontal();
            GUILayout.Label("A price in coins for each thing you will sell. Leave it blank to keep it.", GiltFrameTheme.Note);
            GUILayout.Space(6f);

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));

            var wares = new List<NjordKnarrShop.Ware>();
            if (hold != null)
                foreach (var item in hold.GetAllItems())
                {
                    var w = NjordKnarrShop.Ware.Of(item);
                    if (!string.IsNullOrEmpty(w.Prefab) && !wares.Contains(w) && w.Prefab != "Coins")
                        wares.Add(w);
                }

            if (wares.Count == 0)
                GUILayout.Label("Her hold is empty: put what you want to sell in it first.", GiltFrameTheme.Note);

            foreach (var w in wares.OrderBy(DisplayName))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{DisplayName(w)}  x{NjordKnarrShop.InHold(hold, w)}", GiltFrameTheme.Value, GUILayout.Width(300f));
                if (!_priceText.TryGetValue(w, out string text)) text = "";
                _priceText[w] = GUILayout.TextField(text, 6, GiltFrameTheme.Field, GUILayout.Width(80f));
                GUILayout.Label("coins", GiltFrameTheme.Note);
                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();

            if (GUILayout.Button("Save the prices", GiltFrameTheme.Primary, GUILayout.Width(200f)))
                _pending = SavePrices;
        }

        private static void SavePrices()
        {
            var list = new NjordKnarrShop.PriceList { Open = _openDraft };
            foreach (var pair in _priceText)
                if (int.TryParse(pair.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int price) && price > 0)
                    list.Prices[pair.Key] = price;

            NjordKnarrNet.Of(_ship)?.RequestSetPrices(NjordKnarrClient.LocalId, list);
            _message = list.Open
                ? $"Saved: {list.Prices.Count} thing{(list.Prices.Count == 1 ? "" : "s")} for sale, shop open."
                : "Saved; the shop is shut.";
        }

        // ─────────────────────────────────────────────────────────────

        private static string DisplayName(NjordKnarrShop.Ware w)
        {
            string name = w.Prefab;
            try
            {
                GameObject prefab = ObjectDB.instance?.GetItemPrefab(w.Prefab);
                string token = prefab != null ? prefab.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_name : null;
                if (!string.IsNullOrEmpty(token))
                    name = Localization.instance.Localize(token);
            }
            catch { }
            return w.Quality > 1 ? $"{name} ({new string('*', w.Quality - 1)})" : name;
        }
    }
}
