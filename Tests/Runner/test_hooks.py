"""Guard the exceptions allowed in the real game's log."""

import runpy
import unittest
from pathlib import Path
from types import SimpleNamespace

HOOKS = runpy.run_path(str(Path(__file__).resolve().parents[1] / "InGame/hooks.py"))
REMOVAL = [
    ["Could not find class SameRoomLovin.SRL_WorldComp in save"],
    [
        "SaveableFromNode exception: System.ArgumentException: Can't load abstract class RimWorld.Planet.WorldComponent"
    ],
]
CLEANUP = [
    "Exception in JobDriver fixed tick for pawn Howe driver=JobDriver_Lovin_Group_Primary (toilIndex=3)",
    "System.NullReferenceException: Object reference not set to an instance of an object.",
    "[Ref 5C1CBDDB]",
    "   at Verse.AI.Toil.Cleanup(Int32 myIndex, JobDriver jobDriver)",
]
POLYAMORY = [
    (
        "[Polyamory Beds (Vanilla Edition)] Patch operation Verse.PatchOperationSequence(count=4, "
        'lastFailedOperation=Verse.PatchOperationAttributeSet(/Defs/ThingDef [defName="SlabDoubleBed"])(Name)) failed'
    )
]


class Records(list):
    early = 0


def problems(name, messages, *, dlcs=(), count=0, early=0, result=True, late=()):
    launch = SimpleNamespace(name=name, dlcs=dlcs)
    text = f"[SRLTEST] expected error records: {count}\n"
    records = Records()
    records.early = early
    for lines in messages:
        records.append((len(text), lines))
        text += "\n".join(lines) + "\n"
    if result:
        text += f"[SRLTEST] RESULT PASS scenario={name}\n"
    for lines in late:
        records.append((len(text), lines))
        text += "\n".join(lines) + "\n"
    return HOOKS["errors"](launch, text, records)


class ExpectedErrors(unittest.TestCase):
    def test_stand_in_reports_both_removal_errors(self):
        for name in ("removal-load", "removal-prep-load"):
            messages = [[s] for s in HOOKS["FAKE_ERRORS"][name]]
            self.assertEqual(problems(name, messages), [])
            self.assertEqual(problems(name, messages, result=False), [])

    def test_duplicate_and_late_removal_errors_cannot_replace_a_missing_one(self):
        errors = problems("removal-load", REMOVAL[:1] * 2, late=REMOVAL[1:])
        self.assertEqual(errors[:2], ["Unexpected error: " + m[0] for m in REMOVAL])
        self.assertEqual(len(errors), 3)
        self.assertTrue(
            errors[-1].startswith("Missing expected error: SaveableFromNode exception")
        )

    def test_early_patch_error_cannot_satisfy_the_expected_error(self):
        errors = problems("polyamory", [POLYAMORY], early=1)
        self.assertEqual(
            [e.partition(":")[0] for e in errors],
            ["Unexpected error", "Missing expected error"],
        )

    def test_stand_in_patch_depends_on_beds_and_ideology(self):
        # Only `allmods` loads the patch when using the shared reload harness.
        self.assertEqual(
            HOOKS["FAKE_ERROR_RULES"],
            [
                {
                    "requires": ["Meltup.PolyamoryBeds.Vanilla"],
                    "excludes": ["ludeon.rimworld.ideology"],
                    "message": POLYAMORY[0],
                }
            ],
        )

    def test_cleanup_rejects_a_different_exception(self):
        bad = [CLEANUP[0], "System.ArgumentException: wrong", *CLEANUP[2:]]
        self.assertEqual(
            problems("reservations", [bad]), ["Unexpected error: " + bad[0]]
        )

    def test_each_removal_load_needs_both_messages_once(self):
        for name in ("removal-load", "removal-prep-load"):
            with self.subTest(name=name):
                self.assertEqual(problems(name, REMOVAL), [])
                self.assertTrue(problems(name, REMOVAL[:1]))
                self.assertTrue(problems(name, REMOVAL[1:]))
                self.assertTrue(problems(name, REMOVAL * 2))
                self.assertTrue(problems(name, REMOVAL, early=1))
                self.assertTrue(problems(name, REMOVAL[:1], late=REMOVAL[1:]))
        self.assertTrue(problems("removal", REMOVAL))

    def test_missing_result_does_not_relabel_expected_errors(self):
        # The shared log reader reports a missing RESULT separately.
        self.assertEqual(problems("removal-load", REMOVAL, result=False), [])
        self.assertEqual(
            problems("removal-load", [*REMOVAL, ["another error"]], result=False),
            ["Unexpected error: another error"],
        )

    def test_only_one_slab_patch_error_without_ideology(self):
        for name in ("polyamory", "allmods"):
            with self.subTest(name=name):
                self.assertEqual(problems(name, [POLYAMORY]), [])
                self.assertTrue(problems(name, []))
                self.assertTrue(problems(name, [POLYAMORY] * 2))
                self.assertTrue(problems(name, [[POLYAMORY[0] + " elsewhere"]]))
                self.assertTrue(problems(name, [POLYAMORY], dlcs=["Ideology"]))
                self.assertEqual(problems(name, [], dlcs=["Ideology"]), [])
        self.assertTrue(problems("reload", [POLYAMORY]))

    def test_cleanup_requires_harness_count_and_matching_top_frame(self):
        self.assertEqual(problems("reservations", [CLEANUP], count=1), [])
        self.assertTrue(problems("reservations", [CLEANUP]))
        self.assertTrue(problems("reservations", [], count=1))
        self.assertTrue(problems("reservations", [CLEANUP], count=1, early=1))
        self.assertTrue(problems("reservations", [], count=1, late=[CLEANUP]))
        wrong_frame = [*CLEANUP[:2], "   at Verse.OtherMethod()", *CLEANUP[2:]]
        self.assertTrue(problems("reservations", [wrong_frame], count=1))
        self.assertTrue(problems("single", [CLEANUP]))
