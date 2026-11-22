using System;
using System.Collections.Generic;
using UnityEngine;
using Njord.Core;
using SharedUI;

namespace Njord.HUD
{
    /// <summary>
    /// The Harbourmaster's shop.
    ///
    /// Not StoreGui. That panel is hardcoded to coins in four places - it counts them,
    /// removes them, renders a single integer price and shows a coin total - and Njord's
    /// prices are lists of materials. Patching all four would also put Njord in the way of
    /// every other trader mod on the server for no gain, so this is Njord's own panel,
    /// drawn the way the HUD already is.
    ///
    /// Input is not blocked here. StoreGui.IsVisible is patched to answer yes while this is
    /// open, and vanilla asks that question in all eight places that matter - movement,
    /// mouse look, player actions, cursor capture - so the shop behaves exactly like the
    /// vanilla one without Njord having to reimplement any of it.
    /// </summary>
    public static class NjordShipwrightPanel
    {
        private enum Tab
        {
            Hulls,
            Refit,
            FirstBoat,
            Trade
        }

        private const float Width  = 560f;
        private const float Height = 560f;

        /// <summary>How far from her the panel survives. Also the reach of the refit slipway.</summary>
        private const float CloseDistance = 20f;

        /// <summary>A hull this far from the player can be refitted if they are not stood on one.</summary>
        private const float RefitReach = 25f;

        private static Trader _trader;
        private static Tab _tab = Tab.Hulls;
        private static Vector2 _scroll;
        private static Rect _rect;

        private static bool _stylesCreated;
        private static GUIStyle _titleStyle;
        private static GUIStyle _tabStyle;
        private static GUIStyle _tabActiveStyle;
        private static GUIStyle _hullStyle;
        private static GUIStyle _lineStyle;
        private static GUIStyle _dimStyle;
        private static GUIStyle _messageStyle;

        private static readonly Color Background = new Color(0.03f, 0.05f, 0.08f, 0.94f);
        private static readonly Color Affordable = new Color(0.80f, 0.90f, 1f);
        private static readonly Color Short      = new Color(0.95f, 0.45f, 0.40f);
        private static readonly Color Gold       = new Color(0.90f, 0.80f, 0.50f);

        private static Action _pending;
        private static string _message;

        // OnGUI runs at least twice a frame, and the refit target is found with an
        // OverlapSphere. Held briefly so the search is a twice-a-second cost rather than a
        // per-pass one; a moored hull does not move fast enough for the difference to show.
        private static Ship _refitTarget;
        private static bool _refitAboard;
        private static float _refitCheckedAt = -1f;

        public static bool IsOpen => _trader != null;

        // ─────────────────────────────────────────────────────────────
        // OPEN / CLOSE
        // ─────────────────────────────────────────────────────────────

        public static void Open(Trader trader)
        {
            _trader         = trader;
            _refitTarget    = null;
            _refitCheckedAt = -1f;
            _tab            = Tab.Hulls;
            _scroll  = Vector2.zero;
            _message = null;

            NjordShipwrightMessage.Latest = null;

            _rect = new Rect(
                (Screen.width  - Width)  * 0.5f,
                (Screen.height - Height) * 0.5f,
                Width, Height);
        }

        public static void Close()
        {
            _trader  = null;
            _pending = null;
        }

        /// <summary>Driven from Plugin.Update, so the panel closes on the same terms the vanilla shop does.</summary>
        public static void Tick()
        {
            if (!IsOpen)
                return;

            Player player = Player.m_localPlayer;

            if (_trader == null || player == null || player.IsDead() || player.InCutscene())
            {
                Close();
                return;
            }

            if (Vector3.Distance(_trader.transform.position, player.transform.position) > CloseDistance)
            {
                Close();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return;
            }

            // Answers that come back from the server a moment after the click.
            if (!string.IsNullOrEmpty(NjordShipwrightMessage.Latest))
            {
                _message = NjordShipwrightMessage.Latest;
                NjordShipwrightMessage.Latest = null;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // DRAW
        // ─────────────────────────────────────────────────────────────

        public static void OnGUI()
        {
            if (!IsOpen)
                return;

            CreateStylesIfNeeded();

            // The window is VikingOS's, not one of Njord's own: same gilt rail, same corner
            // ornament, same title band. Shared from libs-Tools rather than reproduced here, so
            // the Harbourmaster's shop and the rest of the suite cannot drift apart - and so a
            // player who changes the frame style changes it everywhere at once.
            GiltFrameTheme.DrawWindow(_rect, $"\u2693  {NjordHarbourPrefab.VendorName}  \u2693");

            Rect body = GiltFrameTheme.Body(_rect);
            GUILayout.BeginArea(body);
            GUILayout.BeginVertical();

            DrawTabs();
            GUILayout.Space(8f);

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));

            switch (_tab)
            {
                case Tab.Hulls:     DrawHulls();     break;
                case Tab.Refit:     DrawRefit();     break;
                case Tab.FirstBoat: DrawFirstBoat(); break;
                case Tab.Trade:     DrawTrade();     break;
            }

            GUILayout.EndScrollView();

            if (!string.IsNullOrEmpty(_message))
            {
                GUILayout.Space(4f);
                GUILayout.Label(_message, _messageStyle);
            }

            GUILayout.EndVertical();
            GUILayout.EndArea();

            // Outside the body area, on the frame's own footer strip - the same place every
            // other VikingOS window puts its dismissal hint.
            GUI.Label(GiltFrameTheme.FooterLine(_rect), "Esc closes.", GiltFrameTheme.Footer);

            // Anything that changes what the panel contains runs AFTER the layout is
            // finished. Buying inside the loop would add or remove controls between Unity's
            // layout and repaint passes, which throws.
            if (_pending != null)
            {
                Action action = _pending;
                _pending = null;

                try { action(); }
                catch (Exception e) { NjordDebug.Warn($"[Shipwright] {e.Message}"); }
            }
        }

        private static void DrawTabs()
        {
            GUILayout.BeginHorizontal();

            if (GUILayout.Button("Hulls", _tab == Tab.Hulls ? _tabActiveStyle : _tabStyle))
                _tab = Tab.Hulls;

            if (NjordShipTier.UpgradesEnabled && GUILayout.Button("Refit", _tab == Tab.Refit ? _tabActiveStyle : _tabStyle))
                _tab = Tab.Refit;

            if (NjordFirstBoat.Enabled && GUILayout.Button("Your First Hull", _tab == Tab.FirstBoat ? _tabActiveStyle : _tabStyle))
                _tab = Tab.FirstBoat;

            if (NjordTrade.Enabled && NjordTrade.Prefab != null && GUILayout.Button("Trade Goods", _tab == Tab.Trade ? _tabActiveStyle : _tabStyle))
                _tab = Tab.Trade;

            GUILayout.EndHorizontal();
        }

        // ─────────────────────────────────────────────────────────────
        // HULLS
        // ─────────────────────────────────────────────────────────────

        private static void DrawHulls()
        {
            Player player = Player.m_localPlayer;
            if (player == null)
                return;

            List<string> hulls = NjordShipyard.OfferedHulls();

            if (hulls.Count == 0)
            {
                GUILayout.Label("There is nothing on the slipway.", _dimStyle);
                return;
            }

            Inventory inventory = player.GetInventory();

            foreach (string prefab in hulls)
            {
                NjordShipyardCosts.Cost cost = NjordShipyardCosts.ForHull(prefab);

                GUILayout.Space(6f);
                GUILayout.Label(NjordShipyard.DisplayName(prefab), _hullStyle);

                if (!cost.IsValid)
                {
                    GUILayout.Label($"   Not for sale — {cost.Error}.", _dimStyle);
                    continue;
                }

                bool affordable = DrawCost(inventory, cost);

                GUILayout.BeginHorizontal();
                GUILayout.Space(12f);

                GUI.enabled = affordable;

                if (GUILayout.Button(affordable ? "Buy" : "Not enough", GUILayout.Width(140f)))
                {
                    string hull = prefab;
                    _pending = () => BuyHull(hull);
                }

                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
        }

        private static void BuyHull(string prefab)
        {
            Player player = Player.m_localPlayer;
            if (player == null || _trader == null)
                return;

            Vector3 stand  = _trader.transform.position;
            Vector3 launch = NjordHarbourSite.LaunchPointNear(stand);

            if (NjordShipyard.BuyHull(player, prefab, launch, launch - stand, out string message))
                _message = message;
            else
                _message = message;
        }

        // ─────────────────────────────────────────────────────────────
        // TRADE GOODS (trade runs; TRAILERSHIP-PLAN.md section 4)
        // ─────────────────────────────────────────────────────────────

        private static void DrawTrade()
        {
            Player player = Player.m_localPlayer;
            if (player == null || _trader == null)
                return;

            int price = NjordTrade.GoodsPrice;
            int coins = NjordTrade.Coins(player);

            GUILayout.Label("Trade goods", _hullStyle);
            GUILayout.Label($"   {price} coins a crate. You have {coins}.", _lineStyle);
            GUILayout.Label("   Each crate weighs 40 and will not go through a portal. Carry them in a Knarr's hold", _dimStyle);
            GUILayout.Label("   to a far trader: moored near him, he buys them out of her hold, and pays more the", _dimStyle);
            GUILayout.Label("   further they came (next door, less than you paid).", _dimStyle);
            GUILayout.Space(8f);

            GUILayout.BeginHorizontal();
            GUILayout.Space(12f);
            foreach (int n in new[] { 1, 5, 10 })
            {
                GUI.enabled = coins >= price * n;
                if (GUILayout.Button($"Buy {n}  ({price * n} c)", GUILayout.Width(150f)))
                {
                    int count = n;
                    Vector3 at = _trader.transform.position;
                    _pending = () => { NjordTrade.Buy(Player.m_localPlayer, at, count, out string msg); _message = msg; };
                }
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        // ─────────────────────────────────────────────────────────────
        // REFIT
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// The refit acts on a hull, not on an item in a list - so the selection is the
        /// vessel you are stood on. A hull moored alongside counts too, because a longship's
        /// deck does not always come within arm's reach of a beach, and the panel names
        /// whichever one it found rather than leaving you to guess.
        /// </summary>
        private static void DrawRefit()
        {
            Player player = Player.m_localPlayer;
            if (player == null)
                return;

            Ship ship = FindRefitTarget(player, out bool aboard);

            if (ship == null)
            {
                GUILayout.Label("Bring her alongside.", _hullStyle);
                GUILayout.Label("   Stand aboard the vessel you want refitted, or moor her here.", _dimStyle);
                return;
            }

            string given = NjordShipName.Get(ship);
            string hull  = NjordShipyard.DisplayName(ship.gameObject.name);
            int tier     = NjordShipTier.Get(ship);

            GUILayout.Label(string.IsNullOrEmpty(given) ? hull : $"{given}  ({hull})", _hullStyle);
            GUILayout.Label(aboard ? "   Aboard." : "   Moored alongside.", _dimStyle);

            string stars = NjordShipTier.Stars(tier);
            GUILayout.Label($"   Refit: {(stars.Length > 0 ? stars : "none")}", _lineStyle);

            if (tier >= NjordShipTier.MaxTier)
            {
                GUILayout.Space(6f);
                GUILayout.Label("   She is as good as this harbour can make her.", _dimStyle);
                return;
            }

            NjordShipyardCosts.Cost cost = NjordShipyard.UpgradeCost(ship, out int target);

            if (cost == null || !cost.IsValid)
            {
                GUILayout.Label($"   She cannot be refitted here — {(cost?.Error ?? "no price is set")}.", _dimStyle);
                return;
            }

            NjordShipTier.TierStats stats = NjordShipTier.StatsFor(target);

            GUILayout.Space(6f);
            GUILayout.Label($"   {NjordShipTier.Stars(target)}", _lineStyle);

            // The speed step is quoted in m/s, before and after, rather than as a bare
            // multiplier. A multiplier is a claim about how fast she will go, and on a
            // server whose caps are set beyond anything a hull can physically reach it is
            // a false one - the limiter is not what is holding her back, so raising it
            // changes nothing. The two numbers say what actually happens and let the
            // helmsman compare them against the speed her own HUD reports.
            float baseCap = NjordShipSpeed.GetBaseMaxSpeedForShip(ship);

            if (baseCap <= 0f)
            {
                GUILayout.Label("   Top speed:  no cap on this hull — the refit will not raise one.", _lineStyle);
            }
            else
            {
                float currentCap = baseCap * NjordShipTier.StatsFor(tier).Speed;
                float nextCap    = baseCap * stats.Speed;

                GUILayout.Label($"   Top speed:  {currentCap:0.0} → {nextCap:0.0} m/s", _lineStyle);
            }

            GUILayout.Label($"   Drive:      ×{stats.Accel:0.00}        Hull:  ×{stats.Health:0.00}" +
                            (stats.Cargo > 0 ? $"        Cargo:  +{stats.Cargo} row{(stats.Cargo == 1 ? "" : "s")}" : ""), _lineStyle);
            GUILayout.Space(4f);

            bool affordable = DrawCost(player.GetInventory(), cost);

            GUILayout.BeginHorizontal();
            GUILayout.Space(12f);

            GUI.enabled = affordable;

            if (GUILayout.Button(affordable ? "Refit" : "Not enough", GUILayout.Width(140f)))
            {
                Ship target2 = ship;
                _pending = () =>
                {
                    NjordShipyard.UpgradeShip(Player.m_localPlayer, target2, out string message);
                    _message = message;
                };
            }

            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private static Ship FindRefitTarget(Player player, out bool aboard)
        {
            if (_refitCheckedAt >= 0f && Time.unscaledTime - _refitCheckedAt < 0.5f && _refitTarget != null)
            {
                aboard = _refitAboard;
                return _refitTarget;
            }

            _refitCheckedAt = Time.unscaledTime;
            _refitTarget    = FindRefitTargetNow(player, out aboard);
            _refitAboard    = aboard;

            return _refitTarget;
        }

        private static Ship FindRefitTargetNow(Player player, out bool aboard)
        {
            aboard = false;

            Ship standing = player.GetStandingOnShip();
            if (standing != null)
            {
                aboard = true;
                return standing;
            }

            Ship best = null;
            float bestDistance = RefitReach;

            try
            {
                foreach (Collider c in Physics.OverlapSphere(player.transform.position, RefitReach))
                {
                    if (c == null)
                        continue;

                    Ship ship = c.GetComponentInParent<Ship>();
                    if (ship == null)
                        continue;

                    float distance = Vector3.Distance(player.transform.position, ship.transform.position);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = ship;
                    }
                }
            }
            catch { }

            return best;
        }

        // ─────────────────────────────────────────────────────────────
        // FIRST BOAT
        // ─────────────────────────────────────────────────────────────

        private static void DrawFirstBoat()
        {
            Player player = Player.m_localPlayer;
            if (player == null)
                return;

            string prefab = NjordConfig.Vendor_FirstBoat_Hull != null ? NjordConfig.Vendor_FirstBoat_Hull.Value : "Raft";

            GUILayout.Label("Every Viking gets one keel from me.", _hullStyle);
            GUILayout.Space(4f);
            GUILayout.Label($"   A {NjordShipyard.DisplayName(prefab)}, free, once — and she'll carry your name.", _lineStyle);
            GUILayout.Label($"   \"{NjordFirstBoat.BuildShipName(player.GetPlayerName())}\"", _lineStyle);
            GUILayout.Space(4f);
            GUILayout.Label("   Sink her and that is your own story to tell.", _dimStyle);
            GUILayout.Space(8f);

            GUILayout.BeginHorizontal();
            GUILayout.Space(12f);

            GUI.enabled = !NjordFirstBoat.RequestPending;

            if (GUILayout.Button(NjordFirstBoat.RequestPending ? "Asking…" : "Claim her", GUILayout.Width(140f)))
            {
                Trader usedTrader = _trader;
                _pending = () => NjordFirstBoat.Request(usedTrader);
            }

            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        // ─────────────────────────────────────────────────────────────
        // SHARED
        // ─────────────────────────────────────────────────────────────

        /// <summary>Draws a cost list and returns whether the whole of it is affordable.</summary>
        private static bool DrawCost(Inventory inventory, NjordShipyardCosts.Cost cost)
        {
            bool affordable = true;

            foreach (NjordShipyardCosts.CostLine line in cost.Lines)
            {
                int have = NjordShipyardCosts.Have(inventory, line);
                bool enough = have >= line.Amount;

                if (!enough)
                    affordable = false;

                Color previous = GUI.color;
                GUI.color = enough ? Affordable : Short;

                GUILayout.Label($"      {line.Amount,5}  {line.Display}   (you have {have})", _lineStyle);

                GUI.color = previous;
            }

            return affordable;
        }

        /// <summary>
        /// Every style here is the shared VikingOS one. The two colour tints Njord keeps -
        /// affordable and short - are semantic rather than decorative: they say whether the
        /// player can pay, which no amount of theming should decide for them.
        /// </summary>
        private static void CreateStylesIfNeeded()
        {
            // The theme rebuilds its own textures when the frame style or scale changes, so
            // this cannot be a one-shot guard on our side alone.
            GiltFrameTheme.EnsureBuilt(GiltFrameTheme.Gold);

            if (_stylesCreated && _titleStyle != null && _titleStyle.normal != null)
                return;

            _stylesCreated = true;

            _titleStyle   = GiltFrameTheme.Title;
            _tabStyle     = GiltFrameTheme.Button;
            _tabActiveStyle = GiltFrameTheme.Primary;
            _hullStyle    = GiltFrameTheme.Header;
            _lineStyle    = GiltFrameTheme.Value;
            _dimStyle     = GiltFrameTheme.Note;
            _messageStyle = GiltFrameTheme.Key;
        }
    }
}
