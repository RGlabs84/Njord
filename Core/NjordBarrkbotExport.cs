using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>
    /// Publishes Njord's boat data for BarrkBOT to read.
    ///
    /// BarrkBOT lives outside the game — it can query A2S and read files under
    /// BepInEx/config, and nothing else. It cannot enumerate a ZDO or sample a velocity,
    /// so it cannot count a boat or time one. Njord already measures ship speed every
    /// tick in order to clamp it, and the server already holds every ship ZDO, so the
    /// data has to be produced here and handed over as a file.
    ///
    /// The contract is deliberately strict about absence. A prefab missing from
    /// by_prefab means no such hull exists in the world; a prefab missing from
    /// speed_records means nobody has ever sailed one. Those are different facts, and a
    /// fabricated zero would collapse them into a third thing that is true of neither.
    /// The same reasoning applies one level down: cap_in_effect is null when no cap was
    /// in force, never 0, because "uncapped" and "capped at zero" are not the same claim.
    /// </summary>
    public static class NjordBarrkbotExport
    {
        public const string RpcSpeedReport  = "Njord_BarrkbotSpeedReport";
        public const string RpcWreckReport  = "Njord_BarrkbotWreckReport";
        public const string RpcChristening  = "Njord_BarrkbotChristening";
        public const int    WireVersion    = 3;

        // v3 = the shape rules (subject-split, keyed record maps, per-record *_at, explicit
        // nulls). v4 adds rollover: a collection that outgrows the reader's row budget
        // continues into numbered parts, each carrying a whole-collection leader block.
        // v5 adds tier: a hull can now be refitted, which raises her cap, so a speed and the
        // cap beside it are only meaningful together with the refit that was on her.
        public const int    SchemaVersion  = 5;

        public const string ExportFileName = "barrkbot_boats.json";
        public const string StateFileName  = "njord_speed_records.tsv";
        public const string SubFolder      = "Njord";

        private const int MaxHelmsmanLength = 64;

        // ─────────────────────────────────────────────────────────────
        // RECORD
        // ─────────────────────────────────────────────────────────────

        public sealed class SpeedRecord
        {
            public float    TopSpeed;
            public bool     HasCap;          // false -> no cap was in force when this was set
            public float    Cap;
            public DateTime RecordedAtUtc;
            public string   Helmsman;        // null when unknown - never a placeholder

            // The refit tier the hull carried when this record was set. 1 is an
            // unupgraded hull; the field is meaningless without a record, and is
            // published as null in that case rather than as a 1 nobody sailed.
            public int      Tier;

            // Two counters, deliberately. SamplesObserved is every tick a peer watched this
            // hull being steered; SamplesRecorded is the subset that cleared Barrkbot_MinSpeed
            // and was therefore eligible to set TopSpeed. A single "samples" would silently
            // mean one or the other depending on that config value.
            public long     SamplesObserved;
            public long     SamplesRecorded;
        }

        // Server-side store, keyed by bare prefab name ("(Clone)" already stripped by the
        // producer so there is only ever one prettifier in the pipeline).
        private static readonly Dictionary<string, SpeedRecord> Records =
            new Dictionary<string, SpeedRecord>();

        // Census result. Null until the first sweep finishes - see the class remarks.
        private static Dictionary<string, int> _census;
        private static DateTime _censusAtUtc;

        private static bool _initialized;
        private static bool _rpcRegistered;
        private static bool _dirty;
        private static bool _stateLoaded;

        public static bool IsEnabled =>
            NjordConfig.Barrkbot_Enable != null && NjordConfig.Barrkbot_Enable.Value;

        // ─────────────────────────────────────────────────────────────
        // PATHS
        // ─────────────────────────────────────────────────────────────

        internal static string Folder =>
            Path.Combine(BepInEx.Paths.ConfigPath, SubFolder);

        public static string ExportPath => Path.Combine(Folder, ExportFileName);
        public static string StatePath  => Path.Combine(Folder, StateFileName);

        // ─────────────────────────────────────────────────────────────
        // BOOTSTRAP
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Called from the ZNet.Awake patch on every peer. Waits for the network layer to
        /// come up, registers the report RPC on both sides, and - on the server only -
        /// starts the write and census loops.
        /// </summary>
        public static IEnumerator InitWhenReady()
        {
            if (_initialized)
                yield break;

            _initialized = true;

            // ZRoutedRpc is constructed during ZNet.Awake; poll rather than assume we ran
            // after it, so patch ordering can never silently cost us the RPC.
            float waited = 0f;
            while ((ZRoutedRpc.instance == null || ZNet.instance == null) && waited < 30f)
            {
                waited += Time.deltaTime;
                yield return null;
            }

            if (ZRoutedRpc.instance == null || ZNet.instance == null)
            {
                NjordDebug.Warn("[Barrkbot] Network layer never came up; export disabled for this session.");
                _initialized = false;
                yield break;
            }

            RegisterRpc();

            if (!ZNet.instance.IsServer())
            {
                NjordDebug.Info("[Barrkbot] Client peer: sampling only, the server writes the file.");
                yield break;
            }

            LoadState();
            NjordSailorStats.LoadState();

            NjordDebug.Log($"[Barrkbot] Export active -> {ExportPath}");

            Plugin.Instance.StartCoroutine(WriteLoop());
            Plugin.Instance.StartCoroutine(NjordBoatCensus.CensusLoop());
        }

        /// <summary>
        /// Clears per-world state so a second world in the same process starts clean - a
        /// client can leave a server and host a local world without carrying the records
        /// across. Anything measured but not yet on disk is written first.
        /// </summary>
        public static void Shutdown()
        {
            if (_dirty)
                TryWrite();

            _initialized   = false;
            _stateLoaded   = false;
            _dirty         = false;
            _census        = null;

            // ZRoutedRpc is rebuilt with each ZNet, so the registration does not survive
            // and has to be made again on the next world.
            _rpcRegistered = false;

            Records.Clear();
            NjordBoatCensus.Reset();
            NjordSailorStats.Reset();
        }

        private static void RegisterRpc()
        {
            if (_rpcRegistered)
                return;

            try
            {
                ZRoutedRpc.instance.Register(RpcSpeedReport, new Action<long, ZPackage>(RPC_SpeedReport));
                ZRoutedRpc.instance.Register(RpcWreckReport, new Action<long, ZPackage>(RPC_WreckReport));
                ZRoutedRpc.instance.Register(RpcChristening, new Action<long, ZPackage>(RPC_Christening));
                _rpcRegistered = true;
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Could not register {RpcSpeedReport}: {e.Message}");
            }
        }

        // ─────────────────────────────────────────────────────────────
        // INGEST
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// A peer reporting its best speed for one hull. Runs on the server; also runs on a
        /// listen-server host, because ZRoutedRpc routes an untargeted invoke back to itself.
        /// </summary>
        private static void RPC_SpeedReport(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
                return;

            if (!IsEnabled || pkg == null)
                return;

            try
            {
                int version = pkg.ReadInt();
                if (version != WireVersion)
                {
                    NjordDebug.Warn($"[Barrkbot] Ignoring speed report from peer {sender}: wire version {version}, expected {WireVersion}.");
                    return;
                }

                string prefab      = pkg.ReadString();
                float  topSpeed    = pkg.ReadSingle();
                bool   hasCap      = pkg.ReadBool();
                float  cap         = pkg.ReadSingle();
                int    tier        = pkg.ReadInt();
                string helmsman    = pkg.ReadString();
                int    observed    = pkg.ReadInt();
                int    recorded    = pkg.ReadInt();
                long   playerId    = pkg.ReadLong();
                float  distance    = pkg.ReadSingle();
                float  helmSeconds = pkg.ReadSingle();

                Submit(prefab, topSpeed, hasCap, cap, tier, helmsman, observed, recorded);

                // Same packet feeds the per-sailor table; it already carries everything
                // the roster needs, so the odometer costs no extra traffic.
                NjordSailorStats.SubmitSailing(playerId, helmsman, prefab, distance, helmSeconds,
                                               topSpeed, hasCap, cap, tier);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Malformed speed report from peer {sender}: {e.Message}");
            }
        }

        /// <summary>
        /// A hull destroyed by damage. The reporting peer is the ZDO owner, which is the
        /// only peer that runs WearNTear.Destroy, so a wreck arrives exactly once.
        /// </summary>
        private static void RPC_WreckReport(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
                return;

            if (!IsEnabled || pkg == null)
                return;

            try
            {
                if (pkg.ReadInt() != WireVersion)
                    return;

                string prefab   = pkg.ReadString();
                long   playerId = pkg.ReadLong();
                string name     = pkg.ReadString();

                NjordSailorStats.SubmitWreck(playerId, name);

                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Debug($"[Barrkbot] Wreck: {prefab} -> {(playerId == 0 ? "unattributed" : name ?? playerId.ToString())}");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Malformed wreck report from peer {sender}: {e.Message}");
            }
        }

        private static void RPC_Christening(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer())
                return;

            if (!IsEnabled || pkg == null)
                return;

            try
            {
                if (pkg.ReadInt() != WireVersion)
                    return;

                long   playerId = pkg.ReadLong();
                string name     = pkg.ReadString();

                NjordSailorStats.SubmitChristening(playerId, name);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Malformed christening report from peer {sender}: {e.Message}");
            }
        }

        /// <summary>
        /// Merges one report into the store. Sample counts always accumulate - they measure
        /// how much sailing underlies the table, not how often the record changed.
        /// </summary>
        public static void Submit(string prefab, float topSpeed, bool hasCap, float cap, int tier, string helmsman, int observedDelta, int recordedDelta)
        {
            if (string.IsNullOrEmpty(prefab))
                return;

            prefab = CleanPrefab(prefab);
            if (prefab.Length == 0)
                return;

            // topSpeed may legitimately be 0: a samples-only report, sent when this peer
            // has not beaten what it already told us. The sample count still counts.
            if (float.IsNaN(topSpeed) || float.IsInfinity(topSpeed) || topSpeed < 0f)
                topSpeed = 0f;

            if (hasCap && (float.IsNaN(cap) || float.IsInfinity(cap) || cap <= 0f))
                hasCap = false;

            if (observedDelta < 0)
                observedDelta = 0;

            if (recordedDelta < 0)
                recordedDelta = 0;

            if (topSpeed <= 0f && observedDelta == 0 && recordedDelta == 0)
                return;   // nothing to record and nothing to count

            string clean = SanitizeHelmsman(helmsman);

            if (!Records.TryGetValue(prefab, out SpeedRecord rec))
            {
                rec = new SpeedRecord();
                Records[prefab] = rec;
            }

            rec.SamplesObserved += observedDelta;
            rec.SamplesRecorded += recordedDelta;

            if (topSpeed > rec.TopSpeed)
            {
                rec.TopSpeed      = topSpeed;
                rec.HasCap        = hasCap;
                rec.Cap           = cap;
                rec.Tier          = tier > 0 ? tier : 1;
                rec.Helmsman      = clean;
                rec.RecordedAtUtc = DateTime.UtcNow;
            }

            _dirty = true;
        }

        public static void SetCensus(Dictionary<string, int> counts)
        {
            _census      = counts;
            _censusAtUtc = DateTime.UtcNow;
            _dirty       = true;
        }

        // ─────────────────────────────────────────────────────────────
        // CLIENT SENDERS
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Reports a hull lost. Called on the ZDO owner, which is the only peer that runs
        /// WearNTear.Destroy, so the event is sent exactly once. A playerId of 0 means
        /// nobody was at the helm and the wreck stays unattributed.
        /// </summary>
        public static void ReportWreck(string prefab, long playerId, string helmsman)
        {
            if (!IsEnabled || ZRoutedRpc.instance == null)
                return;

            try
            {
                var pkg = new ZPackage();
                pkg.Write(WireVersion);
                pkg.Write(CleanPrefab(prefab));
                pkg.Write(playerId);
                pkg.Write(helmsman ?? string.Empty);

                ZRoutedRpc.instance.InvokeRoutedRPC(RpcWreckReport, pkg);
            }
            catch (Exception e)
            {
                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Warn($"[Barrkbot] Wreck report failed to send: {e.Message}");
            }
        }

        public static void ReportChristening(long playerId, string name)
        {
            if (!IsEnabled || playerId == 0 || ZRoutedRpc.instance == null)
                return;

            try
            {
                var pkg = new ZPackage();
                pkg.Write(WireVersion);
                pkg.Write(playerId);
                pkg.Write(name ?? string.Empty);

                ZRoutedRpc.instance.InvokeRoutedRPC(RpcChristening, pkg);
            }
            catch (Exception e)
            {
                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Warn($"[Barrkbot] Christening report failed to send: {e.Message}");
            }
        }

        // ─────────────────────────────────────────────────────────────
        // WRITE LOOP
        // ─────────────────────────────────────────────────────────────

        private static IEnumerator WriteLoop()
        {
            // One write up front so the file exists (and BarrkBOT can cache it) even before
            // anyone has sailed anything.
            yield return null;
            TryWrite();
            NjordSailorStats.Write();

            while (ZNet.instance != null && ZNet.instance.IsServer())
            {
                float interval = Mathf.Clamp(
                    NjordConfig.Barrkbot_WriteInterval != null ? NjordConfig.Barrkbot_WriteInterval.Value : 60f,
                    5f, 3600f);

                yield return new WaitForSeconds(interval);

                if (!IsEnabled)
                    continue;

                if (_dirty)
                    TryWrite();

                if (NjordSailorStats.Dirty)
                    NjordSailorStats.Write();
            }

            NjordDebug.Info("[Barrkbot] Write loop stopped (world unloaded).");
            Shutdown();
        }

        private static void TryWrite()
        {
            if (!IsEnabled)
                return;

            try
            {
                string json = BuildJson();
                WriteAtomic(ExportPath, json);
                SaveState();
                _dirty = false;

                if (NjordConfig.Debug_Enable.Value)
                    NjordDebug.Debug($"[Barrkbot] Wrote {ExportPath} ({Records.Count} record(s)).");
            }
            catch (Exception e)
            {
                NjordDebug.Error($"[Barrkbot] Export write failed: {e.Message}");
            }
        }

        /// <summary>
        /// tmp + File.Replace so a reader never catches a half-written file. Falls back to
        /// delete-then-move where Replace is unsupported (some Mono/filesystem combinations
        /// on Linux servers), which is a strictly smaller window, not a safe one.
        /// </summary>
        internal static void WriteAtomic(string path, string contents)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string tmp = path + ".tmp";
            File.WriteAllText(tmp, contents, new UTF8Encoding(false));

            if (!File.Exists(path))
            {
                File.Move(tmp, path);
                return;
            }

            try
            {
                File.Replace(tmp, path, null);
            }
            catch (Exception)
            {
                File.Delete(path);
                File.Move(tmp, path);
            }
        }

        // ─────────────────────────────────────────────────────────────
        // JSON
        // ─────────────────────────────────────────────────────────────

        private static string BuildJson()
        {
            var sb = new StringBuilder(1024);

            float writeInterval  = NjordConfig.Barrkbot_WriteInterval  != null ? NjordConfig.Barrkbot_WriteInterval.Value  : 60f;
            float censusInterval = NjordConfig.Barrkbot_CensusInterval != null ? NjordConfig.Barrkbot_CensusInterval.Value : 900f;

            sb.Append("{\n");
            sb.Append("  \"schema_version\": ").Append(SchemaVersion.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"generated_at\": ").Append(JsonString(Iso(DateTime.UtcNow))).Append(",\n");
            sb.Append("  \"source\": ").Append(JsonString("Njord " + Plugin.ModVersion)).Append(",\n");

            // Emitted rather than left to be inferred, so staleness can be labelled honestly
            // without the reader hardcoding numbers that drift when an admin edits a config.
            sb.Append("  \"intervals\": {\n");
            sb.Append("    \"speed_write_seconds\": ").Append(Num(writeInterval)).Append(",\n");
            sb.Append("    \"census_seconds\": ").Append(Num(censusInterval)).Append("\n");
            sb.Append("  },\n");

            AppendWorldBoats(sb);
            sb.Append(",\n");
            AppendSpeedRecords(sb);
            sb.Append("\n}\n");

            return sb.ToString();
        }

        private static void AppendWorldBoats(StringBuilder sb)
        {
            // Null, not a zero total: before the first sweep lands we have not counted
            // anything, and "we did not look" must not read as "there are none".
            if (_census == null)
            {
                sb.Append("  \"world_boats\": null");
                return;
            }

            int total = 0;
            foreach (var kvp in _census)
                total += kvp.Value;

            sb.Append("  \"world_boats\": {\n");
            sb.Append("    \"generated_at\": ").Append(JsonString(Iso(_censusAtUtc))).Append(",\n");
            sb.Append("    \"total\": ").Append(total.ToString(CultureInfo.InvariantCulture)).Append(",\n");

            // Every hull we count is counted under a prefab we resolved from ZNetScene, so
            // this is structurally zero. It is emitted anyway so the reader's
            // sum(by_prefab) + unattributed == total check has all three terms present.
            sb.Append("    \"unattributed\": 0,\n");
            sb.Append("    \"by_prefab\": {");

            var names = new List<string>(_census.Keys);
            names.Sort(StringComparer.Ordinal);

            bool first = true;
            foreach (string name in names)
            {
                int count = _census[name];
                if (count <= 0)
                    continue;   // absent means none exist - do not emit a zero

                sb.Append(first ? "\n" : ",\n");
                first = false;
                sb.Append("      ").Append(JsonString(name)).Append(": ").Append(count.ToString(CultureInfo.InvariantCulture));
            }

            sb.Append(first ? "}\n" : "\n    }\n");
            sb.Append("  }");
        }

        private static void AppendSpeedRecords(StringBuilder sb)
        {
            sb.Append("  \"speed_records\": {");

            var names = new List<string>(Records.Keys);
            names.Sort(StringComparer.Ordinal);

            bool first = true;
            foreach (string name in names)
            {
                SpeedRecord rec = Records[name];
                if (rec == null)
                    continue;

                sb.Append(first ? "\n" : ",\n");
                first = false;

                sb.Append("    ").Append(JsonString(name)).Append(": {\n");

                // A tracked-but-unsampled hull reports null, not 0 m/s.
                sb.Append("      \"top_speed\": ")
                  .Append(rec.TopSpeed > 0f ? Num(rec.TopSpeed) : "null").Append(",\n");

                // null = no cap was in force when this record was set. Emitting 0 here would
                // read as a 0 m/s limit and make every record look like a violation of it.
                sb.Append("      \"cap_in_effect\": ")
                  .Append(rec.HasCap ? Num(rec.Cap) : "null").Append(",\n");

                // The refit the hull was carrying. null means no record exists, not tier 1 -
                // and where it is above 1, top_speed and cap_in_effect are both figures for
                // an upgraded hull, so they are NOT comparable with a tier 1 record.
                sb.Append("      \"tier\": ")
                  .Append(rec.TopSpeed > 0f ? (rec.Tier > 0 ? rec.Tier : 1).ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");

                sb.Append("      \"recorded_at\": ")
                  .Append(rec.RecordedAtUtc == default(DateTime) ? "null" : JsonString(Iso(rec.RecordedAtUtc))).Append(",\n");

                sb.Append("      \"helmsman\": ")
                  .Append(string.IsNullOrEmpty(rec.Helmsman) ? "null" : JsonString(rec.Helmsman)).Append(",\n");

                // samples_observed counts every tick a peer watched this hull under way.
                // samples_recorded counts the subset above Barrkbot_MinSpeed - the sample
                // size actually behind top_speed. They differ by what the floor discarded.
                sb.Append("      \"samples_observed\": ").Append(rec.SamplesObserved.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("      \"samples_recorded\": ").Append(rec.SamplesRecorded.ToString(CultureInfo.InvariantCulture)).Append("\n");
                sb.Append("    }");
            }

            sb.Append(first ? "}" : "\n  }");
        }

        internal static string Num(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
                return "null";

            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>Odometers accumulate for months, so they carry double precision.</summary>
        internal static string NumD(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
                return "null";

            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        internal static string Iso(DateTime utc)
        {
            return utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
        }

        internal static string JsonString(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            sb.Append('"');

            foreach (char c in s)
            {
                switch (c)
                {
                    case '"':  sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b");  break;
                    case '\f': sb.Append("\\f");  break;
                    case '\n': sb.Append("\\n");  break;
                    case '\r': sb.Append("\\r");  break;
                    case '\t': sb.Append("\\t");  break;
                    default:
                        if (c < ' ' || c == (char)0x7F)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }

            sb.Append('"');
            return sb.ToString();
        }

        // ─────────────────────────────────────────────────────────────
        // PERSISTENCE
        // ─────────────────────────────────────────────────────────────
        // Records survive restarts in a sidecar TSV rather than by re-reading our own JSON.
        // The JSON is a published contract with a reader on the other end; parsing it back
        // would make every future schema change a two-sided problem. The sidecar is ours.

        private static void LoadState()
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
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#')
                        continue;

                    string[] f = line.Split('\t');
                    if (f.Length < 7)
                        continue;

                    string prefab = CleanPrefab(f[0]);
                    if (prefab.Length == 0)
                        continue;

                    if (!float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float top))
                        continue;

                    float cap = 0f;
                    bool hasCap = f[2].Length > 0 &&
                                  float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out cap);

                    DateTime at = default(DateTime);
                    if (f[3].Length > 0)
                        DateTime.TryParse(f[3], CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at);

                    long.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long observed);
                    long.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out long recorded);

                    // Written from 1.9.0 onward. A file from before that has seven fields
                    // and its records were all set on unrefitted hulls, which is what 1 is.
                    int tier = 1;
                    if (f.Length >= 8)
                        int.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out tier);

                    Records[prefab] = new SpeedRecord
                    {
                        TopSpeed      = top,
                        HasCap        = hasCap,
                        Cap           = cap,
                        RecordedAtUtc = at,
                        Tier            = tier > 0 ? tier : 1,
                        Helmsman        = f[4].Length > 0 ? f[4] : null,
                        SamplesObserved = observed,
                        SamplesRecorded = recorded
                    };
                }

                NjordDebug.Log($"[Barrkbot] Restored {Records.Count} speed record(s) from {StateFileName}.");
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Barrkbot] Could not read {StateFileName}: {e.Message}. Starting from an empty table.");
            }
        }

        private static void SaveState()
        {
            var sb = new StringBuilder(256);
            sb.Append("# Njord speed records v1 - internal state, not the BarrkBOT contract.\n");
            sb.Append("# prefab\ttop_speed\tcap_in_effect\trecorded_at\thelmsman\tsamples_observed\tsamples_recorded\ttier\n");

            foreach (var kvp in Records)
            {
                SpeedRecord r = kvp.Value;
                if (r == null)
                    continue;

                sb.Append(kvp.Key).Append('\t')
                  .Append(r.TopSpeed.ToString("R", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.HasCap ? r.Cap.ToString("R", CultureInfo.InvariantCulture) : "").Append('\t')
                  .Append(r.RecordedAtUtc == default(DateTime) ? "" : Iso(r.RecordedAtUtc)).Append('\t')
                  .Append(r.Helmsman ?? "").Append('\t')
                  .Append(r.SamplesObserved.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.SamplesRecorded.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append((r.Tier > 0 ? r.Tier : 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
            }

            WriteAtomic(StatePath, sb.ToString());
        }

        // ─────────────────────────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Strips "(Clone)" producer-side so the keys BarrkBOT sees are bare prefab names.
        /// Two prettifiers on two sides drift; there is exactly one, and it is here.
        /// </summary>
        public static string CleanPrefab(string name)
        {
            if (string.IsNullOrEmpty(name))
                return string.Empty;

            return name.Replace("(Clone)", "").Trim();
        }

        /// <summary>
        /// Returns a usable player name or null. Never a placeholder - a string that looks
        /// like a name gets joined on downstream and confidently misattributes a record.
        /// </summary>
        private static string SanitizeHelmsman(string name)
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

            if (clean.Length > MaxHelmsmanLength)
                clean = clean.Substring(0, MaxHelmsmanLength).Trim();

            return clean.Length == 0 ? null : clean;
        }
    }
}
