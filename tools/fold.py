#!/usr/bin/env python3
"""Stamp the version through HexiumDist and pack the release zip.

Run by the csproj after every build, so the package on disk is never a build behind
the DLL. That staleness was a real hazard: HexiumDist/plugins/Njord.dll and the
versioned zip were both copied by hand, and "is the fold current?" had to be answered
by hashing rather than by knowing.

Every zip entry name is written explicitly with forward slashes. This is not
decoration. Compress-Archive - and ZipFile.CreateFromDirectory on some runtimes -
writes backslash-separated entry names, which mod loaders treat as one flat filename:
plugins/Njord.dll arrives as a file literally called "plugins\\Njord.dll" sitting in
the archive root, and BepInEx never sees a plugins folder at all. The mod then looks
installed and does nothing.

Timestamps are fixed rather than taken from the filesystem so that rebuilding
unchanged sources produces a byte-identical zip. A fold that churns its own hash on
every build cannot be used to answer "is what I deployed what I built?".
"""

import argparse
import hashlib
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import zipfile

# Deterministic zip timestamp. 1980-01-01 is the earliest the zip format can encode.
FIXED_DATE = (1980, 1, 1, 0, 0, 0)

# Order matters only for reproducibility, not for correctness.
PACKAGE_FILES = ["manifest.json", "README.md", "CHANGELOG.md", "LICENSE.md", "icon.png"]


def stamp_manifest(manifest_path: pathlib.Path, version: str) -> None:
    """Write version_number into the manifest, leaving every other key untouched.

    Parsed and re-serialised rather than regex-replaced so a malformed manifest fails
    here, loudly, instead of shipping.
    """
    data = json.loads(manifest_path.read_text(encoding="utf-8"))
    if data.get("version_number") == version:
        return
    data["version_number"] = version
    manifest_path.write_text(
        json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )
    print(f"fold: manifest version_number -> {version}")


def stage_licence(dist: pathlib.Path) -> None:
    """Copy the repo-root LICENSE.md into the dist folder.

    The zip used to reach past HexiumDist to the repo root for this one file, which left
    the staging folder missing a file the artifact contained. Anyone deploying by copying
    the folder - which is how these mods actually get onto a test rig - silently shipped
    without a licence, and the folder could not be checked against the zip. The staging
    folder is supposed to BE the package.
    """
    src = dist.parent / "LICENSE.md"
    if not src.exists():
        return
    dest = dist / "LICENSE.md"
    if not dest.exists() or dest.read_bytes() != src.read_bytes():
        shutil.copy2(src, dest)
        print("fold: staged LICENSE.md")


def stage_dll(built_dll: pathlib.Path, dist: pathlib.Path) -> pathlib.Path:
    staged = dist / "plugins" / built_dll.name
    staged.parent.mkdir(parents=True, exist_ok=True)
    # Compare before copying so an unchanged build leaves the mtime alone.
    if not staged.exists() or staged.read_bytes() != built_dll.read_bytes():
        shutil.copy2(built_dll, staged)
        print(f"fold: staged {staged.relative_to(dist.parent)}")
    return staged


def pack(dist: pathlib.Path, version: str, staged_dll: pathlib.Path) -> pathlib.Path:
    out = dist / f"Njord-v{version}.zip"
    entries = []
    for name in PACKAGE_FILES:
        src = dist / name
        if src.exists():
            entries.append((name, src))
    entries.append(("plugins/" + staged_dll.name, staged_dll))
    staged_pdb = staged_dll.with_suffix(".pdb")
    if staged_pdb.exists():
        entries.append(("plugins/" + staged_pdb.name, staged_pdb))

    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        for arcname, src in entries:
            assert "\\" not in arcname, f"backslash in entry name: {arcname!r}"
            info = zipfile.ZipInfo(arcname, date_time=FIXED_DATE)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            z.writestr(info, src.read_bytes())

    digest = hashlib.sha256(staged_dll.read_bytes()).hexdigest()
    print(f"fold: {out.name}  ({len(entries)} entries, dll sha256 {digest[:16]}...)")
    return out


MAX_DESCRIPTION = 250   # Thunderstore's limit on the manifest description


def forge_readme(dist: pathlib.Path, check_badges: bool) -> bool:
    """HexiumDist/README.md is FORGED from README.src.md (README schema v4 since 2.2.0, libs-Tools/readme-forge) on every fold; it is never
    edited by hand. The forge refuses to write the page if a setting named in the source is not in the code, if a generated number
    cannot be read from the code, or if the page does not have exactly one NEW IN section. When it refuses, nothing is packed: a
    stale README must never ride along in a zip (the DLL used to be able to, for the same reason)."""
    root = dist.parent
    src = root / "README.src.md"
    if not src.exists():
        print("fold: no README.src.md, so the README in the package would not be forged; not packed", file=sys.stderr)
        return False
    libs = pathlib.Path(os.environ.get("LIBS_TOOLS") or (root.parent / "libs-Tools"))
    forge = libs / "readme-forge" / "forge_readme.py"
    if not forge.exists():
        print(f"fold: no README forge at {forge}; not packed", file=sys.stderr)
        return False
    # -X utf8: -I ignores PYTHONUTF8, and on Windows the forge's rune summary line dies on a cp1252 pipe (Let It Grow 0.5.0 fact).
    # --schema 4 (2.2.0, README schema v4: v3.1 plus proper screenshots): the forge refuses a source that does not declare v4,
    # checks every shot against screenshots/shots.json, and writes its pinned GitHub address. The address itself is NOT ASSESSED
    # until --check-shots-live passes after the release tag is pushed (libs-Tools/README-SCHEMA-v4.md section 7).
    cmd = [sys.executable, "-X", "utf8", "-I", str(forge), str(src), str(dist / "README.md"),
           "--manifest", str(dist / "manifest.json"), "--code-root", str(root), "--schema", "4"] + (["--check-badges"] if check_badges else [])
    if subprocess.run(cmd).returncode != 0:
        print("fold: the README did not forge; not packed", file=sys.stderr)
        return False
    return True


def validate_package(dist: pathlib.Path, version: str) -> list:
    """What the stores would reject or what would be wrong on the page, found before anything is packed."""
    errors = []
    manifest = json.loads((dist / "manifest.json").read_text(encoding="utf-8"))
    if len(manifest.get("description", "")) > MAX_DESCRIPTION:
        errors.append(f"manifest description is {len(manifest['description'])} characters (limit {MAX_DESCRIPTION})")
    if not manifest.get("dependencies"):
        errors.append("manifest lists no dependencies")
    readme = (dist / "README.md").read_text(encoding="utf-8")
    lines = readme.split("\n")
    if not (lines[0] == "<!-- README schema v3 -->" and len(lines) > 1 and lines[1] == "<!-- README schema v3.1 -->"):
        errors.append("README lines 1-2 are not the schema v3 / v3.1 markers (forge it)")
    if not (len(lines) > 2 and lines[2] == "<!-- README schema v4 -->"):
        errors.append("README line 3 is not the schema v4 marker (README.src.md must declare v4 on its first line)")
    if "](#" in readme or '<a href="#' in readme:
        errors.append("README has jump links (both stores break them)")
    if re.search(r"!\[[^\]]*\]\((?!https://)", readme):
        errors.append("README has an image without an https:// address")
    if f"VERSION-{version.replace('-', '--')}-" not in readme:
        errors.append(f"README VERSION badge does not say {version}")
    if f"NEW_IN_{version.replace('-', '--')}" not in readme:
        errors.append(f"README has no NEW IN {version} banner")
    changelog = (dist / "CHANGELOG.md").read_text(encoding="utf-8")
    if f"v{version}" not in changelog:
        errors.append(f"CHANGELOG has no v{version} section")
    return errors


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", required=True)
    ap.add_argument("--dist", required=True, type=pathlib.Path)
    ap.add_argument("--dll", required=True, type=pathlib.Path)
    ap.add_argument("--check-badges", action="store_true",
                    help="also fetch every README badge from shields.io (network; the schema's check before an upload)")
    args = ap.parse_args()

    dist = args.dist.resolve()
    dll = args.dll.resolve()

    if not dll.exists():
        print(f"fold: no built DLL at {dll}", file=sys.stderr)
        return 1
    if not dist.is_dir():
        print(f"fold: no dist folder at {dist}", file=sys.stderr)
        return 1

    stamp_manifest(dist / "manifest.json", args.version)
    # Stage the DLL BEFORE the forge (README schema v4, "Stage the DLL first"): the forge compares each shot's dll_sha256 with
    # plugins/<name>.dll beside the manifest, so a forge against the previous release's DLL would refuse every shot.
    stage_licence(dist)
    staged = stage_dll(dll, dist)
    if not forge_readme(dist, args.check_badges):
        return 1
    problems = validate_package(dist, args.version)
    for problem in problems:
        print(f"fold: {problem}", file=sys.stderr)
    if problems:
        print("fold: the package is not valid; not packed", file=sys.stderr)
        return 1

    # The matching PDB goes in too (studio rule 2026-11-20): checked to belong to this DLL and to carry no home path.
    pdb = dll.with_suffix(".pdb")
    if not pdb.exists():
        print(f"fold: no PDB beside {dll.name}; the package must ship one", file=sys.stderr)
        return 1
    # The sibling libs-Tools (ValheimMods/libs-Tools on Windows), else LIBS_TOOLS, else the Linux box's ~/WubarrkCODING/libs-Tools.
    for libs in (os.environ.get("LIBS_TOOLS"), dist.parent.parent / "libs-Tools", pathlib.Path.home() / "WubarrkCODING" / "libs-Tools"):
        if libs and (pathlib.Path(libs) / "pdb_match.py").exists():
            sys.path.insert(0, str(libs))
            break
    import pdb_match
    ok, why = pdb_match.check(str(dll), str(pdb))
    print(f"fold: pdb_match: {why}")
    if not ok:
        print("fold: the PDB does not match the DLL (or carries a home path); not packed", file=sys.stderr)
        return 1
    stage_dll(pdb, dist)
    pack(dist, args.version, staged)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
