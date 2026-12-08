using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Where the Harbourmaster stands, and the business of getting her there.
    ///
    /// Server-side. A client never places her - it only sees the object that the server's
    /// ZDO produced - and the site is written to disk so a restart puts her back on the
    /// same beach rather than searching for a new one.
    ///
    /// Whether she already exists is answered by sweeping the world for her prefab rather
    /// than by remembering a ZDOID. The sweep is the same machinery the boat census uses,
    /// it is definitive, and it costs one pass at placement time - where a remembered id
    /// would be one more thing that can be true on disk and false in the world.
    /// </summary>
    public static class NjordHarbour
    {
        public const string LedgerFileName = "njord_harbour.tsv";

        /// <summary>How long after spawning to keep checking that she is not in the ground.</summary>
        private const float WatchdogSeconds = 30f;

        /// <summary>How far below her post she has to sink before the watchdog lifts her out.</summary>
        private const float SunkTolerance = 0.35f;

        public class HarbourRecord
        {
            public Vector3 Stand;
            public Vector3 Launch;
            public string PlacedBy = "auto";
            public DateTime PlacedAtUtc = DateTime.UtcNow;
        }

        private static readonly List<HarbourRecord> _harbours = new List<HarbourRecord>();

        private static bool _initialized;
        private static bool _placed;
        private static Vector3 _stand;
        private static Vector3 _launch;
        private static string _placedBy = "auto";
        private static DateTime _placedAtUtc;

        private static int _sweepIndex;

        public static IReadOnlyList<HarbourRecord> AllHarbours => _harbours;

        public static bool IsPlaced => _harbours.Count > 0 || _placed;
        public static Vector3 Stand => _harbours.Count > 0 ? _harbours[0].Stand : _stand;
        public static Vector3 Launch => _harbours.Count > 0 ? _harbours[0].Launch : _launch;

        public static HarbourRecord FindNearestHarbour(Vector3 position)
        {
            if (_harbours.Count == 0)
            {
                if (_placed)
                    return new HarbourRecord { Stand = _stand, Launch = _launch, PlacedBy = _placedBy, PlacedAtUtc = _placedAtUtc };
                return null;
            }

            HarbourRecord nearest = null;
            float minDist = float.MaxValue;
            for (int i = 0; i < _harbours.Count; i++)
            {
                float d = Vector3.Distance(_harbours[i].Stand, position);
                if (d < minDist)
                {
                    minDist = d;
                    nearest = _harbours[i];
                }
            }
            return nearest;
        }

        public static void RegisterKnownSite(Vector3 stand, Vector3 launch, string by)
        {
            RecordSite(stand, launch, by);
        }

        public static bool VendorEnabled =>
            NjordConfig.Vendor_Enable != null && NjordConfig.Vendor_Enable.Value;

        internal static string LedgerPath =>
            Path.Combine(NjordBarrkbotExport.Folder, LedgerFileName);

        // ─────────────────────────────────────────────────────────────
        // LIFECYCLE
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Started from the ZNet.Awake patch on every peer. The RPCs are registered on both
        /// sides; past the server check is the authority's half only - and the authority's
        /// half no longer includes putting her anywhere. See NjordRole for why.
        /// </summary>
        public static IEnumerator InitWhenReady()
        {
            if (_initialized)
                yield break;

            _initialized = true;

            float waited = 0f;
            while ((ZNet.instance == null || ZRoutedRpc.instance == null || ZoneSystem.instance == null) && waited < 60f)
            {
                waited += Time.deltaTime;
                yield return null;
            }

            if (ZNet.instance == null || ZRoutedRpc.instance == null)
            {
                NjordDebug.Warn("[Harbour] The network layer never came up; the shipyard is shut for this session.");
                _initialized = false;
                yield break;
            }

            NjordRole.Forget();

            // Both sides need these: the client to ask and be answered, the server to decide.
            NjordFirstBoat.RegisterRpc();
            RegisterRpc();
            // 2.2.0: on every peer, the server included (Wonderland's whitelist kicks for an unknown hash).
            NjordCapsize.RegisterRpc();
            NjordTames.RegisterRpc();

            // Siting runs wherever there is ground to measure - a client, or a player-host.
            // Started before the server check for that reason: on a dedicated world the only
            // machines that can ever do this are the ones that fall out here.
            if (NjordRole.CanMeasureGround)
                Plugin.Instance.StartCoroutine(NjordHarbourSiter.WatchForSpawn());

            if (!ZNet.instance.IsServer())
                yield break;

            LoadLedger();

            if (!VendorEnabled)
            {
                NjordDebug.Info("[Harbour] Vendor_Enable is off; the Harbourmaster stays ashore.");
                yield break;
            }

            // WHAT USED TO BE HERE, and why it could never work.
            //
            // A coroutine polled ZNetScene.IsAreaReady(worldSpawn) every five seconds and sited
            // her when it came back true. On a dedicated server it never comes back true - not
            // after an hour, and not with a player standing on the exact spot. IsAreaReady asks
            // whether every ZDO in that sector has a live instance in THIS process, and a
            // headless server instantiates almost nothing: locations there only ghost-generate.
            // The check was not slow or unlucky. It was asking the one machine in the session
            // that has no colliders to confirm it had colliders.
            //
            // Siting is now done by a machine with a body, and this side only decides. The work
            // is triggered by NjordHarbourSiter riding the StartTemple prefab, so it happens on
            // whoever actually loads the spawn - a joining client, or a player-host.
            NjordDebug.Log("[Harbour] Njord waits for a machine with the spawn loaded to site the "
                         + "Harbourmaster; a headless server has no ground to measure.");
        }

        public static void Shutdown()
        {
            _initialized = false;
            _placed      = false;
            _placedBy    = "auto";
            _stand       = Vector3.zero;
            _launch      = Vector3.zero;
            _harbours.Clear();
            _sweepIndex  = 0;
            _rpcRegistered = false;
            _claimHolder = 0;
            ClaimAnswered = false;
            ClaimGranted  = false;

            NjordShipyardCosts.Reset();
        }

        /// <summary>
        /// True when the heightmap under this point has no rebuild still queued. A surface
        /// that is about to move is the exact one that swallows a trader, because Trader.Start
        /// snaps her directly without forcing the heightmaps first and vanilla never snaps her
        /// again. See SNAPTOGROUND-AND-REMOTE-ZONE-LOADING-FACTS.md.
        /// </summary>
        internal static bool GroundIsSettled(Vector3 point)
        {
            try
            {
                Heightmap map = Heightmap.FindHeightmap(point);
                if (map == null)
                    return false;

                return !map.HaveQueuedRebuild();
            }
            catch
            {
                // Fail open: a missing heightmap API should not stop her being placed at all.
                return true;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // CLAIM RPCs
        //
        // The server decides (so nobody double-places her) and a machine with physics
        // executes. Modelled on Mists of Avalor's portal siting, which hit exactly this wall
        // on a dedicated world and solved it the same way.
        // ─────────────────────────────────────────────────────────────

        private const string RpcClaim = "Njord_HarbourClaim";
        private const string RpcGrant = "Njord_HarbourGrant";
        private const string RpcSited  = "Njord_HarbourSited";
        private const string RpcUnsite = "Njord_HarbourUnsite";

        private const int  ClaimWire        = 1;
        private const float ClaimTimeout    = 30f;

        private static bool  _rpcRegistered;
        private static long  _claimHolder;
        private static float _claimAt;

        /// <summary>Client-side answer state, polled by the siter.</summary>
        public static bool    ClaimAnswered { get; private set; }
        public static bool    ClaimGranted  { get; private set; }
        public static Vector3 ClaimStand    { get; private set; }
        public static string  ClaimReason   { get; private set; } = "";

        public static void RegisterRpc()
        {
            if (_rpcRegistered || ZRoutedRpc.instance == null)
                return;

            try
            {
                ZRoutedRpc.instance.Register(RpcClaim, new Action<long, ZPackage>(RPC_Claim));
                ZRoutedRpc.instance.Register(RpcGrant, new Action<long, ZPackage>(RPC_Grant));
                ZRoutedRpc.instance.Register(RpcSited,  new Action<long, ZPackage>(RPC_Sited));
                ZRoutedRpc.instance.Register(RpcUnsite, new Action<long, ZPackage>(RPC_Unsite));
                _rpcRegistered = true;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not register the harbour RPCs: {e.Message}");
            }
        }

        /// <summary>Ask the authority whether this machine may site her.</summary>
        public static void RequestClaim()
        {
            ClaimAnswered = false;
            ClaimGranted  = false;
            ClaimStand    = Vector3.zero;
            ClaimReason   = "";

            try
            {
                var pkg = new ZPackage();
                pkg.Write(ClaimWire);
                ZRoutedRpc.instance?.InvokeRoutedRPC(RpcClaim, pkg);
            }
            catch (Exception e)
            {
                ClaimAnswered = true;
                ClaimReason   = e.Message;
                NjordDebug.Warn($"[Harbour] Could not ask to site the Harbourmaster: {e.Message}");
            }
        }

        /// <summary>A player-host answers its own request inline; there is nobody to ask.</summary>
        public static bool TakeClaimLocally(out Vector3 recordedStand, out string why)
        {
            recordedStand = _placed ? _stand : Vector3.zero;
            return ServerDecide(ZDOMan.GetSessionID(), out why);
        }

        private static void RPC_Claim(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null)
                return;

            bool granted = ServerDecide(sender, out string why);

            try
            {
                var reply = new ZPackage();
                reply.Write(ClaimWire);
                reply.Write(granted);
                reply.Write(_placed ? _stand : Vector3.zero);
                reply.Write(why ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcGrant, reply);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not answer a siting request: {e.Message}");
            }

            NjordDebug.Info($"[Harbour] Siting request from {sender}: {(granted ? "GRANTED" : "denied")} ({why}).");
        }

        /// <summary>
        /// The authority's whole decision, in one place so the host and the RPC cannot drift.
        /// Existence is checked against the ZDO table rather than by looking for objects: on
        /// this machine there are hardly any objects, and "I cannot see her" would otherwise
        /// mean "build another one".
        /// </summary>
        private static bool ServerDecide(long sender, out string why)
        {
            if (!VendorEnabled)                      { why = "the vendor is disabled"; return false; }

            if (HarbourmasterExistsInWorld())        { why = "she is already in this world"; return false; }

            if (!_placed &&
                (NjordConfig.Vendor_AutoPlace == null || !NjordConfig.Vendor_AutoPlace.Value))
            {
                why = "Vendor_AutoPlace is off and no site is recorded";
                return false;
            }

            float now = Time.realtimeSinceStartup;
            if (_claimHolder != 0 && _claimHolder != sender && now - _claimAt < ClaimTimeout)
            {
                why = "another machine is siting her";
                return false;
            }

            _claimHolder = sender;
            _claimAt     = now;
            why          = _placed ? "granted, at the recorded site" : "granted, choose a site";
            return true;
        }

        private static void RPC_Grant(long sender, ZPackage pkg)
        {
            ClaimAnswered = true;

            try
            {
                if (pkg == null) return;
                pkg.ReadInt();
                ClaimGranted = pkg.ReadBool();
                ClaimStand   = pkg.ReadVector3();
                ClaimReason  = pkg.ReadString();
            }
            catch (Exception e)
            {
                ClaimGranted = false;
                ClaimReason  = e.Message;
            }
        }

        /// <summary>Tell the authority where she ended up, so the ledger records it.</summary>
        public static void ReportSited(Vector3 stand, Vector3 launch, string by)
        {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
                RecordSite(stand, launch, by);
                _claimHolder = 0;
                return;
            }

            try
            {
                var pkg = new ZPackage();
                pkg.Write(ClaimWire);
                pkg.Write(stand);
                pkg.Write(launch);
                pkg.Write(by ?? "admin");
                ZRoutedRpc.instance?.InvokeRoutedRPC(RpcSited, pkg);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Sited her but could not tell the server: {e.Message}");
            }
        }

        private static void RPC_Sited(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || pkg == null)
                return;

            try
            {
                pkg.ReadInt();
                Vector3 stand  = pkg.ReadVector3();
                Vector3 launch = pkg.ReadVector3();
                string  by     = pkg.ReadString();

                // A machine that was never granted the claim does not get to move her, unless
                // it is an admin - which is what the console commands are.
                // Only a POSITIVE "not an admin" refuses. An unresolvable sender is accepted
                // with a note: undoing a placement a real admin just made - she appears, then
                // vanishes - is a worse outcome than a stray NPC on a private server, and far
                // harder to diagnose from the outside.
                NjordRole.AdminVerdict verdict = NjordRole.SenderAdminVerdict(sender);

                if (sender != _claimHolder && verdict == NjordRole.AdminVerdict.Unknown)
                    NjordDebug.Warn($"[Harbour] Could not tell whether {sender} is an admin; "
                                  + "accepting the siting report rather than undoing it.");

                if (sender != _claimHolder && verdict == NjordRole.AdminVerdict.NotAdmin)
                {
                    // Refusing the ledger write is not enough on its own: the machine that
                    // reported has ALREADY instantiated her, so the object exists whatever this
                    // side decides. Tell it to take her back down, or the world keeps a
                    // Harbourmaster the authority never agreed to and does not know about.
                    NjordDebug.Warn($"[Harbour] Refused an unclaimed siting report from {sender}; "
                                  + "asking that machine to remove her again.");
                    try
                    {
                        ZRoutedRpc.instance?.InvokeRoutedRPC(sender, RpcUnsite, new ZPackage());
                    }
                    catch (Exception e)
                    {
                        NjordDebug.Warn($"[Harbour] Could not ask {sender} to undo it: {e.Message}");
                    }
                    return;
                }

                RecordSite(stand, launch, by);
                _claimHolder = 0;
                NjordDebug.Log($"[Harbour] The Harbourmaster takes her post at {stand} (sited by {by}).");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not record where she was sited: {e.Message}");
            }
        }

        /// <summary>The authority refused what this machine placed; undo it.</summary>
        private static void RPC_Unsite(long sender, ZPackage pkg)
        {
            int removed = RemoveExisting();
            _placed = false;
            NjordDebug.Log($"[Harbour] The server refused this placement, so she has been removed "
                         + $"again ({removed}). You are probably not an admin on this server.");
        }

        private static void RecordSite(Vector3 stand, Vector3 launch, string by)
        {
            _stand       = stand;
            _launch      = launch;
            _placed      = true;
            _placedBy    = string.IsNullOrEmpty(by) ? "admin" : by;
            _placedAtUtc = DateTime.UtcNow;

            // Update existing if near this stand (e.g. within 10m), otherwise add
            HarbourRecord existing = null;
            for (int i = 0; i < _harbours.Count; i++)
            {
                if (Vector3.Distance(_harbours[i].Stand, stand) < 10f)
                {
                    existing = _harbours[i];
                    break;
                }
            }

            if (existing != null)
            {
                existing.Stand = stand;
                existing.Launch = launch;
                existing.PlacedBy = _placedBy;
                existing.PlacedAtUtc = _placedAtUtc;
            }
            else
            {
                _harbours.Add(new HarbourRecord
                {
                    Stand = stand,
                    Launch = launch,
                    PlacedBy = _placedBy,
                    PlacedAtUtc = _placedAtUtc
                });
            }

            SaveLedger();
        }

        /// <summary>
        /// Authority-side existence check, by ZDO rather than by sight. Synchronous because
        /// the claim has to be answered in one call; the iterative sweep is kept for the
        /// startup path where a stall would be worse than a wait.
        /// </summary>
        private static bool HarbourmasterExistsInWorld()
        {
            try
            {
                if (ZDOMan.instance == null)
                    return false;

                var found = new List<ZDO>();
                int index = 0;
                int guard = 0;

                while (!ZDOMan.instance.GetAllZDOsWithPrefabIterative(NjordHarbourPrefab.PrefabName, found, ref index))
                {
                    if (++guard > 100000)
                    {
                        NjordDebug.Warn("[Harbour] Existence sweep did not terminate; assuming she is absent.");
                        break;
                    }
                }

                return found.Count > 0;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Existence sweep failed: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// Put her here, on this machine, and tell the authority. Physical work only - the
        /// decision to do it has already been made by whoever called this.
        /// </summary>
        public static void SiteHere(Vector3 stand, string by)
        {
            if (NjordHarbourSite.FloorAt(stand, null, out float floor))
                stand.y = floor;

            Vector3 launch = NjordHarbourSite.LaunchPointNear(stand);
            _stand  = stand;
            _launch = launch;

            // Only remove existing Harbourmaster within 3m so we don't stack duplicates at the same spot,
            // while preserving Harbourmasters at other ports.
            RemoveExisting(stand, 3f);
            Spawn(stand, launch);
            ReportSited(stand, launch, by);
        }

        // ─────────────────────────────────────────────────────────────
        // SWEEP
        // ─────────────────────────────────────────────────────────────

        private static IEnumerator SweepForHarbourmaster(Action<bool> result)
        {
            var found = new List<ZDO>();
            _sweepIndex = 0;

            bool done = false;
            int guard = 0;

            while (!done)
            {
                try
                {
                    done = ZDOMan.instance == null ||
                           ZDOMan.instance.GetAllZDOsWithPrefabIterative(NjordHarbourPrefab.PrefabName, found, ref _sweepIndex);
                }
                catch (Exception e)
                {
                    NjordDebug.Warn($"[Harbour] Sweep failed: {e.Message}");
                    done = true;
                }

                if (++guard > 100000)
                {
                    NjordDebug.Warn("[Harbour] Sweep did not terminate; abandoning it.");
                    break;
                }

                if (!done)
                    yield return null;
            }

            result?.Invoke(found.Count > 0);
        }

        // ─────────────────────────────────────────────────────────────
        // SPAWN
        // ─────────────────────────────────────────────────────────────

        private static void Spawn(Vector3 at, Vector3 launch)
        {
            try
            {
                GameObject prefab = ZNetScene.instance != null
                    ? ZNetScene.instance.GetPrefab(NjordHarbourPrefab.PrefabHash)
                    : null;

                if (prefab == null)
                {
                    NjordDebug.Warn("[Harbour] The Harbourmaster prefab is not registered; she cannot be placed.");
                    return;
                }

                // Facing the water, so she is not talking to a cliff.
                Vector3 seaward = launch - at;
                seaward.y = 0f;

                Quaternion rot = seaward.sqrMagnitude > 0.01f
                    ? Quaternion.LookRotation(seaward.normalized)
                    : Quaternion.identity;

                GameObject go = UnityEngine.Object.Instantiate(prefab, at, rot);

                NjordDebug.Log($"[Harbour] The Harbourmaster takes her post at {at}.");

                Plugin.Instance.StartCoroutine(Watchdog(go, at));
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not place the Harbourmaster: {e.Message}");
            }
        }

        /// <summary>
        /// She is snapped once when she is posted, and then the ground gets a vote for half a
        /// minute. A zone finishing around her can raise the terrain she was measured against,
        /// and another mod may still put a SnapToGround pass through her; either way the
        /// symptom is the same and so is the cure.
        ///
        /// Nothing here predicts a bad placement - it corrects one after the fact, which is
        /// the only thing that can also fix a position already written into her ZDO.
        ///
        /// It measures at her post rather than at her feet, because if something has dropped
        /// her through the dock she was posted on then the floor under where she is now is
        /// the seabed, which is the answer that put her there. And it only ever lifts her: a
        /// watchdog that could push her down is one that drops her off a dock the first time
        /// a collider is slow to stream in.
        /// </summary>
        private static IEnumerator Watchdog(GameObject go, Vector3 intended)
        {
            float elapsed = 0f;

            while (elapsed < WatchdogSeconds)
            {
                yield return new WaitForSeconds(2f);
                elapsed += 2f;

                if (go == null)
                    yield break;

                try
                {
                    if (!NjordHarbourSite.FloorAt(intended, go.transform, out float floor))
                        continue;

                    float below = floor - go.transform.position.y;
                    if (below < SunkTolerance)
                        continue;

                    ZNetView nview = go.GetComponent<ZNetView>();
                    if (nview == null || !nview.IsValid())
                        continue;

                    // Only the owner's write persists, and she is ours to claim - nobody is
                    // sailing her, so there is no authority to take away from anyone.
                    if (!nview.IsOwner())
                        nview.ClaimOwnership();

                    var corrected = new Vector3(intended.x, floor, intended.z);

                    go.transform.position = corrected;
                    nview.GetZDO()?.SetPosition(corrected);

                    NjordDebug.Info($"[Harbour] The Harbourmaster was {below:0.00}m below her post; put her back on it.");
                }
                catch (Exception e)
                {
                    NjordDebug.Warn($"[Harbour] Watchdog gave up: {e.Message}");
                    yield break;
                }
            }
        }

        // ─────────────────────────────────────────────────────────────
        // ADMIN
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// An admin putting her somewhere by hand. Kept as the one entry point so the console
        /// commands and the automatic siter cannot diverge, and deliberately identical to the
        /// automatic path: an admin standing at the spot has already answered the two questions
        /// the search exists to answer, so only the physical work is left.
        ///
        /// This runs on the ADMIN'S machine, not the server's, because it raycasts. On a
        /// dedicated server the same call would measure nothing and bury her.
        /// </summary>
        public static void PlaceAt(Vector3 stand, string by) => SiteHere(stand, by);

        /// <summary>
        /// Destroys live Harbourmasters. If near is specified, only destroys within radius of that point.
        /// </summary>
        public static int RemoveExisting(Vector3? near = null, float radius = 25f)
        {
            int removed = 0;

            try
            {
                foreach (Trader trader in UnityEngine.Object.FindObjectsByType<Trader>(FindObjectsSortMode.None))
                {
                    if (!NjordHarbourPrefab.IsHarbourmaster(trader))
                        continue;

                    if (near.HasValue && Vector3.Distance(trader.transform.position, near.Value) > radius)
                        continue;

                    ZNetView nview = trader.GetComponent<ZNetView>();
                    if (nview != null && nview.IsValid())
                    {
                        if (!nview.IsOwner())
                            nview.ClaimOwnership();

                        ZNetScene.instance?.Destroy(trader.gameObject);
                    }
                    else
                    {
                        UnityEngine.Object.Destroy(trader.gameObject);
                    }

                    removed++;
                }
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not remove the Harbourmaster: {e.Message}");
            }

            return removed;
        }

        public static void Forget()
        {
            _placed = false;
            _stand  = Vector3.zero;
            _launch = Vector3.zero;
            _harbours.Clear();

            try
            {
                if (File.Exists(LedgerPath))
                    File.Delete(LedgerPath);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not clear {LedgerPath}: {e.Message}");
            }
        }

        public static void ForgetNear(Vector3 near, float radius = 25f)
        {
            _harbours.RemoveAll(h => Vector3.Distance(h.Stand, near) <= radius);
            if (_harbours.Count == 0)
            {
                Forget();
            }
            else
            {
                _stand = _harbours[0].Stand;
                _launch = _harbours[0].Launch;
                _placedBy = _harbours[0].PlacedBy;
                _placedAtUtc = _harbours[0].PlacedAtUtc;
                SaveLedger();
            }
        }

        // ─────────────────────────────────────────────────────────────
        // LEDGER
        // ─────────────────────────────────────────────────────────────

        private static void LoadLedger()
        {
            try
            {
                if (!File.Exists(LedgerPath))
                    return;

                _harbours.Clear();

                Vector3 legacyStand = Vector3.zero;
                Vector3 legacyLaunch = Vector3.zero;
                bool legacyFound = false;
                string legacyBy = "auto";
                DateTime legacyAt = DateTime.UtcNow;

                foreach (string line in File.ReadAllLines(LedgerPath))
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length < 2)
                        continue;

                    string key = parts[0].Trim().ToLowerInvariant();
                    switch (key)
                    {
                        case "harbour":
                            if (parts.Length >= 7 &&
                                TryVector(new string[] { "", parts[1], parts[2], parts[3] }, out Vector3 hStand) &&
                                TryVector(new string[] { "", parts[4], parts[5], parts[6] }, out Vector3 hLaunch))
                            {
                                string hBy = parts.Length > 7 ? parts[7] : "auto";
                                DateTime hAt = DateTime.UtcNow;
                                if (parts.Length > 8)
                                    DateTime.TryParse(parts[8], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out hAt);

                                _harbours.Add(new HarbourRecord
                                {
                                    Stand = hStand,
                                    Launch = hLaunch,
                                    PlacedBy = hBy,
                                    PlacedAtUtc = hAt
                                });
                            }
                            break;

                        case "stand":
                            if (TryVector(parts, out Vector3 stand))
                            {
                                legacyStand = stand;
                                legacyFound = true;
                            }
                            break;
                        case "launch":
                            if (TryVector(parts, out Vector3 launch)) legacyLaunch = launch;
                            break;
                        case "placedby":
                            legacyBy = parts[1];
                            break;
                        case "placedat":
                            DateTime.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out legacyAt);
                            break;
                    }
                }

                // If file had legacy lines and no "harbour" lines were present, convert legacy into harbour
                if (_harbours.Count == 0 && legacyFound)
                {
                    _harbours.Add(new HarbourRecord
                    {
                        Stand = legacyStand,
                        Launch = legacyLaunch,
                        PlacedBy = legacyBy,
                        PlacedAtUtc = legacyAt
                    });
                }

                if (_harbours.Count > 0)
                {
                    _stand = _harbours[0].Stand;
                    _launch = _harbours[0].Launch;
                    _placedBy = _harbours[0].PlacedBy;
                    _placedAtUtc = _harbours[0].PlacedAtUtc;
                    _placed = true;
                    NjordDebug.Info($"[Harbour] {_harbours.Count} harbour site(s) read from {LedgerFileName}. Primary at {_stand}.");
                }
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not read {LedgerPath}: {e.Message}");
            }
        }

        private static bool TryVector(string[] parts, out Vector3 v)
        {
            v = Vector3.zero;

            if (parts.Length < 4)
                return false;

            if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
                !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                return false;

            v = new Vector3(x, y, z);
            return true;
        }

        private static void SaveLedger()
        {
            try
            {
                Directory.CreateDirectory(NjordBarrkbotExport.Folder);

                var sb = new StringBuilder();
                sb.Append("stand\t").Append(F(_stand.x)).Append('\t').Append(F(_stand.y)).Append('\t').Append(F(_stand.z)).Append('\n');
                sb.Append("launch\t").Append(F(_launch.x)).Append('\t').Append(F(_launch.y)).Append('\t').Append(F(_launch.z)).Append('\n');
                sb.Append("placedby\t").Append(_placedBy).Append('\n');
                sb.Append("placedat\t").Append(_placedAtUtc.ToString("o", CultureInfo.InvariantCulture)).Append('\n');

                foreach (HarbourRecord h in _harbours)
                {
                    sb.Append("harbour\t")
                      .Append(F(h.Stand.x)).Append('\t').Append(F(h.Stand.y)).Append('\t').Append(F(h.Stand.z)).Append('\t')
                      .Append(F(h.Launch.x)).Append('\t').Append(F(h.Launch.y)).Append('\t').Append(F(h.Launch.z)).Append('\t')
                      .Append(h.PlacedBy ?? "auto").Append('\t')
                      .Append(h.PlacedAtUtc.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
                }

                File.WriteAllText(LedgerPath, sb.ToString());
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Harbour] Could not write {LedgerPath}: {e.Message}");
            }
        }

        private static string F(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
