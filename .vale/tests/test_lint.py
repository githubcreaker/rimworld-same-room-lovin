"""Regression tests for .vale/lint.py, the repository's Vale wrapper. Run them from anywhere in the repository:

    python3 .vale/tests/test_lint.py

The fixtures are in .vale/tests/fixtures, which lint.py's default run leaves out. In a fixture, every word that starts
with qq must be reported, at its own line and column, and no word that starts with zz may be: those sit in strings,
char literals, code, URLs or markup that isn't prose. Every curly quote must be reported too, once, as
SameRoomLovin.StraightQuotes, whether Vale sees it (prose, a comment) or not (a string). The C# fixtures compile
(checked with the .NET 10 SDK), so they hold only real C# syntax.

The tests that run Vale are skipped when it isn't installed. Nothing is downloaded.
"""

import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.realpath(__file__))
FIXTURES = os.path.join(HERE, "fixtures")
SCRIPT = os.path.join(os.path.dirname(HERE), "lint.py")

# lint.py isn't a package; load it by path, without leaving a __pycache__ folder in .vale.
sys.dont_write_bytecode = True
_spec = importlib.util.spec_from_file_location("lint", SCRIPT)
assert _spec is not None and _spec.loader is not None
lint = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(lint)

MUST = re.compile(r"\bqq[a-z]+")
MUST_NOT = re.compile(r"\bzz[a-z]+")
CSHARP = ["Comments.cs", "Strings.cs"]
ALL = CSHARP + ["Prose.md", "About.xml", "Keyed.xml", "Defs.xml"]
AMERICAN_RULE = os.path.join(
    os.path.dirname(HERE), "styles", "SameRoomLovin", "AmericanSpelling.yml"
)

# British spellings and the American one SameRoomLovin.AmericanSpelling must name for each. Every pattern in the rule
# matches at least one of them.
BRITISH = {
    "colour": "color",
    "Colours": "Colors",
    "favourite": "favorite",
    "behavioural": "behavioral",
    "neighbourhood": "neighborhood",
    "dishonour": "dishonor",
    "unfavourable": "unfavorable",
    "armoury": "armory",
    "centre": "center",
    "metres": "meters",
    "kilometre": "kilometer",
    "theatre": "theater",
    "fibres": "fibers",
    "centred": "centered",
    "centring": "centering",
    "manoeuvre": "maneuver",
    "manoeuvres": "maneuvers",
    "manoeuvred": "maneuvered",
    "manoeuvring": "maneuvering",
    "manoeuvrable": "maneuverable",
    "organise": "organize",
    "Initialisation": "Initialization",
    "recognisable": "recognizable",
    "serialiser": "serializer",
    "uninitialised": "uninitialized",
    "deserialise": "deserialize",
    "reorganising": "reorganizing",
    "prioritises": "prioritizes",
    "localisation": "localization",
    "analyse": "analyze",
    "paralysed": "paralyzed",
    "cancelled": "canceled",
    "travelling": "traveling",
    "labelled": "labeled",
    "modelling": "modeling",
    "counsellor": "counselor",
    "marvellous": "marvelous",
    "jewellery": "jewelry",
    "woollen": "woolen",
    "fulfil": "fulfill",
    "fulfilment": "fulfillment",
    "enrols": "enrolls",
    "enrolment": "enrollment",
    "instalments": "installments",
    "skilfully": "skillfully",
    "wilful": "willful",
    "distil": "distill",
    "instils": "instills",
    "defence": "defense",
    "licences": "licenses",
    "licenced": "licensed",
    "practising": "practicing",
    "catalogue": "catalog",
    "catalogued": "cataloged",
    "cataloguing": "cataloging",
    "ageing": "aging",
    "judgement": "judgment",
    "acknowledgements": "acknowledgments",
    "artefact": "artifact",
    "grey": "gray",
    "greyed": "grayed",
    "sceptical": "skeptical",
    "programmes": "programs",
    "cheque": "check",
    "tyres": "tires",
    "ploughed": "plowed",
    "mouldy": "moldy",
    "storey": "story",
    "storeys": "stories",
    "aluminium": "aluminum",
    "sulphur": "sulfur",
    "aeroplane": "airplane",
    "enquiry": "inquiry",
    "orientated": "oriented",
    "speciality": "specialty",
    "specialities": "specialties",
    "focussed": "focused",
    "benefitted": "benefited",
    "maths": "math",
    "per cent": "percent",
    "encyclopaedia": "encyclopedia",
    "paediatrician": "pediatrician",
    "anaesthetic": "anesthetic",
    "anaemia": "anemia",
    "haemoglobin": "hemoglobin",
    "oestrogen": "estrogen",
    "foetuses": "fetuses",
    "whilst": "while",
    "amongst": "among",
    "learnt": "learned",
    "towards": "toward",
    "Afterwards": "Afterward",
    "onwards": "onward",
}

# Words the rule must leave alone: American spellings, and words that are the same in both or close to a pattern.
AMERICAN = [
    "color",
    "favorite",
    "center",
    "theater",
    "organize",
    "initialization",
    "analyze",
    "analyses",
    "paralyses",
    "analysis",
    "emphasis",
    "criticism",
    "realism",
    "specialist",
    "colonist",
    "theorist",
    "advertise",
    "otherwise",
    "promise",
    "exercise",
    "compromise",
    "surprise",
    "canceled",
    "cancellation",
    "controlled",
    "compelled",
    "installed",
    "fulfill",
    "enroll",
    "installment",
    "defense",
    "license",
    "practice",
    "catalog",
    "dialogue",
    "glamour",
    "hour",
    "four",
    "your",
    "detour",
    "aging",
    "judgment",
    "gray",
    "program",
    "programmed",
    "story",
    "toward",
    "afterward",
    "forwards",
    "acre",
    "genre",
    "massacre",
    "`colour` in code",
    "resumeCurJobAfterwards",
]


def read(name):
    with open(os.path.join(FIXTURES, name), encoding="utf-8-sig") as f:
        return f.read()


def positions(text, pattern):
    """(line, column) of each match of pattern in text, both 1-based, as Vale counts them."""
    found = []
    for m in re.finditer(pattern, text):
        line = text.count("\n", 0, m.start()) + 1
        column = m.start() - text.rfind("\n", 0, m.start())
        found.append((line, column))
    return found


def expected_alerts(name):
    """The alerts a fixture must get: spelling at each qq word, a curly quote's at each curly quote, plus the lovin'
    rule's hit in Prose.md."""
    text = read(name)
    expected = {
        (name, line, column, "Vale.Spelling") for line, column in positions(text, MUST)
    }
    expected |= {
        (name, *p, lint.QUOTE_CHECK) for p in positions(text, lint.CURLY_QUOTE)
    }
    if name == "Prose.md":
        expected |= {
            (name, *p, "SameRoomLovin.LovinApostrophe")
            for p in positions(text, r"lovin(?= and)")
        }
    return expected


class CommentExtractionTests(unittest.TestCase):
    """What lint.py makes of C# before Vale sees it. No Vale needed."""

    def test_comment_words_keep_their_columns(self):
        for name in CSHARP:
            with self.subTest(name):
                markdown, offsets = lint.comment_markdown(os.path.join(FIXTURES, name))
                lines = markdown.split("\n")
                source = read(name)
                self.assertEqual(len(offsets), source.count("\n") + 1)
                for (line, column), word in zip(
                    positions(source, MUST), MUST.findall(source), strict=True
                ):
                    start = column - 1 - offsets[line - 1]
                    self.assertEqual(
                        lines[line - 1][start : start + len(word)],
                        word,
                        f"{word} at {line}:{column}",
                    )

    def test_no_code_or_string_text_outside_code_spans(self):
        for name in CSHARP:
            with self.subTest(name):
                markdown, _ = lint.comment_markdown(os.path.join(FIXTURES, name))
                prose = re.sub(r"`[^`\n]*`", "", markdown)
                self.assertEqual(MUST_NOT.findall(prose), [])

    def test_comment_text_blanks_code_and_markers(self):
        self.assertEqual(lint.comment_text("x = 1; // note\n"), " " * 9 + " note\n")
        self.assertEqual(lint.comment_text("/* a\n * b\n */"), "   a\n   b\n   ")
        self.assertEqual(lint.comment_text('s = "// no"; /// yes'), " " * 16 + " yes")
        self.assertEqual(lint.comment_text("c = '\"'; // yes"), " " * 11 + " yes")

    def test_literal_ends(self):
        cases = [
            # an escaped quote; a verbatim string's doubled quote
            ('"a\\"b" + x', 6),
            ('@"a""b" + x', 7),
            # a verbatim string runs on over lines; a regular one that isn't closed ends
            # with its line
            ('@"line\nnext" + x', 12),
            ('"open\nnext"', 5),
            ('"""raw "quotes" inside""" + x', 25),
            ("'\\'' + x", 4),
            ("'\"' + x", 3),
            # a string inside a hole holds the hole's closing brace; an escaped brace opens
            # no hole; a format specifier; with $$, a single brace is text
            ('$"{"}"}" + x', 8),
            ('$"{{" + x', 5),
            ('$"{n:D2}" + x', 9),
            ('$$"""{"a"} {{"b"}}""" + x', 21),
            ("name", None),
            ("@name", None),
        ]
        for source, end in cases:
            with self.subTest(source):
                self.assertEqual(lint.end_of_literal(source, 0), end)

    def test_doc_markup_keeps_its_length(self):
        cases = [
            ('<paramref name="pawn"/>', "`pawn`"),
            ('<see cref="List{T}"/>', "`List{T}`"),
            ('<param name="x">text</param>', "`x`" + " " * 13 + "text" + " " * 8),
            ("<c>x</c>", "  `x`   "),
            ("a &lt; b", "a <    b"),
        ]
        for markup, text in cases:
            with self.subTest(markup):
                converted = lint.markdown_of_doc_text(markup)
                self.assertEqual(len(converted), len(markup))
                self.assertEqual(converted.rstrip(), text.rstrip())

    def test_default_run_leaves_the_fixtures_out(self):
        files = lint.repository_files()
        self.assertIn("README.md", files)
        self.assertEqual([f for f in files if f.startswith(".vale/tests/")], [])
        scanned = lint.repository_files(patterns=())
        self.assertIn(".vale/tests/test_lint.py", scanned)
        self.assertIn("Tests/InGame/hooks.py", scanned)
        self.assertIn("Tests/InGame/runner.toml", scanned)
        self.assertEqual(
            [f for f in scanned if f.startswith(".vale/tests/fixtures/")], []
        )

    def test_default_run_takes_new_files_but_not_ignored_ones(self):
        with tempfile.TemporaryDirectory() as root:

            def write(name, text="x\n"):
                os.makedirs(os.path.dirname(os.path.join(root, name)), exist_ok=True)
                with open(os.path.join(root, name), "w", encoding="utf-8") as f:
                    f.write(text)

            def git(*args):
                subprocess.run(
                    ["git", *args], cwd=root, check=True, capture_output=True
                )

            git("init", "-q")
            write(".gitignore", "obj/\n")
            for name in [
                "Tracked.md",
                "Gone.xml",
                "New file.cs",
                "Sub/New.xml",
                "obj/Generated.cs",
                "Notes.txt",
                "Languages/English/Keyed/Text.xml",
                "Languages/German (Deutsch)/Keyed/Text.xml",
                "Mod/Languages/French/Strings/Names.txt",
                ".vale/tests/fixtures/New.md",
                ".vale/tests/test_new.py",
            ]:
                write(name)
            git("add", "Tracked.md", "Gone.xml")
            os.remove(os.path.join(root, "Gone.xml"))
            self.assertEqual(
                lint.repository_files(root),
                [
                    "Languages/English/Keyed/Text.xml",
                    "New file.cs",
                    "Sub/New.xml",
                    "Tracked.md",
                ],
            )
            # With no patterns, every file, for the curly quote scan.
            self.assertEqual(
                lint.repository_files(root, patterns=()),
                [
                    ".gitignore",
                    ".vale/tests/test_new.py",
                    "Languages/English/Keyed/Text.xml",
                    "New file.cs",
                    "Notes.txt",
                    "Sub/New.xml",
                    "Tracked.md",
                ],
            )


class QuoteScanTests(unittest.TestCase):
    """The scan for curly quotes, which covers what Vale doesn't read. No Vale needed."""

    def test_each_curly_quote_at_its_line_and_column(self):
        with tempfile.TemporaryDirectory() as folder:
            files = {
                # A byte order mark doesn't count as a column.
                "Text.txt": "\ufeff\u201cx\u201d\nplain\n  it\u2019s \u2018a\u2019\n".encode(),
                # Not text: a NUL byte, and bytes that aren't UTF-8 (Windows-1252's curly quotes).
                "Binary.dll": b"\x00\xe2\x80\x9c",
                "Latin.txt": b"caf\xe9 \x93x\x94\n",
            }
            for name, data in files.items():
                with open(os.path.join(folder, name), "wb") as f:
                    f.write(data)
            paths = [os.path.join(folder, name) for name in files]
            found = [
                (os.path.basename(a[0]), *a[1:5]) for a in lint.quote_alerts(paths)
            ]
            check = lint.QUOTE_CHECK
            self.assertEqual(
                found,
                [
                    ("Text.txt", 1, 1, "error", check),
                    ("Text.txt", 1, 3, "error", check),
                    ("Text.txt", 3, 5, "error", check),
                    ("Text.txt", 3, 8, "error", check),
                    ("Text.txt", 3, 10, "error", check),
                ],
            )

    def test_a_script_is_scanned_without_vale(self):
        with tempfile.TemporaryDirectory() as folder:
            with open(os.path.join(folder, "run.sh"), "w", encoding="utf-8") as f:
                f.write('#!/bin/bash\necho "\u201chi\u201d"\n')
            done = EndToEndTests.run_lint("run.sh", cwd=folder)
        message = "Use a straight quote or apostrophe instead of '{}'."
        self.assertEqual(done.returncode, 1, done.stderr)
        self.assertEqual(
            done.stdout.splitlines(),
            [
                f"run.sh:2:7: error: {lint.QUOTE_CHECK}: " + message.format("\u201c"),
                f"run.sh:2:10: error: {lint.QUOTE_CHECK}: " + message.format("\u201d"),
            ],
        )


@unittest.skipUnless(shutil.which("vale"), "Vale isn't installed")
class EndToEndTests(unittest.TestCase):
    """lint.py run as a command, with Vale."""

    @staticmethod
    def run_lint(*args, cwd=FIXTURES):
        return subprocess.run(
            [sys.executable, "-I", SCRIPT, *args],
            capture_output=True,
            text=True,
            check=False,
            cwd=cwd,
        )

    @staticmethod
    def alerts(stdout):
        found = set()
        for line in stdout.splitlines():
            path, line_number, column, _level, check, _message = line.split(":", 5)
            found.add((path, int(line_number), int(column), check.strip()))
        return found

    def test_every_alert_where_expected_and_no_others(self):
        done = self.run_lint(*ALL)
        self.assertEqual(done.returncode, 1, done.stderr)
        expected = set().union(*(expected_alerts(name) for name in ALL))
        self.assertEqual(self.alerts(done.stdout), expected)
        # Each once: a curly quote both Vale and the scan find is reported once.
        self.assertEqual(len(done.stdout.splitlines()), len(expected))

    def test_clean_file(self):
        done = self.run_lint("Clean.md")
        self.assertEqual((done.returncode, done.stdout), (0, ""), done.stderr)

    def test_paths_are_relative_to_the_callers_folder(self):
        root = lint.ROOT
        from_root = self.run_lint(".vale/tests/fixtures/Strings.cs", cwd=root)
        self.assertTrue(
            from_root.stdout.startswith(".vale/tests/fixtures/Strings.cs:13:16: "),
            from_root.stdout,
        )
        from_subfolder = self.run_lint("fixtures/Strings.cs", cwd=HERE)
        self.assertTrue(
            from_subfolder.stdout.startswith("fixtures/Strings.cs:13:16: "),
            from_subfolder.stdout,
        )
        with tempfile.TemporaryDirectory() as outside:
            copy = os.path.join(outside, "Copy.cs")
            shutil.copy(os.path.join(FIXTURES, "Strings.cs"), copy)
            elsewhere = self.run_lint(copy, cwd=FIXTURES)
            shown = os.path.relpath(os.path.realpath(copy), os.path.realpath(FIXTURES))
            self.assertTrue(
                elsewhere.stdout.startswith(shown + ":13:16: "), elsewhere.stdout
            )
            self.assertEqual(
                len(elsewhere.stdout.splitlines()), len(expected_alerts("Strings.cs"))
            )

    def test_only_english_language_files_are_checked(self):
        with tempfile.TemporaryDirectory() as folder:
            names = [f"Languages/{n}/Keyed/Keyed.xml" for n in ("English", "French")]
            for name in names:
                os.makedirs(os.path.dirname(os.path.join(folder, name)))
                shutil.copy(
                    os.path.join(FIXTURES, "Keyed.xml"), os.path.join(folder, name)
                )
            english, french = names
            note = f"{french}: not checked, as the rules are for English\n"
            both = self.run_lint(*names, cwd=folder)
            self.assertEqual((both.returncode, both.stderr), (1, note))
            self.assertEqual(
                self.alerts(both.stdout),
                {(english, *alert[1:]) for alert in expected_alerts("Keyed.xml")},
            )
            # Alone, it must not turn into a run over the whole repository.
            alone = self.run_lint(french, cwd=folder)
            self.assertEqual(
                (alone.returncode, alone.stdout, alone.stderr), (0, "", note)
            )
            # Plain vale, as an editor runs it, goes by .vale.ini.
            plain = subprocess.run(
                ["vale", f"--config={lint.CONFIG}", "--output=JSON", *names],
                capture_output=True,
                text=True,
                check=False,
                cwd=folder,
            )
            self.assertEqual(list(json.loads(plain.stdout)), [english], plain.stderr)

    def test_missing_file(self):
        done = self.run_lint("Nope.cs")
        self.assertEqual(
            (done.returncode, done.stdout, done.stderr),
            (2, "", "Nope.cs: no such file\n"),
        )


@unittest.skipUnless(shutil.which("vale"), "Vale isn't installed")
class AmericanSpellingTests(unittest.TestCase):
    """SameRoomLovin.AmericanSpelling, the rule that flags British spellings, which Vale's dictionary accepts."""

    @staticmethod
    def american_alerts(words):
        """{line: message} of the rule's alerts on a Markdown file with each word in its own paragraph."""
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "Words.md")
            with open(path, "w", encoding="utf-8") as f:
                f.write("# Words\n\n" + "\n\n".join(words) + "\n")
            done = EndToEndTests.run_lint(path, cwd=folder)
        found = {}
        for line in done.stdout.splitlines():
            _path, line_number, column, _level, check, message = line.split(":", 5)
            if check.strip() == "SameRoomLovin.AmericanSpelling":
                found[int(line_number), int(column)] = message.strip()
        return found

    def test_british_spellings_get_the_american_one(self):
        message = "Use the American spelling '{}' instead of '{}'."
        expected = {
            (3 + 2 * i, 1): message.format(BRITISH[word], word)
            for i, word in enumerate(BRITISH)
        }
        self.assertEqual(self.american_alerts(list(BRITISH)), expected)

    def test_american_words_pass(self):
        self.assertEqual(self.american_alerts(AMERICAN), {})


class AmericanSpellingCoverageTests(unittest.TestCase):
    """No Vale needed."""

    def test_every_pattern_is_tested(self):
        with open(AMERICAN_RULE, encoding="utf-8") as f:
            text = f.read()
        swap = text[text.index("\nswap:\n") :]
        keys = re.findall(r"^  '?([^'#\n]+?)'?: \S", swap, re.MULTILINE)
        self.assertGreater(len(keys), 50)
        for key in keys:
            with self.subTest(key):
                self.assertTrue(
                    any(re.fullmatch(key, word, re.IGNORECASE) for word in BRITISH)
                )


if __name__ == "__main__":
    unittest.main()
