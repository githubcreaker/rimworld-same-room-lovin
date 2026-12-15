#!/bin/bash
# Runs Same Room Lovin's in-game tests in RimWorld 1.7 on macOS. It builds the mod and the test harness, installs them
# in the game's Mods folder with whatever else each scenario needs, starts the game once per scenario and reads the
# result from the game's log. Afterward it puts the Mods folder and the game's logs back as they were.
# See README.md next to this script.
set -u

HERE=$(cd "$(dirname "$0")" && pwd)
REPO=$(cd "$HERE/../.." && pwd)
RIMWORLD_DIR=${RIMWORLD_DIR:-"$HOME/Library/Application Support/Steam/steamapps/common/RimWorld"}
WORKSHOP_DIR=${WORKSHOP_DIR:-"$HOME/Library/Application Support/Steam/steamapps/workshop/content/294100"}
LOG_DIR=${LOG_DIR:-"$HOME/Library/Application Support/Ludeon Studios/RimWorld by Ludeon Studios/Logs"}
TMP=${TMPDIR:-/tmp}
# The default work folder, which is this script's own by its name.
DEFAULT_WORK="${TMP%/}/srl-ingame-tests"
WORK=${SRL_TEST_DIR:-"$DEFAULT_WORK"}
TIMEOUT=${SRL_TEST_TIMEOUT:-600}
# Absolute: the build reads a relative path from each project's own folder, and the game may not run in this one.
case "$RIMWORLD_DIR" in /*) ;; *) RIMWORLD_DIR="$PWD/$RIMWORLD_DIR" ;; esac
case "$WORKSHOP_DIR" in /*) ;; *) WORKSHOP_DIR="$PWD/$WORKSHOP_DIR" ;; esac
case "$LOG_DIR" in /*) ;; *) LOG_DIR="$PWD/$LOG_DIR" ;; esac
case "$WORK" in /*) ;; *) WORK="$PWD/$WORK" ;; esac

# The game's executable, and the DLLs the mod and the harness are built against, which must be that game's.
MANAGED_DIR="$RIMWORLD_DIR/RimWorld.app/Contents/MacOS"
GAME="$MANAGED_DIR/RimWorld"
# The Harmony mod's DLL the mod and the harness are built against: that of the copy the scenarios install.
HARMONY_DLL="$WORKSHOP_DIR/2009463077/1.7/Assemblies/0Harmony.dll"
MODS_DIR="$RIMWORLD_DIR/Mods"
LOG="$LOG_DIR/Player.log"
SRL=githubcreaker.SameRoomLovin
SRL_FOLDER=SameRoomLovin-Continued
SAVEDATA="$WORK/savedata"
SETTINGS_FILE="$SAVEDATA/Config/Mod_${SRL_FOLDER}_SRL_Mod.xml"
BACKUP="$WORK/backup"
# The marks of a backup folder and a save-data folder this script made, each written into its folder as soon as the
# folder is made. The script deletes a backup folder, and writes into a save-data folder, only with its mark (or as an
# earlier version left it: see own_backup and the save-data check), so that an SRL_TEST_DIR that names a folder already
# in use, which may hold folders of these names, loses nothing.
BACKUP_MARK="$BACKUP/.srl-ingame-tests-backup"
SAVEDATA_MARK="$SAVEDATA/.srl-ingame-tests-savedata"
# The marker, in the Mods folder and the logs folder, of a backup still to be put back.
MARK=.srl-ingame-tests.pending
RESULTS="$WORK/results"
# Every folder this script adds to Mods/, and removes again afterward.
TEST_FOLDERS="SRLTest_Harness SRLTest_Harmony SRLTest_RotR SRLTest_Intimacy SRLTest_WBR SRLTest_VEF SRLTest_Highmate SRLTest_Charmweavers SRLTest_Yayo SRLTest_ThreeInABed SRLTest_WideBed SRLTest_PolyamoryBeds SRLTest_BreakTree SRLTest_TagTree SRLTest_Subtree SRLTest_WrapTree SRLTest_ApiOther"
ALL_SCENARIOS="single group fixes departures scale chance settings german compat reservations ideology brokentree tagtree subtree wraptree api rotr intimacy wbr brokensetup reload reload-rotr reload-intimacy reload-wbr highmate highmate-approaches highmate-intimacy charmweavers yayo threeinabed widebed polyamory allmods removal removal-load removal-prep removal-prep-load"
# The official DLCs, by their folder in the game's Data folder; their package IDs are ludeon.rimworld.<name in lower case>.
DLCS="Royalty Ideology Biotech Anomaly Odyssey"
MODS_CONFIG="$SAVEDATA/Config/ModsConfig.xml"
# A test-only German translation, put into the deployed copy for the german scenario.
GERMAN_DIR="$MODS_DIR/$SRL_FOLDER/Languages/German"

usage() {
  cat <<EOF
usage: Tests/InGame/run.sh [--dll FILE] [--without-dlc NAME ...] [--window | --headless] [scenario ...]

Scenarios (all of them when none is given):
  single, group    one lovin' between separate beds; group lovin'
  fixes            the fixes from the 1.7 review (without Biotech or Anomaly, it skips the pregnancy or the
                   pleasure pulse check)
  departures       lovers 14 or younger, pawns told to leave when their quest ends, guests and slaves (needs
                   Ideology, else skipped) as partners, and lovers whose quest ends, who leave the map or die
                   during lovin', with a save and reload; a pair whose partner's job names someone else or whose
                   partner didn't load; group partners whose job names someone else as their starter, or
                   another group's; and a pair and a group loaded mid-lovin' from a save made to look older
  scale            a large colony: times the room search and the job giver in a 60-bed barracks of 30
                   couples, on and off lovin' cooldown
  chance           the hourly lovin' chance with two lovers, one or both on cooldown, and the pair partner
                   chosen in proportion to each one's chance (needs Harmony)
  settings         the settings page, defaults, saving, translations, diagnostics
  german           the settings scenario in German, with a test-only translation of one key
  compat           vanilla's job for shared beds; cooldown and job giver patches; beds that list
                   a pawn twice, or overlap (needs Harmony)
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
  brokensetup      this mod's setup of its Romance On The Rim hook throws at startup: only that hook is turned
                   off, and Way Better Romance's hooks still work (needs Harmony, Romance On The Rim and Way
                   Better Romance)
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
  threeinabed      Three in a Bed's beds with an extra sleeper: vanilla's lovin' job giver, and a patch on it,
                   decide about the lover this mod chose; group lovin' in such a bed (needs Harmony and Three
                   in a Bed)
  widebed          the same in a bed three spots wide from a test mod, without Harmony: vanilla's job giver
                   decides about the first lover, and this mod gives the job with the lover it chose
  polyamory        Polyamory Beds' beds for three, four and five: vanilla's lovin' job giver decides about the
                   lover this mod chose, past two lovers ahead of it; group lovin' of five in one bed (needs
                   Harmony and Polyamory Beds)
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
                   git show "HEAD:Same Room Lovin/1.7/Assemblies/SameRoomLovin.dll" > /tmp/old.dll
  --without-dlc NAME
                   run without this DLC (Royalty, Ideology, Biotech, Anomaly or Odyssey), as a player who
                   doesn't own it would; scenarios that need it are skipped. Repeat for more than one.
  --window         show the game in a window, to watch a run. By default the game draws offscreen, with
                   no window (WAYLITH_BACKEND=offscreen): it runs and draws as usual, screenshots included,
                   but never comes to the front, and the keyboard and mouse never reach it.
  --headless       start the game with -Headless: no graphics device and no sound. It isn't faster:
                   loading takes most of each run either way. A headless game draws no UI and no pawns, so
                   settings and german, which check the settings page, removal-prep, which draws it as at
                   the title screen too, and yayo, which checks pawns as they are drawn, still draw,
                   offscreen. Not with --window.

Scenarios that need a Workshop mod you aren't subscribed to, or a DLC that isn't installed, are skipped, but a
run in which no scenario ran fails. The game's logs from each run are kept in $RESULTS.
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
    chance) echo "chance off English - $harmony,$SRL,srltest.harness" ;;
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
    brokensetup) echo "brokensetup on English - $harmony,telardo.RomanceOnTheRim,divineDerivative.Romance,$SRL,srltest.harness" ;;
    reload) echo "reload on English - $SRL,srltest.harness" ;;
    reload-rotr) echo "reload on English - $harmony,telardo.RomanceOnTheRim,$SRL,srltest.harness" ;;
    reload-intimacy) echo "reload on English Biotech $harmony,LovelyDovey.Sex.WithEuterpe,$SRL,srltest.harness" ;;
    reload-wbr) echo "reload on English - $harmony,divineDerivative.Romance,$SRL,srltest.harness" ;;
    highmate) echo "reload on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,vanillaracesexpanded.highmate,$SRL,srltest.harness" ;;
    highmate-approaches) echo "highmate-approaches on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,vanillaracesexpanded.highmate,$SRL,srltest.harness" ;;
    highmate-intimacy) echo "highmate-intimacy on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,vanillaracesexpanded.highmate,LovelyDovey.Sex.WithEuterpe,$SRL,srltest.harness" ;;
    charmweavers) echo "charmweavers on English Biotech $harmony,OskarPotocki.VanillaFactionsExpanded.Core,ReSplice.XOTR.Charmweavers,$SRL,srltest.harness" ;;
    yayo) echo "yayo off English - $harmony,com.yayo.yayoAni.continued,$SRL,srltest.harness" ;;
    threeinabed) echo "threeinabed on English - $harmony,ToumanLin.ThreeInABed,$SRL,srltest.harness" ;;
    widebed) echo "widebed on English - $SRL,srltest.widebed,srltest.harness" ;;
    polyamory) echo "polyamory on English - $harmony,Meltup.PolyamoryBeds.Vanilla,$SRL,srltest.harness" ;;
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
    ToumanLin.ThreeInABed) echo "3770414736 SRLTest_ThreeInABed" ;;
    Meltup.PolyamoryBeds.Vanilla) echo "3276496684 SRLTest_PolyamoryBeds" ;;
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
# How the game shows: offscreen (the default), in a window (--window), or headless (--headless).
display=offscreen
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
    --window | --headless)
      want=${1#--}
      if [ "$display" != offscreen ] && [ "$display" != "$want" ]; then
        echo "--window and --headless don't go together: choose one" >&2; exit 2
      fi
      display=$want; shift ;;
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
# The game ignores an argument such as -savedatafolder=<folder> when the folder's path has a "=" in it, and would then
# use the player's own save data, this mod's settings included.
case "$WORK" in
  *=*) echo "The tests' folder, $WORK, has a \"=\" in its path, which the game can't take; set SRL_TEST_DIR to another folder." >&2; exit 2 ;;
esac

# A folder's path as stored on disk: bash's own pwd -P keeps the capitalization it was given, /bin/pwd -P doesn't.
real_path() { (cd "$1" && /bin/pwd -P); }
# A folder's device and inode.
folder_id() { stat -f '%d:%i' "$1"; }
# The UUID of the volume a folder is on, which stays the same when the volume is mounted again, unlike its device
# number; nothing when diskutil can't tell.
volume_uuid() {
  local dev
  dev=$(stat -f %Sd "$1") || return 0
  diskutil info -plist "$dev" 2>/dev/null | plutil -extract VolumeUUID raw - 2>/dev/null
}
# Whether folder $1 is folder $2: the same path on disk, or, while both exist, the same device and inode.
same_folder() { [ "$1" = "$2" ] || { [ -d "$1" ] && [ -d "$2" ] && [ "$(folder_id "$1")" = "$(folder_id "$2")" ]; }; }

# One run at a time per Mods folder, logs folder and work folder: a second run would take the first one's test copies
# for the player's own, put the first one's backup back while it is still building, or mix two games' logs. Each
# folder gets a lock file, which stays there (the game lists only folders in Mods, and reads no other file in its logs
# folder). The lock is the system's own on the open file (lockf -s), held by every process that inherits it: the build
# and the game hold it with this script, so a build or game still running after the script was killed keeps the next
# run out until it ends. It is free once they have all ended, however they ended.
mkdir -p "$LOG_DIR" "$WORK" || exit 1
MODS_REAL=$(real_path "$MODS_DIR") && LOG_REAL=$(real_path "$LOG_DIR") && WORK_REAL=$(real_path "$WORK") || exit 1

# Takes the lock in folder $2 on file descriptor $1, which stays open until the script ends, or stops the script when
# another process holds it. Bash 3.2, macOS's, can't choose a free descriptor itself, so the caller gives one.
take_lock() {
  local file="$2/.srl-ingame-tests.lock" status holders
  eval "exec $1>>\"\$file\"" || { echo "Could not open $file." >&2; exit 2; }
  lockf -s -t 0 "$1"
  status=$?
  [ "$status" -eq 0 ] && return
  # This script's own descriptor is closed first, so it isn't listed with the others.
  eval "exec $1>&-"
  if [ "$status" -ne 75 ]; then echo "Could not lock $file." >&2; exit 2; fi
  holders=$(lsof -t -- "$file" 2>/dev/null | paste -sd, -)
  echo "Another run of this script is using $2, or a build or game it started is still running; wait for it to finish." >&2
  [ -z "$holders" ] || { echo "Processes holding $file:" >&2; ps -o pid=,command= -p "$holders" | LC_ALL=C cut -c1-200 >&2; }
  exit 2
}
# A folder given twice is locked once: a second lock on the same file would find this script's own and stop it.
locked=" "
fd=7
for dir in "$MODS_REAL" "$LOG_REAL" "$WORK_REAL"; do
  id=$(folder_id "$dir") || exit 1
  case "$locked" in *" $id "*) continue ;; esac
  take_lock "$fd" "$dir"
  locked="$locked$id "
  fd=$((fd + 1))
done
trap 'exit 130' INT TERM
# pgrep exits with 1 when nothing matches, and with 2 or 3 when it couldn't look.
pgrep -x RimWorld >/dev/null
case $? in
  0) echo "RimWorld is running; close it first." >&2; exit 2 ;;
  1) ;;
  *) echo "Could not check whether RimWorld is running (pgrep failed)." >&2; exit 2 ;;
esac
# The game runs with the save-data folder in the work folder, where each scenario writes its options and mod list, and
# the game its own files: only one with the tests' mark, or one in the default work folder, which an earlier version
# made without the mark. Any other may be a player's, so the run stops before it changes anything.
if { [ -e "$SAVEDATA" ] || [ -L "$SAVEDATA" ]; } && [ ! -f "$SAVEDATA_MARK" ] && [ "$WORK" != "$DEFAULT_WORK" ]; then
  echo "$SAVEDATA isn't a save-data folder these tests made: it doesn't have their mark. The tests would overwrite the game's options and mod list in it, so nothing was changed. If an earlier run of these tests made it, before they marked their save-data folder, delete it; otherwise set SRL_TEST_DIR to a folder of the tests' own." >&2
  exit 2
fi

GAME_PID=""

# Whether $2 is an exact copy of $1: the same symbolic link, or a folder (not a link) with the same files.
same_copy() {
  if [ -L "$1" ]; then
    [ -L "$2" ] && [ "$(readlink "$1")" = "$(readlink "$2")" ]
  else
    [ -d "$2" ] && [ ! -L "$2" ] && diff -rq "$1" "$2" >/dev/null
  fi
}

# A backup made by this version of this script records what it holds (see record_contents); one made by an earlier
# version doesn't, and has neither of these files.
current_format() { [ -e "$BACKUP/contents" ] || [ -e "$BACKUP/checksums" ]; }

# Whether the backup folder is one this script made, which it may delete: a folder (not a link) with the mark this
# script writes into it as soon as it makes it, or, from the version before the mark, one with a complete record of
# the folders it came from and what it holds (see record_contents), as every backup of that version had from the
# moment anything was changed.
own_backup() {
  [ -d "$BACKUP" ] && [ ! -L "$BACKUP" ] || return 1
  [ -f "$BACKUP_MARK" ] && return 0
  [ -f "$BACKUP/destinations" ] && [ -f "$BACKUP/contents" ] && [ -f "$BACKUP/checksums" ] \
    && LC_ALL=C grep -q '^Mods folder: /' "$BACKUP/destinations" && recorded_item "$SRL_FOLDER" >/dev/null
}

# Deletes the backup folder, its mark last, so that a backup only partly deleted keeps it and the next run can delete
# the rest. Fails if anything is left.
delete_backup() {
  if [ -d "$BACKUP" ] && [ ! -L "$BACKUP" ]; then
    find "$BACKUP" -mindepth 1 -maxdepth 1 ! -name "${BACKUP_MARK##*/}" -exec rm -rf {} + || return 1
  fi
  rm -rf "${BACKUP:?}"
  [ ! -e "$BACKUP" ] && [ ! -L "$BACKUP" ]
}

# What the backup holds for $1 (Player.log, Player-prev.log or the mod's folder): "file", "folder", "link -> <where
# it points>", "none", or "other".
item_state() {
  if [ -L "$BACKUP/$1" ]; then echo "link -> $(readlink "$BACKUP/$1")"
  elif [ -d "$BACKUP/$1" ]; then echo folder
  elif [ -f "$BACKUP/$1" ]; then echo file
  elif [ -e "$BACKUP/$1" ]; then echo other
  else echo none; fi
}

# The files in the backup's copies (not following a symbolic link), sorted, one per line; fails if they can't be listed.
backup_files() {
  local f list items=()
  for f in Player.log Player-prev.log "$SRL_FOLDER"; do
    if [ -e "$BACKUP/$f" ] && [ ! -L "$BACKUP/$f" ]; then items+=("$f"); fi
  done
  [ ${#items[@]} -gt 0 ] || return 0
  list=$(cd "$BACKUP" && find "${items[@]}" -type f) || return 1
  [ -z "$list" ] || printf '%s\n' "$list" | LC_ALL=C sort
}

# The value the backup's record gives for $1, which must have exactly one line there.
recorded_item() {
  local line value="" n=0
  while IFS= read -r line; do
    case "$line" in "$1: "*) value=${line#"$1: "}; n=$((n + 1)) ;; esac
  done <"$BACKUP/contents"
  [ "$n" -eq 1 ] && printf '%s\n' "$value"
}

# The SHA-256 of file $1.
file_sum() {
  local sum
  sum=$(shasum -a 256 "$1") || return 1
  printf '%s\n' "${sum%% *}"
}

# The SHA-256 of a listing of every folder, file and symbolic link in the backup's copy of the mod, with where each
# link points (links aren't followed), or "none" when the copy is missing or is itself a link (its own line says where
# it points). mtree -n prints no comments, so the listing has no date, user or machine name in it.
tree_sum() (
  set -o pipefail
  cd "$BACKUP" || exit 1
  if [ -d "$SRL_FOLDER" ] && [ ! -L "$SRL_FOLDER" ]; then
    LC_ALL=C /usr/sbin/mtree -c -n -P -k type,link -p "$SRL_FOLDER" | shasum -a 256 | cut -d' ' -f1
  else
    echo none
  fi
)

# Records what the backup holds, once it is complete: a checksum of every file in its copies, then, in "contents", one
# line for each of the three things it may hold, saying what it has for it ("none" when the player had none), and the
# checksums of the checksums, of the record of the folders it came from, and of what is in its copy of the mod.
# restore() checks all of it before it changes anything, so that a copy lost or changed since, or a record damaged
# since, isn't taken for the player having had none. The record is complete once "contents" is there.
record_contents() {
  local f files sums checksums destinations tree
  files=$(backup_files) || return 1
  if [ -n "$files" ]; then
    sums=$(cd "$BACKUP" && printf '%s\n' "$files" | tr '\n' '\0' | xargs -0 shasum -a 256) || return 1
    printf '%s\n' "$sums" | LC_ALL=C sort >"$BACKUP/checksums" || return 1
  else
    : >"$BACKUP/checksums" || return 1
  fi
  checksums=$(file_sum "$BACKUP/checksums") || return 1
  destinations=$(file_sum "$BACKUP/destinations") || return 1
  tree=$(tree_sum) || return 1
  {
    for f in Player.log Player-prev.log "$SRL_FOLDER"; do echo "$f: $(item_state "$f")"; done
    echo "checksums: $checksums"
    echo "destinations: $destinations"
    echo "tree: $tree"
  } >"$BACKUP/contents.tmp" && mv "$BACKUP/contents.tmp" "$BACKUP/contents"
}

# Whether the backup's record gives $2 for $1, which must have exactly one line there. Prints $3 if it gives
# something else.
record_says() {
  local want
  if ! want=$(recorded_item "$1"); then echo "  its record doesn't have exactly one \"$1\" line" >&2; return 1; fi
  [ "$want" = "$2" ] || { echo "  $3" >&2; return 1; }
}

# Whether the backup still holds what its record says: one line for each thing it may hold, each matching what is
# there; its checksums, its record of the folders it came from and what is in its copy of the mod as recorded; and
# checksums for exactly the files in its copies, all of them right. Prints what doesn't match.
backup_intact() {
  local f want now n files names ok=yes
  if [ ! -f "$BACKUP/contents" ] || [ ! -f "$BACKUP/checksums" ]; then
    echo "  its record of what it holds is missing" >&2
    return 1
  fi
  n=$(wc -l <"$BACKUP/contents" | tr -d ' ')
  [ "$n" = 6 ] || { echo "  its record of what it holds has $n lines, not 6" >&2; ok=""; }
  for f in Player.log Player-prev.log "$SRL_FOLDER"; do
    if ! want=$(recorded_item "$f"); then echo "  its record doesn't say once what it holds for $f" >&2; ok=""; continue; fi
    now=$(item_state "$f")
    [ "$now" = "$want" ] || { echo "  $f: the record says $want, but the backup has $now" >&2; ok=""; }
  done
  record_says checksums "$(file_sum "$BACKUP/checksums" 2>/dev/null)" "its checksums have changed" || ok=""
  record_says destinations "$(file_sum "$BACKUP/destinations" 2>/dev/null)" "its record of the folders it came from has changed" || ok=""
  record_says tree "$(tree_sum 2>/dev/null)" "the folders, files or links in its copy of $SRL_FOLDER have changed" || ok=""
  names=$(sed 's/^[0-9a-f]\{64\} [ *]//' "$BACKUP/checksums" | LC_ALL=C sort)
  if ! files=$(backup_files); then
    echo "  its files can't be listed" >&2; ok=""
  elif [ "$names" != "$files" ]; then
    echo "  its files aren't the ones its checksums cover" >&2; ok=""
  fi
  if [ -s "$BACKUP/checksums" ] && ! (cd "$BACKUP" && shasum -a 256 -c checksums >/dev/null 2>&1); then
    (cd "$BACKUP" && shasum -a 256 -c checksums 2>&1) | LC_ALL=C grep -v -e ': OK$' -e '^shasum: ' | sed 's/^/  /' >&2
    ok=""
  fi
  [ -n "$ok" ]
}

# Whether the backup holds a copy of $1 (Player.log, Player-prev.log or the mod's folder): as its record says, once
# backup_intact has checked it, or, for a backup from an earlier version of this script, which kept no record, whether
# it is there.
had() {
  local state
  if current_format; then
    state=$(recorded_item "$1") && [ "$state" != none ]
    return
  fi
  [ -e "$BACKUP/$1" ] || [ -L "$BACKUP/$1" ]
}

# Puts the Mods folder and the logs back as they were before the run. Also runs at the start, when an earlier run was
# interrupted before it could do this itself. If anything can't be put back, it keeps the backup, for the next run to
# try again, and returns 1. Once everything is back, it records that in the backup, so that a run that couldn't finish
# cleaning up isn't followed by one that puts the backup back again, over whatever the player has changed since.
restore() {
  local f failed="" done="Restored the Mods folder and the game's logs."
  if [ -n "$GAME_PID" ] && kill -0 "$GAME_PID" 2>/dev/null; then
    kill "$GAME_PID"; sleep 3; kill -9 "$GAME_PID" 2>/dev/null
  fi
  [ -e "$BACKUP/pending" ] || return 0
  if [ -e "$BACKUP/restored" ]; then
    done="Finished cleaning up after the earlier run."
  else
    if current_format && ! backup_intact; then
      echo "The backup in $BACKUP isn't as it was made, so nothing was put back, and Mods may still hold this script's test copies. Put back by hand what the backup still has, then delete it, $MODS_REAL/$MARK and $LOG_REAL/$MARK." >&2
      return 1
    fi
    for f in $TEST_FOLDERS; do rm -rf "${MODS_DIR:?}/${f:?}" || failed=yes; done
    # The test copy, or the player's own if the run stopped before removing it (the backup has it). A symbolic link is
    # removed, not the folder it points to.
    rm -rf "${MODS_DIR:?}/${SRL_FOLDER:?}"
    if [ -e "$MODS_DIR/$SRL_FOLDER" ] || [ -L "$MODS_DIR/$SRL_FOLDER" ]; then
      echo "Could not remove the test copy in Mods/$SRL_FOLDER." >&2
      failed=yes
    elif had "$SRL_FOLDER"; then
      if ! cp -RPp "$BACKUP/$SRL_FOLDER" "$MODS_DIR/" || ! same_copy "$BACKUP/$SRL_FOLDER" "$MODS_DIR/$SRL_FOLDER"; then
        echo "Could not restore Mods/$SRL_FOLDER." >&2
        failed=yes
      fi
    fi
    for f in Player.log Player-prev.log; do
      if had "$f"; then
        cp -p "$BACKUP/$f" "$LOG_DIR/" || { echo "Could not restore the game's $f." >&2; failed=yes; }
      else
        rm -f "${LOG_DIR:?}/${f:?}" || failed=yes
      fi
    done
    if [ -n "$failed" ]; then
      echo "Your copies are still in $BACKUP; the next run tries again to put them back." >&2
      return 1
    fi
    if ! touch "$BACKUP/restored"; then
      echo "Everything is back, but that couldn't be recorded in $BACKUP. Delete it, $MODS_REAL/$MARK and $LOG_REAL/$MARK by hand, or the next run puts the backup back again." >&2
      return 1
    fi
  fi
  # Only a backup this script made is deleted, or one from an older version still, which has no record and is put back
  # only on the player's word that it is this script's (SRL_TEST_RESTORE_OLD_BACKUP=1).
  if current_format && ! own_backup; then
    echo "Everything is back, but the backup in $BACKUP no longer has this script's mark, so it wasn't deleted. Delete it, $MODS_REAL/$MARK and $LOG_REAL/$MARK by hand." >&2
    return 1
  fi
  # Then the markers go, and then the backup, its pending file first, so that a backup only partly deleted is never put
  # back again. A marker left behind would send other runs to a backup that no longer exists.
  rm -f "${MODS_REAL:?}/${MARK:?}" "${LOG_REAL:?}/${MARK:?}"
  for f in "$MODS_REAL/$MARK" "$LOG_REAL/$MARK"; do
    [ ! -e "$f" ] || { echo "Could not remove the marker $f." >&2; failed=yes; }
  done
  [ -n "$failed" ] || rm -f "${BACKUP:?}/pending"
  if [ -n "$failed" ] || [ -e "$BACKUP/pending" ]; then
    echo "Everything is back; the next run tries again to clean up, and changes nothing else." >&2
    return 1
  fi
  if ! delete_backup; then
    echo "Everything is back, but the old backup in $BACKUP could not be deleted completely. It is no longer used, so delete it by hand, or the next run tries again." >&2
    return 1
  fi
  echo "$done"
}

# On exit, once the backups are made: puts everything back, and fails the run if it couldn't.
# shellcheck disable=SC2329 # run by trap
on_exit() {
  local status=$?
  restore || status=1
  exit "$status"
}

# While a backup is pending, a marker in the Mods folder and in the logs folder names the work folder that holds it, so
# that a run with another work folder doesn't back up the test copy and logs left there as the player's own. The
# markers are written once the backup is complete and recorded, just before its pending file, so a marker that names
# this run's work folder means its backup is pending, even if that file is gone.
pending=""
[ -e "$BACKUP/pending" ] && pending=yes
marked=""
for dir in "$MODS_REAL" "$LOG_REAL"; do
  [ -f "$dir/$MARK" ] || continue
  other=$(cat "$dir/$MARK")
  if same_folder "$other" "$WORK_REAL"; then marked=yes; continue; fi
  echo "An earlier run with the work folder $other was interrupted, and its backup of $dir is still pending. Nothing was changed." >&2
  if [ -e "$other/backup/pending" ]; then
    echo "Run this script with SRL_TEST_DIR set to that folder first, so it can put the backup back." >&2
  else
    echo "That backup is gone, so Mods/$SRL_FOLDER and the game's logs may still be that run's: check them, then delete $dir/$MARK." >&2
  fi
  exit 2
done
if [ -n "$marked" ] && [ -z "$pending" ]; then
  if ! current_format; then
    echo "A marker names this run's work folder, but its backup in $BACKUP is gone or incomplete, so Mods/$SRL_FOLDER and the game's logs may still be an earlier run's. Nothing was changed. Check them, then delete $MODS_REAL/$MARK and $LOG_REAL/$MARK." >&2
    exit 2
  fi
  echo "The backup in $BACKUP has lost its pending record, but the markers still point to it."
  touch "$BACKUP/pending" || exit 1
  pending=yes
fi

# The folders a backup belongs to: by path, by device and inode, and by the volume's UUID. It is put back only there.
destinations() {
  local d
  printf 'Mods folder: %s\nlogs folder: %s\n' "$MODS_REAL" "$LOG_REAL"
  printf 'Mods id: %s\nlogs id: %s\n' "$(folder_id "$MODS_REAL")" "$(folder_id "$LOG_REAL")"
  d=$(volume_uuid "$MODS_REAL"); [ -z "$d" ] || printf 'Mods volume: %s\n' "$d"
  d=$(volume_uuid "$LOG_REAL"); [ -z "$d" ] || printf 'logs volume: %s\n' "$d"
}
recorded() { sed -n "s/^$1 $2: //p" "$BACKUP/destinations"; }
# Whether the backup's record of its $1 folder ("Mods" or "logs") fits folder $2 as it is now: the same inode on the
# same volume, whatever its device number, which can change when the volume is mounted again. A folder put in place of
# the old one has another inode; one on another volume mounted at the same path may have the same inode, and even the
# same device number, but not the same volume UUID. Without the UUIDs: the same device and inode. A record without the inode, from an earlier version
# of this script: the same path, or the same device and inode now.
fits_record() {
  local id vol now volnow
  id=$(recorded "$1" id)
  if [ -z "$id" ]; then same_folder "$(recorded "$1" folder)" "$2"; return; fi
  now=$(folder_id "$2") || return 1
  [ "${id#*:}" = "${now#*:}" ] || return 1
  vol=$(recorded "$1" volume)
  volnow=$(volume_uuid "$2")
  if [ -n "$vol" ] && [ -n "$volnow" ]; then [ "$vol" = "$volnow" ]; return; fi
  [ "${id%%:*}" = "${now%%:*}" ]
}
if [ -n "$pending" ]; then
  if current_format; then
    # Without its record of where it came from it can't be checked against these folders, and without its record of
    # what it holds a copy lost since would be taken for the player having had none.
    missing=""
    for f in destinations contents checksums; do [ -f "$BACKUP/$f" ] || missing="$missing $f"; done
    if [ -n "$missing" ]; then
      echo "An earlier run with the work folder $WORK was interrupted, but its backup in $BACKUP has lost part of its record (missing:$missing), so it can't be checked. Nothing was changed." >&2
      echo "Your copy of Mods/$SRL_FOLDER (if you had one) and your logs are in $BACKUP; put them back by hand where they came from if you want them, then delete $BACKUP and the $MARK files in those Mods and logs folders." >&2
      exit 2
    fi
    # Checked before its record of the folders is used. One already put back has nothing left to put back.
    if [ ! -e "$BACKUP/restored" ] && ! backup_intact; then
      echo "An earlier run with the work folder $WORK was interrupted, but its backup in $BACKUP isn't as it was made, so it can't be checked against these folders or put back. Nothing was changed." >&2
      echo "Mods may still hold this script's test copies. Put back by hand what the backup still has, where it came from, then delete it and the $MARK files in those Mods and logs folders." >&2
      exit 1
    fi
  else
    # Made by an earlier version of this script, which didn't record what a backup holds (nor, before that, where it
    # came from, and took no lock): it is put back only when the player says it came from these folders, and not while
    # a build that may be that run's is still deploying.
    case "${SRL_TEST_RESTORE_OLD_BACKUP:-}" in
      1) ;;
      "")
        echo "An earlier run of an older version of this script, with the work folder $WORK, was interrupted, and its backup doesn't record what it holds or which Mods and logs folders it came from. Nothing was changed." >&2
        echo "Make sure that run, and any build or game it started, has ended. If the backup came from $MODS_REAL and $LOG_REAL, run this script again with SRL_TEST_RESTORE_OLD_BACKUP=1 to put it back there; if it came from other folders, set RIMWORLD_DIR and LOG_DIR to those too. To drop it instead, delete $BACKUP. If it isn't this script's backup at all, set SRL_TEST_DIR to a folder of the tests' own instead." >&2
        exit 2 ;;
      *)
        echo "SRL_TEST_RESTORE_OLD_BACKUP is \"$SRL_TEST_RESTORE_OLD_BACKUP\"; set it to 1 to put the backup in $BACKUP back. Nothing was changed." >&2
        exit 2 ;;
    esac
    builds=$(pgrep -f 'DeployToRimWorld=true')
    case $? in
      0)
        echo "A build that deploys this mod is still running, perhaps from the run that left the backup in $BACKUP; wait for it to end. Nothing was changed." >&2
        ps -o pid=,command= -p "$(printf '%s\n' "$builds" | paste -sd, -)" | LC_ALL=C cut -c1-200 >&2
        exit 2 ;;
      1) ;;
      *)
        echo "Could not check for a build that deploys this mod (pgrep failed), so the backup in $BACKUP wasn't put back. Nothing was changed." >&2
        exit 2 ;;
    esac
  fi
  if [ -f "$BACKUP/destinations" ] && { ! fits_record Mods "$MODS_REAL" || ! fits_record logs "$LOG_REAL"; }; then
    if [ "$(recorded Mods folder)" = "$MODS_REAL" ] && [ "$(recorded logs folder)" = "$LOG_REAL" ]; then
      echo "An earlier run with the work folder $WORK was interrupted, but its backup's Mods or logs folder has been replaced since: the folder at that path isn't the one the backup came from. Nothing was changed." >&2
      echo "Your copy of Mods/$SRL_FOLDER (if you had one) and your logs are in $BACKUP; put them back by hand if you want them, then delete $BACKUP." >&2
    else
      echo "An earlier run with the work folder $WORK was interrupted, and its backup belongs to other folders:" >&2
      sed -n 's/^\([A-Za-z]* folder: \)/  \1/p' "$BACKUP/destinations" >&2
      echo "Nothing was changed. Run this script with RIMWORLD_DIR (the folder that holds that Mods folder) and LOG_DIR set to those first, so it can put them back; if they no longer exist, delete $BACKUP." >&2
    fi
    exit 2
  fi
  if [ -e "$BACKUP/restored" ]; then
    echo "An earlier run put everything back but couldn't finish cleaning up; finishing now, without changing anything else."
  else
    echo "An earlier run was interrupted; restoring first."
  fi
  restore || exit 1
fi
for f in $TEST_FOLDERS; do
  [ -e "$MODS_DIR/$f" ] && { echo "Mods/$f already exists; remove it first (it isn't from an interrupted run of this script)." >&2; exit 2; }
done

# Backups: the game's logs, and this mod's copy in Mods if there is one, a folder or a symbolic link, copied as it is.
# Only once they are complete and recorded does restore() have anything to do. Then that copy is removed, and the build
# deploys into a fresh folder: deploying into the player's copy would change the folder that a symbolic link points to.
# A backup folder left from an earlier run with nothing pending goes first, but only one this script made (see
# own_backup): an SRL_TEST_DIR that names a folder already in use may hold a backup folder of its own. With nothing
# pending, this run hasn't changed the Mods folder or the logs yet; a pending backup was put back and deleted above.
if [ -e "$BACKUP" ] || [ -L "$BACKUP" ]; then
  if ! own_backup; then
    echo "$BACKUP isn't a backup this script made: it has neither the mark this script writes into its backups nor a backup's complete record. Nothing was changed. If an earlier run of this script left it, nothing in it still needs putting back, so delete it by hand; otherwise set SRL_TEST_DIR to a folder of the tests' own." >&2
    exit 2
  fi
  delete_backup || { echo "Could not delete the old backup in $BACKUP; delete it by hand. Nothing was changed." >&2; exit 1; }
fi
# The marks go in first, before anything else does, so that a backup or save-data folder only partly made has its mark.
mkdir "$BACKUP" && touch "$BACKUP_MARK" || exit 1
mkdir -p "$SAVEDATA" && touch "$SAVEDATA_MARK" && mkdir -p "$SAVEDATA/Config" "$RESULTS" || exit 1
destinations >"$BACKUP/destinations" || exit 1
for f in Player.log Player-prev.log; do
  if [ -f "$LOG_DIR/$f" ]; then cp -p "$LOG_DIR/$f" "$BACKUP/" || exit 1; fi
done
if [ -e "$MODS_DIR/$SRL_FOLDER" ] || [ -L "$MODS_DIR/$SRL_FOLDER" ]; then
  if ! cp -RPp "$MODS_DIR/$SRL_FOLDER" "$BACKUP/" || ! same_copy "$MODS_DIR/$SRL_FOLDER" "$BACKUP/$SRL_FOLDER"; then
    echo "Could not back up Mods/$SRL_FOLDER; nothing was changed." >&2
    exit 1
  fi
fi
record_contents || { echo "Could not record what the backup in $BACKUP holds; nothing was changed." >&2; exit 1; }
backup_intact || { echo "The backup in $BACKUP doesn't match its own record right after it was made; nothing was changed." >&2; exit 1; }
for dir in "$MODS_REAL" "$LOG_REAL"; do printf '%s\n' "$WORK_REAL" >"$dir/$MARK" || exit 1; done
touch "$BACKUP/pending" || exit 1
trap on_exit EXIT
rm -rf "${MODS_DIR:?}/$SRL_FOLDER"
if [ -e "$MODS_DIR/$SRL_FOLDER" ] || [ -L "$MODS_DIR/$SRL_FOLDER" ]; then
  echo "Could not remove Mods/$SRL_FOLDER before deploying a fresh copy." >&2
  exit 1
fi

# The mod, deployed as usual; the harness and the test mods next to it.
echo "Building the mod and the harness..."
build_log="$WORK/build.log"
# Without build servers, which would outlive the build and hold this script's locks after it ends. Against the DLLs of
# the game and the Harmony copy the scenarios run, not the projects' defaults, which are the Steam install's.
if ! dotnet build "$REPO/Source/rimworld-same-room-lovin" -c Release --disable-build-servers -p:DeployToRimWorld=true -p:RimWorldModsDir="$MODS_DIR" \
    -p:RimWorldManagedDir="$MANAGED_DIR/" -p:HarmonyAssembly="$HARMONY_DLL" >"$build_log" 2>&1 \
  || ! dotnet build "$HERE/Harness/SRLTestHarness.csproj" -c Release --disable-build-servers \
    -p:RimWorldManagedDir="$MANAGED_DIR/" -p:HarmonyDll="$HARMONY_DLL" >>"$build_log" 2>&1; then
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
cp -R "$HERE/TestMods/SRLWideBed" "$MODS_DIR/SRLTest_WideBed"

# A throwaway save-data folder: not full screen, muted, never paused, so the game runs on its own, in the given
# language. 1280 x 800, the size of the window with --window and of what the game draws offscreen, screenshots
# included. A UI scale of 1 that ignores the display's own scaling, so the UI is 1280 x 800 units on any display and
# the settings window (900 x 700) fits it whole: otherwise a Retina display scales the UI by 1.5, which cuts the window
# off on every side. No learning helper, which covered the window's top right.
write_prefs() {
  cat >"$SAVEDATA/Config/Prefs.xml" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<PrefsData>
  <volumeMaster>0</volumeMaster>
  <screenWidth>1280</screenWidth>
  <screenHeight>800</screenHeight>
  <uiScale>1</uiScale>
  <ignoreSystemScaling>True</ignoreSystemScaling>
  <adaptiveTrainingEnabled>False</adaptiveTrainingEnabled>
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

# The game's log is a series of records, each starting with a line like "2026-12-08 02:35:31.059  ERROR [Verse] ...",
# followed by any further lines (an exception, a stack trace) until the next. A passing run logs no error record
# (ERROR, FATAL or CRITICAL) but those its scenario expects: the scenarios' deliberate failures are logged as warnings.

# Searches the game's log as bytes: with a NUL byte in it, grep would take it for a binary file and print "Binary file
# ... matches" instead of the lines, and text that isn't valid UTF-8 can keep a pattern from matching.
log_grep() { LC_ALL=C grep -a "$@"; }

# Whether the DLC $1 is active in this run: installed and not left out with --without-dlc.
dlc_active() {
  case " $without " in *" $1 "*) return 1 ;; esac
  [ -d "$RIMWORLD_DIR/Data/$1" ]
}

# Error records a scenario expects, one per line, each as an extended regular expression for its first line without the
# time and level (nothing for none). Each must be logged exactly once, before the scenario's RESULT line. Loading a
# save without this mod, the game can't make its empty world component and logs two errors about it. Without Ideology,
# Polyamory Beds' own patch for its slab beds fails at startup: the game doesn't read MayRequire on a patch operation,
# so the patch runs, and its first step finds no slab double bed.
expected_errors() {
  case "$1" in
    removal-load | removal-prep-load)
      echo "^Could not find class SameRoomLovin\.SRL_WorldComp "
      echo "^SaveableFromNode exception: System\.ArgumentException: Can't load abstract class RimWorld\.Planet\.WorldComponent" ;;
    polyamory | allmods)
      dlc_active Ideology || echo '^\[Polyamory Beds \(Vanilla Edition\)\] Patch operation Verse\.PatchOperationSequence\(count=4, lastFailedOperation=Verse\.PatchOperationAttributeSet\(/Defs/ThingDef \[defName="SlabDoubleBed"\]\)\(Name\)\) failed$' ;;
  esac
}

# The first line, without the time and level, of the game's error as it clears a lovin' job that reservations'
# lovin'-finished callback ended inside the game's cleanup of it (by drafting a pawn whose outcome was still being
# given): clearing the job returns its toils to the game's pool while their finish actions run, and Toil.Cleanup throws.
CLEANUP_HEADER='^Exception in (JobDriver fixed tick|CheckCurrentToilEndOrFail) for pawn .+ driver=JobDriver_Lovin_(Group_Primary|Group_Secondary|Standard) \(toilIndex=3\)( driver\.job=\(.*\))?$'

# Lists the error records in the game's log $2 for scenario $1, one per line: a class, a tab and the record's text as
# shown (its first line without the time and level, or, when that is empty, its first nonempty line). The class is
# "cleanup" for a record that is, in full, the error CLEANUP_HEADER describes (that first line, then a
# NullReferenceException whose first stack frame is Toil.Cleanup) logged before the scenario's RESULT line, in
# reservations only; "expected" for the first record before that line whose first line matches one of expected_errors'
# patterns; "other" for any other, a second match included. Then "missing", a tab and the pattern, for each pattern no
# record matched. Reservations logs how many cleanup errors it accepted, each for a pawn its stage ended that way, and
# the run passes only if that many records are "cleanup". The log is read as bytes, so no text stops it; awk's status
# is returned.
error_records() {
  local cleanup=""
  if [ "$1" = reservations ]; then cleanup=$CLEANUP_HEADER; fi
  CLEANUP="$cleanup" EXPECTED="$(expected_errors "$1")" LC_ALL=C awk '
    BEGIN { patterns = ENVIRON["EXPECTED"] == "" ? 0 : split(ENVIRON["EXPECTED"], pattern, "\n") }
    function flush(  first, shown, class, i) {
      if (header ~ /^[0-9-]+ [0-9:.]+ +(ERROR|FATAL|CRITICAL) \[/) {
        first = header
        sub(/^[0-9-]+ [0-9:.]+ +[A-Z]+ \[[^ ]*\]/, "", first)
        sub(/^ /, "", first)
        shown = first != "" ? first : nonempty != "" ? nonempty : "(an error record with no text)"
        class = "other"
        if (ENVIRON["CLEANUP"] != "" && !after && first ~ ENVIRON["CLEANUP"] && second ~ /^System\.NullReferenceException: / && frame ~ /^at Verse\.AI\.Toil\.Cleanup[ (]/) class = "cleanup"
        else if (!after && first != "") {
          for (i = 1; i <= patterns; i++) if (!seen[i] && first ~ pattern[i]) { seen[i] = 1; class = "expected"; break }
        }
        print class "\t" shown
      }
      header = ""
    }
    /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9:.]+ +[A-Z]+ \[/ {
      flush()
      header = $0; lines = 0; second = ""; frame = ""; nonempty = ""
      if (index($0, "[SRLTEST] RESULT ") > 0) after = 1
      next
    }
    header != "" {
      lines++
      if (lines == 1) second = $0
      line = $0
      sub(/^[ \t]+/, "", line)
      if (nonempty == "" && line != "") nonempty = line
      if (frame == "" && line ~ /^at /) frame = line
    }
    END {
      flush()
      for (i = 1; i <= patterns; i++) if (!seen[i]) print "missing\t" pattern[i]
    }
  ' "$2"
}

# Checks the error records in the game's log $2 for scenario $1. Prints up to five unexpected records as shown, and the
# expected ones missing, and sets error_summary to the problems found, joined by "; ", or to nothing. Records are
# counted by their class, whatever their text.
check_error_records() {
  local records others missing cleanup accepted
  error_summary=""
  if ! records=$(error_records "$1" "$2"); then
    error_summary="the log could not be read to the end, so its error records weren't checked"
    return
  fi
  others=$(printf '%s\n' "$records" | awk -F '\t' '$1 == "other"' | wc -l | tr -d ' ')
  if [ "$others" -gt 0 ]; then
    error_summary="$others error record(s) in the log"
    printf '%s\n' "$records" | LC_ALL=C awk -F '\t' '$1 == "other" { sub(/^[^\t]*\t/, ""); print "  log: " $0 }' | head -n 5 | LC_ALL=C cut -c1-300
  fi
  missing=$(printf '%s\n' "$records" | awk -F '\t' '$1 == "missing"' | wc -l | tr -d ' ')
  if [ "$missing" -gt 0 ]; then
    error_summary="${error_summary:+$error_summary; }$missing expected error record(s) not logged before the result"
    printf '%s\n' "$records" | LC_ALL=C awk -F '\t' '$1 == "missing" { sub(/^[^\t]*\t/, ""); print "  expected: " $0 }'
  fi
  cleanup=$(printf '%s\n' "$records" | awk -F '\t' '$1 == "cleanup"' | wc -l | tr -d ' ')
  accepted=$(log_grep -m1 -oE '\[SRLTEST\] expected error records: [0-9]+' "$2" | grep -oE '[0-9]+$')
  if [ "$cleanup" -ne "${accepted:-0}" ]; then
    error_summary="${error_summary:+$error_summary; }$cleanup record(s) of the game's error as it clears a lovin' job ended inside its cleanup, but the scenario accepted ${accepted:-0}"
  fi
}

# Starts the game for one scenario and waits for its result. Prints the checks. Returns 0 only when this launch wrote
# the log, the game quit by itself with status 0, the scenario logged RESULT PASS and the log has no error records;
# 3 when the harness skipped the scenario (RESULT SKIP, for a missing DLC), with the reason in $skip_reason; else 1.
run_scenario() {
  local scenario=$1 harness diag lang mods start run_id outcome status killed="" problems=""
  local result="$RESULTS/player-$scenario.log" mod_arg=() window_arg=() game_env=() shown=$display
  read -r harness diag lang _ mods <<<"$(plan "$scenario")"
  if [ "$display" = headless ]; then
    # A headless game never runs the UI's drawing code (OnGUI) and doesn't draw pawns. The settings and removal-prep
    # scenarios draw the settings page, and the yayo scenario reads what Yayo's Animation works out as pawns are drawn.
    case "$harness" in
      settings) echo "  offscreen: it draws the settings page"; shown=offscreen ;;
      removal-prep) echo "  offscreen: it draws the settings page as at the title screen"; shown=offscreen ;;
      yayo) echo "  offscreen: it checks pawns as they are drawn"; shown=offscreen ;;
    esac
  fi
  # The game's engine (Waylith) reads WAYLITH_BACKEND, which overrides the window system the game asks for, -Headless
  # included. Offscreen, it draws as usual into the engine's offscreen surface, with no window: the game never comes to
  # the front, so nothing typed or clicked during a run reaches it. -u keeps a WAYLITH_BACKEND set in the caller's shell
  # from overriding --window or --headless. WAYLITH_FATAL_ERROR_DIALOG=0: an engine error that ends the game goes to
  # stderr instead of waiting in a dialog, which would come to the front.
  game_env=(-u WAYLITH_BACKEND WAYLITH_FATAL_ERROR_DIALOG=0)
  case "$shown" in
    offscreen) game_env+=(WAYLITH_BACKEND=offscreen) ;;
    headless) window_arg=(-Headless) ;;
  esac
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
  # -NoCrashDialog: a crash ends the game instead of waiting for someone to close a dialog. env replaces itself with the
  # game, so $! is the game's own process.
  env "${game_env[@]}" "$GAME" -quicktest -NoCrashDialog ${window_arg[@]+"${window_arg[@]}"} -savedatafolder="$SAVEDATA" ${mod_arg[@]+"${mod_arg[@]}"} \
    -srltest="$harness" -srltestrun="$run_id" -srltestmods="$mods" >"$RESULTS/stdout-$scenario.txt" 2>&1 &
  GAME_PID=$!
  outcome="timed out"
  while [ $(($(date +%s) - start)) -lt "$TIMEOUT" ]; do
    if ! kill -0 "$GAME_PID" 2>/dev/null; then outcome="game exited"; break; fi
    if log_grep -qF -- "-srltestrun=$run_id" "$LOG" 2>/dev/null && log_grep -q "\[SRLTEST\] RESULT .*scenario=$harness" "$LOG"; then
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
  if ! log_grep -qF -- "-srltestrun=$run_id" "$LOG" 2>/dev/null; then
    problems="${problems:+$problems; }no log from this launch"
  elif ! cp "$LOG" "$result"; then
    problems="${problems:+$problems; }could not copy the log"
  else
    log_grep -E '\[SRLTEST\] (TEST|RESULT)' "$result" | LC_ALL=C sed -E 's/^.*\[SRLTEST\] /  /' | LC_ALL=C cut -c1-300
    skip_reason=$(log_grep -m1 "\[SRLTEST\] RESULT SKIP scenario=$harness : " "$result" | LC_ALL=C sed -E 's/^.*\[SRLTEST\] RESULT SKIP scenario=[^ ]+ : //')
    # A skipped scenario says so before it does anything, so what else is in the log doesn't count.
    if [ -n "$skip_reason" ] && [ -z "$problems" ]; then return 3; fi
    log_grep -q "\[SRLTEST\] RESULT PASS .*scenario=$harness" "$result" || problems="${problems:+$problems; }no RESULT PASS"
    # The prerequisite check fails a run whose mods didn't all load, whatever the scenario logs after it.
    ! log_grep -q "\[SRLTEST\] RESULT FAIL .*scenario=$harness" "$result" || problems="${problems:+$problems; }RESULT FAIL"
    check_error_records "$scenario" "$result"
    [ -z "$error_summary" ] || problems="${problems:+$problems; }$error_summary"
  fi
  [ -z "$problems" ] || { echo "  FAIL: $problems"; return 1; }
}

[ "$display" != offscreen ] || echo "The game draws offscreen, with no window; add --window to watch it."
summary=""
failed=0
# How many scenarios ran, passing or failing: a run where every one was skipped tested nothing, and fails.
ran=0
# " removal=PASS removal-prep=SKIPPED ": how each scenario that makes a save for a load scenario did in this run.
made=" "
for scenario in $scenarios; do
  echo "=== $scenario"
  case "$scenario" in
    removal | removal-prep)
      # A fresh save for the load scenario, never one left by an earlier run.
      rm -f "$SAVEDATA/Saves/srltest-$scenario.rws" "$SAVEDATA/srltest-$scenario.txt" ;;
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
    0) summary="$summary$scenario PASS\n"; result=PASS; ran=$((ran + 1)) ;;
    3)
      echo "  skipped by the harness: $skip_reason"
      summary="$summary$scenario SKIPPED: $skip_reason\n"; result=SKIPPED ;;
    *)
      summary="$summary$scenario FAIL\n"
      failed=1; result=FAIL; ran=$((ran + 1)) ;;
  esac
  made="$made$scenario=$result "
done

if [ "$ran" -eq 0 ]; then
  summary="${summary}FAIL: no scenario ran, so this run tested nothing\n"
  failed=1
fi
echo "=== summary (logs in $RESULTS)"
printf '%b' "$summary" | sed 's/^/  /'
exit $failed
