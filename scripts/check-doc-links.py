#!/usr/bin/env python3
"""Fails on a dead link or a missing file in the tracked Markdown documents.

  python3 scripts/check-doc-links.py              check the repository
  python3 scripts/check-doc-links.py --self-test  check the checker

Every document: a relative link names a tracked file or folder, and its #anchor
a heading of that document. Current documents also: a `code` span that is a path
from a top-level folder of the repository names one that exists. Dated documents
(HISTORY) may name files that are gone, and a paragraph that says "umbrella" may
name files of the umbrella repository. Web links are not followed.
"""
import posixpath
import re
import subprocess
import sys

HISTORY = ("docs/archive/", "docs/superpowers/", "docs/architecture/",
           "docs/EFFECTS_AUDIT.md", "docs/WIRE_CONTRACT.md", "MODERN_COVERAGE.md")
EXTENSIONS = (".cs", ".csproj", ".json", ".md", ".mjs", ".props", ".ps1", ".py",
              ".sh", ".sln", ".tsv", ".txt", ".yml", ".yaml", ".gz")

HELP = ("To fix: point the link or path at a tracked file or an existing heading (`git add` a new file first). "
        "A file of the umbrella repository needs the word \"umbrella\" in its paragraph.")


def slug(heading):
    """The anchor GitHub gives a heading."""
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", heading).strip().lower()
    return re.sub(r"[^\w\- ]", "", text).replace(" ", "-")


def prose(text):
    """(line number, line) for every line outside a fenced block."""
    fence = None
    for number, line in enumerate(text.splitlines(), 1):
        mark = re.match(r"\s*(```+|~~~+)", line)
        if fence:
            if mark and mark[1].startswith(fence):
                fence = None
        elif mark:
            fence = mark[1]
        else:
            yield number, line


def anchors(text):
    found, seen = set(), {}
    for _, line in prose(text):
        heading = re.match(r"#{1,6}\s+(.*)", line)
        if heading:
            name = slug(heading[1])
            count = seen.get(name, 0)
            seen[name] = count + 1
            found.add(f"{name}-{count}" if count else name)
        found.update(re.findall(r'<a (?:name|id)="([^"]+)"', line))
    return found


def umbrella_lines(text):
    """The numbers of the lines in a paragraph that says "umbrella"."""
    found, paragraph, marked = set(), [], False
    for number, line in enumerate(text.splitlines() + [""], 1):
        if line.strip():
            paragraph.append(number)
            marked = marked or "umbrella" in line.lower()
        else:
            found.update(paragraph if marked else [])
            paragraph, marked = [], False
    return found


def check(documents, files):
    """documents: path -> text of each Markdown file. files: every tracked path."""
    folders = {"."}
    for path in files:
        parts = path.split("/")
        folders.update("/".join(parts[:i]) for i in range(1, len(parts)))
    tops = {p.split("/")[0] for p in files if "/" in p}
    exists = lambda p: p in files or p in folders
    problems = []
    for name, text in sorted(documents.items()):
        here = posixpath.dirname(name)
        umbrella = umbrella_lines(text)
        for number, line in prose(text):
            for target in re.findall(r"\]\(<?([^)\s>]+)", re.sub(r"`[^`]*`", "``", line)):
                if re.match(r"[a-z][a-z0-9+.-]*:", target):
                    continue
                path, _, anchor = target.partition("#")
                to = posixpath.normpath(posixpath.join(here, path)) if path else name
                if not exists(to):
                    problems.append(f"{name}:{number}: dead link {target}")
                elif anchor and to in documents and anchor not in anchors(documents[to]):
                    problems.append(f"{name}:{number}: no heading for {target}")
            if name.startswith(HISTORY) or number in umbrella:
                continue
            for span in re.findall(r"`([^`\s]+)`", line):
                path = re.sub(r":\d+$", "", span).rstrip("/")
                if path.split("/")[0] not in tops or not (span.endswith("/") or path.endswith(EXTENSIONS)):
                    continue
                if any(c in path for c in "*<>{}$=") or "…" in path:
                    continue
                if not exists(path) and not exists(posixpath.join(here, path)):
                    problems.append(f"{name}:{number}: no such path {span}")
    return problems


def self_test():
    documents = {
        "README.md": "# A b\n## A b\n[ok](docs/x.md#here) [me](#a-b-1) [web](https://e.org/n)\n"
                     "`docs/x.md` `docs/<name>.md` `Gone.cs` `[no](link)`\n```\n[no](fenced)\n```\n",
        "docs/x.md": '<a id="here"></a>\n[up](../README.md)\n',
    }
    files = set(documents)
    assert check(documents, files) == [], check(documents, files)
    documents["docs/x.md"] += "[a](gone.md) [b](../README.md#gone) `docs/gone.md:3`\n\nThe umbrella keeps\n`docs/plan.md`.\n"
    assert [p.split(": ", 1)[1] for p in check(documents, files)] == [
        "dead link gone.md", "no heading for ../README.md#gone", "no such path docs/gone.md:3"]
    old = {"docs/archive/a.md": "`docs/gone.md` [a](gone.md)"}
    assert check(old, {"docs/archive/a.md"}) == ["docs/archive/a.md:1: dead link gone.md"]
    print("check-doc-links: self-test passed")


def main():
    if sys.argv[1:] == ["--self-test"]:
        self_test()
        return 0
    root = subprocess.check_output(["git", "rev-parse", "--show-toplevel"], text=True).strip()
    files = set(subprocess.check_output(["git", "-C", root, "ls-files", "-z"]).decode().split("\0")) - {""}
    documents = {}
    for path in files:
        if path.endswith(".md"):
            with open(f"{root}/{path}", encoding="utf-8") as handle:
                documents[path] = handle.read()
    problems = check(documents, files)
    print("\n".join(problems) if problems else f"check-doc-links: {len(documents)} documents, no dead link or path")
    if problems:
        print(HELP)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
