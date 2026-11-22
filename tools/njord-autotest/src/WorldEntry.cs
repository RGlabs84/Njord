// Into a single-player world without the menus, onto open water near the spawn, and the player helpers every phase uses.
// Copied from Sailwright's tools/sailwright-autotest (ported from ThunderFeet's tools/thunderfeet-autotest/src/WorldEntry.cs; FindWater replaces its FindCorridor.
using System;
using System.Collections;
using System.Linq;
using Splatform;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        /// <summary>A point on open water (at sea level), the shore the player stands on, and the direction from shore to sea.</summary>
        static Vector3 Sea, Shore, Fwd;
        static bool HaveWater;

        static PlayerProfile EnsureCharacter()
        {
            var profile = new PlayerProfile(CharacterFile, FileHelpers.FileSource.Local);
            if (!profile.Load())
            {
                profile = new PlayerProfile(CharacterFile, FileHelpers.FileSource.Local);
                profile.SetName("Njordtester");
            }
            profile.m_firstSpawn = false;
            profile.Save();
            return profile;
        }

        IEnumerator PhaseA()
        {
            const string guid = "wubarrk.njord";
            bool loaded = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(guid);
            Check(loaded, "plugin loaded", loaded ? guid + " " + BepInEx.Bootstrap.Chainloader.PluginInfos[guid].Metadata.Version : "not in Chainloader.PluginInfos");
            bool jotunn = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.jotunn.jotunn");
            Check(!jotunn, "no Jotunn in this profile", jotunn ? "Jotunn is loaded: the no-Jotunn claim is not being tested" : "Njord runs without Jotunn");
            yield break;
        }

        IEnumerator EnterWorld()
        {
            inWorld = false;
            var profile = EnsureCharacter();
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);
            SaveSystem.ClearWorldListCache(true);

            global::World world;
            if (SaveSystem.TryGetSaveByName(WorldName, SaveDataType.World, out var save) && !save.IsDeleted)
            {
                world = global::World.LoadWorld(save);
                if (world.m_dataError != global::World.SaveDataError.None)
                {
                    Result("FAIL", "load world", $"{WorldName}: data error {world.m_dataError}");
                    yield break;
                }
            }
            else
            {
                world = new global::World(WorldName, WorldSeed) { m_fileSource = FileHelpers.FileSource.Local };
                SaveSystem.SetSaveNumber(0u);
                world.SaveWorldFWLData(DateTime.Now);
                Log($"world {WorldName} created (seed {WorldSeed})");
            }

            FejdStartup.instance.m_world = world;
            ZNet.m_onlineBackend = OnlineBackendType.Steamworks;
            ZNet.SetServer(true, false, false, world.m_name, "", world);
            ZNet.ResetServerHost();
            FejdStartup.instance.LoadMainScene();

            float t0 = Time.realtimeSinceStartup;
            yield return WaitFor(() => Player.m_localPlayer != null && ZoneSystem.instance != null && ZoneSystem.instance.IsActiveAreaLoaded()
                                       && !Player.m_localPlayer.IsTeleporting(), 900f);
            if (!waitOk)
            {
                Result("FAIL", "spawn", "no player in a loaded world within 900 s");
                yield break;
            }
            Result("PASS", "spawn", $"player in the world after {Time.realtimeSinceStartup - t0:0} s");
            yield return Sec(8f);

            Player p = Player.m_localPlayer;
            p.SetGodMode(true);
            p.SetGhostMode(true);
            yield return FindWater();
            inWorld = Player.m_localPlayer != null;
        }

        /// <summary>Open water at least 4 m deep within 600 m of the spawn, with dry land within 40 m of it. The player is moved to
        /// that shore, facing the sea, so ships spawn afloat in front of the camera.</summary>
        IEnumerator FindWater()
        {
            Player p = Player.m_localPlayer;
            Vector3 start = p.transform.position;
            float water = ZoneSystem.instance.m_waterLevel;
            HaveWater = false;
            // WorldGenerator answers without loaded zones, so the search can look far beyond the active area.
            float H(Vector3 q) => WorldGenerator.instance.GetHeight(q.x, q.z);
            // OPEN water, not a river: every point 40 m around the spot at least 3 m deep, so a ship can sail from it
            // (2026-11-21: in a river the Knarr ran up the bank inside 20 s and every picture showed trees).
            bool Open(Vector3 c)
            {
                if (H(c) > water - 4f) return false;
                for (int j = 0; j < 12; j++)
                {
                    float b = j * Mathf.PI / 6f;
                    foreach (float rr in new[] { 20f, 40f })
                        if (H(c + new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * rr) > water - 3f) return false;
                }
                return true;
            }
            foreach (float r in new[] { 40f, 80f, 140f, 220f, 320f, 450f, 600f, 800f, 1000f, 1300f, 1600f })
            {
                for (int k = 0; k < 24 && !HaveWater; k++)
                {
                    float a = k * Mathf.PI / 12f;
                    Vector3 c = start + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                    if (!Open(c)) continue;
                    // walk back toward the spawn for the shore
                    Vector3 dir = (start - c); dir.y = 0f; dir.Normalize();
                    for (float s = 4f; s <= 160f; s += 2f)
                    {
                        Vector3 q = c + dir * s;
                        if (H(q) > water + 0.6f) { HaveWater = true; Shore = q; Sea = c; Fwd = -dir; break; }
                    }
                }
                if (HaveWater) break;
            }
            if (!HaveWater) { Result("FAIL", "water", $"no open water with a shore within 1600 m of {V(start)}"); yield break; }

            Vector3 at = new Vector3(Shore.x, H(Shore) + 0.5f, Shore.z);
            if (!p.TeleportTo(at, Quaternion.LookRotation(Fwd), false))
            {
                yield return Sec(2.5f);
                p.TeleportTo(at, Quaternion.LookRotation(Fwd), false);
            }
            yield return null;
            yield return WaitFor(() => !p.IsTeleporting() && ZoneSystem.instance.IsActiveAreaLoaded(), 180f);
            yield return Sec(4f);
            Sea.y = water;
            Face(Fwd);
            Result("PASS", "water", $"shore {V(p.transform.position)}, sea {V(Sea)} ({Vector3.Distance(p.transform.position, Sea):0} m out), depth {water - H(Sea):0.0} m");
        }

        // ------------------------------------------------------------------------------------------ helpers

        internal static string V(Vector3 v) => $"({v.x.ToString("0.0", IC)}, {v.y.ToString("0.0", IC)}, {v.z.ToString("0.0", IC)})";

        static float Ground(Vector3 p) => ZoneSystem.instance.GetGroundHeight(p);

        static Vector3 OnGround(Vector3 p) => new Vector3(p.x, Ground(p), p.z);

        static void Face(Vector3 dir)
        {
            Player p = Player.m_localPlayer;
            if (p == null || dir.sqrMagnitude < 1e-6f) return;
            var flat = new Vector3(dir.x, 0f, dir.z).normalized;
            p.m_lookYaw = Quaternion.LookRotation(flat);
            p.m_lookPitch = 0f;
            p.SetLookDir(flat);
            p.transform.rotation = Quaternion.LookRotation(flat);
        }

        /// <summary>Puts the player at a point standing still, facing a direction (no teleport cooldown: same zone).</summary>
        static IEnumerator PlaceAt(Vector3 at, Vector3 facing)
        {
            Player p = Player.m_localPlayer;
            // stand ON whatever is there (a floor laid over the terrain), not inside it
            int solid = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
            at = Physics.Raycast(new Vector3(at.x, Ground(at) + 4f, at.z), Vector3.down, out RaycastHit hit, 8f, solid, QueryTriggerInteraction.Ignore)
                ? hit.point + Vector3.up * 0.2f
                : OnGround(at) + Vector3.up * 0.2f;
            p.transform.position = at;
            p.m_body.position = at;
            p.m_body.linearVelocity = Vector3.zero;
            p.m_currentVel = Vector3.zero;
            Face(facing);
            yield return Sec(0.6f);
            yield return WaitFor(() => p.IsOnGround(), 3f);
            Face(facing);
        }

        static GameObject Spawn(string prefabName, Vector3 pos, Quaternion rot)
        {
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabName) : null;
            if (prefab == null) return null;
            return UnityEngine.Object.Instantiate(prefab, pos, rot);
        }

        static GameObject PlacePiece(string prefabName, Vector3 pos, Quaternion rot)
        {
            GameObject go = Spawn(prefabName, pos, rot);
            if (go == null) return null;
            Piece piece = go.GetComponent<Piece>();
            Player p = Player.m_localPlayer;
            try
            {
                if (piece != null && p != null)
                    piece.SetCreator(p.GetPlayerID(), PlatformManager.DistributionPlatform.LocalUser.PlatformUserID);
                go.GetComponent<WearNTear>()?.OnPlaced();
            }
            catch (Exception e) { Log("SetCreator: " + e.Message); }
            return go;
        }
    }
}
