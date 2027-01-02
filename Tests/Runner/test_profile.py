"""The launches and fixtures required by Same Room Lovin's harness."""

import csv
import re
import tomllib
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

TESTS = Path(__file__).resolve().parents[1]
GAME = TESTS / "InGame"
HARMONY = "brrainz.harmony"
FRAMEWORK = "OskarPotocki.VanillaFactionsExpanded.Core"
INTIMACY = "LovelyDovey.Sex.WithEuterpe"
ROTR = "telardo.RomanceOnTheRim"
WBR = "divineDerivative.Romance"
HIGHMATE = [HARMONY, FRAMEWORK, "vanillaracesexpanded.highmate"]
BASE = ["$extras", "$mod", "srltest.harness"]
LOAD = ["$extras", "srltest.harness"]


def fixture(name):
    return ["$extras", "$mod", "srltest." + name, "srltest.harness"]


# In launch order. A scenario loading Harmony must never hide a dependency
# in one of the scenarios that runs without it.
LAUNCHES = {
    "single": BASE,
    "group": BASE,
    "fixes": BASE,
    "departures": BASE,
    "edge-cases": BASE,
    "gravship": BASE,
    "scale": BASE,
    "large": BASE,
    "large-save": [HARMONY, *BASE],
    "large-logging": BASE,
    "chance": [HARMONY, *BASE],
    "settings": BASE,
    "partners": [HARMONY, *BASE],
    "german": fixture("german"),
    "language": fixture("german"),
    "compat": [HARMONY, *BASE],
    "reservations": [HARMONY, *BASE],
    "ideology": BASE,
    "brokentree": fixture("breaktree"),
    "tagtree": fixture("tagtree"),
    "subtree": fixture("subtree"),
    "wraptree": ["srltest.wraptree", *BASE],
    "api": [*BASE, "srltest.apiother"],
    "rotr": [HARMONY, ROTR, *BASE],
    "intimacy": [HARMONY, INTIMACY, *BASE],
    "wbr": [HARMONY, WBR, *BASE],
    "brokensetup": [HARMONY, ROTR, WBR, *BASE],
    "reload": BASE,
    "reload-rotr": [HARMONY, ROTR, *BASE],
    "reload-intimacy": [HARMONY, INTIMACY, *BASE],
    "reload-wbr": [HARMONY, WBR, *BASE],
    "highmate": [*HIGHMATE, *BASE],
    "highmate-approaches": [*HIGHMATE, *BASE],
    "highmate-intimacy": [*HIGHMATE, INTIMACY, *BASE],
    "charmweavers": [HARMONY, FRAMEWORK, "ReSplice.XOTR.Charmweavers", *BASE],
    "yayo": [HARMONY, "com.yayo.yayoAni.continued", *BASE],
    "threeinabed": [HARMONY, "ToumanLin.ThreeInABed", *BASE],
    "widebed": fixture("widebed"),
    "polyamory": [HARMONY, "Meltup.PolyamoryBeds.Vanilla", *BASE],
    "allmods": ["$workshop", *BASE],
    "removal": [HARMONY, *BASE],
    "removal-load": LOAD,
    "removal-prep": BASE,
    "removal-prep-load": LOAD,
}


class GameProfile(unittest.TestCase):
    def setUp(self):
        self.profile = tomllib.loads((GAME / "runner.toml").read_text(encoding="utf-8"))
        config = TESTS / "Release/release.toml"
        release = tomllib.loads(config.read_text(encoding="utf-8"))
        self.build = release["build"]
        self.mod = release["mod"]
        self.tests = release["tests"]
        self.scenarios = {
            name: self.profile["defaults"] | self.profile["scenario"].get(name, {})
            for name in self.tests["scenarios"]
        }

    def test_mod_build_references_waylith_and_harmony_and_deploys_after_xml(self):
        project = ET.parse(TESTS.parent / self.build["project"])
        self.assertEqual(project.findtext(".//RimWorldUseHarmony"), "true")
        self.assertEqual(
            [
                (item.get("Include"), item.get("HintPath"), item.get("Private"))
                for item in project.iter("Reference")
            ],
            [("Waylith", "$(_RimWorldDir)Waylith.dll", "false")],
        )
        self.assertEqual(project.findtext(".//RimWorldDeployAfter"), "CopyXmlTo17")
        self.assertIsNotNone(
            project.find("Target[@Name='CopyXmlTo17'][@AfterTargets='Build']")
        )

    def test_harness_loads_harmony_without_a_project_reference_to_the_mod(self):
        project = ET.parse(GAME / "Harness/SRLTestHarness.csproj")
        self.assertFalse(project.findall(".//ProjectReference"))
        self.assertEqual(
            [
                (item.get("Include"), item.get("HintPath"), item.get("Private"))
                for item in project.iter("Reference")
            ],
            [("0Harmony", "$(HarmonyDll)", "false")],
        )

    def test_examples_compile_the_readme_with_local_support(self):
        project = ET.parse(TESTS / "Examples/SRLExamples.csproj")
        self.assertEqual(
            [item.get("Include") for item in project.iter("Example")],
            ["../../README.md"],
        )
        self.assertEqual(
            project.findtext(".//ExampleUsings"),
            "System,System.Collections.Generic,RimWorld,Verse",
        )
        self.assertEqual(
            project.findtext(".//ExampleModDll"),
            "$(MSBuildThisFileDirectory)../../Same Room Lovin/1.7/Assemblies/SameRoomLovin.dll",
        )
        self.assertTrue((TESTS / "Examples/Support.cs").is_file())
        self.assertFalse(project.findall(".//ProjectReference"))

    def test_publication_metadata(self):
        self.assertEqual(
            self.mod["metadata"],
            {
                "name": "Same Room Lovin' (Continued)",
                "github": "githubcreaker/rimworld-same-room-lovin",
                "preview_ratio": [16, 9],
            },
        )

    def test_selected_icon_artwork(self):
        self.assertEqual(
            self.mod["copies"]["About/ModIcon.png"],
            "Assets/Icons/ModIcon-PinkHearts.png",
        )

    def test_first_frame_tree_reports_start_before_their_checks(self):
        harness = GAME / "Harness"
        report = (harness / "SRLReportTest.cs").read_text(encoding="utf-8")
        start = report.index("SRLTestPrereqComponent.EnsureStarted();")
        self.assertLess(start, report.index("TestLog.Test("))
        self.assertLess(start, report.index("TestLog.Result("))
        # Both update orders must emit a single start and run the same language check.
        code = (harness / "SRLTestPrep.cs").read_text(encoding="utf-8")
        component = code.split("class SRLTestPrereqComponent", 1)[1]
        ensure, update = component.split("internal static void EnsureStarted()", 1)[
            1
        ].split("public override void GameComponentUpdate()", 1)
        self.assertIn("!started", ensure)
        self.assertIn("started = true;", ensure)
        self.assertIn("TestLog.Start(", ensure)
        self.assertIn("TestLanguage.Active(", ensure)
        self.assertIn("EnsureStarted();", update)

    def test_only_single_and_group_share_a_process(self):
        self.assertEqual(self.profile["batch"], [{"scenarios": ["single", "group"]}])
        start = self.tests["scenarios"].index("single")
        self.assertEqual(self.tests["scenarios"][start + 1], "group")

    def test_default_launch_timeout(self):
        self.assertEqual(self.profile["timeout"], 600)

    def test_release_runs_the_whole_group_with_all_expansions(self):
        self.assertIs(self.tests["standard_configs"], True)
        self.assertEqual(
            self.tests["groups"], [{"name": "baseline", "configs": ["all"]}]
        )
        self.assertFalse(self.tests.get("base_mods"))
        self.assertEqual(self.tests["scenarios"], list(LAUNCHES))
        for name, mods in LAUNCHES.items():
            with self.subTest(name=name):
                sc = self.scenarios[name]
                self.assertEqual(sc["mods"], mods)
                self.assertEqual(sc["args"], ["-srltestmods={mods}"])
                self.assertEqual(sc.get("quick", True), name != "language")

    def test_allmods_loads_the_union_in_dependency_order(self):
        items = self.profile["workshop"]
        with (GAME / "tested-mods.tsv").open(encoding="utf-8", newline="") as f:
            recorded = [
                row["package_id"]
                for row in csv.DictReader(f, delimiter="\t")
                if row["source"].startswith("workshop ")
            ]
        # Shared validation checks the Workshop IDs. This profile also requires
        # exactly one record per package, with matching case and no extras.
        self.assertCountEqual(items, recorded)
        packages = dict.fromkeys(
            pid for sc in self.scenarios.values() for pid in sc["mods"] if pid in items
        )
        middle = [p for p in packages if p not in (HARMONY, FRAMEWORK, INTIMACY)]
        self.assertEqual(list(items), [HARMONY, FRAMEWORK, *middle, INTIMACY])
        self.assertTrue(self.profile["installed_dlcs"])
        self.assertTrue(self.profile["use_mod_flag"])
        self.assertFalse(self.profile["check_mod_order"])

    def test_only_expansion_scenarios_require_dlc(self):
        needs = {
            name: sc["needs"] for name, sc in self.scenarios.items() if sc.get("needs")
        }
        biotech = (
            "intimacy",
            "reload-intimacy",
            "highmate",
            "highmate-approaches",
            "highmate-intimacy",
            "charmweavers",
            "allmods",
        )
        self.assertEqual(
            needs,
            {
                "ideology": ["Ideology"],
                "gravship": ["Odyssey"],
                **{key: ["Biotech"] for key in biotech},
            },
        )

    def test_removal_loads_require_their_own_successful_save(self):
        self.assertEqual(
            self.tests["without_mod"], ["removal-load", "removal-prep-load"]
        )
        self.assertEqual(
            {
                name: sc["parent"]
                for name, sc in self.scenarios.items()
                if sc.get("parent")
            },
            {"removal-load": "removal", "removal-prep-load": "removal-prep"},
        )
        for name in self.tests["without_mod"]:
            self.assertTrue(self.scenarios[name]["need_pass"])

    def test_harness_aliases_and_rendering(self):
        self.assertEqual(self.profile["hooks"], "hooks.py")
        self.assertEqual(self.profile["log_format"], "test")
        reloads = (
            "reload-rotr",
            "reload-intimacy",
            "reload-wbr",
            "highmate",
            "allmods",
        )
        self.assertEqual(
            {
                name: sc["harness"]
                for name, sc in self.scenarios.items()
                if "harness" in sc
            },
            {"german": "settings", **dict.fromkeys(reloads, "reload")},
        )
        self.assertEqual(
            {name for name, sc in self.scenarios.items() if sc.get("draw")},
            {"german", "language", "settings", "partners", "removal-prep", "yayo"},
        )
        self.assertEqual(self.scenarios["german"]["language"], "German (Deutsch)")
        self.assertEqual(
            self.profile["overlays"], {"SRLTest_German/Languages": "Languages"}
        )
        self.assertEqual(self.profile["local"]["SRLTest_German"], "TestMods/SRLGerman")
        languages = GAME / "Languages"
        for name in (
            "English/Keyed/SRLTest.xml",
            "German/Keyed/SameRoomLovin.xml",
            "German/DefInjected/JobDef/SameRoomLovin.xml",
        ):
            self.assertTrue((languages / name).is_file(), name)

    def test_switch_starts_in_english_and_checks_the_final_language(self):
        self.assertIs(self.profile["check_language"], True)
        for name, sc in self.scenarios.items():
            with self.subTest(name=name):
                self.assertEqual(
                    sc.get("language", "English"),
                    "German (Deutsch)" if name == "german" else "English",
                )
                self.assertEqual(
                    sc.get("switch_language"),
                    "German (Deutsch)" if name == "language" else None,
                )

    def test_german_job_and_english_only_fallback(self):
        languages = GAME / "Languages"
        english = ET.parse(languages / "English/Keyed/SRLTest.xml")
        self.assertEqual(english.findtext("SRLTest_EnglishOnly"), "Not translated (24)")
        for folder in (languages, TESTS.parent / "Same Room Lovin/Languages"):
            for file in folder.glob("German*/Keyed/**/*.xml"):
                self.assertIsNone(ET.parse(file).find("SRLTest_EnglishOnly"), file)
        jobs = ET.parse(languages / "German/DefInjected/JobDef/SameRoomLovin.xml")
        self.assertEqual(
            [(node.tag, node.text) for node in jobs.getroot()],
            [("SRL_Lovin_Group_Secondary.reportString", "hat Lovin' in der Gruppe.")],
        )

    def test_job_reports_match_the_fallback(self):
        # Only jobs with this exact report borrow the game's translated wording.
        root = TESTS.parent
        source = root / "Source/rimworld-same-room-lovin"
        code = (source / "SRL_LovinUtility.cs").read_text(encoding="utf-8")
        match = re.search(
            r'(?m)^\s*(?:private|internal) const string DefaultReport\s*=\s*"([^"]+)";',
            code,
        )
        if match is None:
            self.fail("Missing DefaultReport in SRL_LovinUtility.cs")
        expected = [
            "SRL_Lovin_Standard",
            "SRL_Lovin_Group_Primary",
            "SRL_Lovin_Group_Secondary",
        ]
        for base in (source, root / "Same Room Lovin/1.7"):
            path = base / "Defs/JobDefs/Jobs_SRL.xml"
            jobs = ET.parse(path).findall("JobDef")
            with self.subTest(path=path):
                self.assertCountEqual(
                    [job.findtext("defName") for job in jobs], expected
                )
                for job in jobs:
                    self.assertEqual(
                        job.findtext("reportString"), match[1], job.findtext("defName")
                    )

    def test_diagnostics_only_when_requested(self):
        self.assertEqual(self.profile["settings"], "SRL_Mod")
        settings = ET.parse(GAME / "diagnostics.xml").find("ModSettings")
        if settings is None:
            self.fail("Missing diagnostic settings")
        self.assertEqual(settings.get("Class"), "SameRoomLovin.SRL_Settings")
        self.assertEqual(settings.findtext("SRL_diagnostic_logging"), "True")
        off = {
            "single",
            "group",
            "fixes",
            "edge-cases",
            "scale",
            "large",
            "large-save",
            "chance",
            "settings",
            "partners",
            "german",
            "language",
            "yayo",
            "removal-load",
            "removal-prep-load",
        }
        for name, sc in self.scenarios.items():
            with self.subTest(name=name):
                self.assertEqual(
                    sc.get("settings"), None if name in off else "diagnostics.xml"
                )

    def test_only_the_declared_checks_can_skip_without_their_expansion(self):
        # The pregnancy and cooldown checks run in fixes, the slave check
        # in departures, the labor and deathrest checks in edge-cases and
        # the psychic bond checks in reservations.
        biotech = {
            "bug5-pregnancy",
            "partner-in-labor",
            "deathresting-partner",
            "deathresting-starter",
            "group-with-a-lover-in-deathrest",
            "partner-starts-deathrest",
            "no-bond-with-non-member",
            "departed-member-no-bond",
            "pair-event-starter-left",
            "pair-event-partner-left",
            "no-bond-before-arrival",
            "no-bond-if-never-arrived",
            "bond-on-arrival",
        }
        self.assertEqual(
            self.tests["skips"],
            {
                "bug6-cooldown": {"expansion": "Anomaly"},
                "slave-partner": {"expansion": "Ideology"},
                **{key: {"expansion": "Biotech"} for key in biotech},
            },
        )
