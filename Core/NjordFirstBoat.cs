using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// The hull every player is given once, and the ledger that makes "once" mean it.
    ///
    /// This is the one transaction in the shipyard the client is not trusted with. Everything
    /// else follows vanilla's trust model - the buyer checks and pays out of their own
    /// inventory - but a grant that can be repeated is not a grant, so eligibility is decided
    /// on the server, against a file, and the row is written before the reply is sent. A
    /// crash mid-flight therefore denies a boat rather than giving away a second one.
    ///
    /// Rows are keyed by s_playerID - the identity that persists across worlds and servers,
    /// the same key the sailor stats use. Not ZDOID.UserID, which despite the name is the
    /// ZDOMan session and is new on every boot.
    /// </summary>
    public static class NjordFirstBoat
    {
        public const string RpcRequest = "Njord_FirstBoatRequest";
        public const string RpcGrant   = "Njord_FirstBoatGrant";
        public const string RpcDeny    = "Njord_FirstBoatDeny";

        public const int WireVersion = 1;

        public const string LedgerFileName = "njord_grants.tsv";

        private static readonly Dictionary<long, string> Granted = new Dictionary<long, string>();

        private static bool _loaded;
        private static bool _rpcRegistered;

        /// <summary>Set while a request is in flight, so the panel can say so instead of sending three.</summary>
        public static bool RequestPending { get; private set; }

        public static bool Enabled =>
            NjordHarbour.VendorEnabled &&
            NjordConfig.Vendor_FirstBoat_Enable != null &&
            NjordConfig.Vendor_FirstBoat_Enable.Value;

        internal static string LedgerPath =>
            Path.Combine(NjordBarrkbotExport.Folder, LedgerFileName);

        // ─────────────────────────────────────────────────────────────
        // REGISTRATION
        // ─────────────────────────────────────────────────────────────

        public static void RegisterRpc()
        {
            if (_rpcRegistered || ZRoutedRpc.instance == null)
                return;

            try
            {
                ZRoutedRpc.instance.Register(RpcRequest, new Action<long, ZPackage>(RPC_Request));
                ZRoutedRpc.instance.Register(RpcGrant,   new Action<long, ZPackage>(RPC_Grant));
                ZRoutedRpc.instance.Register(RpcDeny,    new Action<long, ZPackage>(RPC_Deny));
                _rpcRegistered = true;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[FirstBoat] Could not register the grant RPCs: {e.Message}");
            }
        }

        private static Vector3 _lastRequestedStand;
        private static Vector3 _lastRequestedLaunch;
        private static Vector3 _lastRequestedFacing;

        public static void Shutdown()
        {
            _rpcRegistered = false;
            _loaded        = false;
            RequestPending = false;
            _lastRequestedStand  = Vector3.zero;
            _lastRequestedLaunch = Vector3.zero;
            _lastRequestedFacing = Vector3.zero;
            Granted.Clear();
        }

        // ─────────────────────────────────────────────────────────────
        // CLIENT
        // ─────────────────────────────────────────────────────────────

        public static void Request() => Request(null);

        public static void Request(Trader trader)
        {
            Player player = Player.m_localPlayer;

            if (player == null || ZRoutedRpc.instance == null)
                return;

            if (RequestPending)
                return;

            try
            {
                Vector3 stand = trader != null
                    ? trader.transform.position
                    : player.transform.position;

                Vector3 launch = NjordHarbourSite.LaunchPointNear(stand);
                Vector3 facing = launch - stand;

                _lastRequestedStand  = stand;
                _lastRequestedLaunch = launch;
                _lastRequestedFacing = facing;

                var pkg = new ZPackage();
                pkg.Write(WireVersion);
                pkg.Write(player.GetPlayerID());
                pkg.Write(player.GetPlayerName() ?? string.Empty);
                pkg.Write(stand);
                pkg.Write(launch);
                pkg.Write(facing);

                RequestPending = true;
                ZRoutedRpc.instance.InvokeRoutedRPC(RpcRequest, pkg);
            }
            catch (Exception e)
            {
                RequestPending = false;
                NjordDebug.Warn($"[FirstBoat] Could not ask for a hull: {e.Message}");
            }
        }

        private static void RPC_Grant(long sender, ZPackage pkg)
        {
            RequestPending = false;

            if (pkg == null)
                return;

            try
            {
                if (pkg.ReadInt() != WireVersion)
                    return;

                string prefab = pkg.ReadString();
                Vector3 pos   = pkg.ReadVector3();
                Vector3 face  = pkg.ReadVector3();
                string shipName = pkg.ReadString();

                // If the player claimed at a specific Harbourmaster, ensure the boat drops
                // within that harbourmaster's radius and not at another harbour across the world.
                if (_lastRequestedLaunch.sqrMagnitude > 0.01f && _lastRequestedStand.sqrMagnitude > 0.01f)
                {
                    float dist = Vector3.Distance(pos, _lastRequestedStand);
                    if (dist > 60f)
                    {
                        NjordDebug.Info($"[FirstBoat] Server grant position {pos} was {dist:0}m away from the used Harbourmaster; redirecting launch to used slipway {_lastRequestedLaunch}.");
                        pos  = _lastRequestedLaunch;
                        face = _lastRequestedFacing;
                    }
                }

                _lastRequestedStand  = Vector3.zero;
                _lastRequestedLaunch = Vector3.zero;
                _lastRequestedFacing = Vector3.zero;

                Vector3 berth = NjordShipyard.ResolveLaunchPoint(pos);
                Ship ship = NjordShipyard.SpawnHull(prefab, berth, face);

                if (ship == null)
                {
                    Tell(NjordText.L("njord_first_launch_failed"));
                    return;
                }

                // A gift is not a christening. The player did not name her, and counting it
                // would inflate a public stat that means "boats you named".
                NjordShipName.Set(ship, shipName, countChristening: false);

                Tell(NjordText.L("njord_first_yours", shipName));
                NjordDebug.Log($"[FirstBoat] {shipName} granted and launched at {berth}.");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[FirstBoat] The grant could not be taken up: {e.Message}");
            }
        }

        private static void RPC_Deny(long sender, ZPackage pkg)
        {
            RequestPending = false;

            if (pkg == null)
                return;

            try
            {
                if (pkg.ReadInt() != WireVersion)
                    return;

                Tell(NjordText.FromWire(pkg.ReadString()));   // English on the wire (9L trap 2)
            }
            catch { }
        }

        private static void Tell(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            try
            {
                MessageHud.instance?.ShowMessage(MessageHud.MessageType.Center, text);
            }
            catch { }

            NjordShipwrightMessage.Latest = text;
        }

        // ─────────────────────────────────────────────────────────────
        // SERVER
        // ─────────────────────────────────────────────────────────────

        private static void RPC_Request(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || pkg == null)
                return;

            try
            {
                if (pkg.ReadInt() != WireVersion)
                    return;

                long playerId = pkg.ReadLong();
                string playerName = pkg.ReadString();

                Vector3 launch = Vector3.zero;
                Vector3 facing = Vector3.forward;
                bool hasRequestedCoords = false;

                if (pkg.Size() > pkg.GetPos())
                {
                    try
                    {
                        Vector3 reqStand  = pkg.ReadVector3();
                        Vector3 reqLaunch = pkg.ReadVector3();
                        Vector3 reqFacing = pkg.ReadVector3();

                        if (reqStand.sqrMagnitude > 0.01f && reqLaunch.sqrMagnitude > 0.01f)
                        {
                            launch = reqLaunch;
                            facing = reqFacing;
                            hasRequestedCoords = true;

                            NjordHarbour.RegisterKnownSite(reqStand, reqLaunch, "client");
                        }
                    }
                    catch (Exception ex)
                    {
                        NjordDebug.Warn($"[FirstBoat] Could not read requested harbour coords: {ex.Message}");
                    }
                }

                if (!Enabled)
                {
                    Deny(sender, NjordText.En("njord_wire_first_off"));
                    return;
                }

                if (playerId == 0)
                {
                    Deny(sender, NjordText.En("njord_wire_first_who"));
                    return;
                }

                LoadLedger();

                if (Granted.ContainsKey(playerId))
                {
                    Deny(sender, NjordText.En("njord_wire_first_had"));
                    return;
                }

                string prefab = NjordConfig.Vendor_FirstBoat_Hull != null ? NjordConfig.Vendor_FirstBoat_Hull.Value : "Raft";
                if (!NjordShipyard.IsHull(prefab))
                {
                    NjordDebug.Warn($"[FirstBoat] Vendor_FirstBoat_Hull is \"{prefab}\", which is not a hull in this world. Nobody can be given one.");
                    Deny(sender, NjordText.En("njord_wire_first_nothing"));
                    return;
                }

                if (!hasRequestedCoords)
                {
                    if (!NjordHarbour.IsPlaced)
                    {
                        Deny(sender, NjordText.En("njord_wire_first_no_slipway"));
                        return;
                    }

                    launch = NjordHarbour.Launch;
                    facing = launch - NjordHarbour.Stand;
                }

                // Written before the reply goes out. If this peer dies between the two, the
                // player is denied a boat rather than given a second one - and a denial is
                // something an admin can fix by hand, where a duplicate is not.
                Granted[playerId] = NjordBarrkbotExport.CleanPrefab(prefab);
                SaveLedger(playerId, playerName, prefab);

                var reply = new ZPackage();
                reply.Write(WireVersion);
                reply.Write(prefab);
                reply.Write(launch);
                reply.Write(facing);
                reply.Write(BuildShipName(playerName));

                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcGrant, reply);

                NjordDebug.Log($"[FirstBoat] {playerName} ({playerId}) granted a {prefab} at {launch}.");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[FirstBoat] A request could not be answered: {e.Message}");
            }
        }

        private static void Deny(long peer, string reason)
        {
            try
            {
                var pkg = new ZPackage();
                pkg.Write(WireVersion);
                pkg.Write(reason ?? string.Empty);

                ZRoutedRpc.instance.InvokeRoutedRPC(peer, RpcDeny, pkg);
            }
            catch { }
        }

        // ─────────────────────────────────────────────────────────────
        // NAMING
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// "<name>'s Pride", built to fit rather than trimmed after the fact. NjordShipName
        /// truncates silently at MaxLength, so a long name would otherwise arrive as
        /// "Sigurdr the Unlucky's Pr" - the suffix is the half worth keeping, so the name is
        /// the half that gives way.
        /// </summary>
        public static string BuildShipName(string playerName)
        {
            const string suffix = "'s Pride";

            string stem = (playerName ?? string.Empty).Trim();
            if (stem.Length == 0)
                stem = "Sailor";

            int room = NjordShipName.MaxLength - suffix.Length;
            if (room < 1)
                return suffix.TrimStart('\'');

            if (stem.Length > room)
                stem = stem.Substring(0, room).TrimEnd();

            return stem + suffix;
        }

        // ─────────────────────────────────────────────────────────────
        // LEDGER
        // ─────────────────────────────────────────────────────────────

        private static void LoadLedger()
        {
            if (_loaded)
                return;

            _loaded = true;

            try
            {
                if (!File.Exists(LedgerPath))
                    return;

                foreach (string line in File.ReadAllLines(LedgerPath))
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length < 3)
                        continue;

                    if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) || id == 0)
                        continue;

                    Granted[id] = parts[2];
                }

                NjordDebug.Info($"[FirstBoat] {Granted.Count} player(s) have already had their hull.");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[FirstBoat] Could not read {LedgerPath}: {e.Message}");
            }
        }

        /// <summary>
        /// Appended rather than rewritten. The whole file is one claim per line and it is
        /// only ever added to, so a half-written rewrite cannot lose somebody's claim and
        /// hand them a second boat.
        /// </summary>
        private static void SaveLedger(long playerId, string playerName, string prefab)
        {
            try
            {
                Directory.CreateDirectory(NjordBarrkbotExport.Folder);

                var sb = new StringBuilder();
                sb.Append(playerId.ToString(CultureInfo.InvariantCulture)).Append('\t');
                sb.Append(Clean(playerName)).Append('\t');
                sb.Append(NjordBarrkbotExport.CleanPrefab(prefab)).Append('\t');
                sb.Append(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)).Append('\n');

                File.AppendAllText(LedgerPath, sb.ToString());
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[FirstBoat] Could not write {LedgerPath}: {e.Message}");
            }
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "unknown";

            return s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
        }

        /// <summary>Admin escape hatch: give somebody their one boat back.</summary>
        public static bool Revoke(long playerId)
        {
            LoadLedger();

            if (!Granted.Remove(playerId))
                return false;

            try
            {
                var kept = new List<string>();

                if (File.Exists(LedgerPath))
                {
                    foreach (string line in File.ReadAllLines(LedgerPath))
                    {
                        string[] parts = line.Split('\t');
                        if (parts.Length > 0 &&
                            long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) &&
                            id == playerId)
                            continue;

                        kept.Add(line);
                    }
                }

                File.WriteAllLines(LedgerPath, kept.ToArray());
                return true;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[FirstBoat] Could not rewrite {LedgerPath}: {e.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// The last thing the Harbourmaster said, so an answer that arrives from the server a
    /// moment after a click still lands in the panel the player is looking at.
    /// </summary>
    public static class NjordShipwrightMessage
    {
        public static string Latest;
    }
}
