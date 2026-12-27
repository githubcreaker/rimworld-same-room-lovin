# Compatibility with other mods

The mods this mod keeps working with, or has been checked against, how each was checked, and with which versions. Workshop versions are those checked when each mod was tested.

How this mod meets other lovin' mods, in short:

- Lovers sharing a bed get vanilla's own lovin' job, from vanilla's own job giver, so mods that change either work for them as they do without this mod. The exception is Intimacy, which replaces vanilla's lovin' with its own: while it is active, lovers sharing a bed get this mod's own job as well. In a bed for three or more, such as Three in a Bed's or Polyamory Beds', vanilla's job giver decides only about the first of the pawn's lovers lying in the bed. While Harmony is loaded, this mod lists the lover it chose first while vanilla's job giver decides, so the job giver and every mod's patch on it decide about that lover. Without Harmony, this mod gives vanilla's job with the lover it chose when the first lover can't have lovin' now.
- Lovin' between separate beds and group lovin' use this mod's own jobs (`SRL_Lovin_Standard`, `SRL_Lovin_Group_Primary`, `SRL_Lovin_Group_Secondary`). Mods that change vanilla's lovin' job don't see those.
- Every lovin' ends with vanilla's own cooldown calculation (`JobDriver_Lovin.GenerateRandomMinTicksToNextLovin`), so mods that hook that apply to all of it.
- Where another mod adds something at the end of vanilla's lovin' through a method this mod can call, this mod calls it at the end of its own lovin' too (`SRL_ModHooks`, by reflection, with no dependency), so lovers in separate beds and groups get it as well. So far that is Romance On The Rim's Romance need; for every lovin' from this mod, Intimacy's rules for who can never have lovin', its Intimacy need and its pregnancy roll; and the Vanilla Expanded Framework's lovin' approaches (how long lovin' lasts, the lovin' toil and the effect at the end, such as ReSplice: Charmweavers' lovin' for hemogen).
- Where another mod's patch on vanilla's lovin' job giver decides who may start lovin' or be chosen for it, this mod's own job giver asks that mod's own checks too. So far that is Way Better Romance's rules for asexual and sex-repulsed pawns.

## Summary

| Mod | Package ID | 1.7 on the Workshop | Status | Steam | Source |
| --- | --- | --- | --- | --- | --- |
| Vanilla Races Expanded - Highmate | `vanillaracesexpanded.highmate` | Yes (tagged; RimWorld 1.7 loads its 1.6 folder) | Tested in-game; its Lovin' need, memories and psychic bonds work for all lovin', and its lovin' approaches through this mod's framework hook | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2995385834) | [GitHub](https://github.com/Vanilla-Expanded/VanillaRacesExpanded-Highmate) |
| Vanilla Expanded Framework | `OskarPotocki.VanillaFactionsExpanded.Core` | Yes | Tested in-game with Charmweavers and Highmate; its lovin' approaches apply to all lovin', in this mod's own jobs through this mod's hook | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013) | [GitHub](https://github.com/Vanilla-Expanded/VanillaExpandedFramework) |
| Harmony | `brrainz.harmony` | Yes | Optional; when loaded, this mod saves its lovin' jobs so that a save made during them loads without this mod (tested in-game, `removal` and `removal-load` scenarios), and in beds for three or more lists the lover it chose first while vanilla's job giver decides (`threeinabed`, `polyamory`). It also adds partner names to vanilla's job and tooltips to long lists in the standard pane (`partners`). Loaded in every compatibility test but `widebed`, which checks beds for three without it | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) | [GitHub](https://github.com/pardeike/HarmonyRimWorld) |
| ReSplice: Charmweavers | `ReSplice.XOTR.Charmweavers` | Yes (tagged; RimWorld 1.7 loads its 1.6 folder) | Tested in-game; its no-libido gene and lovin' for hemogen apply to all lovin', in separate beds and groups through this mod's hook; the thrall's lovin' thought only to shared beds | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3131996691) | [GitHub](https://github.com/Helixien/ReSplice-Charmweavers) |
| Yayo's Animation (Continued) | `com.yayo.yayoAni.continued` | No (1.6 at most; RimWorld 1.7 loads its 1.6 folder) | Tested in-game; animates lovin' in a shared bed only: lovers in separate beds and groups lie still, as without it | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2877292196) | [GitHub](https://github.com/DRA-Mods/Yayos-Animation) |
| Three in a Bed | `ToumanLin.ThreeInABed` | Yes | Tested in-game; in its beds with an extra sleeper, vanilla's lovin' job giver and mods' patches on it decide about the lover this mod chose, the extra sleeper included, and group lovin' works there | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3770414736) | In its Workshop copy (`Source` folder) |
| Polyamory Beds (Vanilla Edition) | `Meltup.PolyamoryBeds.Vanilla` | Yes | Tested in-game; XML only, beds for three, four and five; vanilla's lovin' job giver decides about the lover this mod chose, past other lovers ahead of it in the bed, while Harmony is loaded (without it, this mod gives vanilla's job with the lover it chose when the first lover can't have lovin' now), and group lovin' works there | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3276496684) | None (no code) |
| Romance On The Rim | `telardo.RomanceOnTheRim` | No (1.6 at most) | Tested in-game; Romance need from lovin' of every kind, separate beds and groups through this mod's hook | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2654432921) | None public |
| Intimacy - Friends n' Lovers | `LovelyDovey.Sex.WithEuterpe` | Yes (1.7 only) | Tested in-game; all of this mod's lovin', shared beds included, follows its rules, need and pregnancy roll through this mod's hooks; load this mod after it | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3498422643) | None public |
| Way Better Romance | `divineDerivative.Romance` | Yes (tagged; RimWorld 1.7 loads its 1.6 build) | Tested in-game; its cooldown, age and relation rules and asexual memories apply to all lovin'; this mod follows its asexual and sex-repulsion rules, and its hookups and dates leave this mod's lovin' alone, through this mod's hooks | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2877731755) | [GitHub](https://github.com/divineDerivative/WayBetterRomance) |
| RimHUD | `Jaxe.RimHUD` | Yes | [Tested in-game](#rimhud). Its Activity row has one line, omits the partner in vanilla's shared-bed job and can show a shortened list in its tooltip | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=1508850027) | [GitHub](https://github.com/Jaxe-Dev/RimHUD) |
| Same Room Lovin' (1.5, 1.6) | `marximus.SameRoomLovin` | No | Incompatible: this mod replaces it | [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3235762925) | [GitHub](https://github.com/MarximusMaximus/rimworld-same-room-lovin) |

## Tested in-game

### All of them together

The test scenario `allmods` (2026-12-09) loads every mod the other test scenarios load, which now means Harmony, the Vanilla Expanded Framework, Romance On The Rim, Way Better Romance, Intimacy, Highmate, Charmweavers, Yayo's Animation, Three in a Bed and Polyamory Beds (since 2026-12-10, when it passed again with all of them) at once, with every DLC, as in a game with many mods, checks that every one of them loaded, and runs the `reload` scenario's checks (11, and 12 since 2026-12-22, when it passed with all of them again): every hook is active, and the diagnostic report says the same after loading; lovers in a shared bed, in separate beds and in a group are saved and loaded during lovin' and carry on, each pair's lovin' keeping the partner it started with and the group the setting for what its members get from each other that it started with; a pawn's room check is logged again after loading; and in both rounds every lover gets Romance On The Rim's Romance need, Intimacy's need and Highmate's Lovin' need. An asexual pawn starts no lovin' after loading (Intimacy's rule, which this mod asks before Way Better Romance's). The added check breaks the hooks into Romance On The Rim and Way Better Romance on purpose, and each warning must say what that means with Intimacy active. The mods loaded with no errors, and none was logged during the run.

### Vanilla Races Expanded - Highmate

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2995385834>
- Source: <https://github.com/Vanilla-Expanded/VanillaRacesExpanded-Highmate>
- Requires Harmony, Vanilla Expanded Framework and Biotech.

Its About.xml lists 1.7, and its loadFolders.xml has RimWorld 1.7 load its 1.6 folder.

These reach all of this mod's lovin', because this mod calls the vanilla code they patch:

- The Lovin' need: Highmate refills it in a Harmony postfix on vanilla's cooldown calculation, which this mod calls at the end of every lovin'.
- Its perfect-body memories: its postfix on `MemoryThoughtHandler.TryGainMemory` replaces the lovin' memory of a pawn whose partner has the perfect-body gene with its own two. This mod gives the lovin' memory with the partner, as vanilla does.
- Its two lovin' approaches set the pair's pregnancy chance, through the Vanilla Expanded Framework's postfix on `PregnancyUtility.PregnancyChanceForPartners`, which this mod's pregnancy roll calls too: lovin' for pleasure sets it to 0, and psychic conception to 20, which makes the 5% roll certain. With Intimacy active, pregnancy is left to Intimacy's own roll (see [Intimacy - Friends n' Lovers](#intimacy---friends-n-lovers)), which checks for a contraceptive first and then rolls 5% of the same chance, scaled by its pregnancy chance setting: a contraceptive still prevents a pregnancy, and below 100% psychic conception's pregnancy isn't certain (tested in-game, see `highmate-intimacy` below).

Lovin' for pleasure also makes lovin' 125% as long, from the framework's patch inside vanilla's `JobDriver_Lovin`. In this mod's own lovin' jobs, for lovers in separate beds and in groups, this mod gives it through the framework's own methods (see [Vanilla Expanded Framework](#vanilla-expanded-framework)). Neither approach has an effect at the end of lovin' or a change to the lovin' toil.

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

Since 2026-12-08 the in-game tests repeat part of this (`python3 -I Tests/run.py game highmate`, skipped without Harmony, Highmate, the framework or Biotech): a save and reload during lovin' in a shared bed, in separate beds and in a group, after which every lover's Lovin' need refills, for the lovin' saved and loaded and for lovin' started after loading. It passed with Highmate at the same commit, e210aa4.

Tested again on 2026-12-08 with the Workshop copy, using Same Room Lovin' at commit dfae899 (released in v1.4.0), Highmate from its Workshop update of 2026-10-14 (the same DLL, defs and patches as commit e210aa4), the Vanilla Expanded Framework from its Workshop update of 2026-12-05 and Harmony mod 3.0.4.0 (library 3.0.0.0-rc.7). Three scenarios, all checks passed with no errors logged:

- `highmate` (7 checks): the save and reload above.
- `highmate-approaches` (10 checks), with diagnostic logging on, all in separate beds:
  - Highmate and the framework loaded with no errors. The diagnostic report lists both approaches for the framework hook, with how long lovin' lasts in use, and Highmate's postfix on vanilla's cooldown calculation.
  - A man and a woman set to lovin' for pleasure, a pair set to psychic conception (both pairs made again until their pregnancy chance without an approach was above 0; it was 0.857), a pawn with two lovers, one of them set to lovin' for pleasure, and a pair where one has the perfect-body gene. Each got this mod's lovin' job, and the pawn with two lovers its group lovin' with both. The pawns had the genes the approaches ask for in the social tab.
  - With the base duration of this mod's lovin' fixed at 1,000 ticks (a patch in the test), the pair set to lovin' for pleasure and the group lasted 1,250 ticks, and the other two pairs 1,000. The start messages say 125% as long.
  - The pair set to lovin' for pleasure had a pregnancy chance of 0 with it, and both outcome messages give the roll as 0%; the woman wasn't pregnant.
  - The pair set to psychic conception had a chance of 20; both outcome messages give the roll as 100% and pregnant, and the woman had one pregnancy (as in vanilla, where each partner rolls too, the second pregnancy merges into the first). Their psychic bonding gene bonded them to each other.
  - The partner of the pawn with the perfect body got Highmate's two memories about it instead of the lovin' memory; the pawn with the perfect body, and every other lover, got the lovin' memory about each partner, the group's two lovers about each other too.
  - A build whose lovin' ignores the approach's duration fails only the duration check.
  - After a review, the pregnancy check now needs both outcome messages and exactly one pregnancy, and the memory check the group's two lovers about each other (run again on 2026-12-08: 10 checks passed). A build that skips the second partner's pregnancy roll fails only the psychic conception check, and one that gives group members who aren't lovers nothing fails only the memory check.
- `highmate-intimacy` (6 checks), run on 2026-12-08 with Intimacy from its Workshop update of 2026-12-05 loaded too, and diagnostic logging on:
  - Two pairs set to psychic conception had this mod's lovin' in separate beds, with Intimacy's pregnancy chance setting at 25%. Both pairs' chance was 20, and this mod left pregnancy to Intimacy's roll.
  - The pair carrying a contraceptive used it up, and the woman wasn't pregnant.
  - For the other pair, Intimacy logged one roll of 25% (5% of 20, scaled by its setting).
  - A build that rolls its own pregnancy instead of leaving it to Intimacy fails both of those checks.
  - A review pointed out that the game folds a message identical to the one before it into a single log entry, so counting entries would take two identical rolls for one. The checks now also count the calls to Intimacy's roll for each pair (once each), and the roll check counts the logged rolls with each entry's repeats. Run again on 2026-12-08: 6 checks passed. A build that calls Intimacy's roll twice fails only the roll check: its two logged rolls were folded into one entry.

### Romance On The Rim

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2654432921>
- Source: not public; read from its decompiled DLL (version 1.6.1.0, Workshop update of 2025-09-24)
- Requires Harmony.

Not updated for 1.7: its supported versions stop at 1.6. RimWorld 1.7 still loads its 1.6 folder, the newest version its LoadFolders.xml lists, and every method it patches still exists, by name, in 1.7.

Its one hook on lovin' is a transpiler on the end of vanilla's `JobDriver_Lovin` (the compiler-generated `<MakeNewToils>b__12_4`, unchanged in 1.7) that adds 0.5 to its Romance need right after the lovin' mood memory. Lovers sharing a bed get that from Romance On The Rim itself. For lovin' between separate beds and group lovin', and while Intimacy is active for lovers sharing a bed too (they then get this mod's job), this mod calls Romance On The Rim's own `RomanceUtility.TryAffectRomanceNeedLevelForPawn(Pawn, float)` with 0.5 at the end of its own lovin', once per pawn, as vanilla's lovin' does (`SRL_ModHooks`). The call goes through reflection, so this mod needs no dependency and does nothing while Romance On The Rim isn't active; if the method is missing or fails, it logs a warning and turns the hook off. Its other patches (relationships, romance and breakup interactions, quests, the social tab) don't touch lovin'.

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

This mod's patch replaces vanilla's lovin' node for pawns lying in bed (`ThinkNode_ChancePerHour_Lovin`, which holds vanilla's lovin' job giver) in the Humanlike think tree. Intimacy removes only the job giver inside that node, so this mod's lovin' between lovers in bed stays whichever mod loads first. While Intimacy is active (`SRL_ModHooks`, by reflection, with no dependency):

- Lovers sharing a bed get this mod's own lovin' job instead of vanilla's, as vanilla's would give them nothing of Intimacy's.
- A pawn for whom Intimacy's `SexUtilities.CanEverDoLovin` is false (asexual and similar traits, hediffs such as inhumanized, an ideoligion against lovin', or too young) starts no lovin', and no one starts lovin' with it. Vanilla, and this mod without Intimacy, let asexual pawns have lovin' with their partners.
- At the end of every lovin', each pawn's Intimacy need rises once by `CommonChecks.intimacyFromLovin`, read when the lovin' ends.
- Pregnancy is left to `SexUtilities.DoPregnancy`, called once per pair, from the outcome of the pawn with the lower ID; this mod's own pregnancy roll isn't used.
- This mod's three lovin' jobs are added to `SexUtilities.lovinJobs`, Intimacy's list of jobs that count as lovin' going on. A seduction the player orders, and Intimacy's social activities, check only that list, so they now leave pawns in this mod's lovin' alone. Intimacy's own AI already did, as this mod's jobs can't be casually interrupted.
- Each hook that can't be found, or fails, is turned off with a warning, and the diagnostic report says which.
- While "Prepare to remove this mod" is on, lovers sharing a bed get no lovin' from this mod either, since theirs would be this mod's job. Intimacy's own lovin' goes on.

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

### ReSplice: Charmweavers

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3131996691>
- Source: <https://github.com/Helixien/ReSplice-Charmweavers> (read from its decompiled Workshop DLL, `ReSpliceCharmweavers.dll`, mod version 2.0-Mantis-rev8, Workshop update of 2026-10-29)
- Requires Harmony, Vanilla Expanded Framework and Biotech.

Its About.xml lists 1.7, and its loadFolders.xml has RimWorld 1.7 load its 1.6 folder.

These reach all of this mod's lovin', because this mod calls the vanilla code they patch:

- Its no-libido gene (`RS_Libido_None`): a postfix on `LovePartnerRelationUtility.GetLovinMtbHours` gives no lovin' chance when either pawn has the gene, and this mod counts a partner for lovin' only when that chance is above 0. So a pawn without libido starts no lovin' and isn't asked, in a shared bed, in separate beds or in a group. For a shared bed, its postfix on vanilla's `JobGiver_DoLovin.TryGiveJob` also stops it.
- Thralls' lovin' chance (postfixes on `LovinMtbSinglePawnFactor` and `Pawn_RelationsTracker.SecondaryLovinChanceFactor`), through the same `GetLovinMtbHours`. Not tested.
- Lovin' for hemogen's lower pregnancy chance (half): the Vanilla Expanded Framework's postfix on `PregnancyUtility.PregnancyChanceForPartners`, which this mod's pregnancy roll calls too.

Lovin' for hemogen's other effects come from the framework's patches inside vanilla's `JobDriver_Lovin`, so lovers sharing a bed get them from the framework itself. In this mod's own lovin' jobs, for lovers in separate beds and in groups, and while Intimacy is active for lovers sharing a bed too, this mod gives them through the framework's own methods (see [Vanilla Expanded Framework](#vanilla-expanded-framework)):

- The feeding at the end of lovin': the charmweaver gains hemogen and its partner gets blood loss. In a group, the charmweaver feeds on each lover set to lovin' for hemogen.
- The longer lovin' (110% as long). Group lovin' lasts as long as the longest approach among the starter's partners makes it.
- The feeding effect shown during lovin', except for a group's starter and between two partners who joined a group. They still feed at the end of lovin', without the effect.

The thrall's lovin' memory with its master (`RS_GotSomeLovinThrall`, from Charmweavers' own transpiler on the end of vanilla's lovin') applies only to lovers sharing a bed, going by its source code: in separate beds and groups, thralls get the usual lovin' memory. Group lovin' (5% chance by default) can also take the place of a shared bed's lovin', and the thrall then doesn't get it either. Nor does it while Intimacy is active, as lovers sharing a bed then get this mod's own lovin' job too (see [Intimacy](#intimacy---friends-n-lovers)).

Tested on 2026-12-08, with diagnostic logging on, using Same Room Lovin' with the framework hook (commit f6a6b1e and the review fixes after it, released in v1.4.0), Charmweavers 2.0-Mantis-rev8, the Vanilla Expanded Framework from its Workshop update of 2026-12-05 and Harmony mod 3.0.4.0 (library 3.0.0.0). One scenario (`charmweavers`), 16 checks, all passed with no errors logged:

- Charmweavers and the framework loaded with no errors. The diagnostic report lists Charmweavers' patches on `GetLovinMtbHours`, `LovinMtbSinglePawnFactor`, `SecondaryLovinChanceFactor`, `JobGiver_DoLovin.TryGiveJob` and the end of vanilla's lovin', and the framework's on vanilla's lovin' job and cooldown. Its line for the framework says the hook is in use, with lovin' for hemogen loaded.
- A pawn with the no-libido gene and its spouse sharing a double bed, and another with its lover in separate beds: none of the four got a lovin' job in 40 tries.
- Group lovin' at 100% chance, from a pawn with two lovers, one of them without libido: only the other one joined. Since a review on 2026-12-08, group lovin' needs two partners who can join, so the two now get this mod's lovin' job for a pair instead (run again: 16 checks passed).
- A charmweaver and its spouse sharing a double bed and another charmweaver and its lover in separate beds, both pairs set to lovin' for hemogen, a third charmweaver with two lovers in separate beds, one of them set to it, and a pawn with two lovers in separate beds, a fourth charmweaver and another pawn, who are lovers set to lovin' for hemogen too; each charmweaver at 30% hemogen. The pair in separate beds was made again until their pregnancy chance without the approach was above 0. The first pair got vanilla's `Lovin` job, the second this mod's, the third charmweaver this mod's group lovin' with both lovers, and the pawn with the fourth charmweaver as a lover group lovin' with both of its lovers.
- During lovin', the lovin' toil of the charmweaver in separate beds had the feeding effect added, and its partner's didn't. In the group the fourth charmweaver joined, her toil had no feeding effect, as its first target is the starter, not her partner.
- With the base duration of this mod's lovin' fixed at 1,000 ticks (a patch in the test), its lovin' and group lovin' were set to last 1,100 ticks, and the fourth charmweaver's group, whose starter has no approach with its lovers, 1,000. Their start messages say 110% as long.
- After lovin', each charmweaver had gained hemogen (0.300 to about 0.39) and its partner had blood loss (about 0.22): in the shared bed, in separate beds, in the group (where the lover not set to lovin' for hemogen had none), and between the two lovers who joined the other group (where the starter had none). This mod's outcome messages name the approach.
- A lovin' approach of the test's own, whose code always fails, set for a pair in separate beds whose lovin' started and ended first: its change to the lovin' toil and its effect at the end of lovin' each failed once, with one warning each, and only that approach was turned off. Lovin' for hemogen still changed the toil and fed every charmweaver afterward. The outcome messages say the approach failed, and the diagnostic report, now logged as a warning, names it.
- A fifth charmweaver started group lovin' with two lovers in separate beds: the first set to a second approach that always fails, the second to lovin' for hemogen. That approach failed for the first time in the group's outcomes, with one warning, and the next lover was still fed in the same call (blood loss 0.218; the charmweaver's hemogen went from 0.300 to 0.394).
- The pair in separate beds had half the pregnancy chance they have without the approach (0.857 and 0.429), and this mod's outcome message gave its roll as 5% of that (2.1%).
- On the hook's first build (commit f6a6b1e), where one failing approach turned off every approach, the same test fails the checks for the feeding effect, the feeding in separate beds, in the group and between the joining lovers, and the failing approach. A build whose lovin' ignores the approach's duration fails the duration check, and one that gives a joining partner's toil the approach with every other member fails the check between the joining lovers. A build that stops at the first failing approach in a call fails only the check with the fifth charmweaver's group. With the scenario's first 13 checks, the build without the hook (commit 323de45) failed the checks for the report line, the feeding effect, the feeding in separate beds and in the group, and the longer lovin', and a build whose room check ignores the lovin' chance failed the no-libido checks for separate beds and groups.

Since 2026-12-10 (commit b43656c) the `charmweavers` scenario also gives test approaches duration factors of 0, -1, NaN and infinity. Each is ignored, with one warning, while lovin' for hemogen's factor still counts beside it, and the diagnostic report names them (17 checks).

### Vanilla Expanded Framework

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013>
- Source: <https://github.com/Vanilla-Expanded/VanillaExpandedFramework>
- Requires Harmony.

Required by Highmate and Charmweavers, and loaded in both tests. Its lovin' approaches, pregnancy approaches that other mods add (Charmweavers' lovin' for hemogen, Highmate's psychic conception and lovin' for pleasure), change vanilla's lovin':

- Their pregnancy chance (for a man and a woman, set outright or as a factor of the usual chance) is a postfix on `PregnancyUtility.PregnancyChanceForPartners`, which this mod's pregnancy roll calls too, so it applies to all lovin'.
- How long lovin' lasts (`lovinDurationMultiplier`), a change to the lovin' toil (`PregnancyApproachWorker.ModifyLovinToil`) and an effect at the end of lovin' (`PostLovinEffect`) are transpilers inside vanilla's `JobDriver_Lovin`, so lovers sharing a bed get them from the framework itself (while Intimacy is active, lovers sharing a bed get this mod's own job instead, and it gives them these too).

In its own lovin' jobs, this mod gives those three itself (`SRL_ModHooks`, by reflection, with no dependency; it does nothing while the framework isn't active):

- It reads each pair's approach where the framework keeps it (`GetAdditionalPregnancyApproachData`).
- Lovin' lasts as long as the approach makes it. Group lovin' lasts as long as the longest approach among the starter's partners makes it. An approach whose duration factor isn't a number above 0, as only a broken one could have, is ignored, with one warning, and the diagnostic report names it.
- Each pawn's lovin' toil gets the approach's change with the partner that is its job's first target, as approaches aim the change there: the partner in lovin' between two pawns, the starter for a partner who joined a group. A group's starter, whose first target is its bed, gets none, and neither does an approach between two partners who joined a group. Their effect at the end of lovin' still applies.
- At the end of lovin', each pawn gets the approach's effect with each partner it gets the full outcome with, as each side of vanilla's lovin' does.
- Each part that can't be found is turned off with a warning. When an approach's own code fails, only that approach's toil change or effect at the end of lovin' is turned off, with a warning; the other approaches still apply. The diagnostic report lists the approaches loaded, says which parts are in use and names any approach turned off, and outcome messages name the approaches that applied.

Highmate's two approaches have no effect at the end of lovin' and no change to the toil, so of these, only lovin' for pleasure's longer lovin' (125% as long) reaches this mod's own jobs through the hook.

Its `VEF_MTBLovinFactor` stat is a postfix on vanilla's cooldown calculation, so it applies to all lovin'.

Tested in-game with Charmweavers' lovin' for hemogen (see [ReSplice: Charmweavers](#resplice-charmweavers)) and Highmate's two approaches (see [Vanilla Races Expanded - Highmate](#vanilla-races-expanded---highmate)).

### Yayo's Animation (Continued)

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2877292196>
- Source: <https://github.com/DRA-Mods/Yayos-Animation> (read from the `Source` folder of its Workshop copy, Workshop update of 2026-03-04)
- Requires Harmony.

Its About.xml lists versions up to 1.6, and it has no 1.7 folder, so RimWorld 1.7 loads its 1.6 folder and marks it as made for an older version. Its author wrote on its Workshop page on 2026-12-04 that it still works in 1.7, and that a remake for 1.7 is coming.

It animates pawns as they are drawn (a prefix on `PawnRenderer.ParallelGetPreRenderResults`) and picks the animation by the name of the pawn's current job. Its lovin' animation is for vanilla's job, `Lovin` (and `VSIE_OneStandLovin` from Vanilla Social Interactions Expanded): the pawn turns toward its partner in bed and moves. So:

- Lovers sharing a bed get vanilla's lovin' job, and with it Yayo's animation. While Intimacy is active, they get this mod's job instead, so no animation (not tested with Intimacy loaded).
- Lovin' between separate beds and group lovin' are this mod's jobs (`SRL_Lovin_Standard`, `SRL_Lovin_Group_Primary`, `SRL_Lovin_Group_Secondary`), which Yayo's has no animation for. The pawns lie still in their beds with heart motes, as without Yayo's. Nor does its sleeping animation apply, which is for vanilla's `LayDown` job.
- It changes only how pawns are drawn: this mod's lovin' and its outcome are the same with it.

Yayo's keeps its list of job names in its own code, so another mod can't add its jobs to the lovin' animation without patching Yayo's.

Tested on 2026-12-08, using Same Room Lovin' at commit ac10fbf (released in v1.4.0), Yayo's Animation (Continued) from its Workshop update of 2026-03-04 with its default settings, and Harmony mod 3.0.4.0 (library 3.0.0.0-rc.7). One scenario (`yayo`), 6 checks, all passed with no errors logged. It always draws, offscreen unless the runner is given `--window`: a headless game draws no pawns, so Yayo's never runs there.

- Yayo's loaded, with its prefix on `PawnRenderer.ParallelGetPreRenderResults`, and its lovin' and job animations on.
- A married couple sharing a double bed, a pair of lovers in separate beds and a pawn with two lovers in separate beds, with the camera on them: the couple got vanilla's `Lovin` job, the pair this mod's lovin' job, and the third pawn this mod's group lovin' with both lovers.
- For 180 frames at normal speed, the test read what Yayo's worked out for each pawn as it was drawn (`PawnDataUtility.GetData`). Both pawns in the shared bed faced each other and moved in every frame: 73 poses, tilted up to 10° and shifted up to 0.18 cells. For the five pawns in this mod's jobs, Yayo's had each job's name and left them as the game draws them: no turn, tilt or shift in any frame.
- The test also recorded what reached the renderer: the body's matrix and facing in each call to `PawnRenderer.RenderPawnInternal`, compared with vanilla's own pose for the pawn in its bed (vanilla's methods without anyone's patches) plus Yayo's offsets at that moment. Two reviews asked for this, after Yayo's data kept changing with its postfixes that apply the pose removed. Run again on 2026-12-08 with those checks: each pawn in the shared bed was drawn 179 times in 80 poses, every one vanilla's pose plus Yayo's offsets, shifted across about 0.2 cells and turned through about 10°, looking at its partner. Each pawn in this mod's jobs was drawn in one pose, vanilla's own, with vanilla's facing. Builds of the test that remove Yayo's postfix on `PawnRenderer.GetBodyPos` or on `BodyAngle`, or turn both partners east, fail only the animation check; ones that tilt this mod's pawns by 35° or shift them by 0.3 cells fail only the check that they lie still.
- A third review pointed out that Yayo's lovin' animation repeats every 360 ticks and tilts the pawn only in the first 160 of them, so 180 frames could catch the shift without the tilt. The test now samples a whole cycle, counted in game ticks. Run again on 2026-12-08: 359 frames over 360 ticks, with each pawn in the shared bed drawn 358 times in 148 poses, shifted across 0.198 cells and turned through 10.0°, and the pawns in this mod's jobs lying still as before. The five builds above still fail only their own check.
- A fourth review found that the group roll could still take a couple alone in a shared bed out of vanilla's job: at the default 5% group chance, 13 of 200 tries gave them this mod's group job with one partner, which Yayo's doesn't animate. Group lovin' with only one partner who can join is now lovin' for a pair, vanilla's job in a shared bed, and the test gives the couple their job at a group chance of 100%. Run again on 2026-12-08: 6 checks passed. A build that still makes a group of one fails the check that the jobs were given as expected.
- Every lover got the lovin' memory when lovin' ended.

### Three in a Bed

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3770414736>
- Source: the `Source` folder of its Workshop copy (version 1.4, Workshop update of 2026-12-10)
- Requires Harmony.

Its About.xml lists 1.6 and 1.7, and it has a 1.7 folder.

It adds a toggle to humanlike beds at least two spots wide and two cells deep that lets one more pawn sleep between each two of the bed's spots, so a double bed holds three, the third on a spot at the bed's foot. It patches the bed's count of sleeping spots and where they are, so the game's own code, and this mod's, finds the extra sleeper in the bed like the others. The extra spots come after the bed's own in the bed's list of spots. Its other features (a command to arrange who sleeps where, pets at the foot of the bed, a memory for children who slept with their parents) don't touch lovin'.

Vanilla's lovin' job giver decides only about the first of a pawn's lovers lying in its bed, in the order of the bed's spots, which in a bed for three may not be the lover this mod chose. With Three in a Bed, the extra sleeper comes last, so the two on the bed's own spots decided for it. Before 2026-12-10, a pawn whose first lover in the bed couldn't have lovin' got none with another lover there who could, and a mod's patch on the job giver judged the first lover, not the one this mod chose. So, since 2026-12-10 (in v1.5.0):

- While Harmony is loaded, which Three in a Bed requires, the bed lists the lover this mod chose first among its occupants, only while this mod asks vanilla's job giver about the pawn. Vanilla's job giver, Way Better Romance's replacement for its choice of lover (which reads the same list), and every mod's patch on the job giver then decide about the lover this mod chose, and whatever they decide stands. A patch on the job giver that asks this mod about another pawn meanwhile gets that pawn's chosen lover listed first in its bed too. Should a mod's patch still give the job with another lover, the pawn gets that same job, turned to the lover this mod chose, so whatever the patch set on it stays. This mod turns the job only once all the patches have run, so a later patch that checked that job judged the other lover, not the chosen one. The guarantee holds for patches that judge the lover the job giver decided about, not for those that check a job another patch replaced.
- Without Harmony, no mod can patch the job giver, so it gives no job only for vanilla's own reasons. When it gives none because the lover it decided about is another one who can't have lovin' with the pawn now by this mod's own rules, such as one on lovin' cooldown or reserved, the pawn gets vanilla's lovin' job with the lover this mod chose. A job it gives with another lover is turned to the chosen one. This is for beds for three that a mod adds with XML alone.

The same goes for any mod's beds for three or more. The diagnostic report's line "Beds for three or more" says which of the two is in use, or that the listing failed.

With Ideology, Three in a Bed lets two pawns married to the same pawn, but not to each other, share its bed under a "spouse only" precept. This mod's Ideoligions setting, when it follows bed sharing, still keeps the two out of the same group lovin' while group members get the full outcome from each other (the default group outcome setting), as they would then have lovin' with each other. With the other two group outcome settings, they can join. Read from both mods' code, not tested in-game.

Tested on 2026-12-10, using Same Room Lovin' with this change (on top of commit b43656c), Three in a Bed 1.4 from its Workshop update of 2026-12-10, and Harmony. Two scenarios, `threeinabed` (18 checks) and `widebed` (10 checks, without Harmony), all passed with no errors logged.

- Two double beds with Three in a Bed's extra sleeper switched on, each claimed in turn by three lovers. Each bed has three sleeping spots, the third pawn lies on the extra spot, last in the bed's list, and vanilla's job giver decides about the second pawn for the first and about the first for the third when this mod isn't asking. After all the checks, the beds list their occupants in that order again.
- With the lover vanilla's job giver would decide about on lovin' cooldown, vanilla's job giver gave its own lovin' job with the other lover in 20 tries out of 20, and the pawn got that job, with the extra sleeper both starting lovin' and chosen for it.
- The same with that lover ruled out by another mod's check (a test check through `SameRoomLovinAPI`) or starving, so with no lovin' chance, with a test patch on vanilla's job giver that stops its job with that lover, as Charmweavers' does for a partner without libido. The patch never saw that lover.
- With a test patch that stops the pawn's own lovin', as another mod's rule might, the pawn got no job in 20 tries or more, asked until each lover had been chosen, and vanilla's job giver decided each time about the lover this mod chose (since v1.5.2 with the game's debug setting for always lovin' on, which gives both lovers the same chance, as this mod now picks a lover by its chance). The same with the first lover ruled out, so the chosen lover was always the other one.
- With a test patch that stops vanilla's job with the lover this mod chose, the pawn got no job in 20 tries. The same with a test patch on the bed's list of occupants that rebuilds it in the order the pawns claimed the bed, written as a postfix returning the list, which Harmony runs after every postfix that returns nothing.
- With the test patch asking this mod about a pawn in the other bed while vanilla's job giver was asked about the first pawn, with that pawn's first lover ruled out and the patch stopping vanilla's job with its other lover, the pawn asked about from within the patch got no job in 20 tries, and vanilla's job giver decided each time about the lover this mod chose for it. The first pawn got vanilla's own job with the lover this mod chose for it.
- With a test patch that gives a job with the first lover in place of vanilla's, with a field set, the pawn got that same job, turned to the lover this mod chose, with the field kept.
- The diagnostic report's line says the chosen lover is listed first.
- Vanilla's lovin' between the first pawn and the extra sleeper ran with the extra sleeper on its spot. The two remembered lovin' with each other, and the third lover remembered none. Group lovin' started by the first pawn in the other bed, with the other two, ran, and each of the three remembered lovin' with the other two.
- Without Harmony (`widebed`), in beds three spots wide from a test mod: with the first lover on lovin' cooldown, the pawn got vanilla's lovin' job with the other lover from this mod in 20 tries out of 20, with the pawn on the third spot both starting lovin' and chosen for it. With the first lover ruled out by the test check, vanilla's job with it was turned to the other lover. The report's line says Harmony isn't loaded, and lovin' and group lovin' in such a bed ran as with Three in a Bed.
- Mutants: the build before this change (commit b43656c) fails 11 of the `threeinabed` checks and 4 of the `widebed` checks. A build without the listing fails the 9 checks where the first lover is out or a patch stops a job, and passes the one with a patch giving its own job. A build that also gives the job itself when Harmony is loaded fails only the four checks of a patch stopping the starting pawn's lovin' or the job with the chosen lover when the first lover is ruled out, with and without the list patch, and from within the patch. A build that lists the chosen lover first from a postfix returning nothing fails only the check with the list patch, and one that doesn't list it for a pawn asked about from within a patch fails only that check; a build with neither fails both. A build that makes a new job instead of turning the one it got, and one that doesn't turn it at all, fail only the check of a patch giving its own job. In `widebed`, the second fails only its check of turning vanilla's job, and then the run stops, as the pair's job is with the wrong lover.

### Polyamory Beds (Vanilla Edition)

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3276496684>
- Source: none, as it has no code; its defs and patches are in its Workshop copy
- Requires nothing.

Its About.xml lists 1.1 to 1.7, and it has a 1.7 folder.

Without Ideology, it logs one red error at startup, from its own patch for its slab beds. That patch is marked as needing Ideology, but RimWorld 1.7 doesn't read that mark on a patch, so the patch runs anyway and stops at the missing slab double bed. The error comes with or without this mod, as a review run on 2026-12-10 found with Polyamory Beds loaded on its own, and does no harm, as the rest of that patch only concerns its slab beds, which the game leaves out without Ideology.

It adds, with XML alone, sleeping spots and bedrolls for three and four, beds and royal beds for three and four, a royal bed for five, and, with Ideology, slab beds for three and four. Each is one of vanilla's beds, three, four or five cells wide, and the game gives a bed one sleeping spot per cell across, in order. Its patches only make vanilla's double bedroll, royal bed and slab double bed into bases for its own beds, set the order of beds in the build menu, let its beds stand in for double and royal beds in Royalty's bedroom requirements, and add its slab beds to an Ideology meme's buildings.

As in Three in a Bed's beds, vanilla's lovin' job giver decides only about the first of a pawn's lovers lying in the bed, here one of up to four. This mod handles that the same way for any bed for three or more, as the Three in a Bed section above describes. While Harmony is loaded, the bed lists the lover this mod chose first while vanilla's job giver decides. Without Harmony, the pawn gets vanilla's job with the lover this mod chose when the first lover can't have lovin' now. Before 2026-12-10, a pawn whose first lover in the bed was on lovin' cooldown got no lovin' with another lover there who was free, as the test below shows for the build before that change. This mod's own lovin' between separate beds leaves each pawn in its own bed, so the width of a bed doesn't matter to it.

With Ideology, under a "spouse only" precept, two pawns married to the same pawn but not to each other can't share one of its beds. That is vanilla's rule, as its description says, and this mod doesn't change it. Three in a Bed, when also loaded, adds its extra sleepers to these beds too (a quad bed then has seven spots), and in a bed with them switched on it lets two such pawns share the bed. With them switched off, vanilla's rule applies again. A review probe on 2026-12-10 switched one quad bed's extra sleepers off, on and off, and the third spouse was refused, let in and refused. This mod's Ideoligions setting then treats such pawns as the Three in a Bed section above describes.

Tested on 2026-12-10, using Same Room Lovin' at commit dbc0c40, Polyamory Beds from its Workshop copy of 2026-12-10, and Harmony, with every DLC. The scenario `polyamory` (12 checks) passed twice with no errors logged. After a review's fixes the same day, it passed again with every DLC and without Ideology, where Polyamory Beds' own startup error is expected and set aside, and `allmods` passed without Ideology too.

- Each of its beds, the slab beds included, is a vanilla bed (`Building_Bed`) with three, four or five sleeping spots.
- Four lovers claimed its quad bed in turn and lay on its four spots in that order, so vanilla's job giver decides about the second for the first, and about the first for the fourth, when this mod isn't asking.
- With the second and third lovers on lovin' cooldown, or ruled out by another mod's check (a test check through `SameRoomLovinAPI`), the first pawn got vanilla's own lovin' job with the lover on the last spot in 20 tries out of 20, and no job was turned from another lover. The pawn on the last spot, with the first two on cooldown, got vanilla's own job with the third in 20 tries out of 20.
- With no one on cooldown, the first pawn got vanilla's own job with whichever of its three lovers this mod chose, 8, 11 and 11 times in 30 tries. The check asks until this mod has chosen each lover, at least 30 and at most 300 times, so its random choice can't fail it by chance (after 30 tries one lover is still left out in about 1 run in 64,000). With the random state a review forced (seed 35984), which left one lover out of the first 30 choices, that lover came on the 31st try. Since v1.5.2 this mod picks a lover by its chance of lovin', which vanilla's rules can make hundreds of times smaller for one lover than for another, so the check turns on the game's debug setting for always lovin', which gives every lover the same chance.
- The diagnostic report's line says the chosen lover is listed first.
- Vanilla's lovin' between the first pawn and the lover on the last spot ran, and only those two remembered lovin'. Group lovin' of five in its royal bed for five ran, and each of the five remembered lovin' with the other four.
- Mutants: the build before the change for beds for three or more (commit b43656c) fails the four lovin' checks and the report line's, a pawn with its first two lovers on cooldown getting no job at all. A build without the listing fails the same four lovin' checks. A build that always chooses the first free lover fails only the check that each lover is chosen, after 300 tries, and in `threeinabed` only the check that a patch stopping the pawn's lovin' sees each lover chosen.
- The scenario with every supported mod loaded at once (`allmods`) loads it too, alongside Three in a Bed, and passed with no errors logged.

### RimHUD

RimHUD replaces the standard inspection pane. Its Activity row reads the job directly and has room for one line. It shows names for pairs in separate beds and for groups. Vanilla's shared-bed job still reads "Lovin'". This mod makes no changes to RimHUD.

When the row ends in an ellipsis, hover over it to read the whole job report. If that report already ends in a count, RimHUD's tooltip keeps the count. The [standard inspection pane with Harmony](#harmony) puts all the names in the tooltip, subject to the height of the screen.

[RimHUD's guide for mod authors](https://github.com/Jaxe-Dev/RimHUD/wiki#rimhudcustomvaluedef) explains how to add a separate widget with its own tooltip. It gives no way to change the tooltip on the existing [Activity row](https://github.com/Jaxe-Dev/RimHUD/blob/v1.18.0/source/Interface/Hud/Models/Values/ActivityValue.cs).

Tested separately from `allmods` with the Workshop copy of RimHUD 1.18.0, its default docked layout and Harmony on RimWorld 1.7.5041. With Core alone and again with all five expansions, `api` passed all 24 checks and `large-save` passed all 7. In two groups of 40, the starters' tooltips listed 19 names and "20 others" in one colony and 18 names and "21 others" in the other. A joining pawn saw the starter's name and never its own. The number that fits varies with the names and layout.

## Loaded in tests

### Harmony

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077>
- Source: <https://github.com/pardeike/HarmonyRimWorld>

This mod doesn't need Harmony, and it patches the Humanlike think tree with XML. When Harmony is loaded, it uses it for three optional patches. It saves its lovin' jobs so that a save made during them loads without this mod (`removal`, `removal-load`). In a bed for three or more it lists the lover it chose first while vanilla's job giver decides (`threeinabed`, `polyamory`). The `widebed` test checks the fallback without Harmony.

The third patch adds partner names to vanilla's shared-bed job and a tooltip to shortened lists in the inspection pane (`partners`). It measures the job and any duty on the same line together. It runs at Harmony's last priority so it can account for earlier changes to the pane width. A tab that reads the job while RimWorld checks which tabs to show gets the ordinary report, without a second width check.

If another mod replaces the pane and skips `InspectPaneFiller.DrawInspectString`, the tooltip and the shared-bed change won't appear. The same can happen if a mod changes the wording or wraps the job in formatting tags. This mod's own job reports still include the names, just as they do without Harmony. They use the pane width RimWorld reports or, if unavailable, the standard six-tab width. A replacement pane or a patch that changes the width afterward may wrap that text differently.

RimWorld's tooltip doesn't scroll. In a group of 150 on a 1280 × 800 screen, all 149 partners' generated names fit. With 13-character nicknames, the tooltip was 1,214 pixels tall and the first 52 names were above the screen.

Diagnostic logging lists every mod's Harmony patches on lovin' code, found by reflection, and says which of this mod's patches are in use. Most compatibility tests load Harmony, since the mods they test, or the test harness's stand-in patches, need it.

## Incompatible

### Same Room Lovin' (1.5, 1.6) by MarximusMaximus

- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3235762925>
- Source: <https://github.com/MarximusMaximus/rimworld-same-room-lovin>

The previous version, which this mod continues. Both add the same jobs and patch the same place in the think tree, so only one can run; About.xml marks it incompatible. See [Switching from the previous version](README.md#switching-from-the-previous-version).
