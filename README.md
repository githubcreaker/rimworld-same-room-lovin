# rimworld-same-room-lovin "Same Room Lovin'"

Allows pawns to initiate lovin' with any (or every) lover they share a bedroom with.
Also lovin' with single beds.

- Mod Source: https://github.com/MarximusMaximus/rimworld-same-room-lovin
- Original Author: Unreal
- Original Mod: https://steamcommunity.com/sharedfiles/filedetails/?id=2884500441

Changes to OG:
- Recompiled/repackaged for 1.5, 1.6, 1.7. (If the OG updates, let me know so I can remove this one.)
- Made multi-version compatible
- Modified solution file for easier maintenance of other files.
- Changed references from CanCreatePsychicBondBetween_NewTemp to CanCreatePsychicBondBetween and recompiled.
- git-ified the project
- Added a version number

## Settings (RimWorld 1.7)

In Options > Mod settings > SameRoomLovin:

- **Group Lovin' Chance** (default 5%): how often lovin' starts with every lover in the room at once instead of one.
- **In group lovin', what members get from each other** (default: all participants receive everything): the lovin' mood thought, the lovin' history events, a pregnancy chance and a psychic bond chance. Choose between everyone getting everything with everyone, mood thoughts for all but the rest only between lovers, or only lovers getting anything from each other.
- **Beds outdoors** (default: outdoors counts as its own room, regardless of distance): the game counts all outdoor ground as one room. Choose whether partners in beds outdoors count at any distance, only within 24, 12 or 6 cells of each other, or never.

Links
- Main Website: https://teammerryshark.com
- Patreon (On Going Support): https://www.patreon.com/teammerryshark
- Ko-fi (On Going/One Time Support): https://ko-fi.com/teammerryshark

## Building

The source builds only the 1.7 DLL. The DLLs in `1.5/Assemblies` and `1.6/Assemblies` are prebuilt and kept as they are.

RimWorld 1.7 runs on .NET 10, so you need the .NET 10 SDK (or Visual Studio 2026 / Rider 2026). From the repository root:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release
```

This writes `1.7/Assemblies/SameRoomLovin.dll`. The project compiles against the game's own `Assembly-CSharp.dll`, `UnityStubs.dll` and `Waylith.dll`. On macOS it finds them in the default Steam install. Anywhere else, pass the folder that holds them:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release -p:RimWorldManagedDir="/path/to/folder"
```

Edit the XML in `Source/rimworld-same-room-lovin/Defs` and `Patches`; each build copies it into `1.7/Defs` and `1.7/Patches`. A file deleted from the source must also be deleted from `1.7` by hand. The `1.5` and `1.6` folders keep their own copies, which are no longer updated.
