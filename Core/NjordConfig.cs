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
            MinimumRequiredVersion = Plugin.ModVersion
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

        // 10 - Debug
        public static SyncedConfigEntry<bool> Debug_Enable = null!;
        public static SyncedConfigEntry<bool> Debug_PhysicsWind = null!;
        public static SyncedConfigEntry<bool> Debug_AuthControl = null!;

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
        }
    }
}
