# Release check

`release.toml` lists what Same Room Lovin' (Continued) ships, how to build
it and which scenarios must pass. `common.sha256` pins the shared tools.
The [launcher](../run.py) gets that revision and verifies its files.
See the [release steps](../../README.md#releasing-a-new-version),
[shared release guide](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/RELEASE.md)
and [XML checks](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/XML.md).

## Workshop images and descriptions

Run `python3 -I Tests/run.py --dev xml` to test the Workshop checks in the
neighboring `rimworld-common` checkout before updating the pin. CI and
release commands use the pinned revision.

The shared XML check compares the display name, repository address and
source link with the values in [release.toml](release.toml). This mod
ships without a manifest.

Releases use `all` with all five expansions. The shared profile check also
keeps `core` available without expansions for local tests.

Keep `About/Preview.png` at 16:9 and below 1 MiB (1,048,576 bytes). RimWorld uses it
on the Mods page and uploads it to the Workshop. The test README says
[how to make it](../InGame/README.md#the-workshop-preview).

Copy `Assets/Icons/ModIcon-PinkHearts.png` to `About/ModIcon.png`
when updating the icon. The release check uses `[mod.copies]` to compare
the two files byte for byte. Only the copy under `About/` ships.
Check that the icon is clear in the loading screen's mod list and in
**Options > Mod options**.

To use a texture instead, set `<modIconPath>`
to its key under `Textures/`, without the extension. Include each image
in `mod.files`. The checker verifies PNG structure and checks that each
supported game version loads the named texture.

Keep each Workshop description within 8,000 UTF-8 bytes, including spaces.
The checker counts each line break as two bytes (`CRLF`), even when the
XML file uses `LF`. RimWorld sends the description only on the first upload.

## Running the checks

From the repository root, use Git and Python 3.14 or newer.

```bash
python3 -I Tests/run.py validate
python3 -I Tests/run.py xml
python3 -I -m unittest discover -s Tests/Runner
python3 -I Tests/run.py release check --development --worktree
```

[GitHub Actions](../../.github/workflows/xml.yml) checks the pin, the XML,
the game profile and the local scenario tests. The last command above checks
the working tree, including the version, changelog, files, prose and tag.
Omit `--worktree` to check the last commit and its pin.

[Between releases](../../README.md#between-releases), `--development`
allows one nonempty `## Unreleased` section above the numbered entries.
An existing version tag must be annotated and point to the selected commit
or one of its ancestors. For a working tree the comparison uses HEAD.
The launcher's `--dev` flag selects local tools and serves a different purpose.

When preparing a release, give the draft its version number, update the
version in the mod, project and README, and rebuild the DLL. Run the
release check on those changes before committing.

```bash
python3 -I Tests/run.py release check --worktree
```

This requires the version's own heading first. A working copy of a version
that already has a tag fails this check. Only `check` accepts
`--development`. Follow the [release steps](../../README.md#releasing-a-new-version)
to qualify a commit and verify the tagged download.

## This mod's settings

- **The mod.** The `Same Room Lovin` folder ships as `SameRoomLovin-Continued`, the folder name a deploy gives it in `Mods`. `files` lists each file it ships. `LICENSE` there is a copy of the repository's, and `About/ModIcon.png` a copy of `Assets/Icons/ModIcon-PinkHearts.png`. The check compares both. `About/PublishedFileId.txt` names this mod's Workshop item, 3852634194, and stays out of the download.
- **The version** is in three places the check compares: About.xml's `<modVersion>`, the project's `<Version>`, which the build writes into the DLL, and the newest numbered heading in the changelog. The README's "Version" line isn't checked.
- **The prose.** `check` runs `rumdl check .` and the Vale wrapper, as in [Checking the prose](../../README.md#checking-the-prose).
- **The build** is the one in [Building](../../README.md#building), against the game's DLLs and Harmony from the paths the shared runner supplies, and never deploys.
- **The translations.** Every `SRL_` key in `Source` or the [list the game tests use](../InGame/Harness/Translations/TranslationKeys.cs) must have English text. Include keys the code builds from parts when updating the list. The check skips comments and saved field names in `Scribe_*.Look`. The XML check compares shipped translations and [test translations](../InGame/Languages) with English separately. It checks each job name and its `reportString` field against the job defs. See [TRANSLATING.md](../../TRANSLATING.md).
- **The tests.** `qualify` runs the [game scenarios](../InGame/README.md#testing-a-releases-download) on the extracted download. One group, `baseline`, runs all 44 scenarios with all five DLCs. The runner pairs `single` and `group` for 43 launches. Add `--standalone` to `release qualify` for 44 fresh starts. Without a DLC, the scenarios that need it are skipped whole, and a release needs every scenario to pass, so the `core` configuration is only for runs by hand. `runner_mods` lists the test mods, and Harmony and the other lovin' mods from the Steam Workshop, which the scenarios load themselves. `removal-load` and `removal-prep-load` run without this mod. `[tests.skips]` lists the checks that skip without a DLC, none of which skip in `baseline`.
