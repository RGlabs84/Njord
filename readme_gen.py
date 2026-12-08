"""Generated blocks for README.src.md (called by libs-Tools/readme-forge/forge_readme.py).

Everything here is read from the code, so the store page shows what the DLL ships with:
- settings(): every synced and local setting, by section, with its default, parsed from Core/NjordConfig.cs and Plugin.cs;
- ledger(): the top-speed caps per hull and what a trade-goods crate fetches by distance (Core/NjordTrade.cs's formula
  with the shipped defaults).
A config section with no line in SECTION_WHAT stops the forge, so a new section can never reach the page undescribed.
"""
import os
import re
import struct

HERE = os.path.dirname(os.path.abspath(__file__))

# What each rune seals on this page (the rune legend's last column).
RUNE_SEALS = {
    "ᛚ": "the name, and the settings: the sea, the flow you tune",
    "ᛞ": "what is new",
    "ᚾ": "what you need to know first",
    "ᚱ": "the helm: the ride",
    "ᛇ": "the wind",
    "ᚷ": "the Harbourmaster's gifts, and multiplayer: give and take",
    "ᛏ": "refits: a hull raised",
    "ᚲ": "names, the HUD and the runic wake",
    "ᚨ": "the ship's log: a message",
    "ᛉ": "at sea: protection for your boat and your tames",
    "ᚠ": "the Knarr's trade, and the toolbox: wealth earned",
    "ᛃ": "the ledger",
    "ᛗ": "other mods",
    "ᛟ": "the credits",
}

# One line per config section: what the section is for. The forge fails on a section missing here.
SECTION_WHAT = {
    "1 - General": "only admins change synced settings",
    "2 - Wind System": "the wind physics, full tailwind, the two experimental assists, how fast the wind turns, and the grace period",
    "3 - Steering": "how hard the rudder bites",
    "4 - Acceleration": "how she gets under way, ahead and astern",
    "5 - Sails": "each sail setting's pull, and the burst astern",
    "6 - Speed Limits": "top speed per vanilla hull, in m/s",
    "7 - OdinShip Speed Limits": "appear when OdinShip or OdinShipPlus is installed",
    "8 - OdinShipPlus Speed Limits": "appear when OdinShipPlus is installed",
    "9 - VFX": "the runic wake and its colour",
    "10 - Debug": "extra logging, for bug reports",
    "11 - BarrkBOT Export": "the ship's log for a Discord bot or a dashboard",
    "12 - Shipwright": "the Harbourmaster: where she stands, what she sells, the free hull and every price",
    "13 - Hull Upgrades": "refits: the highest star, what each star gives, and its price multiple",
    "14 - Knarr": "the Knarr, her hold and how cargo slows her, her shop, and trade runs",
    "15 - Boat Repair": "auto boat repair: on or off, how often, and how far around each player",
    "16 - Capsize": "a capsized boat righted by the server: on or off, how long she panics first, and whether being upside down still hurts her",
    "17 - Tames": "taking tames aboard and setting them ashore: on or off, how far away a marked tame may be, and keeping tames on the deck",
    "HUD": "the HUD and where it sits; F7 and dragging set these for you",
    "Windows": "where the Harbourmaster's shop and a Knarr's shop open (-1 = centred); dragging a window sets these for you",
    "Keys": "the key that marks a tame to come aboard or go ashore with you",
}


def _read(rel):
    with open(os.path.join(HERE, rel), encoding="utf-8-sig") as fh:
        return fh.read()


def _args(src, start):
    """The comma-separated top-level arguments of the call whose '(' is at src[start]."""
    depth, i, cur, out, quote = 0, start, [], [], None
    while i < len(src):
        c = src[i]
        if quote:
            cur.append(c)
            if c == "\\":
                cur.append(src[i + 1]); i += 1
            elif c == quote:
                quote = None
        elif c in "\"'":
            quote = c; cur.append(c)
        elif c == "(":
            depth += 1
            if depth > 1:
                cur.append(c)
        elif c == ")":
            depth -= 1
            if depth == 0:
                out.append("".join(cur).strip()); return out
            cur.append(c)
        elif c == "," and depth == 1:
            out.append("".join(cur).strip()); cur = []
        else:
            cur.append(c)
        i += 1
    raise SystemExit("readme_gen: unbalanced call")


def _value(v):
    v = v.strip()
    if v.startswith('"'):
        return v[1:-1]
    # A colour is shown as the hex a player can paste, not as code: new Color(0.3f, 0.6f, 1f, 1f) -> #4D99FF
    m = re.fullmatch(r"new Color\(\s*([\d.]+)f?\s*,\s*([\d.]+)f?\s*,\s*([\d.]+)f?\s*(?:,\s*[\d.]+f?\s*)?\)", v)
    if m:
        # the game holds a colour in single-precision floats: 0.3f x 255 is 76.50000x there (77, 4D), but 76.5 exactly in a double
        f32 = lambda x: struct.unpack("f", struct.pack("f", float(x)))[0]
        r, g, b = (int(f32(x) * 255 + 0.5) for x in m.groups())
        return f"#{r:02X}{g:02X}{b:02X}"
    # A key is shown as the key: new KeyboardShortcut(KeyCode.U) -> U; with modifiers, LeftShift + U (2.2.0)
    m = re.fullmatch(r"new KeyboardShortcut\(\s*KeyCode\.(\w+)((?:\s*,\s*KeyCode\.\w+)*)\s*\)", v)
    if m:
        mods = re.findall(r"KeyCode\.(\w+)", m.group(2))
        return " + ".join(mods + [m.group(1)])
    v = re.sub(r"(?<=\d)f$", "", v)
    if re.fullmatch(r"-?\d+\.0+", v):
        v = v.split(".")[0]
    return v


def entries():
    """[(section, key, default, synced)] for every setting, in code order."""
    out = []
    src = _read("Core/NjordConfig.cs")
    for m in re.finditer(r"\bconfig\s*\(", src):
        a = _args(src, m.end() - 1)
        if len(a) < 4 or not a[0].startswith('"'):
            continue   # the helper's own declaration
        synced = not (len(a) >= 5 and a[4].strip() == "false")
        out.append((_value(a[0]), _value(a[1]), _value(a[2]), synced))
    plugin = _read("Plugin.cs")
    for m in re.finditer(r"Config\.Bind\s*\(", plugin):
        a = _args(plugin, m.end() - 1)
        if len(a) >= 3 and a[0].startswith('"'):
            out.append((_value(a[0]), _value(a[1]), _value(a[2]), False))
    if len(out) < 60:
        raise SystemExit(f"readme_gen: read only {len(out)} settings from the code")
    return out


def _default(d):
    if d in ("true", "false"):
        return "on" if d == "true" else "off"
    return d if d else "empty"


def _sections(synced):
    rows, order = {}, []
    for sec, key, d, s in entries():
        if s != synced:
            continue
        if sec not in rows:
            rows[sec] = []; order.append(sec)
        rows[sec].append(f"`{key}` ({_default(d)})")
    missing = [s for s in order if s not in SECTION_WHAT]
    if missing:
        raise SystemExit(f"readme_gen: no SECTION_WHAT line for {missing}")
    return order, rows


def settings_synced(forge):
    order, rows = _sections(True)
    lines = ["| Section | Settings (default) | What they do |", "|---|---|---|"]
    for sec in order:
        lines.append(f"| {sec.replace(' - ', ' – ')} | {' · '.join(rows[sec])} | {SECTION_WHAT[sec]} |")
    return "\n".join(lines)


def settings_local(forge):
    order, rows = _sections(False)
    lines = ["| Section | Settings (default) | What they do |", "|---|---|---|"]
    for sec in order:
        lines.append(f"| {sec.replace(' - ', ' – ')} | {' · '.join(rows[sec])} | {SECTION_WHAT[sec]} |")
    return "\n".join(lines)


def _setting(key):
    for sec, k, d, s in entries():
        if k == key:
            return d
    raise SystemExit(f"readme_gen: no setting {key}")


def _price(base, km, floor, per_km, cap):
    """Core/NjordTrade.cs Price(): base x min(floor + perKm x km, cap), rounded."""
    src = _read("Core/NjordTrade.cs")
    if "public static int Price(int basePrice, float km, float floor, float perKm, float cap)" not in src:
        raise SystemExit("readme_gen: NjordTrade.Price changed shape; update _price()")
    return int(round(base * min(floor + per_km * km, cap)))


def ledger(forge):
    hulls = [("Raft", "MaxSpeed_Raft"), ("Karve", "MaxSpeed_Karve"), ("Knarr", "MaxSpeed_Knarr"),
             ("Longship", "MaxSpeed_Longship"), ("Drakkar", "MaxSpeed_Drakkar")]
    out = ["| Hull | Top speed out of the box |", "|---|---|"]
    for name, key in hulls:
        out.append(f"| **{name}** | **{_setting(key)} m/s** · `{key}` |")

    base = int(_setting("Trade_GoodsPrice"))
    floor, per_km, cap = float(_setting("Trade_FloorMultiplier")), float(_setting("Trade_PerKm")), float(_setting("Trade_CapMultiplier"))
    out += ["", f"**What a crate of trade goods fetches** (bought for **{base}** coins):", "",
            "| Carried | Sells for | Against the price |", "|---|---|---|"]
    for km in (0, 1, 2, 3, 5):
        p = _price(base, km, floor, per_km, cap)
        sign = "🟧" if p < base else "🟩"
        out.append(f"| **{km} km** | **{p}** coins | {sign} {p - base:+d} |")
    out.append(f"| **any farther** | **{_price(base, 1000, floor, per_km, cap)}** coins at most | 🟩 the cap, `Trade_CapMultiplier` |")
    return "\n".join(out)


# ---------------------------------------------------------------------------------------------------------------------------
# Single values for prose (README.src.md): numbers that live in the code are generated, never typed (schema rule 4).
#   {{gen set_<Setting>}}   the setting's shipped default, as written in the code (a number, or a recipe string)
#   {{gen pct_<Setting>}}   a 0..1 default as a whole percent (0.7 -> 70%)
# plus a few derived ones below. A name that is not a setting stops the forge.
# ---------------------------------------------------------------------------------------------------------------------------

def _num(text):
    f = float(text)
    return str(int(f)) if f == int(f) else ("%g" % f)


def hold_slots(forge):
    return str(int(_setting("Knarr_HoldWidth")) * int(_setting("Knarr_HoldHeight")))


def crate_kg(forge):
    m = re.search(r"shared\.m_weight\s*=\s*(\d+)f", _read("Core/NjordTrade.cs"))
    if not m:
        raise SystemExit("readme_gen: the trade-goods weight is no longer 'shared.m_weight = Nf' in Core/NjordTrade.cs")
    return m.group(1)


def name_max(forge):
    m = re.search(r"public const int MaxLength\s*=\s*(\d+);", _read("Core/NjordShipName.cs"))
    if not m:
        raise SystemExit("readme_gen: NjordShipName.MaxLength not found")
    return m.group(1)


def trade_formula(forge):
    return f"{_setting('Trade_GoodsPrice')} × ({_num(_setting('Trade_FloorMultiplier'))} + {_num(_setting('Trade_PerKm'))} × km)"


def refit_example(forge):
    """The Karve's cap, and what the first refit's speed key makes of it (Upgrade_Tier2 'speed:1.12,...')."""
    cap = float(_setting("MaxSpeed_Karve"))
    m = re.search(r"speed:([\d.]+)", _setting("Upgrade_Tier2"))
    if not m:
        raise SystemExit("readme_gen: Upgrade_Tier2 has no speed: key")
    return f"{cap:.1f} → {cap * float(m.group(1)):.1f} m/s"


def tame_key(forge):
    """The local key that marks a tame (Plugin.cs, Keys / Tame Board Key), as a player reads it: U."""
    return _setting("Tame Board Key")


def refit_costs(forge):
    parts = [p.strip() + "×" for p in _setting("Upgrade_CostMultiplier").split(",") if p.strip()]
    return ", ".join(parts[:-1]) + ", then " + parts[-1] if len(parts) > 1 else parts[0]


def __getattr__(name):   # PEP 562: set_<Setting> and pct_<Setting> resolve to a function of the forge
    if name.startswith("set_"):
        key = name[4:]
        return lambda forge: _setting(key)
    if name.startswith("pct_"):
        key = name[4:]
        return lambda forge: f"{round(float(_setting(key)) * 100)}%"
    raise AttributeError(name)
