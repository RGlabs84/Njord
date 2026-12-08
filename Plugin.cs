using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using System.Collections;
using BepInEx.Bootstrap;
using System.Reflection;
using System.Globalization;
using Njord.Core;
using Njord.Patches;
using Njord.HUD;

namespace Njord
{
    [BepInPlugin("wubarrk.njord", "Njord", ModVersion)]
    public class Plugin : BaseUnityPlugin
    {
        // Both of these are generated from Njord.csproj into obj/NjordVersion.g.cs, so the
        // version lives in exactly one place and the DLL, the manifest and the packed zip
        // cannot drift apart. Bump NjordVersion in the csproj, not here.
        public const string ModVersion = NjordBuild.Version;

        // ServerSync's minimum-version pin, deliberately NOT ModVersion. Pinning the two
        // together means every build disconnects every player until they update, which is
        // right for a release and ruinous for a test bed. Raise NjordSyncFloor only when a
        // synced config entry is renamed or retyped, or an RPC signature changes - i.e.
        // when an older client would actually get it wrong.
        public const string SyncFloor = NjordBuild.SyncFloor;

        internal static Plugin Instance;
        internal static Harmony Harmony;
        internal static ManualLogSource Log;

        public static ConfigEntry<float> HudPositionX;
        public static ConfigEntry<float> HudPositionY;
        public static ConfigEntry<bool>  HudEnabledByUser;
        // Menus schema v2 (HUD/NjordWindow.cs): where each window was last dragged to, -1 = centred. Local, never synced.
        public static ConfigEntry<float> ShipwrightWindowX, ShipwrightWindowY, KnarrShopWindowX, KnarrShopWindowY;
        // 2.2.0: the key that marks a tame to be taken aboard or set ashore. Local, never synced (a personal choice).
        public static ConfigEntry<KeyboardShortcut> TameBoardKey;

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

            // Matched IGNORING CASE - Chainloader.PluginInfos is ordinal/case-sensitive, so a plugin that
            // re-cases its own GUID between releases silently stops being detected. See PluginLookup.
            OdinShipDetected = PluginLookup.IsLoaded("marlthon.OdinShip");
            OdinShipPlusDetected = PluginLookup.IsLoaded("marlthon.OdinShipPlus");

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

            // 9L: Njord's words in every language (Core/NjordLocalization.cs). The files are read once here; a Localization
            // that is already up gets the words now, every later language from the SetupLanguage postfix.
            NjordLocalization.Setup();
            try { if (Localization.instance != null) NjordKnarr.AddWords(Localization.instance); } catch { }
            // A renamed Knarr or Harbourmaster (config edit, or the server's synced value arriving after login) is renamed at once.
            NjordConfig.Knarr_Name.SourceConfig.SettingChanged += (_, __) =>
            {
                try { if (Localization.instance != null) NjordKnarr.AddWords(Localization.instance); } catch { }
            };
            NjordConfig.Vendor_Name.SourceConfig.SettingChanged += (_, __) =>
            {
                try { if (Localization.instance != null) NjordKnarr.AddWords(Localization.instance); } catch { }
            };

            HudPositionX     = Config.Bind("HUD", "HudPositionX", 40f,  "Njord HUD X position.");
            HudPositionY     = Config.Bind("HUD", "HudPositionY", 200f, "Njord HUD Y position.");
            HudEnabledByUser = Config.Bind("HUD", "HudEnabled", true,   "If false, Njord HUD is hidden (F7 toggles).");
            ShipwrightWindowX = Config.Bind("Windows", "Shipwright X", -1f, "Where the Harbourmaster's shop opens (left edge, pixels). Drag the window by any empty part to set it; -1 = centred.");
            ShipwrightWindowY = Config.Bind("Windows", "Shipwright Y", -1f, "Where the Harbourmaster's shop opens (top edge, pixels). -1 = centred.");
            KnarrShopWindowX  = Config.Bind("Windows", "Knarr Shop X", -1f, "Where a Knarr's shop opens (left edge, pixels). Drag the window by any empty part to set it; -1 = centred.");
            KnarrShopWindowY  = Config.Bind("Windows", "Knarr Shop Y", -1f, "Where a Knarr's shop opens (top edge, pixels). -1 = centred.");
            TameBoardKey = Config.Bind("Keys", "Tame Board Key", new KeyboardShortcut(KeyCode.U),
                "Look at a tame and press this to mark it to come aboard with you (or go ashore when you land). Press again to cancel. Server setting Tames_Enable must be on.");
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

            NjordShipwrightPanel.Tick();
            NjordKnarrShopPanel.Tick();
            NjordBoatUpkeep.Tick(Time.deltaTime);
            NjordCapsize.Tick(Time.deltaTime);   // server: watch for capsized hulls
            NjordTames.Tick(Time.deltaTime);     // client: the board key, boarding/landing; server: tame holds
        }

        private void OnGUI()
        {
            NjordHudManager.OnGUI();
            NjordShipwrightPanel.OnGUI();
            NjordKnarrShopPanel.OnGUI();
        }

        private void RegisterConsoleCommands()
        {
            ConsoleCommand("njord.dumpvfx", "Dump Njord VFX emitter state to the log.", args =>
            {
                try
                {
                    NjordRuneSpriteTrail.DumpEmitters();
                    try { NjordRunePiggyback.DumpEmitters(); } catch { }
                    Say("Njord: dumped VFX emitter state to the log.");
                    try { MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft, "Njord: VFX dump written to log."); } catch { }
                }
                catch (System.Exception ex)
                {
                    Say($"njord.dumpvfx failed: {ex.Message}");
                }
            });

            ConsoleCommand("njord.vfx.orientation", "njord.vfx.orientation <flat|flatinv|upright|camera> - set rune spawn orientation.", args =>
            {
                try
                {
                    if (args.Length < 1) { Say("Usage: njord.vfx.orientation <flat|flatinv|upright|camera>"); return; }
                    var mode = args[0].ToLowerInvariant();
                    switch (mode)
                    {
                        case "flat": NjordRunePiggyback_SetOrientation("Flat"); break;
                        case "flatinv": NjordRunePiggyback_SetOrientation("FlatInverted"); break;
                        case "upright": NjordRunePiggyback_SetOrientation("Upright"); break;
                        case "camera": NjordRunePiggyback_SetOrientation("CameraFacing"); break;
                        default: Say("Unknown orientation. Valid: flat, flatinv, upright, camera"); return;
                    }
                    Say($"Njord: set VFX spawn orientation -> {mode}");
                }
                catch (System.Exception ex)
                {
                    Say($"njord.vfx.orientation failed: {ex.Message}");
                }
            });

            ConsoleCommand("njord.testtrail", "Spawn a short test trail of runes behind you.", args =>
            {
                try
                {
                    var player = Player.m_localPlayer;
                    if (player == null)
                    {
                        Say("njord.testtrail: there is no local player, so there is nothing to trail behind.");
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
                    Say("njord.testtrail: spawned a test trail behind you.");
                }
                catch (System.Exception ex)
                {
                    Say($"njord.testtrail failed: {ex.Message}");
                }
            });
            RegisterHarbourCommands();

            // Confirm registration in startup logs so it's easy to see that the running DLL
            // has the debug command available.
            if (NjordConfig.Debug_Enable.Value)
            {
                Log.LogInfo("Registered console command 'njord.dumpvfx'.");
            }
        }

        // ─────────────────────────────────────────────────────────────
        // HARBOUR ADMIN
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Placing, finding and removing the Harbourmaster.
        ///
        /// njord.harbour.remove is not a nicety. Her ZDO names a prefab only Njord
        /// registers, so a world that outlives the mod keeps an object nothing can build.
        /// An admin has to be able to take her out again.
        /// </summary>
        private void RegisterHarbourCommands()
        {
            ConsoleCommand("njord.harbour.place",
                "Post the Harbourmaster where you are standing. Admin only, run from your own game.",
                args =>
            {
                var player = Player.m_localPlayer;
                if (player == null)
                {
                    Say("njord.harbour.place: you are not in a world, so there is nowhere to put her.");
                    return;
                }

                if (!CanSiteHere() || !IsAdmin())
                    return;

                NjordHarbour.PlaceAt(player.transform.position, player.GetPlayerName());
                Say($"Posting the Harbourmaster at {player.transform.position}.");
            });

            ConsoleCommand("njord.harbour.placeat",
                "njord.harbour.placeat <x> <y> <z> - post the Harbourmaster at world coordinates. Admin only.",
                args =>
            {
                string[] p = Params(args);

                if (p.Length < 3
                    || !TryCoord(p[0], out float x)
                    || !TryCoord(p[1], out float y)
                    || !TryCoord(p[2], out float z))
                {
                    Say("Usage: njord.harbour.placeat <x> <y> <z>");
                    return;
                }

                var at = new Vector3(x, y, z);

                if (!CanSiteHere() || !IsAdmin())
                    return;

                // She is seated by raycast, so the ground has to exist on THIS machine. A
                // coordinate in an unloaded zone measures nothing and buries her.
                if (ZoneSystem.instance == null || !ZoneSystem.instance.IsZoneLoaded(at))
                {
                    Say($"njord.harbour.placeat: the zone at {at} is not loaded here, so her ground "
                      + "cannot be measured. Stand near the spot and use njord.harbour.place.");
                    return;
                }

                NjordHarbour.PlaceAt(at, "admin");
                Say($"Posting the Harbourmaster at {at}.");
            });

            ConsoleCommand("njord.harbour.find",
                "Report where Harbourmasters are posted.",
                args =>
            {
                // The local half first: the site search is physical and can only be answered by
                // a machine with the ground loaded, which is never the dedicated server.
                ReportSiteSearch();

                // The ledger half is the authority's, so ask it.
                if (RouteToServer("njord.harbour.find"))
                    return;

                if (!NjordHarbour.IsPlaced)
                {
                    Say("No harbour is recorded in this world.");
                    return;
                }

                var player = Player.m_localPlayer;
                var harbours = NjordHarbour.AllHarbours;
                if (harbours.Count <= 1)
                {
                    string distance = player != null
                        ? $" ({Vector3.Distance(player.transform.position, NjordHarbour.Stand):0}m away)"
                        : "";
                    Say($"Harbour at {NjordHarbour.Stand}, slipway at {NjordHarbour.Launch}{distance}.");
                }
                else
                {
                    Say($"Found {harbours.Count} Harbourmaster(s) recorded in this world:");
                    for (int i = 0; i < harbours.Count; i++)
                    {
                        var h = harbours[i];
                        string distance = player != null
                            ? $" ({Vector3.Distance(player.transform.position, h.Stand):0}m away)"
                            : "";
                        Say($"  [{i + 1}] Harbour at {h.Stand}, slipway at {h.Launch}{distance} (placed by {h.PlacedBy}).");
                    }
                }
            });

            ConsoleCommand("njord.harbour.remove",
                "Destroy the Harbourmaster near you and forget the site. Pass 'all' to dismiss all. Admin only.",
                args =>
            {
                if (!IsAdmin())
                    return;

                var player = Player.m_localPlayer;
                string[] p = Params(args);
                bool all = p.Length > 0 && p[0].Equals("all", StringComparison.OrdinalIgnoreCase);

                // With no player there is no "near me": a bare command on a machine like that (a dedicated server's console)
                // used to dismiss every loaded Harbourmaster and wipe every site. Wiping everything is only ever 'all'.
                if (!all && player == null)
                {
                    Say("This machine has no player to measure from: use 'njord.harbour.remove all' to dismiss every Harbourmaster, "
                      + "or run it from a player's game, standing near the one to dismiss.");
                    return;
                }

                Vector3? near = all ? null : (Vector3?)player.transform.position;

                // Destroying is local, because only a machine with her loaded has an object to
                // destroy; forgetting is the authority's, because the ledger lives there.
                int removed = all ? NjordHarbour.RemoveExisting() : NjordHarbour.RemoveExisting(near, 30f);

                Say(removed > 0
                    ? $"Dismissed {removed} Harbourmaster(s)."
                    : (all ? "No Harbourmaster is loaded here to dismiss." : "No Harbourmaster is near you to dismiss (must be in loaded zone)."));

                // Invariant culture: a comma-decimal machine would write "12,5", which the server cannot read as a coordinate.
                if (RouteToServer(all ? "njord.harbour.forget all"
                    : string.Format(System.Globalization.CultureInfo.InvariantCulture, "njord.harbour.forget {0} {1} {2}", near.Value.x, near.Value.y, near.Value.z)))
                    return;

                if (all)
                {
                    NjordHarbour.Forget();
                    Say("All harbour sites forgotten.");
                }
                else
                {
                    NjordHarbour.ForgetNear(near.Value, 30f);
                    Say("The nearby harbour site is forgotten.");
                }
            });

            ConsoleCommand("njord.harbour.forget",
                "Forget recorded harbour sites without destroying her. 'forget <metres>': the sites within that many metres of you "
              + "(1 to 1000). 'forget <x> <y> <z> [metres]': those near a point (30 m unless given). 'forget all': every site. "
              + "A bare 'forget' does nothing. Admin only.",
                args =>
            {
                string[] p = Params(args);
                const float DefaultRange = 30f, MinRange = 1f, MaxRange = 1000f;
                var invariant = System.Globalization.CultureInfo.InvariantCulture;
                const string Usage = "Say what to forget: 'njord.harbour.forget <metres>' (sites within that many metres of you), "
                                   + "'njord.harbour.forget <x> <y> <z> [metres]', or 'njord.harbour.forget all'. A bare command forgets nothing.";

                // The forms, and only these. A bare command used to mean "near me", but it reached a dedicated server as a bare
                // command, which has no player to measure from, and fell through to forgetting EVERY site (README audit,
                // 2026-11-22); wiping everything is now only ever 'all', and a range or a point always names where from.
                bool all = p.Length == 1 && p[0].Equals("all", StringComparison.OrdinalIgnoreCase);
                Vector3 centre = Vector3.zero;
                float range = DefaultRange;

                if (!all)
                {
                    if (p.Length == 1 && TryCoord(p[0], out float metres))
                    {
                        // A range alone is measured from where this player stands; the command sent on carries that point.
                        Player player = Player.m_localPlayer;
                        if (player == null)
                        {
                            Say("This machine has no player to measure from: give a point, 'njord.harbour.forget <x> <y> <z> [metres]', or 'all'.");
                            return;
                        }
                        centre = player.transform.position;
                        range = metres;
                    }
                    else if ((p.Length == 3 || p.Length == 4) && TryCoord(p[0], out float x) && TryCoord(p[1], out float y) && TryCoord(p[2], out float z))
                    {
                        centre = new Vector3(x, y, z);
                        if (p.Length == 4 && !TryCoord(p[3], out range))
                        {
                            Say(Usage);
                            return;
                        }
                    }
                    else
                    {
                        Say(Usage);
                        return;
                    }

                    if (float.IsNaN(range) || float.IsInfinity(range))
                    {
                        Say(Usage);
                        return;
                    }
                    range = Mathf.Clamp(range, MinRange, MaxRange);
                }

                // The ledger lives on the server, so the server decides (its adminlist) and does the forgetting.
                string forgetCmd = all
                    ? "njord.harbour.forget all"
                    : string.Format(invariant, "njord.harbour.forget {0} {1} {2} {3}", centre.x, centre.y, centre.z, range);
                if (RouteToServer(forgetCmd))
                    return;

                if (!IsAdmin())
                    return;

                if (all)
                {
                    NjordHarbour.Forget();
                    Say("All harbour sites forgotten.");
                    return;
                }

                int before = NjordHarbour.AllHarbours.Count;
                NjordHarbour.ForgetNear(centre, range);
                int forgotten = before - NjordHarbour.AllHarbours.Count;
                Say(forgotten > 0
                    ? $"{forgotten} harbour site(s) within {range:0} m of ({centre.x:0}, {centre.y:0}, {centre.z:0}) forgotten."
                    : $"No harbour site is within {range:0} m of ({centre.x:0}, {centre.y:0}, {centre.z:0}).");
            });

            ConsoleCommand("njord.whoami",
                "Print what Njord thinks your identity and admin status are, and why.",
                args =>
            {
                Say("Njord identity on this machine:");
                foreach (string line in NjordRole.DescribeLocalAdmin().Split('\n'))
                    Say(line.TrimEnd());
            });

            ConsoleCommand("njord.firstboat.revoke",
                "njord.firstboat.revoke <playerID> - let a player claim a first hull again. Admin only.",
                args =>
            {
                string[] p = Params(args);

                if (p.Length < 1
                    || !long.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long playerId))
                {
                    Say("Usage: njord.firstboat.revoke <playerID>  (the s_playerID from barrkbot_sailors.json)");
                    return;
                }

                if (RouteToServer($"njord.firstboat.revoke {playerId}"))
                    return;

                if (!IsAdmin())
                    return;

                Say(NjordFirstBoat.Revoke(playerId)
                    ? $"Player {playerId} may claim a first hull again."
                    : $"Player {playerId} has no claim on record.");
            });
        }

        // ─────────────────────────────────────────────────────────────
        // COMMAND PLUMBING
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// The parameters, without the command name.
        ///
        /// Terminal builds ConsoleEventArgs as <c>line.Split(' ')</c> on the WHOLE line, so
        /// <c>Args[0]</c> is the command itself and the first real parameter is at index 1.
        /// Njord read index 0 as its first argument everywhere, which is why
        /// <c>njord.harbour.placeat -60 78 3</c> answered with its own usage text: it was
        /// trying to parse "njord.harbour.placeat" as an X coordinate.
        /// </summary>
        private static string[] Params(string[] args)
        {
            if (args == null || args.Length <= 1)
                return new string[0];

            var rest = new string[args.Length - 1];
            System.Array.Copy(args, 1, rest, 0, rest.Length);
            return rest;
        }

        /// <summary>
        /// Whether this machine can physically place her. A dedicated server cannot: it has no
        /// colliders and no heightmaps outside the world origin, so every raycast the siting
        /// depends on measures nothing. Refusing here, out loud, beats seating her in the dirt.
        /// </summary>
        private static bool CanSiteHere()
        {
            if (NjordRole.CanMeasureGround)
                return true;

            Say("This is a headless server: it has no ground to measure, so it cannot place her. "
              + "Run this from your own game, standing where you want her.");
            return false;
        }

        /// <summary>
        /// Hands a command to the authority, and returns true when the caller should stop.
        ///
        /// Used only for the questions the authority actually owns - the ledger, the grant
        /// records. NOT for placing her: routing that to a dedicated server is what broke it in
        /// the first place, because the server has nothing to measure. Deciding is remote;
        /// measuring is local.
        ///
        /// Vanilla owns the pipe. ZNet.RemoteCommand ships the text to the server, which checks
        /// the sender against adminlist.txt in RPC_RemoteCommand before running anything, so the
        /// admin check is the server's rather than a client-side opinion.
        /// </summary>
        private static bool RouteToServer(string commandText)
        {
            if (ZNet.instance == null)
            {
                Say("No world is loaded, so there is no server to ask.");
                return true;
            }

            if (ZNet.instance.IsServer())
                return false;

            try
            {
                ZNet.instance.RemoteCommand(commandText);
                Say($"Asked the server to run '{commandText}'. The server checks its adminlist, "
                  + "and that half of the answer appears in the SERVER log.");
            }
            catch (System.Exception e)
            {
                Say($"Could not reach the server to run '{commandText}': {e.Message}");
            }

            return true;
        }

        /// <summary>
        /// Says why there is no harbour, which is a different question from where one is.
        ///
        /// Siting waits for a machine that has genuinely loaded the world spawn, and that is
        /// never the dedicated server - it ghost-generates locations and instantiates almost
        /// nothing, so it has no ground to measure. This reports what THIS machine can see,
        /// because on a client that is the half of the picture the server cannot give you.
        /// </summary>
        private static void ReportSiteSearch()
        {
            if (!NjordRole.CanMeasureGround)
            {
                Say("  This machine is headless: it has no colliders or heightmaps, so it cannot "
                  + "measure a site. Ask this from a player's game instead.");
                return;
            }

            if (!NjordHarbourSite.TryGetSpawnPoint(out Vector3 spawn))
            {
                Say("  The world spawn is not known yet, so no site can be chosen.");
                return;
            }

            Say($"  World spawn is {spawn}.");

            bool loaded = ZoneSystem.instance != null && ZoneSystem.instance.IsZoneLoaded(spawn);
            if (!loaded)
            {
                Say("  That zone is not loaded on THIS machine, so the shoreline cannot be "
                  + "measured from here. Travel to the world spawn and ask again - she is sited "
                  + "by whoever loads it, so arriving there is itself the trigger.");
                return;
            }

            Say("  That zone is loaded here, so siting should have been attempted.");

            NjordHarbourSite.Site site = NjordHarbourSite.FindNearSpawn();
            Say(site.Found
                ? $"  The search DOES find a site: stand {site.Stand}, slipway {site.Launch}. "
                  + "If she is still absent, the server refused the claim - see the server log."
                : "  The search finds NO acceptable site near spawn - no shoreline in the "
                  + "beach band with deep enough water off it. That is the beach filter, and "
                  + "njord.harbour.place is the answer.");
        }

        /// <summary>Coordinates cross machines as text, so they are formatted and parsed
        /// invariantly. A client with a comma decimal separator would otherwise send
        /// "njord.harbour.placeat 12,5 30,0 -8,25", which splits into six arguments.</summary>
        private static string Coord(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);

        private static bool TryCoord(string s, out float f) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f);

        /// <summary>
        /// The local, ADVISORY admin check. It warns; it does not decide.
        ///
        /// The authoritative adminlist lives on the server, and every write Njord makes is
        /// re-checked there - so a client that refuses on its own reading can only ever do
        /// harm, and on 1.9.5 it did exactly that: it told a listed admin he was not one and
        /// stopped the command before the server ever heard about it. The server log had
        /// nothing in it, because nothing was ever sent.
        ///
        /// Now the client says what it thinks and gets out of the way. If the person really is
        /// not an admin, the server refuses the write and has the placement undone, which is
        /// the outcome that check was there to produce anyway - just decided by the machine
        /// that actually knows.
        /// </summary>
        private static bool IsAdmin()
        {
            if (NjordRole.LocalAdminVerdict() != NjordRole.AdminVerdict.NotAdmin)
                return true;

            Say("Njord: this machine does not think you are an admin, but the server decides, "
              + "so the command is being sent anyway. Run njord.whoami to see why it thinks "
              + "that, and watch the server log for what it makes of the request.");
            return true;
        }

        private static void Say(string text)
        {
            Log.LogInfo(text);

            try { Console.instance?.Print(text); }
            catch { }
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

        private void ConsoleCommand(string name, System.Action<string[]> action) =>
            ConsoleCommand(name, "", action);

        /// <summary>Registers a console command. The description is what 'help' prints, so a
        /// command without one is a command nobody finds.</summary>
        private void ConsoleCommand(string name, string description, System.Action<string[]> action)
        {
            // Try immediate registration first (this is how the original code worked and
            // works on many terminal implementations). If that fails, fall back to a
            // reflection-based wait-and-register so we don't lose commands when the
            // console initializes later.
            try
            {
                new Terminal.ConsoleCommand(name, description, args => action(args.Args));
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
                    new Terminal.ConsoleCommand(name, description, args => action(args.Args));
                    if (NjordConfig.Debug_Enable.Value) Log.LogInfo($"Registered console command '{name}' after Terminal detected via reflection.");
                }
                catch (System.Exception ex)
                {
                    Log.LogWarning($"Failed to register console command '{name}' after reflection detect: {ex.Message}");
                }
            }
            else
            {
                StartCoroutine(WaitAndRegister(name, description, action));
            }
        }

        private IEnumerator WaitAndRegister(string name, string description, System.Action<string[]> action)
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
                        new Terminal.ConsoleCommand(name, description, args => action(args.Args));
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

