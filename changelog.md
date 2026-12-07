# v1.0.4 - RimWorld 1.7 Update
**Changes**
 - added support for 1.7 (Waylith engine)
 - new 1.7 folder with a DLL rebuilt for .NET 10 against the 1.7 game assemblies; the 1.5 and 1.6 DLLs are unchanged
 - converted the project to SDK style; it now builds straight into 1.7/Assemblies
 - removed the "SRL single" debug messages that were written to the log on every lovin' attempt (1.7 DLL only)

**Fixes** (1.7 only; the 1.5 and 1.6 folders are unchanged)
 - saving during group lovin' no longer causes errors when the save is loaded: the group is now stored in the saved jobs instead of an unsaved world component
 - lovin' jobs can no longer be paused and resumed later (as in vanilla), which could force a partner back into lovin' from anywhere, and could throw an error
 - with several partners in the room, the partner chosen is now checked like vanilla's: no lovin' with a partner who is starving, bleeding, in labor or in too much pain
 - patients in hospital beds are no longer pulled into lovin'
 - no pregnancy when the child's combined genes would exceed the metabolism limits, with vanilla's message (as in vanilla 1.7)
 - hediffs that shorten the lovin' cooldown (Anomaly's pleasure pulse) now do so, as in vanilla 1.7
 - group lovin' no longer ends for everyone when one partner leaves, and a partner who leaves early no longer counts for the pawn who started it

# v1.0.2 - RimWorld 1.6 Update
**Changes**
 - renamed github repo
 - made multi-version compatible
 - added support for 1.6
 - updated urls
 - update license
 
# v1.0.1 - RimWorld 1.5 Update
**Changes** 
 - Recompiled/repackaged for 1.5. (If the OG updates, let me know so I can remove this one.)
 - Modified solution file for easier maintenance of other files.
 - Changed references from CanCreatePsychicBondBetween_NewTemp to CanCreatePsychicBondBetween and recompiled.
 - git-ified the project
 - Added a version number
