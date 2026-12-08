<!-- README schema v4 -->
<!--
  SOURCE of the store README (README schema v4 since 2.2.0 = v3.1 plus proper screenshots). Edit THIS file, then build (the
  csproj runs tools/fold.py, which forges the page) or run:  py -3 tools/fold.py --version <x.y.z> --dist HexiumDist --dll bin/Njord.dll
  The fold forges HexiumDist/README.md from it with ../libs-Tools/readme-forge/forge_readme.py --schema 4. Never edit that output.
  Numbers that live in code come from readme_gen.py ({{gen ...}}); every setting name goes through {{key ...}}, so a renamed
  setting stops the build instead of leaving a stale page. ONE what's-new section (the current NEW IN); older notes live in
  CHANGELOG.md only. Pictures: only {{shot screenshots/NN-what.ext | alt | caption}}, each recorded in screenshots/shots.json
  (taken by tools/njord-autotest on the DLL that ships); the forge writes the address pinned to the release tag.
-->
# ⚓ Njord

{{rune ᛚ | NJORD | MASTER OF THE SEA | c9a227}}
{{badge VERSION | {{version}} | 8b1e1e}}
{{badge SERVER + CLIENTS | INSTALL ON BOTH | 1f4e79}}

| 🏁 **Top speed** | 🏗️ **1 free hull** | ⛵ **{{gen hold_slots}} slots** | 🔒 **Synced** |
|:-:|:-:|:-:|:-:|
| set per hull | per character, at the harbour | in the Knarr's hold | every number, from the server |

> *Njord, god of the sea, has watched you put a Karve into the same rock nine times. He does not love your steering. He tolerates it. So he sent a shipwright to the shore, gave your rudder some teeth, and told the wind it may — if you ask nicely — blow the way you are going.*

### Take the helm. She answers now.

Njord rebuilds how Valheim's ships handle: a rudder that bites, sails that pull like they mean it, a wind you can fight or tame, and a top speed of its own for each hull it knows — the vanilla hulls and the OdinShip and OdinShipPlus ones. Every number is the server's, synced to every player.

Then it gives the sea a harbour. **A Harbourmaster on your shore** sells hulls for timber, hands every character **one free Karve**, and **refits** the rest up to four stars. And it finishes the merchant ship Valheim left half-built: **the Knarr**, with a big hold, a **shop on her deck** and **trade runs** that pay by the kilometre. Name your ships, watch them on a clean **HUD**, leave a **runic wake** behind you — and, if you want, let a Discord bot read your fleet's records.

{{shot screenshots/01-knarr-under-sail.jpg | The Knarr under a striped sail on open water, a red awning over her deck and a wooded shore behind | The Knarr, the merchant ship Njord finishes, under sail.}}

---

{{rune ᛞ | NEW IN {{version}} | THE SEA GIVES BACK WHAT IT TAKES | 8b1e1e}}

**A capsized boat rights herself.** Roll her over in a storm, on a rock or on a sea serpent, and she panics for {{gen set_Capsize_PanicSeconds}} seconds — vanilla's upside-down damage still bites while she does — then Njord rights her: the same heading, lifted clear of the water, sail struck. It is the server that watches every hull near a player and gives the order, so it happens the same way for everyone aboard.

{{shot screenshots/02-capsize-righted.jpg | A Karve floating upright on the sea in a burst of blue runes, her sailor swimming beside her | Seconds after a capsize: upright again, on the same heading.}}

**Bring your tames aboard.** Look at a tame and press **{{gen tame_key}}** to mark it; when you board, every marked tame within {{gen set_Tames_TransferRange}} m is set on open deck beside you, clear of the mast and the ladders. Land, and the marked ones on your boat go ashore with you. **{{gen tame_key}}** again cancels. The server checks every tame it moves: tamed, in range, a real spot on that very boat.

{{shot screenshots/03-tames-on-deck.jpg | A tamed wolf and a tamed boar standing on the deck of a Karve beside the mast | Marked on the shore, set on her deck the moment you board.}}

**And they keep to the deck.** A tame on Stay stands where it is while she sails; a tame on Follow walks the deck after you but will not walk or jump over the side. Leave the boat and it waits aboard.

{{shot screenshots/04-tame-stay-sailing.jpg | A tamed wolf on Stay holding its place on the deck of a Karve under way | A wolf on Stay keeps its place on deck while she sails.}}

⚠️ **{{version}} is an update everyone takes together**: the server and every player need it (new settings and new messages between them). A 2.1 player cannot join a {{version}} server, and the other way round.

---

{{rune ᚾ | BEFORE YOU INSTALL | READ THIS | b8860b}}

| | If… | Then… |
|---|---|---|
| 🤝 | you play on a **server** | the server and every player run Njord, and update together. The server's settings are locked and synced to everyone. |
| 🏝️ | your world is **established** and everyone spawns at their own base | the Harbourmaster may never place herself — nobody visits the world spawn. An admin posts her with `njord.harbour.place`, standing where the players are. |
| 🐢 | your crews sail **Longships or Drakkars** | each hull has a top speed ({{key MaxSpeed_Longship}}, {{key MaxSpeed_Drakkar}} and the rest). Raise them in the config if you don't want a ceiling. |
| 📦 | you turn on **cargo refits** | lowering them later, or removing Njord, destroys whatever sits in the lost rows. They are off out of the box. |
| 🛡️ | you ever **remove Njord** | run `njord.harbour.remove all` first, standing where your players' harbours are: it dismisses the Harbourmasters loaded on your machine. One in a zone that is not loaded stays in the save as an object nothing can build — harmless, she just fails to appear. |
| ⛵ | you built **Knarrs** and then remove Njord | each one goes back to vanilla's unfinished Trailership (no hull, a helm that errors). Her hold's contents stay in the save; trade-goods crates are Njord's and disappear. |

---

{{rune ᚱ | I | THE HELM | c9a227}}

**Your longship finally answers the helm.**

| Part | What it does |
|---|---|
| 🪝 **Steering** | a steering multiplier makes the rudder bite; a steering gate stops the jitter as you take the helm |
| 💨 **Acceleration** | a smoother, more realistic sailing curve out of the box; forward and reverse force are yours to set |
| ⛵ **Sails** | Base, Half and Full sail each pull with their own force |
| ↩️ **Reverse kick** | a quick burst astern to back out of a rocky harbour |
| 🏁 **A top speed per hull** | Raft, Karve, Knarr, Longship, Drakkar, and the OdinShip and OdinShipPlus hulls Njord knows |
| 🤝 **One helmsman per ship** | the server tracks who holds each helm — two crewmates never both claim her, and the helm passes cleanly between players |
| 🧮 **Typo-proof** | every value is clamped, so a bad number can never hand the physics NaN or Infinity |

<details>
<summary>📖 <b>Read the saga</b> — handing over the helm, and how the caps work</summary>

**The helm changes hands the way vanilla hands over a hull.** When the server names a new helmsman, the machine that was simulating the ship passes it to them on the spot, in one exchange. No tug-of-war between two machines, so no jitter, no hull snapping under the crew, no deck throws, and no helm that steers but will not take forward or back. A helmsman whose connection drops — logout, timeout or crash — has their helm released for everyone, so a ship is never bound to someone who can no longer let go.

**She keeps her way.** Step back from the rudder and your ship sails on, as in vanilla, until you actually leave the boat.

**Each ship knows who is aboard**, exactly — a crew standing on the seam between two deck volumes no longer piles up phantom passengers that leave a hull unresponsive.

**Every hull Njord knows has a cap of its own**, matched to the prefab the game really uses: the vanilla hulls, the Knarr, and the OdinShip and OdinShipPlus hulls on Njord's list (each gets a `MaxSpeed_` setting when that mod is installed). A hull from another mod that Njord does not know is left uncapped. Set a cap above what a hull can physically reach and the limiter is, in effect, off.

</details>

---

{{rune ᛇ | II | THE WIND | c9a227}}

**Sail the wind Valheim gives you — or the one you wish it gave.**

| Part | What it does |
|---|---|
| 🌬️ **Full wind, always** | on out of the box: a perfect tailwind whatever the sky says ({{key Wind_AlwaysFull}}). Turn it off to sail the real wind. |
| 🧭 **An honest wind needle** | grab the rudder and the HUD shows the true wind at once — no slow swing round from zero |
| 🌊 **Blended with the game's** | Njord's wind physics blend with Valheim's natural winds |
| ⏳ **A grace period** | when the wind turns against you, you feel the dead zone first — {{gen set_Wind_GracePeriodDelay}} s by default ({{key Wind_GracePeriodDelay}}) — before any assist steps in |
| 🧪 **Experimental assists** | {{key Wind_NoDeadZone}} nudges you out of the dead zone; {{key Wind_BlendToFull}} blends a crosswind toward a tailwind. Both opt-in. |

---

{{rune ᚷ | III | THE HARBOURMASTER | c9a227}}

**A shipwright on your shore, selling hulls for timber.**

| You | It |
|---|---|
| **Find her** | on the shoreline nearest the world spawn, the first time anyone loads that zone — or wherever an admin posts her |
| **Use** on her | opens her shipyard: **Hulls** · **Refit** · **Your First Hull** · **Trade Goods** |
| **Claim your first hull** | a free **Karve**, once per character on this server, already named `<your name>'s Pride` |
| **Buy a hull** | paid in materials, a list per hull set by the server — no coins. She launches in *that* Harbourmaster's slipway, not at another harbour thousands of metres away |
| **Post another** | `njord.harbour.place` posts one more; the others stay, and every harbour is remembered across restarts |
| **Post her on a dock** | she stands on the pier, jetty or deck you built, not on the seabed beneath it |
| **Move her window** | it drags by any empty part and opens there next time, scrolls on a small screen, and steps aside when your inventory or the menu opens |

{{shot screenshots/05-shipyard-window.jpg | The Harbourmaster's shipyard window in its gilt frame, with the Hulls tab open and the materials each hull costs | Use on the Harbourmaster opens her shipyard: four tabs, priced in materials.}}

<details>
<summary>📖 <b>Read the saga</b> — where she stands, the free hull, and what her shop touches</summary>

**Where she appears.** She takes her post the first time anyone loads the zone nearest the world spawn, and keeps it across restarts. A dedicated server loads a zone only while somebody is standing in it, so on a world where everyone spawns straight into their own base she may never appear by herself — and the log says so plainly rather than going quiet. New worlds place her on their own, because the first thing anyone does is stand at the spawn.

**Placing her is done from your own game.** The shoreline is found by raycast and she is seated on settled ground, and a dedicated server has no colliders or heightmaps outside the world origin: it decides, it cannot measure. So your machine sites her, and the server checks you against its `adminlist.txt` and records where she went. The server's half of an answer prints in the **server** log; what your own machine can see prints in your console. `njord.harbour.placeat` needs that zone loaded on your machine — if in doubt, stand there and use `njord.harbour.place`.

**She stands on what you built.** Njord seats her once, at the moment she is posted, on every solid surface at that spot — terrain, your pieces, the world's own structures — but never on a boat moored under her, and never on a roof over her head, so in a boathouse she stands on the deck. For half a minute afterwards Njord watches that she has not sunk into ground still settling, and lifts her if she has.

**When she never appeared**, `njord.harbour.find` reports the world spawn, whether that zone is loaded, and whether the shoreline search finds an acceptable site — which tells *"the search never ran"* from *"the search ran and rejected everything"*. Those look identical in a log and have completely different fixes.

**The free hull is the one thing the server keeps.** Buying follows vanilla's own trust model — you pay out of your own inventory — but a grant that can be repeated is not a grant. Who has had theirs is decided on the server, against a ledger keyed by the character's player ID and kept in the server's `BepInEx/config/Njord/` folder, and the row is written *before* the boat is handed over: a crash mid-grant costs a boat rather than handing out a second one. A new character is a new player, so it may claim its own; `njord.firstboat.revoke` gives one back. A gift is not a christening either — you did not name her, so she does not count toward your christenings.

**Her own shop, not Haldor's.** Vanilla's shop can only count coins, and Njord's prices are lists of materials, so Njord draws its own. It touches only her own hover and Use; every other trader behaves as vanilla, apart from the one option the Knarr's trade runs add while a Knarr with crates is moored beside them. Hulls carry the names the game gives them, translated, modded hulls included, and the window wears the same gilt frame as VikingOS's. Costs are written as prefab names ({{key Vendor_Cost_Karve}} is `{{gen set_Vendor_Cost_Karve}}`), the same string in every language. A cost naming an item this world does not have leaves that hull on her list as **Not for sale**, with the reason shown, rather than selling it cheap; with {{key Debug_Enable}} on, the reason is in the log too.

</details>

---

{{rune ᛏ | IV | REFITS | c9a227}}

**Raise a hull from one star to four.**

| You | It |
|---|---|
| **Stand aboard at the harbour**, or moor alongside | the **Refit** tab offers her next star |
| **Pay {{gen refit_costs}} her price** | she climbs to ⭐2, ⭐3, ⭐4 — anyone aboard may pay |
| **Read the panel** | her top speed in **m/s, before and after** — `{{gen refit_example}}`, never a bare multiplier |
| **Take the helm** | her stars show on the helm hover and in the HUD |

<details>
<summary>📖 <b>Read the saga</b> — what a star is worth, and the one refit that can cost you</summary>

**What a star is worth is the server's business.** {{key Upgrade_Tier2}}, {{key Upgrade_Tier3}} and {{key Upgrade_Tier4}} are lines of `speed`, `accel`, `health` and `cargo` values against the hull's **base** figures, never compounding — so a ⭐4 hull is exactly base × her own tier's numbers, however she got there.

**`speed` raises the cap; `accel` raises the boat.** If your `MaxSpeed_` values sit above what a hull can physically reach, the cap is not what holds her back and `speed` does nothing at all — `accel` is the only key that makes her faster there, and it still helps on a default server by reaching the cap sooner. Its return is sub-linear, because drag rises with speed, so the defaults are a starting point to measure, not a promise. That is why the panel quotes m/s you can check against your own HUD, and tells you outright when a hull has no cap at all.

**A refit neither heals nor hurts her.** Raising her maximum health scales what she has now by the same factor, so a battered boat leaves the yard exactly as battered as she arrived, with a bigger hull around it.

> ⚠️ **`cargo` is the one refit that can destroy items** — an item in a slot that stops existing is gone. It is `0` in every tier out of the box, and Njord never shrinks a hold within a session; lowering it later, or removing Njord, takes those rows away with whatever is in them.

</details>

---

{{rune ᚠ | V | THE KNARR | c9a227}}

**A merchant ship, a shop on her deck, and a reason to sail far.**

| Part | What it is |
|---|---|
| ⛵ **The Knarr** | heavier and a little slower than a Longship ({{key MaxSpeed_Knarr}} {{gen set_MaxSpeed_Knarr}} m/s), with a **{{gen set_Knarr_HoldWidth}} × {{gen set_Knarr_HoldHeight}} hold** — {{gen hold_slots}} slots against a Longship's 18. A Trailership already in your world loads finished |
| 🔨 **Two ways to get one** | the hammer, near a workbench: `{{gen set_Knarr_Recipe}}` ({{key Knarr_Recipe}}) — or the Harbourmaster, for the same ({{key Vendor_Cost_Knarr}}) |
| ⚖️ **Cargo weighs** | her speed cap is whole up to {{gen set_Knarr_CargoLightKg}} kg in the hold and falls to {{gen pct_Knarr_CargoHeavySpeed}} of itself at {{gen set_Knarr_CargoHeavyKg}} kg — it bites where the cap is what holds her back |
| 🪙 **A floating shop** | her builder prices what is in her hold (**Alt + Use** on it) and opens shop; while it is open the hold is the builder's alone, and anyone else browses her wares and buys while she is moored |
| 🧭 **Trade runs** | the Harbourmaster's **Trade Goods** tab sells crates ({{gen set_Trade_GoodsPrice}} coins). A crate weighs {{gen crate_kg}}, does not stack and will not go through a portal. Sell them out of her hold at any trader: buying next door loses money, a 5 km run pays nearly 4× |

{{shot screenshots/06-knarr-shop-window.jpg | A Knarr's shop window where her owner sets a price in coins for each thing in her hold | A floating shop: her owner prices her hold in coins, and buyers pay while she is moored.}}

<details>
<summary>📖 <b>Read the saga</b> — what was unfinished, how a deal settles, and what the shop cannot check</summary>

**What Valheim left.** The Trailership is a real prefab no hammer offers: a Longship given a trader's deck and then abandoned. Her hull has no mesh, her mast and figurehead have no material, her sail is a frozen pre-1.0 cloth, and taking her helm throws an error. Njord builds the Knarr from a working Longship carrying that deck, slims the hull 25 mm a side so the shields hang clear of the planking, fills in the shields (the Trailership's left only the iron rims), and reefs the sail so it clears the awnings at every angle the mast swings to. She keeps the vanilla prefab name, so a Trailership already in a world loads finished.

**How a deal settles** follows Valkyrie's Cargo. A deal carries the price you saw: if her builder changed it meanwhile, the line turns amber and asks you again. A deal is never settled twice. Nothing leaves your pack until she answers, and goods that do not fit in your pack wait on her for you to collect — once, never twice — even if you drop out mid-deal or the server restarts.

**What the shop cannot check.** The hold's side is exact: two buyers cannot both take her last item, and prices are checked in one place. But your coins live in your own game, so a modified client could take goods without paying. Vanilla's own containers draw the same line.

**A crate remembers where it was bought.** That is why crates do not stack, and why a run pays by the kilometre it actually covered: `{{gen trade_formula}}`, capped at {{gen set_Trade_CapMultiplier}}×. The coins go into her hold, which selling always has room for.

</details>

---

{{rune ᚲ | VI | NAMES · HUD · WAKE | c9a227}}

**Name her, read her, and leave runes in her wake.**

| Part | What it gives you |
|---|---|
| 🪶 **Christen your ship** | **Alt + Use** at the helm — up to {{gen name_max}} characters, stored on the ship herself, seen by every player |
| 🏷️ **Her name, everywhere** | on the helm hover, the crosshair label and the top of the HUD |
| 🧭 **The Njord HUD** | steering, speed, waterline, hull integrity, wind blend, readiness, and her name and hull type — **F7** hides it, **drag** moves it |
| ✨ **Runic wake** | glowing runes behind your ship, in the server's colour ({{key VFX_Color}}), growing with speed and sail — seen by every player, at no cost to the server |
| 🌍 **Your language** | every Njord word follows your game language: English, German, French, Spanish, Portuguese (BR), Russian, Polish, Chinese, Korean or Japanese (machine translated until a native speaker corrects them; fix a word yourself in the Toolbox) |

{{shot screenshots/07-helm-readout.jpg | The Njord HUD beside a Knarr at sea, showing waterline, hull integrity, steering, speed and wind | The Njord HUD: F7 hides it, a drag moves it.}}

---

{{rune ᚨ | VII | THE SHIP'S LOG | c9a227}}

**Your fleet's records, for a Discord bot, a dashboard or a status page.** Off until the server turns it on.

| Part | What it records |
|---|---|
| ⚓ **Fleet census** | how many hulls exist in the world, by type |
| 🏁 **Speed records** | the fastest each hull type has gone — who was at the helm, when, the cap in force and her refit tier |
| 🧭 **Sailor stats** | distance sailed, time at the helm, hulls helmed, wrecks, christenings, and each sailor's best on every hull |
| 🙈 **Fleet without names** | {{key Barrkbot_Sailors_Enable}} off leaves the sailor files out (the helmsman still appears in `speed_records`) |

<details>
<summary>📖 <b>Read the saga</b> — the files, and why they never lie with a zero</summary>

With {{key Barrkbot_Enable}} on, the **server** writes `barrkbot_boats.json` to `BepInEx/config/Njord/`: `world_boats`, the census by prefab, and `speed_records`, one per hull type. Players' games sample the speed of the ship they steer and report their bests; only the server writes. Records survive restarts in `njord_speed_records.tsv` beside the export, and every file is written whole, so a reader never catches one half-written.

**Absence is honest.** A hull missing from the census means none exist; missing from the records, nobody has sailed one; `cap_in_effect` is `null` when no cap applied; `world_boats` is `null` until the first count finishes. None is ever reported as a zero. Each record also carries `samples_observed` and `samples_recorded` — the second is the sample size behind `top_speed`, after {{key Barrkbot_MinSpeed}} has discarded the drifting.

**Where a cap is in force, `top_speed` settles on it** — it measures the cap, not the hull — so the lasting content of a record is the `helmsman` and `recorded_at`. A `null` cap on a capped server is an admin signal: a hull Njord has no cap for, such as a boat from another mod. A reader checking `top_speed <= cap_in_effect` should skip nulls rather than fail them.

**Sailor stats are split by subject, never by rows**: `barrkbot_sailors.json` (distance, helm time, hulls helmed, last seen), `barrkbot_wrecks.json` (wrecks, christenings and the world totals) and `barrkbot_hull_bests.json` (one flat row per sailor × hull). Every file holds every sailor, keyed by persistent player ID with the name beside it, so any ranking sits on a complete base. A sailor's best is `personal_best_speed`; `top_speed` only ever means the world record for a hull.

**A wreck is a hull destroyed by damage** — not one you dismantled, not one that rotted at her mooring — and a hull lost with nobody at the helm is unattributed, not blamed on whoever last touched her. **Distance is counted once**, on the machine that owns the hull, so sailing in company never banks the same miles twice.

**Big rosters roll over.** Past {{key Barrkbot_RowBudget}} characters of rows, a collection continues into `_2`, `_3` and so on, each part carrying `part`, `part_of`, and a `_leaders` block — the top three per field, worked out across the *whole* collection before the split, so every part names the true leader. Leftover parts are swept when the roster shrinks. A growing roster is the writer's job, never a reason to ship a new build.

**Not included:** a per-player leaderboard across hulls. "Who holds the Longship record" has an answer; "who is the fastest sailor on the server" does not.

</details>

---

{{rune ᛉ | VIII | AT SEA | c9a227}}

**What Njord keeps safe: your boat, and what rides in her.**

| Part | What it does |
|---|---|
| 🛟 **Capsize recovery** | a boat on her side or upside down rights herself after {{gen set_Capsize_PanicSeconds}} s ({{key Capsize_PanicSeconds}}): heading kept, lifted clear, sail struck. {{key Capsize_AutoRight}} turns it off |
| 💢 **The price of capsizing** | vanilla's upside-down damage still hits during the panic; {{key Capsize_BlockUpsideDamage}} spares her |
| 🐺 **Tames aboard** | **{{gen tame_key}}** on a tame marks it; board and it comes with you, land and it goes ashore with you ({{key Tames_Enable}}, {{key Tames_TransferRange}}) |
| ⚓ **Tames stay aboard** | Stay holds its place on a sailing deck; Follow walks the deck but never over the side ({{key Tames_DeckKeeping}}) |
| 🔧 **Auto boat repair** | off out of the box: {{key BoatRepair_Enable}} has the server bring every damaged boat back to full health every {{key BoatRepair_Interval}} seconds, at sea or moored, refit stars included |

<details>
<summary>📖 <b>Read the saga</b> — who decides, and what a tame can and cannot do</summary>

**The server decides, the boat's own game does it.** The server looks at every hull around each player and counts how long she has lain capsized. When the panic is over it orders the one game that is simulating her to right her — and that game first checks, in its own world, that she really is capsized, so a stray or forged order does nothing.

**A tame is moved by the server, never by your game.** Your game only asks: these tames, onto this boat, at these spots. The server checks each one against its own world — tame, within reach of *you* (not of a position anyone sent), the spot really on that boat's deck and the boat not capsized, or the shore spot beside you and above the water — then moves it the way a server must move a creature someone else's game is running: it takes it for a moment, sets it down, and hands it back. A tame on Stay is told its new spot, so it does not walk back to the beach.

**Anyone may bring any tame aboard**, as anyone may already tell it to follow. Only marked tames move, and only within {{key Tames_TransferRange}} of you.

**On deck, Stay means still.** Valheim's Stay is a point on the map; a boat moves away from it. Njord stops a Stay tame's own wandering while it stands on a deck, so the boat carries it. A Follow tame may go anywhere on the deck, but a step or a jump that would leave it is refused. A ridden mount is left alone.

**Repair** is done through the game of whoever is aboard or near (vanilla's own repair message), or by the server when nobody is.

</details>

---

{{rune ᛃ | THE LEDGER | WHAT THE SEA ALLOWS AND PAYS | 3d3d3d}}

**Out of the box, read from the code.** Top speeds are caps in m/s; each 🟩 or 🟧 is what a crate of trade goods earns or loses against its price.

{{gen ledger}}

---

{{rune ᚠ | THE TOOLBOX | QUICK START · KEYS · COMMANDS | 1b1b1b | 8b1e1e | e8c35a}}

**First ten minutes:** install with a mod manager, or unzip into `BepInEx/plugins` → launch once → walk to the shore by the world spawn → **Use** on the Harbourmaster and claim your Karve → take the helm → **Alt + Use** to name her → **F7** if you want the HUD out of the way.

| Key | What it does |
|---|---|
| **Use** on the Harbourmaster | opens her shipyard (**Esc** closes it) |
| **Alt + Use** at the helm | christen your ship |
| **Alt + Use** on a Knarr's hold | her builder sets prices; anyone else browses her wares |
| **Alt + Use** on a trader | sell the trade goods in a Knarr moored within {{gen set_Trade_SellRadius}} m |
| **{{gen tame_key}}** looking at a tame | mark it to come aboard with you, or go ashore when you land; again to cancel ({{key Tame Board Key}}) |
| **F7** | HUD on / off |
| **Drag** the HUD | move it |

| Command (F5 console; admins only unless noted) | What it does |
|---|---|
| `njord.harbour.place` | post a Harbourmaster where you stand |
| `njord.harbour.placeat <x> <y> <z>` | the same, at world coordinates |
| `njord.harbour.find` (anyone) | every Harbourmaster on record and how far away — or why there is none. On a dedicated server it prints in the server's log, without distances |
| `njord.harbour.remove` | dismiss the one near you; `njord.harbour.remove all` for every one loaded on your machine |
| `njord.harbour.forget <metres>` | forget the harbour sites within that many metres of you (1 to 1000) |
| `njord.harbour.forget <x> <y> <z> [metres]` | forget the sites near a point (30 m unless given) |
| `njord.harbour.forget all` | forget every site. A bare `njord.harbour.forget` does nothing |
| `njord.firstboat.revoke <playerID>` | give a character their free hull back |
| `njord.whoami` (anyone) | what Njord thinks your identity and admin status are, and why |

*Alt is the game's alternate key: Left Shift unless you rebound it. Three more commands, `njord.dumpvfx`, `njord.vfx.orientation` and `njord.testtrail`, are for bug reports and need no admin.*

<details>
<summary>🛠️ <b>Post the Harbourmaster on an established world</b></summary>

Stand on the shore where your players actually gather, facing the water, and type `njord.harbour.place` in **your own game's** console (F5) — not the server console, which has no ground to measure. The slipway is worked out from the water in front of you. The server checks its `adminlist.txt`, records her, and prints its half of the answer in the server log. If it says you are not an admin, `njord.whoami` shows why your machine thinks so.

</details>

<details>
<summary>🛠️ <b>Set hull prices</b></summary>

In `12 - Shipwright`, each vanilla hull has a `Vendor_Cost_` line (`Raft`, `Karve`, `Longship`, `Drakkar`) and {{key Vendor_Cost_Default}} covers every other hull, modded ones included. A hull is matched by its prefab name, so a modded hull with "longship" in its name pays the Longship price. The Knarr's price is {{key Vendor_Cost_Knarr}}, in section `14 - Knarr`. Write `PREFAB:AMOUNT`, comma separated — for example `FineWood:60,DeerHide:20,BronzeNails:80`. {{key Vendor_HullList}} picks which hulls she sells, in order; empty sells every hull in the world.

</details>

<details>
<summary>🛠️ <b>Fix a word, or add your language</b></summary>

Njord writes `BepInEx/config/Njord/Translations/TEMPLATE-English.json` on first start. Copy the lines you want into `BepInEx/config/Njord/Translations/<Language>/anything.json` (the language as the game names it: `German`, `Portuguese_Brazilian`, `Swedish`...) and change the words; they win over the built-in ones, key by key, and a key you leave out stays as it was (English for a new language). Keep `$1`, `$2`, `$3`: they are the numbers and names put in. A broken file is skipped with a warning in the log, never an error. On a server, {{key Knarr_Name}} and {{key Vendor_Name}} still win when an admin changed them from `Knarr` and `Harbourmaster`.

</details>

<details>
<summary>🧹 <b>Remove Njord cleanly</b></summary>

Run `njord.harbour.remove all` first, standing where your players' harbours are, so no Harbourmaster is left in the save (it dismisses the ones loaded on your machine; one in a zone that is not loaded stays behind, harmless). Everything else Njord stores — ship names, refit stars, a Knarr's prices and owed goods — lives on the boats themselves and is simply ignored once the mod is gone. A Knarr goes back to vanilla's unfinished Trailership, and trade-goods crates disappear. Cargo rows from refits go with it, and so does whatever is in them.

</details>

---

{{rune ᚷ | MULTIPLAYER | THE SERVER KEEPS THE SEA | 1f4e79}}

| Yours alone | Decided by the server | Needs Njord on every machine |
|---|---|---|
| the HUD and where it sits · the tame key · debug logs | every handling, wind, speed, wake, shop and refit setting (locked by default) · who has had a free hull · when a capsized boat is righted · every tame moved aboard or ashore · admin commands · the ship's-log files | the helm hand-over · the shipyard · ship names and stars · the Knarr, her shop and trade runs · tames aboard |

> ⚠️ **Update the server and its players together.** Njord turns away an older client only when its settings or its network messages change shape, so most updates lock nobody out — but every machine should run Njord. **{{version}} is one that does** (capsize recovery and tames aboard are new settings and new messages), as 2.1.0 did. Works in single player too, and is safe to add mid-playthrough.

---

{{rune ᛗ | COMPATIBILITY | PLAYS WELL WITH OTHERS | 2e5e3a}}

| Mod | How they get on |
|---|---|
| **OdinShip** | Full support: its hulls get Njord's physics, and each one on Njord's list gets a speed cap of its own. |
| **OdinShipPlus** | Full support: CargoCaravel, Skuldelev, GoblinShip and the rest of its list are mapped into Njord's speed caps. |
| **Sailing** (Smoothbrain) | No known conflict. |
| **Other trader mods** | The shipyard is Njord's own panel, not a patch on Haldor's. Trade runs add one hover line and one **Alt + Use** to traders, only while a Knarr with crates is moored nearby; their own shops are untouched. |
| **VikingOS** | Not needed. The shipyard shares its gilt frame, so the two look like one family. |
| **Modded water shaders** | The runic wake may look very different. On some OdinShip hulls its emitters can sit slightly off. |

---

{{rune ᛚ | SETTINGS | WUBARRK.NJORD.CFG | b8860b}}

`BepInEx/config/wubarrk.njord.cfg`, or a configuration manager in game. Every value is clamped to a safe range.

<details>
<summary>🔒 <b>Server-synced</b> — set on the server, locked for everyone</summary>

{{gen settings_synced}}

</details>

<details>
<summary>🖥️ <b>Local to your game</b> — yours alone</summary>

{{gen settings_local}}

</details>

---

{{rune ᛟ | CREDITS | THANK YOU | 1b1b1b | c9a227 | 1b1b1b}}

**Needs:** **BepInExPack Valheim** `5.4.2360` — the mod loader, with HarmonyX. ServerSync (by blaxxun) is compiled into Njord; nothing else to download. The Knarr's shop follows the deal rules of **Valkyrie's Cargo**.

> 🔗 Also by me: **VikingOS**, whose gilt frame the shipyard wears, and **Mists of Avalor**.

*Made by Wubarrk — [ravenirongames.com](https://ravenirongames.com/). Support Wubarrk on Patreon (WubarrkDev). Bug reports welcome on [Discord](https://discord.gg/GTTCnGS6Ym).* **License:** MIT — use, modify and redistribute freely, including commercially; just keep the copyright notice. Full text in `LICENSE.md`.

<details>
<summary>ᛟ <b>The runes on this page</b> — every banner is sealed with one</summary>

{{runes}}

</details>
