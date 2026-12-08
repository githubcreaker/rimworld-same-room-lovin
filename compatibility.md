# Compatibility with other mods

The mods this mod keeps working with, or has been checked against, how each was checked, and with which versions. Workshop tags and versions were read on 2026-12-07.

How this mod meets other lovin' mods, in short:

- Lovers sharing a bed get vanilla's own lovin' job, from vanilla's own job giver, so mods that change either work for them as they do without this mod. The exception is Intimacy, which replaces vanilla's lovin' with its own: while it is active, lovers sharing a bed get this mod's own job as well.
- Lovin' between separate beds and group lovin' use this mod's own jobs (`SRL_Lovin_Standard`, `SRL_Lovin_Group_Primary`, `SRL_Lovin_Group_Secondary`). Mods that change vanilla's lovin' job don't see those.
- Every lovin' ends with vanilla's own cooldown calculation (`JobDriver_Lovin.GenerateRandomMinTicksToNextLovin`), so mods that hook that apply to all of it.
- Where another mod adds something at the end of vanilla's lovin' through a method this mod can call, this mod calls it at the end of its own lovin' too (`SRL_ModHooks`, by reflection, with no dependency), so lovers in separate beds and groups get it as well. So far that is Romance On The Rim's Romance need, and, for every lovin' from this mod, Intimacy's rules for who can never have lovin', its Intimacy need and its pregnancy roll.
- Where another mod's patch on vanilla's lovin' job giver decides who may start lovin' or be chosen for it, this mod's own job giver asks that mod's own checks too. So far that is Way Better Romance's rules for asexual and sex-repulsed pawns.

## Summary

| Mod | Package ID | 1.7 on the Workshop | Status | Steam | Source |
| --- | --- | --- | --- | --- | --- |
| Vanilla Races Expanded - Highmate | `vanillaracesexpanded.highmate` | Yes | Tested in-game, works for all lovin' | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2995385834) | [GitHub](https://github.com/Vanilla-Expanded/VanillaRacesExpanded-Highmate) |
| Vanilla Expanded Framework | `OskarPotocki.VanillaFactionsExpanded.Core` | Yes | Loaded in the Highmate test; its lovin' approaches apply to shared beds only | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013) | [GitHub](https://github.com/Vanilla-Expanded/VanillaExpandedFramework) |
| Harmony | `brrainz.harmony` | Yes | Not needed by this mod; loaded in every compatibility test | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) | [GitHub](https://github.com/pardeike/HarmonyRimWorld) |
| ReSplice: Charmweavers | `ReSplice.XOTR.Charmweavers` | Yes | Checked from source, not tested; shared beds only | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3131996691) | [GitHub](https://github.com/Helixien/ReSplice-Charmweavers) |
| Yayo's Animation (Continued) | `com.yayo.yayoAni.continued` | No (1.6 at most) | Checked from source, not tested; shared beds only | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2877292196) | [GitHub](https://github.com/DRA-Mods/Yayos-Animation) |
| Romance On The Rim | `telardo.RomanceOnTheRim` | No (1.6 at most) | Tested in-game; Romance need from lovin' of every kind, separate beds and groups through this mod's hook | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2654432921) | None public |
| Intimacy - Friends n' Lovers | `LovelyDovey.Sex.WithEuterpe` | Yes (1.7 only) | Tested in-game; all of this mod's lovin', shared beds included, follows its rules, need and pregnancy roll through this mod's hooks; load this mod after it | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3498422643) | None public |
| Way Better Romance | `divineDerivative.Romance` | Yes (tagged; RimWorld 1.7 loads its 1.6 build) | Tested in-game; its cooldown, age and relation rules and asexual memories apply to all lovin'; this mod follows its asexual and sex-repulsion rules, and its hookups and dates leave this mod's lovin' alone, through this mod's hooks | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2877731755) | [GitHub](https://github.com/divineDerivative/WayBetterRomance) |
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

- Shared bed (20 checks): vanilla's own `Lovin` job runs; the Lovin' need refills (0.2 to about 1.0); Highmate's special memories, both cooldowns and a reciprocal psychic bond all happen.
- Separate beds (in the same scenario): this mod's own job runs, with the same outcomes.
- Group lovin' (24 checks), with two saves and reloads during it: the jobs resume after each load; one partner leaving and another losing consciousness don't end the group; only the partners who stayed get the need refill, memories and bond.
- Diagnostic logging stays on through the reloads, names Highmate's patch in its startup report, and writes one outcome message per remaining member, with no warnings.

Since 2026-12-08 the in-game tests repeat part of this (`Tests/InGame/run.sh highmate`, skipped unless Highmate and the framework are subscribed): a save and reload during lovin' in a shared bed, in separate beds and in a group, after which every lover's Lovin' need refills, for the lovin' saved and loaded and for lovin' started after loading. It passed with Highmate at the same commit, e210aa4.

### Romance On The Rim

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2654432921>
- Source: not public; read from its decompiled DLL (version 1.6.1.0, Workshop update of 2025-09-24)
- Requires Harmony.

Not updated for 1.7: its supported versions stop at 1.6. RimWorld 1.7 still loads its 1.6 folder, the newest version its LoadFolders.xml lists, and every method it patches still exists, by name, in 1.7.

Its one hook on lovin' is a transpiler on the end of vanilla's `JobDriver_Lovin` (the compiler-generated `<MakeNewToils>b__12_4`, unchanged in 1.7) that adds 0.5 to its Romance need right after the lovin' mood memory. Lovers sharing a bed get that from Romance On The Rim itself. For lovin' between separate beds and group lovin', this mod calls Romance On The Rim's own `RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float)` with 0.5 at the end of its own lovin', once per pawn, as vanilla's lovin' does (`SRL_ModHooks`). The call goes through reflection, so this mod needs no dependency and does nothing while Romance On The Rim isn't active; if the method is missing or fails, it logs a warning and turns the hook off. Its other patches (relationships, romance and breakup interactions, quests, the social tab) don't touch lovin'.

Its "same daily routine" option inserts a rest-together job giver into the MainColonistBehaviorCore think tree, so lovers sharing a double bed go to bed at the same time. That is a different place from this mod's patch on the Humanlike think tree, so the two don't collide, and lovers it brings to bed together get vanilla's lovin' through this mod.

Tested on 2026-12-07, with diagnostic logging on, using Same Room Lovin' with the hook (commit fa667cf, released as v1.1.1), Romance On The Rim 1.6.1.0 and Harmony mod 3.0.4.0 (library 3.0.0.0). One scenario, 10 checks, all passed with no errors logged:

- A shared double bed, a pair in separate beds and a group of three lovin' at the same time, each pawn's Romance need set to 35% first.
- Each pawn's need rose by 0.5 exactly once: the shared-bed pair's from Romance On The Rim's own patch on vanilla's lovin' (and not from this mod as well), the separate-bed pair's and every group member's, the starter included, from this mod's hook.
- The diagnostic report says the hook is in use, and each outcome message gives the pawn's need before and after.
- The same test on the build without the hook fails those four checks; the regression scenarios without Romance On The Rim still pass, and their report says the hook is not active.

### Intimacy - Friends n' Lovers

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3498422643>
- Source: not public; read from its decompiled DLL (`LoveyDoveySexWithEuterpe.dll`, Workshop update of 2026-12-05)
- Requires Harmony and Biotech.

Intimacy replaces vanilla's lovin' rather than changing it. Its `Patches/Jobs.xml` removes vanilla's `JobGiver_DoLovin` from every think tree and adds its own `JobGiver_GetIntimacy`, which runs while pawns are awake, outside work hours, when its Intimacy need (`SEX_Intimacy`) is low. Its lovin' jobs (`SEX_SexLead`, `SEX_Sex`) walk the pair to a bed. At the end, each pawn gets the "got some lovin'" memory (`SexUtilities.ApplyLovinThoughts`), 20% Intimacy need (`CommonChecks.TryGainIntimacy` with `CommonChecks.intimacyFromLovin`), a psychic bond chance and its lovin' cooldown; the initiator rolls pregnancy once for the pair (`SexUtilities.DoPregnancy`), which first uses up a contraceptive carried by either pawn and multiplies the chance by its pregnancy chance setting. It doesn't patch vanilla's `JobDriver_Lovin` at all, so vanilla's lovin' job gives nothing of Intimacy's.

This mod's patch replaces the whole lying-down branch of the Humanlike think tree, vanilla's lovin' job giver included, so its lovin' between lovers in bed stays whichever mod loads first. While Intimacy is active (`SRL_ModHooks`, by reflection, with no dependency):

- Lovers sharing a bed get this mod's own lovin' job instead of vanilla's, as vanilla's would give them nothing of Intimacy's.
- A pawn for whom Intimacy's `SexUtilities.CanEverDoLovin` is false (asexual and similar traits, hediffs such as inhumanized, an ideoligion against lovin', or too young) starts no lovin', and no one starts lovin' with it. Vanilla, and this mod without Intimacy, let asexual pawns have lovin' with their partners.
- At the end of every lovin', each pawn's Intimacy need rises once by `CommonChecks.intimacyFromLovin`, read when the lovin' ends.
- Pregnancy is left to `SexUtilities.DoPregnancy`, called once per pair, from the outcome of the pawn with the lower ID; this mod's own pregnancy roll isn't used.
- Each hook that can't be found, or fails, is turned off with a warning, and the diagnostic report says which.

Both mods use vanilla's lovin' cooldown (`mindState.canLovinTick`), so lovin' from one makes the other wait. This mod sets it with vanilla's own calculation, so Intimacy's lovin' frequency setting and stat don't apply to this mod's lovin', and neither does its recreation gain during lovin'.

Load order: Intimacy's removal of `JobGiver_DoLovin` fails if this mod's patch has already replaced it, and RimWorld then logs an error at startup. This mod's About.xml asks to load after Intimacy, which RimWorld's mod list and sorting tools follow.

Tested on 2026-12-08, with diagnostic logging on, using Same Room Lovin' v1.2.0 (built before its version number was raised from 1.1.1), Intimacy from its Workshop update of 2026-12-05 and Harmony mod 3.0.4.0 (library 3.0.0.0). One scenario, 15 checks, all passed with no errors logged:

- A shared double bed, a pair in separate beds (one of them carrying a contraceptive), a group of three, and an asexual pawn with its lover, each pawn's Intimacy need set to 35% first.
- Humanlike's think tree holds both lovin' givers: this mod's and Intimacy's `JobGiver_GetIntimacy`.
- Lovers sharing a bed get this mod's own lovin' job. The asexual pawn and its lover get no lovin' job in 40 tries each.
- Each pawn's Intimacy need rose by 0.2 exactly once, from this mod.
- `SexUtilities.DoPregnancy` ran once for each pair, group pairs included. The contraceptive was used up and its carrier's partner didn't get pregnant. With Intimacy's pregnancy chance setting raised, the other pairs did.
- After lovin', Intimacy's own check sees every pawn on cooldown.
- The diagnostic report says the hook is in use, and each outcome message gives the need before and after and the result of Intimacy's pregnancy roll.
- The same test on the v1.1.1 build fails 4 of the first 8 checks (no hook in the report; shared beds get vanilla's job; the asexual pawn gets lovin') and stops there, as lovin' doesn't run as expected.
- With this mod loaded before Intimacy (its `loadAfter` removed for the test), Intimacy's patch error appears at startup; the other 14 checks still pass, as Intimacy's own giver is still added.
- The regression scenarios without Intimacy still pass: Romance On The Rim 10 checks, `settings` 28 and `compat` 13.

### Way Better Romance

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2877731755>
- Source: <https://github.com/divineDerivative/WayBetterRomance> (read at commit 47b5c6b, "Update for 1.7", 2026-11-02; the Workshop copy tested has the same DLLs)
- Requires Harmony.

Its "Update for 1.7" adds 1.7 to its About.xml and nothing else: the repository has builds for 1.4 to 1.6 only, so RimWorld 1.7 loads the 1.6 build. Every vanilla method it patches for lovin' still exists in 1.7 with the same shape (checked against 1.7's `Assembly-CSharp.dll`); it loaded and patched on 1.7 without errors in the test below, but the rest of it, such as its hookups and dates themselves, wasn't tried.

These reach this mod's lovin' as well, because this mod calls the vanilla code they patch:

- its lovin' interval settings (a transpiler on `JobDriver_Lovin.GenerateRandomMinTicksToNextLovin`), for every lovin';
- its age rules for how often pawns have lovin' (on `LovePartnerRelationUtility.LovinMtbSinglePawnFactor`, which `GetLovinMtbHours` uses), in this mod's partner checks and lovin' chance;
- love relations that race mods add through it (postfixes on `IsLovePartnerRelation` and `LovePartnerRelationExists`), so those partners count;
- the asexual versions of the "got some lovin'" memory (a prefix on `MemoryThoughtHandler.TryGainMemory`);
- for lovers sharing a bed, its rules in vanilla's `JobGiver_DoLovin`, which this mod uses for them (while Intimacy is active, lovers sharing a bed get this mod's own job instead, and the hooks below cover them).

While it is active, this mod follows the rest itself (`SRL_ModHooks`, by reflection, with no dependency):

- Its prefix on `JobGiver_DoLovin.TryGiveJob` stops asexual pawns (its `SexualityUtility.IsAsexual`: vanilla's Asexual trait or one of its own ace traits) from starting lovin'. This mod's job giver asks the same, so an asexual pawn starts no lovin' in separate beds or groups either. An asexual lover who isn't sex-repulsed can still be asked, as with vanilla's lovin'.
- Its transpiler on the same method swaps vanilla's partner search for `RomanceUtilities.GetPartnerInMyBedForLovin`, which skips sex-repulsed partners (`SexualityUtility.SexRepulsed`: asexual, with its asexual rating below 20%). This mod's partner checks ask the same, for one partner and for each group member. Its patch on vanilla's `ThinkNode_ChancePerHour_Lovin` doesn't apply, as this mod replaces that node with its own; this mod's job giver leaves those partners out instead.
- Its hookups and dates never interrupt a pawn whose job is on its list `PawnAvailabilityExtensions.CantInterruptJobs`, where vanilla's `Lovin` is. This mod adds its own three lovin' jobs to that list at startup, so a hookup the player orders, a casual hookup or a date leaves this mod's lovin' alone too. Without that, they could end it at an hour the pawn's schedule allows recreation; during sleep hours a pawn counts as busy either way.
- Each check that can't be found, or fails, is turned off with a warning, and the diagnostic report says which.

With Intimacy active as well, Intimacy's rule comes first: asexual pawns get no lovin' at all, not even as partners. The diagnostic report then says that lovers sharing a bed get this mod's job (checked in a run of the `wbr` scenario with Intimacy added).

Its own casual hookups (`DoLovinCasual`) are separate jobs that this mod doesn't touch. Both mods use vanilla's lovin' cooldown, so lovin' from one makes the other wait.

Tested on 2026-12-08, with diagnostic logging on, using Same Room Lovin' v1.3.0 (built before its version number was raised from 1.2.0), Way Better Romance from the Workshop (its 1.6 build, which RimWorld 1.7 loads) and Harmony mod 3.0.4.0 (library 3.0.0.0). One scenario (`wbr`), 15 checks, all passed with no errors logged:

- Way Better Romance loaded with no errors, and its patches on `JobGiver_DoLovin.TryGiveJob` (prefix and transpiler), `JobDriver_Lovin.GenerateRandomMinTicksToNextLovin`, `MemoryThoughtHandler.TryGainMemory` and `LovePartnerRelationExists` were in place.
- In one room: a married pair in a double bed; an asexual pawn (asexual rating 0.9) and its lover; a pawn and its sex-repulsed lover (rating 0.1); and a pawn with three lovers, one of them sex-repulsed. Ace traits that the random pawns came with were removed first.
- The asexual pawns got no lovin' job in 40 tries each, and neither did the pawn whose only lover is sex-repulsed. The asexual pawn's lover got this mod's job with it.
- Group lovin' took the two lovers who aren't sex-repulsed and left the third out.
- The married pair got vanilla's `Lovin` job, from vanilla's job giver as Way Better Romance patches it.
- While lovin' ran, with every pawn's schedule set to Anything so that only the job counts, Way Better Romance's `Availability` gave `CantInterruptJob` for every pawn in lovin', in this mod's three jobs as in vanilla's.
- After lovin', the asexual pawn had Way Better Romance's `LovinAsexualPositive` memory instead of "got some lovin'", its lover had the usual one, and every lover was on cooldown.
- The diagnostic report says the hooks are in use, and each message about a pawn or partner ruled out names Way Better Romance's rule.
- The same test on the v1.2.0 build fails 6 of the first 11 checks (no hooks in the report; this mod's jobs not on its list; the asexual pawns and the pawn with a sex-repulsed lover get lovin'; the sex-repulsed lover joins the group) and stops there, as lovin' doesn't run as expected.
- The regression scenarios without Way Better Romance still pass, and their report says the hooks are not active: `single`, `group`, `fixes` 18 checks, `settings` 28, `compat` 13, the three think-tree scenarios, Romance On The Rim 10 and Intimacy 15.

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

## Incompatible

### Same Room Lovin' (1.5, 1.6) by MarximusMaximus

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3235762925>
- Source: <https://github.com/MarximusMaximus/rimworld-same-room-lovin>

The previous version, which this mod continues. Both add the same jobs and the same think-tree patch, so only one can run; About.xml marks it incompatible. See [Switching from the previous version](README.md#switching-from-the-previous-version).
