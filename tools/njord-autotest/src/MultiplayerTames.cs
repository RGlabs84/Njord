// NjordAutoTest, two parties (run-mp.ps1 / run-mp.sh): tames on deck where it matters. The wolf is spawned and OWNED BY THIS
// CLIENT; the dedicated SERVER checks the request against its own ZDOs and moves the wolf through the ownership hold
// (Core/NjordTameHold.cs, ported from GetOffMyLawn's OwnershipHold). What is proved here and nowhere else:
//  - the server's claim and the hand-back reach the owner (it arrives on deck as this client sees it, within 5 s);
//  - ownership comes back to a live peer (this client), not left with the server or a dead id;
//  - it is not a statue afterwards: its AI runs again (it follows the player when told to);
//  - the same, going ashore.
// Needs nothing from the server's side beyond Njord itself: no ServerDo command.
using System;
using System.Collections;
using System.Linq;
using Njord.Core;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        /// <summary>Client side. Called from Multiplayer.cs (session 2, after the collect). Uses Shore/Fwd from that session.</summary>
        IEnumerator MpTames()
        {
            Player p = Player.m_localPlayer;
            if (p == null || ZNet.instance == null || ZNet.instance.IsServer())
            {
                Result("WARN", "tames (MP): NOT ASSESSED", "not a client joined to a dedicated server");
                yield break;
            }
            Daylight();
            long me = ZDOMan.GetSessionID(), server = ServerUid;
            float water = ZoneSystem.instance.m_waterLevel;

            // A stretch of beach clear of the Knarr (she lies off Shore + Right*20): land under the feet, water within 30 m.
            Vector3 beach = Vector3.zero;
            bool found = false;
            foreach (float side in new[] { -25f, -40f, 45f, -60f, 65f })
            {
                Vector3 q = Shore + Right * side;
                if (WorldGenerator.instance.GetHeight(q.x, q.z) <= water + 0.6f) continue;
                Vector3 b = NearShoreWater(q, Fwd, 1.5f);
                if (Vector3.Distance(new Vector3(q.x, 0f, q.z), new Vector3(b.x, 0f, b.z)) > 30f) continue;
                beach = q; found = true; break;
            }
            if (!found) { Result("WARN", "tames (MP): NOT ASSESSED", "no beach with near water beside the Knarr's"); yield break; }

            yield return PlaceAt(beach, Fwd);
            GameObject kgo = PlacePiece("Karve", NearShoreWater(beach, Fwd, 1.5f), Quaternion.LookRotation(Fwd));
            Ship karve = kgo != null ? kgo.GetComponent<Ship>() : null;
            Character wolf = SpawnTame("Wolf", beach - Fwd * 2f + Right * 2f, Fwd);
            if (karve == null || wolf == null) { Result("FAIL", "tames (MP): a Karve and a tamed wolf", $"karve {karve != null}, wolf {wolf != null}"); DestroyAll(karve, wolf); yield break; }
            ZDO wz = wolf.GetComponent<ZNetView>().GetZDO();
            yield return Sec(5f);
            Check(wz.GetOwner() == me && wolf.IsTamed(), "tames (MP): the wolf is tamed and this client owns it",
                $"owner {wz.GetOwner()}, us {me}, server {server}, tamed {wolf.IsTamed()}; karve at {V(karve.transform.position)}, {Vector3.Distance(beach, karve.transform.position):0} m out");

            // 1. Board: the server claims the wolf, puts it on the deck, hands it back.
            Check(NjordTames.ToggleMark(wolf), "tames (MP): the wolf is marked", $"marks {NjordTames.MarkCount}");
            int replies0 = NjordTames.Replies;
            PutPlayer(DeckPoint(karve, -0.3f));
            float t0 = Time.realtimeSinceStartup;
            bool sawServer = false, arrived = false;
            float arrivedAt = 0f;
            while (Time.realtimeSinceStartup - t0 < 5.7f)   // 0.7 s before the request goes, then 5 s
            {
                if (wz.GetOwner() == server) sawServer = true;
                if (!arrived && OnDeck(wolf, karve)) { arrived = true; arrivedAt = Time.realtimeSinceStartup - t0; }
                if (arrived && wz.GetOwner() != server && NjordTames.Replies > replies0 && sawServer) break;
                yield return null;
            }
            Check(arrived, "tames (MP): the server puts a client-owned wolf on the deck within 5 s",
                $"arrived {(arrived ? arrivedAt.ToString("0.0", IC) + " s after boarding" : "NO")}; server answer {string.Join(", ", NjordTames.LastReply.Select(r => r.ok ? "ok" : r.sentence))}; wolf {TameAt(wolf, karve)}");
            Check(sawServer, "tames (MP): the move went through the server's ownership hold", $"server seen as owner during the move: {sawServer}");
            yield return WaitFor(() => wz.GetOwner() == me, 4f);
            Check(wz.GetOwner() == me && wolf.GetComponent<ZNetView>().IsOwner(), "tames (MP): ownership comes back to this client after the hold",
                $"owner {wz.GetOwner()} (us {me}, server {server})");
            yield return Sec(2f);
            Check(OnDeck(wolf, karve), "tames (MP): still on the deck 2 s after the hand-back (not snapped back to the beach)", TameAt(wolf, karve));

            // 2. Ashore: mark it again on the deck, step onto the beach.
            Check(NjordTames.ToggleMark(wolf), "tames (MP): marked again on the deck", wolf.GetHoverText().Replace("\n", " / "));
            int replies1 = NjordTames.Replies;
            yield return PlaceAt(beach, Fwd);
            t0 = Time.realtimeSinceStartup;
            sawServer = false;
            yield return WaitFor(() => { if (wz.GetOwner() == server) sawServer = true; return NjordTames.Replies > replies1 && !OnDeck(wolf, karve); }, 6f);
            yield return WaitFor(() => wz.GetOwner() == me, 4f);
            yield return Sec(1f);
            float dist = Vector3.Distance(wolf.transform.position, p.transform.position);
            Check(!OnDeck(wolf, karve) && wolf.transform.position.y > water && dist <= 6f && wz.GetOwner() == me,
                "tames (MP): the server sets it ashore beside the player and hands it back",
                $"answer {string.Join(", ", NjordTames.LastReply.Select(r => r.ok ? "ok" : r.sentence))}; wolf {TameAt(wolf, karve)}, {dist:0.0} m from the player; owner {wz.GetOwner()} (us {me}); server held it {sawServer}");

            // 3. Not a statue: told to follow, it follows the player inland.
            Tameable wt = wolf.GetComponent<Tameable>();
            MonsterAI wai = wolf.GetComponent<MonsterAI>();
            if (wai.GetFollowTarget() == null) wt.Command(p);
            yield return Sec(0.5f);
            Vector3 from = wolf.transform.position;
            yield return PlaceAt(beach - Fwd * 12f, -Fwd);
            yield return WaitFor(() => Vector3.Distance(wolf.transform.position, p.transform.position) < 5f, 12f);
            float walked = Vector3.Distance(from, wolf.transform.position);
            Check(waitOk && walked > 3f, "tames (MP): not a statue - after both holds it follows the player",
                $"walked {walked:0.0} m, now {Vector3.Distance(wolf.transform.position, p.transform.position):0.0} m from the player; follow target {(wai.GetFollowTarget() != null ? wai.GetFollowTarget().name : "none")}");

            NjordTames.ClearMarks();
            DestroyAll(wolf, karve);
            yield return Sec(1f);
        }
    }
}
