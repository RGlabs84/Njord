using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using System.Collections;
using BepInEx.Bootstrap;
using System.Reflection;
using Njord.Core;
using Njord.Patches;
using Njord.HUD;

namespace Njord
{
    [BepInPlugin("wubarrk.njord", "Njord", ModVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string ModVersion = "1.3.2";

        internal static Plugin Instance;
        internal static Harmony Harmony;
        internal static ManualLogSource Log;

        public static ConfigEntry<float> HudPositionX;
        public static ConfigEntry<float> HudPositionY;
        public static ConfigEntry<bool>  HudEnabledByUser;

        public static bool OdinShipDetected { get; private set; } = false;
        public static bool OdinShipPlusDetected { get; private set; } = false;

        private bool _hudCreated = false;

        private void Awake()
        {
            Instance = this;
            Log      = Logger;

            // Startup log
            NjordDebug.Startup();

            Log.LogInfo("The sea stirs. The runes awaken.");

            OdinShipDetected = Chainloader.PluginInfos.ContainsKey("marlthon.OdinShip");
            OdinShipPlusDetected = Chainloader.PluginInfos.ContainsKey("marlthon.OdinShipPlus");

            if (OdinShipDetected || OdinShipPlusDetected)
            {
                Log.LogInfo($"Njord smiles upon the shipwrights: OdinShip{(OdinShipPlusDetected ? "Plus" : "")} detected! Taking the helm.");
            }
            else
            {
                Log.LogInfo("Njord watches the waves: OdinShip not detected. We sail on.");
            }

            // Bind config
            NjordConfig.Bind();

            HudPositionX     = Config.Bind("HUD", "HudPositionX", 40f,  "Njord HUD X position.");
            HudPositionY     = Config.Bind("HUD", "HudPositionY", 200f, "Njord HUD Y position.");
            HudEnabledByUser = Config.Bind("HUD", "HudEnabled", true,   "If false, Njord HUD is hidden (F7 toggles).");
            // Harmony patches
            Harmony = new Harmony("wubarrk.njord");
            NjordPatchCaller.ApplyPatches();

            // HUD system
            NjordHudManager.Initialize();

            RegisterConsoleCommands();

            // Help confirm at startup that console commands (including the VFX dump command)
            // have been registered in the running plugin. This log helps verify the running
            // DLL is the rebuilt one and that `njord.dumpvfx` should be available in-game.
            if (NjordConfig.Debug_Enable.Value)
            {
                Log.LogInfo("Njord console commands registered (including njord.dumpvfx).");
                try
                {
                    var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                    Log.LogInfo($"Njord DLL version: {ver}");
                }
                catch { }
            }
            Log.LogInfo("Njord, god of the sea, obeys your command.");
        }

        private void Update()
        {
            // Create HUD once ZNet is ready
            if (!_hudCreated && ZNet.instance != null)
            {
                _hudCreated = true;
                NjordHudManager.CreateHud();
            }

            if (Input.GetKeyDown(KeyCode.F7))
            {
                HudEnabledByUser.Value = !HudEnabledByUser.Value;
            }
        }

        private void OnGUI()
        {
            NjordHudManager.OnGUI();
        }

        private void RegisterConsoleCommands()
        {
            ConsoleCommand("njord.dumpvfx", args =>
            {
                try
                {
                    NjordRuneSpriteTrail.DumpEmitters();
                    try { NjordRunePiggyback.DumpEmitters(); } catch { }
                    Log.LogInfo("Njord: dumped VFX emitter state to Njord debug log.");
                    try { MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft, "Njord: VFX dump written to log."); } catch { }
                }
                catch (System.Exception ex)
                {
                    Log.LogWarning($"njord.dumpvfx failed: {ex.Message}");
                }
            });

            ConsoleCommand("njord.vfx.orientation", args =>
            {
                try
                {
                    if (args.Length < 1) { Log.LogInfo("Usage: njord.vfx.orientation <flat|flatinv|upright|camera>"); return; }
                    var mode = args[0].ToLowerInvariant();
                    switch (mode)
                    {
                        case "flat": NjordRunePiggyback_SetOrientation("Flat"); break;
                        case "flatinv": NjordRunePiggyback_SetOrientation("FlatInverted"); break;
                        case "upright": NjordRunePiggyback_SetOrientation("Upright"); break;
                        case "camera": NjordRunePiggyback_SetOrientation("CameraFacing"); break;
                        default: Log.LogInfo("Unknown orientation. Valid: flat, flatinv, upright, camera"); return;
                    }
                    Log.LogInfo($"Njord: set VFX spawn orientation -> {mode}");
                }
                catch (System.Exception ex)
                {
                    Log.LogWarning($"njord.vfx.orientation failed: {ex.Message}");
                }
            });

            ConsoleCommand("njord.testtrail", args =>
            {
                try
                {
                    var player = Player.m_localPlayer;
                    if (player == null)
                    {
                        Log.LogWarning("njord.testtrail: no local player");
                        return;
                    }
                    Transform t = player.transform;
                    // spawn a short line of runes behind the player to test visibility
                    var cfg = NjordRuntimeConfig.Instance;
                    Color c = cfg.VFX_Color;
                    float spacing = 0.6f;
                    Vector3 basePos = t.position - t.forward * 1.0f + Vector3.up * 0.5f;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 p = basePos - t.forward * (i * spacing);
                        NjordRunePiggyback.SpawnAtWorldPosition(p, c);
                    }
                    Log.LogInfo("njord.testtrail: spawned test trail behind player");
                }
                catch (System.Exception ex)
                {
                    Log.LogWarning($"njord.testtrail failed: {ex.Message}");
                }
            });
            // Confirm registration in startup logs so it's easy to see that the running DLL
            // has the debug command available.
            if (NjordConfig.Debug_Enable.Value)
            {
                Log.LogInfo("Registered console command 'njord.dumpvfx'.");
            }
        }

        // Bridge method to set orientation on the piggyback VFX from Terminal console (keeps Plugin.cs decoupled from internal enum type)
        public static void NjordRunePiggyback_SetOrientation(string name)
        {
            try
            {
                var t = typeof(NjordRunePiggyback);
                var eo = t.GetNestedType("OrientationMode", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (eo == null) return;
                var val = System.Enum.Parse(eo, name);
                var fi = t.GetField("_spawnOrientation", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                if (fi != null) fi.SetValue(null, val);
            }
            catch { }
        }

        private void ConsoleCommand(string name, System.Action<string[]> action)
        {
            // Try immediate registration first (this is how the original code worked and
            // works on many terminal implementations). If that fails, fall back to a
            // reflection-based wait-and-register so we don't lose commands when the
            // console initializes later.
            try
            {
                new Terminal.ConsoleCommand(name, "", args => action(args.Args));
                if (NjordConfig.Debug_Enable.Value) Log.LogInfo($"Registered console command '{name}' (immediate).");
                return;
            }
            catch (System.Exception ex)
            {
                if (NjordConfig.Debug_Enable.Value) Log.LogInfo($"Immediate registration of console command '{name}' failed, will wait for Terminal: {ex.Message}");
            }

            // Use reflection to check for a Terminal.instance-like static field/property
            var termType = typeof(Terminal);
            object termInst = null;
            var fi = termType.GetField("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (fi != null)
                termInst = fi.GetValue(null);
            else
            {
                var pi = termType.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (pi != null)
                    termInst = pi.GetValue(null);
            }

            if (termInst != null)
            {
                try
                {
                    new Terminal.ConsoleCommand(name, "", args => action(args.Args));
                    if (NjordConfig.Debug_Enable.Value) Log.LogInfo($"Registered console command '{name}' after Terminal detected via reflection.");
                }
                catch (System.Exception ex)
                {
                    Log.LogWarning($"Failed to register console command '{name}' after reflection detect: {ex.Message}");
                }
            }
            else
            {
                StartCoroutine(WaitAndRegister(name, action));
            }
        }

        private IEnumerator WaitAndRegister(string name, System.Action<string[]> action)
        {
            float timeout = 10f; // seconds
            float start = Time.time;
            while (Time.time - start < timeout)
            {
                // check for Terminal.instance via reflection each frame
                var tt = typeof(Terminal);
                var f = tt.GetField("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                object inst = null;
                if (f != null)
                    inst = f.GetValue(null);
                else
                {
                    var p = tt.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (p != null)
                        inst = p.GetValue(null);
                }
                if (inst != null)
                {
                    try
                    {
                        new Terminal.ConsoleCommand(name, "", args => action(args.Args));
                        if (NjordConfig.Debug_Enable.Value) Log.LogInfo($"Registered console command '{name}' after Terminal became available.");
                    }
                    catch (System.Exception ex)
                    {
                        Log.LogWarning($"Failed to register console command '{name}' after wait: {ex.Message}");
                    }
                    yield break;
                }
                yield return null;
            }

            Log.LogWarning($"Timed out waiting for Terminal to register console command '{name}'.");
        }
    }
}

