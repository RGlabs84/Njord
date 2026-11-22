#!/bin/bash
# run-mp.sh [outdir] : Njord's two-party test (src/Multiplayer.cs). A throwaway dedicated server (port 2630, not public,
# fake HOME, seed SailTest01) running Njord + the driver in its server role, and the real Valheim client joining it twice:
#   session 1  owner change, deals and a trade-goods sale settled by the server, two buyers for the last item, and a deal
#              sent with the client killed before the answer (the dropped buyer);
#   server     stopped with SIGINT (saves the world) and started again;
#   session 2  the dropped deal waits as an owed row, its nonce is still refused, it is collected once.
# Two clients on one Steam account would show the server the same Steam id, so the server plays the second party.
#
# ALWAYS through the RAM gate, from the mod folder:
#     ~/valheim-testbed/heavy.sh 12G njord-mp tools/njord-autotest/run-mp.sh
# Needs: Steam running, both Valheim installs, the two builds (Njord.csproj, tools/njord-autotest/NjordAutoTest.csproj).
# Results: ~/valheim-testbed/autotest-njord-mp/results-<stamp>/ (latest -> it). Exit 0 PASS, 1 FAIL, 4 NOT ASSESSED.
set -u
HERE="$(cd "$(dirname "$(readlink -f "$0")")" && pwd)"
MOD="$(cd "$HERE/../.." && pwd)"
TB="$HOME/valheim-testbed"
BASE="$TB/autotest-njord-mp"
LT="${LIBS_TOOLS:-$HOME/WubarrkCODING/libs-Tools}"
PACKZIP="$LT/denikson-BepInExPack_Valheim-5.4.2360.zip"
FAKEHOME_SH="$LT/DEDICATED-SERVER-TESTBED/fake-home.sh"
STEAMAPPS="$HOME/.local/share/Steam/steamapps/common"
SERVER_GAME="$STEAMAPPS/Valheim dedicated server"; CLIENT_GAME="$STEAMAPPS/Valheim"
MOD_DLL="$MOD/bin/Njord.dll"
DRIVER_DLL="$HERE/bin/NjordAutoTest.dll"
PORT=2630; PASSWORD=njmp2630   # throwaway local test server only, not public
STAMP="$(date +%Y%m%d-%H%M%S)"
W="$(realpath -m "${1:-$BASE/results-$STAMP}")"

live() { ps -C "$1" -o pid=,stat= 2>/dev/null | awk '$2 !~ /^Z/ {print $1}'; }
die() { echo "ERROR: $*" >&2; exit 2; }
for f in "$MOD_DLL" "$DRIVER_DLL" "$PACKZIP" "$FAKEHOME_SH" "$SERVER_GAME/valheim_server.x86_64" "$CLIENT_GAME/valheim.x86_64"; do [ -e "$f" ] || die "missing $f"; done
SPID="$(pgrep -x steam | head -1)"; [ -n "$SPID" ] || die "the Steam client is not running"
[ -n "$(live valheim.x86_64)" ] && die "a Valheim client is already running (maybe the owner is playing); not starting another"
pgrep -f -- "-name NjordMP" >/dev/null && die "an NjordMP server is already running"
DISP="${DISPLAY:-}"; XAUTH="${XAUTHORITY:-}"
[ -z "$DISP" ] && DISP="$(tr '\0' '\n' < "/proc/$SPID/environ" 2>/dev/null | sed -n 's/^DISPLAY=//p' | head -1)"
[ -z "$XAUTH" ] && XAUTH="$(tr '\0' '\n' < "/proc/$SPID/environ" 2>/dev/null | sed -n 's/^XAUTHORITY=//p' | head -1)"
[ -n "$DISP" ] || die "no X display"

mkdir -p "$W" "$BASE"; ln -sfn "$W" "$BASE/latest"
PACK="$BASE/pack"
if [ ! -f "$PACK/BepInExPack_Valheim/BepInEx/core/BepInEx.Preloader.dll" ]; then
  rm -rf "$PACK"; mkdir -p "$PACK"; (cd "$PACK" && unzip -q -o "$PACKZIP") || die "cannot unpack $PACKZIP"
fi
DOORSTOP="$PACK/BepInExPack_Valheim/doorstop_libs"
# shellcheck source=/dev/null
source "$FAKEHOME_SH"

profile() {   # $1 profile dir: BepInEx core + Njord + the driver
  mkdir -p "$1/BepInEx/plugins/Wubarrk-Njord" "$1/BepInEx/plugins/NjordAutoTest" "$1/BepInEx/patchers" "$1/BepInEx/config"
  cp -r "$PACK/BepInExPack_Valheim/BepInEx/core" "$1/BepInEx/"
  cp "$PACK/BepInExPack_Valheim/BepInEx/config/BepInEx.cfg" "$1/BepInEx/config/"
  cp "$MOD_DLL" "$1/BepInEx/plugins/Wubarrk-Njord/"; cp "$DRIVER_DLL" "$1/BepInEx/plugins/NjordAutoTest/"
}
SP="$W/server"; CP="$W/client"
profile "$SP"; profile "$CP"
md5sum "$MOD_DLL" "$DRIVER_DLL" | tee "$W/dlls.md5"
mkdir -p "$W/saves" "$W/server-out" "$W/client-1" "$W/client-2"
# The throwaway server's admin list: the Steam account(s) this machine's Steam client is signed in with, so the test client may
# send admin console commands (njord.harbour.forget) to the server. The ids stay in this results folder and are never printed.
# (Steam keeps one 17-digit id per signed-in account in loginusers.vdf.)
grep -oE '"[0-9]{17}"' "$HOME/.local/share/Steam/config/loginusers.vdf" 2>/dev/null | tr -d '"' | sort -u > "$W/saves/adminlist.txt"
echo "admin list for the throwaway server: $(grep -c . "$W/saves/adminlist.txt") account(s)"
fake_home "$W/server-home"; SERVER_HOME="$FAKEHOME"
fake_home "$W/client-home"; CLIENT_HOME="$FAKEHOME"
CONSOLE="$W/server-console.log"

server_pid() { pgrep -f -- '-name NjordMP' | while read -r p; do [ "$(readlink /proc/$p/exe 2>/dev/null)" = "$SERVER_GAME/valheim_server.x86_64" ] && echo "$p"; done | head -1; }
start_server() {   # $1 label
  local mark; mark=$(grep -c "Opened Steam server" "$CONSOLE" 2>/dev/null); mark=${mark:-0}
  (
    cd "$SERVER_GAME" || exit 1
    export DOORSTOP_ENABLED=1 DOORSTOP_TARGET_ASSEMBLY="$SP/BepInEx/core/BepInEx.Preloader.dll"
    export LD_LIBRARY_PATH="$DOORSTOP:./linux64:${LD_LIBRARY_PATH:-}" LD_PRELOAD="libdoorstop_x64.so" SteamAppId=892970
    export HOME="$SERVER_HOME" XDG_CONFIG_HOME="$SERVER_HOME/.config"
    export NJ_AUTOTEST_OUT="$W/server-out" NJ_MP_ROLE=server NJ_AUTOTEST_TIMEOUT=3000
    setsid nohup ./valheim_server.x86_64 -nographics -batchmode -name NjordMP -port $PORT -world NjordMP \
      -password "$PASSWORD" -public 0 -savedir "$W/saves" -saveinterval 1800 >> "$CONSOLE" 2>&1 &
  )
  for _ in $(seq 1 400); do [ "$(grep -c "Opened Steam server" "$CONSOLE" 2>/dev/null)" -gt "$mark" ] && break; sleep 1; done
  [ "$(grep -c "Opened Steam server" "$CONSOLE" 2>/dev/null)" -gt "$mark" ] || { echo "server ($1) did not open for joins; see $CONSOLE"; return 1; }
  sleep 5
  echo "--- server up ($1), pid $(server_pid)"
}
stop_server() {
  local pid; pid="$(server_pid)"; [ -z "$pid" ] && return
  kill -INT "$pid"; for _ in $(seq 1 90); do kill -0 "$pid" 2>/dev/null || break; sleep 1; done
  kill -0 "$pid" 2>/dev/null && { echo "server did not stop in 90 s: TERM"; kill -TERM "$pid"; sleep 10; }
  cp -p "$SP/BepInEx/LogOutput.log" "$W/server-out/LogOutput-$(date +%H%M%S).log" 2>/dev/null
}
CLIENT=""
cleanup() { [ -n "$CLIENT" ] && kill "$CLIENT" 2>/dev/null; stop_server; }
trap cleanup EXIT

client() {   # $1 session
  local O="$W/client-$1"
  rm -f "$O/done.txt"
  (
    cd "$CLIENT_GAME" || exit 1
    unset WAYLAND_DISPLAY
    export DISPLAY="$DISP"; [ -n "$XAUTH" ] && export XAUTHORITY="$XAUTH"
    export DOORSTOP_ENABLED=1 DOORSTOP_TARGET_ASSEMBLY="$CP/BepInEx/core/BepInEx.Preloader.dll"
    export LD_LIBRARY_PATH="$DOORSTOP:${LD_LIBRARY_PATH:-}" LD_PRELOAD="libdoorstop_x64.so" SteamAppId=892970
    export HOME="$CLIENT_HOME" XDG_CONFIG_HOME="$CLIENT_HOME/.config"
    export NJ_AUTOTEST_OUT="$O" NJ_AUTOTEST_TIMEOUT=900 NJ_MP_TARGET="127.0.0.1:$PORT" NJ_MP_PASSWORD="$PASSWORD" NJ_MP_SESSION="$1" NJ_MP_STATE="$W"
    exec ./valheim.x86_64 -screen-fullscreen 0 -screen-width 1280 -screen-height 720 > "$O/game.out" 2>&1 < /dev/null
  ) &
  CLIENT=$!
  echo "--- client session $1 (pid $CLIENT; a Valheim window opens on $DISP)"
  local END=$((SECONDS + 1100)) DONE_AT=""
  while kill -0 "$CLIENT" 2>/dev/null && [ $SECONDS -lt $END ]; do
    [ -f "$O/done.txt" ] && [ -z "$DONE_AT" ] && DONE_AT=$SECONDS
    [ -n "$DONE_AT" ] && [ $((SECONDS - DONE_AT)) -gt 120 ] && break
    sleep 2
  done
  if kill -0 "$CLIENT" 2>/dev/null; then echo "client $1 still up: stopping it"; kill -TERM "$CLIENT"; sleep 10; kill -9 "$CLIENT" 2>/dev/null; fi
  wait "$CLIENT" 2>/dev/null; CLIENT=""
  for _ in 1 2 3 4 5 6; do [ -z "$(live valheim.x86_64)" ] && break; sleep 5; done
  cp -p "$CP/BepInEx/LogOutput.log" "$O/" 2>/dev/null
  cp -p "$CLIENT_HOME/.config/unity3d/IronGate/Valheim/Player.log" "$O/" 2>/dev/null
  echo "    $(head -1 "$O/results.txt" 2>/dev/null || echo 'no results')"
}

start_server "first start" || exit 4
client 1
echo "--- the dropped deal: giving the server 10 s, then stopping it (SIGINT saves the world)"
sleep 10
stop_server
start_server "after the restart" || exit 4
client 2
stop_server
trap - EXIT

# ---- the verdict: FAIL > NOT ASSESSED > PASS, with the denominator
RES="$W/results.txt"
{ for s in server-out client-1 client-2; do grep -E '^(PASS|FAIL|INFO|WARN)' "$W/$s/results.txt" 2>/dev/null | sed "s/^/[$s] /"; done; } > "$RES"
NPASS=$(grep -c '\] PASS' "$RES"); NFAIL=$(grep -c '\] FAIL' "$RES")
WHY=""
grep -q "the dropped buyer collects once" "$W/client-2/results.txt" 2>/dev/null || WHY="session 2 never reached its last check"
# The forget check needs an admin client; without one it cannot run, and a check that did not run is never a pass.
grep -q "forget <range> forgets only the sites within it" "$W/client-1/results.txt" 2>/dev/null || WHY="the harbour-forget check never passed or ran (client not an admin on the server?)"
grep -q "state for session 2 written" "$W/client-1/results.txt" 2>/dev/null || WHY="session 1 never reached the drop"
NERR=0
for f in "$W"/client-*/LogOutput.log "$W"/server-out/LogOutput-*.log; do
  [ -f "$f" ] || continue
  n=$(grep -a -E "\[(Error|Fatal)|Exception" "$f" | grep -v RESULT | grep -ci njord); NERR=$((NERR + n))
  grep -a -E "\[(Error|Fatal)|Exception" "$f" | grep -v RESULT | grep -i njord | head -5 | sed "s|^|    $(basename "$(dirname "$f")")/$(basename "$f"): |"
done
cat "$RES"
if [ "$NFAIL" -gt 0 ] || [ "$NERR" -gt 0 ]; then V=FAIL; elif [ -n "$WHY" ]; then V="NOT ASSESSED"; else V=PASS; fi
echo
echo "==== VERDICT: $V  ($NPASS pass, $NFAIL fail of $((NPASS + NFAIL)) checks; $NERR Njord error lines across the client and server logs)"
[ -n "$WHY" ] && echo "     not assessed because: $WHY"
echo "all output: $W"
echo "VERDICT: $V" >> "$RES"
case "$V" in PASS) exit 0 ;; FAIL) exit 1 ;; *) exit 4 ;; esac
