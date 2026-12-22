# Instructions for AI agents

Instructions for AI coding agents working in this repository. Claude Code reads them through `CLAUDE.md`, which
imports this file; other agents read this file directly.

## RimWorld's own code

To see how the game does something, read the local decompile in `~/Developer/rimworld-decompiled`. Don't decompile the
game again. It holds the whole game, decompiled with ilspycmd, one git commit and tag per game version.

### Check the version first

Check both the game version and the Steam build ID. Steam can update the build without changing the version.
Each pair of commands prints the value from `MANIFEST.md` first and the installed value second. From 1.7.5031 the
game keeps `Version.txt`, with the `Data` and `Mods` folders, inside `RimWorld.app`.

```bash
manifest="$HOME/Developer/rimworld-decompiled/MANIFEST.md"
steamapps="$HOME/Library/Application Support/Steam/steamapps"

sed -n 's/^- Game: //p' "$manifest"
head -n 1 "$steamapps/common/RimWorld/RimWorld.app/Version.txt" | tr -d '\r'

sed -n 's/^- Steam build: //p' "$manifest"
awk -F '"' '$2 == "buildid" { print $4; exit }' "$steamapps/appmanifest_294100.acf"
```

If either pair differs, a value is missing or the decompile folder is missing, tell the user, who updates the
decompile from a session in that folder. Until then, decompile only the types you need with `ilspycmd -t <Type>`
into a scratch folder and say which game version and Steam build you read.

### What's where

- `src/Assembly-CSharp/<Namespace>/<Type>.cs`: the game. Namespaces are folders with dotted names, such as
  `src/Assembly-CSharp/RimWorld/JobDriver_Lovin.cs` and `src/Assembly-CSharp/Verse.AI/Pawn_JobTracker.cs`.
- `src/RimWorld`, `src/Waylith*` and `src/UnityStubs`: the engine. RimWorld 1.7 runs on its own engine, Waylith, on
  .NET 10; `UnityStubs` implements the `UnityEngine` API that the game and mods still use.
- `data/<pack>/Defs`, `data/<pack>/Patches` and `data/<pack>/Languages/English`: the XML and English text of Core and
  each DLC, as shipped. For example, the lovin' node of the colonists' think tree is in
  `data/Core/Defs/ThinkTreeDefs/Humanlike.xml`, and the lovin' precepts are in
  `data/Core/Defs/PreceptDefs/Precepts_Lovin.xml`.
- `names/<Assembly>.txt`: the compiler-generated methods and types (lambdas, local functions, iterators), which the
  decompiled C# folds back into the method that declares them. Methods use the `Type:Method` form that Harmony's
  `AccessTools.Method` takes, such as `RimWorld.JobDriver_Lovin:<MakeNewToils>b__12_4`, the lambda Romance On The Rim
  patches. Types use their full .NET names, with `+` separating nested types, as in `RimWorld.JobDriver_Lovin+<>c`.
- `MANIFEST.md`: the game version, Steam build, tool versions and the SHA-256 of each DLL.

The game code this mod works with most is in `JobDriver_Lovin` (including the cooldown after lovin'),
`JobGiver_DoLovin`, `LovePartnerRelationUtility` (how often lovers have lovin', `GetLovinMtbHours`),
`PregnancyUtility`, `Building_Bed` and `Pawn_JobTracker`.

### Searching it

Search with `rg`, giving the path:

```bash
rg -n 'GenerateRandomMinTicksToNextLovin' ~/Developer/rimworld-decompiled/src
rg -F 'JobDriver_Lovin' ~/Developer/rimworld-decompiled/names/Assembly-CSharp.txt
rg -l '<defName>Lovin</defName>' ~/Developer/rimworld-decompiled/data
```

- To read a lambda's body, decompile its type to IL from the archived DLL, as the decompiled C# doesn't show it under
  its own name. Replace `<tag>` with the newest folder in `~/Developer/rimworld-decompiled/dlls`, the version that the
  check above compared with the installed game:

  ```bash
  ~/.dotnet/tools/ilspycmd --disable-updatecheck -il -t RimWorld.JobDriver_Lovin \
    -r ~/Library/Application\ Support/Steam/steamapps/common/RimWorld/RimWorld.app/Contents/MacOS \
    ~/Developer/rimworld-decompiled/dlls/<tag>/Assembly-CSharp.dll
  ```

- To see what a game update changed, list the versions with `git -C ~/Developer/rimworld-decompiled tag`, then diff
  two of them, such as `git -C ~/Developer/rimworld-decompiled diff <old tag> <new tag> -- names/` for renamed lambdas,
  or `-- src/Assembly-CSharp/RimWorld/JobDriver_Lovin.cs` for one file.

### Limits

- Decompiled code is close to the original, not the original: there are no comments, and local variable names are made
  up.
- The XML is as shipped. The game changes Defs as it loads (patches, implied Defs, DLC content added to Core's Defs),
  so a Def in game can differ from its XML there.
- It holds only the game. For another mod's code (`compatibility.md` lists the mods this one works with), decompile
  that mod's DLL from its Workshop folder into a scratch folder.

### Rules

- Treat the decompile as read only. Don't edit, commit or push anything there from this repository; its own
  `AGENTS.md` says how it's kept up to date.
- Never copy the game's code or XML into this mod, its tests or its docs, or anywhere public (commits, issues, pull
  requests, the Steam page). Ludeon's EULA allows decompiling the game as a reference for mods, not passing its code
  around. Write this mod's code from scratch. To explain the game's behavior, name the type and method (such as
  `JobDriver_Lovin.GenerateRandomMinTicksToNextLovin`) and describe what it does.
