#!/usr/bin/env python3
"""Check Translations/<Language>/njord.json against the English compiled into Core/NjordLocalization.cs (9L schema;
after BlightedHeart's and DvergrAllies' tools/check_translations.py, token prefix njord_).

Every check ends PASS or FAIL with a denominator. A missing key is not an error (English shows), only reported.
  python -I tools/check_translations.py            check
  python -I tools/check_translations.py --english  (re)write Translations/English/njord.json from the code first
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
LANGS = ["English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese"]
FORBIDDEN = set(" (){}[]+-!?/\\&%,.:-=<>\n")      # Valheim's Localization word ends, for token names
src = (ROOT / "Core" / "NjordLocalization.cs").read_text(encoding="utf-8")
block = src[src.index("Dictionary<string, string> English"):]
block = block[:block.index("};")]


def unescape(s):
    return s.encode("utf-8").decode("unicode_escape").encode("latin-1").decode("utf-8") if "\\" in s else s


english = {k: unescape(v) for k, v in re.findall(r'\{\s*"(njord_\w+)",\s*"((?:[^"\\]|\\.)*)"\s*\}', block)}
# keep the code's order for the English file
order = [k for k, _ in re.findall(r'\{\s*"(njord_\w+)",\s*"((?:[^"\\]|\\.)*)"\s*\}', block)]

if "--english" in sys.argv:
    path = ROOT / "Translations" / "English" / "njord.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps({k: english[k] for k in order}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {path.relative_to(ROOT)} ({len(order)} keys)")

checks, fails, notes = 0, [], []


def need(ok, msg):
    global checks
    checks += 1
    if not ok:
        fails.append(msg)


need(len(english) > 0, "no English dictionary found in Core/NjordLocalization.cs")
need(len(order) == len(english), "a key appears twice in the English dictionary")
for key in english:
    need(not (set(key) & FORBIDDEN), f"token {key} holds a character Valheim's Localization ends a word on")

files = [p for p in ROOT.rglob("*.cs") if "tools" not in p.relative_to(ROOT).parts and "obj" not in p.parts and "bin" not in p.parts]
code = "".join(p.read_text(encoding="utf-8") for p in files if p.name != "NjordLocalization.cs")
used = set()
# NjordText.Count("stem", n, ...): the _one and _many keys
stems = set(re.findall(r'NjordText\.Count\("(njord_[a-z0-9_]+)"', code))
for stem in stems:
    used |= {stem + "_one", stem + "_many"}
# NjordText.L("key") / En("key"), also both arms of a ?: choice: every key literal on a line that calls NjordText
for line in code.splitlines():
    if "NjordText." in line:
        used |= {k for k in re.findall(r'"(njord_[a-z0-9_]+)"', line) if k not in stems}
# "$njord_..." tokens Valheim localizes itself (item and piece names, the Harbourmaster's lines)
used |= set(re.findall(r'"\$(njord_[a-z0-9_]+)"', code))
used |= set(re.findall(r'Token\s*=\s*"(njord_[a-z0-9_]+)"', code))
used |= set(re.findall(r'Section\("(njord_[a-z0-9_]+)"\)', code))     # the readout's section rules
used |= set(re.findall(r'\.Fail\("(njord_[a-z0-9_]+)"', code))         # why a price is missing (Cost.Fail)
for key in re.findall(r'TabButton\(\w+\.\w+,\s*"(njord_[a-z0-9_]+)"\)', code):   # a tab and its tooltip
    used |= {key, key + "_tip"}
for key in sorted(used):
    need(key in english, f"code uses {key} but it has no English text")
unused = sorted(set(english) - used)
# the lines a server sends as English are matched by prefix, never called by name on the receiving side
unused = [k for k in unused if not k.startswith("njord_wire_")]
for key in unused:
    need(False, f"{key} has English text but no code uses it")

for lang in LANGS:
    path = ROOT / "Translations" / lang / "njord.json"
    need(path.is_file(), f"{lang}: {path.relative_to(ROOT)} missing")
    if not path.is_file():
        continue
    raw = path.read_bytes()
    need(not raw.startswith(b"\xef\xbb\xbf"), f"{lang}: file has a UTF-8 BOM")
    try:
        data = json.loads(raw.decode("utf-8"))
    except Exception as e:      # noqa: BLE001
        need(False, f"{lang}: not valid UTF-8 JSON ({e})")
        continue
    for key, text in data.items():
        need(key in english, f"{lang}: unknown key {key}")
        need(isinstance(text, str), f"{lang}: {key} is not a string")
        if key not in english or not isinstance(text, str):
            continue
        want = sorted(set(re.findall(r"\$\d", english[key])))
        need(sorted(set(re.findall(r"\$\d", text))) == want, f"{lang}: {key} must keep the placeholders {want}")
        need(re.search(r"\$(?!\d)", text) is None, f"{lang}: {key} holds a '$' that is not $1/$2 (Valheim would read it as a token)")
        need("\n" not in text or "\n" in english[key], f"{lang}: {key} holds a line break the English has not")
    if lang == "English":
        need(data == english, "English JSON differs from the English compiled into Core/NjordLocalization.cs")
    missing = [k for k in english if not data.get(k)]
    notes.append(f"{lang}: {len(english) - len(missing)} of {len(english)} keys" + (f" (English shows for: {', '.join(missing)})" if missing else ""))

print(f"  code uses {len(used)} tokens; English has {len(english)}")
for n in notes:
    print("  " + n)
print(f"check_translations: {len(fails)} failed of {checks} checks -> {'PASS' if not fails else 'FAIL'}")
for f in fails:
    print("  FAIL", f)
sys.exit(1 if fails else 0)
