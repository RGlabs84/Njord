// Phase L (9L, 2.1.2): Njord's words in every shipped language, in the live game. After BlightedHeart's PhaseL.cs and
// DvergrAllies' phase Z (libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md).
//
// For each of the ten languages: Localization.SetLanguage (the game settings' own path, 9L trap 5), then every token
// both ways Njord shows it (NjordText.L for its own windows, Localization.Localize for names Valheim draws) against the
// repo's Translations/<Language>/njord.json exactly; a line with $1 $2; a server's English answer turned back into the
// language; the Harbourmaster's hover name; the Shipwright window drawn and photographed for German, Russian, Chinese,
// Japanese and Korean. Then the player's override folder (the runner writes a Swedish file with one real key and one
// unknown, and a broken French file), the English fallback for a key Swedish lacks, and the language is put back.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using Njord.Core;
using Njord.HUD;
using UnityEngine;

namespace NjordAutoTest
{
    public partial class AutoTest
    {
        static readonly string[] Langs9L = { "English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese" };
        static readonly HashSet<string> ShotLangs = new HashSet<string> { "German", "Russian", "Chinese", "Japanese", "Korean" };
        static readonly Regex MissingToken = new Regex(@"\[[A-Za-z0-9_]+\]");

        IEnumerator PhaseL()
        {
            Localization loc = Localization.instance;
            string was = loc.GetSelectedLanguage();
            string dir = Environment.GetEnvironmentVariable("NJ_AUTOTEST_TRANSLATIONS");

            // The words the repo says each language has.
            var expect = new Dictionary<string, Dictionary<string, string>>();
            foreach (string lang in Langs9L)
            {
                string path = dir != null ? Path.Combine(dir, lang, "njord.json") : null;
                if (path != null && File.Exists(path))
                    expect[lang] = FlatJson.Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            Check(expect.Count == Langs9L.Length, "9L: expected words read", $"{expect.Count} of {Langs9L.Length} language files from {dir ?? "(NJ_AUTOTEST_TRANSLATIONS not set)"}");
            if (expect.Count == 0) yield break;

            // What loaded at boot: ten built in, plus the Swedish override the runner wrote.
            var loaded = NjordLocalization.Loaded;
            bool allTen = Langs9L.All(l => loaded.TryGetValue(l, out int n) && n == NjordText.English.Count);
            Check(allTen, "9L: all ten languages loaded, every key",
                string.Join(", ", loaded.Select(kv => $"{kv.Key} {kv.Value}")) + $" (of {NjordText.English.Count})");
            Check(loaded.TryGetValue("Swedish", out int sw) && sw == 1, "9L: a player's override folder adds a language",
                $"Swedish: {(loaded.ContainsKey("Swedish") ? sw.ToString() : "not loaded")} key(s), want 1 (the unknown key in the same file is ignored)");
            string bep = ReadBepLog();
            Check(bep.Contains("broken.json skipped"), "9L: a broken translation file is skipped with a warning, never an error",
                bep.Contains("broken.json skipped") ? "warning logged" : "no 'broken.json skipped' line in LogOutput.log");
            Check(bep.Contains("Localization: 11 languages"), "9L: the log names the languages", Line(bep, "Localization: "));

            // A Harbourmaster to hover and to open the shop on (vanilla Haldor's body; the window only needs a Trader).
            Player p = Player.m_localPlayer;
            GameObject keeper = null;
            Trader trader = null;
            if (p != null)
            {
                keeper = Spawn("Haldor", p.transform.position + p.transform.forward * 4f + Vector3.up * 0.2f, Quaternion.LookRotation(-p.transform.forward));
                trader = keeper != null ? keeper.GetComponent<Trader>() : null;
            }
            GameObject hmPrefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(NjordHarbourPrefab.PrefabName) : null;
            Trader hmTrader = hmPrefab != null ? hmPrefab.GetComponent<Trader>() : null;
            Check(hmTrader != null && hmTrader.m_name == "$njord_harbourmaster", "9L: the Harbourmaster's name is a token",
                hmTrader != null ? hmTrader.m_name : "Njord_Harbourmaster prefab not found");

            foreach (string lang in Langs9L)
            {
                if (!expect.TryGetValue(lang, out var want)) continue;
                loc.SetLanguage(lang);
                yield return null;

                // Every token, both ways it is shown.
                var bad = new List<string>();
                int n = 0;
                foreach (var kv in NjordText.English)
                {
                    n++;
                    string exp = want.TryGetValue(kv.Key, out string w) && !string.IsNullOrEmpty(w) ? w : kv.Value;
                    string own = NjordText.L(kv.Key);
                    string game = loc.Localize("$" + kv.Key);
                    if (own != exp) bad.Add($"{kv.Key}: L '{own}' want '{exp}'");
                    else if (game != exp) bad.Add($"{kv.Key}: Localize '{game}' want '{exp}'");
                }
                Check(bad.Count == 0 && NjordText.Language == lang, $"9L {lang}: every word as the file says",
                    bad.Count == 0 ? $"{n} of {n} tokens (NjordText.Language {NjordText.Language})" : $"{bad.Count} of {n} wrong: " + string.Join(" || ", bad.Take(5)));

                // Words put in, nothing left over.
                string sold = NjordText.Count("njord_trade_sold", 3, 120);
                string moor = NjordText.FromWire(NjordText.En("njord_wire_sell_moor", "40"));
                string had = NjordText.FromWire(NjordText.En("njord_wire_first_had"));
                string moorWant = Expect(want, "njord_wire_sell_moor").Replace("$1", "40");
                string hadWant = Expect(want, "njord_wire_first_had");
                Check(sold.Contains("3") && sold.Contains("120") && !sold.Contains("$"), $"9L {lang}: a message with $1 $2", sold);
                Check(moor == moorWant && had == hadWant, $"9L {lang}: the server's English answer shows in {lang}",
                    $"'{moor}' (want '{moorWant}'); '{had}'");

                // What a player hovers.
                string hover = trader != null ? trader.GetHoverName() : null;
                string hmWant = Expect(want, "njord_harbourmaster");
                string hmName = hmTrader != null ? loc.Localize(hmTrader.m_name) : null;
                Check(hmName == hmWant && !MissingToken.IsMatch(hmName ?? "["), $"9L {lang}: the Harbourmaster's name",
                    $"'{hmName}' (Haldor stand-in hovers as '{hover}')");

                if (ShotLangs.Contains(lang) && trader != null)
                {
                    NjordShipwrightPanel.Open(trader);
                    yield return Sec(0.6f);
                    yield return Shot($"L-{lang}-hulls", null, keepHud: true);
                    if (NjordTrade.Enabled && NjordTrade.Prefab != null)
                    {
                        NjordShipwrightPanel._tab = NjordShipwrightPanel.Tab.Trade;
                        yield return Sec(0.4f);
                        yield return Shot($"L-{lang}-trade", null, keepHud: true);
                    }
                    if (NjordFirstBoat.Enabled)
                    {
                        NjordShipwrightPanel._tab = NjordShipwrightPanel.Tab.FirstBoat;
                        yield return Sec(0.4f);
                        yield return Shot($"L-{lang}-first", null, keepHud: true);
                    }
                    NjordShipwrightPanel.Close();
                    Result("INFO", $"9L {lang}: window font", FontReport(lang, want));
                }
            }

            // A player's override (Swedish, one key) and the English under it.
            loc.SetLanguage("Swedish");
            yield return null;
            string svCollect = NjordText.L("njord_shop_collect");
            string svBuy = NjordText.L("njord_ui_buy");
            Check(svCollect == "Samla" && svBuy == NjordText.English["njord_ui_buy"], "9L: a missing key falls back to English",
                $"Swedish 'Collect' '{svCollect}' (from the override), 'Buy' '{svBuy}' (English)");
            Check(NjordText.FromWire("A sentence Njord never sent.") == "A sentence Njord never sent.", "9L: text the receiver does not know shows as sent", "passthrough");

            // An admin's own names win in every language.
            string knarrWas = NjordConfig.Knarr_Name.Value;
            NjordConfig.Knarr_Name.Value = "Byrding";
            yield return null;
            string renamed = loc.Localize("$njord_knarr");
            NjordConfig.Knarr_Name.Value = knarrWas;
            yield return null;
            Check(renamed == "Byrding", "9L: Knarr_Name renames her in a translated language", $"Swedish '{renamed}', back to '{loc.Localize("$njord_knarr")}'");

            loc.SetLanguage(was);
            yield return null;
            Check(loc.GetSelectedLanguage() == was && NjordText.Language == was, "9L: language put back", $"{loc.GetSelectedLanguage()}, Harbourmaster '{NjordText.L("njord_harbourmaster")}'");

            if (keeper != null)
            {
                ZNetView nv = keeper.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid()) ZNetScene.instance.Destroy(keeper);
                else UnityEngine.Object.Destroy(keeper);
            }
        }

        static string Expect(Dictionary<string, string> want, string key) =>
            want.TryGetValue(key, out string w) && !string.IsNullOrEmpty(w) ? w : NjordText.English[key];

        static string ReadBepLog()
        {
            try
            {
                string path = Path.Combine(Paths.BepInExRootPath, "LogOutput.log");
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new StreamReader(fs, Encoding.UTF8))
                    return r.ReadToEnd();
            }
            catch (Exception e) { return "(LogOutput.log unreadable: " + e.Message + ")"; }
        }

        static string Line(string text, string marker)
        {
            int i = text.IndexOf(marker, StringComparison.Ordinal);
            if (i < 0) return $"no '{marker}' line";
            int end = text.IndexOf('\n', i);
            return text.Substring(i, (end < 0 ? text.Length : end) - i).Trim();
        }

        /// <summary>Which font the window draws with and whether it reports every glyph of the language's words. A
        /// dynamic font may still draw a glyph it reports missing (the OS fills it in): the screenshots decide.</summary>
        static string FontReport(string lang, Dictionary<string, string> want)
        {
            try
            {
                Font font = SharedUI.GiltFrameTheme.Value?.font ?? GUI.skin?.font;
                if (font == null) return "no font on the theme or the skin";
                string all = string.Concat(want.Values);
                font.RequestCharactersInTexture(all, 13);
                var missing = all.Where(c => !char.IsWhiteSpace(c) && !font.HasCharacter(c)).Distinct().Take(12).ToArray();
                return $"{font.name} (dynamic {font.dynamic}): {(missing.Length == 0 ? "every glyph reported" : $"reports missing {new string(missing)}")}";
            }
            catch (Exception e) { return "font check threw: " + e.Message; }
        }
    }
}
