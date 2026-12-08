// NjordAutoTest, two parties: a dedicated server and one real client (tools/njord-autotest/run-mp.sh).
//
// Two clients on one Steam account would present the same Steam id to the server, so the SERVER plays the second party:
// it takes the Knarr's ZDO (as another player standing by her would), settles deals as her owner, buys against the client
// for the last item, restocks her, and is stopped and restarted between the client's two sessions.
//
// Ownership: only the server assigns ZDO owners (ZDOMan.Update -> ReleaseZDOS, server only), and it leaves a ZDO with an
// owner whose active area holds it (IsInPeerActiveArea). The server's own area is centred on ZNet's reference position,
// so the server sets that to the ship and then takes her: she stays the server's while the client stands on her deck.
//
// Session 1: build, stock, price; a deal settled by our own client; an owed row; the server takes her; the row survives
// the change of owner and is collected once from the new owner; a deal and a trade-goods sale settled by the server;
// two buyers for the last item; then a deal sent and the client killed before the answer can be read.
// The runner stops the server (SIGINT saves the world) and starts it again.
// Session 2: the dropped deal waits as an owed row after the restart, its nonce is still refused, and it is collected once.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Njord.Core;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        static string MpRole => Environment.GetEnvironmentVariable("NJ_MP_ROLE") ?? "";
        static string MpTarget => Environment.GetEnvironmentVariable("NJ_MP_TARGET");
        static int MpSession => int.TryParse(Environment.GetEnvironmentVariable("NJ_MP_SESSION"), out int s) ? s : 1;
        static string MpStateFile => Path.Combine(Environment.GetEnvironmentVariable("NJ_MP_STATE") ?? Out, "mp-state.txt");

        const long RivalBuyer = 424242L;   // the server's buyer id in the race: nobody's player id

        // ------------------------------------------------------------------------------------------ server role

        static void SeedPostfix(ref string __result) => __result = WorldSeed;   // the single-player run's proven sea and shore

        /// <summary>The dedicated server's Game.FixedUpdate pins ZNet's reference position at (1e6, 0, 1e6) every physics
        /// step (server build only; the client's Game has no such line), so a server never builds objects or keeps
        /// owners by area. While the test holds a ship, the reference is put back on her after that line.</summary>
        static Vector3? holdAt;
        static void HoldRefPostfix() { if (holdAt.HasValue && ZNet.instance != null) ZNet.instance.SetReferencePosition(holdAt.Value); }

        /// <summary>Diagnostics (gate run 2026-11-22: a server-held Knarr sank once in two runs): the held ship's height,
        /// velocity, owner and the zone under her, every 2 s, in the server's driver.log.</summary>
        static IEnumerator WatchHeld()
        {
            while (!finished)
            {
                yield return Sec(2f);
                if (!holdAt.HasValue) continue;
                Ship s = NearestKnarr(holdAt.Value, 60f);
                if (s == null) { Log($"watch: no Knarr instance near {V(holdAt.Value)}; area loaded {ZoneSystem.instance?.IsActiveAreaLoaded()}"); continue; }
                ZDO z = s.GetComponent<ZNetView>().GetZDO();
                float water = Floating.GetLiquidLevel(s.transform.position);
                Log($"watch: y {s.transform.position.y:0.00} water {water:0.00} vel {s.m_body.linearVelocity.magnitude:0.00} kinematic {s.m_body.isKinematic} owner {(z.GetOwner() == ZDOMan.GetSessionID() ? "server" : z.GetOwner().ToString())} area loaded {ZoneSystem.instance.IsActiveAreaLoaded()}");
            }
        }

        IEnumerator MpServerMain()
        {
            phase = "server";
            Log("server role: waiting for the world");
            yield return WaitFor(() => ZNet.instance != null && ZRoutedRpc.instance != null && ZNet.instance.IsServer() && ZDOMan.instance != null, 900f);
            if (!waitOk) { Result("FAIL", "server up", "no ZNet within 900 s"); yield break; }
            ZRoutedRpc.instance.Register<string>("NjMP_Cmd", (sender, cmd) => StartCoroutineStatic(ServerDo(sender, cmd)));
            Result("PASS", "server up", $"listening for NjMP_Cmd; session {ZDOMan.GetSessionID()}");
            StartCoroutineStatic(WatchHeld());
            // Windows (run-mp.ps1, 2026-12-07): a hidden Windows server cannot be sent Ctrl+C, so the runner cannot stop it with
            // a save the way run-mp.sh's SIGINT does. It drops stop-request.txt in this run's out folder instead: the server saves
            // the world the way ZNet.Shutdown does (Save(sync: true), decompile 1.0.32 ZNet.cs:649-655), says so in
            // stop-saved.txt, and quits. The runner waits for that file before it kills anything.
            string stopReq = Path.Combine(Out, "stop-request.txt"), stopSaved = Path.Combine(Out, "stop-saved.txt");
            while (!finished)
            {
                yield return Sec(1f);
                if (!File.Exists(stopReq)) continue;
                try { File.Delete(stopReq); } catch { }
                string how;
                try { ZNet.instance.Save(true); how = "saved (ZNet.Save sync)"; }
                catch (Exception e) { how = "save threw: " + e.Message; }
                Log("server: stop requested; " + how);
                try { File.WriteAllText(stopSaved, how + "\n"); } catch { }
                yield return Sec(2f);
                Application.Quit();
                yield break;
            }
        }

        static void StartCoroutineStatic(IEnumerator e) => Self.StartCoroutine(Flat(e, "server command"));

        static Ship NearestKnarr(Vector3 at, float within)
        {
            Ship best = null; float bd = within;
            foreach (Ship s in UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None))
            {
                if (!NjordKnarr.IsKnarr(s)) continue;
                float d = Vector3.Distance(s.transform.position, at);
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        static string Owed(Ship s)
        {
            ZDO z = s.GetComponent<ZNetView>().GetZDO();
            var rows = NjordKnarrShop.DecodeOwed(z.GetString(NjordKnarrShop.KeyOwed, ""));
            return string.Join(",", rows.GroupBy(r => r.Buyer).Select(g => $"{g.Key}:{g.Count()}"));
        }

        static string HoldLine(Ship s)
        {
            Inventory h = HoldOf(s);
            return $"bronze {CountPrefab(h, "Bronze")}, coins {CountPrefab(h, "Coins")}, crates {CountPrefab(h, NjordTrade.GoodsPrefabName)}";
        }

        /// <summary>The server's harbour ledger as "n=2 [x y z; x y z]", parsed by the client (HasSite, SiteCount).</summary>
        static string HarbourSites()
        {
            var all = NjordHarbour.AllHarbours;
            return $"n={all.Count} [" + string.Join("; ", System.Linq.Enumerable.Select(all, h => string.Format(IC, "{0:0.0} {1:0.0} {2:0.0}", h.Stand.x, h.Stand.y, h.Stand.z))) + "]";
        }

        static IEnumerator ServerDo(long sender, string cmd)
        {
            Log($"server: command from {sender}: {cmd}");
            string[] a = cmd.Split(' ');
            var at = a.Length >= 4 ? new Vector3(float.Parse(a[1], IC), float.Parse(a[2], IC), float.Parse(a[3], IC)) : Vector3.zero;
            string reply;
            if (a[0] == "who")
            {
                // Njord's own verdict on this sender, from the server's adminlist (what its admin-only commands rely on).
                reply = "who: " + NjordRole.SenderAdminVerdict(sender);
            }
            else if (a[0] == "seed")
            {
                // seed Ax Ay Az Bx By Bz: the server's harbour ledger holds exactly those two sites. A dedicated server cannot
                // measure ground, so this writes the records a client's siting report would; no Harbourmaster is built.
                var b = new Vector3(float.Parse(a[4], IC), float.Parse(a[5], IC), float.Parse(a[6], IC));
                NjordHarbour.Forget();
                var ledger = (System.Collections.Generic.List<NjordHarbour.HarbourRecord>)NjordHarbour.AllHarbours;
                ledger.Add(new NjordHarbour.HarbourRecord { Stand = at, Launch = at + Vector3.forward * 10f, PlacedBy = "autotest" });
                ledger.Add(new NjordHarbour.HarbourRecord { Stand = b, Launch = b + Vector3.forward * 10f, PlacedBy = "autotest" });
                NjordHarbour.SaveLedger();
                reply = "seeded: " + HarbourSites();
            }
            else if (a[0] == "sites")
            {
                reply = "sites: " + HarbourSites();
            }
            else if (a[0] == "take")
            {
                // Centre the server's active area on her, wait for the server's own instance, then take her.
                holdAt = at;
                ZNet.instance.SetReferencePosition(at);
                Ship ship = null;
                ZDO want = a.Length >= 6 ? ZDOMan.instance.GetZDO(new ZDOID(long.Parse(a[4], IC), uint.Parse(a[5], IC))) : null;
                for (int i = 0; i < 120 && ship == null; i++)
                {
                    yield return Sec(0.25f);
                    ZNetView v = want != null ? ZNetScene.instance.FindInstance(want) : null;
                    ship = v != null ? v.GetComponent<Ship>() : NearestKnarr(at, 30f);
                    if (i % 20 == 0)
                        Log($"server: take wait {i / 4} s: ref {V(ZNet.instance.GetReferencePosition())}, area loaded {ZoneSystem.instance.IsActiveAreaLoaded()}, " +
                            $"zdo {(want != null ? $"at {V(want.GetPosition())} created {want.Created} prefab {want.GetPrefab()} owner {want.GetOwner()}" : "not found by id")}, " +
                            $"instance {(v != null ? v.name + " knarr " + NjordKnarr.IsKnarr(v.GetComponent<Ship>()) : "none")}, ships {UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None).Length}");
                }
                if (ship == null) { reply = "take: no Knarr instance on the server near " + V(at); }
                else
                {
                    // Ready to hold her. The owner hands a ZDO over (vanilla's Container.RPC_RequestOpen does it the same
                    // way): a server that sets the owner of a ZDO the client is still writing loses to the client's next update.
                    reply = $"ready: server instance {ship.name}, server {ZDOMan.GetSessionID()}";
                }
            }
            else
            {
                holdAt = at;
                ZNet.instance.SetReferencePosition(at);
                Ship ship = NearestKnarr(at, 30f);
                for (int i = 0; i < 120 && ship == null; i++) { yield return Sec(0.25f); ship = NearestKnarr(at, 30f); }
                if (ship == null) reply = $"{a[0]}: no Knarr on the server near {V(at)}";
                else if (a[0] == "stock")
                {
                    HoldOf(ship).AddItem(ObjectDB.instance.GetItemPrefab(a[4]), int.Parse(a[5], IC));
                    yield return Sec(0.5f);
                    reply = "stocked: " + HoldLine(ship);
                }
                else if (a[0] == "race")
                {
                    // The server's own buyer for the last bronze, sent the moment the client's request arrives.
                    long nonce = NjordKnarrClient.NewNonce();
                    NjordKnarrNet.Of(ship).RequestDeal(new NjordKnarrShop.Deal { Nonce = nonce, Buyer = RivalBuyer, Prefab = "Bronze", Quality = 1, Count = 1, UnitPriceSeen = 25, CoinsHave = 1000 });
                    yield return Sec(1.5f);
                    var last = NjordKnarrClient.LastAnswer;
                    bool mine = last.nonce == nonce;
                    reply = $"race: {(mine ? (last.answer.Ok ? "ok" : last.answer.Reason) : "no answer")}; {HoldLine(ship)}";
                }
                else if (a[0] == "report")
                    reply = $"report: owner {ship.GetComponent<ZNetView>().GetZDO().GetOwner()} server {ZDOMan.GetSessionID()}; owed {Owed(ship)}; {HoldLine(ship)}; moored {NjordKnarrShop.IsMoored(ship)}";
                else reply = "unknown command " + a[0];
            }
            Log("server: " + reply);
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, "NjMP_Reply", reply);
        }

        // ------------------------------------------------------------------------------------------ client role

        static string mpReply;

        static IEnumerator Ask(string cmd, float timeout = 50f)
        {
            mpReply = null;
            ZRoutedRpc.instance.InvokeRoutedRPC("NjMP_Cmd", cmd);
            yield return WaitFor(() => mpReply != null, timeout);
            if (mpReply == null) mpReply = "(no reply in " + timeout + " s)";
            Log($"asked '{cmd}': {mpReply}");
        }

        static string At(Ship s) => string.Format(IC, "{0} {1} {2}", s.transform.position.x, s.transform.position.y, s.transform.position.z);

        static string Id(Ship s) { ZDOID id = s.GetComponent<ZNetView>().GetZDO().m_uid; return string.Format(IC, "{0} {1}", id.UserID, id.ID); }

        static long ServerUid => ZNet.instance.GetServerPeer()?.m_uid ?? 0L;

        IEnumerator MpJoin()
        {
            var profile = EnsureCharacter();
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);
            string target = MpTarget;
            int c = target.LastIndexOf(':');
            string pw = Environment.GetEnvironmentVariable("NJ_MP_PASSWORD") ?? "";
            typeof(FejdStartup).GetProperty("ServerPassword", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .GetSetMethod(true).Invoke(null, new object[] { pw });
            ZNet.m_onlineBackend = OnlineBackendType.Steamworks;
            ZNet.SetServer(false, false, false, "", pw, null);
            ZNet.SetServerHost(target.Substring(0, c), int.Parse(target.Substring(c + 1), IC), OnlineBackendType.Steamworks);
            FejdStartup.instance.LoadMainScene();
            float t0 = Time.realtimeSinceStartup;
            yield return WaitFor(() => Player.m_localPlayer != null && ZoneSystem.instance != null && ZoneSystem.instance.IsActiveAreaLoaded() && !Player.m_localPlayer.IsTeleporting(), 600f);
            if (!waitOk) { Result("FAIL", "join", $"not in the server's world within 600 s (status {ZNet.GetConnectionStatus()})"); yield break; }
            Result("PASS", "join", $"in {target}'s world after {Time.realtimeSinceStartup - t0:0} s, session {MpSession}, player {Player.m_localPlayer.GetPlayerID()}");
            ZRoutedRpc.instance.Register<string>("NjMP_Reply", (sender, r) => mpReply = r);
            yield return Sec(6f);
            Player.m_localPlayer.SetGodMode(true);
            inWorld = true;
        }

        IEnumerator MpClientMain()
        {
            yield return RunPhase("J", "join the dedicated server", MpJoin);
            if (!inWorld) yield break;
            if (MpSession == 1) yield return RunPhase("N", "two parties: owner change, server-settled deals and sale, the last item, a dropped buyer", MpSession1);
            else
            {
                yield return RunPhase("P", "after the server restart: the dropped buyer's deal waits and is collected once", MpSession2);
                // 2.2.0: the real test of the tame ownership hold - a tame THIS client owns, moved by the server (MultiplayerTames.cs).
                yield return RunPhase("Q", "two parties (2.2.0): a client-owned tame moved aboard and ashore by the server's ownership hold", MpTames);
            }
        }

        static IEnumerator WaitMoored(Ship s)
        {
            for (int i = 0; i < 40 && !NjordKnarrShop.IsMoored(s); i++) yield return Sec(0.25f);
        }

        static NjordKnarrShop.Deal BuyBronze(long me, int count, int have, long nonce = 0) =>
            new NjordKnarrShop.Deal { Nonce = nonce != 0 ? nonce : NjordKnarrClient.NewNonce(), Buyer = me, Prefab = "Bronze", Quality = 1, Count = count, UnitPriceSeen = 25, CoinsHave = have };

        static IEnumerator WatchShip(Ship k)
        {
            ZDO z = k.GetComponent<ZNetView>().GetZDO();
            while (!finished && k != null)
            {
                long o = z.GetOwner();
                Log($"watch: y {k.transform.position.y:0.00} vel {k.m_body.linearVelocity.magnitude:0.00} owner {(o == ZDOMan.GetSessionID() ? "us" : o == ServerUid ? "server" : o.ToString())} player at {V(Player.m_localPlayer.transform.position)}");
                yield return Sec(2f);
            }
        }

        static int SiteCount(string reply)
        {
            var m = System.Text.RegularExpressions.Regex.Match(reply ?? "", @"n=(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }

        static bool HasSite(string reply, Vector3 at)
        {
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(reply ?? "", @"(-?\d+\.\d) (-?\d+\.\d) (-?\d+\.\d)"))
            {
                var s = new Vector3(float.Parse(m.Groups[1].Value, IC), float.Parse(m.Groups[2].Value, IC), float.Parse(m.Groups[3].Value, IC));
                if (Vector3.Distance(s, at) < 1.5f) return true;   // the server prints to 0.1
            }
            return false;
        }

        /// <summary>njord.harbour.forget typed by an admin CLIENT on a dedicated server (README audit, 2026-11-22). With no arguments
        /// the bare command used to reach the server, which has no player and fell through to forgetting EVERY site; the client now
        /// sends where it stands. The command is run through the real console, so the client's routing, the server's admin check
        /// and the server's ledger are all in play. Needs this client in the server's adminlist (run-mp.sh writes it); otherwise
        /// the check cannot run and says so (WARN: NOT ASSESSED), it is never a pass.</summary>
        IEnumerator MpHarbourForget()
        {
            Player p = Player.m_localPlayer;
            yield return Ask("who");
            if (mpReply != "who: Admin")
            {
                Result("WARN", "harbour forget: NOT ASSESSED", $"the server does not see this client as an admin ({mpReply}); its adminlist.txt has no id for the account this client signs in with");
                yield break;
            }
            Result("PASS", "the client is an admin on the server", mpReply);

            Vector3 here = p.transform.position;
            Vector3 siteA = here + new Vector3(12f, 0f, 0f);    // inside a 20 m range, outside a 5 m one
            Vector3 siteB = here + new Vector3(0f, 0f, 400f);   // far outside both
            string Seed() => string.Format(IC, "seed {0:0.0} {1:0.0} {2:0.0} {3:0.0} {4:0.0} {5:0.0}", siteA.x, siteA.y, siteA.z, siteB.x, siteB.y, siteB.z);

            // 1. A bare command names nothing, so it forgets nothing (it used to wipe the server's ledger).
            yield return Ask(Seed());
            Check(SiteCount(mpReply) == 2 && HasSite(mpReply, siteA) && HasSite(mpReply, siteB), "two harbour sites seeded on the server", mpReply);
            Cmd("njord.harbour.forget");
            yield return Sec(2f);
            yield return Ask("sites");
            Check(SiteCount(mpReply) == 2 && HasSite(mpReply, siteA) && HasSite(mpReply, siteB), "a bare forget forgets nothing", $"server ledger {mpReply}");

            // 2. A range alone is measured from the player, and is honoured on both sides of the limit: 12 m away is out of a
            // 5 m range and inside a 20 m one; the site 400 m away is in neither.
            Cmd("njord.harbour.forget 5");
            yield return Sec(2f);
            yield return Ask("sites");
            bool aKept5 = HasSite(mpReply, siteA), bKept5 = HasSite(mpReply, siteB);
            Check(aKept5 && bKept5, "forget 5 leaves a site 12 m away", $"near site {(aKept5 ? "kept" : "FORGOTTEN")}, far site {(bKept5 ? "kept" : "FORGOTTEN")}; server ledger {mpReply}");
            Cmd("njord.harbour.forget 20");
            yield return Sec(2f);
            yield return Ask("sites");
            bool aGone = !HasSite(mpReply, siteA), bKept = HasSite(mpReply, siteB);
            Check(aGone && bKept, "forget <range> forgets only the sites within it",
                $"site 12 m away {(aGone ? "forgotten" : "STILL THERE")}, site 400 m away {(bKept ? "kept" : "WIPED")}; server ledger {mpReply}");

            // 2. At coordinates: only that site.
            yield return Ask(Seed());
            Cmd(string.Format(IC, "njord.harbour.forget {0:0.0} {1:0.0} {2:0.0}", siteA.x, siteA.y, siteA.z));
            yield return Sec(2f);
            yield return Ask("sites");
            aGone = !HasSite(mpReply, siteA); bKept = HasSite(mpReply, siteB);
            Check(aGone && bKept, "forget at coordinates forgets only that site",
                $"named site {(aGone ? "forgotten" : "STILL THERE")}, far site {(bKept ? "kept" : "WIPED")}; server ledger {mpReply}");

            // 3. 'all': every site.
            yield return Ask(Seed());
            Cmd("njord.harbour.forget all");
            yield return Sec(2f);
            yield return Ask("sites");
            Check(SiteCount(mpReply) == 0, "forget all forgets every site", $"server ledger {mpReply}");

            // 4. The bare commands sent straight to the server, as a 2.0.x client or the server's own console sends them: the server has
            // no player to measure from, so it must forget and dismiss nothing (both used to wipe every site; the first run of this
            // check, on the build before the guard, logged "every site wiped" for 'forget').
            yield return Ask(Seed());
            ZNet.instance.RemoteCommand("njord.harbour.forget");
            yield return Sec(2f);
            yield return Ask("sites");
            Check(SiteCount(mpReply) == 2 && HasSite(mpReply, siteA) && HasSite(mpReply, siteB), "a bare forget sent straight to the server forgets nothing", $"server ledger {mpReply}");
            ZNet.instance.RemoteCommand("njord.harbour.remove");
            yield return Sec(2f);
            yield return Ask("sites");
            Check(SiteCount(mpReply) == 2 && HasSite(mpReply, siteA) && HasSite(mpReply, siteB), "a bare remove sent straight to the server dismisses nothing", $"server ledger {mpReply}");
        }

        IEnumerator MpSession1()
        {
            yield return FindWater();
            if (!HaveWater) yield break;
            Daylight();
            Player p = Player.m_localPlayer;
            long me = p.GetPlayerID(), other = me + 7777;
            Inventory pack = p.GetInventory();
            pack.RemoveItem("$item_coins", NjordTrade.Coins(p));
            Give("Coins", 999);

            // Build her and step aboard in the same frame, as a player does (a hammer reaches a few metres). Built from
            // the shore 135 m off, she lay outside our active area: the server released her on its next 2 s pass and,
            // in 3 runs of 5, did not hand her back for ~25 s while the test was already writing to her hold
            // (gate runs 2026-11-22). Nothing is written to her until she is ours.
            Ship k = SpawnShip("Trailership", 20f, 16f, true);
            if (k == null) { Result("FAIL", "a Knarr is built", "no ship"); yield break; }
            Vector3 deck = k.transform.position + Vector3.up * 2f;
            p.transform.position = deck; p.m_body.position = deck; p.m_body.linearVelocity = Vector3.zero;
            StartCoroutineStatic(WatchShip(k));
            NjordKnarrNet net = NjordKnarrNet.Of(k);
            ZDO zdo = k.GetComponent<ZNetView>().GetZDO();
            Inventory hold = HoldOf(k);
            float built = Time.realtimeSinceStartup;
            yield return Sec(4f);
            yield return WaitFor(() => zdo.GetOwner() == ZDOMan.GetSessionID(), 60f);
            yield return Sec(2f);
            Check(zdo.GetOwner() == ZDOMan.GetSessionID(), "built: our client owns her",
                $"owner {zdo.GetOwner()}, us {ZDOMan.GetSessionID()}, server {ServerUid}; ours {Time.realtimeSinceStartup - built:0} s after building");
            if (zdo.GetOwner() != ZDOMan.GetSessionID()) yield break;   // everything after writes to her as her owner

            // Stock: 8 bronze, and 2 crates bought 3 km away. Prices as her builder; then she is someone else's.
            hold.AddItem(ObjectDB.instance.GetItemPrefab("Bronze"), 8);
            NjordTrade.Buy(p, k.transform.position + new Vector3(3000f, 0f, 0f), 2, out _);
            foreach (var crate in pack.GetAllItems().Where(NjordTrade.IsGoods).ToList()) { hold.AddItem(crate.Clone()); pack.RemoveItem(crate); }
            var list = new NjordKnarrShop.PriceList { Open = true };
            list.Prices[new NjordKnarrShop.Ware("Bronze", 1)] = 25;
            net.RequestSetPrices(me, list);
            yield return Sec(0.5f);
            SetBuilder(k, other);
            yield return Sec(0.5f);
            yield return PlaceOnDeck(k);
            yield return WaitMoored(k);

            // 1. A deal settled by our own client (she is ours).
            int coins0 = NjordTrade.Coins(p), br0 = CountPrefab(pack, "Bronze");
            net.RequestDeal(BuyBronze(me, 1, coins0));
            yield return Sec(1f);
            Check(NjordKnarrClient.LastAnswer.answer?.Ok == true && CountPrefab(pack, "Bronze") == br0 + 1 && NjordTrade.Coins(p) == coins0 - 25,
                "online: a deal settled by our own client", $"{NjordKnarrClient.LastAnswer.answer?.Reason ?? "ok"}; bronze {br0} -> {CountPrefab(pack, "Bronze")}, coins {coins0} -> {NjordTrade.Coins(p)}; hold {HoldLine(k)}");

            // 2. An owed row while she is ours: a full pack.
            var stash = pack.GetAllItems().Select(i => i.Clone()).ToList();
            pack.RemoveItem(ObjectDB.instance.GetItemPrefab("Bronze").GetComponent<ItemDrop>().m_itemData.m_shared.m_name, CountPrefab(pack, "Bronze"));
            GameObject wood = ObjectDB.instance.GetItemPrefab("Wood");
            while (pack.HaveEmptySlot()) pack.AddItem(wood, 50);
            int coinsFull = NjordTrade.Coins(p);
            net.RequestDeal(BuyBronze(me, 1, coinsFull));
            yield return Sec(1f);
            int owedBefore = NjordKnarrShop.OwedTo(k, me).Count;
            Check(NjordKnarrClient.LastAnswer.answer?.Ok == true && owedBefore == 1 && NjordTrade.Coins(p) == coinsFull, "online: full pack leaves an owed row", $"owed {owedBefore}, coins {coinsFull} -> {NjordTrade.Coins(p)}");
            pack.RemoveAll();
            foreach (var it in stash) pack.AddItem(it);

            // 3. The server takes her, as another player standing by her would.
            yield return Ask("take " + At(k) + " " + Id(k));
            if (mpReply.StartsWith("ready")) zdo.SetOwner(ServerUid);   // we hand her over, as the owner does
            yield return WaitFor(() => zdo.GetOwner() == ServerUid, 15f);
            bool tookIt = waitOk;
            yield return Sec(6f);   // three of the server's 2 s ownership passes: she must stay the server's
            Check(tookIt && zdo.GetOwner() == ServerUid && !k.GetComponent<ZNetView>().IsOwner(), "the server holds her (not the buyer, not the seller)",
                $"owner {zdo.GetOwner()}, server {ServerUid}, us {ZDOMan.GetSessionID()}, builder {NjordKnarrShop.Builder(k)}; {mpReply}");
            Check(NjordKnarrShop.OwedTo(k, me).Count == 1, "the owed row survives the change of owner", $"owed to us {NjordKnarrShop.OwedTo(k, me).Count}");
            yield return WaitMoored(k);

            // 4. Collect from the new owner, once.
            int br1 = CountPrefab(pack, "Bronze"), coins1 = NjordTrade.Coins(p);
            net.Claim();
            yield return Sec(1.5f);
            net.Claim();   // inside the cooldown
            yield return Sec(4f);
            net.Claim();   // after it: nothing left to send
            yield return Sec(1.5f);
            Check(CountPrefab(pack, "Bronze") == br1 + 1 && NjordKnarrShop.OwedTo(k, me).Count == 0 && NjordTrade.Coins(p) == coins1 - 25,
                "collected once from the server-owned hold", $"bronze {br1} -> {CountPrefab(pack, "Bronze")}, coins {coins1} -> {NjordTrade.Coins(p)}, owed {NjordKnarrShop.OwedTo(k, me).Count}");

            // 5. A deal the server settles.
            int br2 = CountPrefab(pack, "Bronze"), coins2 = NjordTrade.Coins(p);
            long n5 = NjordKnarrClient.NewNonce();
            net.RequestDeal(BuyBronze(me, 2, coins2, n5));
            yield return WaitFor(() => NjordKnarrClient.LastAnswer.nonce == n5, 10f);
            yield return Sec(1.5f);   // her hold's new contents reach us with the ZDO
            Check(NjordKnarrClient.LastAnswer.answer?.Ok == true && CountPrefab(pack, "Bronze") == br2 + 2 && NjordTrade.Coins(p) == coins2 - 50
                  && CountPrefab(HoldOf(k), "Bronze") == 4,
                "a deal settled by the server-owned hold", $"{NjordKnarrClient.LastAnswer.answer?.Reason ?? "ok"}; bronze {br2} -> {CountPrefab(pack, "Bronze")}, coins {coins2} -> {NjordTrade.Coins(p)}; her hold as we see it: {HoldLine(k)}");

            // 6. Trade goods sold out of the server-owned hold.
            Vector3 traderAt = k.transform.position + Right * 14f;
            GameObject haldor = Spawn("Haldor", traderAt, Quaternion.identity);
            Trader t = haldor != null ? haldor.GetComponent<Trader>() : null;
            yield return Sec(2f);
            NjordKnarrClient.LastSale = (0, 0, null);
            bool took = t != null && t.Interact(p, false, true);
            yield return WaitFor(() => NjordKnarrClient.LastSale.why != null || NjordKnarrClient.LastSale.sold > 0, 10f);
            yield return Sec(1.5f);
            int expect = 2 * NjordTrade.Price(60, 3f, 0.8f, 0.6f, 4f);
            Check(took && NjordKnarrClient.LastSale.sold == 2 && CountPrefab(HoldOf(k), NjordTrade.GoodsPrefabName) == 0,
                "trade goods sold by the server-owned hold", $"Interact {took}; sold {NjordKnarrClient.LastSale.sold} for {NjordKnarrClient.LastSale.coins} (expected about {expect}); {NjordKnarrClient.LastSale.why}; hold {HoldLine(k)}");
            if (haldor != null) ZNetScene.instance.Destroy(haldor);

            // 7. Two buyers, one last bronze: the server's buyer and ours, sent together.
            int coins7 = NjordTrade.Coins(p);
            net.RequestDeal(BuyBronze(me, 3, coins7));   // leaves exactly one
            yield return Sec(1.5f);
            Check(CountPrefab(HoldOf(k), "Bronze") == 1, "down to her last bronze", HoldLine(k));
            long n7 = NjordKnarrClient.NewNonce();
            mpReply = null;
            ZRoutedRpc.instance.InvokeRoutedRPC("NjMP_Cmd", "race " + At(k));
            net.RequestDeal(BuyBronze(me, 1, NjordTrade.Coins(p), n7));
            yield return WaitFor(() => mpReply != null && NjordKnarrClient.LastAnswer.nonce == n7, 15f);
            yield return Sec(1.5f);
            var ours = NjordKnarrClient.LastAnswer.nonce == n7 ? NjordKnarrClient.LastAnswer.answer : null;
            bool weGot = ours?.Ok == true, theyGot = mpReply != null && mpReply.StartsWith("race: ok");
            Check(weGot != theyGot && (weGot || ours?.Reason == NjordKnarrShop.Reason.SoldOut) && (theyGot || (mpReply ?? "").Contains("sold_out")) && CountPrefab(HoldOf(k), "Bronze") == 0,
                "two buyers, one last bronze: one gets it, the other is told sold out", $"ours {(weGot ? "ok" : ours?.Reason ?? "no answer")}; server's {mpReply}; hold {HoldLine(k)}");

            // 7b. The admin console on a dedicated server: njord.harbour.forget (before the drop, which kills this client).
            yield return MpHarbourForget();

            // 8. A dropped buyer: restock, send a deal and die before the answer can be read.
            yield return Ask("stock " + At(k) + " Bronze 2");
            yield return Sec(1.5f);
            Check(CountPrefab(HoldOf(k), "Bronze") == 2, "the server restocks her", $"{mpReply}; we see {HoldLine(k)}");
            yield return Ask("report " + At(k));
            long n8 = NjordKnarrClient.NewNonce();
            int coins8 = NjordTrade.Coins(p);
            File.WriteAllText(MpStateFile, string.Join("\n", new[]
            {
                "me=" + me, "nonce=" + n8, "ship=" + At(k),
                "shore=" + string.Format(IC, "{0} {1} {2}", Shore.x, Shore.y, Shore.z),
                "fwd=" + string.Format(IC, "{0} {1} {2}", Fwd.x, Fwd.y, Fwd.z),
                "owed_rows_before=" + NjordKnarrShop.OwedTo(k, me).Count,
            }) + "\n");
            Result("PASS", "state for session 2 written", File.ReadAllText(MpStateFile).Replace("\n", "; "));
            Result("INFO", "the drop", $"deal {n8} for 1 bronze sent; the client is killed in the same frame, before any answer is read");
            WriteDone("session 1 ends by a kill (the dropped buyer)");
            net.RequestDeal(BuyBronze(me, 1, coins8, n8));
            try { ZNet.instance.GetServerPeer()?.m_socket?.Flush(); } catch (Exception e) { Log("flush: " + e.Message); }
            System.Diagnostics.Process.GetCurrentProcess().Kill();
            yield break;
        }

        IEnumerator MpSession2()
        {
            if (!File.Exists(MpStateFile)) { Result("FAIL", "state from session 1", "no " + MpStateFile); yield break; }
            var st = File.ReadAllLines(MpStateFile).Where(l => l.Contains('=')).ToDictionary(l => l.Split('=')[0], l => l.Substring(l.IndexOf('=') + 1));
            Vector3 P(string s) { var f = s.Split(' ').Select(x => float.Parse(x, IC)).ToArray(); return new Vector3(f[0], f[1], f[2]); }
            long me = long.Parse(st["me"], IC), n8 = long.Parse(st["nonce"], IC);
            Vector3 shipAt = P(st["ship"]); Shore = P(st["shore"]); Fwd = P(st["fwd"]);
            Player p = Player.m_localPlayer;
            Check(p.GetPlayerID() == me, "the same player as session 1", $"player {p.GetPlayerID()}, session 1 {me}");
            Daylight();

            Vector3 land = new Vector3(Shore.x, WorldGenerator.instance.GetHeight(Shore.x, Shore.z) + 0.5f, Shore.z);
            p.TeleportTo(land, Quaternion.LookRotation(Fwd), false);
            yield return Sec(1f);
            yield return WaitFor(() => !p.IsTeleporting() && ZoneSystem.instance.IsActiveAreaLoaded(), 180f);
            Ship k = null;
            for (int i = 0; i < 60 && k == null; i++) { yield return Sec(0.5f); k = NearestKnarr(shipAt, 40f); }
            Check(k != null, "she is still there after the restart", k != null ? $"{V(k.transform.position)}, {Vector3.Distance(k.transform.position, shipAt):0.0} m from where she was" : "no Knarr near " + V(shipAt));
            if (k == null) yield break;
            yield return Sec(3f);
            yield return PlaceOnDeck(k);
            yield return WaitMoored(k);
            yield return Ask("report " + At(k));

            int owed = NjordKnarrShop.OwedTo(k, me).Count;
            Check(owed == 1 && CountPrefab(HoldOf(k), "Bronze") == 1, "the dropped buyer's deal waits as an owed row after the restart",
                $"owed to us {owed}; hold {HoldLine(k)}; server {mpReply}");

            NjordKnarrNet net = NjordKnarrNet.Of(k);
            Inventory pack = p.GetInventory();
            pack.RemoveItem("$item_coins", NjordTrade.Coins(p));
            Give("Coins", 300);
            net.RequestDeal(BuyBronze(me, 1, 300, n8));
            yield return WaitFor(() => NjordKnarrClient.LastAnswer.nonce == n8, 10f);
            Check(NjordKnarrClient.LastAnswer.answer?.Reason == NjordKnarrShop.Reason.Duplicate && CountPrefab(HoldOf(k), "Bronze") == 1,
                "its nonce is still refused after the restart", $"{NjordKnarrClient.LastAnswer.answer?.Reason}; hold {HoldLine(k)}");

            int br = CountPrefab(pack, "Bronze");
            net.Claim();
            yield return Sec(1.5f);
            yield return Sec(3.5f);
            net.Claim();
            yield return Sec(1.5f);
            Check(CountPrefab(pack, "Bronze") == br + 1 && NjordTrade.Coins(p) == 275 && NjordKnarrShop.OwedTo(k, me).Count == 0,
                "the dropped buyer collects once, paying then", $"bronze {br} -> {CountPrefab(pack, "Bronze")}, coins 300 -> {NjordTrade.Coins(p)}, owed {NjordKnarrShop.OwedTo(k, me).Count}");
            yield return Shot("P-after-restart", k.transform.position);
        }

        static IEnumerator PlaceOnDeck(Ship s)
        {
            Player p = Player.m_localPlayer;
            Vector3 at = s.transform.position + Vector3.up * 2f;
            p.transform.position = at; p.m_body.position = at; p.m_body.linearVelocity = Vector3.zero;
            yield return Sec(1.5f);
        }
    }
}
