# Same Room Lovin' (Continued)

Allows pawns to initiate lovin' with any (or every) lover they share a bedroom with.
Also lovin' with single beds.

This continues Same Room Lovin' for RimWorld 1.7, with bug fixes and new settings (see [changelog.md](changelog.md)). It replaces MarximusMaximus's version (`marximus.SameRoomLovin`); don't run both.

- Package ID: `githubcreaker.SameRoomLovin`
- Source: https://github.com/githubcreaker/rimworld-same-room-lovin

## Credits

- Original mod by Unreal: https://steamcommunity.com/sharedfiles/filedetails/?id=2884500441
- Versions for RimWorld 1.5 and 1.6 by MarximusMaximus: https://github.com/MarximusMaximus/rimworld-same-room-lovin. Players on 1.5 or 1.6 can keep using that version.

## Settings

In Options > Mod settings > SameRoomLovin:

- **Group Lovin' Chance** (default 5%): how often lovin' starts with every lover in the room at once instead of one.
- **In group lovin', what members get from each other** (default: all participants receive everything): the lovin' mood thought, the lovin' history events, a pregnancy chance and a psychic bond chance. Choose between everyone getting everything with everyone, mood thoughts for all but the rest only between lovers, or only lovers getting anything from each other.
- **Beds outdoors** (default: outdoors counts as its own room, regardless of distance): the game counts all outdoor ground as one room. Choose whether partners in beds outdoors count at any distance, only within 24, 12 or 6 cells of each other, or never.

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

## Publishing to the Steam Workshop

RimWorld uploads only mods in its local `Mods` folder, from the Mods screen with Development mode on and Steam running.

1. Copy `About`, `1.7` and `LICENSE` into a new folder in RimWorld's `Mods` folder. Leave out `Source` and `.git`, so they aren't uploaded.
2. In RimWorld, turn on Development mode (Options), open Mods, select the mod and press **Upload to Steam Workshop**.
3. The first upload creates the Workshop item and writes its ID to `About/PublishedFileId.txt` in that folder. Copy that file back into this repository's `About` folder and commit it, so later uploads update the same item.
