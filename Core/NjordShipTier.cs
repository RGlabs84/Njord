using System;
using System.Globalization;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// A hull's upgrade tier, and what a tier is worth.
    ///
    /// The tier lives on the ship's ZDO, exactly as her name does, so it persists with the
    /// world and replicates to everyone who can see her. Writes are routed to the ZDO owner
    /// over an RPC - Njord never takes ownership of a hull just to write to it, because
    /// that would wrench physics authority away from whoever is sailing her.
    ///
    /// What a star is worth is entirely the server's business: each tier is a line of
    /// KEY:VALUE multipliers in synced config. They multiply the hull's BASE figures and
    /// never compound, so tier 4 is exactly base x its own number no matter what route the
    /// hull took to get there - and lowering Upgrade_Tier3 later cannot leave a tier-4 hull
    /// carrying a bonus nobody can account for.
    /// </summary>
    public static class NjordShipTier
    {
        public const string ZdoKey  = "NjordShipTier";
        public const string RpcName = "Njord_SetShipTier";

        public const int MinTier = 1;
        public const int HardMaxTier = 4;

        // ─────────────────────────────────────────────────────────────
        // TIER STATS
        // ─────────────────────────────────────────────────────────────

        public struct TierStats
        {
            public float Speed;
            public float Accel;
            public float Health;
            public int   Cargo;   // EXTRA container rows, not a multiplier

            public static TierStats Base => new TierStats { Speed = 1f, Accel = 1f, Health = 1f, Cargo = 0 };
        }

        // Parsed lazily and re-parsed only when the config string itself changes, because
        // the speed factor is read on every physics tick of every hull.
        private static readonly string[]    _cachedSource = new string[HardMaxTier + 1];
        private static readonly TierStats[] _cachedStats  = new TierStats[HardMaxTier + 1];

        public static int MaxTier
        {
            get
            {
                int max = NjordConfig.Upgrade_MaxTier != null ? NjordConfig.Upgrade_MaxTier.Value : HardMaxTier;
                return Mathf.Clamp(max, MinTier, HardMaxTier);
            }
        }

        public static bool UpgradesEnabled =>
            NjordConfig.Upgrade_Enable != null && NjordConfig.Upgrade_Enable.Value;

        public static TierStats StatsFor(int tier)
        {
            if (tier <= MinTier || tier > HardMaxTier)
                return TierStats.Base;

            string source = TierSource(tier);

            if (_cachedSource[tier] == source)
                return _cachedStats[tier];

            TierStats stats = ParseTier(source, tier);

            _cachedSource[tier] = source;
            _cachedStats[tier]  = stats;

            return stats;
        }

        private static string TierSource(int tier)
        {
            ServerSync.SyncedConfigEntry<string> entry = tier switch
            {
                2 => NjordConfig.Upgrade_Tier2,
                3 => NjordConfig.Upgrade_Tier3,
                4 => NjordConfig.Upgrade_Tier4,
                _ => null
            };

            return entry != null ? (entry.Value ?? string.Empty) : string.Empty;
        }

        /// <summary>
        /// Unreadable keys are dropped and logged rather than throwing. A tier that parses
        /// to nothing is simply a tier worth nothing, which is visible in game and cheap to
        /// correct; a config exception at bind time would cost the whole mod.
        /// </summary>
        private static TierStats ParseTier(string source, int tier)
        {
            TierStats stats = TierStats.Base;

            if (string.IsNullOrEmpty(source))
                return stats;

            foreach (string raw in source.Split(','))
            {
                string entry = raw.Trim();
                if (entry.Length == 0)
                    continue;

                int colon = entry.LastIndexOf(':');
                if (colon <= 0 || colon == entry.Length - 1)
                {
                    NjordDebug.Warn($"[Tier] Tier {tier}: \"{entry}\" is not KEY:VALUE; ignored.");
                    continue;
                }

                string key = entry.Substring(0, colon).Trim().ToLowerInvariant();
                string val = entry.Substring(colon + 1).Trim();

                if (!float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ||
                    float.IsNaN(number) || float.IsInfinity(number))
                {
                    NjordDebug.Warn($"[Tier] Tier {tier}: \"{entry}\" has no readable number; ignored.");
                    continue;
                }

                switch (key)
                {
                    case "speed":  stats.Speed  = Mathf.Clamp(number, 0.1f, 10f); break;
                    case "accel":  stats.Accel  = Mathf.Clamp(number, 0.1f, 10f); break;
                    case "health": stats.Health = Mathf.Clamp(number, 0.1f, 20f); break;
                    case "cargo":  stats.Cargo  = Mathf.Clamp(Mathf.RoundToInt(number), 0, 8); break;
                    default:
                        NjordDebug.Warn($"[Tier] Tier {tier}: \"{key}\" is not a stat Njord knows; ignored.");
                        break;
                }
            }

            return stats;
        }

        // ─────────────────────────────────────────────────────────────
        // REGISTRATION
        // ─────────────────────────────────────────────────────────────

        public static void RegisterRpc(Ship ship)
        {
            if (ship == null)
                return;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return;

            try
            {
                nview.Register<int>(RpcName, (sender, tier) => RPC_SetShipTier(ship, nview, tier));
            }
            catch (Exception)
            {
                // Already registered for this view - a second Start() is harmless.
            }
        }

        private static void RPC_SetShipTier(Ship ship, ZNetView nview, int tier)
        {
            if (nview == null || !nview.IsValid() || !nview.IsOwner())
                return;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return;

            int clamped = Mathf.Clamp(tier, MinTier, MaxTier);
            zdo.Set(ZdoKey, clamped);

            // The owner is the peer whose physics and durability actually run, so it is the
            // one that has to re-apply the hull's numbers the moment the tier changes.
            NjordTierState.ApplyTo(ship);
        }

        // ─────────────────────────────────────────────────────────────
        // READ / WRITE
        // ─────────────────────────────────────────────────────────────

        public static int Get(Ship ship)
        {
            if (ship == null)
                return MinTier;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return MinTier;

            ZDO zdo = nview.GetZDO();
            if (zdo == null)
                return MinTier;

            return Mathf.Clamp(zdo.GetInt(ZdoKey, MinTier), MinTier, HardMaxTier);
        }

        public static void Set(Ship ship, int tier)
        {
            if (ship == null)
                return;

            ZNetView nview = ship.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
                return;

            int clamped = Mathf.Clamp(tier, MinTier, MaxTier);

            if (nview.IsOwner())
            {
                ZDO zdo = nview.GetZDO();
                if (zdo == null)
                    return;

                zdo.Set(ZdoKey, clamped);
                NjordTierState.ApplyTo(ship);
            }
            else
            {
                nview.InvokeRPC(RpcName, clamped);
            }

            if (NjordConfig.Debug_Enable.Value)
                NjordDebug.Debug($"[Tier] {ship.name} set to tier {clamped} (owner={nview.IsOwner()}).");
        }

        // ─────────────────────────────────────────────────────────────
        // FACTORS - read on the physics path, so kept cheap
        // ─────────────────────────────────────────────────────────────

        public static float SpeedFactor(Ship ship)
        {
            if (!UpgradesEnabled)
                return 1f;

            return StatsFor(Get(ship)).Speed;
        }

        public static float AccelFactor(Ship ship)
        {
            if (!UpgradesEnabled)
                return 1f;

            return StatsFor(Get(ship)).Accel;
        }

        // ─────────────────────────────────────────────────────────────
        // DISPLAY
        // ─────────────────────────────────────────────────────────────

        /// <summary>Stars for a tier, or an empty string for an unupgraded hull.</summary>
        public static string Stars(int tier)
        {
            if (tier <= MinTier)
                return string.Empty;

            return new string('★', Mathf.Clamp(tier, MinTier, HardMaxTier));
        }

        public static string Stars(Ship ship) => Stars(Get(ship));
    }

    /// <summary>
    /// Applies the two stats that live on components rather than in Njord's own maths:
    /// hull durability and cargo rows.
    ///
    /// It has to remember the hull's tier-1 numbers, and it cannot read them back off the
    /// component once it has written to it. So it captures them the first time it sees the
    /// hull - which is always before any tier has been applied, because the component is
    /// rebuilt from the prefab every time the zone loads - and every later application is
    /// against those captured values rather than against whatever is there now. That is
    /// also why the world-level health bonus survives: it is already in the number that
    /// gets captured.
    /// </summary>
    public class NjordTierState : MonoBehaviour
    {
        private Ship       _ship;
        private WearNTear  _wear;
        private Container  _container;

        private float _baseHealth;
        private int   _baseWidth;
        private int   _baseHeight;

        private bool _captured;
        private int  _appliedTier = -1;

        public static void ApplyTo(Ship ship)
        {
            if (ship == null)
                return;

            NjordTierState state = ship.GetComponent<NjordTierState>();
            if (state == null)
                state = ship.gameObject.AddComponent<NjordTierState>();

            state.Apply();
        }

        private void Awake()
        {
            _ship      = GetComponent<Ship>();
            _wear      = GetComponent<WearNTear>();
            _container = GetComponentInChildren<Container>();

            Capture();
        }

        private void Capture()
        {
            if (_captured)
                return;

            if (_wear != null)
                _baseHealth = _wear.m_health;

            if (_container != null)
            {
                _baseWidth  = _container.m_width;
                _baseHeight = _container.m_height;
            }

            _captured = true;
        }

        public void Apply()
        {
            try
            {
                Capture();

                if (_ship == null)
                    return;

                int tier = NjordShipTier.UpgradesEnabled ? NjordShipTier.Get(_ship) : NjordShipTier.MinTier;
                if (tier == _appliedTier)
                    return;

                NjordShipTier.TierStats stats = NjordShipTier.StatsFor(tier);

                // True only when the tier changed while this hull was loaded - a refit
                // bought just now. On a fresh load the stored health is ALREADY in this
                // tier's units, and rescaling it against the prefab's base would inflate a
                // half-wrecked hull every time her zone came back.
                bool refittedJustNow = _appliedTier >= NjordShipTier.MinTier;

                ApplyHealth(stats, refittedJustNow);
                ApplyCargo(stats);

                _appliedTier = tier;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Tier] Could not apply tier to {name}: {e.Message}");
            }
        }

        /// <summary>
        /// Raising the maximum alone would leave the hull sitting at a fraction of her new
        /// ceiling - an upgrade that reads as damage. The stored health is scaled by the
        /// same factor, so an upgrade preserves the damage state it found rather than
        /// healing or hurting the boat.
        /// </summary>
        private void ApplyHealth(NjordShipTier.TierStats stats, bool rescaleStored)
        {
            if (_wear == null || _baseHealth <= 0f)
                return;

            float target = _baseHealth * stats.Health;
            float previous = _wear.m_health;

            if (Mathf.Approximately(target, previous))
                return;

            _wear.m_health = target;

            if (!rescaleStored)
                return;

            // Only the owner may write, and only the owner's number is the live one.
            ZNetView nview = GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid() || !nview.IsOwner())
                return;

            ZDO zdo = nview.GetZDO();
            if (zdo == null || previous <= 0f)
                return;

            float stored = zdo.GetFloat(ZDOVars.s_health, previous);
            float ratio  = Mathf.Clamp01(stored / previous);

            zdo.Set(ZDOVars.s_health, target * ratio);
        }

        /// <summary>
        /// Cargo rows are the one stat that can destroy a player's belongings: an item
        /// sitting in a slot that stops existing is gone. So this only ever grows the hold
        /// within a session, and the config default is zero extra rows.
        /// </summary>
        private void ApplyCargo(NjordShipTier.TierStats stats)
        {
            if (_container == null || _baseWidth <= 0)
                return;

            int target = _baseHeight + stats.Cargo;
            if (target <= _container.m_height)
                return;

            _container.m_height = target;
        }
    }
}
