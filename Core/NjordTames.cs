using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// 2.2.0 tames on deck.
    ///
    /// Board / ashore (the client asks, the server decides and moves):
    ///  - CLIENT: look at a tame and press Plugin.TameBoardKey to mark it (press again to cancel). When the local player has
    ///    been aboard a hull for ~0.7 s, one "Njord_TameMove" request goes to the server with every marked tame that is not
    ///    on that hull and a proposed deck spot for each; when the player steps off onto dry ground, the marked tames that
    ///    are on that hull are asked ashore with a land spot beside the player. The client only proposes spots: it is the one
    ///    machine with the deck and the ground loaded (a dedicated server has no colliders near players).
    ///  - SERVER: checks every tame from its OWN ZDOs (never a client's word): taming is on; the tame exists and is tamed and
    ///    not ridden; it is within Tames_TransferRange of the REQUESTER's character ZDO (found from the connection's peer,
    ///    never from a position the client sent); for Board the requester's ZDO is inside that hull, the hull is upright and
    ///    the spot lies inside the hull's float box (from the hull PREFAB, turned by the hull ZDO's rotation); for Ashore the
    ///    spot is within 4 m of the requester and above sea level. Then NjordTameHold moves it (the ownership hold).
    ///  - Every refusal comes back per tame as an English wire sentence (9L trap 2) and is shown in the player's language.
    ///
    /// Deck keeping (Patches/NjordTameDeckRune.cs) runs where the creature's AI runs, its owner: a tame on Stay that stands
    /// on a deck skips its AI so vanilla's ApplyGroundForce holds it on its ship-local spot; a tame on Follow may only walk
    /// to a goal that is over the same deck, and cannot jump.
    /// </summary>
    public static class NjordTames
    {
        public const string RpcMove  = "Njord_TameMove";
        public const string RpcReply = "Njord_TameMoveReply";
        public const int WireVersion = 1;

        public const int ModeBoard  = 0;
        public const int ModeAshore = 1;

        public const int MaxPerRequest = 8;
        private const float RequestInterval = 1f;         // per peer, server side
        private const float MarkLifetime = 600f;          // a mark forgotten after 10 minutes
        private const float BoardDelay = 0.7f;            // aboard this long before the request goes
        private const float AshoreWindow = 20f;           // seconds after stepping off in which a landing counts
        private const float AshoreMaxDistance = 4f;       // server: land spot within this of the requester (horizontal)
        private const float AshoreMaxRise = 3f;           //         and this vertically
        private const float AboveSea = 0.2f;              // server: land spot this far above sea level at least
        private const float CapsizedUpY = 0.15f;          // same line as NjordCapsize.CapsizedUpY

        // ─────────────────────────────────────────────────────────────
        // STATE
        // ─────────────────────────────────────────────────────────────

        private sealed class Mark
        {
            public string Name;
            public float At;
        }

        private static readonly Dictionary<ZDOID, Mark> _marks = new Dictionary<ZDOID, Mark>();
        private static readonly List<ZDOID> _scratchIds = new List<ZDOID>();
        private static readonly Dictionary<long, float> _lastRequest = new Dictionary<long, float>();
        private static readonly Dictionary<int, Bounds?> _hullBoxByPrefab = new Dictionary<int, Bounds?>();

        // The ZRoutedRpc the names were registered on, not a bool: ZRoutedRpc.Register uses Dictionary.Add (decompile 1.0.32
        // ZRoutedRpc.cs:215-218) and throws on a second registration on the same instance, while a new world brings a new
        // instance that needs them again (DvergrAllies JobNet.cs:37-51 does the same).
        private static ZRoutedRpc _registeredOn;
        private static bool _tickFailedOnce;
        private static float _nextPrune;

        // client: the boarding / landing watch
        private static Ship _aboard;
        private static float _aboardSince;
        private static bool _boardSent;
        private static Ship _leftShip;
        private static string _watchState = "";

        /// <summary>The boarding watch's last view, for the autotest's failure detail and the log.</summary>
        internal static string WatchState => _watchState;
        private static float _leftAt;

        /// <summary>The last answer the server gave this client: (tame, ok, English sentence). For the autotest and the log.</summary>
        internal static readonly List<(ZDOID id, bool ok, string sentence)> LastReply = new List<(ZDOID, bool, string)>();
        internal static int LastReplyMode = -1;
        internal static int Replies;

        /// <summary>Deck-keeping counters (autotest): MoveTo goals refused, jumps refused, AI updates held still.</summary>
        internal static int MoveToRefused, JumpRefused, StayHeld;

        public static bool Enabled =>
            NjordConfig.Tames_Enable != null && NjordConfig.Tames_Enable.Value;

        public static bool DeckKeeping =>
            Enabled && NjordConfig.Tames_DeckKeeping != null && NjordConfig.Tames_DeckKeeping.Value;

        private static float Range =>
            NjordConfig.Tames_TransferRange != null ? NjordConfig.Tames_TransferRange.Value : 24f;

        // ─────────────────────────────────────────────────────────────
        // REGISTRATION (every peer, the server included: a routed name the server does not know is dropped there, and
        // Wonderland-style RPC whitelists kick for it; ROUTED-RPC-SENDER-AND-COMPANION-LINK-FACTS.md section 2,
        // DvergrAllies JobNet.cs:1-3). Pattern: NjordFirstBoat.RegisterRpc.
        // ─────────────────────────────────────────────────────────────

        public static void RegisterRpc()
        {
            ZRoutedRpc rpc = ZRoutedRpc.instance;
            if (rpc == null || ReferenceEquals(rpc, _registeredOn))
                return;

            try
            {
                rpc.Register<ZPackage>(RpcMove, RPC_Move);
                rpc.Register<ZPackage>(RpcReply, RPC_Reply);
                _registeredOn = rpc;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Tames] Could not register the tame RPCs: {e.Message}");
            }
        }

        /// <summary>World exit: every piece of state goes. The registration is keyed to the ZRoutedRpc instance, which dies
        /// with the world, so NjordHarbour.InitWhenReady registers again on the next world's instance (and a second call on the
        /// same instance, which ZRoutedRpc.Register would throw on, is a no-op).</summary>
        public static void Shutdown()
        {
            _tickFailedOnce = false;
            ClearMarks();
            _lastRequest.Clear();
            _hullBoxByPrefab.Clear();
            _aboard = null;
            _boardSent = false;
            _leftShip = null;
            LastReply.Clear();
            LastReplyMode = -1;
            NjordTameHold.Clear();
            NjordTameDeck.Clear();
        }

        // ─────────────────────────────────────────────────────────────
        // TICK (every frame, every machine)
        // ─────────────────────────────────────────────────────────────

        public static void Tick(float dt)
        {
            try
            {
                if (ZNet.instance == null)
                    return;

                if (ZNet.instance.IsServer())
                    NjordTameHold.Update(Time.time);

                if (Player.m_localPlayer != null)
                    ClientTick();
            }
            catch (Exception e)
            {
                if (!_tickFailedOnce)
                {
                    _tickFailedOnce = true;
                    NjordDebug.Warn($"[Tames] Tick failed (logged once): {e}");
                }
            }
        }

        private static void ClientTick()
        {
            Player player = Player.m_localPlayer;
            float now = Time.time;

            if (now >= _nextPrune)
            {
                _nextPrune = now + 5f;
                PruneMarks(now);
            }

            if (Enabled && Plugin.TameBoardKey != null && !InputBlocked(player) && IsDownExact(Plugin.TameBoardKey.Value))
                PressKey(player);

            WatchBoarding(player, now);
        }

        // ─────────────────────────────────────────────────────────────
        // CLIENT: THE KEY
        // ─────────────────────────────────────────────────────────────

        /// <summary>True while the game owns the keyboard: Sailwright Plugin.cs:112-119 plus WingsoftheValkyrie
        /// ValkyrieInput.cs:36-54 (dead, cutscene, teleporting, store).</summary>
        private static bool InputBlocked(Player player)
        {
            if (player == null) return true;
            if (player.IsDead() || player.InCutscene() || player.IsTeleporting()) return true;
            if (Chat.instance != null && Chat.instance.HasFocus()) return true;
            if (global::Console.IsVisible() || TextInput.IsVisible() || Menu.IsVisible() || InventoryGui.IsVisible()) return true;
            if (StoreGui.IsVisible() || Minimap.IsOpen()) return true;
            return false;
        }

        /// <summary>The main key went down with EXACTLY its modifiers held (ALICE Hotkeys.cs:13-43): BepInEx's
        /// KeyboardShortcut.IsDown() also fires with extra modifiers held.</summary>
        private static bool IsDownExact(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None || !Input.GetKeyDown(shortcut.MainKey))
                return false;

            bool wantShift = false, wantCtrl = false, wantAlt = false;
            foreach (KeyCode m in shortcut.Modifiers)
            {
                switch (m)
                {
                    case KeyCode.LeftShift: case KeyCode.RightShift: wantShift = true; break;
                    case KeyCode.LeftControl: case KeyCode.RightControl: wantCtrl = true; break;
                    case KeyCode.LeftAlt: case KeyCode.RightAlt: wantAlt = true; break;
                }
            }

            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ctrl  = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt   = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            return shift == wantShift && ctrl == wantCtrl && alt == wantAlt;
        }

        /// <summary>The key as a player reads it, "Ctrl+U" (ALICE Hotkeys.cs:46-75).</summary>
        public static string KeyText()
        {
            if (Plugin.TameBoardKey == null)
                return "U";

            KeyboardShortcut k = Plugin.TameBoardKey.Value;
            if (k.MainKey == KeyCode.None)
                return "-";

            var sb = new StringBuilder();
            foreach (KeyCode m in k.Modifiers)
            {
                switch (m)
                {
                    case KeyCode.LeftShift: case KeyCode.RightShift: sb.Append("Shift+"); break;
                    case KeyCode.LeftControl: case KeyCode.RightControl: sb.Append("Ctrl+"); break;
                    case KeyCode.LeftAlt: case KeyCode.RightAlt: sb.Append("Alt+"); break;
                    default: sb.Append(m).Append('+'); break;
                }
            }
            return sb.Append(k.MainKey).ToString();
        }

        private static void PressKey(Player player)
        {
            // Player.GetHoverObject (Player.cs:4406) is the interactable under the crosshair; a creature's colliders can be
            // children, so look up the parent chain. GetHoverCreature (Player.cs:4401) as a fallback.
            GameObject hover = player.GetHoverObject();
            Character c = hover != null ? hover.GetComponentInParent<Character>() : null;
            if (c == null)
                c = player.GetHoverCreature();

            if (c == null || c.IsPlayer() || !c.IsTamed())
                return;

            ToggleMark(c);
        }

        /// <summary>
        /// Mark or unmark a tame, with the same checks and feedback the key gives. Returns true if it is marked afterwards.
        /// Public for the autotest (the key's own path).
        /// </summary>
        public static bool ToggleMark(Character c)
        {
            Player player = Player.m_localPlayer;
            if (c == null || player == null || !Enabled)
                return false;

            ZNetView nv = c.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid())
                return false;

            ZDOID id = nv.GetZDO().m_uid;
            string name = SafeName(c);

            if (_marks.Remove(id))
            {
                Say(NjordText.L("njord_tame_unmarked", name));
                return false;
            }

            if (!c.IsTamed())
                return false;

            Tameable t = c.GetComponent<Tameable>();
            if (t != null && t.HaveRider())
                return false;

            if (Vector3.Distance(player.transform.position, c.transform.position) > Range)
            {
                Say(NjordText.L("njord_tame_too_far", name));
                return false;
            }

            _marks[id] = new Mark { Name = name, At = Time.time };

            bool onShip = NjordTameDeck.ShipUnder(c) != null;
            Say(NjordText.L(onShip ? "njord_tame_marked_ashore" : "njord_tame_marked_board", name));

            try
            {
                NjordRuneVFX.SpawnBurst(c.transform.position + Vector3.up * Mathf.Max(0.5f, c.GetHeight() * 0.6f),
                    NjordRuntimeConfig.Instance.VFX_Color, 12);
            }
            catch { }

            return true;
        }

        public static bool IsMarked(ZDOID id) => _marks.ContainsKey(id);

        /// <summary>Forget every mark (Shutdown; the autotest between its steps).</summary>
        public static void ClearMarks() => _marks.Clear();

        public static bool IsMarked(Character c)
        {
            ZNetView nv = c != null ? c.GetComponent<ZNetView>() : null;
            return nv != null && nv.IsValid() && _marks.ContainsKey(nv.GetZDO().m_uid);
        }

        public static int MarkCount => _marks.Count;

        private static void PruneMarks(float now)
        {
            if (_marks.Count == 0)
                return;

            _scratchIds.Clear();
            foreach (var kv in _marks)
                if (now - kv.Value.At > MarkLifetime)
                    _scratchIds.Add(kv.Key);

            foreach (ZDOID id in _scratchIds)
                _marks.Remove(id);
        }

        private static string SafeName(Character c)
        {
            try
            {
                string n = c.GetHoverName();
                if (!string.IsNullOrEmpty(n))
                    return Localization.instance != null ? Localization.instance.Localize(n) : n;
            }
            catch { }
            return c.name.Replace("(Clone)", "");
        }

        private static void Say(string text, MessageHud.MessageType where = MessageHud.MessageType.Center)
        {
            if (string.IsNullOrEmpty(text))
                return;
            try { Player.m_localPlayer?.Message(where, text); } catch { }
        }

        // ─────────────────────────────────────────────────────────────
        // CLIENT: BOARDING AND LANDING
        // ─────────────────────────────────────────────────────────────

        private static void WatchBoarding(Player player, float now)
        {
            // Ship.GetLocalShip: the hull whose volume trigger the local player is inside (Ship.cs:722-758, 815-822).
            Ship cur = Ship.GetLocalShip();
            // Treading water, or wading in the shallows beside her, is not being aboard.
            if (cur != null && (player.IsSwimming() || player.InWater()) && !player.IsAttachedToShip())
                cur = null;
            _watchState = $"local ship {(cur != null ? cur.name : (Ship.GetLocalShip() != null ? "ignored: in the water" : "none"))}, aboard {(_aboard != null ? _aboard.name : "none")}, sent {_boardSent}, marks {_marks.Count}, enabled {Enabled}, swimming {player.IsSwimming()}, in water {player.InWater()}";

            if (cur != null)
            {
                _leftShip = null;

                if (cur != _aboard)
                {
                    _aboard = cur;
                    _aboardSince = now;
                    _boardSent = false;
                }

                if (!_boardSent && now - _aboardSince >= BoardDelay)
                {
                    _boardSent = true;
                    if (_marks.Count > 0 && Enabled)
                        SendBoard(player, cur);
                }
                return;
            }

            if (_aboard != null)
            {
                _leftShip = _aboard;
                _leftAt = now;
                _aboard = null;
                _boardSent = false;
            }

            if (_leftShip == null)
                return;

            if (now - _leftAt > AshoreWindow)
            {
                _leftShip = null;
                return;
            }

            // Ashore = standing on dry ground that is not a hull. IsOnGround and the ground body (PLAYER-ATTACH-AND-AIRBORNE
            // -FACTS.md lines 16-22: GetStandingOnShip needs IsOnGround).
            if (now - _leftAt < BoardDelay || !player.IsOnGround() || player.IsSwimming() || player.InWater())
                return;

            Collider ground = player.GetLastGroundCollider();
            if (ground != null && ground.GetComponentInParent<Ship>() != null)
                return;

            Ship left = _leftShip;
            _leftShip = null;
            if (_marks.Count > 0 && Enabled)
                SendAshore(player, left);
        }

        private struct Pick
        {
            public ZDOID Id;
            public Character C;
            public float Radius;
            public float Height;
            public string Name;
        }

        private static readonly List<Pick> _picks = new List<Pick>();

        private static void CollectMarked(Player player, Ship ship, bool wantOnShip)
        {
            _picks.Clear();
            foreach (var kv in _marks)
            {
                GameObject go = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(kv.Key) : null;
                Character c = go != null ? go.GetComponent<Character>() : null;

                bool onThis = c != null && NjordTameDeck.ShipUnder(c) == ship;
                if (c != null && onThis != wantOnShip)
                    continue;
                if (c == null && wantOnShip)
                    continue;   // ashore needs a tame we can see on this deck

                _picks.Add(new Pick
                {
                    Id = kv.Key,
                    C = c,
                    Radius = c != null ? Mathf.Clamp(c.GetRadius(), 0.25f, 2.5f) : 0.6f,
                    Height = c != null ? Mathf.Clamp(c.GetHeight(), 0.5f, 4f) : 1.2f,
                    Name = kv.Value.Name
                });
            }

            // Nearest first, so the cap keeps the ones beside the player.
            Vector3 at = player.transform.position;
            _picks.Sort((a, b) =>
            {
                float da = a.C != null ? (a.C.transform.position - at).sqrMagnitude : float.MaxValue;
                float db = b.C != null ? (b.C.transform.position - at).sqrMagnitude : float.MaxValue;
                return da.CompareTo(db);
            });
            if (_picks.Count > MaxPerRequest)
                _picks.RemoveRange(MaxPerRequest, _picks.Count - MaxPerRequest);
        }

        private static void SendBoard(Player player, Ship ship)
        {
            ZNetView sv = ship != null ? ship.GetComponent<ZNetView>() : null;
            if (sv == null || !sv.IsValid() || ZRoutedRpc.instance == null)
                return;

            CollectMarked(player, ship, wantOnShip: false);
            if (_picks.Count == 0)
                return;

            List<Vector3> spots = DeckSpots(ship, player, _picks);
            var pkg = new ZPackage();
            int n = 0;
            var body = new ZPackage();
            for (int i = 0; i < _picks.Count; i++)
            {
                if (i >= spots.Count || float.IsNaN(spots[i].x))
                {
                    Say(NjordText.L("njord_tame_no_room", _picks[i].Name), MessageHud.MessageType.TopLeft);
                    continue;
                }

                Quaternion rot = Quaternion.LookRotation(Flat(ship.transform.forward));
                body.Write(_picks[i].Id);
                body.Write(spots[i]);
                body.Write(rot);
                n++;
            }

            if (n == 0)
                return;

            pkg.Write(WireVersion);
            pkg.Write(ModeBoard);
            pkg.Write(sv.GetZDO().m_uid);
            pkg.Write(n);
            pkg.Write(body);
            ZRoutedRpc.instance.InvokeRoutedRPC(RpcMove, pkg);
            NjordDebug.Info($"[Tames] Asked to bring {n} tame(s) aboard {ship.name}.");
        }

        private static void SendAshore(Player player, Ship ship)
        {
            if (ship == null || ZRoutedRpc.instance == null)
                return;

            ZNetView sv = ship.GetComponent<ZNetView>();
            CollectMarked(player, ship, wantOnShip: true);
            if (_picks.Count == 0)
                return;

            List<Vector3> spots = LandSpots(player, ship, _picks);
            var body = new ZPackage();
            int n = 0;
            for (int i = 0; i < _picks.Count; i++)
            {
                if (i >= spots.Count || float.IsNaN(spots[i].x))
                {
                    Say(NjordText.L("njord_tame_no_room", _picks[i].Name), MessageHud.MessageType.TopLeft);
                    continue;
                }

                Quaternion rot = Quaternion.LookRotation(Flat(spots[i] - player.transform.position, player.transform.forward));
                body.Write(_picks[i].Id);
                body.Write(spots[i]);
                body.Write(rot);
                n++;
            }

            if (n == 0)
                return;

            var pkg = new ZPackage();
            pkg.Write(WireVersion);
            pkg.Write(ModeAshore);
            pkg.Write(sv != null && sv.IsValid() ? sv.GetZDO().m_uid : ZDOID.None);
            pkg.Write(n);
            pkg.Write(body);
            ZRoutedRpc.instance.InvokeRoutedRPC(RpcMove, pkg);
            NjordDebug.Info($"[Tames] Asked to set {n} tame(s) ashore.");
        }

        private static Vector3 Flat(Vector3 v, Vector3 fallback = default)
        {
            v.y = 0f;
            if (v.sqrMagnitude < 1e-4f)
            {
                v = fallback;
                v.y = 0f;
            }
            return v.sqrMagnitude < 1e-4f ? Vector3.forward : v.normalized;
        }

        // ZoneSystem's own solid-ground mask (decompile 1.0.32 ZoneSystem.cs:678), plus the hull layer for the deck.
        private static int _solidMask, _deckMask, _roomMask;

        private static void Masks()
        {
            if (_solidMask != 0)
                return;
            _solidMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");
            _deckMask  = _solidMask | LayerMask.GetMask("vehicle");
            // What a tame must not be put inside: anything solid, the hull's own fittings, players and creatures.
            _roomMask  = _deckMask | LayerMask.GetMask("character", "character_net", "character_noenv", "player");
        }

        private static readonly string[] Rigging = { "mast", "sail", "rig", "ladder", "post", "pole", "spar" };

        private static bool IsRigging(Collider col)
        {
            for (Transform t = col.transform; t != null && t.GetComponent<Ship>() == null; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                foreach (string r in Rigging)
                    if (n.Contains(r))
                        return true;
            }
            return false;
        }

        private static readonly Collider[] _overlap = new Collider[16];

        /// <summary>Room for a capsule of this size standing on <paramref name="at"/>, ignoring the tame itself.</summary>
        private static bool HasRoom(Vector3 at, Vector3 up, float radius, float height, Character self)
        {
            float r = radius * 0.9f;
            Vector3 a = at + up * (radius + 0.15f);
            Vector3 b = at + up * Mathf.Max(radius + 0.15f, height - radius);
            int n = Physics.OverlapCapsuleNonAlloc(a, b, r, _overlap, _roomMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider col = _overlap[i];
                if (col == null) continue;
                if (self != null && col.GetComponentInParent<Character>() == self) continue;
                return false;
            }
            return true;
        }

        private static bool FarFromChosen(List<Vector3> chosen, List<Pick> picks, Vector3 at, float radius)
        {
            for (int j = 0; j < chosen.Count; j++)
            {
                if (float.IsNaN(chosen[j].x)) continue;
                float need = Mathf.Max(0.9f, radius + picks[j].Radius + 0.2f);
                if ((chosen[j] - at).sqrMagnitude < need * need)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Open deck: a downward ray grid over the hull's float collider (Ship.m_floatCollider, the box that decides her
        /// buoyancy, so it spans the hull). A spot must be on THIS hull, near level (normal . up >= 0.6), not on rigging, have
        /// head room for the tame, and keep clear of the other spots; nearest the player first. Njord's own code.
        /// NaN where a tame finds no room.
        /// </summary>
        private static List<Vector3> DeckSpots(Ship ship, Player player, List<Pick> picks)
        {
            Masks();
            var result = new List<Vector3>();
            BoxCollider box = ship.m_floatCollider;
            if (box == null)
            {
                for (int i = 0; i < picks.Count; i++) result.Add(new Vector3(float.NaN, 0f, 0f));
                return result;
            }

            Transform bt = box.transform;
            Vector3 up = ship.transform.up;
            var candidates = new List<Vector3>();
            const float step = 0.5f;
            Vector3 c = box.center, s = box.size;
            for (float x = c.x - s.x * 0.5f + 0.3f; x <= c.x + s.x * 0.5f - 0.3f; x += step)
            {
                for (float z = c.z - s.z * 0.5f + 0.3f; z <= c.z + s.z * 0.5f - 0.3f; z += step)
                {
                    Vector3 origin = bt.TransformPoint(new Vector3(x, c.y + s.y * 0.5f, z)) + up * 4f;
                    if (DeckHit(origin, -up, ship, out Vector3 point, out Vector3 normal) && Vector3.Dot(normal, up) >= 0.6f)
                        candidates.Add(point);
                }
            }

            Vector3 me = player.transform.position;
            candidates.Sort((a, b) => (a - me).sqrMagnitude.CompareTo((b - me).sqrMagnitude));

            float playerClear = 0.6f;
            var why = new StringBuilder();
            // The deck's own level: the median of every hit (rails and benches are a minority at the edges), measured up from the float box's origin.
            var heights = new List<float>();
            foreach (Vector3 cand in candidates) heights.Add(Vector3.Dot(cand - bt.position, up));
            heights.Sort();
            float deckLevel = heights.Count > 0 ? heights[heights.Count / 2] : 0f;
            why.Append($"{candidates.Count} candidate(s), deck level {deckLevel:0.00}, feet {Vector3.Dot(me - bt.position, up):0.00}");
            foreach (Pick p in picks)
            {
                Vector3 found = new Vector3(float.NaN, 0f, 0f);
                int nearMe = 0, crowded = 0, noRoom = 0;
                var ledge = new int[OpenDeckReasons.Length];
                foreach (Vector3 cand in candidates)
                {
                    if (Flat2(cand - me) < playerClear + p.Radius) { nearMe++; continue; }
                    if (!FarFromChosen(result, picks, cand, p.Radius)) { crowded++; continue; }
                    int reason = OpenDeck(cand, box, up, deckLevel, p.Radius);
                    if (reason != 0) { ledge[reason]++; continue; }
                    if (!HasRoom(cand, up, p.Radius, p.Height, p.C)) { noRoom++; continue; }
                    found = cand + up * 0.05f;
                    break;
                }
                result.Add(found);
                why.Append($"; {p.Name}: {(float.IsNaN(found.x) ? "none" : "found")} (by me {nearMe}, crowded {crowded}, no room {noRoom}");
                for (int k = 1; k < ledge.Length; k++) why.Append($", {OpenDeckReasons[k]} {ledge[k]}");
                why.Append(")");
            }
            LastSpotStats = why.ToString();
            NjordDebug.Info($"[Tames] Deck spots on {ship.name}: {LastSpotStats}");
            return result;
        }

        /// <summary>
        /// Open deck, not a ledge. A gunwale or the bow's rail faces up and is part of the hull, so it passes the grid's own
        /// test (autotest run 20261207-225010, tames-on-deck.png: a wolf set on the Karve's bow rail, half over the water).
        /// So: (1) the spot is no higher than the player's own feet + 0.4 m (the player is standing on the deck; the rail
        /// is above it); (2) in all four of the hull's directions, out to the tame's radius + 0.25 m, the SAME hull is
        /// still underneath, facing up, and not more than 0.5 m higher. Lower is fine: a Karve's floor is slats with gaps,
        /// and a probe between them lands on the bottom planks (a "same height" rule refused every spot, full run
        /// 20261207-235011: "No room on deck").
        /// </summary>
        /// <summary>The deck-spot search's last tally (candidates, and why each was passed over), for the log and the autotest.</summary>
        internal static string LastSpotStats = "";

        private static readonly string[] OpenDeckReasons = { "ok", "above the deck", "at the side" };

        /// <summary>
        /// Open deck, not a ledge. A gunwale or the bow's rail faces up and is part of the hull, so it passes the grid's own
        /// test (autotest run 20261207-225010, tames-on-deck.png: a wolf set on the Karve's bow rail, half over the water).
        /// 0 = open deck, else the index of the reason in OpenDeckReasons:
        ///  1. more than 0.35 m above the deck's own level (<paramref name="deckLevel"/>: the median grid hit,
        ///     so the floor, never the rails and benches that stand above it);
        ///  2. closer to the float box's sides or ends than the tame's radius (its centre would hang over the edge).
        /// A first rule that probed the deck around each spot refused every spot on a Karve (her floor is slats, her ribs and
        /// benches stand up between them: run 20261207-235327, 51 candidates, all refused).
        /// </summary>
        private static int OpenDeck(Vector3 at, BoxCollider box, Vector3 up, float deckLevel, float radius)
        {
            if (Vector3.Dot(at - box.transform.position, up) > deckLevel + 0.35f)
                return 1;

            Vector3 l = box.transform.InverseTransformPoint(at) - box.center;
            Vector3 h = box.size * 0.5f;
            float inset = Mathf.Max(0.3f, radius);
            if (Mathf.Abs(l.x) > h.x - inset || Mathf.Abs(l.z) > h.z - inset)
                return 2;
            return 0;
        }
        private static float Flat2(Vector3 v) { v.y = 0f; return v.magnitude; }

        private static readonly RaycastHit[] _rayHits = new RaycastHit[16];

        /// <summary>The first surface of THIS hull under <paramref name="origin"/> that is not rigging. Rigging (a mast, a
        /// sail, a ladder...) is looked through, so the deck under a sail still counts; anything that is not part of this
        /// hull blocks the spot.</summary>
        private static bool DeckHit(Vector3 origin, Vector3 down, Ship ship, out Vector3 point, out Vector3 normal)
        {
            point = normal = Vector3.zero;
            int n = Physics.RaycastNonAlloc(origin, down, _rayHits, 10f, _deckMask, QueryTriggerInteraction.Ignore);
            if (n <= 0)
                return false;

            Array.Sort(_rayHits, 0, n, HitByDistance.Instance);
            for (int i = 0; i < n; i++)
            {
                Collider col = _rayHits[i].collider;
                if (col == null) continue;
                if (col.GetComponentInParent<Ship>() != ship) return false;
                if (IsRigging(col)) continue;
                point = _rayHits[i].point;
                normal = _rayHits[i].normal;
                return true;
            }
            return false;
        }

        private sealed class HitByDistance : IComparer<RaycastHit>
        {
            public static readonly HitByDistance Instance = new HitByDistance();
            public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
        }

        /// <summary>
        /// Dry land beside the player: rings at 1.6 / 2.4 / 3.2 m, the side away from the hull first. A spot is solid
        /// ground that is not a moving body (ZoneSystem.GetSolidHeight refuses a hit with an attachedRigidbody,
        /// ZoneSystem.cs:2772-2781), near level, above the water here (Floating.GetLiquidLevel) and above sea level
        /// (the server's own test), within 2.5 m of the player's height, with room.
        /// </summary>
        private static List<Vector3> LandSpots(Player player, Ship ship, List<Pick> picks)
        {
            Masks();
            var result = new List<Vector3>();
            Vector3 me = player.transform.position;
            Vector3 away = ship != null ? Flat(me - ship.transform.position, player.transform.forward) : Flat(player.transform.forward);
            float sea = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;

            var candidates = new List<(Vector3 p, float score)>();
            foreach (float r in new[] { 1.6f, 2.4f, 3.2f })
            {
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.PI / 8f;
                    Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 origin = new Vector3(me.x + d.x * r, me.y + 3f, me.z + d.z * r);
                    if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 7f, _deckMask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (hit.collider.attachedRigidbody != null) continue;               // a hull, a cart: not land
                    if (hit.normal.y < 0.6f) continue;
                    if (Mathf.Abs(hit.point.y - me.y) > 2.5f) continue;
                    if (hit.point.y < sea + AboveSea + 0.05f) continue;
                    float liquid = Floating.GetLiquidLevel(hit.point);
                    if (hit.point.y < liquid + 0.1f) continue;
                    candidates.Add((hit.point, r - 0.8f * Vector3.Dot(d, away)));
                }
            }
            candidates.Sort((x, y) => x.score.CompareTo(y.score));

            foreach (Pick p in picks)
            {
                Vector3 found = new Vector3(float.NaN, 0f, 0f);
                foreach (var cand in candidates)
                {
                    if (Flat2(cand.p - me) < 0.6f + p.Radius) continue;
                    if (!FarFromChosen(result, picks, cand.p, p.Radius)) continue;
                    if (!HasRoom(cand.p, Vector3.up, p.Radius, p.Height, p.C)) continue;
                    found = cand.p + Vector3.up * 0.1f;
                    break;
                }
                result.Add(found);
            }
            return result;
        }

        // ─────────────────────────────────────────────────────────────
        // CLIENT: THE ANSWER
        // ─────────────────────────────────────────────────────────────

        private static void RPC_Reply(long sender, ZPackage pkg)
        {
            if (pkg == null)
                return;

            try
            {
                if (pkg.ReadInt() != WireVersion)
                    return;

                int mode = pkg.ReadInt();
                int count = pkg.ReadInt();
                LastReply.Clear();
                LastReplyMode = mode;
                Replies++;

                int moved = 0;
                for (int i = 0; i < count && i < MaxPerRequest * 2; i++)
                {
                    ZDOID id = pkg.ReadZDOID();
                    bool ok = pkg.ReadBool();
                    string sentence = pkg.ReadString();
                    LastReply.Add((id, ok, sentence));

                    string name = _marks.TryGetValue(id, out Mark m) ? m.Name : NameOf(id);
                    if (ok)
                    {
                        moved++;
                        _marks.Remove(id);   // moved: the mark has done its work (see the report: one mark, one move)
                        continue;
                    }

                    // Refused: keep the mark (it may succeed at the next boarding or landing), except where it never can.
                    if (sentence == NjordText.En("njord_wire_tame_not_tamed"))
                        _marks.Remove(id);

                    Say(NjordText.L("njord_tame_refused", name, NjordText.FromWire(sentence)), MessageHud.MessageType.TopLeft);
                }

                // Two literal stems, not a ?: between them: tools/check_translations.py finds Count stems only as
                // NjordText.Count("njord_...", so a computed stem reads as an unknown key and its _one/_many as unused.
                if (moved > 0 && mode == ModeBoard)
                    Say(NjordText.Count("njord_tame_boarded", moved));
                else if (moved > 0)
                    Say(NjordText.Count("njord_tame_ashore", moved));
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Tames] Could not read the server's answer: {e.Message}");
            }
        }

        private static string NameOf(ZDOID id)
        {
            try
            {
                GameObject go = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(id) : null;
                Character c = go != null ? go.GetComponent<Character>() : null;
                if (c != null) return SafeName(c);
            }
            catch { }
            return "?";
        }

        // ─────────────────────────────────────────────────────────────
        // SERVER
        // ─────────────────────────────────────────────────────────────

        private struct Ask
        {
            public ZDOID Id;
            public Vector3 Spot;
            public Quaternion Rot;
        }

        private static void RPC_Move(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || pkg == null || ZDOMan.instance == null)
                return;

            try
            {
                float now = Time.time;
                if (_lastRequest.TryGetValue(sender, out float last) && now - last < RequestInterval)
                {
                    NjordDebug.Info($"[Tames] A second request from {sender} inside {RequestInterval:0} s was dropped.");
                    return;   // dropped, never queued (DvergrAllies JobNet.cs:104)
                }
                _lastRequest[sender] = now;

                if (pkg.ReadInt() != WireVersion)
                    return;

                int mode = pkg.ReadInt();
                ZDOID shipId = pkg.ReadZDOID();
                int count = pkg.ReadInt();
                ZPackage body = pkg.ReadPackage();

                if (mode != ModeBoard && mode != ModeAshore)
                    return;

                var asks = new List<Ask>();
                var seen = new HashSet<ZDOID>();
                for (int i = 0; i < count && asks.Count < MaxPerRequest; i++)
                {
                    var a = new Ask { Id = body.ReadZDOID(), Spot = body.ReadVector3(), Rot = body.ReadQuaternion() };
                    if (seen.Add(a.Id) && IsFinite(a.Spot))
                        asks.Add(a);
                }

                var results = new List<(ZDOID, bool, string)>();

                if (!Enabled)
                {
                    foreach (Ask a in asks) results.Add((a.Id, false, NjordText.En("njord_wire_tame_off")));
                    Reply(sender, mode, results);
                    return;
                }

                // WHO IS ASKING: the connection's own character ZDO. The routed sender id is the one vanilla delivers; on an
                // unguarded server a modified client can forge it (ROUTED-RPC-SENDER-AND-COMPANION-LINK-FACTS.md section 1),
                // which at worst moves tames toward ANOTHER player's own deck or feet, inside that player's range - the
                // feature lets anyone move any tame anyway. Positions come from that ZDO, never from the package.
                ZDO who = RequesterZdo(sender);
                if (who == null)
                {
                    NjordDebug.Info($"[Tames] Request from {sender}, who has no character in this world: dropped.");
                    return;
                }
                Vector3 whoPos = who.GetPosition();

                ZDO ship = null;
                Bounds hull = default;
                string shipRefusal = null;

                if (mode == ModeBoard)
                {
                    ship = shipId.IsNone() ? null : ZDOMan.instance.GetZDO(shipId);
                    Bounds? box = ship != null ? HullBox(ship.GetPrefab()) : null;
                    if (ship == null || !ship.IsValid() || !box.HasValue)
                        shipRefusal = NjordText.En("njord_wire_tame_not_aboard");
                    else
                    {
                        hull = box.Value;
                        if ((ship.GetRotation() * Vector3.up).y < CapsizedUpY)
                            shipRefusal = NjordText.En("njord_wire_tame_capsized");
                        else if (!InHull(ship, hull, whoPos, 1f))
                            shipRefusal = NjordText.En("njord_wire_tame_not_aboard");
                    }
                }

                float range = Range;
                float sea = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;

                foreach (Ask a in asks)
                {
                    ZDO tame = null;
                    string why = shipRefusal ?? CheckTame(a.Id, whoPos, range, out tame);

                    if (why == null)
                    {
                        if (mode == ModeBoard)
                        {
                            if (!InHull(ship, hull, a.Spot, 1f))
                                why = NjordText.En("njord_wire_tame_bad_spot");
                        }
                        else
                        {
                            Vector3 d = a.Spot - whoPos;
                            float flat = new Vector2(d.x, d.z).magnitude;
                            if (flat > AshoreMaxDistance || Mathf.Abs(d.y) > AshoreMaxRise || a.Spot.y < sea + AboveSea)
                                why = NjordText.En("njord_wire_tame_bad_spot");
                        }
                    }

                    if (why == null)
                    {
                        Quaternion rot = Normalised(a.Rot);
                        bool moved;
                        if (mode == ModeBoard)
                        {
                            Quaternion sr = ship.GetRotation();
                            Vector3 local = Quaternion.Inverse(sr) * (a.Spot - ship.GetPosition());
                            Quaternion localRot = Quaternion.Inverse(sr) * rot;
                            moved = NjordTameHold.Move(tame, a.Spot, rot, ship, local, localRot);
                        }
                        else
                        {
                            moved = NjordTameHold.Move(tame, a.Spot, rot, null, Vector3.zero, Quaternion.identity);
                        }

                        if (!moved)
                            why = NjordText.En("njord_wire_tame_busy");
                    }

                    results.Add((a.Id, why == null, why ?? string.Empty));
                }

                int ok = 0;
                foreach (var r in results) if (r.Item2) ok++;
                NjordDebug.Info($"[Tames] {(mode == ModeBoard ? "Board" : "Ashore")} for {sender}: {ok} of {results.Count} moved.");

                Reply(sender, mode, results);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Tames] A tame request could not be answered: {e.Message}");
            }
        }

        /// <summary>One tame, from this server's own ZDO. Null = it may move.</summary>
        private static string CheckTame(ZDOID id, Vector3 whoPos, float range, out ZDO tame)
        {
            tame = id.IsNone() ? null : ZDOMan.instance.GetZDO(id);
            if (tame == null || !tame.IsValid())
                return NjordText.En("njord_wire_tame_too_far");   // nothing this server knows of near anyone

            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(tame.GetPrefab()) : null;
            if (prefab == null || prefab.GetComponent<Character>() == null || prefab.GetComponent<Player>() != null)
                return NjordText.En("njord_wire_tame_not_tamed");

            // Character.IsTamed reads ZDOVars.s_tamed (decompile 1.0.32 Character.cs:4336-4346); Tameable.IsTamed also
            // honours m_startsTamed (Tameable.cs:166-173), read off the prefab.
            Tameable tp = prefab.GetComponent<Tameable>();
            bool tamed = tame.GetBool(ZDOVars.s_tamed) || (tp != null && tp.m_startsTamed);
            if (!tamed)
                return NjordText.En("njord_wire_tame_not_tamed");

            if (NjordTameHold.IsHeld(id))
                return NjordText.En("njord_wire_tame_busy");

            // Ridden: a saddle keeps its rider in the CREATURE's ZDO (Sadle.cs:67 uses the creature's ZNetView; s_user,
            // Sadle.cs:348, 387, 444).
            if (tame.GetLong(ZDOVars.s_user, 0L) != 0L)
                return NjordText.En("njord_wire_tame_busy");

            if (Vector3.Distance(tame.GetPosition(), whoPos) > range)
                return NjordText.En("njord_wire_tame_too_far");

            return null;
        }

        private static void Reply(long peer, int mode, List<(ZDOID id, bool ok, string sentence)> results)
        {
            try
            {
                var pkg = new ZPackage();
                pkg.Write(WireVersion);
                pkg.Write(mode);
                pkg.Write(results.Count);
                foreach (var r in results)
                {
                    pkg.Write(r.id);
                    pkg.Write(r.ok);
                    pkg.Write(r.sentence ?? string.Empty);
                }
                ZRoutedRpc.instance.InvokeRoutedRPC(peer, RpcReply, pkg);
            }
            catch { }
        }

        /// <summary>The requester's character ZDO: this machine's own player when the request is local (single player, the
        /// host), else the peer's m_characterID (ZNetPeer.cs:21; ZNet.GetAllCharacterZDOS reads the same, ZNet.cs:2243-2262).</summary>
        private static ZDO RequesterZdo(long sender)
        {
            ZDOID cid = ZDOID.None;
            if (sender == ZDOMan.GetSessionID())
                cid = ZNet.instance.LocalPlayerCharacterID;
            else
            {
                ZNetPeer peer = ZNet.instance.GetPeer(sender);
                if (peer != null && peer.IsReady())
                    cid = peer.m_characterID;
            }
            return cid.IsNone() ? null : ZDOMan.instance.GetZDO(cid);
        }

        /// <summary>
        /// A hull prefab's float box in the hull's own space (Ship.m_floatCollider is a BoxCollider, Ship.cs:42, possibly on
        /// a child: its eight corners are carried into the root's space). Read from the PREFAB, so a headless server has it.
        /// Null if the prefab is not a hull.
        /// </summary>
        internal static Bounds? HullBox(int prefabHash)
        {
            if (_hullBoxByPrefab.TryGetValue(prefabHash, out Bounds? known))
                return known;

            Bounds? box = null;
            try
            {
                GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabHash) : null;
                Ship s = prefab != null ? prefab.GetComponent<Ship>() : null;
                if (s != null && s.m_floatCollider != null)
                {
                    BoxCollider fc = s.m_floatCollider;
                    Transform root = prefab.transform;
                    var b = new Bounds();
                    bool first = true;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 sign = new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.5f : 0.5f, (i & 4) == 0 ? -0.5f : 0.5f);
                        Vector3 w = fc.transform.TransformPoint(fc.center + Vector3.Scale(fc.size, sign));
                        Vector3 l = root.InverseTransformPoint(w);
                        if (first) { b = new Bounds(l, Vector3.zero); first = false; }
                        else b.Encapsulate(l);
                    }
                    box = b;
                }
            }
            catch { }

            _hullBoxByPrefab[prefabHash] = box;
            return box;
        }

        /// <summary>Inside the hull's column: within the float box sideways (plus <paramref name="margin"/>), from 1.5 m
        /// under it to 4 m over it (the deck and whoever stands on it are above the float box, which sits at the waterline).</summary>
        internal static bool InHull(ZDO ship, Bounds box, Vector3 world, float margin)
        {
            Vector3 l = Quaternion.Inverse(ship.GetRotation()) * (world - ship.GetPosition());
            return l.x >= box.min.x - margin && l.x <= box.max.x + margin
                && l.z >= box.min.z - margin && l.z <= box.max.z + margin
                && l.y >= box.min.y - 1.5f && l.y <= box.max.y + 4f;
        }

        private static bool IsFinite(Vector3 v) =>
            !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        private static Quaternion Normalised(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (m < 1e-4f || float.IsNaN(m)) return Quaternion.identity;
            // Upright only: a tame is never stood on its side by a client's rotation.
            Vector3 f = new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) * Vector3.forward;
            return Quaternion.LookRotation(Flat(f));
        }
    }

    /// <summary>
    /// Deck keeping: which tames stand on which deck, cheaply, for the four patches in Patches/NjordTameDeckRune.cs. Runs on
    /// whichever machine owns the creature (BaseAI.UpdateAI returns at once for a non-owner, BaseAI.cs:305-315).
    /// </summary>
    public static class NjordTameDeck
    {
        private sealed class Info
        {
            public Character C;
            public ZNetView Nv;
            public Tameable T;
            public MonsterAI M;
            public bool Animal;
            public Ship Ship;           // last deck seen under it
            public float ShipUntil;     // ...trusted until (a swell lifts a creature off the deck for a moment)
            public float NextRay;
            public Vector3 LastGoal;
            public float LastGoalAt = -99f;
            public bool LastGoalOk;
        }

        private static ConditionalWeakTable<Character, Info> _byChar = new ConditionalWeakTable<Character, Info>();
        private static ConditionalWeakTable<BaseAI, Info> _byAi = new ConditionalWeakTable<BaseAI, Info>();
        private static int _mask;

        internal static void Clear()
        {
            _byChar = new ConditionalWeakTable<Character, Info>();
            _byAi = new ConditionalWeakTable<BaseAI, Info>();
        }

        private static int Mask
        {
            get
            {
                if (_mask == 0)
                    _mask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
                return _mask;
            }
        }

        private static Info Of(Character c)
        {
            if (_byChar.TryGetValue(c, out Info i))
                return i;
            i = Make(c);
            _byChar.Add(c, i);
            return i;
        }

        private static Info Of(BaseAI ai)
        {
            if (_byAi.TryGetValue(ai, out Info i))
                return i;
            Character c = ai.GetComponent<Character>();
            i = c != null ? Of(c) : Make(null);
            _byAi.Add(ai, i);
            return i;
        }

        private static Info Make(Character c) => new Info
        {
            C = c,
            Nv = c != null ? c.GetComponent<ZNetView>() : null,
            T = c != null ? c.GetComponent<Tameable>() : null,
            M = c != null ? c.GetComponent<MonsterAI>() : null,
            Animal = c != null && c.GetComponent<AnimalAI>() != null
        };

        /// <summary>
        /// The hull this creature stands on, or null. Character.GetStandingOnShip first (Character.cs:2835-2850: in a ship
        /// volume, on the ground, and the ground body is a Ship); a swell that lifts it for a moment keeps the last deck for
        /// a second while it is still inside her volume (InNumShipVolumes, counted by Ship.OnTriggerEnter/Exit,
        /// Ship.cs:735-756); else a short ray down, four times a second at most.
        /// </summary>
        public static Ship ShipUnder(Character c)
        {
            if (c == null)
                return null;
            return ShipUnder(Of(c), Time.time);
        }

        private static Ship ShipUnder(Info i, float now)
        {
            Character c = i.C;
            if (c == null)
                return null;

            if (c.InNumShipVolumes <= 0)
            {
                i.Ship = null;
                return null;
            }

            Ship s = c.GetStandingOnShip();
            if (s != null)
            {
                i.Ship = s;
                i.ShipUntil = now + 1f;
                return s;
            }

            if (i.Ship != null && now < i.ShipUntil)
                return i.Ship;

            if (now >= i.NextRay)
            {
                i.NextRay = now + 0.25f;
                Vector3 p = c.transform.position + Vector3.up * 0.5f;
                Ship hit = Physics.Raycast(p, Vector3.down, out RaycastHit h, 2f, Mask, QueryTriggerInteraction.Ignore)
                    ? h.collider.GetComponentInParent<Ship>() : null;
                i.Ship = hit;
                if (hit != null) i.ShipUntil = now + 0.5f;
            }
            else if (now >= i.ShipUntil)
            {
                i.Ship = null;
            }
            return i.Ship;
        }

        /// <summary>A tame this machine simulates, not ridden, standing on a deck: its deck, else null. The cheap tests first
        /// (most creatures that reach a patch are wild, or nowhere near a ship).</summary>
        private static Ship KeptDeck(Info i)
        {
            Character c = i.C;
            if (c == null || c.InNumShipVolumes <= 0 || c.IsPlayer() || !c.IsTamed())
                return null;
            if (i.Nv == null || !i.Nv.IsValid() || !i.Nv.IsOwner())
                return null;
            if (i.T != null && i.T.HaveRider())   // a rider steers it: Sadle.UpdateRiding inside MonsterAI.UpdateAI (MonsterAI.cs:364-367)
                return null;
            return ShipUnder(i, Time.time);
        }

        /// <summary>UpdateAI prefix: true = skip this creature's AI this frame (a Stay tame on a deck).</summary>
        internal static bool HoldStill(BaseAI ai)
        {
            if (!NjordTames.DeckKeeping)
                return false;

            Info i = Of(ai);
            if (i.C == null || i.C.InNumShipVolumes <= 0)
                return false;

            // Stay = a MonsterAI with no follow target (Tameable.RPC_Command clears it for Stay, Tameable.cs:466-470; the
            // follow target is MonsterAI.m_follow, MonsterAI.cs:140, 945-953), or a tamed AnimalAI (it has no Follow).
            bool stay = i.M != null ? i.M.GetFollowTarget() == null : i.Animal;
            if (!stay)
                return false;

            if (KeptDeck(i) == null)
                return false;

            // Not trying to move = ApplyGroundForce holds it on its ship-local spot (Character.cs:1946-1980).
            ai.StopMoving();
            NjordTames.StayHeld++;
            return true;
        }

        /// <summary>MoveTo prefix: true = refuse this goal (it is not over the deck this tame stands on).</summary>
        internal static bool RefuseGoal(BaseAI ai, Vector3 goal)
        {
            if (!NjordTames.DeckKeeping)
                return false;

            Info i = Of(ai);
            if (i.C == null || i.C.InNumShipVolumes <= 0)
                return false;

            Ship deck = KeptDeck(i);
            if (deck == null)
                return false;

            float now = Time.time;
            bool ok;
            if (now - i.LastGoalAt < 0.5f && (goal - i.LastGoal).sqrMagnitude < 0.25f)
            {
                ok = i.LastGoalOk;
            }
            else
            {
                ok = OverDeck(goal, deck);
                i.LastGoal = goal;
                i.LastGoalAt = now;
                i.LastGoalOk = ok;
            }

            if (ok)
                return false;

            ai.StopMoving();
            NjordTames.MoveToRefused++;
            return true;
        }

        /// <summary>Jump prefix: true = refuse (a tame on a deck never jumps; vanilla's AI jumps over obstacles,
        /// BaseAI.cs:885, 895, which on a deck is the rail).</summary>
        internal static bool RefuseJump(Character c)
        {
            if (!NjordTames.DeckKeeping || c == null || c.InNumShipVolumes <= 0 || c.IsPlayer())
                return false;

            Info i = Of(c);
            if (KeptDeck(i) == null)
                return false;

            NjordTames.JumpRefused++;
            return true;
        }

        /// <summary>A goal is over the deck when a ray dropped from above it, at the deck's height, lands on that hull.</summary>
        internal static bool OverDeck(Vector3 goal, Ship deck)
        {
            Vector3 origin = goal;
            origin.y = Mathf.Max(goal.y, deck.transform.position.y) + 4f;
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 12f, Mask, QueryTriggerInteraction.Ignore))
                return false;
            return hit.collider.GetComponentInParent<Ship>() == deck;
        }
    }
}
