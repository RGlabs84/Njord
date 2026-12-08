using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using HarmonyLib;

namespace Njord.Core
{
    // 2.1.2 "9L" (libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md, after BlightedHeart 1.2.3 and DvergrAllies 1.1.0): every
    // string a player sees is a "njord_" token in the player's game language.
    //
    // Njord has no Jotunn, so it does what Jotunn does by hand: a Localization.SetupLanguage postfix writes Njord's words
    // into Valheim's own dictionary, English first and the language on top, so a key a language lacks stays English.
    //
    // Where a word comes from (later wins, key by key):
    //   1. English, compiled in below: always there, so a token can never show as "[njord_...]".
    //   2. Translations/<Language>/njord.json, embedded in the DLL (the English file is the source for translators).
    //   3. BepInEx/config/Njord/Translations/<Language>/*.json on the player's machine: fix a word or add a language with
    //      no rebuild. A broken file is a warning and is skipped; unknown keys are ignored.
    //   4. Knarr_Name / Vendor_Name, when an admin changed them from the default: the server's name wins in every language.
    // Config names and descriptions, console commands and the log stay English (9L trap 6).
    // Ship names are names: a first hull is still "<player>'s Pride" for everyone.
    public static class NjordText
    {
        // The English source. Translations/English/njord.json must say exactly the same (tools/check_translations.py).
        public static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            // the Knarr and her crates (item/piece m_name tokens since 2.1.0: no known-item migration needed)
            { "njord_knarr", "Knarr" },
            { "njord_knarr_description", "A broad-beamed merchant ship: slower than a longship, with a hold twice the size. Her builder can sell from the hold while she is moored, and trade goods carried far in her hold fetch a better price." },
            { "njord_tradegoods", "Trade goods" },
            { "njord_tradegoods_description", "A crate of the Harbourmaster's wares. Too heavy and too precious for a portal: carry it in a Knarr's hold to a far trader, who pays more the further it has come." },

            // the Harbourmaster
            { "njord_harbourmaster", "Harbourmaster" },
            { "njord_hm_greet1", "Fair winds. You'll be wanting a keel under you." },
            { "njord_hm_greet2", "Ah - another one washed up on my beach." },
            { "njord_hm_greet3", "Come in off the water, then." },
            { "njord_hm_bye1", "Mind the rocks." },
            { "njord_hm_bye2", "Njord keep your keel dry." },
            { "njord_hm_bye3", "Off with you, and don't sink her." },
            { "njord_hm_talk1", "Every Viking wants a longship. Most of them want a raft and won't say so." },
            { "njord_hm_talk2", "I've re-nailed more hulls than you've seen sunrises." },
            { "njord_hm_talk3", "A boat is a hole in the water. Mine are better holes." },
            { "njord_hm_talk4", "Name her before you sail her. She'll notice." },
            { "njord_hm_start1", "Timber's timber. Show me yours." },
            { "njord_hm_start2", "Let's see what you're carrying." },
            { "njord_hm_buy", "She's yours. Treat her kindly." },
            { "njord_hm_sell", "Aye." },
            { "njord_hm_giveno", "I've no use for that." },
            { "njord_hm_already", "You've had that from me already." },

            // hover text
            { "njord_hover_shipyard", "the shipyard" },
            { "njord_hover_shop_open", "her shop (open)" },
            { "njord_hover_shop_setup", "set up her shop" },
            { "njord_hover_browse", "browse her wares" },
            { "njord_hover_hold_locked", "Her hold is her trader's while the shop is open: $1 to browse her wares." },
            { "njord_hover_sell_one", "sell the $3's trade goods ($1 crate, $2 coins)" },
            { "njord_hover_sell_many", "sell the $3's trade goods ($1 crates, $2 coins)" },
            { "njord_hud_release", "Release [E] to leave helm" },

            // the readout (F7)
            { "njord_hud_title", "NJORD READOUT" },
            { "njord_hud_vessel", "Vessel: $1" },
            { "njord_hud_hull", "Hull:   $1" },
            { "njord_hud_unnamed", "Hull:   unnamed  (Alt + Use at the helm to christen)" },
            { "njord_hud_status", "Status: $1   Steering Gate: $2" },
            { "njord_hud_floating", "Floating ✓" },
            { "njord_hud_not_floating", "Not Floating ✗" },
            { "njord_hud_gate_open", "Open ✓" },
            { "njord_hud_gate_closed", "Closed ✗" },
            { "njord_hud_sec_waterline", "Waterline" },
            { "njord_hud_sec_hull", "Hull Integrity" },
            { "njord_hud_sec_steering", "Steering" },
            { "njord_hud_sec_speed", "Speed" },
            { "njord_hud_sec_wind", "Wind" },
            { "njord_hud_water_level", "Water Level:   $1" },
            { "njord_hud_boat_y", "Boat Y:        $1" },
            { "njord_hud_depth", "Depth:         $1   (Disable: $2)" },
            { "njord_hud_readiness", "Readiness:     $1 / $2" },
            { "njord_hud_hp", "HP: $1 / $2  ($3%)" },
            { "njord_hud_rudder_vanilla", "Vanilla: $1" },
            { "njord_hud_rudder_njord", "Njord: $1" },
            { "njord_hud_mult", "Mult: $1x" },
            { "njord_hud_gain", "Gain: $1" },
            { "njord_hud_speed_njord", "Njord: $1 m/s" },
            { "njord_hud_speed_mortal", "Mortal: $1 m/s" },
            { "njord_hud_gift", "Gift of the Deep: $1 m/s" },
            { "njord_hud_ui_blend", "UI Blend:        $1" },
            { "njord_hud_ui_color", "UI Color:        ($1, $2, $3)" },
            { "njord_hud_footer", "Press F7 to toggle HUD (drag anywhere to move)" },

            // shared window words
            { "njord_ui_close", "Close" },
            { "njord_ui_close_tip", "Closes this window. Esc closes it too." },
            { "njord_ui_footer", "Esc closes · drag by any empty part to move" },
            { "njord_ui_buy", "Buy" },
            { "njord_ui_not_enough", "Not enough" },

            // the Harbourmaster's shop
            { "njord_sw_tab_hulls", "Hulls" },
            { "njord_sw_tab_refit", "Refit" },
            { "njord_sw_tab_first", "Your First Hull" },
            { "njord_sw_tab_trade", "Trade Goods" },
            { "njord_sw_tab_hulls_tip", "Hulls she builds, paid for in materials. The hull is launched at her slipway." },
            { "njord_sw_tab_refit_tip", "Refit the vessel you stand on, or one moored here: more speed, drive, hull and cargo." },
            { "njord_sw_tab_first_tip", "One free hull for every character, once." },
            { "njord_sw_tab_trade_tip", "Crates to carry far in a Knarr's hold: a distant trader pays more for them." },
            { "njord_sw_empty", "There is nothing on the slipway." },
            { "njord_sw_not_for_sale", "Not for sale — $1." },
            { "njord_sw_cost_line", "$1  $2   (you have $3)" },
            { "njord_sw_trade_price", "$1 coins a crate. You have $2." },
            { "njord_sw_trade_info1", "Each crate weighs 40 and will not go through a portal. Carry them in a Knarr's hold" },
            { "njord_sw_trade_info2", "to a far trader: moored near him, he buys them out of her hold, and pays more the" },
            { "njord_sw_trade_info3", "further they came (next door, less than you paid)." },
            { "njord_sw_trade_buy", "Buy $1  ($2 c)" },
            { "njord_sw_alongside", "Bring her alongside." },
            { "njord_sw_alongside_hint", "Stand aboard the vessel you want refitted, or moor her here." },
            { "njord_sw_aboard", "Aboard." },
            { "njord_sw_moored", "Moored alongside." },
            { "njord_sw_refit_stars", "Refit: $1" },
            { "njord_sw_refit_none", "none" },
            { "njord_sw_maxed", "She is as good as this harbour can make her." },
            { "njord_sw_cannot_refit", "She cannot be refitted here — $1." },
            { "njord_sw_top_speed_none", "Top speed:  no cap on this hull — the refit will not raise one." },
            { "njord_sw_top_speed", "Top speed:  $1 → $2 m/s" },
            { "njord_sw_drive", "Drive:      ×$1        Hull:  ×$2" },
            { "njord_sw_cargo_one", "Cargo:  +$1 row" },
            { "njord_sw_cargo_many", "Cargo:  +$1 rows" },
            { "njord_sw_refit", "Refit" },
            { "njord_sw_first_title", "Every Viking gets one keel from me." },
            { "njord_sw_first_offer", "A $1, free, once — and she'll carry your name." },
            { "njord_sw_first_sink", "Sink her and that is your own story to tell." },
            { "njord_sw_asking", "Asking…" },
            { "njord_sw_claim", "Claim her" },

            // buying and refitting a hull
            { "njord_yard_nobody", "There is nobody here to sell to." },
            { "njord_yard_not_for_sale", "$1 is not for sale: $2." },
            { "njord_yard_cannot_pay", "You cannot pay for a $1." },
            { "njord_yard_launch_failed", "The $1 could not be launched. Nothing was taken." },
            { "njord_yard_payment_failed", "Your payment could not be taken." },
            { "njord_yard_launched", "$1 launched. She's yours." },
            { "njord_yard_no_refit", "This harbour does not refit hulls." },
            { "njord_yard_stand_aboard", "Stand aboard the vessel you want refitted." },
            { "njord_yard_maxed", "She is already as good as this harbour can make her." },
            { "njord_yard_cannot_refit", "She cannot be refitted here: $1." },
            { "njord_yard_cannot_pay_refit", "You cannot pay for the refit." },
            { "njord_yard_refitted", "Refitted to $1." },
            { "njord_yard_refitted_named", "$1 refitted to $2." },

            // why a price is missing (the shop quotes these)
            { "njord_cost_no_price", "no price is set" },
            { "njord_cost_none", "no cost is set" },
            { "njord_cost_no_db", "the item database is not up yet" },
            { "njord_cost_format", "\"$1\" is not PREFAB:AMOUNT" },
            { "njord_cost_amount", "\"$1\" has no positive amount" },
            { "njord_cost_no_item", "there is no item called \"$1\" in this world" },
            { "njord_cost_no_item_guess", "there is no item called \"$1\" in this world - did you mean \"$2\"?" },

            // the first hull
            { "njord_first_launch_failed", "The hull could not be launched. Speak to the Harbourmaster again." },
            { "njord_first_yours", "$1 is yours. Fair winds." },

            // trade goods at the Harbourmaster and at a far trader
            { "njord_trade_none", "The Harbourmaster has no trade goods today." },
            { "njord_trade_short_one", "$1 crate costs $2 coins; you have $3." },
            { "njord_trade_short_many", "$1 crates cost $2 coins; you have $3." },
            { "njord_trade_bought_one", "Bought $1 crate of trade goods for $2 coins." },
            { "njord_trade_bought_many", "Bought $1 crates of trade goods for $2 coins." },
            { "njord_trade_dropped_one", "$1 would not fit and is at your feet." },
            { "njord_trade_dropped_many", "$1 would not fit and are at your feet." },
            { "njord_trade_ship_far", "Ship them far in a $1's hold." },
            { "njord_trade_sold_one", "Sold $1 crate of trade goods for $2 coins. The coins are in her hold." },
            { "njord_trade_sold_many", "Sold $1 crates of trade goods for $2 coins. The coins are in her hold." },
            { "njord_trade_nothing_sold", "Nothing was sold." },

            // answers the server sends as English text (9L trap 2: "njord_wire_" lines are matched back on receipt)
            { "njord_wire_first_off", "This harbour gives nothing away." },
            { "njord_wire_first_who", "The Harbourmaster does not know who you are." },
            { "njord_wire_first_had", "You have had your hull from me. There is only the one." },
            { "njord_wire_first_nothing", "The Harbourmaster has nothing on the slipway." },
            { "njord_wire_first_no_slipway", "This harbour has no slipway yet." },
            { "njord_wire_sell_off", "Trade runs are turned off on this server." },
            { "njord_wire_sell_no_hold", "She has no hold." },
            { "njord_wire_sell_moor", "Moor her within $1 m of the trader." },
            { "njord_wire_sell_sailing", "She has to be moored, not sailing." },
            { "njord_wire_sell_in_use", "Someone has her hold open." },
            { "njord_wire_sell_no_coins", "There are no coins in this world." },
            { "njord_wire_sell_no_goods", "There are no trade goods in her hold." },

            // the Knarr's shop
            { "njord_shop_r_closed", "Her shop is shut." },
            { "njord_shop_r_sailing", "She is under way; wait until she is moored." },
            { "njord_shop_r_in_use", "Her hold is open; try again in a moment." },
            { "njord_shop_r_duplicate", "That deal was already made." },
            { "njord_shop_r_not_for_sale", "That is not for sale." },
            { "njord_shop_r_price_changed", "The price changed to $1 coins. Confirm again to buy at that price." },
            { "njord_shop_r_sold_out", "There is not that much left in her hold." },
            { "njord_shop_r_coins_short", "You do not have the coins." },
            { "njord_shop_r_hold_full", "Her hold has no room for the coins." },
            { "njord_shop_r_own_boat", "You cannot buy from your own Knarr." },
            { "njord_shop_r_owed_full", "Too many deals on her are still uncollected; collect yours first." },
            { "njord_shop_r_failed", "The deal could not be made." },
            { "njord_shop_bought_for", "Bought for $1 coins." },
            { "njord_shop_waiting", "The goods are waiting on her: $1 Collect them from her wares." },
            { "njord_shop_not_in_world", "you are not in the world." },
            { "njord_shop_need_coins", "you need $1 coins." },
            { "njord_shop_pack_full", "your pack is full." },
            { "njord_shop_bought", "Bought $1 for $2 coins." },
            { "njord_shop_no_answer", "She did not answer. Nothing was taken from you; try again." },
            { "njord_shop_title_shop", "$1: her shop" },
            { "njord_shop_title_wares", "$1: her wares" },
            { "njord_shop_your_coins", "Your coins: $1" },
            { "njord_shop_under_way", "She is under way: she sells only while moored." },
            { "njord_shop_owed_one", "$1 deal waiting for you to collect." },
            { "njord_shop_owed_many", "$1 deals waiting for you to collect." },
            { "njord_shop_collect", "Collect" },
            { "njord_shop_collect_tip", "Takes the goods you bought that are still waiting on her, and pays for them now." },
            { "njord_shop_unit_price", "$1 c" },
            { "njord_shop_confirm", "Confirm" },
            { "njord_shop_nothing", "Nothing she sells is in her hold." },
            { "njord_shop_too_dear", "That is $1 coins; you have $2." },
            { "njord_shop_asking", "Asking her..." },
            { "njord_shop_open", "Shop OPEN: only you can open her hold" },
            { "njord_shop_shut", "Shop shut: her hold is public" },
            { "njord_shop_price_hint", "A price in coins for each thing you will sell. Leave it blank to keep it." },
            { "njord_shop_hold_empty", "Her hold is empty: put what you want to sell in it first." },
            { "njord_shop_coins", "coins" },
            { "njord_shop_save", "Save the prices" },
            { "njord_shop_saved_one", "Saved: $1 thing for sale, shop open." },
            { "njord_shop_saved_many", "Saved: $1 things for sale, shop open." },
            { "njord_shop_saved_shut", "Saved; the shop is shut." },

            // 2.2.0: capsize recovery
            { "njord_capsize_over", "She has capsized!" },
            { "njord_capsize_righted", "Njord rights her. She floats true again." },

            // 2.2.0: tames on deck. $1 in a hint is the key; $1 in a line is the tame's name.
            { "njord_tame_hint_board", "[$1] Take aboard" },
            { "njord_tame_hint_ashore", "[$1] Set ashore" },
            { "njord_tame_hint_marked", "Marked to come with you ([$1] cancels)" },
            { "njord_tame_marked_board", "$1 will come aboard with you." },
            { "njord_tame_marked_ashore", "$1 will go ashore with you." },
            { "njord_tame_unmarked", "$1 stays where it is." },
            { "njord_tame_too_far", "$1 is too far away." },
            { "njord_tame_no_room", "No room on deck for $1." },
            { "njord_tame_refused", "$1: $2" },
            { "njord_tame_boarded_one", "$1 tame came aboard." },
            { "njord_tame_boarded_many", "$1 tames came aboard." },
            { "njord_tame_ashore_one", "$1 tame went ashore." },
            { "njord_tame_ashore_many", "$1 tames went ashore." },
            // Server refusals: sent as these English sentences, turned back into the reader's language by FromWire.
            { "njord_wire_tame_off", "Taking tames aboard is turned off on this server." },
            { "njord_wire_tame_not_tamed", "It is not tame." },
            { "njord_wire_tame_too_far", "It was too far from you." },
            { "njord_wire_tame_not_aboard", "You are not aboard that boat." },
            { "njord_wire_tame_capsized", "She is capsized; nothing can board her." },
            { "njord_wire_tame_bad_spot", "There is no safe spot for it there." },
            { "njord_wire_tame_busy", "It is already being moved." },
        };

        public const string KnarrDefaultName = "Knarr";
        public const string VendorDefaultName = "Harbourmaster";

        private static Dictionary<string, string> _current = English;

        /// <summary>The language Njord's words are in now (the last Localization.SetupLanguage).</summary>
        public static string Language { get; private set; } = "English";

        internal static void SetCurrent(string language, Dictionary<string, string> words)
        {
            Language = language ?? "English";
            _current = words ?? English;
        }

        /// <summary>A Njord word in the player's language, $1.. replaced by <paramref name="words"/>. Never throws; an unknown
        /// key comes back as itself.</summary>
        public static string L(string key, params object[] words)
        {
            string text;
            if (key == null) return string.Empty;
            if (!_current.TryGetValue(key, out text) && !English.TryGetValue(key, out text))
                text = key;
            return Insert(text, words);
        }

        /// <summary>The English line, for the log and for text that travels to other machines.</summary>
        public static string En(string key, params object[] words) =>
            Insert(English.TryGetValue(key, out string text) ? text : key, words);

        /// <summary>One of two keys by count: "_one" for exactly 1, else "_many" (each language words both as it can).</summary>
        public static string Count(string stem, int n, params object[] words)
        {
            var all = new object[(words?.Length ?? 0) + 1];
            all[0] = n;
            if (words != null) Array.Copy(words, 0, all, 1, words.Length);
            return L(stem + (n == 1 ? "_one" : "_many"), all);
        }

        private static string Insert(string text, object[] words)
        {
            if (words == null) return text;
            // Highest first, so "$1" never eats the start of "$10".
            for (int i = words.Length - 1; i >= 0; i--)
                text = text.Replace("$" + (i + 1), Word(words[i]));
            return text;
        }

        private static string Word(object w)
        {
            if (w == null) return string.Empty;
            if (w is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);
            return w.ToString();
        }

        // ─────────────────────────────────────────────────────────────
        // TEXT FROM ANOTHER MACHINE (9L trap 2)
        // ─────────────────────────────────────────────────────────────

        // A server answers some requests with an English sentence (a Njord 2.1.0 or 2.1.1 client on a 2.1.2 server reads it
        // as it is). The receiver turns a sentence it recognises back into its own language; anything else shows as sent.
        private static List<(string key, Regex match)> _wire;

        public static string FromWire(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            try
            {
                if (_wire == null)
                {
                    var list = new List<(string, Regex)>();
                    foreach (var kv in English)
                    {
                        if (!kv.Key.StartsWith("njord_wire_", StringComparison.Ordinal)) continue;
                        string pattern = "^" + Regex.Escape(kv.Value) + "$";
                        for (int i = 1; i <= 9; i++)
                            pattern = pattern.Replace(Regex.Escape("$" + i), "(?<w" + i + ">.+?)");
                        list.Add((kv.Key, new Regex(pattern, RegexOptions.CultureInvariant)));
                    }
                    _wire = list;
                }

                foreach (var (key, match) in _wire)
                {
                    Match m = match.Match(text);
                    if (!m.Success) continue;
                    var words = new List<object>();
                    for (int i = 1; i <= 9 && m.Groups["w" + i].Success; i++)
                        words.Add(m.Groups["w" + i].Value);
                    return L(key, words.ToArray());
                }
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Localization] A message from the server was shown as sent: {e.Message}");
            }

            return text;
        }
    }

    public static class NjordLocalization
    {
        public const string ResourcePrefix = "Njord.Translations.";
        public const string TemplateFile = "TEMPLATE-English.json";
        public static string OverrideDir => Path.Combine(Paths.ConfigPath, "Njord", "Translations");

        /// <summary>Every language Njord knows and its words: English, the built-in nine, and the player's overrides.</summary>
        public static readonly Dictionary<string, Dictionary<string, string>> Languages =
            new Dictionary<string, Dictionary<string, string>>();

        /// <summary>Languages and token counts loaded, for the log and the test driver.</summary>
        public static readonly Dictionary<string, int> Loaded = new Dictionary<string, int>();

        private static readonly AccessTools.FieldRef<Localization, Dictionary<string, string>> Translations =
            AccessTools.FieldRefAccess<Localization, Dictionary<string, string>>("m_translations");

        private static bool _setUp;

        /// <summary>From Plugin.Awake: reads the built-in and the override files once. Harmless on a headless server.</summary>
        public static void Setup()
        {
            if (_setUp)
                return;
            _setUp = true;

            Languages.Clear();
            Languages["English"] = new Dictionary<string, string>(NjordText.English);

            try { LoadEmbedded(); }
            catch (Exception e) { NjordDebug.Warn($"[Localization] Built-in translations not loaded (English stays): {e.Message}"); }

            try { LoadOverrides(); }
            catch (Exception e) { NjordDebug.Warn($"[Localization] Translation overrides not loaded: {e.Message}"); }

            Loaded.Clear();
            var parts = new List<string>();
            foreach (var kv in Languages)
            {
                Loaded[kv.Key] = kv.Value.Count;
                parts.Add($"{kv.Key} {kv.Value.Count}");
            }
            Plugin.Log?.LogInfo($"Localization: {Loaded.Count} languages ({string.Join(", ", parts)}) of {NjordText.English.Count} tokens.");

            WriteTemplate();
        }

        /// <summary>The words for <paramref name="language"/>: English under the language, then the admin's ship and
        /// vendor names when they are not the defaults.</summary>
        public static Dictionary<string, string> WordsFor(string language)
        {
            var words = new Dictionary<string, string>(NjordText.English);
            if (!string.IsNullOrEmpty(language) && language != "English" && Languages.TryGetValue(language, out var lang))
                foreach (var kv in lang)
                    words[kv.Key] = kv.Value;
            else if (Languages.TryGetValue("English", out var en))
                foreach (var kv in en)
                    words[kv.Key] = kv.Value;   // an English override file

            string knarr = NjordConfig.Knarr_Name != null ? NjordConfig.Knarr_Name.Value?.Trim() : null;
            if (!string.IsNullOrEmpty(knarr) && knarr != NjordText.KnarrDefaultName)
                words["njord_knarr"] = knarr;

            string vendor = NjordConfig.Vendor_Name != null ? NjordConfig.Vendor_Name.Value?.Trim() : null;
            if (!string.IsNullOrEmpty(vendor) && vendor != NjordText.VendorDefaultName)
                words["njord_harbourmaster"] = vendor;

            return words;
        }

        /// <summary>From the Localization.SetupLanguage postfix, at load and when a synced name changes: puts Njord's words
        /// for <paramref name="language"/> into Valheim's dictionary and empties its cache.</summary>
        public static void Apply(Localization loc, string language)
        {
            if (!_setUp)
                Setup();

            if (string.IsNullOrEmpty(language))
                language = NjordText.Language;

            Dictionary<string, string> words = WordsFor(language);
            NjordText.SetCurrent(language, words);

            if (loc == null)
                return;

            try
            {
                Dictionary<string, string> map = Translations(loc);
                foreach (var kv in words)
                    map[kv.Key] = kv.Value;

                // Localize keeps an LRU cache of what it has already translated: without a flush a renamed Knarr (a config
                // edit, or the server's synced name arriving after the client set up its language) keeps the old name.
                object cache = AccessTools.Field(typeof(Localization), "m_cache")?.GetValue(loc);
                cache?.GetType().GetMethod("EvictAll")?.Invoke(cache, null);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Localization] Could not add Njord's words: {e.Message}");
            }
        }

        private static void LoadEmbedded()
        {
            Assembly asm = typeof(NjordLocalization).Assembly;
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal))
                    continue;
                string lang = name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - ".json".Length);
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(name))
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        Merge(lang, r.ReadToEnd(), "built-in " + lang);
                }
                catch (Exception e)
                {
                    NjordDebug.Warn($"[Localization] Built-in {lang} translation skipped: {e.Message}");
                }
            }
        }

        private static void LoadOverrides()
        {
            string root = OverrideDir;
            if (!Directory.Exists(root))
                return;

            foreach (string dir in Directory.GetDirectories(root))
            {
                string lang = Path.GetFileName(dir);
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        Merge(lang, File.ReadAllText(file, Encoding.UTF8), file);
                        Plugin.Log?.LogInfo($"Translation override loaded: {lang}/{Path.GetFileName(file)}");
                    }
                    catch (Exception e)
                    {
                        Plugin.Log?.LogWarning($"Translation override {file} skipped: {e.Message}");
                    }
                }
            }
        }

        private static void Merge(string lang, string json, string source)
        {
            if (string.IsNullOrEmpty(lang) || !char.IsUpper(lang[0]))
            {
                Plugin.Log?.LogWarning($"{source}: '{lang}' is not a Valheim language name (e.g. German, Portuguese_Brazilian); skipped.");
                return;
            }

            Dictionary<string, string> parsed = FlatJson.Parse(json);
            if (!Languages.TryGetValue(lang, out var words))
                Languages[lang] = words = new Dictionary<string, string>();

            int unknown = 0;
            foreach (var kv in parsed)
            {
                string key = kv.Key.TrimStart('$');
                if (string.IsNullOrEmpty(kv.Value)) continue;            // empty = "not translated yet": English shows
                if (!NjordText.English.ContainsKey(key)) { unknown++; continue; }
                words[key] = kv.Value;
            }
            if (unknown > 0)
                Plugin.Log?.LogWarning($"{source}: {unknown} unknown key(s) ignored.");
        }

        // The current English source next to the overrides, for anyone writing a translation. It sits at the folder's top
        // level, where nothing is loaded from, and is rewritten only when the English changed.
        private static void WriteTemplate()
        {
            try
            {
                string text = FlatJson.Write(NjordText.English);
                string path = Path.Combine(OverrideDir, TemplateFile);
                if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == text)
                    return;
                Directory.CreateDirectory(OverrideDir);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Localization] Translation template not written (non-fatal): {e.Message}");
            }
        }
    }

    /// <summary>
    /// A JSON object of string values, nothing more: what a translation file is. Njord carries no JSON library, and this
    /// is the whole of what it needs. Anything else (a nested object, a number, a trailing comma) is an error, and the file
    /// is skipped with a warning.
    /// </summary>
    public static class FlatJson
    {
        public static Dictionary<string, string> Parse(string json)
        {
            var result = new Dictionary<string, string>();
            int i = 0;
            if (json == null) throw new FormatException("empty file");
            if (json.Length > 0 && json[0] == '﻿') i++;   // a BOM is tolerated here; check_translations refuses it in the repo

            Skip(json, ref i);
            Expect(json, ref i, '{');
            Skip(json, ref i);
            if (Peek(json, i) == '}') { i++; return End(json, i, result); }

            while (true)
            {
                Skip(json, ref i);
                string key = ReadString(json, ref i);
                Skip(json, ref i);
                Expect(json, ref i, ':');
                Skip(json, ref i);
                string value = ReadString(json, ref i);
                result[key] = value;
                Skip(json, ref i);
                char c = Peek(json, i);
                if (c == ',') { i++; continue; }
                if (c == '}') { i++; return End(json, i, result); }
                throw new FormatException($"',' or '}}' expected at character {i}");
            }
        }

        private static Dictionary<string, string> End(string json, int i, Dictionary<string, string> result)
        {
            Skip(json, ref i);
            if (i < json.Length) throw new FormatException($"text after the closing '}}' at character {i}");
            return result;
        }

        private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static void Expect(string s, ref int i, char c)
        {
            if (Peek(s, i) != c) throw new FormatException($"'{c}' expected at character {i}");
            i++;
        }

        private static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("a string never ends");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("a string never ends");
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("a \\u escape is cut short");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException($"unknown escape \\{e} at character {i - 1}");
                }
            }
        }

        public static string Write(Dictionary<string, string> words)
        {
            var sb = new StringBuilder("{\n");
            int n = 0;
            foreach (var kv in words)
            {
                sb.Append("  ").Append(Quote(kv.Key)).Append(": ").Append(Quote(kv.Value));
                sb.Append(++n < words.Count ? ",\n" : "\n");
            }
            return sb.Append("}\n").ToString();
        }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
