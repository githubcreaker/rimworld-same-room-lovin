# Release check

This folder holds the tools that check and build a release of Same Room Lovin' (Continued), and test its download in the game. They came unchanged from commit 708e631 of [Old Wounds](https://github.com/githubcreaker/rimworld-old-wounds), another RimWorld mod, which keeps them in the same `Tests/Release` folder:

| File | What it is |
| --- | --- |
| `release.py` | The release tool: `check`, `qualify` and `verify`. [RELEASE.md](RELEASE.md) describes it. |
| `xmlcheck.py` | The XML check, which `check` runs first and which also runs alone. [XML.md](XML.md) describes it. |
| `test_release.py`, `test_xmlcheck.py` | Their tests. |

`release.toml` is this mod's own. To take a later fix, copy the other six files again, all from one commit of Old Wounds, and say which in the commit message.

The steps for a release are in the main [README](../../README.md#releasing-a-new-version).

## Running them

From the repository root, with Python 3.11 or later (the XML check alone runs on 3.9):

```bash
python3 -m unittest discover -s Tests/Release
```

```bash
python3 Tests/Release/release.py check --worktree
```

```bash
python3 Tests/Release/xmlcheck.py --mod "Same Room Lovin" --version-file Source/rimworld-same-room-lovin/rimworld-same-room-lovin.csproj
```

The first runs the tools' own tests, in a few seconds and without the game. The second checks the release as the working tree stands: the XML, About.xml, the version, the changelog, the files and the prose. Without `--worktree` it checks the last commit. The third is the XML check alone, which GitHub also runs on every push ([`.github/workflows/xml.yml`](../../.github/workflows/xml.yml)). It exits with 0 when it finds nothing, 1 when it finds problems and 2 on a wrong argument.

## This mod's settings

- **The mod.** The `Same Room Lovin` folder ships as `SameRoomLovin-Continued`, the folder name a deploy gives it in `Mods`. `files` lists each file it ships. `LICENSE` there is a copy of the repository's, which the check compares. `About/PublishedFileId.txt` names this mod's Workshop item, 3852634194, and stays out of the download.
- **The version** is in three places the check compares: About.xml's `<modVersion>`, the project's `<Version>`, which the build writes into the DLL, and the newest heading in the changelog. The README's "Version" line isn't checked.
- **The prose.** `check` runs `rumdl check .` and the Vale wrapper, as in [Checking the prose](../../README.md#checking-the-prose).
- **The build** is the one in [Building](../../README.md#building), against the game's DLLs and Harmony from the places `release.py` gives, and never deploys.
- **No translation key check.** It takes every string in the code that starts with the key prefix for a key, and this mod's class names and saved settings start with `SRL_`, as its keys do, so it would report each of them. The XML check still checks the language files.
- **The tests.** `qualify` runs `Tests/InGame/run.sh` on the download, which keeps [RELEASE.md](RELEASE.md#the-test-runner)'s contract for a test runner (see "Testing a release's download" in [Tests/InGame/README.md](../../Tests/InGame/README.md)). One group, `baseline`, runs every scenario once, with all five DLCs. Without a DLC, the scenarios that need it are skipped whole, and a release needs every scenario to pass, so the `core` configuration is only for runs by hand. `runner_mods` lists the test mods, and Harmony and the other lovin' mods from the Steam Workshop, which the scenarios load themselves. `removal-load` and `removal-prep-load` run without this mod. `[tests.skips]` lists the checks that skip without a DLC, none of which skip in `baseline`.
