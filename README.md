# Same Room Lovin' (Continued)

Allows pawns to initiate lovin' with any (or every) lover they share a bedroom with.
Also lovin' with single beds.

This is an update of Same Room Lovin' for RimWorld 1.7. The previous version, "Same Room Lovin' (1.5, 1.6)" by MarximusMaximus (`marximus.SameRoomLovin`, last released as v1.0.3), hasn't been updated for 1.7. Version 1.1.0 carries it on with bug fixes and new settings. The new settings default to the old behavior.

- Version: 1.5.8, for RimWorld 1.7
- Package ID: `githubcreaker.SameRoomLovin`
- Source: <https://github.com/githubcreaker/rimworld-same-room-lovin>
- Steam Workshop: <https://steamcommunity.com/sharedfiles/filedetails/?id=3852634194>

## What's new since the previous version

- **RimWorld 1.7:** rebuilt for the 1.7 game (.NET 10).
- **Saving during group lovin'** no longer causes errors when the save is loaded.
- **Safe to remove mid-game:** a save made with Harmony loaded, or without it while **Prepare to remove this mod** is on, loads without the mod (see [Adding or removing it mid-game](#adding-or-removing-it-mid-game)).
- **Partners are checked like vanilla's lovin':** no lovin' with a partner who is starving, bleeding, in labor, in too much pain, or a patient in a hospital bed.
- **The lovin' chance with several lovers in the room** counts only those who can have lovin' now, as the average of their chances, and the partner is picked by each one's chance. Before, it was always the chance with the first lover found, even one on cooldown.
- **Vanilla 1.7 rules:** pregnancy respects the gene metabolism limits, and Anomaly's pleasure pulse shortens the lovin' cooldown.
- **Ideology:** a setting decides whether ideoligions limit lovin' in separate beds and groups: ignore them (the default, as before), follow the game's rule for sharing a bed, or also avoid lovin' that an ideoligion penalizes. Another setting turns off ideoligions' mood and opinion penalties for this mod's lovin' (see [Settings](#settings)).
- **Works better with other lovin' mods:** lovers sharing a bed get vanilla's own lovin', and every lovin' ends with vanilla's own cooldown calculation (see [Compatibility with other mods](#compatibility-with-other-mods)).
- **Beds for three or more:** lovers sharing one get vanilla's lovin' with the lover this mod chose, and group lovin' works there (see [Compatibility with other mods](#compatibility-with-other-mods)).
- **Group lovin'** carries on when one partner leaves or loses consciousness, a partner who leaves early gets nothing from the group and counts for no one, it holds its partners and beds as vanilla's lovin' does, and lovin' jobs are no longer paused and resumed later.
- **Partner names** appear in the selected pawn's current job. The job and any duty, such as forming a caravan, share two lines. A count tells you how many names didn't fit. In the standard inspection pane with Harmony, hover over either line to see the list. For very large groups with long names, the top of the tooltip can extend offscreen. RimWorld's tooltips don't scroll. Harmony also adds the partner's name to vanilla's shared-bed job there. [RimHUD has its own display limits](COMPATIBILITY.md#rimhud).
- **New settings:** what group members get from each other, how beds outdoors count, and, when needed, one to prepare for removing the mod. Three buttons reset all saved settings at once (see [Settings](#settings)).
- **No log spam:** the debug message written on every lovin' attempt is gone. In its place, diagnostic logging, off by default, explains what the mod decides when you report a problem (see [Reporting a problem](#reporting-a-problem)).
- **Translatable:** the settings page's text can now be translated (see [Translating](#translating)).
- **For mod authors:** an API, callable by reflection with no dependency, to keep pawns from lovin', add to its outcome, take over its pregnancy roll and see who is in lovin' (see [For mod authors](#for-mod-authors)).

The full list is in [CHANGELOG.md](CHANGELOG.md).

## Switching from the previous version

The two versions can't run together, and the Mods screen flags them as incompatible. Job and class names are unchanged, so existing colonies can switch over:

1. In Mods, deactivate (or unsubscribe from) Same Room Lovin' (1.5, 1.6), and activate Same Room Lovin' (Continued) in its place.
2. Load your colony. RimWorld warns "Mods mismatch", because the save lists the previous version. Choose **Load anyway**; "Load mod list from save" would bring the previous version back.
3. Check the settings. They are stored per mod, so they start at their defaults, including Group Lovin' Chance at 5%.

Switching with a save made while nobody is in the middle of lovin' is the safest.

Players on RimWorld 1.5 or 1.6 can keep using the previous version.

## Adding or removing it mid-game

The mod is safe to add to an existing save. It needs no setup, and pawns start using it the next time they lie down in bed.

With [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) loaded, as it is in most modded games, the mod is also safe to remove at any time. It saves a pawn in the middle of its lovin' as doing the game's own Wait job, and keeps its own part of the job in a separate entry that RimWorld skips once the mod is gone. Loaded without the mod, those pawns end the wait within a moment and go on as usual. Harmony stays optional. The mod also uses it for partner names and [beds for three or more](#compatibility-with-other-mods).

Whenever the mod settings show **Prepare to remove this mod**, load the game you want to remove the mod from, turn the setting on, and save while it is on. It is shown when the mod can't save its lovin' as above, which is without Harmony, or if its Harmony patch for saving failed. While it is on, the mod starts no lovin' of its own and ends any in progress, even with the game paused, and lovers sharing a bed still get vanilla's lovin', which loads without the mod. While Intimacy is active, lovin' in a shared bed is this mod's too, so it stops as well. Then load that save without the mod. The setting applies only to the game in progress, so at the title screen the settings show a line saying to load the game first instead of the checkbox. It isn't saved, and loading a save, starting a new colony or restarting the game turns it off, so the mod works as usual if it is added back later.

Either way, the first load without the mod logs two one-time errors about the mod's missing world component, "Could not find class SameRoomLovin.SRL_WorldComp" and "SaveableFromNode exception: System.ArgumentException: Can't load abstract class RimWorld.Planet.WorldComponent". It also logs a warning, "Could not find think node with key", for each pawn whose lovin' this mod started and that was still going when the game was saved, vanilla's lovin' in a shared bed included. All of them are harmless and don't come back after the next save.

A save made in the middle of this mod's lovin' with neither Harmony nor the setting on doesn't load cleanly without the mod. That includes saves made with version 1.4.1 or earlier, so load such a save once with this version and save it again, with Harmony or with the setting on, before removing the mod. RimWorld can't end a job whose mod is gone, so pawns saved in the middle of this mod's lovin' keep a broken job and log errors every tick. They are left half-loaded, still on the map but missing from the colonist bar and the colony's count. Drafting them doesn't help, as the draft button fails on the broken job too. Saving that game keeps the damage, even if the mod is added back. If it happens, go back to a save from before the removal, load it with the mod still active, save it with Harmony or with the setting on, and then remove the mod.

## Settings

In Options > Mod options > Same Room Lovin', three buttons at the top reset all saved settings at once. **Classic Default** returns to the defaults given below, which a new installation starts with. **Moderate Default** and **Restrictive Default** return to the same defaults except for three settings. Each button's tooltip lists what it sets.

| Setting | Classic Default | Moderate Default | Restrictive Default |
| --- | --- | --- | --- |
| In group lovin', what members get from each other | everything | mood thoughts for all, the rest for lovers only | only lovers receive anything |
| Beds outdoors | any distance | within 12 cells | enclosed rooms only |
| Ideoligions | ignored | only lovers whose ideoligions would let them share a bed | also no lovin' that their ideoligions penalize |

The buttons set the ideoligion settings even while Ideology isn't active. They leave **Prepare to remove this mod**, which isn't saved, as it is.

The settings are:

- **Group Lovin' Chance** (default 5%): how often lovin' starts with every lover in the room at once instead of one. When only one of them can join, the two have lovin' as a pair, as when the roll fails. Group lovin' needs a pawn with two or more love partners (lovers, fiancés or spouses) in the room. If a new romance would take a pawn past the number of relationships its ideoligion allows, the game ends only as many as needed, its least-liked lovers first, then fiancés, and never a marriage, so a married pawn who has an affair has two partners, even without DLCs. With Ideology, an ideoligion can allow more partners, and other mods can too.
- **In group lovin', what members get from each other** (default: all participants receive everything, as before): the lovin' mood thought, the lovin' history events, a pregnancy chance and a psychic bond chance. Choose between everyone getting everything with everyone, mood thoughts for all but the rest only between lovers, or only lovers getting anything from each other. When ideoligions follow bed sharing (see below), members who get the history events from each other must be allowed by their ideoligions to share a bed, so two spouses of the same pawn whose ideoligion allows lovin' only between spouses can be in the same group only when the rest happens only between lovers. A group keeps the choice it started with to its end, so a change applies to groups that start after it.
- **Beds outdoors** (default: outdoors counts as its own room, regardless of distance, as before): the game counts all outdoor ground as one room. Choose whether partners in separate beds outdoors count at any distance, only within 24, 12 or 6 cells of each other, or never. Lovers sharing a bed always can.
- **Ideoligions** (shown only with Ideology; default: ignore them, as before): whether ideoligions limit lovin' in separate beds and groups. Vanilla's lovin' needs a shared bed, and the game lets two pawns share a bed only when both ideoligions allow it; lovers sharing a bed can always have vanilla's lovin' as a pair. Choose between:
  - ignoring ideoligions: lovin' with any lover in the room, with their precepts' penalties afterward, as in earlier versions;
  - only lovers whose ideoligions would let them share a bed: no lovin' with a lover who isn't a spouse when either ideoligion allows physical love only between spouses, and none at all when either prohibits it. In group lovin', members who get the history events from each other must be allowed to share a bed too. Spouses whose ideoligion holds physical love horrible can still have lovin', as in a shared bed, with its penalty;
  - also no lovin' that either pawn's ideoligion penalizes, such as between those spouses. A lover sharing the bed whose lovin' is penalized is left out of group lovin', which only this mod gives. Only the two pawns' own ideoligions count: those who follow another can still disapprove when they learn of it. Turning on the next setting doesn't change which lovin' this rules out, but those who follow another ideoligion no longer disapprove.
- **No ideoligion penalties for this mod's lovin'** (shown only with Ideology; default off): this mod's lovin' records no "got some lovin'" history events, so ideoligions give no mood or opinion penalty for it, to the pawns or to those who know of it. Anything else that reacts to those events, such as another mod's precept, doesn't see this mod's lovin' either. It covers lovin' in separate beds and groups, and, while Intimacy is active, in shared beds too.
- **Diagnostic logging** (default off): writes what the mod decides to the game's log, for reporting problems (see [Reporting a problem](#reporting-a-problem)).
- **Prepare to remove this mod** (shown only without Harmony or if its Harmony patch for saving failed; the checkbox appears only while a game is loaded, and at the title screen a line says to load the game first; off whenever a game is loaded or started): ends this mod's lovin' and starts none, so that a save made while it is on loads without the mod (see [Adding or removing it mid-game](#adding-or-removing-it-mid-game)).

## Compatibility with other mods

Lovers sharing a bed get vanilla's own lovin' job, from vanilla's own job giver, so mods that change either work for them as they do without this mod. Lovin' between separate beds and group lovin' use this mod's own jobs. Mods that change vanilla's lovin' job, or its job giver that decides who starts lovin' with whom, don't see those, so their changes don't apply there, unless this mod gives them itself (see Romance On The Rim, Way Better Romance and ReSplice: Charmweavers below). While Intimacy, which replaces vanilla's lovin', is active, lovers sharing a bed get this mod's own job too (see Intimacy below). Every lovin' ends with vanilla's own cooldown calculation, so mods that hook that apply to all of it.

What that means for some mods:

- **Vanilla Races Expanded - Highmate** (tested in-game with Highmate and the Vanilla Expanded Framework): every lovin' refills the Lovin' need, because Highmate refills it from vanilla's cooldown calculation. Its special lovin' memories and psychic bonds work too, for lovers sharing a bed, in separate beds and in groups, including after saving and loading during group lovin'. So do its lovin' approaches: lovin' for pleasure lasts longer and never makes a pregnancy, and psychic conception makes this mod's pregnancy roll certain. With Intimacy active, Intimacy's own pregnancy roll decides instead (see below), so its contraceptives still prevent a pregnancy, and its pregnancy chance setting below 100% makes one less likely.

- **Romance On The Rim** (tested in-game with it): every lovin' raises its Romance need. Lovers sharing a bed get it from Romance On The Rim's own patch on vanilla's lovin'; for lovers in separate beds and in groups, and while Intimacy is active for lovers sharing a bed too, this mod calls Romance On The Rim's own method at the end of its lovin', once per pawn, as vanilla's lovin' does. It needs no dependency, and does nothing while Romance On The Rim isn't active.

- **Intimacy - Friends n' Lovers** (tested in-game with it): Intimacy replaces vanilla's bedtime lovin' with its own, which pawns seek out while awake when its Intimacy need runs low. This mod's lovin' between lovers in bed carries on alongside it, and while Intimacy is active, every lovin' from this mod, shared beds included, follows Intimacy:
  - pawns that Intimacy never lets have lovin', such as asexual ones, get none;
  - each pawn's Intimacy need rises once per lovin', by as much as from Intimacy's own lovin' (20%);
  - pregnancy is left to Intimacy's own roll, once per pair, so its contraceptives and its pregnancy chance setting apply.

  Both mods use vanilla's lovin' cooldown, so lovin' from one makes the other wait too. Intimacy's recreation gain during lovin' and its lovin' frequency setting apply only to its own lovin'. This mod calls Intimacy's own methods, needs no dependency, and does nothing while Intimacy isn't active. Load this mod after Intimacy, as its About.xml asks: loaded before it, Intimacy logs an error at startup, because vanilla's lovin' job giver, which it removes, is already gone.

- **Way Better Romance** (tested in-game with it): its lovin' interval and age settings, love relations added by race mods and its asexual lovin' memories apply to all lovin', through the vanilla code it patches. Its rules for vanilla's lovin' apply to this mod's too, while it is active:
  - asexual pawns don't start lovin', though an asexual lover who isn't sex-repulsed can be asked;
  - sex-repulsed partners (asexual, with Way Better Romance's asexual rating below 20%) are left out, in separate beds and in groups;
  - its hookups and dates never interrupt this mod's lovin', as they never interrupt vanilla's.

  Lovers sharing a bed get vanilla's lovin' job, which Way Better Romance patches itself; while Intimacy is active, they get this mod's job, which follows the same rules. With both mods, Intimacy's own rule comes first, and asexual pawns get no lovin' at all. This mod calls its own checks, needs no dependency, and does nothing while Way Better Romance isn't active.

- **ReSplice: Charmweavers** (tested in-game with Charmweavers and the Vanilla Expanded Framework): its no-libido gene stops lovin' of every kind, and lovin' for hemogen works for all lovin': its lower pregnancy chance, its longer lovin', and the charmweaver feeding on its partner at the end. Lovers sharing a bed get it from the framework's own patches on vanilla's lovin'; for lovers in separate beds and in groups, and while Intimacy is active for lovers sharing a bed too, this mod calls the framework's own methods. It needs no dependency, and does nothing while the framework isn't active. Other mods' lovin' approaches through the framework, such as Highmate's, get the same. Going by its source code, the thrall's lovin' thought still applies only to lovers sharing a bed, and not even to them while Intimacy is active, since their lovin' is this mod's job then.

- **RimHUD** shows names for separate beds and groups in its one-line Activity row. Its tooltip shows the same report, including the count if names were left out. Vanilla's shared-bed job still reads "Lovin'" there.

- **Animation mods** that pick the lovin' animation by vanilla's job, such as Yayo's Animation (Continued), tested in-game: only lovers sharing a bed get it, and no one while Intimacy is active, since their lovin' is this mod's job then. Lovers in separate beds and in groups lie still in their beds, as they do without it.

- **Beds for three or more**, such as Three in a Bed's beds with an extra sleeper and Polyamory Beds' beds for three, four and five (tested in-game with both): lovers sharing such a bed get vanilla's lovin' job with the lover this mod chose, the extra sleeper included, and group lovin' works there too. Vanilla's own lovin' job giver decides only about the first of a pawn's lovers lying in the bed, so while Harmony is loaded this mod lists the lover it chose first while that job giver decides, and other mods' rules for vanilla's lovin' judge the right lover. Without Harmony, as with a bed for three that a mod adds with XML alone, this mod gives vanilla's job with the lover it chose when the first lover can't have lovin' now (tested in-game too).

[COMPATIBILITY.md](COMPATIBILITY.md) lists every mod checked so far, with its Steam Workshop and source links, how it was checked, and the versions tested.

## For mod authors

This mod's lovin' between separate beds and group lovin' use its own jobs, which patches on vanilla's lovin' job and job giver don't see. A mod can instead register with `SameRoomLovin.SameRoomLovinAPI` to:

- keep pawns from starting lovin', or from being chosen as a partner;
- add to what pawns get when this mod's lovin' ends;
- take over its pregnancy roll;
- tell lovin' jobs apart and see who is in lovin' with whom.

This mod's own hooks into Romance On The Rim, Intimacy and Way Better Romance use the same API, and so do the effects of the Vanilla Expanded Framework's lovin' approaches at the end of lovin'.

Every method takes and returns only .NET and RimWorld types, so you can call them by reflection, with no reference to this mod's assembly and no dependency on it. Register once, at startup:

```csharp
[StaticConstructorOnStartup]
public static class SameRoomLovinSupport
{
    static SameRoomLovinSupport()
    {
        // Ignoring the "_steam" the game adds to a Workshop copy's package ID when the mod is also in the Mods folder.
        if (ModLister.GetActiveModWithIdentifier("githubcreaker.SameRoomLovin", ignorePostfix: true) == null)
        {
            return;
        }
        Type api = GenTypes.GetTypeInAnyAssembly("SameRoomLovin.SameRoomLovinAPI");
        if (api == null)
        {
            return; // a version from before the API (1.2.0 and earlier)
        }
        // Asexual pawns don't start lovin' (null lets them; any other string, even "", rules them out).
        api.GetMethod("AddStartCheck").Invoke(null, new object[]
        {
            "your.packageid",
            new Func<Pawn, string>(pawn => pawn.story?.traits?.HasTrait(TraitDefOf.Asexual) == true ? "asexual" : null),
        });
        // Something of your own for each pawn when this mod's lovin' ends.
        api.GetMethod("AddLovinFinished").Invoke(null, new object[]
        {
            "your.packageid",
            new Action<Pawn, IReadOnlyList<Pawn>>((pawn, partners) => YourMod.GiveLovinOutcome(pawn, partners)),
        });
    }
}
```

The methods of `SameRoomLovinAPI`:

| Method | What it does |
| --- | --- |
| `int Version` | The API's version: 1. It goes up whenever the API changes. |
| `AddStartCheck(string owner, Func<Pawn, string> whyNot)` | Asked before a pawn in bed starts lovin', and again as its group lovin' starts. Return null to allow it, or a reason to rule the pawn out. |
| `AddPartnerCheck(string owner, Func<Pawn, Pawn, string> whyNot)` | Asked for each lover the pawn could start lovin' with, alone or in a group, with the pawn and that lover, and again for each partner as group lovin' starts. Never asked about two partners in the same group (see below). Return null to allow the lover, or a reason to leave them out. |
| `AddLovinFinished(string owner, Action<Pawn, IReadOnlyList<Pawn>> finished)` | Called when one of this mod's lovin' jobs ends, once for each pawn that got the full outcome (the mood memory, the cooldown and a pregnancy roll), after it, with the pawns it got it with. That list is read-only and shared with the other callbacks, so copy it to keep or change it. |
| `AddPregnancyHandler(string owner, Func<Pawn, Pawn, bool> handled)` | Called where this mod would roll pregnancy, with the pawn and its partner. Return true when you have dealt with pregnancy, so this mod doesn't roll, or false to leave it the roll. |
| `bool IsLovinJob(JobDef def)` | True for vanilla's lovin' job and this mod's three. |
| `IReadOnlyList<Pawn> CurrentLovinPartners(Pawn pawn)` | Who is in lovin' with the pawn right now, in vanilla's job or this mod's: its partner, or everyone else still in its group (not all of whom need be its lovers). Empty when it isn't in lovin', and once its partner's side of the lovin' has ended, even before its own job ends at its next tick, or some ticks later in a group of more than eight. The list is read-only and may be shared, so copy it to keep or change it. |

Things to know:

- **Owner:** your package ID. Warnings and the diagnostic report use it. Registering the same callback twice under the same owner adds it once.
- **Lovers sharing a bed:** this mod's job giver, which replaces vanilla's in the Humanlike think tree, decides who starts lovin', so start and partner checks apply to lovers sharing a bed too. They then get vanilla's lovin' job, which calls neither the lovin'-finished callbacks nor the pregnancy handlers: give them what you want by patching vanilla's lovin' (`JobDriver_Lovin`), as you would without this mod. While Intimacy is active, they get this mod's job instead, and both apply.
- **Partners in the same group:** group lovin' asks partner checks about the starter and each partner, never about two partners with each other, lovers or not. By default those two still get the full outcome together (the mood thought, the lovin' history events, a pregnancy roll and a psychic bond chance), whatever your check would say about them. The player's settings decide that. **In group lovin', what members get from each other** can limit it to lovers, and **Ideoligions** can keep two partners whose ideoligions forbid it out of the same group.
- **Order:** this mod's own hooks are asked first, then other mods' in the mods' load order (RimWorld runs mods' startup code in no set order, so registering earlier doesn't put you first). A check that rules a pawn out stops the later checks, and the first pregnancy handler that returns true takes the roll.
- **Pregnancy is asked twice per pair**, once in each pawn's outcome, as vanilla's lovin' rolls in each. To roll once per pair, roll only when `pawn.thingIDNumber < partner.thingIDNumber`, and return true from both calls. While Intimacy is active, its own handler comes first.
- **Outcomes, not start and end:** `AddLovinFinished` reports the outcome. Lovin' between two pawns gives it however it ends, interrupted or not, as vanilla's does, unless its partner is gone, as one that didn't load with a save is. In group lovin', the starter gets the full outcome with every member; members who aren't lovers get it from each other only when the group-outcome setting says so, and a member who leaves early, or hasn't reached its bed when the group ends, gets nothing and no call.
- **Ending a pawn's job from a callback:** drafting or downing a pawn ends its lovin' job. If that pawn's own outcome is still being given (the callback is called for it, or for a partner while it is), the game logs an error as it clears the job, as it would for vanilla's lovin'. The pawn still gets its outcome once. To change what a pawn does, do it on a later tick.
- **Threads and timing:** callbacks run on the main thread. Most come during the game's ticks, but not all: lovin' that is interrupted, for example by drafting a pawn, ends and gives its outcome at once, which can be outside a tick. When group lovin' with more than eight members ends, the members finish a few at a time, so their calls come over several ticks, the more the larger the group. Checks are asked often, every hour for each pawn in bed and each lover in its room, again each time it could start lovin', and again as group lovin' starts, so keep them cheap and free of side effects.
- **Lifetime:** registrations last until the game closes, through every save loaded and colony started, so read what you need from the pawns rather than keeping a map or game.
- **Failures:** a callback that throws is turned off, with a warning naming its owner, until the game restarts. The others carry on.
- **Later versions** add methods under new names and raise `Version`; these names will not get overloads, so `GetMethod(name)` keeps finding them.
- **Job names:** this mod's three lovin' jobs are the `JobDef`s `SRL_Lovin_Standard` (lovin' between two pawns), `SRL_Lovin_Group_Primary` (the pawn that starts group lovin') and `SRL_Lovin_Group_Secondary` (each partner who joins it). Their names won't change, so a mod that keeps its own list of lovin' jobs, or of jobs not to interrupt, can add them by name with no dependency. `DefDatabase<JobDef>.GetNamedSilentFail("SRL_Lovin_Standard")` returns null while this mod isn't loaded. To ask about a pawn's current job, `IsLovinJob` covers vanilla's lovin' job too.
- **Only `SameRoomLovinAPI` and the job names are supported.** This mod's other public classes and methods can change between versions, except one older than the API, from the version this mod continues: `SRL_LovePartnerRelationUtility.GetPartnersInMyRoom(Pawn)`, which keeps its signature. It returns the lovers lying in a bed in a pawn's room, with their beds (null when there are none), as far as the room, the outdoor-beds setting, vanilla's lovin' chance and the Ideoligions setting allow. Lovers in hospital beds are left out, and so, while **Prepare to remove this mod** is on, are lovers in other beds, and while Intimacy is active every lover. It doesn't check whether each lover is free for lovin' now (on cooldown, already in lovin', ruled out by another mod, or reserved). This mod checks that each hour, for a pawn's lovin' chance, and again as it chooses a partner.
- **Diagnostic logging** (see [Reporting a problem](#reporting-a-problem)): the report lists each mod registered and what it registered, with any callback turned off. A check that rules a pawn out is named with its reason and owner, and the outcome messages name the mods whose callbacks ran.

## Reporting a problem

If lovin' doesn't happen when it should, or another mod's lovin' doesn't work with this one, a log written with diagnostic logging on shows why:

1. In Options > Mod options > Same Room Lovin', turn on **Diagnostic logging**. It stays on, across restarts, until you turn it off.
2. Play until the problem happens. For lovin' that never starts, let the lovers spend a few in-game hours in bed.
3. Share the game's log file, `Player.log`, for example through a paste site, and say what you expected to happen. In the game's Options, **Log file folder** (Windows) or **Log file location** (Mac and Linux) shows where it is. The game starts a new log each time it launches and keeps the last one as `Player-prev.log`, so share the log before restarting the game, or share `Player-prev.log`.
4. Turn diagnostic logging off again.

What it logs, on lines starting with `[Same Room Lovin']`:

- **A report** when the game starts and when the setting is turned on: the mod's version and settings; where the lovin' cooldown comes from; whether its lovin' is in the Humanlike think tree, which colonists think with (another mod replacing it shows as a `PROBLEM`, and the report is then logged as a warning); the lovin' jobs and the mods they come from; every mod's Harmony patches on lovin' code; this mod's hooks into other lovin' mods (Romance On The Rim's Romance need; Intimacy's rules, need and pregnancy roll; Way Better Romance's rules; the Vanilla Expanded Framework's lovin' approaches), and whether each works; whether Harmony is loaded and the mod saves its lovin' so that it can be removed; how beds for three or more are handled; which lovin' jobs name the partners, and whether long lists have a tooltip; other mods using this mod's API (see [For mod authors](#for-mod-authors)); and the active mods in load order.
- **For each pawn in bed with a lover:** which lovers it could have lovin' with, and why the others are ruled out, such as not in bed, in another room, too far away outdoors, in a hospital bed, starving, bleeding or in labor, or, under the Ideoligions setting, an ideoligion that forbids the two sharing a bed or penalizes their lovin' (with the precept that does); which of the lovers it could have lovin' with can't start lovin' now, and why; and the chance to start, with those who can. This is logged only when it changes, and again after a save is loaded or a colony started.
- **Each time lovin' could start:** why it does or doesn't, such as a cooldown, a partner reserved by another pawn's job or in lovin' already, a pawn Intimacy never lets have lovin', another mod's check through this mod's API, a group member whose ideoligion rules out lovin' with another member, a duty that leaves no time for lovin', such as leaving the map, or, for lovers sharing a bed, vanilla's job giver or a mod patching it giving no job. As group lovin' starts, why the starter or a partner no longer qualifies.
- **How each of this mod's lovin' jobs ends,** and what each pawn gets from it: the cooldown, the pregnancy chance and its result, Romance On The Rim's Romance need when that mod is active, Intimacy's need and pregnancy roll when Intimacy is active, other mods' end-of-lovin' callbacks and pregnancy handlers, and in group lovin', what members who aren't lovers get from each other.

The game stops writing to its log after 10,000 messages, so leave the setting off when you aren't troubleshooting.

## Translating

The settings page, its title and the current job's partner list can be translated. [TRANSLATING.md](TRANSLATING.md) shows how to translate them, give a job its own status text and check the result.

## Credits

- Original mod by Unreal: <https://steamcommunity.com/sharedfiles/filedetails/?id=2884500441>
- Versions for RimWorld 1.5 and 1.6 by MarximusMaximus: <https://github.com/MarximusMaximus/rimworld-same-room-lovin>

## Building

The `Same Room Lovin` folder holds the mod's own files, the ones RimWorld loads (`About`, `1.7` and `Languages`). The C# code, and the XML that each build copies into `1.7`, are in `Source`.

RimWorld 1.7 runs on .NET 10, so you need the .NET 10 SDK (or Visual Studio 2026 / Rider 2026). From the repository root:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release
```

This writes `Same Room Lovin/1.7/Assemblies/SameRoomLovin.dll`. The project compiles against the game's own `Assembly-CSharp.dll`, `UnityStubs.dll` and `Waylith.dll`, and against Harmony's `0Harmony.dll` from the [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) mod, which the mod uses only when Harmony is loaded and doesn't ship. The build looks in the default Steam library or the one selected with `-p:RimWorldInstallDir="/path/to/RimWorld"`. To override the paths separately, pass the folder that holds the game's files and the path to `0Harmony.dll` (in the Harmony mod's `1.7/Assemblies` folder):

```bash
dotnet build Source/rimworld-same-room-lovin -c Release -p:RimWorldManagedDir="/path/to/folder" -p:HarmonyAssembly="/path/to/0Harmony.dll"
```

Edit the XML in `Source/rimworld-same-room-lovin/Defs` and `Patches`; each build copies it into `Same Room Lovin/1.7/Defs` and `Same Room Lovin/1.7/Patches`. A file deleted from the source must also be deleted from `Same Room Lovin/1.7` by hand.

### Deploying to RimWorld's Mods folder

To build and also copy the mod into RimWorld's `Mods` folder, ready to test or upload:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release -p:DeployToRimWorld=true
```

Direct deployment works offline with the usual build tools. In an IDE,
select Release and set `DeployToRimWorld` to `true`. Deployment requires a
Release build. Ordinary builds and design-time checks leave `Mods` alone.

This mirrors what's in the `Same Room Lovin` folder into `Mods/SameRoomLovin-Continued`, and deletes any other files in that folder, so it holds only the mod's files. On macOS it finds the `Mods` folder in the default Steam install, which from RimWorld 1.7.5031 is inside `RimWorld.app`: `RimWorld.app/Mods` in the game's folder. Anywhere else, pass it:

```bash
dotnet build Source/rimworld-same-room-lovin -c Release -p:DeployToRimWorld=true -p:RimWorldModsDir="/path/to/RimWorld/Mods"
```

To change the copy's name, pass `-p:RimWorldModFolderName=Name`. Deployment runs after the build copies the Defs and Patches XML. It refuses a folder with another mod's files, links or a Git checkout, a folder overlapping the source and a build that writes the DLL elsewhere.

A plain build doesn't deploy. Settings are stored per mod folder, so this copy has its own, separate from a Workshop copy's.

### Shared development tools

[`rimworld-common`](https://github.com/githubcreaker/rimworld-common) supplies
shared checks and a game test runner. Players can use the mod without these
tools. With Git and Python 3.14 or newer, run these commands from the mod's
repository root without starting RimWorld.

```bash
python3 -I Tests/run.py validate
python3 -I Tests/run.py xml
```

[GitHub Actions](.github/workflows/xml.yml) runs the
[shared workflow](https://github.com/githubcreaker/rimworld-common#check-mods-on-github)
at the pinned `rimworld-common` commit. It checks the pin, XML, game profile
and scenario tests on Python 3.14 and the latest stable Python 3 release
(`3.x`). If `python3 --version` shows an older version, use `python3.14`
in the commands above.

The `Build the C# code` job compiles the mod and its in-game tests without
RimWorld installed. A compiler warning in the mod's code fails the job.
Release builds still use the installed game.

Direct builds of the mod use [ModBuild.targets](Tests/ModBuild.targets) from this
checkout. They work without a separate copy of `rimworld-common`.
[Directory.Build.targets](Directory.Build.targets) gives CodeQL the RimWorld
and Harmony types from NuGet when the game is absent. Builds with the game
installed use the local DLLs. [Update the package versions in the shared
project](https://github.com/githubcreaker/rimworld-common#when-rimworld-or-harmony-updates).

The separate `Repository checks` job runs once on Python 3.14. It checks
Python with `ruff check`, `ruff format --check` and `ty check`, Markdown with
`rumdl`, shell scripts with `ShellCheck` and workflows with `actionlint`.
It also parses XML, MSBuild and TOML files and runs the Vale checks.
Vale's review of Python comments and docstrings is informational.

The first run gets the commit in `Tests/Release/common.sha256`
from a neighboring `rimworld-common` checkout or GitHub. The launcher checks
the revision and checksums and shares the cached copy across mods. Later
runs can use it offline. To try local framework edits, use
`python3 -I Tests/run.py --dev validate` with `../rimworld-common` checked out.
Release checks still follow the selected mod revision's pin.

To use newer shared tools, [update the pin](https://github.com/githubcreaker/rimworld-common#manage-common-revisions)
with `pins update`. It also sets the workflow commit and refreshes
`Tests/ModBuild.targets`, `Directory.Build.targets`, `Tests/Directory.Build.props`
and `Tests/Deploy/RimWorld.targets`. Edit these files in `rimworld-common`.
Commit the refreshed copies with the pin and workflow.

### Between releases

Keep the published version in `About.xml`, the project and this README
while fixes accumulate. Rebuild the DLL when the code changes and run
the relevant [in-game tests](#in-game-tests). Commit and push as usual.
The release tag, GitHub download and Workshop item stay as published.

Add changes that players or translators need to know about under
`## Unreleased` at the top of [CHANGELOG.md](CHANGELOG.md). Add the
heading with the first note. Changes to the test tools alone can go
straight into the commit message.

Run the development check on the working tree to include uncommitted changes.

```bash
python3 -I Tests/run.py release check --development --worktree
```

This checks the mod files, version, XML and prose while allowing the
draft and the earlier release tag. Omit `--worktree` to check the latest
commit. See [the check's rules](Tests/Release/README.md#running-the-checks).
When the changes are ready to ship, [prepare one release](#releasing-a-new-version)
for the whole set.

### In-game tests

To check this mod's scenarios without starting the game, run the local tests.
On a development machine with the game and build tools installed, you can
also rehearse the release group with a stand-in for RimWorld and test both
`python3 -I Tests/run.py deploy` and the build's `DeployToRimWorld` option
in temporary folders.

```bash
python3 -I -m unittest discover -s Tests/Runner
python3 -I Tests/run.py test-runner --all
python3 -I Tests/run.py test-deploy
```

Compile the C# example in [For mod authors](#for-mod-authors) against the
mod's DLL. This needs the .NET SDK, the game and a `rimworld-common` checkout
beside this one. After a code change, build the mod first. GitHub also runs
this check, without the game. The example calls the API by reflection, so
change [Support.cs](Tests/Examples/Support.cs) along with it.

```bash
dotnet build Tests/Examples
```

The examples and in-game tests import build settings from the shared
checkout. For a checkout elsewhere, add
`-p:RimWorldCommonTests=/path/to/rimworld-common/Tests` to a direct build.
The game runner supplies this path automatically.

For the real tests on macOS, close RimWorld first. The runner builds and
stages the mod and harness, starts the game for each scenario, reports each
check and restores the local mods and player logs. The first command below
uses all five expansions. The second runs without expansions and lists the
scenarios and checks that need them.

```bash
python3 -I Tests/run.py game --config all
python3 -I Tests/run.py game --config core
```

See the [in-game tests](Tests/InGame/README.md) for Workshop subscriptions,
individual scenarios and the expected skips.

### Checking the prose

[Vale](https://vale.sh) checks the spelling and wording of the Markdown docs, the mod's name and description in `Same Room Lovin/About/About.xml`, the English strings in `Same Room Lovin/Languages`, the text players see in `Defs` (such as a job's report string) and the comments in the C# code. Install it (`brew install vale` on macOS), then run, from the repository root:

```bash
python3 -I Tests/run.py vale
python3 -I Tests/run.py test-vale
```

The first Vale command runs the required checks with this mod's settings. The second runs the shared regression tests against those settings. Use `python3 -I Tests/run.py vale --only python` for an informational review of Python comments and docstrings. The first run can fetch the pinned revision of `rimworld-common`. The old `python3 .vale/lint.py` command still runs the required checks.

With no file names, `vale` through the launcher checks tracked files and new files that Git includes. To check specific files, give their paths relative to the folder you run it from. It prints one line per alert, `file:line:column: level: rule: message`, and exits 1 if any alert is an error. Vale reads only prose, so the script also scans every text file in the repository, or each file named, for curly quotes, and reports them as errors, including those in code, strings, scripts and XML comments. The rules are for English, so language files in other languages, such as `Languages/German`, are never checked, even when named. It needs Python 3.14 or newer and no extra packages. The script reads the C# comments itself, because Vale on its own skips the rest of a line after a `<see/>` or `<paramref/>` tag and all of `<param>` and `<returns>`. On Markdown and XML files plain `vale` (`vale README.md`) works the same. For XML, Vale runs `xsltproc`, which macOS includes; on Linux, install it from your distribution's packages.

The settings are in `.vale.ini`. They use Vale's built-in rules and three of this repository's own, in `.vale/styles/SameRoomLovin`: lovin' keeps its apostrophe, quotes are straight, and spelling is American. A curly quote or a British spelling is an error, a lovin' without its apostrophe a warning. Vale's own dictionary accepts British spellings such as `colour` and `organise` too, so the third rule flags the common ones and names the American spelling to use. The rules need no `vale sync`. The release check treats warnings as failures too. Add words Vale doesn't know to `.vale/styles/config/vocabularies/SameRoomLovin/accept.txt`, one per line. Vale then also holds the text to the case written there, so `GitHub` in that list flags `github` in the docs. Mark code names as code instead: backticks in Markdown and `//` comments, `<c>` in `///` doc comments.

## Publishing to the Steam Workshop

RimWorld uploads only mods in its local `Mods` folder (on macOS, `RimWorld.app/Mods` in the game's folder), from the Mods screen with Development mode on and Steam running.

1. Deploy the mod (see [Deploying to RimWorld's Mods folder](#deploying-to-rimworlds-mods-folder)). To do it by hand instead, copy what's in the `Same Room Lovin` folder into a new folder in RimWorld's `Mods` folder.
2. In RimWorld, turn on Development mode (Options), open Mods, select the mod and press **Upload to Steam Workshop**, or **Update on Steam Workshop** once the mod has a Workshop ID, as this one does.
3. The first upload creates the Workshop item and writes its ID to `About/PublishedFileId.txt` in that folder. The next deploy copies it back into this repository's `Same Room Lovin/About` folder, with a warning; commit it, so that later uploads update the same item. (After a copy by hand, copy the file back yourself.) This mod's ID is already there, so uploads update its Workshop item.
4. Uploading again updates the mod's files and its title, but not the Workshop description. After changing the description in `Same Room Lovin/About/About.xml`, paste it into the Workshop page by hand.

Once you subscribe to the Workshop item, the game sees two copies with the same package ID. It uses the one in `Mods` and lists the Workshop copy with a `_steam` suffix.

## Releasing a new version

A release has a changelog entry, a git tag, a GitHub release with the mod as a zip, and an upload to the Steam Workshop. `python3 -I Tests/run.py release` builds the zip from a commit and runs the in-game tests on exactly its files, so the files players get are the ones that were tested. See the [shared release guide](https://github.com/githubcreaker/rimworld-common/blob/main/Tests/Release/RELEASE.md) and [this mod's release settings](Tests/Release/README.md). For version 1.6.0, the steps are:

1. Set the new version in three places: `<modVersion>1.6.0</modVersion>` in `Same Room Lovin/About/About.xml`, `<Version>1.6.0</Version>` in `Source/rimworld-same-room-lovin/rimworld-same-room-lovin.csproj`, and the "Version" line near the top of this README.

2. Rename `## Unreleased` in `CHANGELOG.md` to `## 1.6.0`, or add the entry at the top if there is no draft. Its first line says in a few words what's new, as a sentence, such as `Works with Some Mod.`

3. Build the mod (see [Building](#building)), so the DLL in `Same Room Lovin/1.7/Assemblies` carries the new version. Run the full release check without `--development` and fix what it reports.

   ```bash
   python3 -I Tests/run.py release check --worktree
   ```

   Check whether Steam has updated the game, or a mod the in-game tests load, since they were last tested:

   ```bash
   python3 -I Tests/run.py game --check-mods
   ```

   If any differ, run every scenario with `--record-mods`, with RimWorld closed, which takes about 20 minutes, and fix what fails. Once it passes, `Tests/InGame/tested-mods.tsv` lists the new versions; it goes in the commit.

   Then commit, without pushing.

4. With RimWorld closed, and no other test run going, make and test the release candidate from that commit, in a new folder outside the repository:

   ```bash
   python3 -I Tests/run.py release qualify --out ~/Releases/SameRoomLovin-Continued-1.6.0
   ```

   It builds the DLL again and checks that it matches the committed one, makes the zip (`SameRoomLovin-Continued-1.6.0.zip`, with its `.sha256` file), and runs every in-game test scenario on the zip's files with all five DLCs, which takes about 20 minutes. It needs a subscription to each Workshop mod the scenarios load (see [Tests/InGame/README.md](Tests/InGame/README.md)). The versions of the game and the mods it tested with are in `tests/baseline/results/mods.tsv` in that folder. Go on only if it says the candidate is eligible.

5. Tag the commit with an annotated tag, without pushing it, and check the candidate against the tag:

   ```bash
   git tag -a v1.6.0 -m "Same Room Lovin' (Continued) 1.6.0"
   python3 -I Tests/run.py release verify --report ~/Releases/SameRoomLovin-Continued-1.6.0/release-report.json
   ```

6. Replace the copy in RimWorld's `Mods` folder with the tested files, and add the Workshop ID, which the zip leaves out, so the upload updates this mod's item:

   ```bash
   out=~/Releases/SameRoomLovin-Continued-1.6.0
   mods="$HOME/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorld.app/Mods"
   rm -rf "${mods:?}/SameRoomLovin-Continued"
   cp -R "$out/extracted/SameRoomLovin-Continued" "$mods/"
   cp "Same Room Lovin/About/PublishedFileId.txt" "$mods/SameRoomLovin-Continued/About/"
   python3 -I Tests/run.py release verify --report "$out/release-report.json" --staging "$mods/SameRoomLovin-Continued"
   ```

7. Upload that folder to the Workshop (see [Publishing to the Steam Workshop](#publishing-to-the-steam-workshop)). If the description in `Same Room Lovin/About/About.xml` changed, paste it into the Workshop page too.

8. The upload adds a change note that reads only `[Auto-generated text]: Update on` and the time. Edit it on the Workshop item's Change Notes page and paste in the changelog entry. Put the version before the entry's first line and make that line bold, as in `[b]v1.6.0 - Works with Some Mod.[/b]`, then leave an empty line before the items, as in the earlier notes. Steam shows a change note inside one paragraph, and a block tag such as `[list]`, `[h1]`, `[hr]`, `[quote]`, `[code]` or `[table]` ends that paragraph, so everything after it shows outside the note's box. Use only inline tags (`[b]`, `[i]`, `[u]`, `[url]`), and start each item with "• " instead of making a list.

9. Push the tag, then write the release notes. They're the changelog entry without its heading, then a line with the Workshop link and one on installing by hand. This copies the entry:

   ```bash
   git push origin v1.6.0
   awk '/^## 1\.6\.0$/{on=1; next} /^## /{on=0} on' CHANGELOG.md > notes.md
   ```

   Then add these two paragraphs at the end of `notes.md`:

   ```text
   Released on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852634194).

   To install by hand, download SameRoomLovin-Continued-1.6.0.zip below and unzip it into RimWorld's Mods folder (on macOS, RimWorld.app/Mods in the game's folder). Use it instead of the Workshop copy, not alongside it.
   ```

10. Create the GitHub release, with the entry's first line as its title and the zip and its checksum attached, then delete `notes.md`:

    ```bash
    gh release create v1.6.0 ~/Releases/SameRoomLovin-Continued-1.6.0/SameRoomLovin-Continued-1.6.0.zip ~/Releases/SameRoomLovin-Continued-1.6.0/SameRoomLovin-Continued-1.6.0.zip.sha256 --verify-tag --latest --title "v1.6.0 - Works with Some Mod" --notes-file notes.md
    rm notes.md
    ```

11. Push the branch.
