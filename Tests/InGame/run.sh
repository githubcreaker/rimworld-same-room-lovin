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
TEST_FOLDERS="SRLTest_Harness SRLTest_Harmony SRLTest_RotR SRLTest_Intimacy SRLTest_WBR SRLTest_VEF SRLTest_Highmate SRLTest_Charmweavers SRLTest_Yayo SRLTest_BreakTree SRLTest_TagTree SRLTest_Subtree SRLTest_WrapTree SRLTest_ApiOther"
ALL_SCENARIOS="single group fixes departures scale settings german compat reservations ideology brokentree tagtree subtree wraptree api rotr intimacy wbr reload reload-rotr reload-intimacy reload-wbr highmate highmate-approaches highmate-intimacy charmweavers yayo allmods removal removal-load removal-prep removal-prep-load"
# The official DLCs, by their folder in the game's Data folder; their package IDs are ludeon.rimworld.<name in lower case>.
DLCS="Royalty Ideology Biotech Anomaly Odyssey"
MODS_CONFIG="$WORK/savedata/Config/ModsConfig.xml"
# A test-only German translation, put into the deployed copy for the german scenario.
GERMAN_DIR="$MODS_DIR/$SRL_FOLDER/Languages/German"

usage() {
  cat <<EOF
usage: Tests/InGame/run.sh [--dll FILE] [--without-dlc NAME ...] [--headless] [scenario ...]

Scenarios (all of them when none is given):
  single, group    one lovin' between separate beds; group lovin'
  fixes            the fixes from the 1.7 review (without Biotech or Anomaly, it skips the pregnancy or the
                   pleasure pulse check)
  departures       lovers 14 or younger, pawns told to leave when their quest ends, guests and slaves (needs
                   Ideology, else skipped) as partners, and lovers whose quest ends, who leave the map or die
                   during lovin', with a save and reload
  scale            a large colony: times the room search and the job giver in a 60-bed barracks of 30
                   couples, on and off lovin' cooldown
  settings         the settings page, defaults, saving, translations, diagnostics
  german           the settings scenario in German, with a test-only translation of one key
  compat           vanilla's job for shared beds; cooldown and job giver patches (needs Harmony)
  reservations     reservations during group lovin': beds, partners who leave, the starter, and a save and
                   reload of a group as v1.4.0 saved it (needs Harmony)
  ideology         Ideology's physical love precepts: who can have lovin' and who can join a group (needs
                   Ideology)
  brokentree, tagtree, subtree
                   the diagnostic report's think-tree check, with a test mod that rearranges the tree
  wraptree         the same, with a test mod loaded first that wraps vanilla's lovin' node in a node of its own:
                   this mod's patch replaces it there
  api              SameRoomLovinAPI, used by reflection as other mods would, through a save and reload
  rotr             Romance On The Rim's Romance need (needs Harmony and Romance On The Rim)
  intimacy         Intimacy - Friends n' Lovers (needs Harmony, Intimacy and Biotech)
  wbr              Way Better Romance (needs Harmony and Way Better Romance)
  reload           saving and loading during lovin', with diagnostic logging on; and with another mod loaded:
  reload-rotr, reload-intimacy, reload-wbr
                   Romance On The Rim, Intimacy (needs Biotech) or Way Better Romance (each needs Harmony)
  highmate         VE Highmate's Lovin' need through a save and reload (needs Harmony, the Vanilla Expanded
                   Framework, Highmate and Biotech)
  highmate-approaches
                   Highmate's lovin' approaches and perfect-body memories in this mod's jobs (needs the same)
  highmate-intimacy
                   psychic conception's pregnancy with Intimacy, which rolls instead (needs the same and Intimacy)
  charmweavers     ReSplice: Charmweavers (needs Harmony, the Vanilla Expanded Framework, Charmweavers and Biotech)
  yayo             Yayo's Animation (Continued) drawing lovin' (needs Harmony and Yayo's Animation)
  allmods          the reload scenario with every mod the other scenarios load, at once, as in a game with
                   many mods
                   (needs all of them and Biotech)
  removal          saving during lovin' with Harmony: this mod's jobs saved as Wait jobs, the live game
                   untouched, and the jobs put back when loaded with this mod (needs Harmony)
  removal-load     loading the removal scenario's save without this mod; runs after removal, which it
                   adds when it isn't given
  removal-prep     without Harmony, the "Prepare to remove this mod" setting: this mod's lovin' ends,
                   none starts while it is on, and the save names none of this mod's jobs
  removal-prep-load
                   loading the removal-prep scenario's save without this mod; runs after removal-prep,
                   which it adds when it isn't given

Options:
  --dll FILE       test this SameRoomLovin.dll instead of the fresh build, e.g. an earlier one from
                   git show HEAD:1.7/Assemblies/SameRoomLovin.dll > /tmp/old.dll
  --without-dlc NAME
                   run without this DLC (Royalty, Ideology, Biotech, Anomaly or Odyssey), as a player who
                   doesn't own it would; scenarios that need it are skipped. Repeat for more than one.
  --headless       start the game with no window (-Headless), so nothing pops up during a run. It isn't
                   faster: loading takes most of each run either way. A headless game draws no UI and no
                   pawns, so settings and german, which check the settings page, and yayo, which checks
                   pawns as they are drawn, still run in a window.

Scenarios that need a Workshop mod you aren't subscribed to, or a DLC that isn't installed, are skipped. The
game's logs from each run are kept in $RESULTS.
EOF
}

# For a scenario, on one line: the harness's scenario (-srltest=), whether diagnostic logging is on, the game's
# language, the DLCs it needs ("-" for none), then the mods to load, in order. The harness checks the DLCs too
# (SRLTestPrereq), and reports a missing one as RESULT SKIP.
plan() {
  local harmony=brrainz.harmony
  case "$1" in
    single | group | settings) echo "$1 off English - $SRL,srltest.harness" ;;
    fixes) echo "fixes off English - $SRL,srltest.harness" ;;
    departures) echo "departures on English - $SRL,srltest.harness" ;;
    scale) echo "scale off English - $SRL,srltest.harness" ;;
    german) echo "settings off German - $SRL,srltest.harness" ;;
    compat) echo "compat on English - $harmony,$SRL,srltest.harness" ;;
    reservations) echo "reservations on English - $harmony,$SRL,srltest.harness" ;;
    ideology) echo "ideology on English Ideology $SRL,srltest.harness" ;;
    brokentree) echo "brokentree on English - $SRL,srltest.breaktree,srltest.harness" ;;
    tagtree | subtree) echo "$1 on English - $SRL,srltest.$1,srltest.harness" ;;
    wraptree) echo "wraptree on English - srltest.wraptree,$SRL,srltest.harness" ;;
    api) echo "api on English - $SRL,srltest.harness,srltest.apiother" ;;
    rotr) echo "rotr on English - $harmony,telardo.RomanceOnTheRim,$SRL,srltest.harness" ;;
    intimacy) echo "intimacy on English Biotech $harmony,LovelyDovey.Sex.WithEuterpe,$SRL,srltest.harness" ;;
    wbr) echo "wbr on English - $harmony,divineDerivative.Romance,$SRL,srltest.harness" ;;
    reload) echo "reload on English - $SRL,srltest.harness" ;;
    reload-rotr) echo "reload on English - $harmony,telardo.RomanceOnTheRim,$SRL,srltest.harness" ;;
    reload-intimacy) echo "reload on English Biotech $harmony,LovelyDovey.Sex.WithEuterpe,$SRL,srltest.harness" ;;
    reload-wbr) echo "reload on English - $harmony,divineDerivative.Romance,$SRL,srltest.harness" ;;
    highmate) echo "reload on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,vanillaracesexpanded.highmate,$SRL,srltest.harness" ;;
    highmate-approaches) echo "highmate-approaches on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,vanillaracesexpanded.highmate,$SRL,srltest.harness" ;;
    highmate-intimacy) echo "highmate-intimacy on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,vanillaracesexpanded.highmate,LovelyDovey.Sex.WithEuterpe,$SRL,srltest.harness" ;;
    charmweavers) echo "charmweavers on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,ReSplice.XOTR.Charmweavers,$SRL,srltest.harness" ;;
    yayo) echo "yayo off English - $harmony,com.yayo.yayoAni.continued,$SRL,srltest.harness" ;;
    allmods) echo "reload on English $(allmods_plan)" ;;
    removal) echo "removal on English - $harmony,$SRL,srltest.harness" ;;
    removal-load) echo "removal-load off English - srltest.harness" ;;
    removal-prep) echo "removal-prep on English - $SRL,srltest.harness" ;;
    removal-prep-load) echo "removal-prep-load off English - srltest.harness" ;;
    *) return 1 ;;
  esac
}

# For allmods: every mod that another scenario loads, apart from the test mods, so that a mod a new scenario tests
# joins it without being listed twice, and the DLCs those scenarios need. Printed as "DLCs mods". The mods go in the
# order their loadAfter rules need: Harmony, then the Vanilla Expanded Framework, which others load after; Intimacy
# last, which loads after Way Better Romance and the framework; the rest as the scenarios list them; then this mod and
# the harness.
allmods_plan() {
  local s dlcs mods id dlc own seen=" " need="" first="" middle="" last=""
  for s in $ALL_SCENARIOS; do
    [ "$s" = allmods ] && continue
    read -r _ _ _ dlcs mods <<<"$(plan "$s")"
    own=""
    for id in ${mods//,/ }; do
      case "$id" in "$SRL" | srltest.*) continue ;; esac
      own=yes
      case "$seen" in *" $id "*) continue ;; esac
      seen="$seen$id "
      case "$id" in
        brrainz.harmony) first="$id,$first" ;;
        OskarPotocki.VanillaFactionsExpanded.Core) first="$first$id," ;;
        LovelyDovey.Sex.WithEuterpe) last="$last$id," ;;
        *) middle="$middle$id," ;;
      esac
    done
    # Only the DLCs of scenarios that load another mod: the ideology scenario's isn't needed here.
    [ -n "$own" ] || continue
    for dlc in ${dlcs//,/ }; do
      case "$dlc,$need," in -,*) ;; *",$dlc,"*) ;; *) need="$need,$dlc" ;; esac
    done
  done
  need=${need#,}
  echo "${need:--} $first$middle$last$SRL,srltest.harness"
}

# The Workshop item and the test folder for a mod that a scenario loads, other than this mod and the harness.
workshop_item() {
  case "$1" in
    brrainz.harmony) echo "2009463077 SRLTest_Harmony" ;;
    telardo.RomanceOnTheRim) echo "2654432921 SRLTest_RotR" ;;
    LovelyDovey.Sex.WithEuterpe) echo "3498422643 SRLTest_Intimacy" ;;
    divineDerivative.Romance) echo "2877731755 SRLTest_WBR" ;;
    OskarPotocki.VanillaFactionsExpanded.Core) echo "2023507013 SRLTest_VEF" ;;
    vanillaracesexpanded.highmate) echo "2995385834 SRLTest_Highmate" ;;
    ReSplice.XOTR.Charmweavers) echo "3131996691 SRLTest_Charmweavers" ;;
    com.yayo.yayoAni.continued) echo "2877292196 SRLTest_Yayo" ;;
  esac
}

# The game's folder name for a language.
language_folder() {
  case "$1" in
    German) echo "German (Deutsch)" ;;
    *) echo "$1" ;;
  esac
}

lower() { tr '[:upper:]' '[:lower:]' <<<"$1"; }

dll=""
without=""
headless=""
scenarios=""
while [ $# -gt 0 ]; do
  case "$1" in
    -h | --help) usage; exit 0 ;;
    --dll)
      [ $# -ge 2 ] && [ -f "$2" ] || { echo "--dll needs a file" >&2; exit 2; }
      dll=$(cd "$(dirname "$2")" && pwd)/$(basename "$2"); shift 2 ;;
    --without-dlc)
      case " $DLCS " in *" ${2:-} "*) ;; *) echo "--without-dlc needs one of: $DLCS" >&2; exit 2 ;; esac
      without="$without $2"; shift 2 ;;
    --headless) headless=yes; shift ;;
    -*) echo "unknown option $1" >&2; usage >&2; exit 2 ;;
    *)
      plan "$1" >/dev/null || { echo "unknown scenario $1" >&2; usage >&2; exit 2; }
      scenarios="$scenarios $1"; shift ;;
  esac
done
[ -n "$scenarios" ] || scenarios=$ALL_SCENARIOS
# The scenario whose save a load scenario loads, made earlier in the same run.
save_maker() {
  case "$1" in
    removal-load) echo removal ;;
    removal-prep-load) echo removal-prep ;;
  esac
}
# Each loader runs right after its maker: the maker is added when it isn't given, and moved when given after it.
for loader in removal-load removal-prep-load; do
  maker=$(save_maker "$loader")
  case " $scenarios " in
    *" $loader "*)
      scenarios=" $scenarios "
      scenarios=${scenarios/ $maker / }
      scenarios=${scenarios/ $loader / $maker $loader } ;;
  esac
done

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
cp -R "$HERE/TestMods/SRLWrapTree" "$MODS_DIR/SRLTest_WrapTree"
cp -R "$HERE/TestMods/SRLApiOther" "$MODS_DIR/SRLTest_ApiOther"

# A throwaway save-data folder: windowed, muted, never paused, so the game runs on its own, in the given language.
write_prefs() {
  cat >"$WORK/savedata/Config/Prefs.xml" <<EOF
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
  <langFolderName>$1</langFolderName>
  <disableQuickStartCryptoSickness>True</disableQuickStartCryptoSickness>
</PrefsData>
EOF
}

# With --without-dlc, the mods go in the throwaway ModsConfig.xml instead: -mod= always adds every installed DLC.
# Every DLC is listed as known, so the game doesn't add the left-out one as new.
write_mods_config() {
  local id dlc
  {
    echo '<?xml version="1.0" encoding="utf-8"?>'
    echo '<ModsConfigData>'
    echo '  <version>1.7</version>'
    echo '  <activeMods>'
    echo '    <li>ludeon.rimworld</li>'
    for dlc in $DLCS; do
      case " $without " in *" $dlc "*) continue ;; esac
      [ -d "$RIMWORLD_DIR/Data/$dlc" ] && echo "    <li>ludeon.rimworld.$(lower "$dlc")</li>"
    done
    for id in ${1//,/ }; do echo "    <li>$(lower "$id")</li>"; done
    echo '  </activeMods>'
    echo '  <knownExpansions>'
    for dlc in $DLCS; do echo "    <li>ludeon.rimworld.$(lower "$dlc")</li>"; done
    echo '  </knownExpansions>'
    echo '</ModsConfigData>'
  } >"$MODS_CONFIG"
}

# An error record in the game's log, from any source, e.g. "2026-12-08 02:35:31.059  ERROR [Verse] ...". A passing
# run logs none: the scenarios' deliberate failures are logged as warnings.
ERROR_RECORD='^[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9:.]+ +(ERROR|FATAL|CRITICAL) \['

# Error records a scenario expects, as an extended regular expression ("^$" for none). Loading a save without this mod,
# the game can't make its empty world component and logs two errors about it, once.
expected_errors() {
  case "$1" in
    removal-load | removal-prep-load) echo "Could not find class SameRoomLovin\.SRL_WorldComp |SaveableFromNode exception: System\.ArgumentException: Can't load abstract class RimWorld\.Planet\.WorldComponent" ;;
    *) echo '^$' ;;
  esac
}

# Starts the game for one scenario and waits for its result. Prints the checks. Returns 0 only when this launch wrote
# the log, the game quit by itself with status 0, the scenario logged RESULT PASS and the log has no error records;
# 3 when the harness skipped the scenario (RESULT SKIP, for a missing DLC), with the reason in $skip_reason; else 1.
run_scenario() {
  local scenario=$1 harness diag lang mods start run_id outcome status killed="" problems="" errors
  local result="$RESULTS/player-$scenario.log" mod_arg=() window_arg=()
  read -r harness diag lang _ mods <<<"$(plan "$scenario")"
  if [ -n "$headless" ]; then
    # A headless game never runs the UI's drawing code (OnGUI) and doesn't draw pawns. The settings and removal-prep
    # scenarios draw the settings page, and the yayo scenario reads what Yayo's Animation works out as pawns are drawn.
    case "$harness" in
      settings) echo "  in a window: it draws the settings page" ;;
      removal-prep) echo "  in a window: it draws the settings page as at the title screen" ;;
      yayo) echo "  in a window: it checks pawns as they are drawn" ;;
      *) window_arg=(-Headless) ;;
    esac
  fi
  rm -f "$SETTINGS_FILE" "$result" "$MODS_CONFIG"
  if [ "$diag" = on ]; then
    printf '<?xml version="1.0" encoding="utf-8"?>\n<SettingsBlock>\n\t<ModSettings Class="SameRoomLovin.SRL_Settings">\n\t\t<SRL_diagnostic_logging>True</SRL_diagnostic_logging>\n\t</ModSettings>\n</SettingsBlock>\n' >"$SETTINGS_FILE"
  fi
  write_prefs "$(language_folder "$lang")"
  if [ "$lang" = German ]; then
    [ ! -e "$GERMAN_DIR" ] || { echo "  FAIL: the deployed mod already has $GERMAN_DIR"; return 1; }
    cp -R "$HERE/Languages/German" "$GERMAN_DIR" || return 1
  fi
  if [ -n "$without" ]; then write_mods_config "$mods"; else mod_arg=(-mod="$mods"); fi
  start=$(date +%s)
  # A tag for this launch. The game writes its command line at the top of its log, so a log without the tag is an
  # earlier run's and never counts. The game ignores the argument. -srltestmods: the mods this run loads, which the
  # harness checks are all active before the scenario runs (SRLTestPrereq), as a mod can fail to load.
  run_id="$scenario-$$-$start"
  # -NoCrashDialog: a crash ends the game instead of waiting for someone to close a dialog.
  "$GAME" -quicktest -NoCrashDialog ${window_arg[@]+"${window_arg[@]}"} -savedatafolder="$WORK/savedata" ${mod_arg[@]+"${mod_arg[@]}"} \
    -srltest="$harness" -srltestrun="$run_id" -srltestmods="$mods" >"$RESULTS/stdout-$scenario.txt" 2>&1 &
  GAME_PID=$!
  outcome="timed out"
  while [ $(($(date +%s) - start)) -lt "$TIMEOUT" ]; do
    if ! kill -0 "$GAME_PID" 2>/dev/null; then outcome="game exited"; break; fi
    if grep -qF -- "-srltestrun=$run_id" "$LOG" 2>/dev/null && grep -q "\[SRLTEST\] RESULT .*scenario=$harness" "$LOG"; then
      outcome="result logged"; break
    fi
    sleep 2
  done
  # The harness quits the game itself; give it a moment, then make sure it is gone.
  for _ in $(seq 1 15); do kill -0 "$GAME_PID" 2>/dev/null || break; sleep 1; done
  if kill -0 "$GAME_PID" 2>/dev/null; then
    killed=yes; kill "$GAME_PID"; sleep 3; kill -9 "$GAME_PID" 2>/dev/null
  fi
  wait "$GAME_PID" 2>/dev/null
  status=$?
  GAME_PID=""
  rm -rf "$GERMAN_DIR" "$MODS_CONFIG"
  echo "  $outcome after $(($(date +%s) - start)) s; $([ -n "$killed" ] && echo "the game didn't quit, so it was stopped" || echo "the game quit with status $status")"
  if [ -n "$killed" ]; then problems="the game didn't quit by itself"
  elif [ "$status" -ne 0 ]; then problems="the game quit with status $status"
  fi
  if ! grep -qF -- "-srltestrun=$run_id" "$LOG" 2>/dev/null; then
    problems="${problems:+$problems; }no log from this launch"
  elif ! cp "$LOG" "$result"; then
    problems="${problems:+$problems; }could not copy the log"
  else
    grep -E '\[SRLTEST\] (TEST|RESULT)' "$result" | sed -E 's/^.*\[SRLTEST\] /  /' | cut -c1-300
    skip_reason=$(grep -m1 "\[SRLTEST\] RESULT SKIP scenario=$harness : " "$result" | sed -E 's/^.*\[SRLTEST\] RESULT SKIP scenario=[^ ]+ : //')
    # A skipped scenario says so before it does anything, so what else is in the log doesn't count.
    if [ -n "$skip_reason" ] && [ -z "$problems" ]; then return 3; fi
    grep -q "\[SRLTEST\] RESULT PASS .*scenario=$harness" "$result" || problems="${problems:+$problems; }no RESULT PASS"
    # The prerequisite check fails a run whose mods didn't all load, whatever the scenario logs after it.
    ! grep -q "\[SRLTEST\] RESULT FAIL .*scenario=$harness" "$result" || problems="${problems:+$problems; }RESULT FAIL"
    errors=$(grep -E "$ERROR_RECORD" "$result" | grep -cvE "$(expected_errors "$scenario")")
    if [ "$errors" -gt 0 ]; then
      problems="${problems:+$problems; }$errors error record(s) in the log"
      grep -E "$ERROR_RECORD" "$result" | grep -vE "$(expected_errors "$scenario")" | head -n 5 | sed -E 's/^[^ ]+ [^ ]+ +/  log: /' | cut -c1-300
    fi
  fi
  [ -z "$problems" ] || { echo "  FAIL: $problems"; return 1; }
}

summary=""
failed=0
# " removal=PASS removal-prep=SKIPPED ": how each scenario that makes a save for a load scenario did in this run.
made=" "
for scenario in $scenarios; do
  echo "=== $scenario"
  case "$scenario" in
    removal | removal-prep)
      # A fresh save for the load scenario, never one left by an earlier run.
      rm -f "$WORK/savedata/Saves/srltest-$scenario.rws" "$WORK/savedata/srltest-$scenario.txt" ;;
  esac
  maker=$(save_maker "$scenario")
  if [ -n "$maker" ]; then
    case "$made" in
      *" $maker=PASS "*) ;;
      *" $maker=SKIPPED "*)
        echo "  skipped: needs the $maker scenario's save, and $maker was skipped"
        summary="$summary$scenario SKIPPED: needs the $maker scenario's save\n"
        continue ;;
      *)
        echo "  FAIL: needs the $maker scenario to pass earlier in this run"
        summary="$summary$scenario FAIL\n"
        failed=1
        continue ;;
    esac
  fi
  missing=""
  read -r _ _ _ dlcs mods <<<"$(plan "$scenario")"
  for dlc in ${dlcs//,/ }; do
    [ "$dlc" = - ] && continue
    case " $without " in
      *" $dlc "*) missing="$missing the $dlc DLC (left out with --without-dlc)" ;;
      *) [ -d "$RIMWORLD_DIR/Data/$dlc" ] || missing="$missing the $dlc DLC (not installed)" ;;
    esac
  done
  for id in ${mods//,/ }; do
    read -r item folder <<<"$(workshop_item "$id")"
    [ -n "${item:-}" ] || continue
    if [ ! -d "$WORKSHOP_DIR/$item" ]; then
      missing="$missing $id (Workshop $item)"
    elif [ ! -d "$MODS_DIR/$folder" ]; then
      # A copy without PublishedFileId.txt: -mod= loads only mods in the Mods folder. -H follows a symbolic link
      # given as the item itself.
      cp -RH "$WORKSHOP_DIR/$item" "$MODS_DIR/$folder" && rm -f "$MODS_DIR/$folder/About/PublishedFileId.txt"
    fi
  done
  if [ -n "$missing" ]; then
    echo "  skipped: needs$missing"
    summary="$summary$scenario SKIPPED: needs$missing\n"
    made="$made$scenario=SKIPPED "
    continue
  fi
  skip_reason=""
  run_scenario "$scenario"
  case $? in
    0) summary="$summary$scenario PASS\n"; result=PASS ;;
    3)
      echo "  skipped by the harness: $skip_reason"
      summary="$summary$scenario SKIPPED: $skip_reason\n"; result=SKIPPED ;;
    *)
      summary="$summary$scenario FAIL\n"
      failed=1; result=FAIL ;;
  esac
  made="$made$scenario=$result "
done

echo "=== summary (logs in $RESULTS)"
printf '%b' "$summary" | sed 's/^/  /'
exit $failed
