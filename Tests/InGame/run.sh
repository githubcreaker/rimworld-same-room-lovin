#!/bin/bash
# Runs Same Room Lovin's in-game tests in RimWorld 1.7 on macOS. It builds the mod and the test harness, installs them
# in the game's Mods folder with whatever else each scenario needs, starts the game once per scenario and reads the
# result from the game's log. Afterward it puts the Mods folder and the game's logs back as they were. With --package,
# it tests a release's download instead of a fresh build, as Tools/Release/release.py asks of a test runner.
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
# How long a launch may take to reach its scenario before it is stopped as one that never will.
START_TIMEOUT=${SRL_TEST_START_TIMEOUT:-120}
# The absolute path of file or folder $1, read from the current folder when relative, and tidied: Steam's records are
# found from the names of the game's and the Workshop's folders, and a Workshop item from its place in WORKSHOP_DIR. A
# folder that exists goes through cd and pwd, which drop ./, ../, repeated slashes and trailing slashes, as tab
# completion leaves, and keep any links in the path; cd doesn't read CDPATH for an absolute path. Anything else, such
# as a file or a missing folder, loses only its trailing slashes.
absolute() {
  local path=$1
  case "$path" in /*) ;; *) path="$PWD/$path" ;; esac
  (cd "$path" 2>/dev/null && pwd) && return
  while [ "$path" != / ] && [ "${path%/}" != "$path" ]; do path=${path%/}; done
  printf '%s\n' "$path"
}
# Absolute: the build reads a relative path from each project's own folder, and the game may not run in this one.
RIMWORLD_DIR=$(absolute "$RIMWORLD_DIR")
WORKSHOP_DIR=$(absolute "$WORKSHOP_DIR")
LOG_DIR=$(absolute "$LOG_DIR")
# The Harmony mod the scenarios install, the Workshop's by default.
HARMONY_DIR=$(absolute "${HARMONY_DIR:-"$WORKSHOP_DIR/2009463077"}")

# From 1.7.5031, the game keeps its Data folder, with Core and the DLCs, and the local Mods folder inside RimWorld.app,
# and reads no Mods folder next to it.
APP="$RIMWORLD_DIR/RimWorld.app"
DATA="$APP/Data"
# The game's executable, and the DLLs the mod and the harness are built against, which must be that game's.
MANAGED_DIR="$APP/Contents/MacOS"
GAME="$MANAGED_DIR/RimWorld"
# The Harmony mod's DLL the mod and the harness are built against: that of the copy the scenarios install.
HARMONY_DLL="$HARMONY_DIR/1.7/Assemblies/0Harmony.dll"
MODS_DIR="$APP/Mods"
LOG="$LOG_DIR/Player.log"
SRL=githubcreaker.SameRoomLovin
SRL_FOLDER=SameRoomLovin-Continued
# Where the game loads this mod's DLL from, in its copy in Mods.
SRL_DLL="1.7/Assemblies/SameRoomLovin.dll"
# The marker, in the Mods folder and the logs folder, of a backup still to be put back.
MARK=.srl-ingame-tests.pending
# Every folder this script adds to Mods/, and removes again afterward, but for the copies of --with-mod mods, which are
# SRLTest_Extra1, SRLTest_Extra2 and so on.
TEST_FOLDERS="SRLTest_Harness SRLTest_Harmony SRLTest_RotR SRLTest_Intimacy SRLTest_WBR SRLTest_VEF SRLTest_Highmate SRLTest_Charmweavers SRLTest_Yayo SRLTest_ThreeInABed SRLTest_WideBed SRLTest_PolyamoryBeds SRLTest_BreakTree SRLTest_TagTree SRLTest_Subtree SRLTest_WrapTree SRLTest_ApiOther SRLTest_German"
ALL_SCENARIOS="single group fixes departures scale chance settings german compat reservations ideology brokentree tagtree subtree wraptree api rotr intimacy wbr brokensetup reload reload-rotr reload-intimacy reload-wbr highmate highmate-approaches highmate-intimacy charmweavers yayo threeinabed widebed polyamory allmods removal removal-load removal-prep removal-prep-load"
# The official DLCs, by their folder in the game's Data folder; their package IDs are ludeon.rimworld.<name in lower case>.
DLCS="Royalty Ideology Biotech Anomaly Odyssey"

usage() {
  cat <<EOF
usage: Tests/InGame/run.sh [--dll FILE] [--without-dlc NAME ... | --config NAME ...] [--with-mod DIR ...]
                          [--work DIR] [--window | --headless] [--record-mods] [scenario ...]
       Tests/InGame/run.sh --package DIR --inventory FILE [--work DIR] [--config NAME ...] [--with-mod DIR ...]
                          [--window | --headless] [scenario ...]
       Tests/InGame/run.sh --check-mods [--with-mod DIR ...] [scenario ...]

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
  german           the settings scenario in German, with a test mod that translates one key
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
  --config NAME    run with exactly these DLCs: core (none), all, or one of $DLCS (that DLC
                   alone). Repeat for more than one: each runs every scenario. A configuration whose DLCs
                   aren't all installed isn't run, and fails the run. Not with --without-dlc.
  --with-mod DIR   also load the mod in folder DIR, such as a Workshop item, in every scenario, right before
                   this mod (before the harness where this mod isn't loaded). Repeat for more than one. It is
                   copied into Mods for the run. The scenarios that run without Harmony still do, so a mod
                   that needs it fails them. It can't be a mod the scenarios load themselves, or a part of the
                   game (a ludeon.* package ID), whose expansions the scenarios pick.
  --package DIR    test the mod in DIR, a release's download as Tools/Release/release.py extracts it, instead
                   of a fresh build: it is copied into Mods unchanged, and the run fails if a scenario is
                   skipped. Needs --inventory FILE, the inventory release.py wrote for it: the files in DIR,
                   and in the copy before each launch and after the last, must be exactly those it lists.
                   Not with --dll.
  --work DIR       the run's work folder, with its results, instead of SRL_TEST_DIR or the default,
                   $DEFAULT_WORK
  --window         show the game in a window, to watch a run. By default the game draws offscreen, with
                   no window (WAYLITH_BACKEND=offscreen): it runs and draws as usual, screenshots included,
                   but never comes to the front, and the keyboard and mouse never reach it.
  --headless       start the game with -Headless: no graphics device and no sound. It isn't faster:
                   loading takes most of each run either way. A headless game draws no UI and no pawns, so
                   settings and german, which check the settings page, removal-prep, which draws it as at
                   the title screen too, and yayo, which checks pawns as they are drawn, still draw,
                   offscreen. Not with --window.
  --check-mods     only list the game and the mods the scenarios load, against the versions last tested,
                   and change nothing: exits with 0 when each is as tested, else 1
  --record-mods    once the run has passed, record the game and the mods its launches loaded in
                   tested-mods.tsv, next to this script, as the versions last tested

Before anything else, the run lists the game and the mods its scenarios load, as installed now, against the
versions last tested, which tested-mods.tsv lists: Steam updates them whenever their makers publish a new
version. One that differs is a warning, named again in the summary, and the run goes on. The list is kept as
mods.tsv in the results folder.

Scenarios that need a Workshop mod you aren't subscribed to, or a DLC that isn't installed, are skipped, but a
run in which no scenario ran fails. A launch that hasn't reached its scenario within SRL_TEST_START_TIMEOUT
seconds ($START_TIMEOUT), or whose game didn't load a mod it was given, is stopped and fails; if the run's first
launch is, the run stops there with status 2. The game's logs from each run, and outcomes.tsv, a line per launch,
are kept in the results folder in the work folder.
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
    german) echo "settings off German - $SRL,srltest.german,srltest.harness" ;;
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

# The DLCs of a configuration (--config).
config_dlcs() {
  case "$1" in
    core) echo "" ;;
    all) echo "$DLCS" ;;
    *) echo "$1" ;;
  esac
}

dll=""
without=""
# The configurations asked for with --config, in order; none runs the DLCs installed, minus any --without-dlc.
configs=""
# The --with-mod folders, in order, each on a line of its own.
extra_dirs=""
package=""
inventory_file=""
work_arg=""
# How the game shows: offscreen (the default), in a window (--window), or headless (--headless).
display=offscreen
check_mods=""
record_mods=""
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
    --config)
      case " core all $DLCS " in *" ${2:-} "*) ;; *) echo "--config needs one of: core all $DLCS" >&2; exit 2 ;; esac
      case " $configs " in *" $2 "*) echo "--config $2 is given twice" >&2; exit 2 ;; esac
      configs="$configs $2"; shift 2 ;;
    --with-mod)
      [ $# -ge 2 ] && [ -f "$2/About/About.xml" ] || { echo "--with-mod needs a mod's folder, with About/About.xml" >&2; exit 2; }
      extra_dirs="$extra_dirs$(absolute "$2")"$'\n'; shift 2 ;;
    --package)
      [ $# -ge 2 ] && [ -d "$2" ] || { echo "--package needs a folder" >&2; exit 2; }
      package=$(absolute "$2"); shift 2 ;;
    --inventory)
      [ $# -ge 2 ] && [ -f "$2" ] || { echo "--inventory needs a file" >&2; exit 2; }
      inventory_file=$(absolute "$2"); shift 2 ;;
    --work)
      [ $# -ge 2 ] && [ -n "$2" ] || { echo "--work needs a folder" >&2; exit 2; }
      work_arg=$(absolute "$2"); shift 2 ;;
    --window | --headless)
      want=${1#--}
      if [ "$display" != offscreen ] && [ "$display" != "$want" ]; then
        echo "--window and --headless don't go together: choose one" >&2; exit 2
      fi
      display=$want; shift ;;
    --check-mods) check_mods=yes; shift ;;
    --record-mods) record_mods=yes; shift ;;
    -*) echo "unknown option $1" >&2; usage >&2; exit 2 ;;
    *)
      plan "$1" >/dev/null || { echo "unknown scenario $1" >&2; usage >&2; exit 2; }
      scenarios="$scenarios $1"; shift ;;
  esac
done
[ -n "$scenarios" ] || scenarios=$ALL_SCENARIOS
if [ -n "$package" ] || [ -n "$inventory_file" ]; then
  [ -n "$package" ] && [ -n "$inventory_file" ] || { echo "--package and --inventory go together" >&2; exit 2; }
  [ -z "$dll" ] || { echo "--dll doesn't go with --package, which tests the package's DLL" >&2; exit 2; }
fi
[ -z "$configs" ] || [ -z "$without" ] || { echo "--config and --without-dlc don't go together: choose one" >&2; exit 2; }
[ -z "$check_mods" ] || [ -z "$record_mods" ] || { echo "--record-mods records a run's mods, and --check-mods doesn't run: choose one" >&2; exit 2; }
[ -n "$configs" ] || configs=default

# The work folder, and what this script keeps in it.
[ -z "$work_arg" ] || WORK=$work_arg
case "$WORK" in /*) ;; *) WORK="$PWD/$WORK" ;; esac
SAVEDATA="$WORK/savedata"
SETTINGS_FILE="$SAVEDATA/Config/Mod_${SRL_FOLDER}_SRL_Mod.xml"
MODS_CONFIG="$SAVEDATA/Config/ModsConfig.xml"
BACKUP="$WORK/backup"
# The marks of a backup folder and a save-data folder this script made, each written into its folder as soon as the
# folder is made. The script deletes a backup folder, and writes into a save-data folder, only with its mark (or as an
# earlier version left it: see own_backup and the save-data check), so that a work folder already in use, which may
# hold folders of these names, loses nothing.
BACKUP_MARK="$BACKUP/.srl-ingame-tests-backup"
SAVEDATA_MARK="$SAVEDATA/.srl-ingame-tests-savedata"
RESULTS="$WORK/results"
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

# The inventory of the files in folder $1, as Tools/Release/release.py writes one: a line for each file, in the order
# of their paths, with its SHA-256, its size in bytes and its path in the folder. Fails when the folder holds anything
# but files and folders, such as a symbolic link.
inventory() {
  local f
  [ -d "$1" ] && [ -z "$(cd "$1" && find . ! -type f ! -type d -print)" ] || return 1
  (cd "$1" && find . -type f | LC_ALL=C sort | while IFS= read -r f; do
    f=${f#./}
    printf '%s %s %s\n' "$(shasum -a 256 <"$f" | cut -d ' ' -f 1)" "$(stat -f %z "$f")" "$f"
  done)
}

# Whether folder $1 holds exactly the files the inventory lists; when it doesn't, prints how they differ.
matches_inventory() {
  local found
  if ! found=$(inventory "$1"); then
    echo "  $1 holds something other than files and folders, such as a symbolic link"
    return 1
  fi
  [ "$found" = "$(cat "$inventory_file")" ] && return 0
  diff <(printf '%s\n' "$found") "$inventory_file" | sed -n 's/^</  found: /p; s/^>/  listed:/p' | LC_ALL=C cut -c1-300
  return 1
}

# The package is checked before anything else: testing a folder that isn't the release's would pass the wrong files.
if [ -n "$package" ] && ! matches_inventory "$package"; then
  echo "The folder $package isn't the package its inventory, $inventory_file, lists." >&2
  exit 2
fi

[ "$(uname)" = Darwin ] || { echo "This script runs on macOS only." >&2; exit 2; }
[ -x "$GAME" ] || { echo "RimWorld not found at $GAME; set RIMWORLD_DIR." >&2; exit 2; }
[ -d "$DATA/Core" ] || { echo "RimWorld's Data folder was not found at $DATA; this script needs RimWorld 1.7.5031 or later, which keeps it in RimWorld.app." >&2; exit 2; }
[ -d "$MODS_DIR" ] || { echo "No Mods folder at $MODS_DIR; start the game once, which makes it." >&2; exit 2; }
case "$START_TIMEOUT" in '' | *[!0-9]* | 0*) echo "SRL_TEST_START_TIMEOUT is \"$START_TIMEOUT\", not a number of seconds." >&2; exit 2 ;; esac
# The game ignores an argument such as -savedatafolder=<folder> when the folder's path has a "=" in it, and would then
# use the player's own save data, this mod's settings included.
case "$WORK" in
  *=*) echo "The tests' folder, $WORK, has a \"=\" in its path, which the game can't take; give --work or set SRL_TEST_DIR to another folder." >&2; exit 2 ;;
esac

# The package IDs of the --with-mod mods, in order and comma-separated. Each must be given once, and be none that a
# scenario loads itself: the game would load only one of two mods with the same package ID.
extra_ids=""
if [ -n "$extra_dirs" ]; then
  known=","
  for s in $ALL_SCENARIOS; do
    read -r _ _ _ _ mods <<<"$(plan "$s")"
    known="$known$(lower "$mods"),"
  done
  while IFS= read -r dir; do
    [ -n "$dir" ] || continue
    id=$(xmllint --xpath 'string(/ModMetaData/packageId)' "$dir/About/About.xml" 2>/dev/null | tr -d '[:space:]')
    [ -n "$id" ] || { echo "--with-mod $dir: its About/About.xml gives no packageId." >&2; exit 2; }
    # The game and its expansions, which the scenarios pick, as --without-dlc leaves them out: a copy in Mods would load
    # one where a scenario runs without it.
    case "$(lower "$id")" in
      ludeon.*) echo "--with-mod $dir is $id, part of the game, whose expansions the scenarios pick themselves." >&2; exit 2 ;;
    esac
    case "$known" in
      *",$(lower "$id"),"*) echo "--with-mod $dir is $id, which the scenarios load themselves or another --with-mod gives." >&2; exit 2 ;;
    esac
    known="$known$(lower "$id"),"
    extra_ids="$extra_ids,$id"
  done <<<"$extra_dirs"
  extra_ids=${extra_ids#,}
fi

# The mods a scenario whose plan loads mods $1 loads: those, with the --with-mod mods right before this mod, or before
# the harness in the scenarios without this mod.
with_extras() {
  local mods=",$1,"
  if [ -n "$extra_ids" ]; then
    case "$mods" in
      *",$SRL,"*) mods=${mods/,$SRL,/,$extra_ids,$SRL,} ;;
      *) mods=${mods/,srltest.harness,/,$extra_ids,srltest.harness,} ;;
    esac
  fi
  mods=${mods#,}
  echo "${mods%,}"
}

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

# The mods the scenarios load, against the versions last tested. Steam updates the game and each Workshop item whenever
# a new version is published, so without this list a run could test other versions than the last one did, unnoticed.
# A line of the list has the fields of MOD_HEADER, separated by tabs: the package ID; where it comes from ("steam
# 294100" for the game, "workshop <item>" for a Workshop item, else "folder <path>"); its version (the game's, from
# Version.txt, or the mod's modVersion, which many mods don't give); in UTC, when Steam installed the game's build, or
# when the item's maker published its version; Steam's own ID for that version (the game's build ID, or the item's
# content manifest ID); and the SHA-256 of its files (folder_sum),
# or of the game's Assembly-CSharp.dll. MOD_BASELINE has a line for each mod last tested, the game's first; mods are
# matched by package ID, whatever its case. --record-mods writes it after a run that passed.
MOD_BASELINE="$HERE/tested-mods.tsv"
MOD_BASELINE_NAME=${MOD_BASELINE#"$REPO"/}
MOD_HEADER=$'package_id\tsource\tversion\tupdated\tsteam_version\tsha256'
GAME_ID=ludeon.rimworld
# Steam's records of the Workshop items and of the game, in the steamapps folder of a Steam install.
WORKSHOP_ACF="${WORKSHOP_DIR%/content/294100}/appworkshop_294100.acf"
GAME_ACF="${RIMWORLD_DIR%/common/RimWorld}/appmanifest_294100.acf"
WORKSHOP_REAL=""
[ ! -d "$WORKSHOP_DIR" ] || WORKSHOP_REAL=$(real_path "$WORKSHOP_DIR")

# The SHA-256 of a list of the files in mod folder $1, each with its SHA-256, in the order of their paths. It follows
# symbolic links, as the copies in Mods do, and leaves out About/PublishedFileId.txt, which the copies don't have, and
# the .DS_Store files Finder adds to the folders it shows. Nothing, and a failure, when a file or folder in it can't be
# read; a link that leads nowhere is left out, as find takes it for the link itself.
folder_sum() (
  set -o pipefail
  local sum
  cd "$1" && sum=$(find -L . -type f ! -name .DS_Store ! -path ./About/PublishedFileId.txt -print0 | LC_ALL=C sort -z \
    | xargs -0 shasum -a 256 | shasum -a 256 | cut -d ' ' -f 1) && echo "$sum"
)
# A time in seconds since 1970 as a date and time in UTC; nothing for "-" or nothing.
utc_time() { case "$1" in '' | -) ;; *) date -u -r "$1" '+%Y-%m-%d %H:%M' ;; esac; }
# Field $1 of the tab-separated line $2; cut, as read would merge empty fields.
field() { cut -f "$1" <<<"$2"; }
# What Steam's record of Workshop item $1 gives: the installed version's manifest ID and update time, then the newest
# version's manifest ID, each "-" when the record doesn't give it.
steam_item() {
  [ -f "$WORKSHOP_ACF" ] || { echo "- - -"; return; }
  awk -v id="\"$1\"" '
    $1 == "\"WorkshopItemsInstalled\"" { section = "installed" }
    $1 == "\"WorkshopItemDetails\"" { section = "details" }
    NF == 1 && $1 == id { item = section; next }
    $1 == "}" { item = ""; next }
    item == "installed" && $1 == "\"manifest\"" { manifest = $2 }
    item == "installed" && $1 == "\"timeupdated\"" { updated = $2 }
    item == "details" && $1 == "\"latest_manifest\"" { latest = $2 }
    END {
      gsub(/"/, "", manifest); gsub(/"/, "", updated); gsub(/"/, "", latest)
      print (manifest == "" ? "-" : manifest), (updated == "" ? "-" : updated), (latest == "" ? "-" : latest)
    }' "$WORKSHOP_ACF"
}
# The list's line for the game.
game_line() {
  local version="" build="" updated="" sum=""
  [ ! -f "$APP/Version.txt" ] || version=$(head -n 1 "$APP/Version.txt" | tr -d '\r\t')
  if [ -f "$GAME_ACF" ]; then
    build=$(awk -F '"' '$2 == "buildid" { print $4; exit }' "$GAME_ACF")
    updated=$(utc_time "$(awk -F '"' '$2 == "LastUpdated" { print $4; exit }' "$GAME_ACF")")
  fi
  [ ! -f "$MANAGED_DIR/Assembly-CSharp.dll" ] || sum=$(shasum -a 256 <"$MANAGED_DIR/Assembly-CSharp.dll" | cut -d ' ' -f 1)
  printf '%s\tsteam 294100\t%s\t%s\t%s\t%s\t\n' "$GAME_ID" "$version" "$updated" "$build" "$sum"
}
# The list's line for mod $1 in folder $2, with "pending" as a seventh field when Steam knows of a newer version of the
# Workshop item than the one installed, which it downloads only while the game isn't running. A mod that isn't
# installed has no version, time, ID or SHA-256. Nothing, and a failure, when a file in it can't be read, as then the
# game couldn't load all of it either.
mod_line() {
  local id=$1 dir=$2 source="folder $2" item="" real version="" updated="" steam="" sum="" manifest time latest pending=""
  if [ -d "$dir" ]; then
    real=$(real_path "$dir")
    case "$real" in
      "$WORKSHOP_REAL"/*/*) ;;
      "$WORKSHOP_REAL"/*) item=${real##*/} ;;
    esac
    version=$(xmllint --xpath 'string(/ModMetaData/modVersion)' "$dir/About/About.xml" 2>/dev/null | tr -d '\t\r\n')
    sum=$(folder_sum "$dir") || { echo "Could not read every file in $dir, a mod the scenarios load." >&2; return 1; }
  else
    case "$dir" in "$WORKSHOP_DIR"/*) item=${dir##*/} ;; esac
  fi
  if [ -n "$item" ]; then
    source="workshop $item"
    if [ -n "$sum" ]; then
      read -r manifest time latest <<<"$(steam_item "$item")"
      [ "$manifest" = - ] || steam=$manifest
      updated=$(utc_time "$time")
      [ "$latest" = - ] || [ "$latest" = "$manifest" ] || pending=pending
    fi
  fi
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$id" "$source" "$version" "$updated" "$steam" "$sum" "$pending"
}
# MOD_BASELINE's line for package ID $1; nothing when it has none.
baseline_line() {
  [ -f "$MOD_BASELINE" ] || return 0
  awk -F '\t' -v id="$(lower "$1")" 'NR > 1 && tolower($1) == id { print; exit }' "$MOD_BASELINE"
}
# How line $1 of the list compares with the mod's line in MOD_BASELINE: "as tested", or what differs.
mod_status() {
  local line=$1 id version updated steam sum base status details="" was when="published on Steam"
  id=$(field 1 "$line"); version=$(field 3 "$line"); updated=$(field 4 "$line"); steam=$(field 5 "$line")
  sum=$(field 6 "$line")
  if [ -z "$sum" ]; then
    status="not installed"
  else
    case "$(field 2 "$line")" in
      "folder "*) echo "not compared, as it isn't from Steam"; return ;;
    esac
    base=$(baseline_line "$id")
    if [ -z "$base" ]; then
      status="new: not in $MOD_BASELINE_NAME"
    elif [ "$sum" = "$(field 6 "$base")" ] && { [ "$(lower "$id")" != "$GAME_ID" ] || [ "$steam" = "$(field 5 "$base")" ]; }; then
      status="as tested"
      [ "$steam" = "$(field 5 "$base")" ] || status="as tested (Steam republished it with the same files)"
    else
      if [ "$(lower "$id")" = "$GAME_ID" ]; then
        when="installed by Steam"
        was=$(field 5 "$base")
        [ "$steam" = "$was" ] || details="$details; build ${was:-unknown} when tested, ${steam:-unknown} now"
        [ "$sum" = "$(field 6 "$base")" ] || details="$details; its Assembly-CSharp.dll differs"
      else
        details="; its files differ"
      fi
      was=$(field 3 "$base")
      [ "$version" = "$was" ] || details="$details; version ${was:-none} when tested, ${version:-none} now"
      was=$(field 4 "$base")
      [ "$updated" = "$was" ] || details="$details; $when ${updated:-at an unknown time}, the tested one ${was:-at an unknown time}"
      status="changed since tested: ${details#; }"
    fi
  fi
  [ "$(field 7 "$line")" != pending ] || status="$status; Steam has a newer version it hasn't downloaded yet"
  echo "$status"
}
# Whether a status from mod_status calls for a warning.
mod_differs() {
  case "$1" in
    *"hasn't downloaded"*) return 0 ;;
    "as tested"* | "not compared"*) return 1 ;;
    *) return 0 ;;
  esac
}

# The list: the game, the mods the scenarios load, in the order of their package IDs, then the --with-mod mods, each
# with its status as a seventh field. mods_differ names those that call for a warning.
mod_ids=""
for s in $scenarios; do
  read -r _ _ _ _ mods <<<"$(plan "$s")"
  for id in ${mods//,/ }; do
    read -r item _ <<<"$(workshop_item "$id")"
    [ -n "${item:-}" ] || continue
    case ",$mod_ids," in *",$id,"*) ;; *) mod_ids="$mod_ids,$id" ;; esac
  done
done
mod_lines=$(game_line)
for id in $(tr ',' '\n' <<<"${mod_ids#,}" | sort -f); do
  read -r item _ <<<"$(workshop_item "$id")"
  dir="$WORKSHOP_DIR/$item"
  [ "$id" != brrainz.harmony ] || dir=$HARMONY_DIR
  line=$(mod_line "$id" "$dir") || exit 2
  mod_lines="$mod_lines"$'\n'"$line"
done
n=0
while IFS= read -r dir; do
  [ -n "$dir" ] || continue
  n=$((n + 1))
  line=$(mod_line "$(cut -d , -f "$n" <<<"$extra_ids")" "$dir") || exit 2
  mod_lines="$mod_lines"$'\n'"$line"
done <<<"$extra_dirs"
mod_list=""
mods_differ=""
if [ -f "$MOD_BASELINE" ]; then
  echo "=== the game and the mods, against the versions last tested ($MOD_BASELINE_NAME)"
else
  echo "=== the game and the mods ($MOD_BASELINE_NAME, which lists the versions last tested, doesn't exist yet: --record-mods writes it)"
fi
while IFS= read -r line; do
  status=$(mod_status "$line")
  mod_list="$mod_list$(field 1-6 "$line")"$'\t'"$status"$'\n'
  id=$(field 1 "$line")
  case "$(field 2 "$line")" in
    "steam "*) where="Steam build $(field 5 "$line"), updated $(field 4 "$line" | cut -c 1-10)" ;;
    "workshop "*) where="Workshop $(field 2 "$line" | cut -d ' ' -f 2), updated $(field 4 "$line" | cut -c 1-10)" ;;
    *) where=$(field 2 "$line" | cut -d ' ' -f 2-) ;;
  esac
  case "$status" in "not installed"*) where=${where%%,*} ;; esac
  version=$(field 3 "$line")
  echo "  $id ${version:-(no version)}, $where: $status"
  if mod_differs "$status"; then mods_differ="$mods_differ, $id"; fi
done <<<"$mod_lines"
mods_differ=${mods_differ#, }
if [ -n "$check_mods" ]; then
  [ -z "$mods_differ" ] && exit 0
  echo "These differ from the versions last tested: $mods_differ."
  exit 1
fi
[ -z "$mods_differ" ] || echo "WARNING: these differ from the versions last tested: $mods_differ. The run goes on with them; once it passes, --record-mods records them as tested."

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
    for f in "$MODS_DIR"/SRLTest_Extra*; do
      if [ -e "$f" ] || [ -L "$f" ]; then rm -rf "${f:?}" || failed=yes; fi
    done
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
for f in "$MODS_DIR"/SRLTest_Extra*; do
  if [ -e "$f" ] || [ -L "$f" ]; then
    echo "Mods/${f##*/} already exists; remove it first (it isn't from an interrupted run of this script)." >&2
    exit 2
  fi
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
printf '%s\tstatus\n%s' "$MOD_HEADER" "$mod_list" >"$RESULTS/mods.tsv" || exit 1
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

# The mod, deployed as usual, or with --package the package, copied as it is; the harness and the test mods next to it.
# The harness reaches the mod only by reflection, so it needn't be built against the DLL the scenarios load.
build_log="$WORK/build.log"
: >"$build_log" || exit 1
# Without build servers, which would outlive the build and hold this script's locks after it ends. Against the DLLs of
# the game and the Harmony copy the scenarios run, not the projects' defaults, which are the Steam install's.
if [ -z "$package" ]; then
  echo "Building the mod and the harness..."
  if ! dotnet build "$REPO/Source/rimworld-same-room-lovin" -c Release --disable-build-servers -p:DeployToRimWorld=true -p:RimWorldModsDir="$MODS_DIR" \
      -p:RimWorldManagedDir="$MANAGED_DIR/" -p:HarmonyAssembly="$HARMONY_DLL" >>"$build_log" 2>&1; then
    grep -E 'error' "$build_log" | sort -u >&2
    echo "Build failed; see $build_log" >&2
    exit 2
  fi
else
  echo "Building the harness, and copying the package into Mods..."
fi
if ! dotnet build "$HERE/Harness/SRLTestHarness.csproj" -c Release --disable-build-servers \
    -p:RimWorldManagedDir="$MANAGED_DIR/" -p:HarmonyDll="$HARMONY_DLL" >>"$build_log" 2>&1; then
  grep -E 'error' "$build_log" | sort -u >&2
  echo "Build failed; see $build_log" >&2
  exit 2
fi
if [ -n "$package" ]; then
  cp -R "$package" "$MODS_DIR/$SRL_FOLDER" || { echo "Could not copy the package into Mods/$SRL_FOLDER." >&2; exit 2; }
  matches_inventory "$MODS_DIR/$SRL_FOLDER" || { echo "The package's copy in Mods/$SRL_FOLDER isn't as its inventory lists." >&2; exit 2; }
  echo "Testing the package in $package."
fi
if [ -n "$dll" ]; then
  cp "$dll" "$MODS_DIR/$SRL_FOLDER/$SRL_DLL" || exit 2
  echo "Testing $dll instead of the fresh build."
fi
if ! { mkdir -p "$MODS_DIR/SRLTest_Harness/Assemblies" \
  && cp -R "$HERE/Harness/About" "$MODS_DIR/SRLTest_Harness/" \
  && cp "$HERE/Harness/bin/SRLTestHarness.dll" "$MODS_DIR/SRLTest_Harness/Assemblies/" \
  && cp -R "$HERE/TestMods/SRLBreakTree" "$MODS_DIR/SRLTest_BreakTree" \
  && cp -R "$HERE/TestMods/SRLTagTree" "$MODS_DIR/SRLTest_TagTree" \
  && cp -R "$HERE/TestMods/SRLSubtree" "$MODS_DIR/SRLTest_Subtree" \
  && cp -R "$HERE/TestMods/SRLWrapTree" "$MODS_DIR/SRLTest_WrapTree" \
  && cp -R "$HERE/TestMods/SRLApiOther" "$MODS_DIR/SRLTest_ApiOther" \
  && cp -R "$HERE/TestMods/SRLWideBed" "$MODS_DIR/SRLTest_WideBed" \
  && cp -R "$HERE/TestMods/SRLGerman" "$MODS_DIR/SRLTest_German" \
  && cp -R "$HERE/Languages" "$MODS_DIR/SRLTest_German/Languages"; }; then
  echo "Could not copy the harness and the test mods into Mods." >&2
  exit 2
fi
# The mods whose copy in Mods doesn't have the files the run's list gave them as it started, as when Steam updated one
# in between, separated by spaces: the launches loaded another version than mods.tsv lists, which --record-mods doesn't
# record.
changed_in_run=""
# Checks the copy in folder $2 of mod $1 against the run's list, as it is made, and warns when it differs.
check_copy() {
  local listed sum
  listed=$(awk -F '\t' -v id="$(lower "$1")" 'tolower($1) == id { print $6; exit }' <<<"$mod_list")
  sum=$(folder_sum "$2") || { echo "Could not read every file in $2, the copy of $1." >&2; exit 2; }
  [ "$sum" != "$listed" ] || return 0
  echo "  WARNING: $1 changed since the run started, as when Steam updates it: its copy in Mods isn't the version mods.tsv lists"
  changed_in_run="$changed_in_run $1"
}

# The --with-mod mods, as SRLTest_Extra1 and on, each without its PublishedFileId.txt, so that the game takes it for a
# local mod, and with every symbolic link in it followed, so that nothing done to the copy reaches the original.
n=0
while IFS= read -r dir; do
  [ -n "$dir" ] || continue
  n=$((n + 1))
  if ! cp -RL "$dir" "$MODS_DIR/SRLTest_Extra$n" || ! rm -f "${MODS_DIR:?}/SRLTest_Extra$n/About/PublishedFileId.txt"; then
    echo "Could not copy $dir into Mods/SRLTest_Extra$n." >&2
    exit 2
  fi
  check_copy "$(cut -d , -f "$n" <<<"$extra_ids")" "$MODS_DIR/SRLTest_Extra$n"
done <<<"$extra_dirs"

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
      [ -d "$DATA/$dlc" ] && echo "    <li>ludeon.rimworld.$(lower "$dlc")</li>"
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
  [ -d "$DATA/$1" ]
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

# The game's own list of the mods it runs, the last one in log $1, in load order, in lower case and comma-separated. It
# logs one as it starts a new game ("Initializing new game with mods:") and as it loads a save ("Loading game from file
# ... with mods:"), with a package ID on each line after it, as "  - <id>". Nothing until a whole list is in the log.
game_mod_list() {
  LC_ALL=C awk '
    / with mods:\r?$/ { listing = 1; n = 0; next }
    listing && /^  - / { id = substr($0, 5); sub(/\r$/, "", id); sub(/ \(incompatible version\)$/, "", id); ids[++n] = tolower(id); next }
    listing { listing = 0; list = ""; for (i = 1; i <= n; i++) list = list (i > 1 ? "," : "") ids[i] }
    END { if (list != "") print list }' "$1" 2>/dev/null
}

# The mods of $1 (comma-separated) that list $2, as game_mod_list gives it, lacks, separated by ", "; nothing when it
# has them all.
absent_from() {
  local id absent=""
  for id in ${1//,/ }; do
    case ",$2," in *",$(lower "$id"),"*) ;; *) absent="$absent${absent:+, }$id" ;; esac
  done
  printf '%s' "$absent"
}

# How many error records log $1 has before the game logs its command line, which the engine does as it starts, before
# any mod's code runs; 0 when the log has no command line. They fail the launch like any other, and outcomes.tsv also
# counts them on their own, as Tools/Release/release.py asks.
early_errors() {
  LC_ALL=C awk '
    /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9:.]+ +INFO \[Verse\] Command line arguments:/ { found = 1; exit }
    /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9:.]+ +(ERROR|FATAL|CRITICAL) \[/ { n++ }
    END { print found ? n + 0 : 0 }' "$1"
}

# The harness's checks in log $1: how many passed, a tab, then the names of those it skipped, separated by semicolons.
# A check's line is "[SRLTEST] TEST <name> PASS: ...", or FAIL or SKIP; a name can have spaces in it.
check_counts() {
  LC_ALL=C awk '
    {
      i = index($0, "[SRLTEST] TEST ")
      if (!i) next
      line = substr($0, i + 15)
      if (!match(line, / (PASS|FAIL|SKIP): /)) next
      status = substr(line, RSTART + 1, 4)
      if (status == "PASS") passed++
      else if (status == "SKIP") skipped = skipped (skipped == "" ? "" : ";") substr(line, 1, RSTART - 1)
    }
    END { print passed + 0 "\t" skipped }' "$1"
}

# Starts the game for scenario $1 and waits for its result, keeping its log as player-$2.log. Prints the checks.
# Returns 0 only when this launch wrote the log, reached its scenario, loaded this mod from its copy in Mods (or, in a
# scenario without it, didn't load it), the game quit by itself with status 0, the scenario logged RESULT PASS and the
# log has no error records but those it expects; 3 when the harness skipped the scenario (RESULT SKIP, for a missing
# DLC), with the reason in $skip_reason; else 1. A launch that hasn't reached its scenario within START_TIMEOUT
# seconds, or whose game lists the mods it runs without one it was given, is stopped then. Sets launch_started to yes
# when the harness logged that it reached the scenario, launch_problems to what went wrong, and, for outcomes.tsv,
# launch_checks, launch_early, launch_mods and launch_skipped.
run_scenario() {
  local scenario=$1 label=$2 harness diag lang mods start run_id outcome status killed="" problems="" stop_reason=""
  local result="$RESULTS/player-$2.log" mod_arg=() window_arg=() game_env=() shown=$display reached="" listed absent
  local counts start_line srl want
  launch_started="" launch_problems="" launch_checks="" launch_early="" launch_mods="" launch_skipped=""
  read -r harness diag lang _ mods <<<"$(plan "$scenario")"
  mods=$(with_extras "$mods")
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
  rm -f "${SETTINGS_FILE:?}" "${result:?}" "${MODS_CONFIG:?}"
  if [ "$diag" = on ]; then
    printf '<?xml version="1.0" encoding="utf-8"?>\n<SettingsBlock>\n\t<ModSettings Class="SameRoomLovin.SRL_Settings">\n\t\t<SRL_diagnostic_logging>True</SRL_diagnostic_logging>\n\t</ModSettings>\n</SettingsBlock>\n' >"$SETTINGS_FILE"
  fi
  write_prefs "$(language_folder "$lang")"
  # A package is tested only as it was made.
  if [ -n "$package" ] && ! matches_inventory "$MODS_DIR/$SRL_FOLDER"; then
    problems="the package's copy in Mods isn't as its inventory lists"
  fi
  if [ -n "$without" ]; then write_mods_config "$mods"; else mod_arg=(-mod="$mods"); fi
  start=$(date +%s)
  # A tag for this launch. The game writes its command line at the top of its log, so a log without the tag is an
  # earlier run's and never counts. The game ignores the argument. -srltestmods: the mods this run loads, which the
  # harness checks are all active before the scenario runs (SRLTestPrereq), as a mod can fail to load.
  run_id="$label-$$-$start"
  # -NoCrashDialog: a crash ends the game instead of waiting for someone to close a dialog. env replaces itself with the
  # game, so $! is the game's own process.
  env "${game_env[@]}" "$GAME" -quicktest -NoCrashDialog ${window_arg[@]+"${window_arg[@]}"} -savedatafolder="$SAVEDATA" ${mod_arg[@]+"${mod_arg[@]}"} \
    -srltest="$harness" -srltestrun="$run_id" -srltestmods="$mods" >"$RESULTS/stdout-$label.txt" 2>&1 &
  GAME_PID=$!
  outcome="timed out"
  # Until the harness logs that it reached the scenario, the launch is stopped as soon as it can't pass: when the game's
  # own list of the mods it runs lacks one it was given, or when START_TIMEOUT has passed. Otherwise it would wait out
  # TIMEOUT, and when the setup is wrong, as with a Mods folder the game doesn't read, so would every launch after it.
  while [ $(($(date +%s) - start)) -lt "$TIMEOUT" ]; do
    if ! kill -0 "$GAME_PID" 2>/dev/null; then outcome="game exited"; break; fi
    if log_grep -qF -- "-srltestrun=$run_id" "$LOG" 2>/dev/null; then
      if log_grep -q "\[SRLTEST\] RESULT .*scenario=$harness" "$LOG"; then outcome="result logged"; break; fi
      if [ -z "$reached" ]; then
        if log_grep -qE "\[SRLTEST\] start scenario=$harness run=$run_id( |\$)" "$LOG"; then
          reached=yes
        else
          listed=$(game_mod_list "$LOG")
          absent=$(absent_from "$mods" "$listed")
          if [ -n "$listed" ] && [ -n "$absent" ]; then stop_reason="the game loaded ${listed//,/, }, without $absent"; break; fi
        fi
      fi
    fi
    if [ -z "$reached" ] && [ $(($(date +%s) - start)) -ge "$START_TIMEOUT" ]; then
      stop_reason="it hadn't reached its scenario within $START_TIMEOUT s"
      break
    fi
    sleep 2
  done
  if [ -n "$stop_reason" ]; then
    outcome="stopped early"
    killed=yes; kill "$GAME_PID" 2>/dev/null; sleep 3; kill -9 "$GAME_PID" 2>/dev/null
  else
    # The harness quits the game itself; give it a moment, then make sure it is gone.
    for _ in $(seq 1 15); do kill -0 "$GAME_PID" 2>/dev/null || break; sleep 1; done
    if kill -0 "$GAME_PID" 2>/dev/null; then
      killed=yes; kill "$GAME_PID"; sleep 3; kill -9 "$GAME_PID" 2>/dev/null
    fi
  fi
  wait "$GAME_PID" 2>/dev/null
  status=$?
  GAME_PID=""
  rm -f "${MODS_CONFIG:?}"
  echo "  $outcome after $(($(date +%s) - start)) s; $([ -n "$killed" ] && echo "the game didn't quit, so it was stopped" || echo "the game quit with status $status")"
  if [ -n "$stop_reason" ]; then problems="${problems:+$problems; }stopped early, as $stop_reason"
  elif [ -n "$killed" ]; then problems="${problems:+$problems; }the game didn't quit by itself"
  elif [ "$status" -ne 0 ]; then problems="${problems:+$problems; }the game quit with status $status"
  fi
  if ! log_grep -qF -- "-srltestrun=$run_id" "$LOG" 2>/dev/null; then
    problems="${problems:+$problems; }no log from this launch"
  elif ! cp "$LOG" "$result"; then
    problems="${problems:+$problems; }could not copy the log"
  else
    log_grep -E '\[SRLTEST\] (TEST|RESULT)' "$result" | LC_ALL=C sed -E 's/^.*\[SRLTEST\] /  /' | LC_ALL=C cut -c1-300
    launch_mods=$(game_mod_list "$result")
    launch_early=$(early_errors "$result")
    counts=$(check_counts "$result")
    launch_checks=${counts%%$'\t'*}
    launch_skipped=${counts#*$'\t'}
    # The harness's line as it reached the scenario names the DLL of this mod the game loaded: the copy in Mods, by its
    # path as given or with its links followed, or none in a scenario without this mod.
    start_line=$(log_grep -oE "\[SRLTEST\] start scenario=$harness run=$run_id( .*)?\$" "$result" | tail -n 1 | tr -d '\r')
    if [ -n "$start_line" ]; then
      launch_started=yes
      srl=""
      case "$start_line" in *" srl="*) srl=${start_line#* srl=} ;; esac
      case ",$mods," in
        *",$SRL,"*) want="$MODS_DIR/$SRL_FOLDER/$SRL_DLL" ;;
        *) want=none ;;
      esac
      if [ -z "$srl" ]; then
        problems="${problems:+$problems; }the harness didn't say where this mod was loaded from"
      elif [ "$srl" != "$want" ] && { [ "$want" = none ] || [ "$srl" != "$MODS_REAL/$SRL_FOLDER/$SRL_DLL" ]; }; then
        problems="${problems:+$problems; }this mod was loaded from $srl, not $want"
      fi
    elif [ -z "$stop_reason" ]; then
      problems="${problems:+$problems; }the harness never logged that it reached the scenario"
    fi
    skip_reason=$(log_grep -m1 "\[SRLTEST\] RESULT SKIP scenario=$harness : " "$result" | LC_ALL=C sed -E 's/^.*\[SRLTEST\] RESULT SKIP scenario=[^ ]+ : //')
    # A skipped scenario says so before it does anything, so what else is in the log doesn't count.
    if [ -n "$skip_reason" ] && [ -z "$problems" ]; then
      launch_problems=$skip_reason
      return 3
    fi
    log_grep -q "\[SRLTEST\] RESULT PASS .*scenario=$harness" "$result" || problems="${problems:+$problems; }no RESULT PASS"
    # The prerequisite check fails a run whose mods didn't all load, whatever the scenario logs after it.
    ! log_grep -q "\[SRLTEST\] RESULT FAIL .*scenario=$harness" "$result" || problems="${problems:+$problems; }RESULT FAIL"
    # A launch stopped early fails anyway, and the game logs errors as it is stopped, which tell nothing.
    if [ -z "$stop_reason" ]; then
      check_error_records "$scenario" "$result"
      [ -z "$error_summary" ] || problems="${problems:+$problems; }$error_summary"
    fi
  fi
  launch_problems=$problems
  [ -z "$problems" ] || { echo "  FAIL: $problems"; return 1; }
}

# One line of outcomes.tsv, with the fields given; a tab or a line break in a field becomes a space.
outcome_line() {
  local field line="" sep=""
  for field in "$@"; do
    line="$line$sep$(printf '%s' "$field" | tr '\t\r\n' '   ')"
    sep=$'\t'
  done
  printf '%s\n' "$line" >>"$OUTCOMES"
}

[ "$display" != offscreen ] || echo "The game draws offscreen, with no window; add --window to watch it."
summary=""
failed=0
# How many scenarios ran, passing or failing: a run where every one was skipped tested nothing, and fails.
ran=0
# Whether a launch of this run has reached its scenario, which shows that the game loads the mods from MODS_DIR.
test_mod_started=""
# The package IDs of the mods that launches which passed loaded, in lower case, each after a comma.
tested_ids=""
# A line per launch, and per scenario or configuration not run, for Tools/Release/release.py, whose RELEASE.md says
# what each field holds. A configuration not run has * as its scenario.
OUTCOMES="$RESULTS/outcomes.tsv"
printf 'config\tscenario\toutcome\tchecks\tearly_errors\tmods\tskipped\tproblems\n' >"$OUTCOMES" || exit 2
for config in $configs; do
  prefix=""
  if [ "$config" != default ]; then
    prefix="$config: "
    on=$(config_dlcs "$config")
    missing=""
    for dlc in $on; do [ -d "$DATA/$dlc" ] || missing="$missing $dlc"; done
    # A configuration asked for but not run fails the run, which would test less than it was asked to.
    if [ -n "$missing" ]; then
      echo "=== $config: not run, as these DLCs aren't installed:$missing"
      summary="$summary$config: NOT RUN (not installed:$missing)\n"
      outcome_line "$config" "*" "NOT RUN" "" "" "" "" "not installed:$missing"
      failed=1
      continue
    fi
    without=""
    for dlc in $DLCS; do
      case " $on " in *" $dlc "*) ;; *) without="$without $dlc" ;; esac
    done
    echo "=== configuration $config (DLCs: ${on:-none})"
  fi
  # " removal=PASS removal-prep=SKIPPED ": how each scenario that makes a save for a load scenario did in this
  # configuration.
  made=" "
  for scenario in $scenarios; do
    label=$scenario
    [ "$config" = default ] || label="$config-$scenario"
    echo "=== $prefix$scenario"
    case "$scenario" in
      removal | removal-prep)
        # A fresh save for the load scenario, never one left by an earlier run.
        rm -f "${SAVEDATA:?}/Saves/srltest-$scenario.rws" "${SAVEDATA:?}/srltest-$scenario.txt" ;;
    esac
    skipped=""
    maker=$(save_maker "$scenario")
    if [ -n "$maker" ]; then
      case "$made" in
        *" $maker=PASS "*) ;;
        *" $maker=SKIPPED "*) skipped="needs the $maker scenario's save, and $maker was skipped" ;;
        *)
          echo "  FAIL: needs the $maker scenario to pass earlier in this run"
          summary="$summary$prefix$scenario FAIL\n"
          outcome_line "$config" "$scenario" FAILED "" "" "" "" "needs the $maker scenario to pass earlier in this run"
          failed=1
          continue ;;
      esac
    fi
    if [ -z "$skipped" ]; then
      missing=""
      read -r _ _ _ dlcs mods <<<"$(plan "$scenario")"
      for dlc in ${dlcs//,/ }; do
        [ "$dlc" = - ] && continue
        case " $without " in
          *" $dlc "*)
            if [ "$config" = default ]; then missing="$missing the $dlc DLC (left out with --without-dlc)"
            else missing="$missing the $dlc DLC (not in the $config configuration)"; fi ;;
          *) [ -d "$DATA/$dlc" ] || missing="$missing the $dlc DLC (not installed)" ;;
        esac
      done
      for id in ${mods//,/ }; do
        read -r item folder <<<"$(workshop_item "$id")"
        [ -n "${item:-}" ] || continue
        from="$WORKSHOP_DIR/$item" where="Workshop $item"
        [ "$id" != brrainz.harmony ] || { from=$HARMONY_DIR; where=$HARMONY_DIR; }
        if [ ! -d "$from" ]; then
          missing="$missing $id ($where)"
        elif [ ! -d "$MODS_DIR/$folder" ]; then
          # A copy without PublishedFileId.txt: -mod= loads only mods in the Mods folder. As with --with-mod, every
          # symbolic link in it is followed, so that the copy holds the files folder_sum read.
          if ! cp -RL "$from" "$MODS_DIR/$folder" || ! rm -f "${MODS_DIR:?}/${folder:?}/About/PublishedFileId.txt"; then
            echo "Could not copy $where into Mods/$folder." >&2
            exit 2
          fi
          check_copy "$id" "$MODS_DIR/$folder"
        fi
      done
      [ -z "$missing" ] || skipped="needs$missing"
    fi
    if [ -n "$skipped" ]; then
      echo "  skipped: $skipped"
      summary="$summary$prefix$scenario SKIPPED: $skipped\n"
      outcome_line "$config" "$scenario" SKIPPED "" "" "" "" "$skipped"
      made="$made$scenario=SKIPPED "
      # A package is tested for a release, which needs every scenario.
      [ -z "$package" ] || failed=1
      continue
    fi
    skip_reason=""
    run_scenario "$scenario" "$label"
    case $? in
      0)
        summary="$summary$prefix$scenario PASS\n"; result=PASS; ran=$((ran + 1))
        tested_ids="$tested_ids,$(lower "$(with_extras "$mods")")"
        outcome_line "$config" "$scenario" PASSED "$launch_checks" "$launch_early" "$launch_mods" "$launch_skipped" "" ;;
      3)
        echo "  skipped by the harness: $skip_reason"
        summary="$summary$prefix$scenario SKIPPED: $skip_reason\n"; result=SKIPPED
        outcome_line "$config" "$scenario" SKIPPED "$launch_checks" "$launch_early" "$launch_mods" "$launch_skipped" "$skip_reason"
        [ -z "$package" ] || failed=1 ;;
      *)
        summary="$summary$prefix$scenario FAIL\n"
        failed=1; result=FAIL; ran=$((ran + 1))
        outcome_line "$config" "$scenario" FAILED "$launch_checks" "$launch_early" "$launch_mods" "$launch_skipped" "$launch_problems" ;;
    esac
    made="$made$scenario=$result "
    # Until a launch has reached its scenario, one that doesn't shows a setup the game can't run the tests with, as
    # when it reads another Mods folder than MODS_DIR, and every later launch would fail the same way: stop here.
    if [ -n "$launch_started" ]; then
      test_mod_started=yes
    elif [ -z "$test_mod_started" ]; then
      echo "=== summary (logs in $RESULTS)"
      printf '%b' "$summary" | sed 's/^/  /'
      echo "The harness didn't reach its scenario in the run's first launch, so the run stopped there: later launches would fail the same way. Check that the game loads mods from $MODS_DIR, as RimWorld 1.7.5031 and later do; this launch's log is $RESULTS/player-$label.log." >&2
      exit 2
    fi
  done
done

if [ -n "$package" ] && ! matches_inventory "$MODS_DIR/$SRL_FOLDER"; then
  summary="${summary}FAIL: after the last launch, the package's copy in Mods wasn't as its inventory lists\n"
  failed=1
fi
if [ "$ran" -eq 0 ]; then
  summary="${summary}FAIL: no scenario ran, so this run tested nothing\n"
  failed=1
fi
[ -z "$mods_differ" ] || summary="${summary}WARNING: these differed from the versions last tested: $mods_differ (see mods.tsv)\n"
[ -z "$changed_in_run" ] || summary="${summary}WARNING: these changed during the run, so mods.tsv doesn't list the version the launches loaded:$changed_in_run\n"

# Records in MOD_BASELINE the run's lines for the game and for each mod from Steam that a launch which passed loaded,
# unless it changed during the run, in place of their earlier lines; the lines of other mods stay. The game's line
# comes first, then the mods' in the order of their package IDs.
record_tested_mods() {
  local line id new="" recorded="" updated=""
  while IFS= read -r line; do
    [ -n "$line" ] || continue
    id=$(field 1 "$line")
    [ -n "$(field 6 "$line")" ] || continue
    case "$(field 2 "$line")" in "folder "*) continue ;; esac
    case " $(lower "$changed_in_run") " in *" $(lower "$id") "*) continue ;; esac
    if [ "$(lower "$id")" != "$GAME_ID" ]; then
      case "$tested_ids," in *",$(lower "$id"),"*) ;; *) continue ;; esac
    fi
    new="$new$(field 1-6 "$line")"$'\n'
    recorded="$recorded, $id"
    case "$(field 7 "$line")" in "as tested"*) ;; *) updated="$updated, $id" ;; esac
  done <<<"$mod_list"
  if ! {
    printf '%s\n' "$MOD_HEADER"
    {
      printf '%s' "$new"
      # The earlier lines of mods not recorded now.
      [ ! -f "$MOD_BASELINE" ] || awk -F '\t' -v ids="$(lower "$recorded"),," 'NR > 1 && index(ids, ", " tolower($1) ",") == 0' \
        "$MOD_BASELINE"
    } | awk -F '\t' -v game="$GAME_ID" '{ print (tolower($1) == game ? "0" : "1" tolower($1)) "\t" $0 }' \
      | LC_ALL=C sort | cut -f 2-
  } >"$MOD_BASELINE.new" || ! mv "$MOD_BASELINE.new" "$MOD_BASELINE"; then
    echo "Could not write $MOD_BASELINE." >&2
    return 1
  fi
  echo "Recorded in $MOD_BASELINE_NAME as tested: ${recorded#, }."
  [ -z "$updated" ] || echo "  These are new there or recorded at another version: ${updated#, }."
}
if [ -n "$record_mods" ]; then
  if [ "$failed" -eq 0 ]; then
    record_tested_mods || failed=1
  else
    summary="${summary}--record-mods: nothing recorded, as the run didn't pass\n"
  fi
fi
echo "=== summary (logs in $RESULTS)"
printf '%b' "$summary" | sed 's/^/  /'
exit $failed
