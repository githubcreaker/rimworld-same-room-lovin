# Translating Same Room Lovin'

The [English file](Same%20Room%20Lovin/Languages/English/Keyed/SameRoomLovin.xml) contains the partner list and the settings, including the title in Options (`SRL_SettingsCategory`). Its comments explain where each text appears. You can translate as little as one entry.

## Making the file

1. In `Same Room Lovin/Languages`, use the language name from the game's `Data/Core/Languages`. For example, use `German` for `German (Deutsch)`. The full name also works. Keep all the files for a language in the same folder.
2. Copy the English file to `Languages/German/Keyed/SameRoomLovin.xml` under `Same Room Lovin`, changing `German` to your language.
3. Translate the text between the tags. Keep the tags, their capitalization and the UTF-8 encoding. Write `&amp;` for `&` and `&lt;` for `<`.
4. Omit an untranslated entry, including its tags. For settings the game shows the English text and, in developer mode, marks missing keyed translations with accented letters.

## Placeholders

Keep each `{0}` and each `\n` line break. In `SRL_GroupChance` the mod supplies a whole number and the text supplies the percent sign. In the outdoor bed options and their tooltip, `{0}` is a distance of 24, 12 or 6 cells. The English file shows how to use `{replace: ...}` to choose a different form of the word for cells for each number.

Keep option labels on one line. The game does not wrap them. The longer text with a name ending in `_Desc` appears in a tooltip. The comments point out names and phrases you can look up in the game's own translation.

## Job status text

In `SRL_LovinWith`, `{0}` is the list of partners, joined with the game's word for "and". You can start the sentence in lower case. The mod capitalizes it as the game does for other jobs. Keep it short, as a duty such as forming a caravan shares the same two lines. If the list is too long, the last item gives the number of names left out. In `SRL_OneOther`, `{0}` is 1. In `SRL_Others`, it is 2 or more. Without those translations, the mod keeps the game's wording for lovin', puts the names in parentheses and uses a plus sign for the count.

If you give a job its own text below, the mod keeps that wording and puts the names in parentheses.

The three [jobs](Same%20Room%20Lovin/1.7/Defs/JobDefs/Jobs_SRL.xml) normally use the game's translation of lovin'. To give any of them its own wording, create `Languages/German/DefInjected/JobDef/SameRoomLovin.xml` and keep just the lines you want to translate. Use plain text. The jobs have different targets, so avoid `TargetA` and placeholders in braces.

```xml
<?xml version="1.0" encoding="utf-8"?>
<LanguageData>
  <!-- Lovin' between two pawns. -->
  <SRL_Lovin_Standard.reportString>lovin'.</SRL_Lovin_Standard.reportString>
  <!-- The pawn that starts group lovin'. -->
  <SRL_Lovin_Group_Primary.reportString>lovin'.</SRL_Lovin_Group_Primary.reportString>
  <!-- Each partner who joins it. -->
  <SRL_Lovin_Group_Secondary.reportString>lovin'.</SRL_Lovin_Group_Secondary.reportString>
</LanguageData>
```

## What changes with the language

The settings and job reports follow the game's language. RimWorld and Biotech supply the messages about pregnancy and psychic bonds. Where the game has no translation, its English text can appear. You can still give a job its own wording as described above.

Changing languages leaves existing saves, pawn names and past letters alone. Keep the job names in the XML tags and the names of saved settings unchanged.

The mod's diagnostic messages in `Player.log` stay in English so players and mod authors can compare reports. The Mods screen reads the name and description from `About/About.xml` and shows a fixed preview image. Language files do not change them.

## Checking it

From the repository root, with Git and Python 3.14 or later, run the XML check.

```bash
python3 -I Tests/run.py xml
```

It checks the XML, keys and placeholder names against English, and checks job names and fields against the defs. In the game, turn on developer mode and look for errors in the log. Check the settings title, the three buttons, chance, distances, option labels and tooltips. If you changed a job's status text, select a pawn doing that job.

The [in-game tests](Tests/InGame/README.md) include `python3 -I Tests/run.py game --config core german language`. The game starts in German in `german` and switches from English at the menu in `language`. Both use test files in `Tests/InGame/Languages` to check translations and English fallback. Leave those files for the tests and check your wording in the game yourself.

## Sending it in

Open a [pull request](https://github.com/githubcreaker/rimworld-same-room-lovin/pulls) or attach the files to an [issue](https://github.com/githubcreaker/rimworld-same-room-lovin/issues). Translations must be written by someone fluent in the target language. Please do not submit machine-generated translations.

In a pull request, list each new file under `files` in the `[mod]` section of [Tests/Release/release.toml](Tests/Release/release.toml). Include only the files you added, with paths relative to `Same Room Lovin`.

```toml
    "Languages/German/Keyed/SameRoomLovin.xml",
    "Languages/German/DefInjected/JobDef/SameRoomLovin.xml",
```

You can also publish a separate translation mod with the same `Languages` directory layout and load it after Same Room Lovin'. When the English text changes, existing translations stay as they were until someone updates them.
