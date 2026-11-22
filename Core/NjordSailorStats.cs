using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Njord.Core
{
    /// <summary>
    /// Per-sailor statistics, published as barrkbot_sailors.json alongside the boats file.
    ///
    /// Separate from the boats export on purpose: the cadences differ, the boats file is
    /// small and cheap to re-read and should stay that way, and a large or half-written
    /// roster should not cost a reader the boat census.
    ///
    /// Rows are keyed by s_playerID - the persistent player identity, not a session id and
    /// not a ZDOID.UserID, which despite the name is the ZDOMan session that minted an
    /// object and matches nothing on disk. The display name travels beside it because every
    /// other data source on this server is keyed by name, so a row without one is a working
    /// record and an orphan to every cross-source question. Last known name, never a
    /// placeholder, never the id rendered as a string.
    ///
    /// Absence rules mirror the boats file. A player who has never held a helm is absent
    /// entirely. A player who has sailed forty kilometres without losing a hull is present
    /// with boats_wrecked: 0 - which is a real fact, and a funnier one than absence.
    /// </summary>
    public static class NjordSailorStats
    {
        // Base names; rollover appends _2, _3 ... as the row budget requires.
        public const string SailorsBaseName = "barrkbot_sailors";
        public const string WrecksBaseName  = "barrkbot_wrecks";
        public const string HullsBaseName   = "barrkbot_hull_bests";
        public const string StateFileName   = "njord_sailors.tsv";

        private const int MaxNameLength = 64;

        // ─────────────────────────────────────────────────────────────
        // MODEL
        // ─────────────────────────────────────────────────────────────

        public sealed class HullStat
        {
            public float    TopSpeed;
            public bool     HasCap;
            public float    Cap;

            // The refit the hull was carrying when this personal best was set. A tier-4
            // Karve and a tier-1 Karve are not the same boat, so ranking one against the
            // other without saying so would name the wrong fastest sailor.
            public int      Tier;
            public DateTime RecordedAtUtc;
            public double   DistanceMeters;
            public double   HelmSeconds;
        }

        public sealed class Sailor
        {
            public string   Name;              // last known; null only if never resolved
            public double   DistanceMeters;
            public double   HelmSeconds;
            public long     BoatsWrecked;
            public long     BoatsChristened;
            public DateTime FirstSeenUtc;
            public DateTime LastSeenUtc;

            public readonly Dictionary<string, HullStat> ByHull = new Dictionary<string, HullStat>();
        }

        private static readonly Dictionary<long, Sailor> Sailors = new Dictionary<long, Sailor>();

        // Hulls lost with nobody at the helm. Kept at world level so a reader can close
        // attributed + unattributed == total instead of wondering where a wreck went.
        private static long _unattributedWrecks;

        private static bool _dirty;
        private static bool _stateLoaded;

        public static bool IsEnabled =>
            NjordBarrkbotExport.IsEnabled &&
            NjordConfig.Barrkbot_Sailors_Enable != null &&
            NjordConfig.Barrkbot_Sailors_Enable.Value;

        public static bool Dirty => _dirty;

        public static string StatePath => Path.Combine(NjordBarrkbotExport.Folder, StateFileName);

        // ─────────────────────────────────────────────────────────────
        // INGEST
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// A sailing report for one player on one hull. Distance and helm time accumulate;
        /// the speed only replaces a previous best.
        /// </summary>
        public static void SubmitSailing(long playerId, string name, string prefab,
                                         double distanceMeters, double helmSeconds,
                                         float topSpeed, bool hasCap, float cap, int tier)
        {
            if (!IsEnabled || playerId == 0)
                return;

            prefab = NjordBarrkbotExport.CleanPrefab(prefab);
            if (prefab.Length == 0)
                return;

            if (!IsFinite(distanceMeters) || distanceMeters < 0d) distanceMeters = 0d;
            if (!IsFinite(helmSeconds)    || helmSeconds    < 0d) helmSeconds    = 0d;

            if (float.IsNaN(topSpeed) || float.IsInfinity(topSpeed) || topSpeed < 0f)
                topSpeed = 0f;

            if (hasCap && (float.IsNaN(cap) || float.IsInfinity(cap) || cap <= 0f))
                hasCap = false;

            if (distanceMeters <= 0d && helmSeconds <= 0d && topSpeed <= 0f)
                return;

            Sailor s = GetOrCreate(playerId, name);

            s.DistanceMeters += distanceMeters;
            s.HelmSeconds    += helmSeconds;
            s.LastSeenUtc     = DateTime.UtcNow;

            if (!s.ByHull.TryGetValue(prefab, out HullStat h))
            {
                h = new HullStat();
                s.ByHull[prefab] = h;
            }

            h.DistanceMeters += distanceMeters;
            h.HelmSeconds    += helmSeconds;

            if (topSpeed > h.TopSpeed)
            {
                h.TopSpeed      = topSpeed;
                h.HasCap        = hasCap;
                h.Cap           = cap;
                h.Tier          = tier > 0 ? tier : 1;
                h.RecordedAtUtc = DateTime.UtcNow;
            }

            _dirty = true;
        }

        /// <summary>
        /// A hull destroyed by damage. <paramref name="playerId"/> is 0 when nobody was at
        /// the helm, and that stays unattributed: "boats wrecked" is funny because it
        /// implies blame, which makes a wrong attribution an accusation about a real person
        /// in a public channel. A hull that rotted at a dock has no culprit and inventing
        /// one is worse than reporting none.
        /// </summary>
        public static void SubmitWreck(long playerId, string name)
        {
            if (!IsEnabled)
                return;

            if (playerId == 0)
            {
                _unattributedWrecks++;
                _dirty = true;
                return;
            }

            Sailor s = GetOrCreate(playerId, name);
            s.BoatsWrecked++;
            s.LastSeenUtc = DateTime.UtcNow;
            _dirty = true;
        }

        public static void SubmitChristening(long playerId, string name)
        {
            if (!IsEnabled || playerId == 0)
                return;

            Sailor s = GetOrCreate(playerId, name);
            s.BoatsChristened++;
            s.LastSeenUtc = DateTime.UtcNow;
            _dirty = true;
        }

        private static Sailor GetOrCreate(long playerId, string name)
        {
            if (!Sailors.TryGetValue(playerId, out Sailor s))
            {
                s = new Sailor { FirstSeenUtc = DateTime.UtcNow, LastSeenUtc = DateTime.UtcNow };
                Sailors[playerId] = s;
            }

            string clean = SanitizeName(name);
            if (clean != null)
                s.Name = clean;   // last known wins; a blank report never erases a good name

            return s;
        }

        // ─────────────────────────────────────────────────────────────
        // WRITE
        // ─────────────────────────────────────────────────────────────
        // Three collections, split by SUBJECT so every file still holds every sailor and
        // no ranking is ever computed over a partial roster. Each is then rolled over by
        // row width if it outgrows the reader's budget, with the leaderboard computed
        // before the split and stamped into every part.

        private static int RowBudget =>
            NjordConfig.Barrkbot_RowBudget != null
                ? (int)NjordConfig.Barrkbot_RowBudget.Value
                : NjordBarrkbotWriter.DefaultRowBudget;

        public static void Write()
        {
            if (!IsEnabled)
                return;

            try
            {
                WriteSailors();
                WriteWrecks();
                WriteHullBests();
                SaveState();
                _dirty = false;

                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Debug($"[Barrkbot] Wrote sailor exports ({Sailors.Count} sailor(s)).");
            }
            catch (Exception e)
            {
                NjordDebug.Error($"[Barrkbot] Sailors export write failed: {e.Message}");
            }
        }

        private static List<long> SortedIds()
        {
            var ids = new List<long>(Sailors.Keys);
            ids.Sort();
            return ids;
        }

        private static string NameJson(string name) =>
            string.IsNullOrEmpty(name) ? "null" : NjordBarrkbotExport.JsonString(name);

        private static void AddLeader(Dictionary<string, List<NjordBarrkbotWriter.LeaderEntry>> map,
                                      string field, string name, long id, double value)
        {
            if (!map.TryGetValue(field, out var list))
            {
                list = new List<NjordBarrkbotWriter.LeaderEntry>();
                map[field] = list;
            }

            list.Add(new NjordBarrkbotWriter.LeaderEntry { Name = name, PlayerId = id, Value = value });
        }

        // ── distance and time ────────────────────────────────────────

        private static void WriteSailors()
        {
            var rows = new List<NjordBarrkbotWriter.Row>();
            var leaders = new Dictionary<string, List<NjordBarrkbotWriter.LeaderEntry>>();

            foreach (long id in SortedIds())
            {
                Sailor s = Sailors[id];
                if (s == null)
                    continue;

                rows.Add(new NjordBarrkbotWriter.Row(id.ToString(CultureInfo.InvariantCulture))
                    .Add("player_id", id.ToString(CultureInfo.InvariantCulture))
                    .Add("name", NameJson(s.Name))
                    .Add("distance_sailed_meters", NjordBarrkbotExport.NumD(s.DistanceMeters))
                    // The denominator. Without it every leaderboard is a playtime leaderboard.
                    .Add("helm_seconds", NjordBarrkbotExport.NumD(s.HelmSeconds))
                    .Add("distinct_hulls_helmed", s.ByHull.Count.ToString(CultureInfo.InvariantCulture))
                    .Add("last_seen", NjordBarrkbotExport.JsonString(NjordBarrkbotExport.Iso(s.LastSeenUtc))));

                AddLeader(leaders, "distance_sailed_meters", s.Name, id, s.DistanceMeters);
                AddLeader(leaders, "helm_seconds", s.Name, id, s.HelmSeconds);
                AddLeader(leaders, "distinct_hulls_helmed", s.Name, id, s.ByHull.Count);
            }

            NjordBarrkbotWriter.WriteParts(SailorsBaseName, "sailors", rows,
                NjordBarrkbotWriter.BuildLeaders(leaders), null, RowBudget);
        }

        // ── wrecks and christenings ──────────────────────────────────

        private static void WriteWrecks()
        {
            var rows = new List<NjordBarrkbotWriter.Row>();
            var leaders = new Dictionary<string, List<NjordBarrkbotWriter.LeaderEntry>>();

            long attributed = 0;

            foreach (long id in SortedIds())
            {
                Sailor s = Sailors[id];
                if (s == null)
                    continue;

                attributed += s.BoatsWrecked;

                rows.Add(new NjordBarrkbotWriter.Row(id.ToString(CultureInfo.InvariantCulture))
                    .Add("player_id", id.ToString(CultureInfo.InvariantCulture))
                    .Add("name", NameJson(s.Name))
                    // Explicit zeros: this row exists, so 0 wrecks is a measured fact - and a
                    // sailor who has covered forty kilometres without losing a hull is a
                    // better story than an absent row.
                    .Add("boats_wrecked", s.BoatsWrecked.ToString(CultureInfo.InvariantCulture))
                    .Add("boats_christened", s.BoatsChristened.ToString(CultureInfo.InvariantCulture)));

                AddLeader(leaders, "boats_wrecked", s.Name, id, s.BoatsWrecked);
                AddLeader(leaders, "boats_christened", s.Name, id, s.BoatsChristened);
            }

            // Three terms so attributed + unattributed == total closes without arithmetic on
            // the reader's side. Repeated in every part so no part is missing the world view.
            var totals = new StringBuilder(160);
            totals.Append("  \"totals\": {\n");
            totals.Append("    \"boats_wrecked\": ").Append((attributed + _unattributedWrecks).ToString(CultureInfo.InvariantCulture)).Append(",\n");
            totals.Append("    \"boats_wrecked_attributed\": ").Append(attributed.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            totals.Append("    \"boats_wrecked_unattributed\": ").Append(_unattributedWrecks.ToString(CultureInfo.InvariantCulture)).Append("\n");
            totals.Append("  },\n");

            NjordBarrkbotWriter.WriteParts(WrecksBaseName, "wrecks", rows,
                NjordBarrkbotWriter.BuildLeaders(leaders), totals.ToString(), RowBudget);
        }

        // ── per-hull bests, flattened ────────────────────────────────

        private static void WriteHullBests()
        {
            // One row per (sailor x hull) rather than a nested map under each sailor.
            // Nested objects are stripped from multi-row listings, so the old shape rendered
            // as a roster of names carrying nothing rankable - every hull best reachable one
            // sailor at a time and no other way. Flattened, each pairing is its own row and
            // "who is fastest on a Karve" becomes answerable.
            var rows = new List<NjordBarrkbotWriter.Row>();
            var leaders = new Dictionary<string, List<NjordBarrkbotWriter.LeaderEntry>>();

            foreach (long id in SortedIds())
            {
                Sailor s = Sailors[id];
                if (s == null)
                    continue;

                var hulls = new List<string>(s.ByHull.Keys);
                hulls.Sort(StringComparer.Ordinal);

                foreach (string hull in hulls)
                {
                    HullStat h = s.ByHull[hull];
                    if (h == null)
                        continue;

                    string label = (string.IsNullOrEmpty(s.Name) ? "?" : s.Name) + " (" + hull + ")";

                    rows.Add(new NjordBarrkbotWriter.Row(
                            id.ToString(CultureInfo.InvariantCulture) + ":" + hull)
                        .Add("name", NjordBarrkbotExport.JsonString(label))
                        .Add("player_id", id.ToString(CultureInfo.InvariantCulture))
                        .Add("hull", NjordBarrkbotExport.JsonString(hull))
                        // Deliberately NOT called top_speed. barrkbot_boats.json carries
                        // speed_records[hull].top_speed, which is the world record for the
                        // hull across everyone - a different base entirely. Two fields with
                        // one name in two files is a collision a reader cannot see, and a
                        // name that cannot be confused beats a warning that says not to.
                        .Add("personal_best_speed", h.TopSpeed > 0f ? NjordBarrkbotExport.Num(h.TopSpeed) : "null")
                        .Add("cap_in_effect", h.HasCap ? NjordBarrkbotExport.Num(h.Cap) : "null")
                        // null means she has no best on this hull, never tier 1. Above 1,
                        // personal_best_speed is a refitted hull's figure and is not
                        // comparable with another sailor's on an unrefitted one.
                        .Add("tier", h.TopSpeed > 0f
                            ? (h.Tier > 0 ? h.Tier : 1).ToString(CultureInfo.InvariantCulture)
                            : "null")
                        .Add("recorded_at", h.RecordedAtUtc == default(DateTime)
                            ? "null"
                            : NjordBarrkbotExport.JsonString(NjordBarrkbotExport.Iso(h.RecordedAtUtc)))
                        .Add("distance_sailed_meters", NjordBarrkbotExport.NumD(h.DistanceMeters))
                        .Add("helm_seconds", NjordBarrkbotExport.NumD(h.HelmSeconds)));

                    if (h.TopSpeed > 0f)
                        AddLeader(leaders, "personal_best_speed", label, id, h.TopSpeed);

                    AddLeader(leaders, "distance_sailed_meters", label, id, h.DistanceMeters);
                    AddLeader(leaders, "helm_seconds", label, id, h.HelmSeconds);
                }
            }

            NjordBarrkbotWriter.WriteParts(HullsBaseName, "hull_bests", rows,
                NjordBarrkbotWriter.BuildLeaders(leaders), null, RowBudget);
        }

        // ─────────────────────────────────────────────────────────────
        // PERSISTENCE
        // ─────────────────────────────────────────────────────────────
        // A per-player table is the one thing here that accumulates history nobody can
        // backfill, so it is written to disk on every export, not held in memory.
        // Row-typed TSV: S = sailor, H = one hull under the preceding sailor, U = world.

        public static void LoadState()
        {
            if (_stateLoaded)
                return;

            _stateLoaded = true;

            try
            {
                if (!File.Exists(StatePath))
                    return;

                foreach (string raw in File.ReadAllLines(StatePath))
                {
                    string line = raw.TrimEnd('\r', '\n');
                    if (line.Length == 0 || line[0] == '#')
                        continue;

                    string[] f = line.Split('\t');

                    if (f[0] == "S" && f.Length >= 9)
                    {
                        if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) || id == 0)
                            continue;

                        var s = new Sailor
                        {
                            Name            = f[2].Length > 0 ? f[2] : null,
                            DistanceMeters  = ParseD(f[3]),
                            HelmSeconds     = ParseD(f[4]),
                            BoatsWrecked    = ParseL(f[5]),
                            BoatsChristened = ParseL(f[6]),
                            FirstSeenUtc    = ParseT(f[7]),
                            LastSeenUtc     = ParseT(f[8])
                        };

                        Sailors[id] = s;
                    }
                    else if (f[0] == "H" && f.Length >= 8)
                    {
                        if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
                            continue;

                        if (!Sailors.TryGetValue(id, out Sailor s))
                            continue;

                        string prefab = NjordBarrkbotExport.CleanPrefab(f[2]);
                        if (prefab.Length == 0)
                            continue;

                        float cap = 0f;
                        bool hasCap = f[4].Length > 0 &&
                                      float.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out cap);

                        // Written from 1.9.0 onward. A row from before that has eight
                        // fields, and every best in it was set on an unrefitted hull.
                        int tier = 1;
                        if (f.Length >= 9)
                            int.TryParse(f[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out tier);

                        s.ByHull[prefab] = new HullStat
                        {
                            TopSpeed       = (float)ParseD(f[3]),
                            HasCap         = hasCap,
                            Cap            = cap,
                            Tier           = tier > 0 ? tier : 1,
                            RecordedAtUtc  = ParseT(f[5]),
                            DistanceMeters = ParseD(f[6]),
                            HelmSeconds    = ParseD(f[7])
                        };
                    }
                    else if (f[0] == "U" && f.Length >= 2)
                    {
                        _unattributedWrecks = ParseL(f[1]);
                    }
                }

                NjordDebug.Log($"[Barrkbot] Restored {Sailors.Count} sailor(s) from {StateFileName}.");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Could not read {StateFileName}: {e.Message}. Starting from an empty roster.");
            }
        }

        private static void SaveState()
        {
            var sb = new StringBuilder(512);
            sb.Append("# Njord sailor stats v1 - internal state, not the BarrkBOT contract.\n");
            sb.Append("# S\tplayer_id\tname\tdistance_m\thelm_s\twrecked\tchristened\tfirst_seen\tlast_seen\n");
            sb.Append("# H\tplayer_id\tprefab\ttop_speed\tcap\trecorded_at\tdistance_m\thelm_s\ttier\n");
            sb.Append("# U\tunattributed_wrecks\n");

            sb.Append("U\t").Append(_unattributedWrecks.ToString(CultureInfo.InvariantCulture)).Append('\n');

            foreach (var kvp in Sailors)
            {
                Sailor s = kvp.Value;
                if (s == null)
                    continue;

                sb.Append("S\t").Append(kvp.Key.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(s.Name ?? "").Append('\t')
                  .Append(s.DistanceMeters.ToString("R", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(s.HelmSeconds.ToString("R", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(s.BoatsWrecked.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(s.BoatsChristened.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(NjordBarrkbotExport.Iso(s.FirstSeenUtc)).Append('\t')
                  .Append(NjordBarrkbotExport.Iso(s.LastSeenUtc)).Append('\n');

                foreach (var hk in s.ByHull)
                {
                    HullStat h = hk.Value;
                    if (h == null)
                        continue;

                    sb.Append("H\t").Append(kvp.Key.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(hk.Key).Append('\t')
                      .Append(h.TopSpeed.ToString("R", CultureInfo.InvariantCulture)).Append('\t')
                      .Append(h.HasCap ? h.Cap.ToString("R", CultureInfo.InvariantCulture) : "").Append('\t')
                      .Append(h.RecordedAtUtc == default(DateTime) ? "" : NjordBarrkbotExport.Iso(h.RecordedAtUtc)).Append('\t')
                      .Append(h.DistanceMeters.ToString("R", CultureInfo.InvariantCulture)).Append('\t')
                      .Append(h.HelmSeconds.ToString("R", CultureInfo.InvariantCulture)).Append('\t')
                      .Append((h.Tier > 0 ? h.Tier : 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
            }

            NjordBarrkbotExport.WriteAtomic(StatePath, sb.ToString());
        }

        public static void Reset()
        {
            if (_dirty)
            {
                try { Write(); } catch { }
            }

            Sailors.Clear();
            _unattributedWrecks = 0;
            _dirty       = false;
            _stateLoaded = false;
        }

        // ─────────────────────────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────────────────────────

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private static double ParseD(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0d;

        private static long ParseL(string s) =>
            long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0L;

        private static DateTime ParseT(string s)
        {
            if (s.Length == 0)
                return default(DateTime);

            return DateTime.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime v)
                ? v : default(DateTime);
        }

        /// <summary>Last-known display name, or null. Never a placeholder, never the id.</summary>
        private static string SanitizeName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                if (c < ' ')
                    continue;

                sb.Append(c);
            }

            string clean = sb.ToString().Trim();
            if (clean.Length == 0)
                return null;

            if (clean.Length > MaxNameLength)
                clean = clean.Substring(0, MaxNameLength).Trim();

            return clean.Length == 0 ? null : clean;
        }
    }
}
