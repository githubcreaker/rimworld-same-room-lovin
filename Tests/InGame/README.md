# In-game tests

These tests run the mod in RimWorld 1.7 itself. A small test mod, the harness (`Harness/`, `packageId` `srltest.harness`), starts a new colony with `-quicktest`, builds a test room with lovers in their beds, starts lovin' and checks what happens. It logs each check to the game's log and then quits the game. `run.sh` does the setup, runs each scenario and reads the results.

## Running them

Requirements:

- macOS, with RimWorld 1.7 from Steam in its default place (or set `RIMWORLD_DIR`).
- The .NET 10 SDK, as for building the mod.
- A Steam subscription to [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077): the harness is built against its `0Harmony.dll`.
- For the scenarios with other lovin' mods, subscriptions to them: [Romance On The Rim](https://steamcommunity.com/sharedfiles/filedetails/?id=2654432921) (`rotr`, `reload-rotr`), [Intimacy - Friends n' Lovers](https://steamcommunity.com/sharedfiles/filedetails/?id=3498422643) (`intimacy`, `reload-intimacy`, `highmate-intimacy`), [Way Better Romance](https://steamcommunity.com/sharedfiles/filedetails/?id=2877731755) (`wbr`, `reload-wbr`), [Vanilla Races Expanded - Highmate](https://steamcommunity.com/sharedfiles/filedetails/?id=2995385834) with the [Vanilla Expanded Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=2023507013) (`highmate`, `highmate-approaches`, `highmate-intimacy`), and [ReSplice: Charmweavers](https://steamcommunity.com/sharedfiles/filedetails/?id=3131996691) with the framework (`charmweavers`). For `yayo`, a subscription to [Yayo's Animation (Continued)](https://steamcommunity.com/sharedfiles/filedetails/?id=2877292196). Without them, those scenarios are skipped.
- Some scenarios need a DLC: `intimacy`, `reload-intimacy`, `highmate`, `highmate-approaches`, `highmate-intimacy` and `charmweavers` need Biotech (those mods require it), and `ideology` needs Ideology. Without it, those scenarios are skipped. The others need no DLC; `fixes` skips only its pregnancy check without Biotech and its pleasure pulse check without Anomaly, and leaves the pleasure pulse out of its cooldown comparison.

From the repository root, run all scenarios:

```bash
Tests/InGame/run.sh
```

Or only some:

```bash
Tests/InGame/run.sh intimacy rotr
```

Each scenario takes about 15 to 30 seconds, most of it loading the game, and all of them about 9 minutes. The script prints every check, then a summary, and exits with 1 if any scenario failed. A scenario passes only when the game's log is from that launch (the script tags each launch on the command line, which the log records), the game quit by itself with status 0, the scenario logged `RESULT PASS`, and the log has no `ERROR` record from any source. The scenarios' deliberate failures are logged as warnings, so a passing run has none. The game's log from each scenario is kept in `$TMPDIR/srl-ingame-tests/results/player-<scenario>.log`.

A skipped scenario is listed as `SKIPPED` with what it needs, apart from passes and failures, and doesn't make the script exit with 1. The script skips a scenario before starting the game when a Workshop mod isn't subscribed or a DLC isn't installed. The harness checks the DLCs again in the game: when one isn't active, it logs `RESULT SKIP` with the reason instead of running the scenario.

To test as a player who doesn't own a DLC would, leave it out (`Royalty`, `Ideology`, `Biotech`, `Anomaly` or `Odyssey`; repeat the option for more than one):

```bash
Tests/InGame/run.sh --without-dlc Biotech single group api reload
```

The mods then go in the throwaway `ModsConfig.xml` instead of on the command line, as `-mod=` always loads every installed DLC.

To show that a new check catches a bug, run it on the build from before the fix first:

```bash
git show HEAD:1.7/Assemblies/SameRoomLovin.dll > /tmp/old.dll
```

```bash
Tests/InGame/run.sh --dll /tmp/old.dll intimacy
```

To keep the game's window from coming up during a run, add `--headless`:

```bash
Tests/InGame/run.sh --headless
```

The game then starts with `-Headless`: no window, no graphics device and no sound. It isn't faster, as loading takes most of each run either way. A headless game never runs its UI drawing code and doesn't draw pawns, so `settings` and `german`, which draw the settings page, and `yayo`, which checks pawns as they are drawn, still run in a window. Every launch also gets `-NoCrashDialog`, so a crash ends the game instead of leaving a dialog open until the timeout.

### What it changes, and puts back

- It builds the mod with `-p:DeployToRimWorld=true`, which updates `1.7/Assemblies/SameRoomLovin.dll` here and replaces `Mods/SameRoomLovin-Continued`. Your copy of that folder is backed up first and put back afterwards (or removed, if there was none).
- It adds the harness, four test mods and copies of the Workshop mods it needs to `Mods/`, in folders named `SRLTest_*`, and removes them afterwards. Copies are needed because `-mod=` loads only mods in the `Mods` folder.
- For the `german` scenario, it puts a test-only German translation (`Languages/German` here) into `Mods/SameRoomLovin-Continued/Languages/German`, and removes it after that scenario.
- Every launch of the game rotates `Player.log` into `Player-prev.log`. Both are backed up first and put back afterwards.
- The game runs with a throwaway save-data folder (`-savedatafolder=$TMPDIR/srl-ingame-tests/savedata`), so your saves, mod list, settings and options aren't touched.

The game must not be running when you start it, and don't start it while the tests run. If the script is killed before it can clean up, the next run puts everything back first.

Environment variables: `RIMWORLD_DIR`, `WORKSHOP_DIR` and `LOG_DIR` for other install places, `SRL_TEST_DIR` for the work folder, `SRL_TEST_TIMEOUT` (seconds per scenario, default 600).

## Scenarios

| Scenario | Checks | Loads besides this mod | Diagnostic logging |
| --- | --- | --- | --- |
| `single` | A pair in separate beds has this mod's lovin', and both get the lovin' memory | | off |
| `group` | Group lovin' of three pawns, each getting the lovin' memory | | off |
| `fixes` | 19 checks for the fixes from the 1.7 review, including saving and loading during group lovin', and that group lovin' rolled with only one partner who can join is lovin' as a pair (vanilla's job in a shared bed). Without Biotech or Anomaly, the pregnancy or pleasure pulse check is skipped (logged as `SKIP`) | | off |
| `settings` | 28 checks: defaults, the settings page, saving settings (the Ideology ones included), translations, the group and outdoor settings, diagnostic logging | | off |
| `german` | The `settings` scenario with the game in German and a test-only translation of one key: the translated label is used, and the others fall back to English | | off |
| `compat` | 17 checks: vanilla's job for lovers sharing a bed, also when group lovin' rolled with only that partner, and no job then when a stand-in mod refuses it, with log messages that say so; stand-ins for other mods' Harmony patches on vanilla's lovin'; that the hourly lovin' check asks vanilla's lovin' interval once per lover; and that `GetPartnersInMyRoom(Pawn)`, which the README says keeps its signature, still has it | Harmony | on |
| `reservations` | 30 checks on starting group lovin' and on reservations during it, as vanilla's lovin' holds them for a pair: a partner who gets up before the group starts, with another pawn taking its bed, is left out with no reservation error, and the one partner left gets lovin' as a pair; a partner who gets up while an earlier one is asked keeps its new job; a partner who never joined, or left again while a later one was asked, isn't counted and forms no psychic bond (with Biotech); the one partner left, on lovin' cooldown or ruled out by another mod's partner check, gets no lovin', as a fresh call of the job giver would decide, and so does a starter on cooldown or ruled out by another mod's start check, and a partner who is no longer a lover, is starving or lies in a bed made a hospital bed, with no outcome for anyone; a starter drafted while its partners are asked stops the start with no error and no outcomes; a partner bonds psychically only once it has reached its bed, and not at all if it leaves first; a partner who hasn't reached its bed when the group ends gets no outcome and gives none; another mod's callback on the start's history event that takes the starter or a partner away stops further events and bonds for them; a pair's starter drafted while asking its partner stops the start with no error and no outcomes; another mod's partner check that reads the starter's bed sees the starter in it when the group starts, as when the job giver chose; a couple sharing a bed whose other chosen partner got up gets vanilla's lovin' job; each member holds its own bed; a partner drafted out is released, so others can rescue or tend it, while the partner still in the group stays held; another lover doesn't choose the group's starter, and the reason is logged; after saving and loading a group as v1.4.0 saved it, with no partner holding its bed, a partner holds its bed again, and one whose bed another pawn holds leaves the group, which goes on; no errors | Harmony (for a test hook on vanilla's history events) | on |
| `ideology` | 25 checks for Ideology's physical love precepts and the two Ideology settings, with the precepts set on a starter, two spouses and a lover who follows another ideoligion: ideoligions ignored by default; following bed sharing, lovin' in separate beds only with partners whose ideoligions would let the two share a bed (spouse only, prohibited, free, and the two ideoligions differing, with log messages that name the precepts); in a group, members who get outcomes with each other must be willing too, so co-spouses under spouse only can't both join when everyone gets outcomes with everyone, but can when outcomes are only between lovers; the same rules again as group lovin' starts; and a group with the lover free to join too runs with the two spouses only, giving no one a precept's penalty thought; horrible lets spouses have lovin' unless the setting avoids penalized lovin'; ignoring ideoligions, lovin' gives the precepts' mood and opinion penalties for each of the three history events this mod records (spouse only, horrible and prohibited), which the no precept penalties setting turns off; and a spouse sharing the starter's bed whose precept penalizes their lovin' is left out of group lovin', also as it starts and after a reform that forbids the two sharing a bed, but keeps vanilla's lovin' as a pair | | on |
| `brokentree`, `tagtree`, `subtree` | The diagnostic report's check that colonists can reach this mod's lovin' in the think tree | A test mod from `TestMods/` that rearranges the tree | on |
| `api` | 23 checks for `SameRoomLovinAPI`, registered by reflection as other mods would: start and partner checks (a shared bed included), duplicates, load order (two loaded mods, then owners that aren't loaded mods), a failing callback of each kind turned off while the others carry on (the next owner's in the same call), lovin'-finished callbacks, two pregnancy handlers competing for the same rolls, `IsLovinJob`, `CurrentLovinPartners` (also right after one side leaves, and with no new list for a pawn not in lovin'), the diagnostic report, and the registrations still working after a save and reload | `srltest.apiother`, a test mod from `TestMods/` that loads after the harness | on |
| `rotr` | 10 checks for the Romance On The Rim hook | Harmony, Romance On The Rim | on |
| `intimacy` | 15 checks for the Intimacy hooks | Harmony, Intimacy | on |
| `wbr` | 15 checks for the Way Better Romance hooks, and its patches on vanilla's lovin' reaching this mod's | Harmony, Way Better Romance | on |
| `reload` | 7 checks: a save and reload during lovin' in a shared bed, in separate beds and in a group. The same jobs carry on with the same partners and end with the full outcome, lovin' started after loading does too (each round's outcome messages must be logged during that round), and the diagnostic report reads as at startup | | on |
| `reload-rotr`, `reload-intimacy`, `reload-wbr` | `reload` with another mod: in both rounds, its gains from lovin' (Romance On The Rim's Romance need; Intimacy's need and pregnancy roll), named in each outcome message. With Intimacy or Way Better Romance, also that an asexual pawn still starts no lovin' after loading (8 checks) | Harmony and that mod | on |
| `highmate` | `reload` with Highmate: every lover's Lovin' need refills in both rounds | Harmony, Vanilla Expanded Framework, Highmate | on |
| `highmate-approaches` | 10 checks for Highmate in this mod's jobs, in separate beds: lovin' for pleasure makes lovin' 125% as long (also in a group; checked against a fixed base duration) and the pregnancy roll 0%; psychic conception makes it 100% for both partners, and the woman pregnant once; its psychic bonding gene bonds the pair; a pawn with the perfect-body gene gives its partner Highmate's memories instead of the lovin' memory; every other lover gets the lovin' memory about each partner, the group's two lovers about each other too. The diagnostic report lists both approaches and Highmate's cooldown patch. Needs Biotech | Harmony, Vanilla Expanded Framework, Highmate | on |
| `highmate-intimacy` | 6 checks for Highmate with Intimacy, which then makes the pregnancy roll: two pairs set to psychic conception in separate beds, with Intimacy's pregnancy chance setting at 25%; the pair carrying a contraceptive uses it up and isn't pregnant, and for the other pair Intimacy's roll is called once and logs one 25% roll (5% of the chance of 20, scaled by the setting). The logged rolls are counted with each log entry's repeats, as the game folds an identical message logged straight after another into one entry. Needs Biotech | Harmony, Vanilla Expanded Framework, Highmate, Intimacy | on |
| `charmweavers` | 16 checks: Charmweavers' no-libido gene stops lovin' in a shared bed, in separate beds and in groups. Lovin' for hemogen, in a shared bed, in separate beds, in group lovin' and between two partners who join a group: the charmweaver feeds on the partner set to it, lovin' lasts longer (checked against a fixed base duration), the feeding effect is added to the lovin' toil (but not aimed at a group's starter), and the lower pregnancy chance reaches this mod's pregnancy roll. A lovin' approach that always fails is turned off on its own, and lovin' for hemogen keeps working, also for the next partner in the same group's outcomes. The diagnostic report says the framework hook is in use. Needs Biotech | Harmony, Vanilla Expanded Framework, Charmweavers | on |
| `yayo` | 6 checks with Yayo's Animation, with the camera on lovers in a shared bed (their job given at a group chance of 100%), in separate beds and in a group, sampled at normal speed over a full cycle of Yayo's lovin' animation (360 ticks; it tilts the pawn only in the first 160): Yayo's animates vanilla's lovin' job in the shared bed (which shows the pawns were drawn): every draw is vanilla's own pose plus Yayo's offsets, both shifted and tilted, facing the partner. It leaves this mod's jobs lying still, as without it: no offsets in Yayo's data, and every draw is vanilla's own pose for the pawn in its bed; lovin' ends with the lovin' memory, and nothing logs an error. Always runs in a window | Harmony, Yayo's Animation (Continued) | off |

Each scenario's checks are described at the top of its file in `Harness/`.

### Not run by the script

- **Intimacy loaded before this mod:** remove `<loadAfter>` from the deployed `About.xml` (RimWorld reorders `-mod=` by it) and load `githubcreaker.SameRoomLovin` before `LovelyDovey.Sex.WithEuterpe`. Only `startup-no-patch-errors` should fail, on Intimacy's own patch error.
- **Way Better Romance with Intimacy:** add `LovelyDovey.Sex.WithEuterpe` before `divineDerivative.Romance` in `plan()`'s `wbr` line. Only the first checks mean anything there: `diagnostics-report-hook` expects the report to say that lovers sharing a bed get this mod's job; the checks after `wbr-rules` fail by design, as Intimacy gives asexual pawns no lovin' at all.
- **A real save** (`-srltest=save`, `Harness/SRLSaveTest.cs`): it loads a save and records every lovin' job through two nights and one night with every couple trying lovin', up to 45 minutes. It passes when all three parts ran, no error mentioned this mod, and every lovin' had the job its beds call for: vanilla's in a shared bed (this mod's when Intimacy is active), this mod's in separate beds. Make a save-data folder with a copy of your `Config` folder, add `srltest.harness` to its `ModsConfig.xml` after this mod, set `devMode` to True in its `Prefs.xml`, and copy the save there as `Saves/autostart.rws`. Install the harness in `Mods/` (as `run.sh` does) and start the game with `-savedatafolder=<that folder> -srltest=save`, without `-quicktest`: with it, the game ignores the save and fails to make a map.

## Writing a scenario

A scenario is a `GameComponent` in `Harness/` that stays inert unless the game was started with `-srltest=<name>`. If it needs a DLC, add that to `SRLTestPrereq` (in `Harness/SRLTestPrep.cs`) and to its line in `plan()`, and keep the scenario inert while `SRLTestPrereq.Skipped`. Once the map is ready (`ProgramState.Playing`, no long event running), it sets up its pawns, logs each check as `[SRLTEST] TEST <check> PASS|FAIL: <details>`, and finishes with `[SRLTEST] RESULT PASS|FAIL scenario=<name> ...`. About 30 frames later it calls `Root.Shutdown()`. Anything the scenario provokes on purpose must be logged as a warning, not an error: the script fails a run with any error in the log. Add it to `plan()` in `run.sh`, with the mods it needs.

Things that have caught the tests out before:

- `-quicktest` maps, colonists and ideoligions are random. Pick a clear area (a steam geyser can't be destroyed), make test couples spouses (an ideoligion may forbid unmarried lovers a shared bed), and remove traits, genes and precepts that get in the way. Before claiming a shared bed, call `SRLTestIdeo.ClearBedSharingBans`: vanilla's `Lovin_Prohibited` forbids even spouses to share one, and the couple then leaves it. It also keeps unmarried lovers in separate beds eligible when the Ideoligions setting follows bed sharing.
- Way Better Romance's asexual traits are also its orientation traits, and it gives a pawn left with none a random orientation again, which can be asexual. `SRLTestPrep.ClearWbrAsexualTraits` replaces them with its `Straight`.
- Random colonists can be infertile. For a pregnancy check, make the pawns again until their fertility, or the pair's pregnancy chance, is above 0.
- To get pawns into their own beds: spawn each on its bed, claim the beds, call `jobs.StopAll()`, then start `LayDown`.
- A pawn's own hourly lovin' roll can start lovin' before the test does. Hold pawns on cooldown (`mindState.canLovinTick`) until the test starts lovin' itself.
- The single lovin' job giver picks one partner at random, so judge it over many calls (40), not one.
- Never write a lambda over a Harmony type in the harness: the compiler caches it in a static field, and every run without Harmony then logs a `TypeLoadException` at startup.
- `Log.Messages` keeps the last 1000 entries and folds a message identical to the one before it into that entry (`repeats`). Take a `ToList()` before logging while you read it. To count how often something was logged, count repeats too (`SRLLogMark.Count`): counting entries took two identical rolls in a row for one.
- To check a message the mod should log now, take an `SRLLogMark` first and look only at what was logged after it (`mark.Last(prefix, text)`): an earlier message with the same text would otherwise pass the check.
- Vanilla remembers only the last 20 of each history event; raise `maxRemembered` when counting them.
- The scenarios run at Ultrafast with the game's own `UltraSpeedBoost` tweak value on (`SRLTestSpeed.RunFast()`, called every frame), which lifts the cap of 15 ticks per frame; only the frame's time budget of about 45 ms limits it. Hundreds of ticks can pass between two frames, so do the work in `GameComponentTick`. To hand over to a stage that `GameComponentUpdate` handles, call `SRLTestSpeed.Hold()` first, which pauses the game straight after that tick. Check anything drawn once per frame, such as an animation, at a lower speed.
- A headless game (`--headless`) never draws UI or pawns (no pawn reaches `PawnRenderer.ParallelGetPreRenderResults`), and what isn't drawn logs no errors either. A check on something drawn must confirm it was drawn: the `settings` scenario counts how often its page's contents are drawn, and `yayo` checks that vanilla's lovin' was animated before judging this mod's. Check what reaches the renderer too, not only a mod's own data: with Yayo's postfixes on `PawnRenderer.GetBodyPos` and `BodyAngle` removed, its data still changed pose by pose, while the pawns were drawn still. `yayo` records `PawnDrawParms.matrix` and `facing` in a prefix on `PawnRenderer.RenderPawnInternal`, which the renderer calls while the camera is zoomed in (`ZoomRootSize` 18 or less; further out it draws cached frames instead). It compares each draw with vanilla's own pose, from Harmony reverse patches of `GetBodyPos`, `BodyAngle` and `LayingFacing` (copies of the methods without anyone's patches), plus Yayo's offsets: counting distinct poses alone passed with either of Yayo's two postfixes removed, or with this mod's pawns tilted by a constant angle.
- Saving and loading: save synchronously with `GameDataSaveLoader.SaveGame`, and load on a later frame (with `SRLTestSpeed.Hold()` before the handover). Loading makes every `GameComponent` anew, so keep the scenario's state in static fields, and find its pawns again by `thingIDNumber`.
- Pawns are drawn only in the camera's view: move the camera onto the test room (`Find.CameraDriver.SetRootPosAndSize`) before checking drawing.
- Sample an animation for a whole cycle, counted in game ticks rather than frames: Yayo's lovin' animation repeats every 360 ticks and tilts the pawn only in the first 160, so 180 frames could see it shift without tilting.
- RimWorld 1.7 supports the Prepatcher mod's `[PrepatcherField]` attribute itself (`RimWorldWaylith.PrepatcherCompat.dll`), so such a field lives on the class it extends (Yayo's Animation's draw data on `Pawn`), and the mod's fallback dictionary stays empty: read it through the mod's own accessor (`PawnDataUtility.GetData`).
- RimWorld logs an error for a mod that loads no content, so a test mod needs at least a file under `Languages/`.
