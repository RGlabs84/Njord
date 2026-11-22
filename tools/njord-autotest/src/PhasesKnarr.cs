// NjordAutoTest: the Knarr (vanilla's Trailership, finished), cargo weight, trade runs and the floating shop.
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
        static Ship Knarr, KLong;

        static Inventory HoldOf(Ship s) => s.GetComponentInChildren<Container>().GetInventory();

        static int CountPrefab(Inventory inv, string prefab) =>
            inv.GetAllItems().Where(i => i.m_dropPrefab != null && i.m_dropPrefab.name == prefab).Sum(i => i.m_stack);

        static void Give(string prefab, int n)
        {
            GameObject go = ObjectDB.instance.GetItemPrefab(prefab);
            Player.m_localPlayer.GetInventory().AddItem(go, n);
        }

        static IEnumerator Settle(Ship s, float sec)
        {
            yield return Sec(sec);
        }

        // ------------------------------------------------------------------------------------------ K

        IEnumerator PhaseK()
        {
            if (!HaveWater) { Result("NOTA", "knarr", "no water found in phase W"); yield break; }
            Daylight();
            ClearSurveyBoats();   // phase S's boats stand where K's go (see ClearSurveyBoats); a no-op when S already cleared them
            yield return PlaceAt(Shore, Fwd);

            GameObject prefab = ZNetScene.instance.GetPrefab("Trailership");
            Check(prefab != null && prefab.GetComponent<NjordKnarrMark>() != null, "the Trailership is the Knarr",
                prefab == null ? "no Trailership prefab" : $"mark {(prefab.GetComponent<NjordKnarrMark>() != null)}, net {(prefab.GetComponent<NjordKnarrNet>() != null)}, hash {"Trailership".GetStableHashCode()}");

            GameObject hammer = ObjectDB.instance.GetItemPrefab("Hammer");
            var table = hammer.GetComponent<ItemDrop>().m_itemData.m_shared.m_buildPieces;
            int idx = table.m_pieces.IndexOf(prefab);
            int longIdx = table.m_pieces.FindIndex(p => p != null && p.name == "VikingShip");
            Check(idx >= 0, "on the hammer", $"index {idx} (Longship {longIdx}), {table.m_pieces.Count(p => p != null && p.name == "Trailership")} Trailership entries");

            Piece piece = prefab.GetComponent<Piece>();
            string name = Localization.instance.Localize(piece.m_name);
            Check(name == "Knarr", "named", $"'{piece.m_name}' -> '{name}', description '{Localization.instance.Localize(piece.m_description)}'");
            string recipe = string.Join(", ", piece.m_resources.Select(r => $"{r.m_resItem?.name}:{r.m_amount}"));
            Check(recipe == "FineWood:80, ElderBark:60, IronNails:120, LinenThread:20", "hammer recipe from Knarr_Recipe", recipe + $", station {piece.m_craftingStation?.name}");

            KLong = SpawnShip("VikingShip", -20f, 16f, true);
            Knarr = SpawnShip("Trailership", 20f, 16f, true);
            Check(Knarr != null && NjordKnarr.IsKnarr(Knarr), "a Knarr is built", Knarr != null ? V(Knarr.transform.position) : "no ship");
            if (Knarr == null) yield break;
            yield return Sec(8f);

            var (active, noMesh, noMat) = Survey(Knarr, "Knarr");
            Check(noMesh == 0 && noMat == 0, "hull, mast and figurehead are whole", $"{active} active renderers, {noMesh} with no mesh, {noMat} with a missing material (survey-Knarr.txt)");
            var deck = Knarr.transform.Find("ship/visual/Customize");
            Check(deck != null && deck.GetComponentsInChildren<Renderer>().Length > 20, "the Trailership's merchant deck is aboard",
                deck == null ? "no Customize" : $"{deck.GetComponentsInChildren<Renderer>().Length} renderers, lamp {(deck.Find("TraderLamp") != null)}, tents {(deck.Find("ShipTen2_beam") != null)}");
            // The fit itself, not just presence (owner, 2026-11-21: "the ship doesnt fit"): cargo inside the rails,
            // shields on them, measured in the ship's own space.
            {
                Transform root = Knarr.transform;
                float half = NjordKnarr.HalfWidth(root, root.Find("ship/visual/hull_new/hull"));
                float worstCargo = 0f, worstShield = 0f; string worstName = "", worstShieldName = "";
                foreach (MeshFilter mf in root.Find("ship/visual/Customize/storage").GetComponentsInChildren<MeshFilter>(true))
                {
                    float outer = 0f;
                    foreach (Vector3 corner in NjordKnarr.Corners(mf.sharedMesh.bounds))
                        outer = Mathf.Max(outer, Mathf.Abs(root.InverseTransformPoint(mf.transform.TransformPoint(corner)).x));
                    if (mf.name.StartsWith("Shield")) { if (outer > worstShield) { worstShield = outer; worstShieldName = mf.name; } }
                    else if (outer > worstCargo) { worstCargo = outer; worstName = mf.transform.parent.name + "/" + mf.name; }
                }
                Check(worstCargo <= half + 0.05f, "cargo stands inside her rails", $"hull half-beam {half:0.00} m; widest cargo {worstName} reaches {worstCargo:0.00} m");
                Check(worstShield <= half + 0.1f && worstShield >= half - 0.5f, "shields hang on her rails", $"outermost shield {worstShieldName} at {worstShield:0.00} m, rail at {half:0.00} m");
                Transform deckT = root.Find("ship/visual/Customize");
                Check(Mathf.Abs(deckT.lossyScale.x - 2.24f) < 0.02f, "deck at the hull's scale", $"deck world scale {deckT.lossyScale.x:0.00} (hull visual 2.24)");
            }

            Container hold = Knarr.GetComponentInChildren<Container>();
            Inventory inv = hold.GetInventory();
            Check(inv.GetWidth() == 8 && inv.GetHeight() == 5, "hold 8x5", $"{inv.GetWidth()}x{inv.GetHeight()} (Longship {HoldOf(KLong).GetWidth()}x{HoldOf(KLong).GetHeight()})");
            Rigidbody rb = Knarr.GetComponent<Rigidbody>();
            Check(Mathf.Approximately(rb.mass, 2600f), "mass from Knarr_Mass", $"{rb.mass} (Longship {KLong.GetComponent<Rigidbody>().mass})");
            Check(Knarr.m_hasSail && SailClothName(Knarr) != "NULL", "a working sail", $"hasSail {Knarr.m_hasSail}, cloth {SailClothName(Knarr)}");
            Check(Math.Abs(NjordShipSpeed.GetBaseMaxSpeedForShip(Knarr) - 21f) < 0.01f, "speed cap MaxSpeed_Knarr", $"{NjordShipSpeed.GetBaseMaxSpeedForShip(Knarr)} m/s");
            Check(NjordShipyard.OfferedHulls().Contains("Trailership"), "the Harbourmaster offers her", string.Join(", ", NjordShipyard.OfferedHulls()) + $"; cost {string.Join(",", NjordShipyardCosts.ForHull("Trailership").Lines.Select(l => l.Prefab + ":" + l.Amount))}");
            Check(NjordShipyard.DisplayName("Trailership") == "Knarr", "the shop calls her Knarr", NjordShipyard.DisplayName("Trailership"));

            Vector3 mid = (KLong.transform.position + Knarr.transform.position) / 2f;
            yield return CamShot("K-both", OpenEye(mid, OpenDir(mid, 50f), 50f, 14f), mid + Vector3.up * 3f);
            yield return Portraits(Knarr, "Knarr");

            // The helm
            Player p = Player.m_localPlayer;
            ShipControlls sc = Knarr.GetComponentInChildren<ShipControlls>(true);
            p.SetGhostMode(false);
            // Place and take the helm in the same frame: a player left standing over the helm for a second and a half slid
            // off her stern into the sea when the hull rolled (gate run 2026-11-22, picture K-helm-sail-up). Up to 3 tries.
            int mark = ErrorWatch.Mark();
            bool took = false;
            for (int attempt = 0; attempt < 3 && !p.IsAttached(); attempt++)
            {
                Vector3 stand = sc.transform.position + Vector3.up * 0.3f;
                p.transform.position = stand; p.m_body.position = stand; p.m_body.linearVelocity = Vector3.zero;
                try { took = sc.Interact(p, false, false); }
                catch (Exception e) { Result("FAIL", "helm interact threw", e.Message); }
                yield return Sec(1.5f);
                if (!p.IsAttached()) Log($"helm attempt {attempt + 1}: Interact {took}, not attached; player at {V(p.transform.position)}, helm at {V(sc.transform.position)}");
            }
            yield return Sec(1f);
            var errs = ErrorWatch.Since(mark);
            Check(p.IsAttached() && errs.Count == 0, "take the helm", $"Interact {took}, attached {p.IsAttached()}, {errs.Count} error line(s){(errs.Count > 0 ? ": " + Short(errs[0]) : "")}");

            // Point her at the most open water before she sails.
            Vector3 heading = OpenDir(Knarr.transform.position, 220f);
            Knarr.m_body.rotation = Quaternion.LookRotation(heading);
            Knarr.transform.rotation = Knarr.m_body.rotation;
            yield return Sec(1f);
            float top = 0f;
            for (float t = 0; t < 20f; t += 0.5f)
            {
                Knarr.m_speed = Ship.Speed.Full;
                top = Mathf.Max(top, Vector3.Dot(Knarr.m_body.linearVelocity, Knarr.transform.forward));
                if (Mathf.Abs(t - 6f) < 0.01f) yield return Shot("K-helm-sail-up", null, keepHud: true);
                yield return Sec(0.5f);
            }
            Check(Knarr.m_sailPosition > 0.9f, "the sail unfurls", $"sail position {Knarr.m_sailPosition:0.00}");
            Check(top > 2f, "she sails", $"top forward speed {top:0.00} m/s in 20 s at Full (wind {EnvMan.instance.GetWindIntensity():0.00})");
            float depth = ZoneSystem.instance.m_waterLevel - WorldGenerator.instance.GetHeight(Knarr.transform.position.x, Knarr.transform.position.z);
            Check(depth > 1.5f, "still afloat after the sail", $"water depth under her {depth:0.0} m, hull {Knarr.GetComponent<WearNTear>().GetHealthPercentage() * 100f:0}%");
            Vector3 c = Knarr.transform.position + Vector3.up * 4f;
            Vector3 fwd = Knarr.transform.forward; fwd.y = 0; fwd.Normalize();
            Vector3 openDir = OpenDir(c);
            yield return CamShot("K-under-sail-open", OpenEye(c, openDir, 26f, 6f), c);
            yield return CamShot("K-under-sail-open-wide", OpenEye(c, Quaternion.Euler(0f, 40f, 0f) * openDir, 34f, 10f), c);

            Knarr.m_speed = Ship.Speed.Stop;
            if (p.IsAttached()) p.AttachStop();
            p.SetGhostMode(true);
            // Bring her to rest for the shop and trade phases.
            for (int i = 0; i < 40 && Knarr.m_body.linearVelocity.magnitude > 0.3f; i++)
            {
                Knarr.m_body.linearVelocity *= 0.5f;
                yield return Sec(0.25f);
            }
        }

        // ------------------------------------------------------------------------------------------ T

        /// <summary>Root-space boxes of the awnings, poles and ridge beam that are switched on (the two old tents are off).</summary>
        static List<(string name, Bounds box)> AwningBoxes(Ship s)
        {
            var list = new List<(string, Bounds)>();
            Transform root = s.transform;
            foreach (MeshFilter mf in root.Find("ship/visual/Customize").GetComponentsInChildren<MeshFilter>(false))
            {
                string top = mf.transform.parent != null ? mf.transform.parent.name : mf.name;
                if (!(top.StartsWith("ShipTen") || top.StartsWith("ShipTent"))) continue;
                var b = new Bounds(root.InverseTransformPoint(mf.transform.TransformPoint(mf.sharedMesh.bounds.center)), Vector3.zero);
                foreach (Vector3 c in NjordKnarr.Corners(mf.sharedMesh.bounds)) b.Encapsulate(root.InverseTransformPoint(mf.transform.TransformPoint(c)));
                list.Add((top + "/" + mf.name, b));
            }
            return list;
        }

        /// <summary>The sail cloth as it hangs right now, in the ship's root space.</summary>
        static List<Vector3> SailPoints(Ship s)
        {
            var pts = new List<Vector3>();
            SkinnedMeshRenderer smr = s.m_mastObject.GetComponentsInChildren<SkinnedMeshRenderer>(false).FirstOrDefault();
            if (smr == null) return pts;
            var baked = new Mesh();
            smr.BakeMesh(baked, true);
            Matrix4x4 m = s.transform.worldToLocalMatrix * Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            foreach (Vector3 v in baked.vertices) pts.Add(m.MultiplyPoint3x4(v));
            UnityEngine.Object.Destroy(baked);
            return pts;
        }

        IEnumerator PhaseT()
        {
            if (Knarr == null) { Result("NOTA", "sail and awnings", "no Knarr from phase K"); yield break; }
            Transform root = Knarr.transform;

            // Hull 0.025 m a side, and the shields filled.
            float half = NjordKnarr.HalfWidth(root, root.Find("ship/visual/hull_new/hull"));
            Check(Mathf.Abs((NjordKnarr.HalfBeamBefore - half) - 0.025f) < 0.002f, "hull brought in 0.025 m a side",
                $"half-beam {NjordKnarr.HalfBeamBefore:0.000} -> {half:0.000} m (beam {half * 2f:0.000} m)");
            var shieldMats = root.Find("ship/visual/Customize/storage").GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.name.StartsWith("Shield")).Select(r => r.sharedMaterial).ToList();
            Check(shieldMats.Count == 15 && shieldMats.All(m => m != null && m.HasProperty("_Cutoff") && m.GetFloat("_Cutoff") < 0.01f),
                "shields filled", $"{shieldMats.Count} shields, materials {string.Join(",", shieldMats.Select(m => m?.name).Distinct())}, cutoff {string.Join(",", shieldMats.Select(m => m != null && m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff").ToString("0.0") : "?").Distinct())}");

            // Sail full, hull held still, the wind swung all the way round: the mast follows it and the cloth billows.
            Player p = Player.m_localPlayer;
            if (!Knarr.m_players.Contains(p)) Knarr.m_players.Add(p);
            Knarr.m_body.isKinematic = true;
            var awnings = AwningBoxes(Knarr);
            Check(root.Find("ship/visual").Cast<Transform>().Count(c => c.name == "Customize") == 1, "one deck aboard",
                $"{root.Find("ship/visual").Cast<Transform>().Count(c => c.name == "Customize")} Customize objects under ship/visual");
            {
                // The deck fades with the hull: every deck renderer is in LOD 0.
                Transform deckT = root.Find("ship/visual/Customize");
                LODGroup group = Knarr.GetComponent<LODGroup>();
                var lod0 = group != null && group.GetLODs().Length > 0 ? new HashSet<Renderer>(group.GetLODs()[0].renderers.Where(r => r != null)) : new HashSet<Renderer>();
                var deckRs = deckT.GetComponentsInChildren<Renderer>(true).Where(r => r.GetType().Name != "ParticleSystemRenderer").ToList();
                int outOfLod = deckRs.Count(r => !lod0.Contains(r));
                Check(group != null && deckRs.Count > 0 && outOfLod == 0, "the deck is in LOD 0", $"{deckRs.Count - outOfLod} of {deckRs.Count} deck renderers in LOD 0");

                // No bench left with its seat inside the cargo.
                var cargo = deckT.Find("storage").GetComponentsInChildren<BoxCollider>(true).Select(b => b.bounds).ToList();
                var chairs = Knarr.GetComponentsInChildren<Chair>(true).ToList();
                int buried = chairs.Count(c => cargo.Any(b => b.Contains(c.m_attachPoint != null ? c.m_attachPoint.position : c.transform.position)));
                int longChairs = KLong != null ? KLong.GetComponentsInChildren<Chair>(true).Length : -1;
                Check(buried == 0 && cargo.Count > 0, "no bench buried in the cargo", $"{buried} of {chairs.Count} seats inside the {cargo.Count} cargo boxes (Longship has {longChairs} seats)");
            }
            foreach (var a in awnings) Log($"awning {a.name}: x {a.box.min.x:0.00}..{a.box.max.x:0.00} y {a.box.min.y:0.00}..{a.box.max.y:0.00} z {a.box.min.z:0.00}..{a.box.max.z:0.00}");
            float awningTop = awnings.Count > 0 ? awnings.Max(a => a.box.max.y) : 0f;
            // Measured on the sail's own bones (the yard, the foot and the sheets' corners), not a baked cloth mesh:
            // under MagicaCloth BakeMesh gave 63 points inside 5 cm and a false pass (2026-11-21).
            float lowest = float.MaxValue, lowestAt = 0f; int clashes = 0;
            var yaws = new List<float>();
            var corners = Knarr.m_mastObject.GetComponentsInChildren<Transform>(true).Where(t => t.name == "left_bottom" || t.name == "right_bottom").ToList();
            Check(corners.Count == 2, "the sail's corners are found", $"{corners.Count} corner points");
            for (float wind = 0f; wind < 360f; wind += 30f)
            {
                EnvMan.instance.SetDebugWind(wind, 1f);
                for (float t = 0f; t < 6f; t += 0.5f) { Knarr.m_speed = Ship.Speed.Full; yield return Sec(0.5f); }
                float yaw = Vector3.SignedAngle(root.forward, Knarr.m_mastObject.transform.forward, root.up);
                yaws.Add(yaw);
                float foot = NjordKnarr.SailFoot(Knarr);
                // Each corner, and the foot between them, against every awning box in plan and height.
                int hits = 0;
                Vector3 l = root.InverseTransformPoint(corners[0].position), r = root.InverseTransformPoint(corners[1].position);
                for (int i = 0; i <= 20; i++)
                {
                    Vector3 q = Vector3.Lerp(l, r, i / 20f); q.y = Mathf.Min(q.y, foot);
                    foreach (var a in awnings) { Bounds bb = a.box; bb.Expand(0.1f); if (q.x > bb.min.x && q.x < bb.max.x && q.z > bb.min.z && q.z < bb.max.z && q.y < bb.max.y) { hits++; break; } }
                }
                clashes += hits;
                if (foot < lowest) { lowest = foot; lowestAt = wind; }
                Log($"wind {wind:0}: mast yaw {yaw:0} deg, sail foot {foot:0.00} m, corners {V(l)} {V(r)}, {hits} of 21 foot points over an awning and below its top");
                if (wind % 90f == 0f)
                {
                    yield return CamShot($"T-sail-wind{wind:000}-side", root.position + root.right * 14f + Vector3.up * 3.5f, root.position + Vector3.up * 3f);
                    yield return CamShot($"T-sail-wind{wind:000}-high", OpenEye(root.position + Vector3.up * 4f, OpenDir(root.position), 16f, 8f), root.position + Vector3.up * 3f);
                }
            }
            EnvMan.instance.ResetDebugWind();
            Check(yaws.Max() - yaws.Min() > 90f, "the mast swung through the sweep", $"mast yaw {yaws.Min():0} to {yaws.Max():0} deg");
            Check(clashes == 0 && lowest >= awningTop + 0.1f, "the sail clears the awnings",
                $"sail foot never below {lowest:0.00} m (wind {lowestAt:0}); awnings top out at {awningTop:0.00} m; {clashes} foot points over an awning and below its top; reef {NjordKnarr.SailFootBefore:0.00} -> {NjordKnarr.SailFootAfter:0.00} m");

            Knarr.m_speed = Ship.Speed.Stop;
            Knarr.m_players.Remove(p);
            Knarr.m_body.isKinematic = false;
            yield return Sec(2f);
        }

        // ------------------------------------------------------------------------------------------ C

        IEnumerator PhaseC()
        {
            if (Knarr == null) { Result("NOTA", "cargo", "no Knarr from phase K"); yield break; }
            Inventory inv = HoldOf(Knarr);
            inv.RemoveAll();
            yield return Sec(1.2f);
            float empty = NjordShipSpeed.GetMaxSpeedForShip(Knarr);

            GameObject stone = ObjectDB.instance.GetItemPrefab("Stone");   // weight 2 each
            for (int i = 0; i < 20; i++) inv.AddItem(stone, 50);          // 1000 stone = 2000 kg, past CargoHeavyKg
            yield return Sec(1.2f);
            float heavy = NjordShipSpeed.GetMaxSpeedForShip(Knarr);
            float kg = NjordKnarr.HoldWeight(Knarr);

            inv.RemoveAll();
            for (int i = 0; i < 9; i++) inv.AddItem(stone, 50);           // 900 kg: half way from 300 to 1500
            yield return Sec(1.2f);
            float half = NjordShipSpeed.GetMaxSpeedForShip(Knarr);

            Check(Mathf.Abs(empty - 21f) < 0.05f, "empty hold: full cap", $"{empty:0.00} m/s");
            Check(Mathf.Abs(heavy - 21f * 0.7f) < 0.05f, "heavy hold: 70% cap", $"{heavy:0.00} m/s with {kg:0} kg");
            Check(Mathf.Abs(half - 21f * 0.85f) < 0.1f, "900 kg: 85% cap", $"{half:0.00} m/s");
            inv.RemoveAll();
            yield return Sec(1.2f);
        }

        // ------------------------------------------------------------------------------------------ R

        IEnumerator PhaseR()
        {
            if (Knarr == null) { Result("NOTA", "trade", "no Knarr from phase K"); yield break; }
            Player p = Player.m_localPlayer;
            Inventory pack = p.GetInventory();
            Inventory hold = HoldOf(Knarr);
            hold.RemoveAll();
            Give("Coins", 999);
            Check(NjordTrade.Prefab != null && ObjectDB.instance.GetItemPrefab(NjordTrade.GoodsPrefabName) != null && ZNetScene.instance.GetPrefab(NjordTrade.GoodsPrefabName) != null,
                "trade goods registered", "ObjectDB + ZNetScene");
            var shared = NjordTrade.Prefab.GetComponent<ItemDrop>().m_itemData.m_shared;
            Check(!shared.m_teleportable && shared.m_maxStackSize == 1 && Mathf.Approximately(shared.m_weight, 40f),
                "crates: 40 kg, no stacking, no portal", $"weight {shared.m_weight}, stack {shared.m_maxStackSize}, teleportable {shared.m_teleportable}, icon {shared.m_icons?.FirstOrDefault()?.name}, name '{Localization.instance.Localize(shared.m_name)}'");

            // Bought 3 km away (a far harbour).
            Vector3 trader = Knarr.transform.position + Right * 12f;
            Vector3 boughtAt = trader + new Vector3(3000f, 0f, 0f);
            int before = NjordTrade.Coins(p);
            bool ok = NjordTrade.Buy(p, boughtAt, 3, out string msg);
            Check(ok && NjordTrade.Coins(p) == before - 180 && CountPrefab(pack, NjordTrade.GoodsPrefabName) == 3, "buy 3 crates", $"{msg} coins {before} -> {NjordTrade.Coins(p)}");
            // And one bought right here.
            NjordTrade.Buy(p, trader, 1, out _);

            foreach (var crate in pack.GetAllItems().Where(NjordTrade.IsGoods).ToList())
            {
                hold.AddItem(crate.Clone());
                pack.RemoveItem(crate);
            }
            Check(CountPrefab(hold, NjordTrade.GoodsPrefabName) == 4, "4 crates in her hold", $"{CountPrefab(hold, NjordTrade.GoodsPrefabName)}");

            // A trader beside her.
            GameObject haldor = Spawn("Haldor", OnGround(Shore) + Vector3.up * 0.2f, Quaternion.identity);
            Trader t = haldor != null ? haldor.GetComponent<Trader>() : null;
            if (t == null) { Result("FAIL", "trader", "no Haldor"); yield break; }
            haldor.transform.position = trader;
            yield return Sec(2f);
            float dist = Vector3.Distance(Knarr.transform.position, t.transform.position);
            int expectFar = NjordTrade.Price(60, 3f, 0.8f, 0.6f, 4f), expectNear = NjordTrade.Price(60, 0f, 0.8f, 0.6f, 4f);
            Ship near = NjordTrade.KnarrNear(t.transform.position, out int crates, out int coins);
            Check(near == Knarr && crates == 4 && coins == 3 * expectFar + expectNear, "the trader sees her cargo",
                $"{crates} crates, {coins} coins (expected {3 * expectFar + expectNear} = 3 x {expectFar} + {expectNear}), {dist:0} m away");
            string hover = t.GetHoverText();
            Check(hover.Contains("sell the Knarr's trade goods"), "hover offers the sale", hover.Replace("\n", " | "));

            // Not while she is sailing.
            Knarr.m_body.linearVelocity = Knarr.transform.forward * 3f;
            Check(!NjordTrade.SellFromHold(Knarr, t.transform.position, out _, out _, out string why) && why.Contains("moored"), "refused while sailing", why);
            for (int i = 0; i < 30 && Knarr.m_body.linearVelocity.magnitude > 0.3f; i++) { Knarr.m_body.linearVelocity = Vector3.zero; yield return Sec(0.2f); }

            int mark = MessageMark();
            bool took = t.Interact(p, false, true);
            yield return Sec(1.5f);
            int coinsInHold = CountPrefab(hold, "Coins");
            Check(took && CountPrefab(hold, NjordTrade.GoodsPrefabName) == 0 && coinsInHold == 3 * expectFar + expectNear, "sold out of her hold",
                $"Interact {took}, crates left {CountPrefab(hold, NjordTrade.GoodsPrefabName)}, coins in hold {coinsInHold}; said: {string.Join(" / ", MessagesSince(mark))}");
            yield return CamShot("R-sold", OpenEye(t.transform.position, OpenDir(t.transform.position), 22f, 6f), (t.transform.position + Knarr.transform.position) / 2f);
            UnityEngine.Object.Destroy(haldor);
            hold.RemoveAll();

            // The cap: a crate carried 100 km fetches 4x, not 60x.
            NjordTrade.Buy(p, trader + new Vector3(100000f, 0f, 0f), 1, out _);
            var farCrate = pack.GetAllItems().FirstOrDefault(NjordTrade.IsGoods);
            int capped = farCrate != null ? NjordTrade.PriceFor(farCrate, trader) : -1;
            Check(capped == 240 && NjordTrade.Price(60, 100f, 0.8f, 0.6f, 4f) == 240, "the price is capped at 4x", $"100 km crate: {capped} coins (60 x 4 = 240)");
            if (farCrate != null) pack.RemoveItem(farCrate);

            // Out of range: a trader 60 m away does not see her.
            NjordTrade.Buy(p, trader, 1, out _);
            foreach (var crate in pack.GetAllItems().Where(NjordTrade.IsGoods).ToList()) { hold.AddItem(crate.Clone()); pack.RemoveItem(crate); }
            Vector3 flat = Right; flat.y = 0f; flat.Normalize();
            Ship farShip = NjordTrade.KnarrNear(Knarr.transform.position + flat * 60f, out int farCrates, out _);
            Ship nearShip = NjordTrade.KnarrNear(Knarr.transform.position + flat * 30f, out _, out _);
            Check(farShip == null && nearShip == Knarr, "only within 40 m", $"at 30 m: {(nearShip == Knarr ? "sees her" : "does not")}; at 60 m: {(farShip == null ? "does not" : $"sees {farCrates} crates")}");

            // Every trader buys: Hildir, the Bog Witch and the Harbourmaster, one crate each.
            foreach (string who in new[] { "Hildir", "BogWitch", "Njord_Harbourmaster" })
            {
                if (CountPrefab(hold, NjordTrade.GoodsPrefabName) == 0)
                {
                    NjordTrade.Buy(p, trader, 1, out _);
                    foreach (var crate in pack.GetAllItems().Where(NjordTrade.IsGoods).ToList()) { hold.AddItem(crate.Clone()); pack.RemoveItem(crate); }
                }
                GameObject npc = Spawn(who, trader, Quaternion.identity);
                Trader tr = npc != null ? npc.GetComponent<Trader>() : null;
                if (tr == null) { Result("FAIL", $"{who} buys trade goods", npc == null ? "no such prefab" : "no Trader"); if (npc != null) UnityEngine.Object.Destroy(npc); continue; }
                yield return Sec(1.5f);
                for (int i = 0; i < 30 && !NjordKnarrShop.IsMoored(Knarr); i++) { Knarr.m_body.linearVelocity = Vector3.zero; yield return Sec(0.2f); }
                string hv = tr.GetHoverText();
                int coins0 = CountPrefab(hold, "Coins");
                bool took2 = tr.Interact(p, false, true);
                yield return Sec(1.2f);
                Check(hv.Contains("sell the Knarr's trade goods") && took2 && CountPrefab(hold, NjordTrade.GoodsPrefabName) == 0 && CountPrefab(hold, "Coins") > coins0,
                    $"{who} buys trade goods", $"hover {(hv.Contains("sell the Knarr's trade goods") ? "offers" : "does not offer")} the sale, Interact {took2}, crates left {CountPrefab(hold, NjordTrade.GoodsPrefabName)}, coins {coins0} -> {CountPrefab(hold, "Coins")}");
                UnityEngine.Object.Destroy(npc);
                yield return Sec(0.5f);
            }
            hold.RemoveAll();
        }

        // ------------------------------------------------------------------------------------------ M

        IEnumerator PhaseM()
        {
            if (Knarr == null) { Result("NOTA", "shop", "no Knarr from phase K"); yield break; }
            Player p = Player.m_localPlayer;
            long me = p.GetPlayerID();
            Inventory pack = p.GetInventory();
            Container container = Knarr.GetComponentInChildren<Container>();
            Inventory hold = container.GetInventory();
            NjordKnarrNet net = NjordKnarrNet.Of(Knarr);
            ZDO zdo = Knarr.GetComponent<ZNetView>().GetZDO();
            hold.RemoveAll();
            pack.RemoveItem("$item_coins", NjordTrade.Coins(p));
            Give("Coins", 500);

            // We built her: as builder, set up the shop.
            hold.AddItem(ObjectDB.instance.GetItemPrefab("Bronze"), 10);
            var list = new NjordKnarrShop.PriceList { Open = true };
            list.Prices[new NjordKnarrShop.Ware("Bronze", 1)] = 25;
            net.RequestSetPrices(me, list);
            yield return Sec(0.5f);
            var read = NjordKnarrShop.Prices(Knarr);
            Check(read.Open && read.TryPrice(new NjordKnarrShop.Ware("Bronze", 1), out int pr) && pr == 25, "builder sets prices", zdo.GetString(NjordKnarrShop.KeyPrices));

            // Our own boat: refused.
            long n0 = NjordKnarrClient.NewNonce();
            net.RequestDeal(new NjordKnarrShop.Deal { Nonce = n0, Buyer = me, Prefab = "Bronze", Quality = 1, Count = 1, UnitPriceSeen = 25, CoinsHave = 500 });
            yield return Sec(0.5f);
            Check(NjordKnarrClient.LastAnswer.answer?.Reason == NjordKnarrShop.Reason.OwnBoat, "own boat refused", NjordKnarrClient.LastAnswer.answer?.Reason);

            // Hand her to another builder, so we are a buyer.
            long other = me + 7777;
            SetBuilder(Knarr, other);
            yield return Sec(0.3f);
            Check(!NjordKnarrShop.IsBuilder(Knarr, me), "we are now a buyer", $"creator {NjordKnarrShop.Builder(Knarr)}");
            bool access = (bool)HarmonyLib.AccessTools.Method(typeof(Container), "CheckAccess").Invoke(container, new object[] { me });
            Check(!access, "open shop locks her hold to the builder", $"CheckAccess(me) {access}");
            string hover = container.GetHoverText();
            Check(hover.Contains("browse her wares"), "hold hover offers the wares", hover.Replace("\n", " | "));

            for (int i = 0; i < 30 && !NjordKnarrShop.IsMoored(Knarr); i++) { Knarr.m_body.linearVelocity = Vector3.zero; yield return Sec(0.2f); }

            // Wrong price -> price_changed with the real one.
            long n1 = NjordKnarrClient.NewNonce();
            net.RequestDeal(new NjordKnarrShop.Deal { Nonce = n1, Buyer = me, Prefab = "Bronze", Quality = 1, Count = 2, UnitPriceSeen = 20, CoinsHave = 500 });
            yield return Sec(0.5f);
            var a1 = NjordKnarrClient.LastAnswer;
            Check(a1.nonce == n1 && !a1.answer.Ok && a1.answer.Reason == NjordKnarrShop.Reason.PriceChanged && a1.answer.UnitPrice == 25, "stale price -> price_changed",
                $"{a1.answer?.Reason} at {a1.answer?.UnitPrice}; pack coins {NjordTrade.Coins(p)} (untouched: {NjordTrade.Coins(p) == 500})");

            // The deal.
            int bronzeBefore = CountPrefab(pack, "Bronze");
            long n2 = NjordKnarrClient.NewNonce();
            net.RequestDeal(new NjordKnarrShop.Deal { Nonce = n2, Buyer = me, Prefab = "Bronze", Quality = 1, Count = 2, UnitPriceSeen = 25, CoinsHave = 500 });
            yield return Sec(0.8f);
            var a2 = NjordKnarrClient.LastAnswer;
            Check(a2.nonce == n2 && a2.answer.Ok, "deal settles", $"{a2.answer?.Reason} delivery {a2.answer?.Delivery?.Id}");
            Check(CountPrefab(pack, "Bronze") == bronzeBefore + 2 && NjordTrade.Coins(p) == 450, "buyer gets the goods and pays", $"bronze {bronzeBefore} -> {CountPrefab(pack, "Bronze")}, coins {NjordTrade.Coins(p)}");
            Check(CountPrefab(hold, "Bronze") == 8 && CountPrefab(hold, "Coins") == 50, "her hold: goods out, coins in", $"bronze {CountPrefab(hold, "Bronze")}, coins {CountPrefab(hold, "Coins")}");
            Check(NjordKnarrShop.OwedTo(Knarr, me).Count == 0, "acked: nothing owed", $"{NjordKnarrShop.OwedTo(Knarr, me).Count} owed rows");

            // The same nonce again.
            net.RequestDeal(new NjordKnarrShop.Deal { Nonce = n2, Buyer = me, Prefab = "Bronze", Quality = 1, Count = 2, UnitPriceSeen = 25, CoinsHave = 450 });
            yield return Sec(0.5f);
            Check(NjordKnarrClient.LastAnswer.answer?.Reason == NjordKnarrShop.Reason.Duplicate && CountPrefab(hold, "Bronze") == 8, "repeat nonce refused", NjordKnarrClient.LastAnswer.answer?.Reason);

            // More than she has.
            net.RequestDeal(new NjordKnarrShop.Deal { Nonce = NjordKnarrClient.NewNonce(), Buyer = me, Prefab = "Bronze", Quality = 1, Count = 9, UnitPriceSeen = 25, CoinsHave = 450 });
            yield return Sec(0.5f);
            Check(NjordKnarrClient.LastAnswer.answer?.Reason == NjordKnarrShop.Reason.SoldOut, "more than her stock refused", NjordKnarrClient.LastAnswer.answer?.Reason);

            // Under way.
            Knarr.m_body.linearVelocity = Knarr.transform.forward * 3f;
            net.RequestDeal(new NjordKnarrShop.Deal { Nonce = NjordKnarrClient.NewNonce(), Buyer = me, Prefab = "Bronze", Quality = 1, Count = 1, UnitPriceSeen = 25, CoinsHave = 450 });
            yield return Sec(0.2f);
            Check(NjordKnarrClient.LastAnswer.answer?.Reason == NjordKnarrShop.Reason.Sailing, "refused while sailing", NjordKnarrClient.LastAnswer.answer?.Reason);
            for (int i = 0; i < 30 && Knarr.m_body.linearVelocity.magnitude > 0.3f; i++) { Knarr.m_body.linearVelocity = Vector3.zero; yield return Sec(0.2f); }

            // The refusals not run above, each leaving her hold as it was (bronze 8, coins 50).
            {
                string Hold() => $"hold bronze {CountPrefab(hold, "Bronze")}, coins {CountPrefab(hold, "Coins")}";
                bool Same() => CountPrefab(hold, "Bronze") == 8 && CountPrefab(hold, "Coins") == 50;
                NjordKnarrShop.Deal Bronze(int count = 1, int seen = 25, int have = 450) =>
                    new NjordKnarrShop.Deal { Nonce = NjordKnarrClient.NewNonce(), Buyer = me, Prefab = "Bronze", Quality = 1, Count = count, UnitPriceSeen = seen, CoinsHave = have };
                string R() => NjordKnarrClient.LastAnswer.answer?.Reason;

                net.RequestDeal(Bronze(count: 0));
                yield return Sec(0.5f);
                Check(R() == NjordKnarrShop.Reason.Malformed && Same(), "a malformed deal is refused", $"{R()}; {Hold()}");

                var unpriced = Bronze(); unpriced.Prefab = "Wood";
                net.RequestDeal(unpriced);
                yield return Sec(0.5f);
                Check(R() == NjordKnarrShop.Reason.NotForSale && Same(), "no price = not for sale", $"{R()}; {Hold()}");

                net.RequestDeal(Bronze(have: 10));
                yield return Sec(0.5f);
                Check(R() == NjordKnarrShop.Reason.CoinsShort && Same(), "too few coins refused", $"{R()}; {Hold()}");

                container.SetInUse(true);
                net.RequestDeal(Bronze());
                yield return Sec(0.5f);
                container.SetInUse(false);
                Check(R() == NjordKnarrShop.Reason.InUse && Same(), "refused while her hold is open", $"{R()}; {Hold()}");

                // No room in her hold for the coins: take the coins out, fill every free slot.
                hold.RemoveItem("$item_coins", 50);
                GameObject woodPrefab = ObjectDB.instance.GetItemPrefab("Wood");
                while (hold.HaveEmptySlot()) hold.AddItem(woodPrefab, 50);
                net.RequestDeal(Bronze());
                yield return Sec(0.5f);
                bool bronzeBack = CountPrefab(hold, "Bronze") == 8;
                Check(R() == NjordKnarrShop.Reason.HoldFull && bronzeBack, "no room for the coins: refused, goods put back", $"{R()}; bronze {CountPrefab(hold, "Bronze")}");
                hold.RemoveItem(woodPrefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_name, CountPrefab(hold, "Wood"));
                hold.AddItem(ObjectDB.instance.GetItemPrefab("Coins"), 50);

                // The builder shuts the shop; a buyer is refused; the builder opens it again.
                SetBuilder(Knarr, me);
                net.RequestSetPrices(me, new NjordKnarrShop.PriceList { Open = false, Prices = { [new NjordKnarrShop.Ware("Bronze", 1)] = 25 } });
                yield return Sec(0.5f);
                SetBuilder(Knarr, other);
                net.RequestDeal(Bronze());
                yield return Sec(0.5f);
                Check(R() == NjordKnarrShop.Reason.Closed && Same() && !NjordKnarrShop.Prices(Knarr).Open, "a shut shop sells nothing", $"{R()}; {Hold()}");
                bool lockedShut = (bool)HarmonyLib.AccessTools.Method(typeof(Container), "CheckAccess").Invoke(container, new object[] { me });
                Check(lockedShut, "a shut shop's hold is open to all again", $"CheckAccess(me) {lockedShut}");
                SetBuilder(Knarr, me);
                net.RequestSetPrices(me, list);
                yield return Sec(0.5f);
                SetBuilder(Knarr, other);
                yield return Sec(0.3f);
            }

            // A full pack: the goods stay owed, the coins stay put, and Collect delivers them once.
            var stash = pack.GetAllItems().Select(i => i.Clone()).ToList();
            pack.RemoveItem(ObjectDB.instance.GetItemPrefab("Bronze").GetComponent<ItemDrop>().m_itemData.m_shared.m_name, CountPrefab(pack, "Bronze"));   // or the bronze stacks onto what we hold
            GameObject wood = ObjectDB.instance.GetItemPrefab("Wood");
            while (pack.HaveEmptySlot()) pack.AddItem(wood, 50);
            int coinsBefore = NjordTrade.Coins(p);
            long n3 = NjordKnarrClient.NewNonce();
            net.RequestDeal(new NjordKnarrShop.Deal { Nonce = n3, Buyer = me, Prefab = "Bronze", Quality = 1, Count = 1, UnitPriceSeen = 25, CoinsHave = coinsBefore });
            yield return Sec(0.8f);
            Check(NjordKnarrClient.LastAnswer.answer?.Ok == true && NjordKnarrShop.OwedTo(Knarr, me).Count == 1 && NjordTrade.Coins(p) == coinsBefore,
                "full pack: owed, nothing taken", $"owed {NjordKnarrShop.OwedTo(Knarr, me).Count}, coins {coinsBefore} -> {NjordTrade.Coins(p)}");
            pack.RemoveAll();
            foreach (var it in stash) pack.AddItem(it);
            int bronze2 = CountPrefab(pack, "Bronze");
            net.Claim();
            yield return Sec(0.8f);
            net.Claim();   // inside the cooldown: no second delivery
            yield return Sec(0.8f);
            Check(CountPrefab(pack, "Bronze") == bronze2 + 1 && NjordKnarrShop.OwedTo(Knarr, me).Count == 0, "collect delivers once",
                $"bronze {bronze2} -> {CountPrefab(pack, "Bronze")}, owed {NjordKnarrShop.OwedTo(Knarr, me).Count}, coins {NjordTrade.Coins(p)}");

            // The windows, for the owner's eyes.
            NjordKnarrShopPanel_Open(Knarr, false);
            yield return Sec(1f);
            yield return Shot("M-wares-panel", null, keepHud: true);

            // A buy from the panel at a price that moved: the line turns amber and the button asks to confirm.
            {
                var panel = typeof(Njord.HUD.NjordKnarrShopPanel);
                var amber = (System.Collections.IDictionary)HarmonyLib.AccessTools.Field(panel, "_amber").GetValue(null);
                int coinsA = NjordTrade.Coins(p), bronzeA = CountPrefab(pack, "Bronze");
                HarmonyLib.AccessTools.Method(panel, "SendDeal").Invoke(null, new object[] { new NjordKnarrShop.Ware("Bronze", 1), 1, 20 });
                for (int i = 0; i < 20 && amber.Count == 0; i++) yield return Sec(0.2f);
                bool isAmber = amber.Contains(new NjordKnarrShop.Ware("Bronze", 1));
                Check(isAmber && NjordTrade.Coins(p) == coinsA && CountPrefab(pack, "Bronze") == bronzeA, "price moved: the line turns amber",
                    $"amber {isAmber} at {(isAmber ? amber[new NjordKnarrShop.Ware("Bronze", 1)] : "-")}; pack untouched {NjordTrade.Coins(p) == coinsA && CountPrefab(pack, "Bronze") == bronzeA}");
                yield return Shot("M-amber", null, keepHud: true);
                HarmonyLib.AccessTools.Method(panel, "SendDeal").Invoke(null, new object[] { new NjordKnarrShop.Ware("Bronze", 1), 1, 25 });
                for (int i = 0; i < 20 && amber.Count > 0; i++) yield return Sec(0.2f);
                Check(!amber.Contains(new NjordKnarrShop.Ware("Bronze", 1)) && CountPrefab(pack, "Bronze") == bronzeA + 1 && NjordTrade.Coins(p) == coinsA - 25,
                    "confirming at the new price buys", $"bronze {bronzeA} -> {CountPrefab(pack, "Bronze")}, coins {coinsA} -> {NjordTrade.Coins(p)}");
            }
            Njord.HUD.NjordKnarrShopPanel.Close();
            SetBuilder(Knarr, me);
            yield return Sec(0.3f);
            NjordKnarrShopPanel_Open(Knarr, true);
            yield return Sec(1f);
            yield return Shot("M-seller-panel", null, keepHud: true);
            Njord.HUD.NjordKnarrShopPanel.Close();

            // A hull the Harbourmaster hands over (bought or the free first hull) goes through SpawnHull. The buyer must be her
            // builder, or a bought Knarr could never open her shop (README audit, 2026-11-22; DLL 745809f9 fixed it).
            foreach (string hullName in new[] { "Trailership", "Karve" })
            {
                Vector3 at = Knarr.transform.position + Knarr.transform.right * 40f;
                at.y = ZoneSystem.instance.m_waterLevel;
                Ship bought = NjordShipyard.SpawnHull(hullName, at, Knarr.transform.forward);
                yield return Sec(0.6f);
                Piece boughtPiece = bought != null ? bought.GetComponent<Piece>() : null;
                bool creatorIsMe = boughtPiece != null && boughtPiece.GetCreator() == me;
                bool shopBuilder = hullName != "Trailership" || (bought != null && NjordKnarrShop.IsBuilder(bought, me));
                bool zdoCreator = bought != null && bought.GetComponent<ZNetView>().GetZDO().GetLong(ZDOVars.s_creator, 0L) == me;
                Check(bought != null && creatorIsMe && shopBuilder && zdoCreator, $"a bought {hullName} has her buyer as builder",
                    bought == null ? "SpawnHull returned null" : $"piece creator {(boughtPiece != null ? boughtPiece.GetCreator() : -1)} (me {me}), ZDO creator ok {zdoCreator}, IsBuilder {shopBuilder}");
                if (bought != null) ZNetScene.instance.Destroy(bought.gameObject);   // removes the ZDO too, so no stray hull stays in the save
                yield return Sec(0.3f);
            }
        }

        // ------------------------------------------------------------------------------------------ V

        /// <summary>A Trailership already in a world (placed under 2.0.9 or by a command: a ZDO with vanilla's hash and
        /// none of the Knarr's keys) loads as the Knarr. The ZDO is made bare here, the way an old world holds it, and
        /// ZNetScene builds it from the prefab table like any saved object.</summary>
        IEnumerator PhaseV()
        {
            if (!HaveWater) { Result("NOTA", "old Trailership", "no water found in phase W"); yield break; }
            // Beside the Knarr from phase K (the player is aboard her), so the zone is loaded.
            Vector3 at = (Knarr != null ? Knarr.transform.position : Shore) + Fwd * 25f;
            at.y = ZoneSystem.instance.m_waterLevel;
            int hash = "Trailership".GetStableHashCode();
            ZDO zdo = ZDOMan.instance.CreateNewZDO(at, hash);
            zdo.Persistent = true;
            zdo.SetPrefab(hash);
            ZNetView view = null;
            for (int i = 0; i < 40 && view == null; i++) { yield return Sec(0.25f); view = ZNetScene.instance.FindInstance(zdo); }
            Ship old = view != null ? view.GetComponent<Ship>() : null;
            Check(old != null && NjordKnarr.IsKnarr(old), "an old Trailership loads as the Knarr", view == null ? "no instance built from the ZDO" : $"mark {NjordKnarr.IsKnarr(old)}, prefab {view.GetPrefabName()}");
            if (old != null)
            {
                yield return Sec(2f);
                Inventory inv = old.GetComponentInChildren<Container>()?.GetInventory();
                Check(inv != null && inv.GetWidth() == 8 && inv.GetHeight() == 5 && old.transform.Find("ship/visual/Customize") != null && SailClothName(old) != "NULL",
                    "she is whole: deck, hold 8x5, sail", $"hold {inv?.GetWidth()}x{inv?.GetHeight()}, deck {(old.transform.Find("ship/visual/Customize") != null)}, sail {SailClothName(old)}");
                ZNetScene.instance.Destroy(old.gameObject);
            }

            // The name comes from the config.
            string was = NjordConfig.Knarr_Name.Value;
            NjordConfig.Knarr_Name.Value = "Byrding";
            NjordKnarr.AddWords(Localization.instance);
            string renamed = Localization.instance.Localize("$njord_knarr");
            NjordConfig.Knarr_Name.Value = was;
            NjordKnarr.AddWords(Localization.instance);
            Check(renamed == "Byrding" && Localization.instance.Localize("$njord_knarr") == was, "Knarr_Name renames her", $"'{renamed}', then back to '{Localization.instance.Localize("$njord_knarr")}'");
        }

        /// <summary>Piece.SetCreator only writes while the creator is still 0 (Piece.cs:429), so a test that hands a
        /// hull to someone else writes the field and the ZDO itself.</summary>
        static void SetBuilder(Ship s, long id)
        {
            Piece piece = s.GetComponent<Piece>();
            piece.m_creator = id;
            s.GetComponent<ZNetView>().GetZDO().Set(ZDOVars.s_creator, id);
        }

        static void NjordKnarrShopPanel_Open(Ship s, bool builder)
        {
            Player p = Player.m_localPlayer;
            Vector3 at = s.transform.position + Vector3.up * 2f;
            p.transform.position = at; p.m_body.position = at;
            Njord.HUD.NjordKnarrShopPanel.Open(s, builder);
        }
    }
}
