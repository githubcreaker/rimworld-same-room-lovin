# Changelog

Changes for players, newest first. The changes under `Unreleased` are waiting for the next release. The newest numbered heading matches the version in `Same Room Lovin/About/About.xml`.

## Unreleased

- A broken lovin' approach from another mod could make lovin' end at once or last for years. Same Room Lovin' now ignores a multiplier that would give less than one tick or more ticks than the game can count. Other partners' valid multipliers still apply.

## 1.5.8

The mod has a new preview image, and nothing about how it works has changed.

- The image in the game's mod list and on the Steam Workshop now shows a group having lovin' in one bedroom, some of them in separate beds, while two others sleep.
- The link to this changelog in the mod's description uses the file's new name, CHANGELOG.md.
- Older documentation has been cleaned up.

## 1.5.7

The selected pawn's job now names its partners during lovin', and finishing group lovin' uses less temporary memory.

- Select a pawn during lovin' to see who else is taking part. The current job lists up to two lines of names and gives a count for any names left out. In the standard inspection pane with Harmony loaded, hover over the shortened list to see the names. Very large groups with long names can fill more than a screen, and the tooltip doesn't scroll. Harmony also adds the partner's name to vanilla's shared-bed job there. RimHUD's Activity row keeps the shortened list on hover and shows no name for vanilla's shared-bed job.
- Finishing group lovin' now uses less temporary memory, especially in large groups. The mod also reuses the space for the partner list each time the game redraws the selected pawn's job.
- The "Modern Default" button on the settings page is now called "Moderate Default". It sets the same things as before.

## 1.5.6

Three new buttons on the settings page reset all saved settings at once, and a tooltip now explains how the two ideoligion settings work together.

- The settings page now has three buttons at the top. "Classic Default" returns all saved settings to this mod's original defaults, which a new installation still starts with. "Modern Default" does the same, but gives group members who aren't lovers only mood thoughts from each other, counts beds outdoors only within 12 cells, and allows only lovers whose ideoligions would let them share a bed. "Restrictive Default" gives group members nothing from those who aren't their lovers, never counts separate beds outdoors, and also rules out lovin' that their ideoligions penalize. Each button's tooltip lists what it sets. "Prepare to remove this mod", which isn't saved, stays as it is. Your settings don't change until you press a button.
- The tooltip of "Also no lovin' that their ideoligions penalize" now says what changes when "No ideoligion penalties for this mod's lovin'" is on too. The same lovin' is still ruled out, but those who follow another ideoligion no longer disapprove. Nothing changes in play.

## 1.5.5

Same Room Lovin' no longer freezes the game for a moment when a large group finishes, and has a new icon and clearer diagnostic messages.

Lovin' works as before, with the same outcomes. You can continue existing saves as usual.

- Large groups no longer freeze the game for a moment when their lovin' runs its course. In groups of more than eight, the members now finish a few at a time instead of all at once. With 50 partners in a colony of 200, the longest pause drops from about a quarter of a second to about a hundredth. Everyone still gets the same outcomes. Interrupting many of them at once as they finish, such as by drafting them all, can still cause a pause.
- The new pink hearts icon appears in the loading screen's mod list and in Options > Mod options.
- When beds overlap, the room check in the diagnostic log now uses the bed the lover is lying in. A nearby hospital bed that also lists the lover no longer makes them appear both available and ruled out.
- If the Romance On The Rim hook fails, the warning now explains that lovin' in separate beds and groups no longer raises the Romance need. With Intimacy active, this also applies to lovers sharing a bed.
- If either Way Better Romance check fails while Intimacy is active, the warning now explains that Intimacy's own rules still keep asexual pawns from starting lovin' and leave sex-repulsed partners out.
- The mod description now explains when Charmweavers' thralls get the stronger lovin' memory with their master. They get it only as a pair sharing a bed without Intimacy. In separate beds, in groups or with Intimacy active, they get the usual memory. This was already the case in 1.5.4.
- The new [translation guide](TRANSLATING.md) explains how to translate settings and job status text. The XML check now verifies settings keys and makes sure each job translation names a valid job and field.
- The labels and tooltips for beds outdoors now keep a lowercase word after a colon when the translator writes it that way.
- The README and API documentation now explain which pairs a mod sees through `AddPartnerCheck`. In group lovin', the mod sees the starter with each partner. It never sees two joining partners paired with each other, even when they get the full outcome together.

## 1.5.4

This mod's lovin' shows the game's own status text, in the game's language.

- The status text of this mod's lovin' jobs ("lovin'.") is now the game's own text for lovin', in the game's language, so pawns in separate beds and groups read as lovers sharing a bed do. Before, it was in English unless a translation of this mod gave it. A translation can still word it differently, and its text is then kept.
- The mod is listed as "Same Room Lovin'" in Options > Mod settings, not "SameRoomLovin", and a translation can change that name too. Saved settings are kept.
- The settings page's heading for beds outdoors now says the setting covers lovin' in separate beds and groups, not "single and group lovin'", and the description of "No ideoligion penalties for this mod's lovin'" names the "got some lovin'" history events as the game does.
- The hourly lovin' check stops at once for a pawn with no lover, before setting up the room search. Nothing changes in play.
- For translators: the English text has comments that say which words are the game's own, which names to leave as they are, how to choose a word by the number of cells, and how long an option's label can be. The README shows how to give this mod's lovin' jobs a status text of their own, and says why untranslated text has accented letters in Development mode. The spelling and quote checks, which are for English, leave translations alone.
- Tested in-game: the settings scenario checks the mod's name in the list of settings and the status text of the three lovin' jobs, in English and in German, with a job that has its own translation, with one another mod gave its own text, and after the game's own text changes, also to one that names the job's target, which isn't used (35 checks). The German scenario fails if the game isn't in German, and passes with a German translation in the mod itself.

## 1.5.3

Rebuilt for RimWorld 1.7.5041, which keeps the Mods folder inside RimWorld.app on macOS.

- Rebuilt against RimWorld 1.7.5041. Nothing changes in play.
- On macOS, RimWorld 1.7.5041 keeps its local Mods folder inside `RimWorld.app`, in the game's folder, and no longer reads the `Mods` folder next to it. A copy of this mod installed by hand there no longer loads, so move it into `RimWorld.app/Mods`. Workshop subscriptions aren't affected.
- The preview image's file is now named `About/Preview.png`, as the game looks for it, so it shows in the mod list where file names are case-sensitive, as on Linux.
- Releases are now made with a release check (`Tools/Release`), which builds the download from a commit and runs the in-game tests on exactly its files. The in-game tests run with RimWorld 1.7.5041's folders, stop a launch early when the game didn't load a mod it was given or never reached its scenario, and can run on a release's download.

## 1.5.2

The lovin' chance counts only lovers who can have lovin' now, and group lovin' keeps its outcome setting.

- A pawn's hourly lovin' chance now counts only the lovers in its room who can have lovin' now, as the average of their chances, and the partner for lovin' as a pair is picked in proportion to each one's chance. Before, the chance was always the one with the first lover the room search found, even a lover on cooldown, reserved, or ruled out by another mod, and the partner was then picked with equal odds among those who could have lovin'. A pawn whose first lover was on cooldown rolled with that lover's chance and had lovin' with another, and a lover with a much better chance was picked no more often than one with a poor chance. Each lover's chance counts up to 100% an hour, as the game's own roll comes up every hour when the mean time between lovin' is under an hour, as it can be with Royalty's psychic love. More lovers in the room still don't make lovin' more frequent, and with none who can have lovin' now there is no roll. This changes how often some pawns with several lovers in the room have lovin'. Other mods' partner checks through this mod's API are now also asked each hour, for each lover in the room
- Diagnostic logging's hourly room check names the lovers in the room who can't start lovin' now and why, and gives the chance with the others. It is logged again when who they are changes, not when only the time left on a cooldown does. Before, with every lover on cooldown, the check still gave a chance, and why no lovin' came of it was logged only when the roll came up
- Group lovin' now keeps the setting for what members get from each other as it was when the group started, to its end and through saving and loading, so a change applies to groups that start after it. Its members are checked against each other under that setting as the group starts, but their outcomes followed the setting as the group ended. Turning it to everyone during a group could give two members lovin' with each other that their ideoligions forbid, with their precepts' penalties. A group in a save made with v1.5.1 or earlier goes by the setting as the save is loaded.
- Diagnostic logging gives the distance to a lover's bed outdoors that is too far away to two decimals, so a bed just past the outdoor-beds setting's limit no longer reads as being at the limit (6.08 cells away where 6 are allowed, not 6).
- Tested in-game: the Ideology scenario changes the setting while a group goes on, and the scenario that saves and loads during lovin' loads its group under another setting. The settings scenario checks the distance each outdoor limit's message gives. A new scenario gives a pawn two lovers, with three times the chance of lovin' with one as with the other, and checks the hourly chance with either lover on cooldown, both and neither, the partner picked over 2,000 tries, and the room check's log line, then with means of half an hour and 2 hours between lovin', where each lover's chance stops at 100% (8 checks). The scenarios for Three in a Bed and Polyamory Beds turn on the game's debug setting for always lovin' while they check that each lover gets chosen, so every lover has the same chance, as one with a poor chance could otherwise be left out of all 300 tries.

## 1.5.1

A hooked mod that fails to set up no longer stops this mod's lovin'.

- Each lovin' mod this mod hooks into (Romance On The Rim, Intimacy, Way Better Romance and the Vanilla Expanded Framework's lovin' approaches) is now set up on its own at startup. If setting one up fails in a way this mod doesn't foresee, as an update of that mod could make it, only that mod's hooks are turned off, with a warning in the log and a line in the diagnostic report saying so. The other mods' hooks and this mod's own lovin' work as usual. A method missing from another mod was already handled, one hook at a time. Before, anything else going wrong there kept every hook from loading, and lovin' of every kind failed with an error, in separate beds and groups as it started and in a shared bed as it was chosen
- The diagnostic report is logged as a warning when it says a lovin' approach's duration factor is ignored, or that the mod uses its own copy of the lovin' cooldown because vanilla's couldn't be used, which mods that hook vanilla's don't reach. That is how it is logged for the other problems it reports. Before, it was logged as a plain message, though its text pointed to the warning earlier in the log. If Intimacy's amount for its need from lovin' can't be found, a warning and the report now say so, and that the usual 20% is used
- The English texts use American spelling, so the description of the Ideoligions setting's "Ignore ideoligions" choice now spells "afterward" the American way. The README, compatibility.md and this changelog use American spelling too
- About.xml and the README word three sentences more clearly. The bullet on "Prepare to remove this mod" starts with when the setting is shown, the one on saves made during this mod's lovin' names Harmony and the setting instead of "these", and the one on the Vanilla Expanded Framework gives the charmweaver's feeding as an example of an effect at the end of lovin', not of lovers in separate beds
- The tooltip of "Prepare to remove this mod" and the README's note on `GetPartnersInMyRoom` say that while Intimacy is active, lovin' in a shared bed stops too, as About.xml already did. The README, compatibility.md, About.xml and the diagnostic report say that while Intimacy is active, this mod gives lovers sharing a bed Romance On The Rim's need and the lovin' approaches' longer lovin' and effects at the end, since those lovers then get its lovin' job
- The code is reorganized with no change in what it does. Each of this mod's three lovin' jobs has a file of its own, and the start of group lovin' is split into steps (choosing the partners who can join, handing over to lovin' as a pair when only one can join, asking the others, keeping those who joined, and starting the group). The jobs keep their names, so saves made during this mod's lovin' load as before
- Tested in-game: a new scenario makes this mod's setup of its Romance On The Rim hook throw at startup, with Way Better Romance loaded too. It checks for one warning, the report's lines for both mods, Way Better Romance's rule for asexual pawns, and lovin' in separate beds to the end with no errors (6 checks). The setup throws once it has bound the hook, so a build that lets the failure through fails it, and so does one that catches it but leaves the hook on. The nine scenarios that cover group lovin' pass on the reorganized code. The Charmweavers scenario checks that the report turns to a warning with a broken duration factor, and another scenario that it does when vanilla's lovin' cooldown can't be used. The scenario with every supported mod loaded at once no longer fails now and then when Way Better Romance gave a test pawn a new asexual trait after the test cleared the old one
- The in-game test script shows the whole settings window in its screenshots, at a UI scale of 1 with no learning helper, where a Retina display cut it off. It builds the mod and the test harness against the game and the Harmony copy it tests with, takes relative paths for its folders, and stops before changing anything when the tests' folder has a "=" in its path, which would make the game use the player's own save data

## 1.5.0

Settings for how ideoligions limit and penalize this mod's lovin', and safe removal from a game in progress.

- A new Ideoligions setting, shown and in effect only while Ideology is active, decides whether ideoligions limit lovin' in separate beds and groups. Vanilla's lovin' needs a shared bed, which the game allows only when both ideoligions do; this mod's lovin' didn't check that:
  - Ignore them (the default): lovin' with any lover in the room, with their precepts' penalties afterward, as before
  - Follow bed sharing: no lovin' with a lover who isn't a spouse when either ideoligion allows physical love only between spouses, and none at all when either prohibits it. In group lovin', members who get the history events from each other must be allowed to share a bed too
  - Also avoid lovin' that either pawn's own ideoligion penalizes, such as between spouses whose ideoligion holds physical love horrible. Pawns who follow another ideoligion and learn of the lovin' can still disapprove
  - A lover sharing the starter's bed keeps vanilla's lovin' as a pair, but in group lovin' must pass the same checks, bed sharing included, as an ideoligion's reform can forbid a bed the two still lie in. When that leaves no one else to join, the two try lovin' as a pair
  - The checks run again as group lovin' starts, with the other start checks
- A new checkbox, "No ideoligion penalties for this mod's lovin'" (shown only with Ideology; default off), keeps this mod's lovin' from recording GotLovin, GotLovin_Spouse or GotLovin_NonSpouse history events, so ideoligions give no mood or opinion penalty for it, to the pawns or to those who know of it. The "got some lovin'" mood thought stays, and so does the InitiatedLovin event, which an ideoligion approving of free love rewards. It covers lovin' in separate beds and groups, and, while Intimacy is active, in shared beds too
- With ideoligions ignored, lovin' does the same work as before; following them adds well under a tenth of a millisecond to each hourly lovin' check
- Diagnostic logging: messages name the precept that rules out a partner or group member, and the report lists both settings
- The README says that a new romance ends only as many of a pawn's other relationships as its ideoligion's limit needs, least-liked lovers first, then fiancés, and never a marriage, so a married pawn who has an affair has two partners for group lovin', even without DLCs. About.xml describes the new settings
- With Harmony loaded, the mod can be removed from a game at any time. A pawn in the middle of this mod's lovin' is saved as doing the game's own Wait job, and the mod's own part of the job goes in a separate entry that RimWorld skips without the mod. Loaded without it, the pawn ends the wait within a moment and goes on as usual. Loaded with it, the lovin' carries on as before. Harmony stays optional, and without it the mod saves its lovin' as before, which the game can't load without the mod
- Without Harmony, a new setting, "Prepare to remove this mod", ends this mod's lovin' in progress, even with the game paused, and starts none while it is on, so that a save made then loads without the mod. Lovers sharing a bed still get vanilla's lovin', except while Intimacy is active, when lovin' in a shared bed is this mod's too. It still ends all of this mod's lovin' when another mod's end-of-lovin' callback takes pawns off the map while it does so. It is shown whenever it is needed, which is without Harmony or if the Harmony patch for saving fails. It applies only to the game in progress, so it can be turned on only while a game is loaded, and at the title screen the settings say to load the game first. It isn't saved, so loading a save, starting a new colony or restarting the game turns it off, and the mod works as usual if it is added back
- About.xml and the README say how to add the mod to a save or remove it, with Harmony or the new setting, that the first load without the mod logs two harmless errors about its world component and a harmless warning about a missing think node for each pawn whose lovin' this mod started, and that a save made with version 1.4.1 or earlier during this mod's lovin' needs one save with this version first. Without that, a pawn saved in the middle of this mod's lovin' keeps a broken job that the game can't clear, even after the mod is added back
- The diagnostic report says whether Harmony is loaded and the saving hook is in use, and, without it, whether the new setting is on
- A lover whom vanilla gives no lovin' chance, such as one 14 or younger, is ruled out like any other lover who can't have lovin'. Before, this mod could choose them for lovin' in separate beds or a group, and when they were the first lover it found, the pawn's hourly chance to start lovin' was zero, even with another lover in the room
- A pawn whose lord gives it no time for long needs, such as one leaving the map when its quest ends or a caravan or shuttle departs, starts no lovin' and isn't chosen as a partner, as vanilla's job giver for sleep checks. That covers lovers sharing a bed too, whom this mod hands to vanilla's lovin'. Lovin' in separate beds checks both pawns again right before the partner is asked and once the partner has taken the job, as group lovin' already checks its members as it starts, since what runs as either pawn's old job ends can send one of them away
- The think-tree patch replaces only vanilla's lovin' node for pawns lying down, wherever it sits among them (another mod may have wrapped it in a node of its own), so anything other mods add beside it stays. Before, it replaced every node for pawns lying down. If another mod has already taken vanilla's node out, this mod's goes first among them
- With Intimacy, this mod's lovin' jobs count as lovin' going on for Intimacy's seduction and social activities, so a seduction the player orders can't interrupt them
- Other mods' hooks are found when their Workshop copy runs next to a local copy, which gives its package ID a `_steam` suffix. Before, this mod treated such a mod as not loaded
- The settings page scrolls when it is taller than the settings window, as a wordy translation could make it. A page that fits looks as before, with no scrollbar
- Lovin' in separate beds chooses its partner among the lovers who can have lovin' now. Before, it could choose a lover on cooldown, already reserved, or ruled out by another mod (an asexual lover under Way Better Romance, say), and the pawn then had no lovin' that time, so each such lover in the room made lovin' rarer
- Lovin' outcomes are given once, even when another mod's end-of-lovin' callback drafts or downs a pawn whose outcomes are still being given. Before, ending that pawn's job gave them again, with a second pregnancy roll and the callbacks called twice
- A pawn whose partner in lovin' in separate beds didn't load with the save, as after removing the mod that adds the partner's race, ends its lovin' with no outcome and no error. Before, it logged an error, and a pawn with the love enhancer got part of the outcome with nobody
- When another mod changes whom a pawn's lovin' in separate beds is with while it goes on, the lovin' ends with each pawn's outcome with the partner it had lovin' with, also in lovin' loaded from a save. Before, the pawn whose job was changed got its outcome, pregnancy chance included, with the pawn its job named instead
- When another mod changes whose group lovin' a partner's job is in while the group goes on, that partner leaves the group with no outcomes, as a partner leaving early, also in a group loaded from a save, and when its job then names the starter of another group. Before, it got its outcomes with the whole group, while nobody in the group got any with it, or, named in another group, stayed in a group lovin' job that did nothing until that group ended
- Lovers in another mod's beds that list a pawn lying in them more than once, as bunk beds might, can have lovin' again. Before, the hourly lovin' check logged an error for them and started nothing. Lovers in separate beds that overlap, where each bed lists a pawn lying where they meet, now count from the bed they lie in. Before, they could be taken for lovers sharing a bed, and no lovin' started
- In a bed for three or more, as Three in a Bed and Polyamory Beds make, vanilla's lovin' job giver decides only about the first of a pawn's lovers lying in the bed. While Harmony is loaded, the bed now lists the lover this mod chose first while vanilla's job giver decides, so the job giver and every mod's patch on it decide about that lover. A job a patch still gives with another lover is turned to the chosen one, keeping whatever the patch set on it, though a later patch that checked that job judged the other lover. Without Harmony, a pawn whose first lover in the bed can't have lovin' now gets vanilla's lovin' job with the lover this mod chose. The diagnostic report says which is in use. Before, a pawn whose first lover in the bed was on cooldown or ruled out got no lovin' with another lover there who was free, the log blamed a mod patching vanilla's job giver, and other mods' rules for vanilla's lovin' judged the first lover, not the chosen one
- A lovin' approach whose duration factor isn't a number above 0, as only a broken one from another mod could have, is ignored in this mod's lovin', with one warning in the log. Before, lovin' with it ended at once or, with an infinite factor, could last for good
- With diagnostic logging on, each pawn's hourly room check is logged again after loading a save, the same one included. Before, a check that hadn't changed since the save stayed out of the log until the game was restarted or the logging switched off and on
- A group partner whom something ends as the group's outcomes are given, such as another mod's end-of-lovin' callback that interrupts it or an effect that downs it, gets its outcomes too. It stayed to the end, and the others already got theirs with it. Before, it got none
- The hourly lovin' check skips the room search for a pawn on lovin' cooldown, which can't start lovin' anyway, unless diagnostic logging is on, which still logs the room check. Most pawns in bed are on cooldown most of the time. In a test barracks of 60 beds, the search took about 40 to 60 µs per pawn, and the check on cooldown under half a microsecond, with nothing allocated
- A pawn whose group lovin' turns to lovin' as a pair as it starts, as when only one partner can still join, no longer goes back to bed after its next job. Before, the group job left a lie-down job in the pawn's queue behind the pair's own, so once its next job ended, the pawn walked back to bed and lay down, and napped if it was tired enough
- The group lovin' chance slider rounds to the nearest whole percentage. Before, it rounded down, so 100% showed only with the handle at the very end
- Diagnostic logging: the room check names why a lover has no lovin' chance (14 or younger, in extreme pain, or another mod), and messages say when a pawn's duty leaves no time for lovin'
- The README says that `GetPartnersInMyRoom` doesn't check whether each lover is free for lovin' now, and its example finds this mod whether or not its package ID has the `_steam` suffix. The `compatibility.md` file says that while Intimacy is active, Charmweavers' thralls never get their own lovin' memory, as lovers sharing a bed then get this mod's lovin' too
- About.xml names beds for three or more and safe removal among the changes, and links this changelog. The README's list of what's new names them too, and it says what the diagnostic report shows now
- The preview image is the same picture, saved without its unused alpha channel, at 198 KB instead of 273 KB
- For mod authors: the API is unchanged and its version stays 1. The README now promises that the names of this mod's three lovin' jobs won't change, so a mod that keeps its own list of lovin' jobs, or of jobs not to interrupt, can add them by name with no dependency. It also says that the list of partners an end-of-lovin' callback gets is shared with the other callbacks, so a callback copies it to keep or change it. With the new checkbox on, this mod's lovin' records none of the three "got lovin'" history events, so anything reacting to them doesn't see it. With Harmony loaded, this mod now patches `Pawn_JobTracker.ExposeData`, to save its lovin' jobs, and `Building_Bed.CurOccupants`, with a postfix that runs last and lists the lover this mod chose first only while vanilla's lovin' job giver is asked, so other mods' patches on that job giver see the bed's occupants in that order then. Both use the Harmony ID `githubcreaker.SameRoomLovin`. About.xml now loads this mod after Harmony
- For translators: 12 new texts, for the Ideoligions setting, the checkbox for ideoligion penalties and "Prepare to remove this mod"
- Tested in-game: a new scenario with 25 checks on each Ideoligions choice for the starter, partners and group members, the recheck as a group starts, a shared-bed spouse after a reform, and the penalties for all three events with the checkbox off and on; builds without each rule fail only their own checks, and every other scenario passes
- Tested in-game: a new scenario with lovers 14 or younger, pawns told to leave when their quest ends, guests and slaves as partners, and partners whose quest ends, who leave the map or die during pair or group lovin', with a save and reload, or who didn't load; another times the room search and the job giver in a 60-bed barracks; another loads a test mod that wraps vanilla's lovin' node; and the reload scenario runs with every supported mod loaded at once. Every test run now fails if a mod it asked for didn't load
- Tested in-game: new scenarios save during lovin' with Harmony and load the save with this mod, where the same jobs carry on with the same partners, and without it, where the only errors are the two about its world component, the only warnings are one per job from its job giver, and every pawn is a colonist who can be drafted. Another turns the new setting on without Harmony, checks that this mod's lovin' ends and none starts, that loading another game turns it off, and loads that save without the mod. Builds without each part fail only their own checks
- Tested in-game with Three in a Bed: a new scenario with 18 checks on lovin' in its beds with an extra sleeper, with the first lover on cooldown, ruled out by another mod or given no lovin' chance, with stand-in patches on vanilla's job giver that stop the starting pawn's lovin', stop the job with the chosen lover, or give a job with another lover, also with a stand-in patch on the bed's list of occupants and for a pawn this mod is asked about from within such a patch, and with vanilla's lovin' and group lovin' in such a bed. Another scenario with 10 checks runs without Harmony, in a test mod's bed three spots wide, and one with 12 checks runs with Polyamory Beds, in its beds for four and five, with the chosen lover past two others in the bed and group lovin' of five. The build before this change fails 11, 4 and 5 of their checks, and builds without each part of the change fail only their own checks. The scenario with every supported mod loaded at once loads Three in a Bed and Polyamory Beds too
- Tested in-game: the reservations scenario checks that a group turned to lovin' as a pair as it starts leaves no lie-down job queued; the build before this change fails only that check

## 1.4.1

Group lovin' holds its partners and beds, and checks them again as it starts.

- Group lovin' holds its partners and beds as vanilla's lovin' holds them for a pair:
  - A partner who leaves the group is let go at once, so others can rescue, tend or feed them; before, the starter held them until the group ended, up to about an in-game hour
  - No other lover's lovin' can take a group's starter; before, another lover's job giver could choose the starter and end the group early, giving the partner still in it their outcome early and the starter a second lovin'
  - Each partner holds its own bed, so no one can deconstruct or move it during lovin'
  - In a group loaded from a v1.4.0 save, each partner takes hold of its bed after loading, and one whose bed another pawn holds leaves the group, which goes on
- Group lovin' checks the starter and each partner again as it starts, with the job giver's own rules, and each partner again right before it is asked: the starter's cooldown, bed and other mods' start checks; each partner still in its bed in the same room, a lover with a lovin' chance, not in lovin' already, with its bed free, and other mods' partner checks. A partner left out is let go; with one partner left, the two have lovin' as a pair. Things only change between the job giver's choice and the start when another mod acts in between, or a pawn is stunned
- A group partner bonds psychically only once it has reached its bed: one still on its way when the group starts bonds when it gets there, and one who leaves first never does. Bonds form only within the final group
- A partner who hasn't reached its bed when the group ends gets nothing from it, and no one gets anything with them; before, the others got a lovin' memory with them and the starter a pregnancy roll
- If starting lovin' takes the starter away (another mod drafting it as a partner's old job ends, say), the start stops cleanly: partners already asked are let go and no one gets an outcome. Before, a group's partners could get outcomes from a group that never started, and lovin' in separate beds logged an error
- The lovin' history event is recorded once per partner, only while the starter still leads the group and that partner is still in it, and lovin' in separate beds bonds only if both are still in it after the event, as other mods can act on it
- Saves from v1.4.0 load as before: lovin' and groups in progress count as started, with every partner in its bed
- Diagnostic logging: messages say when group lovin' or lovin' in separate beds can't start after all and why, when a partner can't join as the group starts, when a partner leaves because another pawn holds its bed, and when a partner is ruled out because they are in lovin' already. A group's end message names only the partners who reached their beds
- For mod authors: start and partner checks are asked again as group lovin' starts, with the starter lying in its bed; a partner who never reached its bed gets no lovin'-finished call; `CurrentLovinPartners` returns a read-only list that may be shared (no new list for a pawn not in lovin'), so copy it to keep or change it. The API's version stays 1
- About.xml's mod notes say that Charmweavers' thralls get their own lovin' memory only from lovin' in a shared bed, as the README and compatibility.md already did
- Tested in-game: a new scenario with 29 checks on reservations and on starting group lovin', which earlier builds fail where each fix applies; every other scenario passes, including the ones with other lovin' mods

## 1.4.0

The Vanilla Expanded Framework's lovin' approaches in all lovin'.

- Lovin' approaches from the Vanilla Expanded Framework (`OskarPotocki.VanillaFactionsExpanded.Core`), which other mods add, now apply to this mod's lovin' in separate beds and groups too, as the framework applies them to vanilla's lovin'. Examples are ReSplice: Charmweavers' lovin' for hemogen and Vanilla Races Expanded - Highmate's lovin' for pleasure and psychic conception:
  - How long lovin' lasts: as long as the approach's duration factor says (Highmate's lovin' for pleasure, 25% longer); a group takes the longest among the starter's partners
  - The approach's change to the lovin' toil, such as Charmweavers' feeding effect. Approaches aim it at the job's first target, so a group's starter, whose first target is its bed, doesn't get it, and a partner who joins a group gets it only with the starter
  - The approach's effect at the end of lovin', such as the charmweaver feeding on its partner, for each partner given the full outcome
  - The approach's pregnancy chance already reached this mod's pregnancy roll
  - This mod reads the approaches by reflection, so it needs no dependency and does nothing while the framework isn't active; an approach whose toil change or end effect fails has only that part turned off, with a warning, and the other approaches carry on
- Group lovin' needs two partners who can join: with only one, the two have lovin' as a pair. A couple alone in a shared bed now gets vanilla's lovin' job whatever the group roll (this mod's while Intimacy is active), so mods that change vanilla's lovin', such as Yayo's Animation, apply to them; before, the group roll gave them this mod's group job about once in 20 tries at the default chance
- The hourly check for starting lovin' works out the lovin' interval once per lover, instead of twice for the first one
- Diagnostic logging: the report lists the lovin' approaches loaded and which parts are in use, with any that failed; the start message gives the approach's effect on how long lovin' lasts, outcome messages name the approach, and a message says when group lovin' has only one partner who can join
- About.xml's mod notes cover Yayo's Animation (Continued), Highmate and Charmweavers, with each mod's Workshop ID
- For mod authors: `SRL_LovePartnerRelationUtility.FindPartnersInMyRoom`, which was public but never part of the API, is now internal. `GetPartnersInMyRoom(Pawn)` stays public with the same signature, and the README now says that only `SameRoomLovinAPI` is supported
- Tested in-game with Yayo's Animation (Continued), which animates only lovers sharing a bed and leaves lovers in separate beds and groups lying still, as they do without it, and with Highmate's lovin' approaches, also with Intimacy, which then makes the pregnancy roll (see compatibility.md)

## 1.3.0

Works with Way Better Romance, and an API for other mods.

- Works with Way Better Romance (`divineDerivative.Romance`). Its patches on vanilla's lovin' job giver keep asexual pawns from starting lovin' and leave sex-repulsed partners out; while it is active, this mod's own lovin' (separate beds and groups) follows the same rules:
  - Asexual pawns don't start lovin'; an asexual lover who isn't sex-repulsed can still be asked
  - Sex-repulsed partners (asexual, with its asexual rating below 20%) are left out, alone and in groups
  - This mod's lovin' jobs are added to Way Better Romance's list of jobs its hookups and dates never interrupt, where vanilla's lovin' already is
  - This mod calls Way Better Romance's own checks by reflection, so it needs no dependency and does nothing while Way Better Romance isn't active; a check that is missing or fails is turned off with a warning
- Its lovin' interval and age settings, love relations and asexual lovin' memories already reached all lovin', through the vanilla code it patches
- Diagnostic logging: the report lists the Way Better Romance hooks, and messages say when its rules rule out a pawn or a partner
- An API for other mods, `SameRoomLovin.SameRoomLovinAPI` (version 1), callable by reflection with no dependency (see "For mod authors" in the README):
  - Start and partner checks, which keep pawns from starting lovin' or from being chosen for it, shared beds included
  - Lovin'-finished callbacks, called once per pawn at the end of this mod's lovin' with the pawns it got the full outcome with
  - Pregnancy handlers, which can take over this mod's pregnancy roll
  - `IsLovinJob` and `CurrentLovinPartners`, to tell lovin' jobs apart and see who is in lovin' with whom
  - A callback that throws is turned off with a warning naming its owner
- This mod's own hooks into Romance On The Rim, Intimacy and Way Better Romance now use the API, ahead of other mods' registrations, which are asked in the mods' load order (RimWorld runs mods' startup code in no set order)
- Diagnostic logging: the report lists the mods using the API and what each registered, with any callback turned off (the report is then a warning); messages name the owner of a check that rules a pawn out, and the mods whose end-of-lovin' callbacks ran or that took the pregnancy roll

## 1.2.0

Works with Intimacy - Friends n' Lovers.

- Works with Intimacy - Friends n' Lovers (`LovelyDovey.Sex.WithEuterpe`), which replaces vanilla's lovin' with its own. While it is active:
  - Lovers sharing a bed get this mod's own lovin' job instead of vanilla's, which would give them nothing of Intimacy's
  - Every lovin' from this mod follows Intimacy's rules for who can never have lovin', such as asexual pawns
  - Every lovin' raises each pawn's Intimacy need once, by what Intimacy's own lovin' gives (20%)
  - Pregnancy is left to Intimacy's own roll, once per pair, so its contraceptives and pregnancy chance setting apply
  - This mod calls Intimacy's own methods by reflection, so it needs no dependency and does nothing while Intimacy isn't active; a method that is missing or fails is turned off with a warning
- Loads after Intimacy (About.xml `loadAfter`). Loaded before it, Intimacy's patch can't find vanilla's lovin' job giver to remove, because this mod has already replaced it, and logs an error at startup
- Diagnostic logging: the report lists each hook into other lovin' mods and whether it works; outcome messages give Intimacy's need before and after, and the result of its pregnancy roll

## 1.1.1

Romance On The Rim's Romance need for every lovin'.

- Lovin' between separate beds and group lovin' now raise Romance On The Rim's Romance need, by 0.5 once per lovin' for each pawn, as Romance On The Rim's own patch does for vanilla's lovin'; lovers sharing a bed still get it from Romance On The Rim itself. This mod calls Romance On The Rim's own method by reflection, so it needs no dependency and does nothing while that mod isn't active; if the method is missing or fails, it logs a warning and turns the hook off. Tested in-game with Romance On The Rim 1.6.1.0
- Diagnostic logging: the report says whether the Romance On The Rim hook is in use, and outcome messages give each pawn's Romance need before and after

## 1.1.0

RimWorld 1.7 Update.

### Now a separate mod: Same Room Lovin' (Continued)

- New package ID githubcreaker.SameRoomLovin, marked incompatible with MarximusMaximus's marximus.SameRoomLovin, which it replaces; job and class names are unchanged, so existing colonies can switch over
- Supports RimWorld 1.7 only: the 1.5 and 1.6 folders are removed, and players on those versions can keep using MarximusMaximus's version
- Upstream's Workshop ID (About/PublishedFileId.txt) is removed; the first upload creates this mod's own Workshop item
- Authors, URL, description, README and LICENSE updated, with credit to Unreal and MarximusMaximus

### Changes

- Added support for 1.7 (Waylith engine)
- New 1.7 folder with a DLL rebuilt for .NET 10 against the 1.7 game assemblies
- Converted the project to SDK style; it now builds straight into 1.7/Assemblies
- `-p:DeployToRimWorld=true` makes the build also copy the mod into RimWorld's Mods folder, ready to test or upload, and copies back the Workshop ID that the first upload writes
- Removed the "SRL single" debug messages that were written to the log on every lovin' attempt; diagnostic logging, off by default, takes their place (see New settings)
- The cooldown after lovin' now comes from vanilla's own calculation, so game updates to it apply without a mod update; if an update removes or breaks it, the mod uses its own copy and logs a warning
- The settings page's text moved into Languages/English/Keyed/SameRoomLovin.xml, so it can be translated; the English wording is unchanged, and each outdoor option's tooltip now has its explanation and its own text as two paragraphs
- Lovers sharing a bed now get vanilla's own lovin' job, from vanilla's own job giver, so other mods' changes to vanilla lovin' (such as ReSplice: Charmweavers' lovin' for hemogen, or lovin' animations) work for them; lovin' between separate beds and group lovin' still use this mod's own jobs

### Fixes

- Saving during group lovin' no longer causes errors when the save is loaded: the group is now stored in the saved jobs instead of an unsaved world component
- Lovin' jobs can no longer be paused and resumed later (as in vanilla), which could force a partner back into lovin' from anywhere, and could throw an error
- With several partners in the room, the partner chosen is now checked like vanilla's: no lovin' with a partner who is starving, bleeding, in labor or in too much pain
- Patients in hospital beds are no longer pulled into lovin'
- No pregnancy when the child's combined genes would exceed the metabolism limits, with vanilla's message (as in vanilla 1.7)
- Hediffs that shorten the lovin' cooldown (Anomaly's pleasure pulse) now do so, as in vanilla 1.7
- Vanilla Races Expanded - Highmate's Lovin' need is now refilled by this mod's lovin', since Highmate refills it in vanilla's cooldown calculation, which the mod now uses; tested in-game with Highmate for shared beds, separate beds and groups
- Group lovin' no longer ends for everyone when one partner leaves; a partner who leaves early gets nothing from the group, and no one else gets anything with them
- A partner who loses consciousness during group lovin' now leaves it, instead of staying in and counting

### New settings

- "In group lovin', what members get from each other": all participants receive everything (default, as before); mood thoughts for all but history events, pregnancy and psychic bonds only between lovers; or only lovers receive anything
- "Beds outdoors": the game counts all outdoor ground as one room. Outdoors counts as its own room regardless of distance (default, as before); only within 24, 12 or 6 cells; or enclosed rooms only. Lovers sharing a bed outdoors can always have lovin'
- "Diagnostic logging" (off by default), for reporting problems: writes what the mod decides to the game's log, on lines starting with [Same Room Lovin']. A report at startup, and when the setting is turned on, gives the mod's version and settings, whether its lovin' is in the Humanlike think tree, directly or through a subtree (flagging a mod that replaced it), the lovin' jobs, every mod's Harmony patches on lovin' code, and the mod list. While it is on, the log also says which lovers each pawn in bed could have lovin' with, why others are ruled out, and the chance to start (only when that changes: the chance when it appears, drops to none or moves by more than a quarter), why lovin' does or doesn't start, and how it ends, with the cooldown and pregnancy result. A group's outcomes come as one message per member, so a group of 8 writes 17 messages when it ends rather than 65
- Partners in beds outdoors are now found from the map's list of beds instead of by going through every thing on the outdoor ground

## 1.0.2

This version and those below were released by MarximusMaximus as Same Room Lovin' (marximus.SameRoomLovin). The last of them, 1.0.3, has no entry of its own.

RimWorld 1.6 Update.

### Changes

- Renamed GitHub repo
- Made multi-version compatible
- Added support for 1.6
- Updated URLs
- Update license

## 1.0.1

RimWorld 1.5 Update.

### Changes

- Recompiled/repackaged for 1.5. (If the OG updates, let me know so I can remove this one.)
- Modified solution file for easier maintenance of other files.
- Changed references from CanCreatePsychicBondBetween_NewTemp to CanCreatePsychicBondBetween and recompiled.
- Git-ified the project
- Added a version number
