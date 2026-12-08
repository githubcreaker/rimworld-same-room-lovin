"""Run Vale over this repository: the Markdown docs, the prose in the XML, and the comments in the C# code.

Usage, from anywhere in the repository (Python 3, no packages):

    python3 .vale/lint.py [file ...]

With no files it checks every tracked Markdown, XML and C# file. It prints one alert per line,
file:line:column: level: rule: message, and exits 1 when any alert is an error (spelling or a term's case).

Markdown and XML go to Vale as they are (.vale.ini says how). C# doesn't: Vale reads doc comments badly. After a
tag such as <paramref name="pawn"/> the rest of the line goes unchecked, and the text inside <param> and <returns>
is skipped. So each C# file's comments are copied into a Markdown file, on the same lines, with doc tags turned
into code spans (<paramref name="pawn"/> becomes `pawn`, <c>x</c> becomes `x`) and code and strings left out.
Those copies are linted with .vale.ini's Markdown rules, and the alerts are reported at the C# file's own lines
and columns.
"""

import json
import os
import re
import subprocess
import sys
import tempfile

ROOT = subprocess.run(
    ["git", "rev-parse", "--show-toplevel"],
    capture_output=True,
    text=True,
    check=True,
    cwd=os.path.dirname(os.path.abspath(__file__)),
).stdout.strip()
CONFIG = os.path.join(ROOT, ".vale.ini")

# Doc-comment markup, replaced by text of the same length so that columns still match the C# file.
REFERENCE = re.compile(
    r'<(?:see|seealso|paramref|typeparamref)\s+(?:cref|name|langword)="([^"]*)"\s*/>'
)
NAMED_BLOCK = re.compile(r'<(?:param|typeparam)\s+name="([^"]*)"\s*>')
CODE_OPEN, CODE_CLOSE = re.compile(r"<c>"), re.compile(r"</c>")
OTHER_TAG = re.compile(r"</?[A-Za-z][^>]*>")
ENTITY = re.compile(r"&(lt|gt|amp|quot|apos);")
ENTITY_TEXT = {"lt": "<", "gt": ">", "amp": "&", "quot": '"', "apos": "'"}


def padded(text, length):
    return text + " " * (length - len(text)) if len(text) <= length else text[:length]


def markdown_of_doc_text(text):
    """Turns doc-comment markup into Markdown of the same length."""
    text = REFERENCE.sub(
        lambda m: padded("`" + m.group(1) + "`", len(m.group(0))), text
    )
    text = NAMED_BLOCK.sub(
        lambda m: padded("`" + m.group(1) + "`", len(m.group(0))), text
    )
    text = CODE_OPEN.sub("  `", text)
    text = CODE_CLOSE.sub("`   ", text)
    text = OTHER_TAG.sub(lambda m: " " * len(m.group(0)), text)
    return ENTITY.sub(lambda m: padded(ENTITY_TEXT[m.group(1)], len(m.group(0))), text)


def comments_by_line(source):
    """For each line of C# source: (column where the comment text starts, the comment text), or None.

    Skips strings ("...", @"...") and character literals. Block comments keep their text and lose a leading '*'.
    """
    result = []
    in_block = False
    for line in source.split("\n"):
        found = None
        i = 0
        if in_block:
            start = i
            end = line.find("*/")
            body = line if end < 0 else line[:end]
            stripped = body.lstrip()
            if stripped.startswith("*"):
                start = len(body) - len(stripped) + 1
            found = (start, line[start : len(body)])
            if end < 0:
                result.append(found)
                continue
            in_block = False
            i = end + 2
        while i < len(line):
            ch = line[i]
            if ch == '"' or (ch == "@" and line[i + 1 : i + 2] == '"'):
                verbatim = ch == "@"
                i += 2 if verbatim else 1
                while i < len(line):
                    if not verbatim and line[i] == "\\":
                        i += 2
                        continue
                    if line[i] == '"':
                        if verbatim and line[i + 1 : i + 2] == '"':
                            i += 2
                            continue
                        break
                    i += 1
                i += 1
            elif ch == "'":
                i += 1
                while i < len(line) and line[i] != "'":
                    i += 2 if line[i] == "\\" else 1
                i += 1
            elif line.startswith("//", i):
                start = i + (3 if line.startswith("///", i) else 2)
                found = (start, line[start:])
                break
            elif line.startswith("/*", i):
                start = i + 2
                end = line.find("*/", start)
                if end < 0:
                    found = (start, line[start:])
                    in_block = True
                    break
                found = (start, line[start:end])
                i = end + 2
            else:
                i += 1
        result.append(found)
    return result


def comment_markdown(path):
    """The comments of a C# file as Markdown, one line per source line, and each line's column offset."""
    with open(path, encoding="utf-8-sig") as f:
        lines = comments_by_line(f.read())
    markdown, offsets = [], []
    for found in lines:
        if found is None:
            markdown.append("")
            offsets.append(0)
            continue
        start, text = found
        text = markdown_of_doc_text(text)
        # Leading spaces would make an indented code block, which Vale skips.
        indent = len(text) - len(text.lstrip())
        markdown.append(text.strip())
        offsets.append(start + indent)
    return "\n".join(markdown) + "\n", offsets


def run_vale(paths):
    if not paths:
        return {}
    done = subprocess.run(
        ["vale", "--config=" + CONFIG, "--output=JSON", *paths],
        capture_output=True,
        text=True,
        check=False,
    )
    if done.returncode not in (0, 1) or not done.stdout.strip():
        sys.stderr.write(done.stderr)
        sys.exit(2)
    for line in done.stderr.splitlines():
        if not line.startswith("W101"):
            sys.stderr.write(line + "\n")
    return json.loads(done.stdout)


def main(args):
    os.chdir(ROOT)
    if args:
        files = [os.path.relpath(os.path.abspath(a), ROOT) for a in args]
    else:
        files = subprocess.run(
            ["git", "ls-files", "*.md", "*.xml", "*.cs"],
            capture_output=True,
            text=True,
            check=True,
        ).stdout.split()
    alerts = []  # (file, line, column, level, check, message)
    for path, found in run_vale([f for f in files if not f.endswith(".cs")]).items():
        for a in found:
            alerts.append(
                (path, a["Line"], a["Span"][0], a["Severity"], a["Check"], a["Message"])
            )
    csharp = [f for f in files if f.endswith(".cs")]
    with tempfile.TemporaryDirectory(prefix="srl-vale-") as tmp:
        copies, offsets = {}, {}
        for path in csharp:
            markdown, offsets[path] = comment_markdown(path)
            copy = os.path.join(tmp, path + ".md")
            os.makedirs(os.path.dirname(copy), exist_ok=True)
            with open(copy, "w", encoding="utf-8") as f:
                f.write(markdown)
            copies[os.path.realpath(copy)] = path
        for copy, found in run_vale(list(copies)).items():
            path = copies[
                os.path.realpath(
                    copy if os.path.isabs(copy) else os.path.join(ROOT, copy)
                )
            ]
            for a in found:
                column = a["Span"][0] + offsets[path][a["Line"] - 1]
                alerts.append(
                    (path, a["Line"], column, a["Severity"], a["Check"], a["Message"])
                )
    for path, line, column, level, check, message in sorted(alerts):
        print(f"{path}:{line}:{column}: {level}: {check}: {message}")
    return 1 if any(a[3] == "error" for a in alerts) else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
