# Compatibility with other mods

The mods this mod keeps working with, or has been checked against, how each was checked, and with which versions. Workshop tags and versions were read on 2026-12-07.

How this mod meets other lovin' mods, in short:

- Lovers sharing a bed get vanilla's own lovin' job, from vanilla's own job giver, so mods that change either work for them as they do without this mod.
- Lovin' between separate beds and group lovin' use this mod's own jobs (`SRL_Lovin_Standard`, `SRL_Lovin_Group_Primary`, `SRL_Lovin_Group_Secondary`). Mods that change vanilla's lovin' job don't see those.
- Every lovin' ends with vanilla's own cooldown calculation (`JobDriver_Lovin.GenerateRandomMinTicksToNextLovin`), so mods that hook that apply to all of it.

## Summary

| Mod | Package ID | 1.7 on the Workshop | Status | Steam | Source |
| --- | --- | --- | --- | --- | --- |
| Vanilla Races Expanded - Highmate | `vanillaracesexpanded.highmate` | Yes | Tested in-game, works for all lovin' | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2995385834) | [GitHub](https://github.com/Vanilla-Expanded/VanillaRacesExpanded-Highmate) |
| Vanilla Expanded Framework | `OskarPotocki.VanillaFactionsExpanded.Core` | Yes | Loaded in the Highmate test; its lovin' approaches apply to shared beds only | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013) | [GitHub](https://github.com/Vanilla-Expanded/VanillaExpandedFramework) |
| Harmony | `brrainz.harmony` | Yes | Not needed by this mod; loaded in every compatibility test | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) | [GitHub](https://github.com/pardeike/HarmonyRimWorld) |
| ReSplice: Charmweavers | `ReSplice.XOTR.Charmweavers` | Yes | Checked from source, not tested; shared beds only | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3131996691) | [GitHub](https://github.com/Helixien/ReSplice-Charmweavers) |
| Yayo's Animation (Continued) | `com.yayo.yayoAni.continued` | No (1.6 at most) | Checked from source, not tested; shared beds only | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2877292196) | [GitHub](https://github.com/DRA-Mods/Yayos-Animation) |
| Romance On The Rim | `telardo.RomanceOnTheRim` | No (1.6 at most) | Not checked: closed source | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2654432921) | None public |
| Same Room Lovin' (1.5, 1.6) | `marximus.SameRoomLovin` | No | Incompatible: this mod replaces it | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3235762925) | [GitHub](https://github.com/MarximusMaximus/rimworld-same-room-lovin) |

## Tested in-game

### Vanilla Races Expanded - Highmate

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2995385834>
- Source: <https://github.com/Vanilla-Expanded/VanillaRacesExpanded-Highmate>
- Requires Harmony, Vanilla Expanded Framework and Biotech.

Highmate refills its Lovin' need in a Harmony postfix on vanilla's cooldown calculation. This mod calls that calculation at the end of every lovin', so the need is refilled by lovin' of every kind.

Tested on 2026-12-07, with diagnostic logging on, using:

- Same Room Lovin' commit 63b4dbd (its DLL is identical to the v1.1.0 build on the Workshop, commit 2caa6c1)
- Highmate commit e210aa4 ("v4.0", 2026-10-14)
- Vanilla Expanded Framework commit a5bda3d (2026-12-06)
- Harmony mod 3.0.4.0, library 3.0.0.0

Two scenarios, 44 checks, all passed with no errors logged:

- Shared bed (20 checks): vanilla's own Lovin job runs; the Lovin' need refills (0.2 to about 1.0); Highmate's special memories, both cooldowns and a reciprocal psychic bond all happen.
- Separate beds (in the same scenario): this mod's own job runs, with the same outcomes.
- Group lovin' (24 checks), with two saves and reloads during it: the jobs resume after each load; one partner leaving and another losing consciousness don't end the group; only the partners who stayed get the need refill, memories and bond.
- Diagnostic logging stays on through the reloads, names Highmate's patch in its startup report, and writes one outcome message per remaining member, with no warnings.

## Loaded in tests

### Vanilla Expanded Framework

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013>
- Source: <https://github.com/Vanilla-Expanded/VanillaExpandedFramework>

Required by Highmate and Charmweavers, and loaded in the Highmate test. Its lovin' approaches (the pregnancy-approach hooks that ReSplice: Charmweavers uses) are transpilers inside vanilla's `JobDriver_Lovin`, so they apply only to lovers sharing a bed. Calling those hooks from this mod's own jobs, so they also apply to separate beds and groups, was considered and not done: it would tie this mod to the framework's internals.

### Harmony

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077>
- Source: <https://github.com/pardeike/HarmonyRimWorld>

This mod doesn't need Harmony, and it patches the Humanlike think tree with XML instead. Diagnostic logging still lists every mod's Harmony patches on lovin' code, found by reflection, when Harmony is loaded. The compatibility tests load it, since the mods they test, and the test harness's stand-in patches, need it.

## Checked from source, not tested

### ReSplice: Charmweavers

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3131996691>
- Source: <https://github.com/Helixien/ReSplice-Charmweavers>

Lovin' for hemogen, its feeding effect and the longer lovin' come through the Vanilla Expanded Framework's lovin' approaches inside vanilla's `JobDriver_Lovin`; the thrall's lovin' thought comes from Charmweavers' own patch on vanilla's lovin'. All of them apply only to lovers sharing a bed.

### Yayo's Animation (Continued)

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2877292196>
- Source: <https://github.com/DRA-Mods/Yayos-Animation>

Picks the lovin' animation by the job's name, vanilla's `Lovin`, so only lovers sharing a bed get it. Its Workshop page and repository stop at 1.6. An add-on that requires it, [Squash + Fixes for Yayo's Animation](https://steamcommunity.com/sharedfiles/filedetails/?id=3813339062), is tagged for 1.7, which suggests it still runs on 1.7 from its 1.6 folder; that is untested here.

## Not checked

### Romance On The Rim

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2654432921>
- Source: not public
- Package ID: `telardo.RomanceOnTheRim`, as other mods and mod lists refer to it (for example the Korean translation project's mod list, and Way Better Romance's and Date Night's compatibility code); its own files weren't read. RimWorld compares package IDs ignoring case, so `telardo.romanceontherim` is the same ID.

Closed source, so not checked, and not updated for 1.7 (its Workshop tags stop at 1.6; last updated 2025-09-24).

## Incompatible

### Same Room Lovin' (1.5, 1.6) by MarximusMaximus

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3235762925>
- Source: <https://github.com/MarximusMaximus/rimworld-same-room-lovin>

The previous version, which this mod continues. Both add the same jobs and the same think-tree patch, so only one can run; About.xml marks it incompatible. See [Switching from the previous version](README.md#switching-from-the-previous-version).
