// NjordAutoTest phases. S = survey of the Trailership (what vanilla ships, before Njord finishes it).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        static Vector3 Right => Vector3.Cross(Vector3.up, Fwd).normalized;

        static Ship Longship, Trader;

        static Ship SpawnShip(string prefab, float side, float outward, bool built)
        {
            Vector3 pos = Sea + Right * side + Fwd * outward;
            pos.y = ZoneSystem.instance.m_waterLevel + 0.5f;
            Quaternion rot = Quaternion.LookRotation(Right);
            GameObject go = built ? PlacePiece(prefab, pos, rot) : Spawn(prefab, pos, rot);
            return go != null ? go.GetComponent<Ship>() : null;
        }

        static void Daylight()
        {
            if (EnvMan.instance == null) return;
            EnvMan.instance.m_debugTimeOfDay = true;
            EnvMan.instance.m_debugTime = 0.5f;
        }

        /// <summary>A picture from a free camera: GameCamera paused, the main camera placed and aimed, then handed back.</summary>
        static IEnumerator CamShot(string name, Vector3 eye, Vector3 target)
        {
            GameCamera gc = GameCamera.instance;
            Camera cam = gc != null ? gc.GetComponent<Camera>() : Camera.main;
            if (cam == null) { Log("CamShot: no camera"); yield break; }
            if (gc != null) gc.enabled = false;
            cam.transform.position = eye;
            cam.transform.LookAt(target);
            yield return Sec(0.8f);
            yield return Shot(name);
            if (gc != null) gc.enabled = true;
        }

        /// <summary>Ship.m_sailCloth is a MagicaCloth (MagicaClothV2.dll, not in libs-Tools): read it as a plain Component.</summary>
        static string SailClothName(Ship s)
        {
            var c = HarmonyLib.AccessTools.Field(typeof(Ship), "m_sailCloth")?.GetValue(s) as Component;
            return c != null ? $"{c.GetType().Name} on {c.name}" : "NULL";
        }

        static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (Transform x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>Every renderer, collider and component that matters on one ship, written to survey-&lt;label&gt;.txt.
        /// Returns (active renderers, with no mesh, with a missing material slot).</summary>
        static (int, int, int) Survey(Ship s, string label)
        {
            var sb = new StringBuilder();
            Rigidbody rb = s.GetComponent<Rigidbody>();
            sb.AppendLine($"== {label} ({s.name}) at {V(s.transform.position)}");
            sb.AppendLine($"rigidbody mass {rb?.mass} drag {rb?.linearDamping} angDrag {rb?.angularDamping} com {V(rb != null ? rb.centerOfMass : Vector3.zero)}");
            sb.AppendLine($"Ship: hasSail {s.m_hasSail} sailForceFactor {s.m_sailForceFactor} sailForceOffset {s.m_sailForceOffset} backwardForce {s.m_backwardForce} " +
                          $"stearForce {s.m_stearForce} rudderSpeed {s.m_rudderSpeed} force {s.m_force} waterLevelOffset {s.m_waterLevelOffset} " +
                          $"sailObject {s.m_sailObject?.name} mastObject {s.m_mastObject?.name} rudderObject {s.m_rudderObject?.name} " +
                          $"controlGuiPos {(s.m_controlGuiPos != null ? s.m_controlGuiPos.name : "NULL")} sailCloth {SailClothName(s)} " +
                          $"furled {(s.m_sailFurledPosition != null ? "set" : "NULL")} unfurled {(s.m_sailUnfurledPosition != null ? "set" : "NULL")}");
            ShipControlls sc = s.GetComponentInChildren<ShipControlls>(true);
            sb.AppendLine($"ShipControlls: {(sc == null ? "NONE" : PathOf(sc.transform, s.transform))} attachPoint {(sc?.m_attachPoint != null ? PathOf(sc.m_attachPoint, s.transform) : "NULL")} anim {sc?.m_attachAnimation} detachOffset {V(sc != null ? sc.m_detachOffset : Vector3.zero)}");
            Piece pc = s.GetComponent<Piece>();
            if (pc != null)
            {
                string res = string.Join(", ", pc.m_resources.Select(r => $"{r.m_resItem?.name} x{r.m_amount}"));
                sb.AppendLine($"Piece: name '{pc.m_name}' -> '{Localization.instance.Localize(pc.m_name)}', description '{pc.m_description}', icon {pc.m_icon?.name}, station {pc.m_craftingStation?.name}, resources [{res}], category {pc.m_category}, enabled {pc.m_enabled}");
            }
            foreach (Container c in s.GetComponentsInChildren<Container>(true))
                sb.AppendLine($"Container {PathOf(c.transform, s.transform)}: '{c.m_name}' {c.m_width}x{c.m_height}");
            WearNTear w = s.GetComponent<WearNTear>();
            if (w != null) sb.AppendLine($"WearNTear: health {w.m_health} new {w.m_new?.name} worn {w.m_worn?.name} broken {w.m_broken?.name}");
            foreach (var tbl in new[] { "Hammer" })
            {
                GameObject hammer = ObjectDB.instance.GetItemPrefab(tbl);
                var pt = hammer?.GetComponent<ItemDrop>()?.m_itemData.m_shared.m_buildPieces;
                bool inTable = pt != null && pt.m_pieces.Any(x => x != null && x.name == s.name.Replace("(Clone)", ""));
                sb.AppendLine($"in the {tbl} piece table: {inTable}");
            }

            int active = 0, noMesh = 0, noMat = 0;
            sb.AppendLine("-- renderers (active ones first)");
            foreach (Renderer r in s.GetComponentsInChildren<Renderer>(true).OrderBy(r => r.gameObject.activeInHierarchy ? 0 : 1))
            {
                bool on = r.gameObject.activeInHierarchy && r.enabled;
                Mesh m = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                bool needsMesh = r is MeshRenderer || r is SkinnedMeshRenderer;
                var mats = r.sharedMaterials;
                int nullMats = mats.Count(x => x == null);
                if (on)
                {
                    active++;
                    if (needsMesh && m == null) noMesh++;
                    if (nullMats > 0 || mats.Length == 0) noMat++;
                }
                string matText = string.Join(", ", mats.Select(x => x == null ? "NULL" : $"{x.name} [{x.shader?.name}]"));
                sb.AppendLine($"{(on ? "ON " : "off")} {r.GetType().Name,-24} {PathOf(r.transform, s.transform)} mesh {(needsMesh ? (m == null ? "NULL" : $"{m.name} ({m.vertexCount} v)") : "-")} mats [{matText}] bounds {V(r.bounds.size)}");
            }
            sb.AppendLine("-- colliders");
            foreach (Collider c in s.GetComponentsInChildren<Collider>(true))
            {
                string extra = c is MeshCollider mc ? $" mesh {(mc.sharedMesh == null ? "NULL" : mc.sharedMesh.name)}" : "";
                sb.AppendLine($"{(c.enabled && c.gameObject.activeInHierarchy ? "ON " : "off")} {c.GetType().Name,-16} {PathOf(c.transform, s.transform)} trigger {c.isTrigger} layer {LayerMask.LayerToName(c.gameObject.layer)}{extra}");
            }
            sb.AppendLine("-- lights");
            foreach (Light l in s.GetComponentsInChildren<Light>(true))
                sb.AppendLine($"{(l.enabled && l.gameObject.activeInHierarchy ? "ON " : "off")} {PathOf(l.transform, s.transform)} range {l.range} intensity {l.intensity} colour {l.color}");
            File.WriteAllText(Path.Combine(Out, $"survey-{label}.txt"), sb.ToString());
            return (active, noMesh, noMat);
        }

        /// <summary>
        /// The direction from <paramref name="target"/> with the lowest ground along a 40 m line: open water if there is
        /// any. The first runs stood the camera on the river bank and photographed leaves.
        /// </summary>
        static Vector3 OpenDir(Vector3 target, float dist = 40f)
        {
            Vector3 best = Fwd; float bestH = float.MaxValue;
            for (int k = 0; k < 36; k++)
            {
                float a = k * Mathf.PI / 18f;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float h = float.MinValue;
                for (float r = 6f; r <= dist; r += 4f)
                {
                    Vector3 q = target + d * r;
                    h = Mathf.Max(h, WorldGenerator.instance.GetHeight(q.x, q.z));
                }
                if (h < bestH) { bestH = h; best = d; }
            }
            return best;
        }

        /// <summary>An eye at a distance in an open direction, kept well above any ground (and so the trees) under it.</summary>
        static Vector3 OpenEye(Vector3 target, Vector3 dir, float dist, float height)
        {
            Vector3 eye = target + dir * dist + Vector3.up * height;
            float ground = float.MinValue;
            for (float r = 4f; r <= dist; r += 4f)
            {
                Vector3 q = target + dir * r;
                ground = Mathf.Max(ground, WorldGenerator.instance.GetHeight(q.x, q.z));
            }
            eye.y = Mathf.Max(eye.y, ground + 22f);
            return eye;
        }

        static IEnumerator Portraits(Ship s, string label)
        {
            Vector3 c = s.transform.position + Vector3.up * 3f;
            Vector3 open = OpenDir(c);
            Vector3 left = Quaternion.Euler(0f, -35f, 0f) * open, right = Quaternion.Euler(0f, 35f, 0f) * open;
            Vector3 fwd = s.transform.forward; fwd.y = 0f; fwd.Normalize();
            yield return CamShot($"S-{label}-open", OpenEye(c, open, 28f, 7f), c);
            yield return CamShot($"S-{label}-open-left", OpenEye(c, left, 24f, 9f), c);
            yield return CamShot($"S-{label}-open-right", OpenEye(c, right, 24f, 9f), c);
            yield return CamShot($"S-{label}-above", c + Vector3.up * 30f - fwd * 6f, c);
            yield return CamShot($"S-{label}-deck", c - fwd * 7f + Vector3.up * 4f, c + fwd * 4f - Vector3.up * 2f);
        }

        // ------------------------------------------------------------------------------------------ S

        IEnumerator PhaseS()
        {
            if (!HaveWater) { Result("NOTA", "fleet", "no water found in phase W"); yield break; }
            Daylight();
            yield return PlaceAt(Shore, Fwd);
            Longship = SpawnShip("VikingShip", -20f, 16f, true);
            Trader = SpawnShip("Trailership", 20f, 16f, true);
            Check(Longship != null, "Longship spawned", Longship != null ? V(Longship.transform.position) : "VikingShip prefab missing");
            Check(Trader != null, "Trailership spawned", Trader != null ? V(Trader.transform.position) : "Trailership prefab missing");
            if (Trader == null) yield break;
            yield return Sec(8f);

            foreach (var (s, label) in new[] { (Longship, "Longship"), (Trader, "Trailership") })
            {
                if (s == null) continue;
                var (active, noMesh, noMat) = Survey(s, label);
                Result("INFO", $"{label} renderers", $"{active} active, {noMesh} with no mesh, {noMat} with a missing material (survey-{label}.txt)");
                Result("INFO", $"{label} afloat", $"y {s.transform.position.y - ZoneSystem.instance.m_waterLevel:0.00} above water, tilt {Vector3.Angle(s.transform.up, Vector3.up):0} deg");
            }

            Vector3 mid = (Longship.transform.position + Trader.transform.position) / 2f;
            yield return CamShot("S-both", OpenEye(mid, OpenDir(mid, 50f), 50f, 14f), mid + Vector3.up * 3f);
            yield return Portraits(Trader, "Trailership");
            yield return Portraits(Longship, "Longship");

            // The helm: stand by it and take the controls the way a player does.
            Player p = Player.m_localPlayer;
            ShipControlls sc = Trader.GetComponentInChildren<ShipControlls>(true);
            if (sc == null) { Result("FAIL", "helm", "no ShipControlls"); yield break; }
            p.SetGhostMode(false);
            Vector3 stand = sc.transform.position + Vector3.up * 0.6f;
            p.transform.position = stand; p.m_body.position = stand; p.m_body.linearVelocity = Vector3.zero;
            yield return Sec(1.5f);
            // Vanilla ShipControlls.Interact refuses unless every one of these holds, so a failure names the one that did not
            // (2026-11-22: this check failed twice running with only "Interact False" to go on).
            string Probe()
            {
                Ship on = p.GetStandingOnShip();
                return $"standing on {(on == null ? "nothing" : on == Trader ? "this ship" : on.name)}, ship volumes {p.InNumShipVolumes}, on ground {p.IsOnGround()}, " +
                       $"ground body {(p.m_lastGroundBody != null ? p.m_lastGroundBody.name : "none")}, encumbered {p.IsEncumbered()}, " +
                       $"helm distance {Vector3.Distance(p.transform.position, sc.m_attachPoint.position):0.00} of {sc.m_maxUseRange}, " +
                       $"ship owner {Trader.GetComponent<ZNetView>().GetZDO().GetOwner()} (this session {ZDOMan.GetSessionID()}, owns {Trader.GetComponent<ZNetView>().IsOwner()}), " +
                       $"recorded helm user {Trader.GetComponent<ZNetView>().GetZDO().GetLong(ZDOVars.s_user, 0L)}";
            }
            // Wait for the hull to have an owner first. The portraits above move the camera far away, vanilla's 2 s ownership
            // sweep (ZDOMan.ReleaseNearbyZDOS) leaves her ownerless, and ShipControlls.Interact asks the OWNER for control: with
            // none, nobody answers. A player walking up to a helm never races that sweep; the test did (failed 2 of 3 full runs
            // 2026-12-07 with "ship owner 0", passed whenever the session owned her).
            ZNetView tv = Trader.GetComponent<ZNetView>();
            float ownWait = 0f;
            while (tv.GetZDO().GetOwner() == 0L && ownWait < 4f) { yield return Sec(0.25f); ownWait += 0.25f; }
            string before = Probe() + $", waited {ownWait:0.00} s for an owner";
            int mark = ErrorWatch.Mark();
            bool took = false;
            try { took = sc.Interact(p, false, false); }
            catch (Exception e) { Result("FAIL", "helm interact threw", e.Message); }
            yield return Sec(2f);
            var errs = ErrorWatch.Since(mark);
            Result(p.IsAttached() && errs.Count == 0 ? "PASS" : "FAIL", "survey: take the helm",
                $"Interact {took}, attached {p.IsAttached()}, controlling {(p.GetControlledShip() == Trader)}, player at {V(Trader.transform.InverseTransformPoint(p.transform.position))} in ship space, {errs.Count} error line(s){(errs.Count > 0 ? ": " + Short(errs[0]) : "")}; before Interact: {before}");
            if (!p.IsAttached())
            {
                // Diagnostic only (the result above stands): is it the FIRST request on a fresh hull that is lost? Phase K needs a
                // second press too.
                string again = Probe();
                bool took2 = false;
                try { took2 = sc.Interact(p, false, false); } catch (Exception e) { Log("second press threw: " + e.Message); }
                yield return Sec(2f);
                Result("INFO", "survey: second press at the helm", $"attached {p.IsAttached()}, Interact {took2}; before it: {again}");
            }
            yield return Shot("S-helm-view", null, keepHud: true);

            // Sail: Full ahead for 15 s, then astern (paddle) for 10 s.
            float top = 0f;
            Trader.m_speed = Ship.Speed.Full;
            for (float t = 0; t < 15f; t += 0.5f)
            {
                Trader.m_speed = Ship.Speed.Full;
                top = Mathf.Max(top, Vector3.Dot(Trader.m_body.linearVelocity, Trader.transform.forward));
                yield return Sec(0.5f);
            }
            yield return Shot("S-full-ahead", null, keepHud: true);
            Result("INFO", "full ahead 15 s", $"top forward speed {top:0.00} m/s, speed setting {Trader.m_speed}, wind {EnvMan.instance.GetWindIntensity():0.00}");
            float back = 0f;
            for (float t = 0; t < 10f; t += 0.5f)
            {
                Trader.m_speed = Ship.Speed.Back;
                back = Mathf.Min(back, Vector3.Dot(Trader.m_body.linearVelocity, Trader.transform.forward));
                yield return Sec(0.5f);
            }
            Result("INFO", "astern 10 s", $"top backward speed {-back:0.00} m/s");
            Trader.m_speed = Ship.Speed.Stop;
            if (p.IsAttached()) p.AttachStop();
            p.SetGhostMode(true);
            yield return Sec(1f);
            ClearSurveyBoats();
        }

        /// <summary>Phase S's two boats are spawned at the same fixed spots phase K uses (SpawnShip: Sea + Right*side + Fwd*outward),
        /// so leaving them made K's boats land exactly on top of them: two Longships and two Knarrs stacked, shoving each other
        /// apart, two hulls counting the player aboard (seen in the 2026-11-22 runs). Removed with their ZDOs, so none stays in the save.</summary>
        static void ClearSurveyBoats()
        {
            foreach (Ship s in new[] { Longship, Trader })
                if (s != null && ZNetScene.instance != null) ZNetScene.instance.Destroy(s.gameObject);
            Longship = null;
            Trader = null;
        }
    }
}
