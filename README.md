# Same Room Lovin' (Continued)

Allows pawns to initiate lovin' with any (or every) lover they share a bedroom with.
Also lovin' with single beds.

This is an update of Same Room Lovin' for RimWorld 1.7. The previous version, "Same Room Lovin' (1.5, 1.6)" by MarximusMaximus (`marximus.SameRoomLovin`, last released as v1.0.3), hasn't been updated for 1.7. Version 1.1.0 carries it on with bug fixes and new settings. The new settings default to the old behavior.

- Version: 1.2.0, for RimWorld 1.7
- Package ID: `githubcreaker.SameRoomLovin`
- Source: <https://github.com/githubcreaker/rimworld-same-room-lovin>
- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3852634194>

## What's new since the previous version

- **RimWorld 1.7:** rebuilt for the 1.7 game (.NET 10).
- **Saving during group lovin'** no longer causes errors when the save is loaded.
- **Partners are checked like vanilla's lovin':** no lovin' with a partner who is starving, bleeding, in labor, in too much pain, or a patient in a hospital bed.
- **Vanilla 1.7 rules:** pregnancy respects the gene metabolism limits, and Anomaly's pleasure pulse shortens the lovin' cooldown.
- **Works better with other lovin' mods:** lovers sharing a bed get vanilla's own lovin', and every lovin' ends with vanilla's own cooldown calculation (see [Compatibility with other mods](#compatibility-with-other-mods)).
- **Group lovin'** carries on when one partner leaves or loses consciousness, a partner who leaves early gets nothing from the group and counts for no one, and lovin' jobs are no longer paused and resumed later.
- **New settings:** what group members get from each other, and how beds outdoors count (see [Settings](#settings)).
- **No log spam:** the debug message written on every lovin' attempt is gone. In its place, diagnostic logging, off by default, explains what the mod decides when you report a problem (see [Reporting a problem](#reporting-a-problem)).
- **Translatable:** the settings page's text can now be translated (see [Translations](#translations)).

The full list is in [changelog.md](changelog.md).

## Switching from the previous version

The two versions can't run together, and the Mods screen flags them as incompatible. Job and class names are unchanged, so existing colonies can switch over:

1. In Mods, deactivate (or unsubscribe from) Same Room Lovin' (1.5, 1.6), and activate Same Room Lovin' (Continued) in its place.
2. Load your colony. RimWorld warns "Mods mismatch", because the save lists the previous version. Choose **Load anyway**; "Load mod list from save" would bring the previous version back.
3. Check the settings. They are stored per mod, so they start at their defaults, including Group Lovin' Chance at 5%.

Switching with a save made while nobody is in the middle of lovin' is the safest.

Players on RimWorld 1.5 or 1.6 can keep using the previous version.

## Settings

In Options > Mod settings > SameRoomLovin:

- **Group Lovin' Chance** (default 5%): how often lovin' starts with every lover in the room at once instead of one.
- **In group lovin', what members get from each other** (default: all participants receive everything, as before): the lovin' mood thought, the lovin' history events, a pregnancy chance and a psychic bond chance. Choose between everyone getting everything with everyone, mood thoughts for all but the rest only between lovers, or only lovers getting anything from each other.
- **Beds outdoors** (default: outdoors counts as its own room, regardless of distance, as before): the game counts all outdoor ground as one room. Choose whether partners in separate beds outdoors count at any distance, only within 24, 12 or 6 cells of each other, or never. Lovers sharing a bed always can.
- **Diagnostic logging** (default off): writes what the mod decides to the game's log, for reporting problems (see [Reporting a problem](#reporting-a-problem)).

## Compatibility with other mods

Lovers sharing a bed get vanilla's own lovin' job, from vanilla's own job giver, so mods that change either work for them as they do without this mod. Lovin' between separate beds and group lovin' use this mod's own jobs. Mods that change vanilla's lovin' job, or its job giver that decides who starts lovin' with whom, don't see those, so their changes don't apply there, unless this mod gives them itself (see Romance On The Rim and Way Better Romance below). While Intimacy, which replaces vanilla's lovin', is active, lovers sharing a bed get this mod's own job too (see Intimacy below). Every lovin' ends with vanilla's own cooldown calculation, so mods that hook that apply to all of it.

What that means for some mods:

- **Vanilla Races Expanded - Highmate** (tested in-game with Highmate and the Vanilla Expanded Framework): every lovin' refills the Lovin' need, because Highmate refills it from vanilla's cooldown calculation. Its special lovin' memories and psychic bonds work too, for lovers sharing a bed, in separate beds and in groups, including after saving and loading during group lovin'.

- **Romance On The Rim** (tested in-game with it): every lovin' raises its Romance need. Lovers sharing a bed get it from Romance On The Rim's own patch on vanilla's lovin'; for lovers in separate beds and in groups, this mod calls Romance On The Rim's own method at the end of its lovin', once per pawn, as vanilla's lovin' does. It needs no dependency, and does nothing while Romance On The Rim isn't active.

- **Intimacy - Friends n' Lovers** (tested in-game with it): Intimacy replaces vanilla's bedtime lovin' with its own, which pawns seek out while awake when its Intimacy need runs low. This mod's lovin' between lovers in bed carries on alongside it, and while Intimacy is active, every lovin' from this mod, shared beds included, follows Intimacy:
  - pawns that Intimacy never lets have lovin', such as asexual ones, get none;
  - each pawn's Intimacy need rises once per lovin', by as much as from Intimacy's own lovin' (20%);
  - pregnancy is left to Intimacy's own roll, once per pair, so its contraceptives and its pregnancy chance setting apply.

  Both mods use vanilla's lovin' cooldown, so lovin' from one makes the other wait too. Intimacy's recreation gain during lovin' and its lovin' frequency setting apply only to its own lovin'. This mod calls Intimacy's own methods, needs no dependency, and does nothing while Intimacy isn't active. Load this mod after Intimacy, as its About.xml asks: loaded before it, Intimacy logs an error at startup, because vanilla's lovin' job giver, which it removes, is already gone.

- **Way Better Romance** (tested in-game with it): its lovin' interval and age settings, love relations added by race mods and its asexual lovin' memories apply to all lovin', through the vanilla code it patches. Its rules for vanilla's lovin' apply to this mod's too, while it is active:
  - asexual pawns don't start lovin', though an asexual lover who isn't sex-repulsed can be asked;
  - sex-repulsed partners (asexual, with Way Better Romance's asexual rating below 20%) are left out, in separate beds and in groups;
  - its hookups and dates never interrupt this mod's lovin', as they never interrupt vanilla's.

  Lovers sharing a bed get vanilla's lovin' job, which Way Better Romance patches itself; while Intimacy is active, they get this mod's job, which follows the same rules. With both mods, Intimacy's own rule comes first, and asexual pawns get no lovin' at all. This mod calls its own checks, needs no dependency, and does nothing while Way Better Romance isn't active.

- **ReSplice: Charmweavers**, and other mods using the Vanilla Expanded Framework's lovin' approaches (going by their source code, not tested with them): lovin' for hemogen, its feeding effect and the thrall's lovin' thought apply only to lovers sharing a bed.

- **Animation mods** that pick the lovin' animation by vanilla's job, such as Yayo's Animation (going by their source code, not tested with them): only lovers sharing a bed get it.

[compatibility.md](compatibility.md) lists every mod checked so far, with its Steam Workshop and source links, how it was checked, and the versions tested.

## Reporting a problem

If lovin' doesn't happen when it should, or another mod's lovin' doesn't work with this one, a log written with diagnostic logging on shows why:

1. In Options > Mod settings > SameRoomLovin, turn on **Diagnostic logging**. It stays on, across restarts, until you turn it off.
2. Play until the problem happens. For lovin' that never starts, let the lovers spend a few in-game hours in bed.
3. Share the game's log file, `Player.log`, for example through a paste site, and say what you expected to happen. In the game's Options, **Log file folder** (Windows) or **Log file location** (Mac and Linux) shows where it is. The game starts a new log each time it launches and keeps the last one as `Player-prev.log`, so share the log before restarting the game, or share `Player-prev.log`.
4. Turn diagnostic logging off again.

What it logs, on lines starting with `[Same Room Lovin']`:

- **A report** when the game starts and when the setting is turned on: the mod's version and settings; whether its lovin' is in the Humanlike think tree, which colonists think with (another mod replacing it shows as a `PROBLEM`, and the report is then logged as a warning); the lovin' jobs and the mods they come from; every mod's Harmony patches on lovin' code; this mod's hooks into other lovin' mods (Romance On The Rim's Romance need; Intimacy's rules, need and pregnancy roll), and whether each works; and the active mods in load order.
- **For each pawn in bed with a lover:** which lovers it could have lovin' with, and why the others are ruled out, such as not in bed, in another room, too far away outdoors, in a hospital bed, starving, bleeding or in labor; and the chance to start. This is logged only when it changes.
- **Each time lovin' could start:** why it does or doesn't, such as a cooldown, a partner reserved by another pawn's job, a pawn Intimacy never lets have lovin', or, for lovers sharing a bed, vanilla's job giver or a mod patching it giving no job.
- **How each of this mod's lovin' jobs ends,** and what each pawn gets from it: the cooldown, the pregnancy chance and its result, Romance On The Rim's Romance need when that mod is active, Intimacy's need and pregnancy roll when Intimacy is active, and in group lovin', what members who aren't lovers get from each other.

The game stops writing to its log after 10,000 messages, so leave the setting off when you aren't troubleshooting.

## Translations

The settings page's text is in `Languages/English/Keyed/SameRoomLovin.xml`. To translate it:

1. Copy that file to `Languages/<Language>/Keyed/SameRoomLovin.xml`. The folder can have the game's full language name, such as `German (Deutsch)`, or just the part before the bracket, such as `German`.
2. Translate the text between the tags, and keep each `{0}`: the mod fills in a number there.

Text missing from a translation shows in English. The status text of the mod's lovin' jobs ("lovin'.") can be translated in `Languages/<Language>/DefInjected/JobDef/`, for the jobs `SRL_Lovin_Standard`, `SRL_Lovin_Group_Primary` and `SRL_Lovin_Group_Secondary`. Translations are welcome as pull requests, or as separate translation mods.

## Credits

- Original mod by Unreal: <https://steamcommunity.com/sharedfiles/filedetails/?id=2884500441>
- Versions for RimWorld 1.5 and 1.6 by MarximusMaximus: <https://github.com/MarximusMaximus/rimworld-same-room-lovin>

## Building

RimWorld 1.7 runs on .NET 10, so you need the .NET 10 SDK (or Visual Studio 2026 / Rider 2026). From the repository root:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release
```

This writes `1.7/Assemblies/SameRoomLovin.dll`. The project compiles against the game's own `Assembly-CSharp.dll`, `UnityStubs.dll` and `Waylith.dll`. On macOS it finds them in the default Steam install. Anywhere else, pass the folder that holds them:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release -p:RimWorldManagedDir="/path/to/folder"
```

Edit the XML in `Source/rimworld-same-room-lovin/Defs` and `Patches`; each build copies it into `1.7/Defs` and `1.7/Patches`. A file deleted from the source must also be deleted from `1.7` by hand.

### Deploying to RimWorld's Mods folder

To build and also copy the mod into RimWorld's `Mods` folder, ready to test or upload:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release -p:DeployToRimWorld=true
```

This mirrors `About`, `1.7`, `Languages` and `LICENSE` into `Mods/SameRoomLovin-Continued`, and deletes anything else in that folder, so it holds exactly the mod's files. On macOS it finds the `Mods` folder in the default Steam install. Anywhere else, pass it:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release -p:DeployToRimWorld=true -p:RimWorldModsDir="/path/to/RimWorld/Mods"
```

A plain build doesn't deploy. Settings are stored per mod folder, so this copy has its own, separate from a Workshop copy's.

### In-game tests

`Tests/InGame/run.sh` builds and deploys the mod, then starts RimWorld once per test scenario, unattended, and reports each check. It runs on macOS and puts your `Mods` folder and the game's logs back as they were afterwards. See [Tests/InGame/README.md](Tests/InGame/README.md).

## Publishing to the Steam Workshop

RimWorld uploads only mods in its local `Mods` folder, from the Mods screen with Development mode on and Steam running.

1. Deploy the mod (see [Deploying to RimWorld's Mods folder](#deploying-to-rimworlds-mods-folder)). To do it by hand instead, copy `About`, `1.7`, `Languages` and `LICENSE` into a new folder in RimWorld's `Mods` folder, leaving out `Source` and `.git`.
2. In RimWorld, turn on Development mode (Options), open Mods, select the mod and press **Upload to Steam Workshop**.
3. The first upload creates the Workshop item and writes its ID to `About/PublishedFileId.txt` in that folder. The next deploy copies it back into this repository's `About` folder, with a warning; commit it, so that later uploads update the same item. (After a copy by hand, copy the file back yourself.)

Once you subscribe to the Workshop item, the game sees two copies with the same package ID. It uses the one in `Mods` and lists the Workshop copy with a `_steam` suffix.
