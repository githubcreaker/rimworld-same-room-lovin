#!/bin/bash
# Runs Same Room Lovin's in-game tests in RimWorld 1.7 on macOS. It builds the mod and the test harness, installs them
# in the game's Mods folder with whatever else each scenario needs, starts the game once per scenario and reads the
# result from the game's log. Afterwards it puts the Mods folder and the game's logs back as they were.
# See README.md next to this script.
set -u

HERE=$(cd "$(dirname "$0")" && pwd)
REPO=$(cd "$HERE/../.." && pwd)
RIMWORLD_DIR=${RIMWORLD_DIR:-"$HOME/Library/Application Support/Steam/steamapps/common/RimWorld"}
WORKSHOP_DIR=${WORKSHOP_DIR:-"$HOME/Library/Application Support/Steam/steamapps/workshop/content/294100"}
LOG_DIR=${LOG_DIR:-"$HOME/Library/Application Support/Ludeon Studios/RimWorld by Ludeon Studios/Logs"}
TMP=${TMPDIR:-/tmp}
WORK=${SRL_TEST_DIR:-"${TMP%/}/srl-ingame-tests"}
TIMEOUT=${SRL_TEST_TIMEOUT:-600}

GAME="$RIMWORLD_DIR/RimWorld.app/Contents/MacOS/RimWorld"
MODS_DIR="$RIMWORLD_DIR/Mods"
LOG="$LOG_DIR/Player.log"
SRL=githubcreaker.SameRoomLovin
SRL_FOLDER=SameRoomLovin-Continued
SETTINGS_FILE="$WORK/savedata/Config/Mod_${SRL_FOLDER}_SRL_Mod.xml"
BACKUP="$WORK/backup"
RESULTS="$WORK/results"
# Every folder this script adds to Mods/, and removes again afterwards.
TEST_FOLDERS="SRLTest_Harness SRLTest_Harmony SRLTest_RotR SRLTest_Intimacy SRLTest_WBR SRLTest_BreakTree SRLTest_TagTree SRLTest_Subtree"
ALL_SCENARIOS="single group fixes settings compat brokentree tagtree subtree api rotr intimacy wbr"

usage() {
  cat <<EOF
usage: Tests/InGame/run.sh [--dll FILE] [scenario ...]

Scenarios (all of them when none is given):
  single, group    one lovin' between separate beds; group lovin'
  fixes            the fixes from the 1.7 review
  settings         the settings page, defaults, saving, translations, diagnostics
  compat           vanilla's job for shared beds; cooldown and job giver patches (needs Harmony)
  brokentree, tagtree, subtree
                   the diagnostic report's think-tree check, with a test mod that rearranges the tree
  api              SameRoomLovinAPI, used by reflection as another mod would
  rotr             Romance On The Rim's Romance need (needs Harmony and Romance On The Rim)
  intimacy         Intimacy - Friends n' Lovers (needs Harmony and Intimacy)
  wbr              Way Better Romance (needs Harmony and Way Better Romance)

Options:
  --dll FILE       test this SameRoomLovin.dll instead of the fresh build, e.g. an earlier one from
                   git show HEAD:1.7/Assemblies/SameRoomLovin.dll > /tmp/old.dll

Scenarios that need a Workshop mod you aren't subscribed to are skipped. The game's logs from each run are kept
in $RESULTS.
EOF
}

# For a scenario: whether diagnostic logging is on, then the mods to load, in order.
plan() {
  case "$1" in
    single | group | fixes | settings) echo "off $SRL,srltest.harness" ;;
    compat) echo "on brrainz.harmony,$SRL,srltest.harness" ;;
    brokentree) echo "on $SRL,srltest.breaktree,srltest.harness" ;;
    tagtree | subtree) echo "on $SRL,srltest.$1,srltest.harness" ;;
    api) echo "on $SRL,srltest.harness" ;;
    rotr) echo "on brrainz.harmony,telardo.RomanceOnTheRim,$SRL,srltest.harness" ;;
    intimacy) echo "on brrainz.harmony,LovelyDovey.Sex.WithEuterpe,$SRL,srltest.harness" ;;
    wbr) echo "on brrainz.harmony,divineDerivative.Romance,$SRL,srltest.harness" ;;
    *) return 1 ;;
  esac
}

# The Workshop item and the test folder for a mod that a scenario loads, other than this mod and the harness.
workshop_item() {
  case "$1" in
    brrainz.harmony) echo "2009463077 SRLTest_Harmony" ;;
    telardo.RomanceOnTheRim) echo "2654432921 SRLTest_RotR" ;;
    LovelyDovey.Sex.WithEuterpe) echo "3498422643 SRLTest_Intimacy" ;;
    divineDerivative.Romance) echo "2877731755 SRLTest_WBR" ;;
  esac
}

dll=""
scenarios=""
while [ $# -gt 0 ]; do
  case "$1" in
    -h | --help) usage; exit 0 ;;
    --dll)
      [ $# -ge 2 ] && [ -f "$2" ] || { echo "--dll needs a file" >&2; exit 2; }
      dll=$(cd "$(dirname "$2")" && pwd)/$(basename "$2"); shift 2 ;;
    -*) echo "unknown option $1" >&2; usage >&2; exit 2 ;;
    *)
      plan "$1" >/dev/null || { echo "unknown scenario $1" >&2; usage >&2; exit 2; }
      scenarios="$scenarios $1"; shift ;;
  esac
done
[ -n "$scenarios" ] || scenarios=$ALL_SCENARIOS

[ "$(uname)" = Darwin ] || { echo "This script runs on macOS only." >&2; exit 2; }
[ -x "$GAME" ] || { echo "RimWorld not found at $GAME; set RIMWORLD_DIR." >&2; exit 2; }
[ -d "$MODS_DIR" ] || { echo "No Mods folder at $MODS_DIR." >&2; exit 2; }
if pgrep -x RimWorld >/dev/null; then echo "RimWorld is running; close it first." >&2; exit 2; fi

GAME_PID=""

# Puts the Mods folder and the logs back as they were before the run. Also runs at the start, when an earlier run was
# interrupted before it could do this itself.
restore() {
  if [ -n "$GAME_PID" ] && kill -0 "$GAME_PID" 2>/dev/null; then
    kill "$GAME_PID"; sleep 3; kill -9 "$GAME_PID" 2>/dev/null
  fi
  [ -e "$BACKUP/pending" ] || return 0
  for f in $TEST_FOLDERS; do rm -rf "${MODS_DIR:?}/$f"; done
  rm -rf "${MODS_DIR:?}/$SRL_FOLDER"
  if [ -d "$BACKUP/$SRL_FOLDER" ]; then
    if ! cp -Rp "$BACKUP/$SRL_FOLDER" "$MODS_DIR/" || ! diff -rq "$BACKUP/$SRL_FOLDER" "$MODS_DIR/$SRL_FOLDER" >/dev/null; then
      echo "Could not restore Mods/$SRL_FOLDER; your copy is in $BACKUP/$SRL_FOLDER" >&2
      return 1
    fi
  fi
  for f in Player.log Player-prev.log; do
    if [ -f "$BACKUP/$f" ]; then cp -p "$BACKUP/$f" "$LOG_DIR/"; else rm -f "$LOG_DIR/$f"; fi
  done
  rm -rf "$BACKUP"
  echo "Restored the Mods folder and the game's logs."
}

if [ -e "$BACKUP/pending" ]; then
  echo "An earlier run was interrupted; restoring first."
  restore || exit 1
fi
for f in $TEST_FOLDERS; do
  [ -e "$MODS_DIR/$f" ] && { echo "Mods/$f already exists; remove it first (it isn't from an interrupted run of this script)." >&2; exit 2; }
done

# Backups: the game's logs, and this mod's deployed copy if there is one. Only once they are complete does restore()
# have anything to do.
rm -rf "$BACKUP"
mkdir -p "$BACKUP" "$RESULTS" "$WORK/savedata/Config" || exit 1
for f in Player.log Player-prev.log; do
  if [ -f "$LOG_DIR/$f" ]; then cp -p "$LOG_DIR/$f" "$BACKUP/" || exit 1; fi
done
if [ -d "$MODS_DIR/$SRL_FOLDER" ]; then cp -Rp "$MODS_DIR/$SRL_FOLDER" "$BACKUP/" || exit 1; fi
touch "$BACKUP/pending"
trap restore EXIT
trap 'exit 130' INT TERM

# The mod, deployed as usual; the harness and the test mods next to it.
echo "Building the mod and the harness..."
build_log="$WORK/build.log"
if ! dotnet build "$REPO/Source/rimworld-same-room-lovin" -c Release -p:DeployToRimWorld=true -p:RimWorldModsDir="$MODS_DIR" >"$build_log" 2>&1 \
  || ! dotnet build "$HERE/Harness/SRLTestHarness.csproj" -c Release >>"$build_log" 2>&1; then
  grep -E 'error' "$build_log" | sort -u >&2
  echo "Build failed; see $build_log" >&2
  exit 1
fi
if [ -n "$dll" ]; then
  cp "$dll" "$MODS_DIR/$SRL_FOLDER/1.7/Assemblies/SameRoomLovin.dll" || exit 1
  echo "Testing $dll instead of the fresh build."
fi
mkdir -p "$MODS_DIR/SRLTest_Harness/Assemblies"
cp -R "$HERE/Harness/About" "$MODS_DIR/SRLTest_Harness/"
cp "$HERE/Harness/bin/SRLTestHarness.dll" "$MODS_DIR/SRLTest_Harness/Assemblies/"
cp -R "$HERE/TestMods/SRLBreakTree" "$MODS_DIR/SRLTest_BreakTree"
cp -R "$HERE/TestMods/SRLTagTree" "$MODS_DIR/SRLTest_TagTree"
cp -R "$HERE/TestMods/SRLSubtree" "$MODS_DIR/SRLTest_Subtree"

# A throwaway save-data folder: windowed, muted, never paused, so the game runs on its own.
cat >"$WORK/savedata/Config/Prefs.xml" <<'EOF'
<?xml version="1.0" encoding="utf-8"?>
<PrefsData>
  <volumeMaster>0</volumeMaster>
  <screenWidth>1280</screenWidth>
  <screenHeight>800</screenHeight>
  <fullscreen>False</fullscreen>
  <runInBackground>True</runInBackground>
  <pauseOnLoad>False</pauseOnLoad>
  <automaticPauseMode>Never</automaticPauseMode>
  <pauseOnError>False</pauseOnError>
  <openLogOnWarnings>False</openLogOnWarnings>
  <devMode>True</devMode>
  <langFolderName>English</langFolderName>
  <disableQuickStartCryptoSickness>True</disableQuickStartCryptoSickness>
</PrefsData>
EOF

# Starts the game for one scenario and waits for its result. Prints the checks; returns 0 when the scenario passed.
run_scenario() {
  local scenario=$1 diag mods start prev outcome
  read -r diag mods <<<"$(plan "$scenario")"
  rm -f "$SETTINGS_FILE"
  if [ "$diag" = on ]; then
    printf '<?xml version="1.0" encoding="utf-8"?>\n<SettingsBlock>\n\t<ModSettings Class="SameRoomLovin.SRL_Settings">\n\t\t<SRL_diagnostic_logging>True</SRL_diagnostic_logging>\n\t</ModSettings>\n</SettingsBlock>\n' >"$SETTINGS_FILE"
  fi
  start=$(date +%s)
  # The log as it was before launch (mtime, size, inode): the previous run's log must not count.
  prev=$(stat -f '%m %z %i' "$LOG" 2>/dev/null || echo none)
  "$GAME" -quicktest -savedatafolder="$WORK/savedata" -mod="$mods" -srltest="$scenario" >"$RESULTS/stdout-$scenario.txt" 2>&1 &
  GAME_PID=$!
  outcome="timed out"
  while [ $(($(date +%s) - start)) -lt "$TIMEOUT" ]; do
    if ! kill -0 "$GAME_PID" 2>/dev/null; then outcome="game exited"; break; fi
    if [ "$(stat -f '%m %z %i' "$LOG" 2>/dev/null || echo none)" != "$prev" ] && grep -q "\[SRLTEST\] RESULT .*scenario=$scenario" "$LOG"; then
      outcome="result logged"; break
    fi
    sleep 2
  done
  # The harness quits the game itself; give it a moment, then make sure it is gone.
  for _ in $(seq 1 15); do kill -0 "$GAME_PID" 2>/dev/null || break; sleep 1; done
  if kill -0 "$GAME_PID" 2>/dev/null; then kill "$GAME_PID"; sleep 3; kill -9 "$GAME_PID" 2>/dev/null; fi
  GAME_PID=""
  cp "$LOG" "$RESULTS/player-$scenario.log" 2>/dev/null
  echo "  $outcome after $(($(date +%s) - start)) s; $(grep -c 'ERROR' "$RESULTS/player-$scenario.log" 2>/dev/null) ERROR lines in the log"
  grep -E '\[SRLTEST\] (TEST|RESULT)' "$RESULTS/player-$scenario.log" 2>/dev/null | sed -E 's/^.*\[SRLTEST\] /  /' | cut -c1-300
  grep -q "\[SRLTEST\] RESULT PASS .*scenario=$scenario" "$RESULTS/player-$scenario.log" 2>/dev/null
}

summary=""
failed=0
for scenario in $scenarios; do
  echo "=== $scenario"
  missing=""
  read -r _ mods <<<"$(plan "$scenario")"
  for id in ${mods//,/ }; do
    read -r item folder <<<"$(workshop_item "$id")"
    [ -n "${item:-}" ] || continue
    if [ ! -d "$WORKSHOP_DIR/$item" ]; then
      missing="$missing $id (Workshop $item)"
    elif [ ! -d "$MODS_DIR/$folder" ]; then
      # A copy without PublishedFileId.txt: -mod= loads only mods in the Mods folder.
      cp -R "$WORKSHOP_DIR/$item" "$MODS_DIR/$folder" && rm -f "$MODS_DIR/$folder/About/PublishedFileId.txt"
    fi
  done
  if [ -n "$missing" ]; then
    echo "  skipped: needs$missing"
    summary="$summary$scenario SKIPPED\n"
  elif run_scenario "$scenario"; then
    summary="$summary$scenario PASS\n"
  else
    summary="$summary$scenario FAIL\n"
    failed=1
  fi
done

echo "=== summary (logs in $RESULTS)"
printf '%b' "$summary" | sed 's/^/  /'
exit $failed
