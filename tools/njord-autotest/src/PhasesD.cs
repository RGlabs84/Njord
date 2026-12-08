// NjordAutoTest phase D (2.2.0): tames on deck, single player (the host is the server, so the server's checks and the
// owner-side move run in this process). The multiplayer half - a client-owned tame moved by a dedicated server through the
// ownership hold - is MultiplayerTames.cs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Njord.Core;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        // ------------------------------------------------------------------------------------------ helpers (D and MpTames)

        /// <summary>A tamed creature, standing on the ground. MonsterAI.MakeTame (public, decompile 1.0.32 MonsterAI.cs:225)
        /// is what vanilla's own taming calls (Tameable.Tame, Tameable.cs:416-420); Character.SetTamed for anything else.</summary>
        static Character SpawnTame(string prefab, Vector3 at, Vector3 face)
        {
            Vector3 pos = OnGround(at) + Vector3.up * 0.3f;
            GameObject go = Spawn(prefab, pos, Quaternion.LookRotation(new Vector3(face.x, 0f, face.z).normalized));
            if (go == null) return null;
            Character c = go.GetComponent<Character>();
            MonsterAI ai = go.GetComponent<MonsterAI>();
            if (ai != null)
            {
                ai.SetDespawnInDay(false);    // as vanilla's taming does first (Tameable.TamingUpdate, Tameable.cs:400-401)
                ai.SetEventCreature(false);
                ai.MakeTame();
            }
            else if (c != null) c.SetTamed(true);
            return c;
        }

        /// <summary>The first point out from <paramref name="shore"/> along <paramref name="fwd"/> with water deeper than
        /// <paramref name="depth"/>, plus 3 m: a hull spawned there floats close to the beach.</summary>
        static Vector3 NearShoreWater(Vector3 shore, Vector3 fwd, float depth)
        {
            float water = ZoneSystem.instance.m_waterLevel;
            for (float s = 2f; s <= 80f; s += 1f)
            {
                Vector3 q = shore + fwd * s;
                if (WorldGenerator.instance.GetHeight(q.x, q.z) < water - depth)
                    return new Vector3(q.x, water + 0.5f, q.z) + fwd * 3f;
            }
            Vector3 far = shore + fwd * 20f;
            return new Vector3(far.x, water + 0.5f, far.z);
        }

        /// <summary>A point on the deck: straight down through the float box at <paramref name="along"/> of her length
        /// (-0.5 stern .. 0.5 bow), past any rigging.</summary>
        static Vector3 DeckPoint(Ship s, float along, float across = 0f)
        {
            BoxCollider fc = s.m_floatCollider;
            Vector3 local = fc.center + new Vector3(fc.size.x * across, fc.size.y * 0.5f, fc.size.z * along);
            Vector3 origin = fc.transform.TransformPoint(local) + s.transform.up * 4f;
            int mask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
            foreach (RaycastHit h in Physics.RaycastAll(origin, -s.transform.up, 10f, mask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (h.collider.GetComponentInParent<Ship>() != s) continue;
                string path = PathOf(h.collider.transform, s.transform).ToLowerInvariant();
                if (path.Contains("mast") || path.Contains("sail")) continue;
                return h.point + s.transform.up * 0.2f;
            }
            return s.transform.position + s.transform.up * 1.5f;
        }

        static void PutPlayer(Vector3 at)
        {
            Player p = Player.m_localPlayer;
            p.transform.position = at;
            p.m_body.position = at;
            p.m_body.linearVelocity = Vector3.zero;
            p.m_currentVel = Vector3.zero;
        }

        /// <summary>On her deck: standing on her (Njord's own test, the one deck keeping uses), or inside her float box's
        /// column (a tame that has just landed on the planks may not have touched them yet).</summary>
        static bool OnDeck(Character c, Ship s)
        {
            if (c == null || s == null) return false;
            if (NjordTameDeck.ShipUnder(c) == s) return true;
            BoxCollider fc = s.m_floatCollider;
            Vector3 l = fc.transform.InverseTransformPoint(c.transform.position) - fc.center;
            Vector3 h = fc.size * 0.5f;
            return Mathf.Abs(l.x) <= h.x + 0.5f && Mathf.Abs(l.z) <= h.z + 0.5f && l.y >= -h.y && l.y <= h.y + 4f;
        }

        /// <summary>Inside the float box's beam and length with 0.25 m to spare: on the planks, not on the gunwale or the stem.</summary>
        static bool InsideBeam(Character c, Ship s)
        {
            BoxCollider fc = s.m_floatCollider;
            Vector3 l = fc.transform.InverseTransformPoint(c.transform.position) - fc.center;
            Vector3 h = fc.size * 0.5f;
            return Mathf.Abs(l.x) <= h.x - 0.25f && Mathf.Abs(l.z) <= h.z - 0.25f;
        }

        static string Beam(Character c, Ship s)
        {
            BoxCollider fc = s.m_floatCollider;
            Vector3 l = fc.transform.InverseTransformPoint(c.transform.position) - fc.center;
            Vector3 h = fc.size * 0.5f;
            return string.Format(IC, "(across {0:0.00} of {1:0.00}, along {2:0.00} of {3:0.00})", Mathf.Abs(l.x), h.x, Mathf.Abs(l.z), h.z);
        }

        static ZDOID Zid(Character c) => c.GetComponent<ZNetView>().GetZDO().m_uid;

        static string TameAt(Character c, Ship s) =>
            c == null ? "gone" : $"{V(c.transform.position)}, on deck {OnDeck(c, s)}, standing on {(NjordTameDeck.ShipUnder(c) != null ? "a hull" : "no hull")}";

        static float sailed;

        /// <summary>Remove a networked object the way the game does. UnityEngine.Object.Destroy on a ZNetView's GameObject leaves
        /// it in ZNetScene.m_instances, and ZNetScene.RemoveObjects then throws a NullReferenceException every frame once the
        /// player is out of its range (full run 20261207-232523: 1776 error lines from phase D on, after phase R's traders).</summary>
        internal static void RemoveNet(GameObject go)
        {
            if (go == null) return;
            ZNetView nv = go.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid() && ZNetScene.instance != null) ZNetScene.instance.Destroy(go);
            else UnityEngine.Object.Destroy(go);
        }

        static void DestroyAll(params Component[] things)
        {
            foreach (Component t in things)
                if (t != null && ZNetScene.instance != null)
                    ZNetScene.instance.Destroy(t.gameObject);
        }

        /// <summary>Drive a hull along her own forward (sign 1) or back (-1) until she has moved <paramref name="metres"/>
        /// over the ground, or <paramref name="limit"/> s pass; keeps her own vertical motion. The distance is left in
        /// <see cref="sailed"/>.</summary>
        static IEnumerator Sail(Ship s, float sign, float metres, float limit, Func<float, IEnumerator> midway = null)
        {
            Vector3 start = s.transform.position;
            Vector3 dir = s.transform.forward; dir.y = 0f; dir.Normalize();
            bool tookMid = false;
            float t0 = Time.realtimeSinceStartup;
            sailed = 0f;
            while (Time.realtimeSinceStartup - t0 < limit)
            {
                Vector3 v = s.m_body.linearVelocity;
                Vector3 want = dir * (4f * sign);
                s.m_body.linearVelocity = new Vector3(want.x, v.y, want.z);
                Vector3 d = s.transform.position - start; d.y = 0f;
                sailed = d.magnitude;
                if (sailed >= metres) break;
                if (!tookMid && midway != null && sailed >= metres * 0.5f)
                {
                    tookMid = true;
                    yield return midway(sailed);
                    continue;
                }
                yield return Sec(0.1f);
            }
            s.m_body.linearVelocity = new Vector3(0f, s.m_body.linearVelocity.y, 0f);
        }

        // ------------------------------------------------------------------------------------------ D

        IEnumerator PhaseD()
        {
            if (!HaveWater) { Result("NOTA", "tames on deck", "no water found in phase W"); yield break; }
            Daylight();
            Player p = Player.m_localPlayer;

            bool wasEnable = NjordConfig.Tames_Enable.Value, wasKeep = NjordConfig.Tames_DeckKeeping.Value;
            float wasRange = NjordConfig.Tames_TransferRange.Value;
            NjordConfig.Tames_Enable.Value = true;
            NjordConfig.Tames_DeckKeeping.Value = true;
            NjordConfig.Tames_TransferRange.Value = 40f;

            Ship karve = null;
            Character wolf = null, boar = null, far = null, idle = null;
            yield return PlaceAt(Shore, Fwd);
            Vector3 boatAt = NearShoreWater(Shore, Fwd, 1.5f);
            GameObject kgo = PlacePiece("Karve", boatAt, Quaternion.LookRotation(Fwd));
            karve = kgo != null ? kgo.GetComponent<Ship>() : null;
            Check(karve != null, "a Karve is built off the beach", karve != null ? $"{V(karve.transform.position)}, {Vector3.Distance(Shore, karve.transform.position):0} m from the shore" : "Karve prefab missing");
            if (karve == null) { RestoreTames(wasEnable, wasKeep, wasRange); yield break; }

            wolf = SpawnTame("Wolf", Shore - Fwd * 2f + Right * 2.5f, Fwd);
            boar = SpawnTame("Boar", Shore - Fwd * 2f - Right * 2.5f, Fwd);
            Check(wolf != null && boar != null && wolf.IsTamed() && boar.IsTamed(), "a tamed wolf and a tamed boar on the beach",
                $"wolf {(wolf != null ? V(wolf.transform.position) + " tamed " + wolf.IsTamed() : "missing")}, boar {(boar != null ? V(boar.transform.position) + " tamed " + boar.IsTamed() : "missing")}");
            if (wolf == null || boar == null) { DestroyAll(karve, wolf, boar); RestoreTames(wasEnable, wasKeep, wasRange); yield break; }
            yield return Sec(5f);   // the hull settles

            // 1. Mark both through the key's own path.
            bool mw = NjordTames.ToggleMark(wolf), mb = NjordTames.ToggleMark(boar);
            Check(mw && mb && NjordTames.IsMarked(wolf) && NjordTames.IsMarked(boar), "both tames marked (the key's path)", $"wolf {mw}, boar {mb}, marks {NjordTames.MarkCount}");
            // ...and the hover hint says so (Tameable.GetHoverText postfix).
            string hover = wolf.GetHoverText();
            string wantHint = NjordText.L("njord_tame_hint_marked", "").Split('(')[0].Trim();
            Check(hover.Contains(wantHint), "the hover hint shows the mark", hover.Replace("\n", " / "));

            // 2. Board: both on open deck within 3 s of the request (it goes 0.7 s after she is boarded), 0.8 m apart at least.
            int replies0 = NjordTames.Replies;
            PutPlayer(DeckPoint(karve, -0.3f));
            float boarded = Time.realtimeSinceStartup;
            yield return WaitFor(() => NjordTames.Replies > replies0, 3f);
            float asked = Time.realtimeSinceStartup;
            yield return WaitFor(() => OnDeck(wolf, karve) && OnDeck(boar, karve), 3f);
            float apart = Vector3.Distance(wolf.transform.position, boar.transform.position);
            Check(waitOk && apart >= 0.8f, "both marked tames come aboard within 3 s, 0.8 m apart",
                $"answer {asked - boarded:0.0} s after boarding ({string.Join(", ", NjordTames.LastReply.Select(r => r.ok ? "ok" : r.sentence))}); wolf {TameAt(wolf, karve)}; boar {TameAt(boar, karve)}; {apart:0.00} m apart; watch: {NjordTames.WatchState}; spots: {NjordTames.LastSpotStats}; player {V(p.transform.position)}, karve {V(karve.transform.position)}");
            Check(!NjordTames.IsMarked(wolf) && !NjordTames.IsMarked(boar), "their marks are spent once they have moved", $"marks {NjordTames.MarkCount}");
            yield return Sec(1.5f);
            // Open deck, not the rail: settled, both stand on her and their centres lie inside her beam (run 20261207-225010
            // passed the check above with the wolf on the bow rail, half over the water; only the picture showed it).
            Check(NjordTameDeck.ShipUnder(wolf) == karve && NjordTameDeck.ShipUnder(boar) == karve && InsideBeam(wolf, karve) && InsideBeam(boar, karve),
                "settled, both stand on her open deck, inside her beam (not on a rail)", $"wolf {TameAt(wolf, karve)} {Beam(wolf, karve)}; boar {TameAt(boar, karve)} {Beam(boar, karve)}");
            Vector3 mid = (wolf.transform.position + boar.transform.position) * 0.5f;
            yield return CamShot("tames-on-deck", mid - karve.transform.forward * 4.5f + karve.transform.right * 3.5f + Vector3.up * 3.2f, mid + Vector3.up * 0.4f);

            // 3. Stay while she sails ~40 m: the wolf on Stay keeps its spot on the deck.
            Tameable wt = wolf.GetComponent<Tameable>();
            MonsterAI wai = wolf.GetComponent<MonsterAI>();
            if (wai.GetFollowTarget() == null) { wt.Command(p); yield return Sec(0.4f); }   // to Follow, so the next is a real Stay
            wt.Command(p);
            yield return Sec(0.5f);
            bool stay = wai.GetFollowTarget() == null && wolf.GetComponent<ZNetView>().GetZDO().GetBool(ZDOVars.s_patrol);
            Check(stay, "the wolf is on Stay (vanilla Command)", $"follow target {(wai.GetFollowTarget() != null ? wai.GetFollowTarget().name : "none")}");
            Vector3 wolfLocal0 = karve.transform.InverseTransformPoint(wolf.transform.position);
            Vector3 boarLocal0 = karve.transform.InverseTransformPoint(boar.transform.position);
            int held0 = NjordTames.StayHeld;
            yield return Sail(karve, 1f, 40f, 25f, metres => CamShot("tame-stay-sailing", wolf.transform.position + karve.transform.right * 5f - karve.transform.forward * 2.5f + Vector3.up * 3f, wolf.transform.position + Vector3.up * 0.4f));
            float wolfDrift = Vector3.Distance(karve.transform.InverseTransformPoint(wolf.transform.position), wolfLocal0);
            float boarDrift = Vector3.Distance(karve.transform.InverseTransformPoint(boar.transform.position), boarLocal0);
            Check(sailed >= 30f && OnDeck(wolf, karve) && OnDeck(boar, karve) && wolfDrift < 1.5f, "the Stay wolf stays on deck while she sails",
                $"sailed {sailed:0} m; wolf moved {wolfDrift:0.00} m on the deck, boar {boarDrift:0.00} m; AI held still {NjordTames.StayHeld - held0} time(s); wolf {TameAt(wolf, karve)}; boar {TameAt(boar, karve)}");

            // 4. Follow: a goal out over the sea is refused, a goal on the deck is not; a jump is refused.
            wt.Command(p);
            yield return Sec(0.5f);
            Check(wai.GetFollowTarget() == p.gameObject, "the wolf follows (vanilla Command)", $"follow target {(wai.GetFollowTarget() != null ? wai.GetFollowTarget().name : "none")}");
            Vector3 overSea = karve.transform.position + karve.transform.right * 14f;
            int mt0 = NjordTames.MoveToRefused;
            wai.MoveTo(0.02f, overSea, 0f, false);
            bool seaRefused = NjordTames.MoveToRefused == mt0 + 1;
            int mt1 = NjordTames.MoveToRefused;
            wai.MoveTo(0.02f, DeckPoint(karve, 0.25f), 0f, false);
            bool deckAllowed = NjordTames.MoveToRefused == mt1;
            Check(seaRefused && deckAllowed, "Follow: a goal over the sea is refused, one on the deck is not",
                $"sea goal refused {seaRefused}, deck goal allowed {deckAllowed}, move dir after {wolf.GetMoveDir().magnitude:0.00}");
            int j0 = NjordTames.JumpRefused;
            wolf.Jump(true);
            Check(NjordTames.JumpRefused == j0 + 1, "a jump from the deck is refused", $"refused {NjordTames.JumpRefused - j0} of 1");

            // 5. Land: back to the beach, mark both again, step ashore: both beside the player, above the water.
            yield return Sail(karve, -1f, Mathf.Max(5f, sailed - 2f), 25f);
            yield return Sec(1f);
            bool rw = NjordTames.ToggleMark(wolf), rb = NjordTames.ToggleMark(boar);
            Check(rw && rb, "both marked again on deck (the hint now offers ashore)", wolf.GetHoverText().Replace("\n", " / "));
            int replies1 = NjordTames.Replies;
            yield return PlaceAt(Shore, Fwd);
            yield return WaitFor(() => NjordTames.Replies > replies1, 4f);
            yield return WaitFor(() => !OnDeck(wolf, karve) && !OnDeck(boar, karve), 3f);
            yield return Sec(0.5f);
            float water = ZoneSystem.instance.m_waterLevel;
            float dw = Vector3.Distance(wolf.transform.position, p.transform.position), db = Vector3.Distance(boar.transform.position, p.transform.position);
            Check(!OnDeck(wolf, karve) && !OnDeck(boar, karve) && wolf.transform.position.y > water && boar.transform.position.y > water && dw <= 6f && db <= 6f,
                "landing: both marked tames go ashore beside the player, above the water",
                $"answer: {string.Join(", ", NjordTames.LastReply.Select(r => r.ok ? "ok" : r.sentence))}; wolf {TameAt(wolf, karve)} {dw:0.0} m from the player; boar {TameAt(boar, karve)} {db:0.0} m; water {water:0.0}");

            // 6. Out of range, and unmarked: a marked tame beyond Tames_TransferRange is refused with the server's own sentence;
            //    an unmarked tame stays where it is.
            far = SpawnTame("Wolf", Shore - Fwd * 14f + Right * 4f, Fwd);
            idle = SpawnTame("Wolf", Shore - Fwd * 2f + Right * 6f, Fwd);
            yield return Sec(1.5f);
            NjordTames.ToggleMark(far);
            NjordConfig.Tames_TransferRange.Value = 5f;
            int replies2 = NjordTames.Replies, msg0 = MessageMark();
            PutPlayer(DeckPoint(karve, -0.3f));
            yield return WaitFor(() => NjordTames.Replies > replies2, 4f);
            yield return Sec(1.5f);
            string tooFar = NjordText.En("njord_wire_tame_too_far");
            var farAnswer = NjordTames.LastReply.Where(r => far != null && r.id == Zid(far)).ToList();
            bool refused = farAnswer.Count == 1 && !farAnswer[0].ok && farAnswer[0].sentence == tooFar;
            bool shown = MessagesSince(msg0).Any(m => m.Contains(NjordText.FromWire(tooFar)));
            Check(refused && !OnDeck(far, karve), "a marked tame beyond Tames_TransferRange is refused (njord_wire_tame_too_far)",
                $"answer {string.Join(", ", NjordTames.LastReply.Select(r => r.ok ? "ok" : r.sentence))}; shown to the player {shown}; far wolf {TameAt(far, karve)}, {Vector3.Distance(far.transform.position, p.transform.position):0} m from the player");
            Check(idle != null && !OnDeck(idle, karve), "an unmarked tame does not move", $"unmarked wolf {TameAt(idle, karve)}");

            // Restore, and leave nothing behind in the save.
            NjordTames.ClearMarks();
            yield return PlaceAt(Shore, Fwd);
            DestroyAll(wolf, boar, far, idle, karve);
            RestoreTames(wasEnable, wasKeep, wasRange);
            yield return Sec(1f);
        }

        static void RestoreTames(bool enable, bool keep, float range)
        {
            NjordConfig.Tames_Enable.Value = enable;
            NjordConfig.Tames_DeckKeeping.Value = keep;
            NjordConfig.Tames_TransferRange.Value = range;
        }
    }
}
