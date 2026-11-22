using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Njord.Core
{
    /// <summary>
    /// Renders a keyed collection to one or more BarrkBOT export files.
    ///
    /// Njord pins ServerSync's MinimumRequiredVersion to its own version, so every release
    /// disconnects every player until they update. That makes "the file got too big, split
    /// it and ship a new build" an unusually expensive habit: the cost lands on everyone
    /// playing, for a change none of them can see. Rollover exists so a growing roster is
    /// handled by the writer instead of by a release.
    ///
    /// The rule that makes split files safe is that a ranking must never be computed over
    /// part of the data. A part that holds four of seven sailors will happily report the
    /// furthest-travelled among its four, and the reader's own note tells the model that
    /// figure supersedes anything said earlier - so an incomplete base does not merely
    /// answer wrongly, it overrides the correct answer. The writer therefore computes the
    /// leaderboard across the WHOLE collection before splitting it, and stamps that same
    /// block into every part.
    /// </summary>
    public static class NjordBarrkbotWriter
    {
        /// <summary>Rendered characters of row per file, matching the reader's row budget.</summary>
        public const int DefaultRowBudget = 2600;

        /// <summary>Upper bound on parts, and how far to sweep when clearing stale ones.</summary>
        private const int MaxParts = 64;

        // ─────────────────────────────────────────────────────────────
        // ROW
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// One entry in a keyed collection. Fields carry pre-rendered JSON values so the row
        /// can be measured compactly and emitted pretty without two sources of truth.
        /// </summary>
        public sealed class Row
        {
            public readonly string Key;
            public readonly List<KeyValuePair<string, string>> Fields =
                new List<KeyValuePair<string, string>>();

            private int _width = -1;

            public Row(string key)
            {
                Key = key;
            }

            public Row Add(string name, string jsonValue)
            {
                Fields.Add(new KeyValuePair<string, string>(name, jsonValue));
                _width = -1;
                return this;
            }

            /// <summary>
            /// Width as the reader measures it: the compact JSON of this row including its
            /// key. Rows here carry no nested objects, so nothing is slimmed away later and
            /// this is the number that actually decides how many rows stay visible.
            /// </summary>
            public int Width
            {
                get
                {
                    if (_width >= 0)
                        return _width;

                    // {"key":"<key>",<name>:<value>,...}
                    int n = 2 + 8 + Key.Length;
                    foreach (var f in Fields)
                        n += f.Key.Length + 3 + f.Value.Length + 1;

                    _width = n;
                    return n;
                }
            }

            public void AppendPretty(StringBuilder sb, string indent)
            {
                sb.Append(indent).Append(NjordBarrkbotExport.JsonString(Key)).Append(": {\n");

                for (int i = 0; i < Fields.Count; i++)
                {
                    sb.Append(indent).Append("  ")
                      .Append(NjordBarrkbotExport.JsonString(Fields[i].Key)).Append(": ")
                      .Append(Fields[i].Value);

                    sb.Append(i == Fields.Count - 1 ? "\n" : ",\n");
                }

                sb.Append(indent).Append('}');
            }
        }

        // ─────────────────────────────────────────────────────────────
        // LEADERS
        // ─────────────────────────────────────────────────────────────

        public sealed class LeaderEntry
        {
            public string Name;       // may be null - never substituted with a placeholder
            public long   PlayerId;
            public double Value;
        }

        /// <summary>
        /// Top three per field, computed over every row in the collection before it is split.
        /// This is the whole reason a part can be trusted to answer a superlative.
        /// </summary>
        public static string BuildLeaders(Dictionary<string, List<LeaderEntry>> byField)
        {
            var sb = new StringBuilder(256);
            sb.Append("{");

            var fields = new List<string>(byField.Keys);
            fields.Sort(StringComparer.Ordinal);

            bool firstField = true;
            foreach (string field in fields)
            {
                List<LeaderEntry> all = byField[field];
                if (all == null || all.Count == 0)
                    continue;

                all.Sort((a, b) => b.Value.CompareTo(a.Value));

                sb.Append(firstField ? "\n" : ",\n");
                firstField = false;

                sb.Append("    ").Append(NjordBarrkbotExport.JsonString(field)).Append(": [");

                int take = Math.Min(3, all.Count);
                for (int i = 0; i < take; i++)
                {
                    LeaderEntry e = all[i];
                    sb.Append(i == 0 ? "\n" : ",\n");
                    sb.Append("      {\"name\": ")
                      .Append(string.IsNullOrEmpty(e.Name) ? "null" : NjordBarrkbotExport.JsonString(e.Name))
                      .Append(", \"player_id\": ").Append(e.PlayerId.ToString(CultureInfo.InvariantCulture))
                      .Append(", \"value\": ").Append(NjordBarrkbotExport.NumD(e.Value))
                      .Append('}');
                }

                sb.Append("\n    ]");
            }

            sb.Append(firstField ? "}" : "\n  }");
            return sb.ToString();
        }

        // ─────────────────────────────────────────────────────────────
        // WRITE
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Writes <paramref name="rows"/> as <paramref name="baseName"/>.json, continuing into
        /// _2, _3 … as the row budget requires. Every part carries part / part_of and the
        /// whole-collection leader block.
        /// </summary>
        public static void WriteParts(string baseName, string collectionName,
                                      List<Row> rows, string leadersJson,
                                      string extraTopLevelJson, int rowBudget)
        {
            if (rowBudget < 200)
                rowBudget = DefaultRowBudget;

            List<List<Row>> parts = Partition(rows, rowBudget);

            for (int i = 0; i < parts.Count; i++)
            {
                string path = Path.Combine(NjordBarrkbotExport.Folder, FileNameFor(baseName, i + 1));
                string json = BuildPart(collectionName, parts[i], leadersJson, extraTopLevelJson,
                                        i + 1, parts.Count);

                NjordBarrkbotExport.WriteAtomic(path, json);
            }

            // A shrinking roster must not leave a stale _3 behind for a reader to treat as
            // live data. Sweep everything above the current part count.
            for (int n = parts.Count + 1; n <= MaxParts; n++)
            {
                string stale = Path.Combine(NjordBarrkbotExport.Folder, FileNameFor(baseName, n));

                try
                {
                    if (File.Exists(stale))
                        File.Delete(stale);
                    else if (n > parts.Count + 4)
                        break;   // nothing left up here; stop scanning
                }
                catch (Exception)
                {
                    // A file we cannot remove is worse left half-considered than ignored;
                    // the part_of count still tells the reader how many are real.
                }
            }
        }

        private static string FileNameFor(string baseName, int part)
        {
            return part <= 1 ? baseName + ".json"
                             : baseName + "_" + part.ToString(CultureInfo.InvariantCulture) + ".json";
        }

        private static List<List<Row>> Partition(List<Row> rows, int budget)
        {
            var parts = new List<List<Row>>();
            var current = new List<Row>();
            int used = 0;

            foreach (Row r in rows)
            {
                // A single row wider than the whole budget still gets its own part rather
                // than being dropped: a visible oversized row beats a missing sailor.
                if (current.Count > 0 && used + r.Width > budget)
                {
                    parts.Add(current);
                    current = new List<Row>();
                    used = 0;
                }

                current.Add(r);
                used += r.Width;
            }

            if (current.Count > 0 || parts.Count == 0)
                parts.Add(current);

            return parts;
        }

        private static string BuildPart(string collectionName, List<Row> rows, string leadersJson,
                                        string extraTopLevelJson, int part, int partOf)
        {
            var sb = new StringBuilder(1024);

            float writeInterval = NjordConfig.Barrkbot_WriteInterval != null
                ? NjordConfig.Barrkbot_WriteInterval.Value : 60f;

            sb.Append("{\n");
            sb.Append("  \"schema_version\": ").Append(NjordBarrkbotExport.SchemaVersion.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"generated_at\": ").Append(NjordBarrkbotExport.JsonString(NjordBarrkbotExport.Iso(DateTime.UtcNow))).Append(",\n");
            sb.Append("  \"source\": ").Append(NjordBarrkbotExport.JsonString("Njord " + Plugin.ModVersion)).Append(",\n");
            sb.Append("  \"part\": ").Append(part.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"part_of\": ").Append(partOf.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"intervals\": {\n");
            sb.Append("    \"write_seconds\": ").Append(NjordBarrkbotExport.Num(writeInterval)).Append("\n");
            sb.Append("  },\n");

            if (!string.IsNullOrEmpty(extraTopLevelJson))
                sb.Append(extraTopLevelJson);

            // Computed over every row, present in every part - see the class remarks.
            if (!string.IsNullOrEmpty(leadersJson))
                sb.Append("  ").Append(NjordBarrkbotExport.JsonString(collectionName + "_leaders"))
                  .Append(": ").Append(leadersJson).Append(",\n");

            sb.Append("  ").Append(NjordBarrkbotExport.JsonString(collectionName)).Append(": {");

            for (int i = 0; i < rows.Count; i++)
            {
                sb.Append(i == 0 ? "\n" : ",\n");
                rows[i].AppendPretty(sb, "    ");
            }

            sb.Append(rows.Count == 0 ? "}" : "\n  }");
            sb.Append("\n}\n");

            return sb.ToString();
        }
    }
}
