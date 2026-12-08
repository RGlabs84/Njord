using BepInEx.Configuration;
using UnityEngine;
using ServerSync;

namespace Njord.Core
{
    public static class NjordConfig
    {
        private static ConfigSync configSync = new ConfigSync("wubarrk.njord") 
        { 
            DisplayName = "Njord", 
            CurrentVersion = Plugin.ModVersion,
            MinimumRequiredVersion = Plugin.SyncFloor
        };

        private static SyncedConfigEntry<T> config<T>(string group, string name, T value, ConfigDescription description, bool synchronizedSetting = true)
        {
            ConfigEntry<T> configEntry = Plugin.Instance.Config.Bind(group, name, value, description);
            SyncedConfigEntry<T> syncedConfigEntry = configSync.AddConfigEntry(configEntry);
            syncedConfigEntry.SynchronizedConfig = synchronizedSetting;
            return syncedConfigEntry;
        }

        private static SyncedConfigEntry<T> config<T>(string group, string name, T value, string description, bool synchronizedSetting = true) =>
            config(group, name, value, new ConfigDescription(description), synchronizedSetting);

        // 1 - General
        public static SyncedConfigEntry<bool> ServerConfigLocked = null!;

        // 2 - Wind System
        public static SyncedConfigEntry<bool> Wind_SystemEnable = null!;
        public static SyncedConfigEntry<bool> Wind_AlwaysFull = null!;
        public static SyncedConfigEntry<bool> Wind_NoDeadZone = null!;
        public static SyncedConfigEntry<bool> Wind_BlendToFull = null!;
        public static SyncedConfigEntry<float> Wind_BlendRate = null!;
        public static SyncedConfigEntry<float> Wind_GracePeriodDelay = null!;

        // 3 - Steering
        public static SyncedConfigEntry<float> SteeringMultiplier = null!;

        // 4 - Acceleration
        public static SyncedConfigEntry<float> AccelerationMultiplier = null!;
        public static SyncedConfigEntry<float> BaseForwardForce = null!;
        public static SyncedConfigEntry<float> BaseReverseForce = null!;

        // 5 - Sails
        public static SyncedConfigEntry<float> SailForwardForce = null!;
        public static SyncedConfigEntry<float> HalfSailForce = null!;
        public static SyncedConfigEntry<float> FullSailForce = null!;
        public static SyncedConfigEntry<float> ReverseKick = null!;

        // 6 - Speed Limits
        public static SyncedConfigEntry<float> MaxSpeed_Raft = null!;
        public static SyncedConfigEntry<float> MaxSpeed_Karve = null!;
        public static SyncedConfigEntry<float> MaxSpeed_Longship = null!;
        public static SyncedConfigEntry<float> MaxSpeed_Drakkar = null!;

        // 7 - OdinShip Speed Limits
        public static SyncedConfigEntry<float> MaxSpeed_MercantShip = null!;
        public static SyncedConfigEntry<float> MaxSpeed_CargoShip = null!;
        public static SyncedConfigEntry<float> MaxSpeed_BigCargoShip = null!;
        public static SyncedConfigEntry<float> MaxSpeed_RowingCanoe = null!;
        public static SyncedConfigEntry<float> MaxSpeed_DoubleRowingCanoe = null!;
        public static SyncedConfigEntry<float> MaxSpeed_LittleBoat = null!;
        public static SyncedConfigEntry<float> MaxSpeed_WarShip = null!;

        // 8 - OdinShipPlus Speed Limits
        public static SyncedConfigEntry<float> MaxSpeed_CargoCaravel = null!;
        public static SyncedConfigEntry<float> MaxSpeed_HugeCargoShip = null!;
        public static SyncedConfigEntry<float> MaxSpeed_CargoAnimalShip = null!;
        public static SyncedConfigEntry<float> MaxSpeed_HerculeShip = null!;
        public static SyncedConfigEntry<float> MaxSpeed_Skuldelev = null!;
        public static SyncedConfigEntry<float> MaxSpeed_TaurusWarShip = null!;
        public static SyncedConfigEntry<float> MaxSpeed_FastShipSkuldelev = null!;
        public static SyncedConfigEntry<float> MaxSpeed_GoblinShip = null!;

        // 9 - VFX
        public static SyncedConfigEntry<bool>  VFX_Enable = null!;
        public static SyncedConfigEntry<Color> VFX_Color = null!;

        // 11 - BarrkBOT Export
        public static SyncedConfigEntry<bool>  Barrkbot_Enable = null!;
        public static SyncedConfigEntry<float> Barrkbot_WriteInterval = null!;
        public static SyncedConfigEntry<float> Barrkbot_CensusInterval = null!;
        public static SyncedConfigEntry<float> Barrkbot_MinSpeed = null!;
        public static SyncedConfigEntry<bool>  Barrkbot_Sailors_Enable = null!;
        public static SyncedConfigEntry<float> Barrkbot_RowBudget = null!;

        // 12 - Shipwright
        public static SyncedConfigEntry<bool>   Vendor_Enable = null!;
        public static SyncedConfigEntry<bool>   Vendor_AutoPlace = null!;
        public static SyncedConfigEntry<string> Vendor_Name = null!;
        public static SyncedConfigEntry<string> Vendor_HullList = null!;
        public static SyncedConfigEntry<bool>   Vendor_FirstBoat_Enable = null!;
        public static SyncedConfigEntry<string> Vendor_FirstBoat_Hull = null!;
        public static SyncedConfigEntry<string> Vendor_Cost_Default = null!;
        public static SyncedConfigEntry<string> Vendor_Cost_Raft = null!;
        public static SyncedConfigEntry<string> Vendor_Cost_Karve = null!;
        public static SyncedConfigEntry<string> Vendor_Cost_Longship = null!;
        public static SyncedConfigEntry<string> Vendor_Cost_Drakkar = null!;

        // 13 - Hull Upgrades
        public static SyncedConfigEntry<bool>   Upgrade_Enable = null!;
        public static SyncedConfigEntry<int>    Upgrade_MaxTier = null!;
        public static SyncedConfigEntry<string> Upgrade_Tier2 = null!;
        public static SyncedConfigEntry<string> Upgrade_Tier3 = null!;
        public static SyncedConfigEntry<string> Upgrade_Tier4 = null!;
        public static SyncedConfigEntry<string> Upgrade_CostMultiplier = null!;

        // 14 - Knarr (the finished Trailership), its shop and trade runs
        public static SyncedConfigEntry<bool>   Knarr_Enable = null!;
        public static SyncedConfigEntry<string> Knarr_Name = null!;
        public static SyncedConfigEntry<string> Knarr_Recipe = null!;
        public static SyncedConfigEntry<string> Vendor_Cost_Knarr = null!;
        public static SyncedConfigEntry<float>  MaxSpeed_Knarr = null!;
        public static SyncedConfigEntry<float>  Knarr_Mass = null!;
        public static SyncedConfigEntry<int>    Knarr_HoldWidth = null!;
        public static SyncedConfigEntry<int>    Knarr_HoldHeight = null!;
        public static SyncedConfigEntry<float>  Knarr_CargoLightKg = null!;
        public static SyncedConfigEntry<float>  Knarr_CargoHeavyKg = null!;
        public static SyncedConfigEntry<float>  Knarr_CargoHeavySpeed = null!;
        public static SyncedConfigEntry<bool>   Shop_Enable = null!;
        public static SyncedConfigEntry<bool>   Trade_Enable = null!;
        public static SyncedConfigEntry<int>    Trade_GoodsPrice = null!;
        public static SyncedConfigEntry<float>  Trade_FloorMultiplier = null!;
        public static SyncedConfigEntry<float>  Trade_PerKm = null!;
        public static SyncedConfigEntry<float>  Trade_CapMultiplier = null!;
        public static SyncedConfigEntry<float>  Trade_SellRadius = null!;

        // 15 - Boat Repair (auto repair, ported from Wonderland's boat upkeep)
        public static SyncedConfigEntry<bool>  BoatRepair_Enable = null!;
        public static SyncedConfigEntry<float> BoatRepair_Interval = null!;
        public static SyncedConfigEntry<float> BoatRepair_PlayerRadius = null!;

        // 16 - Capsize (2.2.0): the server rights a capsized hull after a short panic
        public static SyncedConfigEntry<bool>  Capsize_AutoRight = null!;
        public static SyncedConfigEntry<float> Capsize_PanicSeconds = null!;
        public static SyncedConfigEntry<bool>  Capsize_BlockUpsideDamage = null!;

        // 17 - Tames (2.2.0): take tames aboard / set them ashore, keep them on deck
        public static SyncedConfigEntry<bool>  Tames_Enable = null!;
        public static SyncedConfigEntry<float> Tames_TransferRange = null!;
        public static SyncedConfigEntry<bool>  Tames_DeckKeeping = null!;

        // 10 - Debug
        public static SyncedConfigEntry<bool> Debug_Enable = null!;
        public static SyncedConfigEntry<bool> Debug_PhysicsWind = null!;
        public static SyncedConfigEntry<bool> Debug_AuthControl = null!;
        public static SyncedConfigEntry<bool> Debug_Shipwright = null!;

        public static void Bind()
        {
            // ─────────────────────────────────────────────────────────
            // 1 - General
            // ─────────────────────────────────────────────────────────
            ServerConfigLocked = config("1 - General", "Lock Configuration", true, 
                "If on, the configuration is locked and can be changed by server admins only.");
            configSync.AddLockingConfigEntry(ServerConfigLocked.SourceConfig);

            string safeDesc = "\nNote: This value is safely clamped at runtime to protect against NaN, Infinity, and out-of-bounds inputs breaking physics.";

            // ─────────────────────────────────────────────────────────
            // 2 - Wind System
            // ─────────────────────────────────────────────────────────
            Wind_SystemEnable = config("2 - Wind System", "Wind_SystemEnable", true, "Master switch for Njord wind physics and UI.");
            Wind_AlwaysFull = config("2 - Wind System", "Wind_AlwaysFull", true, "Always gives perfect tailwind, ignoring all other rules.");
            Wind_NoDeadZone = config("2 - Wind System", "Wind_NoDeadZone", false, "[EXPERIMENTAL] Enables nudging the wind just out of the dead zone (to the 130° edge).");
            Wind_BlendToFull = config("2 - Wind System", "Wind_BlendToFull", false, "[EXPERIMENTAL] Enables nudging the wind from the crosswind line to the perfect tailwind line.");
            Wind_BlendRate = config("2 - Wind System", "Wind_BlendRate", 30f, 
                new ConfigDescription("How fast the wind adjusts (degrees per second). [Range: 0f - 180f]." + safeDesc, new AcceptableValueRange<float>(0f, 180f)));
            Wind_GracePeriodDelay = config("2 - Wind System", "Wind_GracePeriodDelay", 2.5f, 
                new ConfigDescription("Delay in seconds before the wind system starts assisting. [Range: 0f - 60f]." + safeDesc, new AcceptableValueRange<float>(0f, 60f)));

            // ─────────────────────────────────────────────────────────
            // 3 - Steering
            // ─────────────────────────────────────────────────────────
            SteeringMultiplier = config("3 - Steering", "SteeringMultiplier", 1.85f, 
                new ConfigDescription("Multiplier applied to rudder steering. [Range: 0.1f - 10f]." + safeDesc, new AcceptableValueRange<float>(0.1f, 10f)));

            // ─────────────────────────────────────────────────────────
            // 4 - Acceleration
            // ─────────────────────────────────────────────────────────
            AccelerationMultiplier = config("4 - Acceleration", "AccelerationMultiplier", 2.2f, 
                new ConfigDescription("Acceleration multiplier. [Range: 0.1f - 10f]." + safeDesc, new AcceptableValueRange<float>(0.1f, 10f)));
            BaseForwardForce = config("4 - Acceleration", "BaseForwardForce", 0.85f, 
                new ConfigDescription("Base forward force. [Range: 0f - 10f]." + safeDesc, new AcceptableValueRange<float>(0f, 10f)));
            BaseReverseForce = config("4 - Acceleration", "BaseReverseForce", 0.2f, 
                new ConfigDescription("Base reverse force. [Range: 0f - 10f]." + safeDesc, new AcceptableValueRange<float>(0f, 10f)));

            // ─────────────────────────────────────────────────────────
            // 5 - Sails
            // ─────────────────────────────────────────────────────────
            SailForwardForce = config("5 - Sails", "SailForwardForce", 0.3f, 
                new ConfigDescription("Forward force when sails are down. [Range: 0f - 10f]." + safeDesc, new AcceptableValueRange<float>(0f, 10f)));
            HalfSailForce = config("5 - Sails", "HalfSailForce", 1.2f, 
                new ConfigDescription("Forward force at half sail. [Range: 0f - 10f]." + safeDesc, new AcceptableValueRange<float>(0f, 10f)));
            FullSailForce = config("5 - Sails", "FullSailForce", 4.2f, 
                new ConfigDescription("Forward force at full sail. [Range: 0f - 20f]." + safeDesc, new AcceptableValueRange<float>(0f, 20f)));
            ReverseKick = config("5 - Sails", "ReverseKick", 1.8f, 
                new ConfigDescription("Reverse kick multiplier. [Range: 0f - 10f]." + safeDesc, new AcceptableValueRange<float>(0f, 10f)));

            // ─────────────────────────────────────────────────────────
            // 6 - Speed Limits
            // ─────────────────────────────────────────────────────────
            MaxSpeed_Raft = config("6 - Speed Limits", "MaxSpeed_Raft", 7f, 
                new ConfigDescription("Absolute max speed for the Raft (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
            MaxSpeed_Karve = config("6 - Speed Limits", "MaxSpeed_Karve", 16.8f, 
                new ConfigDescription("Absolute max speed for the Karve (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
            MaxSpeed_Longship = config("6 - Speed Limits", "MaxSpeed_Longship", 26f, 
                new ConfigDescription("Absolute max speed for the Longship (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
            MaxSpeed_Drakkar = config("6 - Speed Limits", "MaxSpeed_Drakkar", 30f, 
                new ConfigDescription("Absolute max speed for the Drakkar (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));

            // ─────────────────────────────────────────────────────────
            // 7 - OdinShip Speed Limits
            // ─────────────────────────────────────────────────────────
            if (Plugin.OdinShipDetected || Plugin.OdinShipPlusDetected)
            {
                MaxSpeed_MercantShip = config("7 - OdinShip Speed Limits", "MaxSpeed_MercantShip", 22f, 
                    new ConfigDescription("Max speed for MercantShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_CargoShip = config("7 - OdinShip Speed Limits", "MaxSpeed_CargoShip", 20f, 
                    new ConfigDescription("Max speed for CargoShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_BigCargoShip = config("7 - OdinShip Speed Limits", "MaxSpeed_BigCargoShip", 23.5f, 
                    new ConfigDescription("Max speed for BigCargoShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_RowingCanoe = config("7 - OdinShip Speed Limits", "MaxSpeed_RowingCanoe", 10f, 
                    new ConfigDescription("Max speed for RowingCanoe (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_DoubleRowingCanoe = config("7 - OdinShip Speed Limits", "MaxSpeed_DoubleRowingCanoe", 12f, 
                    new ConfigDescription("Max speed for DoubleRowingCanoe (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_LittleBoat = config("7 - OdinShip Speed Limits", "MaxSpeed_LittleBoat", 17f, 
                    new ConfigDescription("Max speed for LittleBoat (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_WarShip = config("7 - OdinShip Speed Limits", "MaxSpeed_WarShip", 32f, 
                    new ConfigDescription("Max speed for WarShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
            }

            // ─────────────────────────────────────────────────────────
            // 8 - OdinShipPlus Speed Limits
            // ─────────────────────────────────────────────────────────
            if (Plugin.OdinShipPlusDetected)
            {
                MaxSpeed_CargoCaravel = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_CargoCaravel", 22f, 
                    new ConfigDescription("Max speed for CargoCaravel (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_HugeCargoShip = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_HugeCargoShip", 18f, 
                    new ConfigDescription("Max speed for HugeCargoShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_CargoAnimalShip = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_CargoAnimalShip", 19f, 
                    new ConfigDescription("Max speed for CargoAnimalShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_HerculeShip = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_HerculeShip", 24f, 
                    new ConfigDescription("Max speed for HerculeShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_Skuldelev = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_Skuldelev", 28f, 
                    new ConfigDescription("Max speed for Skuldelev (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_TaurusWarShip = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_TaurusWarShip", 25f, 
                    new ConfigDescription("Max speed for TaurusWarShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_FastShipSkuldelev = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_FastShipSkuldelev", 35f, 
                    new ConfigDescription("Max speed for FastShipSkuldelev (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
                MaxSpeed_GoblinShip = config("8 - OdinShipPlus Speed Limits", "MaxSpeed_GoblinShip", 18f, 
                    new ConfigDescription("Max speed for GoblinShip (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
            }

            // ─────────────────────────────────────────────────────────
            // 9 - VFX
            // ─────────────────────────────────────────────────────────
            VFX_Enable = config("9 - VFX", "VFX_Enable", true, "Enable rune VFX.");
            VFX_Color = config("9 - VFX", "VFX_Color", new Color(0.3f, 0.6f, 1f, 1f), "Rune VFX color.");

            // ─────────────────────────────────────────────────────────
            // 10 - Debug
            // ─────────────────────────────────────────────────────────
            Debug_Enable = config("10 - Debug", "Debug_Enable", false, "Master switch to enable Njord debug logs.", false);
            Debug_PhysicsWind = config("10 - Debug", "Debug_PhysicsWind", false, "Enable logging for Wind calculations and Physics.", false);
            Debug_AuthControl = config("10 - Debug", "Debug_AuthControl", false, "Enable logging for ship ownership and control.", false);
            Debug_Shipwright = config("10 - Debug", "Debug_Shipwright", false, "Enable logging for the Harbourmaster, the shipyard and hull tiers.", false);

            // ─────────────────────────────────────────────────────────
            // 11 - BarrkBOT Export
            // ─────────────────────────────────────────────────────────
            // Off by default. When enabled the server writes BepInEx/config/Njord/barrkbot_boats.json:
            // a per-prefab boat census and the running top speed for each hull. Clients sample
            // speed for the ships they are steering and report their bests to the server, which
            // is the only peer that can write the file.
            Barrkbot_Enable = config("11 - BarrkBOT Export", "Barrkbot_Enable", false,
                "Write boat counts and top-speed records to BepInEx/config/Njord/barrkbot_boats.json for BarrkBOT to read. Server-side file; clients only sample and report.");

            Barrkbot_WriteInterval = config("11 - BarrkBOT Export", "Barrkbot_WriteInterval", 60f,
                new ConfigDescription("How often the server rewrites the export file, in seconds. Only rewrites when something changed. [Range: 5f - 3600f]." + safeDesc, new AcceptableValueRange<float>(5f, 3600f)));

            Barrkbot_CensusInterval = config("11 - BarrkBOT Export", "Barrkbot_CensusInterval", 900f,
                new ConfigDescription("How often the server counts the boats in the world, in seconds. This sweeps every ship ZDO and is the expensive half of the export, so it runs far less often than the speed table. [Range: 60f - 86400f]." + safeDesc, new AcceptableValueRange<float>(60f, 86400f)));

            Barrkbot_MinSpeed = config("11 - BarrkBOT Export", "Barrkbot_MinSpeed", 1f,
                new ConfigDescription("Speeds below this (m/s) are ignored when recording, to keep drifting hulls out of the table. [Range: 0f - 100f]." + safeDesc, new AcceptableValueRange<float>(0f, 100f)));

            // Per-player stats are the more privacy-sensitive half, so they get their own
            // switch underneath the master one. Both must be on for a sailor row to exist.
            Barrkbot_Sailors_Enable = config("11 - BarrkBOT Export", "Barrkbot_Sailors_Enable", true,
                "Also write per-player sailing stats to BepInEx/config/Njord/barrkbot_sailors.json (distance sailed, time at the helm, boats wrecked and christened, per-hull bests). Requires Barrkbot_Enable. Turn off to publish fleet data without naming individual players.");

            // Configurable so a reader-side budget change never needs a Njord release - which
            // would disconnect every player, since ServerSync pins the minimum version.
            Barrkbot_RowBudget = config("11 - BarrkBOT Export", "Barrkbot_RowBudget", 2600f,
                new ConfigDescription("Rendered characters of rows per export file before it rolls over into a numbered continuation (_2, _3, ...). Match this to the reader's row budget. [Range: 200f - 100000f]." + safeDesc, new AcceptableValueRange<float>(200f, 100000f)));

            // ─────────────────────────────────────────────────────────
            // 12 - Shipwright
            // ─────────────────────────────────────────────────────────
            // Costs are written as a comma-separated list of PREFAB:AMOUNT. Prefab names,
            // not display names - "DeerHide", never "Deer hide" - because the prefab name is
            // the only one that is stable across languages. A row naming an item this world
            // does not have disables that hull in the shop and says so in the log; it never
            // silently sells a boat for nothing.
            const string costDesc = "Cost as PREFAB:AMOUNT, comma separated. Example: \"FineWood:60,DeerHide:20,BronzeNail:120\".";

            Vendor_Enable = config("12 - Shipwright", "Vendor_Enable", true,
                "Master switch for the Harbourmaster, the shop and the first-boat grant.");

            Vendor_AutoPlace = config("12 - Shipwright", "Vendor_AutoPlace", true,
                "Place the Harbourmaster automatically on the shoreline nearest the world spawn the first time a player loads that zone. Turn off to place her by hand with njord.harbour.place.");

            Vendor_Name = config("12 - Shipwright", "Vendor_Name", "Harbourmaster",
                "The name she goes by, on the hover label and at the top of her shop.");

            Vendor_HullList = config("12 - Shipwright", "Vendor_HullList", "",
                "Comma-separated prefab names of the hulls she sells, in order. Leave empty to offer every hull registered in the world, including modded ones.");

            Vendor_FirstBoat_Enable = config("12 - Shipwright", "Vendor_FirstBoat_Enable", true,
                "Give every player one free hull, once per player, for as long as this world exists.");

            Vendor_FirstBoat_Hull = config("12 - Shipwright", "Vendor_FirstBoat_Hull", "Karve",
                "Prefab name of the hull given away. Must carry a Ship component.");

            Vendor_Cost_Default = config("12 - Shipwright", "Vendor_Cost_Default", "Wood:60", 
                "Cost for any hull with no entry of its own - modded hulls included. " + costDesc);
            Vendor_Cost_Raft = config("12 - Shipwright", "Vendor_Cost_Raft", "Wood:40,LeatherScraps:12", costDesc);
            Vendor_Cost_Karve = config("12 - Shipwright", "Vendor_Cost_Karve", "FineWood:60,DeerHide:20,BronzeNails:80,Resin:40", costDesc);
            Vendor_Cost_Longship = config("12 - Shipwright", "Vendor_Cost_Longship", "FineWood:80,ElderBark:80,IronNails:100,DeerHide:20", costDesc);
            Vendor_Cost_Drakkar = config("12 - Shipwright", "Vendor_Cost_Drakkar", "FineWood:80,ElderBark:80,IronNails:100,BlackMetal:60", costDesc);

            // ─────────────────────────────────────────────────────────
            // 13 - Hull Upgrades
            // ─────────────────────────────────────────────────────────
            // A tier is whatever the server says it is. Multipliers are against the hull's
            // BASE figures, never compounding, so tier 4 is exactly base x its own speed
            // number however the hull got there. Missing keys default to 1 (0 for cargo).
            const string tierDesc = "Multipliers against the hull's base stats, as KEY:VALUE pairs. Keys: speed, accel, health, cargo.\n" +
                                    "speed raises the CAP. If your MaxSpeed_* values are set above what a hull can physically reach, the cap is not what is " +
                                    "holding her back and this key does nothing - accel is what makes her faster on such a server.\n" +
                                    "accel raises forward force. Its effect on top speed is sub-linear, because drag rises with velocity, so a large number here " +
                                    "buys a smaller gain than it looks. Measure it rather than assuming.\n" +
                                    "cargo is EXTRA CONTAINER ROWS, not a multiplier, and it is the one stat that can destroy items - " +
                                    "lowering it later, or removing Njord, takes those rows away with whatever is in them. Leave cargo at 0 unless you want that risk.";

            Upgrade_Enable = config("13 - Hull Upgrades", "Upgrade_Enable", true,
                "Allow hulls to be upgraded at the Harbourmaster.");

            Upgrade_MaxTier = config("13 - Hull Upgrades", "Upgrade_MaxTier", 4,
                new ConfigDescription("Highest tier a hull can reach. Tier 1 is an unupgraded hull. [Range: 1 - 4].", new AcceptableValueRange<int>(1, 4)));

            // The accel figures carry the refit, not the speed ones. On a server that has
            // raised its MaxSpeed_* values past what any hull reaches - which is the usual
            // way of "turning the limiter off" - the speed key is inert, and drive is the
            // only thing that changes how fast a boat actually goes. These are set so a
            // refit is felt on that server AND on a default one, where the speed key still
            // gates the top end and the extra drive simply reaches it sooner.
            //
            // They are larger than they look because the return is sub-linear: drag rises
            // with velocity, so roughly speaking force has to go up by the square of the
            // speed gain you want. Treat them as a starting point to measure, not a promise.
            Upgrade_Tier2 = config("13 - Hull Upgrades", "Upgrade_Tier2", "speed:1.12,accel:1.25,health:1.25,cargo:0", tierDesc);
            Upgrade_Tier3 = config("13 - Hull Upgrades", "Upgrade_Tier3", "speed:1.25,accel:1.55,health:1.60,cargo:0", tierDesc);
            Upgrade_Tier4 = config("13 - Hull Upgrades", "Upgrade_Tier4", "speed:1.40,accel:1.95,health:2.00,cargo:0", tierDesc);

            Upgrade_CostMultiplier = config("13 - Hull Upgrades", "Upgrade_CostMultiplier", "2,3,4",
                "What each upgrade costs, as a multiple of the hull's own price, for tiers 2, 3 and 4 in order.");

            // ─────────────────────────────────────────────────────────
            // 14 - Knarr
            // ─────────────────────────────────────────────────────────
            // Vanilla's unfinished Trailership, finished as a merchant ship (TRAILERSHIP-PLAN.md).
            // Knarr_Enable and the hold size are read when a world loads: change them between sessions.
            Knarr_Enable = config("14 - Knarr", "Knarr_Enable", true,
                "Finish vanilla's Trailership as the Knarr (merchant ship) and put it on the hammer. Off leaves the vanilla prefab alone. Takes effect on the next world load.");
            Knarr_Name = config("14 - Knarr", "Knarr_Name", "Knarr",
                "What the ship is called on the hammer, the hover text and the Harbourmaster's shelf.");
            Knarr_Recipe = config("14 - Knarr", "Knarr_Recipe", "FineWood:80,ElderBark:60,IronNails:120,LinenThread:20",
                "Hammer cost (built near a workbench). " + costDesc + " The default needs linen thread from the Plains: the tier after the Longship.");
            Vendor_Cost_Knarr = config("14 - Knarr", "Vendor_Cost_Knarr", "FineWood:80,ElderBark:60,IronNails:120,LinenThread:20",
                "What the Harbourmaster charges for a Knarr. " + costDesc);
            MaxSpeed_Knarr = config("14 - Knarr", "MaxSpeed_Knarr", 21f,
                new ConfigDescription("Absolute max speed for an empty Knarr (m/s). [Range: 1f - 100f]." + safeDesc, new AcceptableValueRange<float>(1f, 100f)));
            Knarr_Mass = config("14 - Knarr", "Knarr_Mass", 2600f,
                new ConfigDescription("Rigidbody mass of the hull (the Longship is 2000). Heavier is slower to start and to turn. Read at world load. [Range: 500f - 10000f].", new AcceptableValueRange<float>(500f, 10000f)));
            Knarr_HoldWidth = config("14 - Knarr", "Knarr_HoldWidth", 8,
                new ConfigDescription("Hold columns (the Longship has 6). Lowering it later loses whatever sits in the removed columns. [Range: 1 - 8].", new AcceptableValueRange<int>(1, 8)));
            Knarr_HoldHeight = config("14 - Knarr", "Knarr_HoldHeight", 5,
                new ConfigDescription("Hold rows (the Longship has 3). Lowering it later loses whatever sits in the removed rows. [Range: 1 - 8].", new AcceptableValueRange<int>(1, 8)));
            Knarr_CargoLightKg = config("14 - Knarr", "Knarr_CargoLightKg", 300f,
                new ConfigDescription("Cargo weight (kg) the Knarr carries at full speed. [Range: 0f - 100000f].", new AcceptableValueRange<float>(0f, 100000f)));
            Knarr_CargoHeavyKg = config("14 - Knarr", "Knarr_CargoHeavyKg", 1500f,
                new ConfigDescription("Cargo weight (kg) at which she is slowest. [Range: 0f - 100000f].", new AcceptableValueRange<float>(0f, 100000f)));
            Knarr_CargoHeavySpeed = config("14 - Knarr", "Knarr_CargoHeavySpeed", 0.7f,
                new ConfigDescription("Share of her top speed she keeps at Knarr_CargoHeavyKg and beyond (1 = cargo never slows her). [Range: 0.1f - 1f].", new AcceptableValueRange<float>(0.1f, 1f)));

            Shop_Enable = config("14 - Knarr", "Shop_Enable", true,
                "Let a Knarr's builder sell from her hold for coins while she is moored.");

            Trade_Enable = config("14 - Knarr", "Trade_Enable", true,
                "Trade runs: the Harbourmaster sells trade goods, and traders buy them out of a moored Knarr's hold for more the further they were carried.");
            Trade_GoodsPrice = config("14 - Knarr", "Trade_GoodsPrice", 60,
                new ConfigDescription("Coins the Harbourmaster charges for one crate of trade goods; also the base a trader pays. [Range: 1 - 10000].", new AcceptableValueRange<int>(1, 10000)));
            Trade_FloorMultiplier = config("14 - Knarr", "Trade_FloorMultiplier", 0.8f,
                new ConfigDescription("What a trader pays for a crate carried no distance, as a multiple of Trade_GoodsPrice. [Range: 0f - 10f].", new AcceptableValueRange<float>(0f, 10f)));
            Trade_PerKm = config("14 - Knarr", "Trade_PerKm", 0.6f,
                new ConfigDescription("Added to the multiple for every kilometre between where a crate was bought and where it is sold. [Range: 0f - 10f].", new AcceptableValueRange<float>(0f, 10f)));
            Trade_CapMultiplier = config("14 - Knarr", "Trade_CapMultiplier", 4f,
                new ConfigDescription("The most a crate can fetch, as a multiple of Trade_GoodsPrice. [Range: 0.1f - 100f].", new AcceptableValueRange<float>(0.1f, 100f)));
            Trade_SellRadius = config("14 - Knarr", "Trade_SellRadius", 40f,
                new ConfigDescription("How close (m) the Knarr must be moored to a trader to sell him her cargo. [Range: 5f - 200f].", new AcceptableValueRange<float>(5f, 200f)));

            // ─────────────────────────────────────────────────────────
            // 15 - Boat Repair
            // ─────────────────────────────────────────────────────────
            // Server-side: only the server's value matters, and it is synced so the panel shows the truth.
            BoatRepair_Enable = config("15 - Boat Repair", "BoatRepair_Enable", false,
                "Repair damaged boats to full health automatically, at sea or moored, on the server. A boat someone is aboard or near is repaired through that player's own game (vanilla's repair message: no hammer, no effects); a boat nobody is near is written by the server. Full health includes the hull's upgrade tier. Read at use time; safe to change while running.");
            BoatRepair_Interval = config("15 - Boat Repair", "BoatRepair_Interval", 60f,
                new ConfigDescription("Seconds between repair passes. Each pass checks the boats around every connected player and starts a walk over every boat in the world, spread over frames. A boat under attack is repaired to full on each pass, so a short interval makes her hard to sink. [Range: 5f - 600f]." + safeDesc, new AcceptableValueRange<float>(5f, 600f)));
            BoatRepair_PlayerRadius = config("15 - Boat Repair", "BoatRepair_PlayerRadius", 128f,
                new ConfigDescription("Metres around each player checked on every pass. Damage only happens near a player, so this pass is what keeps up; the world walk catches the rest. [Range: 16f - 512f]." + safeDesc, new AcceptableValueRange<float>(16f, 512f)));

            // ─────────────────────────────────────────────────────────
            // 16 - Capsize
            // ─────────────────────────────────────────────────────────
            // The server decides: it watches every hull near a player and orders the hull's owner to right her.
            Capsize_AutoRight = config("16 - Capsize", "Capsize_AutoRight", true,
                "Right a capsized boat (on her side or upside down) automatically, after Capsize_PanicSeconds. The server watches the hulls and orders the right; the game simulating the hull carries it out, keeping her heading, lifting her clear and stopping her sail.");
            Capsize_PanicSeconds = config("16 - Capsize", "Capsize_PanicSeconds", 3.5f,
                new ConfigDescription("Seconds a boat stays capsized before she rights herself: the panic. [Range: 1f - 30f]." + safeDesc, new AcceptableValueRange<float>(1f, 30f)));
            Capsize_BlockUpsideDamage = config("16 - Capsize", "Capsize_BlockUpsideDamage", false,
                "Off (default): vanilla's upside-down damage (20 blunt a second) still hits during the panic, so capsizing costs something. On: an upside-down hull takes no damage from being upside down.");

            // ─────────────────────────────────────────────────────────
            // 17 - Tames
            // ─────────────────────────────────────────────────────────
            // The client asks, the server checks every tame and moves it. Anyone may move a tame, as vanilla's Use allows.
            Tames_Enable = config("17 - Tames", "Tames_Enable", true,
                "Look at a tame and press the board/ashore key (local Keys setting, default U) to mark it. A marked tame is put on open deck when you board a boat, or set ashore beside you when you land. The server checks every move.");
            Tames_TransferRange = config("17 - Tames", "Tames_TransferRange", 24f,
                new ConfigDescription("How far (m) a marked tame may be from you to be taken aboard or set ashore. [Range: 5f - 64f]." + safeDesc, new AcceptableValueRange<float>(5f, 64f)));
            Tames_DeckKeeping = config("17 - Tames", "Tames_DeckKeeping", true,
                "Tames on a boat's deck keep to it: a tame on Stay stands still while she sails, a tame on Follow walks the deck but cannot walk or jump overboard.");
        }
    }
}
