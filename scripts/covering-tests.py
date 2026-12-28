#!/usr/bin/env python3
"""Pick the tests that cover a diff (Majik-Gaming/majik#6171).

  covering-tests.py [<base>]   print, per test project, the `dotnet test` line for
                               the tests that cover the diff against <base>
                               (default origin/main), ready to paste; runs nothing
  covering-tests.py --move-rows [<commit>] [--name <name>]
                               move the rows a branch added to tools/covering-tests.tsv
                               into tools/covering-tests/<name>.tsv (name: the branch)
  covering-tests.py --card-guards [--max-cases N] [<base>]
                               run the per-card guards over only the cards the diff
                               against <base> changes (tools/card-guards.sh)
  covering-tests.py --self-test

Run it through tools/covering-tests.sh. The routing is data: rows that map changed
paths to test classes and namespaces, in tools/covering-tests.tsv (frozen: nothing is
added there) and tools/covering-tests/*.tsv (one new file for each branch, so two
branches never append at one point). This file only parses those rows,
reads the diff, and prints. A path, a base or a table cell is never put on a command
line unchecked: every name printed was matched against a strict identifier pattern
first, and the line is one `tools/test-slot.sh` command with a `dotnet test` filter in single
quotes around characters from [A-Za-z0-9_.~|].

A green selection never certifies a head: CI runs the full suite.
"""
import collections
import filecmp
import glob
import gzip
import json
import os
import pathlib
import re
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree

import card_definitions as definitions
from card_definitions import DEFINED_PATH, IDENT, code_names

ROOT = pathlib.Path(__file__).resolve().parent.parent
TABLE = "tools/covering-tests.tsv"
ROWS_DIR = "tools/covering-tests"
ROWS_README = "README.md"
MOVE = "tools/covering-tests.sh --move-rows"
FIXTURES = "scripts/covering-tests-fixtures"
DEFAULT_BASE = "origin/main"

# The bounds of the always-run set (owner decision on #6171, 2026-12-15). A class is
# in @always only if it is a source, syntax, assembly or inventory scan with no game
# in it and costs under ALWAYS_CLASS_LIMIT seconds; the set as a whole stays under
# ALWAYS_TOTAL_LIMIT seconds. A typical diff selects under DIFF_LIMIT seconds. The
# seconds are the per-class times recorded in the table (TRX elapsed, summed).
ALWAYS_CLASS_LIMIT = 10.0
ALWAYS_TOTAL_LIMIT = 120.0
DIFF_LIMIT = 240.0

COLUMNS = ("path", "project", "kind", "target", "seconds", "evidence")
KINDS = ("class", "namespace", "touched")
ALWAYS = "@always"
# A row of the card run (tools/card-guards.sh): a per-card guard, its seconds measured filtered.
CARDS = "@cards"
MAX_CARD_CASES = 2000
# What a card is made of: a changed file here changes the cards it names.
RECORDS_PATH = re.compile(r"Majik\.Core/CardData/Records/[^/]+\.tsv")
JSON_PATH = re.compile(r"Majik\.Core/CardData/Cards/[^/]+\.json")
FACTORY_PATH = re.compile(r"Majik\.Core/CardData/Factories/(?:[^/]+/)*[^/]+\.cs")
POOL = "Majik.Core/CardData/Embedded/modern-cards.json.gz"
CARDS_VARIABLE = "MAJIK_GUARD_CARDS"
CARDS_COMMAND = "tools/card-guards.sh"
REMOTE = "tools/test-remote.sh"
# The test projects whose tests play single cards: a test that names a changed card there is run.
NAMING_PROJECTS = ("Majik.Core.Tests", "Majik.Core.Api.Tests")
# Family tests that judge the families' readers, not cards: each takes minutes.
READER_LANES = ("Families.FamilyMutationLane", "Families.FamilyMutantCountTests", "Families.Fixtures.")
GUARD_TRAIT = re.compile(r'\[\s*Trait\(\s*"Category"\s*,\s*"Guard"\s*\)')
# A factory that takes its name from the definition class: const string CardName = X.CardName.
BORROWED_NAME_RE = re.compile(rf"\bconst\s+string\s+CardName\s*=\s*({IDENT})\.CardName\b")
TARGET_RE = re.compile(rf"^{IDENT}(?:\.{IDENT})*$")
PROJECT_RE = re.compile(r"^Majik\.[A-Za-z0-9]+(?:\.[A-Za-z0-9]+)*$")
PATH_RE = re.compile(r"^[A-Za-z0-9._@+*?/-]+$")
SECONDS_RE = re.compile(r"^[0-9]+(?:\.[0-9]+)?$")
ROWS_NAME_RE = re.compile(r"^[a-z0-9][a-z0-9._-]*\.tsv$")
# One pasted command stays under this many characters. A Windows program that hands a line to Git Bash
# (`bash -c`, as an agent's shell does) loses what is past 8,186 characters.
MAX_LINE = 7000
SLOT = "tools/test-slot.sh"
LAST_LINE = "A green selection does not certify a head: CI is the full run."

# The name rule of Majik.TestSupport/GuardClasses.cs for scans and inventories: a
# class matching it must have a row, so a new one is decided, not forgotten.
SCAN_NAME = re.compile(
    r"(Scan|Inventory|Tripwire|Parity|Audit|Ceiling|Ratchet|Baseline|Drift)(Unit|Policy|Shape)?Tests?$|^GuardTraitTests$")
# What makes a class "have a game in it": it builds one.
GAME_START = re.compile(
    r"\bnew\s+(?:Majik\.TestSupport\.)?(?:TestGame|GameDriver|GameFacade|BotTestScenario)\s*\(|"
    r"\b(?:TestGame|BotTestScenario)\??\s+\w+\s*=\s*new\s*\(|"
    r"\b(?:TestGame|GameFacade\.Create\w*|GameBuilder|ProvingGames|BotSeat|LiveTable\.Create)\s*(?:\.\w+)?\s*\(")
CLASS_RE = re.compile(
    rf"^(?:(?:public|internal|sealed|static|abstract|partial|unsafe|file)\s+)*class\s+({IDENT})", re.M)
NAMESPACE_RE = re.compile(rf"^namespace\s+({IDENT}(?:\.{IDENT})*)\s*;", re.M)
BLOCK_NAMESPACE_RE = re.compile(rf"^namespace\s+{IDENT}(?:\.{IDENT})*\s*(?:\{{|$)", re.M)
TEST_ATTR_RE = re.compile(r"\[\s*(?:[\w.]+\.)?\w*(?:Fact|Theory)\b")
CHECK_TRAIT = 'Trait("ReleaseCohortFiltered", "check")'
CARD_CHECK = re.compile(
    rf'^    \[Trait\("ReleaseCohortFiltered", "check"\)\][^\n]*\n'
    rf'(?:    (?:\[[^\n]+|//[^\n]*)\n)*    public (?:async )?(?:void|Task) ({IDENT})\(', re.M)
# A [ProvesFamily] test that sweeps: it plays the family's cards, filtered to the changed ones, with or without the trait.
FAMILY_SWEEP = re.compile(
    r'^    \[[^\n]*\bProvesFamily\([^\n]*\n(?:    (?:\[[^\n]+|//[^\n]*)\n)*'
    r'    public [^\n]*?\([^\n]*\)\s*(?:=>[^;]*?\b(?:ScenarioSweep\.Run|Sweep)\(|\n    \{(?:(?!\n    \}).)*?\b(?:ScenarioSweep\.Run|Sweep)\()',
    re.M | re.S)
MAX_FILE = 4 * 1024 * 1024


class Problem(Exception):
    """Bad data or a bad request: reported on stderr, exit 1 (data) or 2 (usage, git)."""

    def __init__(self, message, code=1):
        super().__init__(message)
        self.code = code


Row = collections.namedtuple("Row", "line path project kind target seconds evidence source")


def show(text):
    """A string made safe to print: no control characters, no escapes of the terminal."""
    return "".join(c if " " <= c < "\x7f" else f"\\x{ord(c) & 0xFFFF:02x}" if ord(c) < 0x10000 else "?" for c in text)


# ---- the table ---------------------------------------------------------------------


def glob_regex(pattern):
    """A repo-relative, case-sensitive glob: * and ? within a segment, ** a whole segment
    standing for zero or more segments."""
    segments = pattern.split("/")
    out = []
    for i, seg in enumerate(segments):
        last = i == len(segments) - 1
        if seg == "**":
            out.append(r"[^/]+(?:/[^/]+)*" if last else r"(?:[^/]+/)*")
            continue
        if "**" in seg:
            raise ValueError("`**` must be a whole segment")
        out.append("".join("[^/]*" if c == "*" else "[^/]" if c == "?" else re.escape(c) for c in seg))
        if not last:
            out.append("/")
    return re.compile("".join(out), re.S)


def parse_table(text, projects, source=TABLE):
    """(rows, errors): every problem of the table, each with file and line."""
    rows, errors, seen = [], [], set()
    if "\0" in text:
        return [], [f"{source}: a NUL byte"]
    for number, raw in enumerate(text.split("\n"), 1):
        line = raw[:-1] if raw.endswith("\r") else raw
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        where = f"{source}:{number}"
        cells = line.split("\t")
        if len(cells) != len(COLUMNS):
            errors.append(f"{where}: {len(cells)} tab-separated columns, expected {len(COLUMNS)} ({' '.join(COLUMNS)})")
            continue
        path, project, kind, target, seconds, evidence = cells
        bad = []
        if path not in (ALWAYS, CARDS):
            if not PATH_RE.fullmatch(path) or path.startswith(("/", "@")) or "//" in path or path.endswith("/") \
                    or any(seg in (".", "..") for seg in path.split("/")):
                bad.append(f"path '{show(path)}' is not @always or a safe repo-relative glob")
            else:
                try:
                    glob_regex(path)
                except ValueError as e:
                    bad.append(f"path '{path}': {e}")
        if project not in projects:
            bad.append(f"unknown test project '{show(project)}' (known: {', '.join(sorted(projects))})")
        if kind not in KINDS:
            bad.append(f"unknown kind '{show(kind)}' (class, namespace or touched)")
        elif kind == "touched":
            if target != "-" or seconds != "-" or path == ALWAYS:
                bad.append("a touched row has a glob path, target '-' and seconds '-'")
        elif not TARGET_RE.fullmatch(target) or len(target) > 200:
            bad.append(f"target '{show(target)[:80]}' is not a dotted identifier")
        if seconds != "-" and not SECONDS_RE.fullmatch(seconds):
            bad.append(f"seconds '{show(seconds)}' is not a number or '-'")
        if path == ALWAYS and (kind != "class" or seconds == "-"):
            bad.append("an @always row is a class with its recorded seconds")
        if path == CARDS and (kind != "class" or seconds == "-"):
            bad.append("an @cards row must name a class with its recorded filtered seconds")
        if not evidence.strip():
            bad.append("empty evidence (a pull request and why, or 'source/inventory')")
        key = (path, project, kind, target)
        if not bad and key in seen:
            bad.append("duplicate of an earlier row")
        if bad:
            errors.extend(f"{where}: {b}" for b in bad)
            continue
        seen.add(key)
        rows.append(Row(number, path, project, kind, target, None if seconds == "-" else float(seconds), evidence, source))
    if not rows and not errors:
        errors.append(f"{source}: no rows")
    return rows, errors


def rows_files(root):
    """(names, errors) of the row files in ROWS_DIR, sorted. Anything else in the folder is an error,
    so that a misnamed file is never silently left unread."""
    folder = pathlib.Path(root) / ROWS_DIR
    if not os.path.lexists(folder):
        return [], []
    if folder.is_symlink() or not folder.is_dir():
        return [], [f"{ROWS_DIR}: not a folder"]
    names, errors = [], []
    for name in sorted(os.listdir(folder)):
        if name == ROWS_README:
            continue
        if not ROWS_NAME_RE.fullmatch(name):
            errors.append(f"{ROWS_DIR}/{show(name)}: not a row file: name it [a-z0-9][a-z0-9._-]*.tsv")
        else:
            names.append(name)
    return names, errors


def merge_duplicates(rows):
    """(rows, notes): one row for each (path, project, kind, target). Two branches may add the same
    row in two files, so this is no error: the first stays, with the largest recorded seconds."""
    kept, notes = {}, []
    for row in rows:
        key = (row.path, row.project, row.kind, row.target)
        first = kept.get(key)
        if first is None:
            kept[key] = row
            continue
        notes.append(f"{row.source}:{row.line}: repeats {first.source}:{first.line}")
        if row.seconds is not None and (first.seconds is None or row.seconds > first.seconds):
            kept[key] = first._replace(seconds=row.seconds)
    return list(kept.values()), notes


def read_rows(root, projects):
    """(rows, errors, notes, found) of the old table and the row files. found is False when
    there is neither."""
    root = pathlib.Path(root)
    names, errors = rows_files(root)
    sources = [f"{ROWS_DIR}/{name}" for name in names]
    if os.path.lexists(root / TABLE):
        sources.insert(0, TABLE)
    rows = []
    for source in sources:
        text = read_text(root / source)
        if text is None:
            errors.append(f"{source}: not a readable file of at most {MAX_FILE} bytes")
            continue
        # The old table may hold only its header once its rows have gone.
        if source == TABLE and names and not data_lines(text):
            continue
        found, bad = parse_table(text, projects, source)
        rows.extend(found)
        errors.extend(bad)
    rows, notes = merge_duplicates(rows)
    return rows, errors, notes, bool(sources or errors)


def always_budget_errors(rows):
    """Why the @always rows break the bounds of #6171: a class over ALWAYS_CLASS_LIMIT seconds, or a set over ALWAYS_TOTAL_LIMIT."""
    always = [r for r in rows if r.path == ALWAYS]
    errors = [f"{r.source}:{r.line}: @always {r.target} records {r.seconds} s; a class of {ALWAYS_CLASS_LIMIT:.0f} s or more is selected by path"
              for r in always if r.seconds is not None and r.seconds >= ALWAYS_CLASS_LIMIT]
    total = sum(r.seconds or 0.0 for r in always)
    if total >= ALWAYS_TOTAL_LIMIT:
        errors.append(f"the @always rows of {TABLE} and {ROWS_DIR}/ record {total:.1f} s; the budget is under {ALWAYS_TOTAL_LIMIT:.0f} s (#6171)")
    return errors


def test_projects(root):
    """The test projects of a checkout: the directories the slot wrapper's --guards visits."""
    return {p.parent.name for p in pathlib.Path(root).glob("*.Tests*/*.csproj") if PROJECT_RE.fullmatch(p.parent.name)}


# ---- sources -----------------------------------------------------------------------


def parse_cs(text):
    """(namespace, [top-level classes], has_tests, problem): from the text of one C# file.
    Only a file-scoped namespace is read; any other shape is a problem, not a guess."""
    match = NAMESPACE_RE.search(text)
    if match is None and BLOCK_NAMESPACE_RE.search(text):
        return None, [], False, "a block-scoped namespace"
    namespace = match.group(1) if match else ""
    return namespace, CLASS_RE.findall(text), bool(TEST_ATTR_RE.search(text)), None


def read_text(path):
    try:
        if path.is_symlink() or not path.is_file() or path.stat().st_size > MAX_FILE:
            return None
        return path.read_bytes().decode("utf-8-sig", errors="replace")
    except OSError:
        return None


def relative_target(project, namespace, name):
    """The row target of a class: its namespace below the project's root namespace, then the name.
    None when the class is outside that namespace."""
    if namespace == project:
        return name
    if namespace.startswith(project + "."):
        return f"{namespace[len(project) + 1:]}.{name}"
    return None


class Index:
    """The classes and namespaces of the test projects, read from source text."""

    def __init__(self):
        self.classes = collections.defaultdict(list)  # (project, target) -> [path]
        self.namespaces = collections.defaultdict(set)  # project -> {relative namespace}
        self.texts = {}  # path -> text, for the guard checks
        self.global_classes = collections.defaultdict(list)  # (project, name) -> [path]

    @classmethod
    def build(cls, root, projects, files):
        index = cls()
        for rel in files:
            project = rel.split("/", 1)[0]
            if project not in projects or not rel.endswith(".cs"):
                continue
            text = read_text(pathlib.Path(root) / rel)
            if text is None:
                continue
            index.texts[rel] = text
            namespace, classes, _, problem = parse_cs(text)
            if problem:
                continue
            if namespace == "" and classes:
                for name in classes:
                    index.global_classes[(project, name)].append(rel)
                continue
            below = namespace[len(project) + 1:] if namespace.startswith(project + ".") else ""
            parts = below.split(".") if below else []
            for i in range(1, len(parts) + 1):
                index.namespaces[project].add(".".join(parts[:i]))
            for name in classes:
                target = relative_target(project, namespace, name)
                if target is not None:
                    index.classes[(project, target)].append(rel)
        return index


def candidate_files(root, project, names):
    """Files of a test project that declare one of these class names, by git grep (untracked files included)."""
    found = set()
    for i in range(0, len(names), 120):
        pattern = r"(^|[[:space:]])class[[:space:]]+(" + "|".join(names[i:i + 120]) + r")([^A-Za-z0-9_]|$)"
        raw = git(root, "grep", "-l", "-z", "--untracked", "-E", "-e", pattern, "--", f"{project}/", check=False)
        if raw.returncode not in (0, 1):
            raise Problem(f"git grep failed in {project}", 2)
        found.update(p.decode("utf-8", "surrogateescape") for p in raw.stdout.split(b"\0") if p.endswith(b".cs"))
    return sorted(found)


def selected_index(root, selection):
    """An Index of just what a selection names, found by git grep and not by reading every test file:
    the files declaring the selected classes, and for each selected namespace whether any file declares it."""
    index = Index()
    for project, targets in sorted(selection.items()):
        names = sorted({t.rsplit(".", 1)[-1] for k, t in targets if k == "class"})
        built = Index.build(root, {project}, candidate_files(root, project, names)) if names else Index()
        index.classes.update(built.classes)
        index.texts.update(built.texts)
        index.global_classes.update(built.global_classes)
        for kind, target in sorted(targets):
            if kind == "namespace":
                pattern = rf"^namespace[[:space:]]+{re.escape(project + '.' + target)}([.;]|[[:space:]]*$)"
                raw = git(root, "grep", "-l", "-z", "--untracked", "-E", "-e", pattern, "--", f"{project}/", check=False)
                if raw.returncode == 0:
                    index.namespaces[project].add(target)
    return index


def table_source_errors(rows, index):
    """Rows whose target is not in the sources: stale, or in the global namespace."""
    errors = []
    for row in rows:
        if row.kind == "class" and (row.project, row.target) not in index.classes:
            name = row.target.rsplit(".", 1)[-1]
            hint = " (declared in the global namespace, where a row cannot name it)" \
                if (row.project, name) in index.global_classes else ""
            errors.append(f"{row.source}:{row.line}: stale target: no class {row.target} in {row.project}{hint}")
        elif row.kind == "namespace" and row.target not in index.namespaces[row.project]:
            errors.append(f"{row.source}:{row.line}: stale target: no namespace {row.target} in {row.project}")
    return errors


# ---- selection -----------------------------------------------------------------------


def select(paths, rows):
    """(picks, touched, unmatched) for a set of changed paths.

    picks:     {project: {(kind, target): [row, ...]}}  rows that matched, @always included
    touched:   [(project, path)]  changed files under a `touched` row: their own classes
    unmatched: [path]  changed paths no path row (an @always row is not one) covers
    A nonempty diff always gets the @always rows. Pure: no file is read.
    """
    picks = collections.defaultdict(lambda: collections.defaultdict(list))
    touched, unmatched = [], []
    exact = collections.defaultdict(list)
    patterns = []
    for row in rows:
        if row.path in (ALWAYS, CARDS):
            continue
        if "*" in row.path or "?" in row.path:
            patterns.append((row, glob_regex(row.path)))
        else:
            exact[row.path].append(row)
    if paths:
        for row in rows:
            if row.path == ALWAYS:
                picks[row.project][(row.kind, row.target)].append(row)
    for path in sorted(set(paths)):
        hit = False
        alias = definitions.compiled_path(path)
        candidates = exact.get(path, []) + (exact.get(alias, []) if alias != path else [])
        candidates.extend(row for row, regex in patterns
                          if regex.fullmatch(path) or (alias != path and regex.fullmatch(alias)))
        for row in candidates:
            hit = True
            if row.kind == "touched":
                touched.append((row.project, path))
            else:
                picks[row.project][(row.kind, row.target)].append(row)
        if not hit:
            unmatched.append(path)
    return picks, touched, unmatched


def touched_classes(read, touched, notes):
    """Rows for the classes a changed test file declares: {project: {(kind, target)}}.
    read(path) is the text of a changed file, or None for one that is gone."""
    out = collections.defaultdict(set)
    for project, path in touched:
        text = read(path)
        if text is None:
            continue  # deleted, or not a plain file: nothing to run
        namespace, classes, has_tests, problem = parse_cs(text)
        if problem:
            notes.append(f"{show(path)}: {problem}; name its classes yourself")
        elif not has_tests:
            notes.append(f"{show(path)}: no test in it (a helper): run the classes that use it")
        elif not classes:
            notes.append(f"{show(path)}: could not read its test classes; run them by name")
        elif namespace == "":
            notes.append(f"{show(path)}: its classes are in the global namespace: run them by name")
        else:
            for name in classes:
                target = relative_target(namespace=namespace, project=project, name=name)
                if target is None:
                    notes.append(f"{show(path)}: namespace {show(namespace)} is outside {project}")
                    break
                out[project].add(("class", target))
    return out


def collapse(targets):
    """Sorted unique (kind, target), without those inside a selected namespace."""
    namespaces = sorted(t for k, t in targets if k == "namespace")
    keep = set()
    for kind, target in targets:
        if not any(target != ns and target.startswith(ns + ".") for ns in namespaces):
            keep.add((kind, target))
    return sorted(keep, key=lambda kt: (kt[1], kt[0]))


def render(selection, command=f'{SLOT} --full "covering-tests.sh selected covering tests" --'):
    """The pasteable lines: {project: [(kind, target)]} -> [str], one command per project
    (split between selectors when one would pass MAX_LINE characters)."""
    lines = []
    for project in sorted(selection):
        if not PROJECT_RE.fullmatch(project):
            raise Problem(f"refusing to print project '{show(project)}'")
        clauses = []
        for _, target in collapse(selection[project]):
            if not TARGET_RE.fullmatch(target):
                raise Problem(f"refusing to print target '{show(target)}'")
            clauses.append(f"FullyQualifiedName~{project}.{target}.")
        head = f"{command} dotnet test {project} --no-build --filter '"
        chunk = []
        for clause in clauses:
            if chunk and len(head) + len("|".join(chunk + [clause])) + 1 > MAX_LINE:
                lines.append(head + "|".join(chunk) + "'")
                chunk = []
            chunk.append(clause)
        if chunk:
            lines.append(head + "|".join(chunk) + "'")
    return lines


def estimate(selection, rows, defaults=None):
    """Seconds recorded in the table for the selected classes and namespaces, and how many
    selected targets have neither a measurement nor a caller-supplied estimate."""
    recorded = dict(defaults or {})
    for row in rows:
        if row.seconds is not None and row.path != CARDS:
            recorded[(row.project, row.kind, row.target)] = row.seconds
    total, unknown = 0.0, 0
    for project, targets in selection.items():
        for kind, target in collapse(targets):
            seconds = recorded.get((project, kind, target))
            if seconds is None:
                unknown += 1
            else:
                total += seconds
    return total, unknown


def unmatched_notes(unmatched, projects):
    """Paths that need manual test selection, as stderr lines."""
    groups = collections.Counter()
    unrouted_tests = set()
    for path in unmatched:
        top = path.split("/", 1)[0]
        if "/" not in path or not top.startswith("Majik."):
            continue
        if top in projects:
            unrouted_tests.add(top)
        else:
            groups["/".join(path.split("/")[:3])] += 1
    notes = [f"no row covers {n} changed file(s) under {show(g)}/" for g, n in sorted(groups.items())[:12]]
    if len(groups) > 12:
        notes.append(f"... and {len(groups) - 12} more directories")
    if notes:
        notes.append("add a row in tools/covering-tests/<your branch>.tsv for narrow coverage, or run the tests you know cover it")
    for project in sorted(unrouted_tests):
        notes.append(f"{project}: changed test project files without a row; run the affected tests and map their coverage")
    return notes


def selection_of(read, paths, rows, projects, notes):
    """{project: {(kind, target)}} for a set of changed paths, with the notes for stderr.
    read(path) is the text of a changed file (see touched_classes)."""
    picks, touched, unmatched = select(paths, rows)
    selection = collections.defaultdict(set)
    for project, by_target in picks.items():
        selection[project].update(by_target)
    for project, targets in touched_classes(read, touched, notes).items():
        selection[project].update(targets)
    notes.extend(unmatched_notes(unmatched, projects))
    return selection


# ---- git ---------------------------------------------------------------------------


def git(root, *args, check=True):
    process = subprocess.run(["git", "-C", str(root), *args], capture_output=True, stdin=subprocess.DEVNULL,
                             env={**os.environ, "GIT_NO_LAZY_FETCH": "1"})
    if check and process.returncode != 0:
        detail = process.stderr.decode("utf-8", "replace").strip().splitlines()
        raise Problem(f"git {args[0]} failed: {show(detail[0]) if detail else process.returncode}", 2)
    return process


def resolve_commit(root, ref):
    process = git(root, "rev-parse", "--verify", "--quiet", "--end-of-options", f"{ref}^{{commit}}", check=False)
    sha = process.stdout.decode().strip()
    if process.returncode != 0 or not re.fullmatch(r"[0-9a-f]{40,64}", sha):
        raise Problem(f"base '{show(ref)}' is not a commit here (fetch it, or name another)", 2)
    return sha


def changed_paths(root, base):
    """Every path that differs from the merge base of <base> and HEAD: committed, staged, unstaged,
    deleted, and (no renames) both sides of a move, plus new files git does not ignore."""
    base_sha = resolve_commit(root, base)
    # A pending merge already includes its target in the index and worktree.
    # Its old merge base would report all of the target's own changes as branch work.
    merge_head = git(root, "rev-parse", "--quiet", "--verify", "MERGE_HEAD", check=False)
    mb = base_sha if merge_head.stdout.decode().strip() == base_sha else git(
        root, "merge-base", base_sha, "HEAD", check=False).stdout.decode().strip()
    if not mb:
        shallow = git(root, "rev-parse", "--is-shallow-repository").stdout.strip() == b"true"
        hint = "; deepen this shallow clone or name a base in its available history" if shallow else ""
        raise Problem(f"base '{show(base)}' and HEAD have no common ancestor here{hint}", 2)
    changed = git(root, "diff", "--name-only", "-z", "--no-renames", mb, "--").stdout
    new = git(root, "ls-files", "--others", "--exclude-standard", "-z").stdout
    paths = sorted({p.decode("utf-8", "surrogateescape") for p in (changed + b"\0" + new).split(b"\0") if p})
    for path in paths:
        if definitions.misplaced(path) and os.path.lexists(pathlib.Path(root) / path):
            raise Problem(f"{show(path)}: the definition pack takes only {definitions.GENERATED}<Class>"
                          f"{definitions.DATA_SUFFIX}, so this file is in no build; move or rename it")
    return paths, mb


def tracked_test_files(root, projects):
    out = []
    for project in sorted(projects):
        raw = git(root, "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", f"{project}/").stdout
        out.extend(p.decode("utf-8", "surrogateescape") for p in raw.split(b"\0") if p.endswith(b".cs"))
    return out


# ---- rows added to the old table ----------------------------------------------------


def data_lines(text):
    """The row lines of a table: neither blank nor a comment."""
    lines = (line[:-1] if line.endswith("\r") else line for line in text.split("\n"))
    return [line for line in lines if line.strip() and not line.lstrip().startswith("#")]


def text_at(root, commit, path):
    """The text of a file at a commit, or None when the commit has no such file."""
    shown = git(root, "show", f"{commit}:{path}", check=False)
    return shown.stdout.decode("utf-8", "replace") if shown.returncode == 0 else None


def texts_at(root, commit, paths):
    """{path: its text at a commit, or None}, from one git process: a diff may change hundreds of card files."""
    for path in paths:
        if "\n" in path:
            raise Problem(f"{show(path)}: cannot read a card blob with a newline in its path")
    request = "".join(f"{commit}:{path}\n" for path in paths).encode("utf-8", "surrogateescape")
    process = subprocess.run(["git", "-C", str(root), "cat-file", "--batch"], input=request, capture_output=True,
                             env={**os.environ, "GIT_NO_LAZY_FETCH": "1"})
    if process.returncode != 0:
        raise Problem("git cat-file failed", 2)
    out, at, texts = process.stdout, 0, {}
    for path in paths:
        end = out.index(b"\n", at)
        header, at = out[at:end].split(), end + 1
        if header[-1] == b"missing":
            texts[path] = None
            continue
        size = int(header[2])
        blob = out[at:at + size]
        texts[path] = blob if definitions.DATA_PATH.fullmatch(path) else blob.decode("utf-8-sig", errors="replace")
        at += size + 1
    return texts


def added_rows(root, commit):
    """The row lines of the old table that the table at commit does not have."""
    text = read_text(pathlib.Path(root) / TABLE)
    before = text_at(root, commit, TABLE)
    if text is None or before is None:
        return []
    left = collections.Counter(data_lines(before))
    added = []
    for line in data_lines(text):
        if left[line]:
            left[line] -= 1
        else:
            added.append(line)
    return added


def moved_message(count):
    return (f"{count} row(s) added to {TABLE}, which takes no new rows: they go in a file of {ROWS_DIR}/ "
            f"named for your branch. Run `{MOVE}` and commit the result.")


def default_commit(root):
    """What the old table is compared with: the main being merged, else the merge base with main."""
    merging = git(root, "rev-parse", "--verify", "--quiet", "MERGE_HEAD", check=False)
    if merging.returncode == 0:
        return merging.stdout.decode().strip()
    found = git(root, "merge-base", resolve_commit(root, DEFAULT_BASE), "HEAD", check=False)
    if found.returncode != 0:
        raise Problem(f"{DEFAULT_BASE} and HEAD have no common ancestor here; name the commit of main", 2)
    return found.stdout.decode().strip()


def row_file_name(name):
    slug = re.sub(r"[^a-z0-9._-]+", "-", name.lower()).strip("-._")[:80].rstrip("-._")
    if not slug:
        raise Problem(f"no file name can be made from '{show(name)}'; pass --name", 2)
    return f"{slug}.tsv"


def move_rows(root, commit=None, name=None, out=None):
    """Move the rows that were added to the old table since <commit> into the branch's row file, and
    put the old table back to what <commit> has, less the rows the branch removed from it."""
    out = out or sys.stdout
    root = pathlib.Path(root)
    commit = resolve_commit(root, commit) if commit else default_commit(root)
    # A commit this tree does not hold yet would have its new rows read as removed by the branch.
    heads = ["HEAD"]
    if git(root, "rev-parse", "--verify", "--quiet", "MERGE_HEAD", check=False).returncode == 0:
        heads.append("MERGE_HEAD")
    if not any(git(root, "merge-base", "--is-ancestor", commit, head, check=False).returncode == 0 for head in heads):
        raise Problem(f"{commit[:12]} is not merged into this branch; merge it first, or name the merge base", 2)
    text = read_text(root / TABLE)
    before = text_at(root, commit, TABLE)
    # Markers are not rows: moved with them, they would end up in the branch's file.
    if text is not None and any(line.startswith(("<<<<<<< ", ">>>>>>> ")) for line in text.split("\n")):
        raise Problem(f"{TABLE} has conflict markers; keep the rows of both sides, then run this again", 2)
    added = added_rows(root, commit)
    if not added:
        print(f"covering-tests: no rows to move from {TABLE}", file=out)
        return 0
    if not name:
        branch = git(root, "symbolic-ref", "--quiet", "--short", "HEAD", check=False)
        name = branch.stdout.decode("utf-8", "replace").strip()
        if not name:
            raise Problem("HEAD is detached; pass --name <branch>", 2)
    target = f"{ROWS_DIR}/{row_file_name(name)}"
    # Each added row goes with the comment lines right above it, if main does not have them.
    old_comments = set(before.split("\n"))
    wanted = collections.Counter(added)
    block, comments = [], []
    for line in text.replace("\r\n", "\n").split("\n"):
        if line.lstrip().startswith("#"):
            if line not in old_comments:
                comments.append(line)
            continue
        if wanted[line]:
            wanted[line] -= 1
            block.extend(comments)
            block.append(line)
        comments = []

    existing = read_text(root / target) if os.path.lexists(root / target) else ""
    if existing is None:
        raise Problem(f"{target}: not a readable file", 2)
    have = {tuple(line.split("\t")[:4]) for line in data_lines(existing)}
    new = []
    for line in block:
        key = tuple(line.split("\t")[:4])
        if not line.lstrip().startswith("#"):
            if key in have:
                continue
            have.add(key)
        new.append(line)
    if existing and not existing.endswith("\n"):
        existing += "\n"
    (root / ROWS_DIR).mkdir(parents=True, exist_ok=True)
    (root / target).write_bytes((existing + "".join(line + "\n" for line in new)).encode("utf-8"))

    removed = collections.Counter(data_lines(before)) - collections.Counter(data_lines(text))
    kept = []
    for line in before.split("\n"):
        if removed[line.rstrip("\r")]:
            removed[line.rstrip("\r")] -= 1
        else:
            kept.append(line)
    (root / TABLE).write_bytes("\n".join(kept).encode("utf-8"))
    print(f"covering-tests: moved {len(added)} row(s) from {TABLE} to {target}; commit both", file=out)
    return 0


# ---- the command -------------------------------------------------------------------


def load_table(root):
    projects = test_projects(root)
    rows, errors, _, found = read_rows(root, projects)
    if not found:
        raise Problem(f"{TABLE} is missing", 2)
    if not rows and not errors:
        errors.append(f"{TABLE}: no rows")
    if errors:
        raise Problem("\n".join(errors))
    return rows, projects


def run(root, base, out, err):
    """Print the covering lines for the diff against base. Exit status."""
    try:
        rows, projects = load_table(root)
        paths, mb = changed_paths(root, base)
        if not paths:
            return 0
        notes = []
        selection = selection_of(lambda p: read_text(pathlib.Path(root) / p), paths, rows, projects, notes)
        card_command = prints_card_command(root, mb, paths)
        if not selection and not card_command:
            raise Problem("the diff selected no tests")
        index = selected_index(root, selection)
        stale = table_source_errors(
            [r for r in rows if (r.kind != "touched") and (r.kind, r.target) in selection.get(r.project, ())], index)
        if stale:
            raise Problem("\n".join(stale))
        lines = render(selection)
        seconds, unknown = estimate(selection, rows)
        added = added_rows(root, mb)
        if added:
            notes.append(moved_message(len(added)))
        if any(p.startswith("Majik.") and p.endswith((".cs", ".csproj")) for p in paths):
            notes.append("local builds skip analyzers: before a push also run tools/full-check.sh")
        for note in notes:
            print(f"covering-tests: {note}", file=err)
        print(f"# {len(paths)} changed file(s) since {mb[:12]}; about {seconds:.0f} s of recorded test time"
              + (f", {unknown} selector(s) unmeasured" if unknown else ""), file=out)
        for line in lines:
            print(line, file=out)
        if card_command:
            print(CARDS_COMMAND if base == DEFAULT_BASE else f"{CARDS_COMMAND} {mb[:12]}", file=out)
        print(f"# {LAST_LINE}", file=out)
        return 0
    except Problem as problem:
        print(f"covering-tests: {problem}", file=err)
        return problem.code


# ---- the card run --------------------------------------------------------------------


def is_card_file(path):
    return any(r.fullmatch(path) for r in (RECORDS_PATH, DEFINED_PATH, FACTORY_PATH, JSON_PATH))


def card_files(paths):
    return [p for p in paths if is_card_file(p)]


def record_rows(path, text):
    """The data rows of a record file, without its header. A row that does not name a card is an error."""
    rows = [line for line in data_lines(text) if not line.startswith("card\tline\t")]
    for line in rows:
        cells = line.split("\t")
        if len(cells) < 2 or not cells[0].strip():
            raise Problem(f"{show(path)}: a row that names no card: '{show(line)[:80]}'")
    return rows


def definition_of(path, text, *, examples=False):
    try:
        return definitions.parse(path, text, examples=examples)
    except ValueError as error:
        raise Problem(str(error)) from None


def card_source(root, path):
    if definitions.DATA_PATH.fullmatch(path):
        try:
            return definitions.read_source(root, path)
        except ValueError as error:
            raise Problem(str(error)) from None
    return read_text(pathlib.Path(root) / path)


def names_of(path, old, new, identities=None):
    """The card names a changed card file is about; old or new is None when the file is not there."""
    if RECORDS_PATH.fullmatch(path):
        before, after = (collections.Counter(record_rows(path, text or "")) for text in (old, new))
        return {line.split("\t")[0] for line in (before - after) + (after - before)}
    if DEFINED_PATH.fullmatch(path) and identities is not None:
        return {name for identity in identities if identity is not None for name in identity.names}
    names = set()
    for text in (old, new):
        if text is None:
            continue
        if DEFINED_PATH.fullmatch(path):
            names.update(definition_of(path, text).names)
        elif FACTORY_PATH.fullmatch(path):
            names.update(code_names(text))
        else:
            try:
                names.add(str(json.loads(text)["name"]))
            except (ValueError, KeyError, TypeError):
                raise Problem(f"{show(path)}: not a card JSON with a name") from None
    return names


def borrowed_names(root, texts):
    """The names of a factory that says CardName = X.CardName: those the file declaring class X states."""
    wanted = {name for text in texts if text is not None for name in BORROWED_NAME_RE.findall(text)}
    names = set()
    for cls in sorted(wanted):
        packed = f"{definitions.GENERATED}{cls}{definitions.DATA_SUFFIX}"
        source = card_source(root, packed)
        if source is not None:
            names.update(definition_of(packed, source).names)
        for path in grep_files(root, ["-E", "-e", rf"class[[:space:]]+{cls}([^A-Za-z0-9_]|$)"], ["Majik.Core/CardData/"]):
            names.update(code_names(read_text(pathlib.Path(root) / path) or ""))
    return names


def grep_files(root, how, where):
    """The C# files under these paths that git grep finds (untracked files included)."""
    raw = git(root, "grep", "-l", "-z", "--untracked", *how, "--", *where, check=False)
    if raw.returncode not in (0, 1):
        raise Problem(f"git grep failed in {', '.join(where)}", 2)
    return sorted(p.decode("utf-8", "surrogateescape") for p in raw.stdout.split(b"\0") if p.endswith(b".cs"))


def plays_its_cards(target):
    """Whether a Guard class that names a card is that card's game test: the family games carry the trait
    for their CI leg. A *GuardTests class and a reader lane judge the whole pool."""
    return (target.startswith("Families.") and not target.endswith("GuardTests")
            and not target.startswith(READER_LANES))


def naming_tests(root, cards, paths, projects):
    """{project: {("class", target)}}: the test classes whose source names a changed card ("Name") or
    a changed factory or definition class. A guard class is left out unless plays_its_cards: it judges the
    whole pool and has its own @cards row when it can be narrowed."""
    where = [f"{project}/" for project in NAMING_PROJECTS if project in projects]
    literals = []
    # A test may name one face of a card (CR 712, 709).
    for name in dict.fromkeys(name for card in cards for name in (card, *card.split(" // "))):
        literals += ["-e", '"' + name.replace("\\", "\\\\").replace('"', '\\"') + '"']
    stems = sorted({definitions.class_key(p) for p in paths
                    if FACTORY_PATH.fullmatch(p) or DEFINED_PATH.fullmatch(p)})
    found = set()
    for how, patterns in ((["-F"], literals), (["-F", "-w"], [a for stem in stems for a in ("-e", stem)])):
        # A few hundred patterns at a time stay under the command-line limit.
        for i in range(0, len(patterns), 400):
            found.update(grep_files(root, how + patterns[i:i + 400], where))
    selection = collections.defaultdict(set)
    for path in sorted(found):
        project = path.split("/", 1)[0]
        text = read_text(pathlib.Path(root) / path)
        if text is None:
            continue
        guard = GUARD_TRAIT.search(text)
        namespace, classes, has_tests, problem = parse_cs(text)
        if problem or not has_tests or not namespace:
            continue
        for name in classes:
            target = relative_target(project, namespace, name)
            if target is not None and (not guard or plays_its_cards(target)):
                selection[project].add(("class", target))
    return selection


def pool_names(root):
    """The names of the embedded pool, or None where there is no pool file (a test repository)."""
    try:
        with gzip.open(pathlib.Path(root) / POOL, "rt", encoding="utf-8-sig") as stream:
            data = json.load(stream)
    except FileNotFoundError:
        return None
    rows = data if isinstance(data, list) else next(v for v in data.values() if isinstance(v, list))
    return {row.get("name", row.get("Name")) for row in rows}


def definition_identities(root, changed, before, after):
    """Check the two inventories independently. Unchanged files are common to both."""
    old, new = ({p: definition_of(p, texts[p]) for p in sorted(changed) if texts[p] is not None}
                for texts in (before, after))
    if not changed:
        return old, new
    raw = git(root, "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", definitions.DEFINED).stdout
    paths = {p.decode("utf-8", "surrogateescape") for p in raw.split(b"\0") if p}
    common = sorted(p for p in paths - changed if DEFINED_PATH.fullmatch(p))
    if not any(definitions.DATA_PATH.fullmatch(p) for paths in (old, new, common) for p in paths):
        return old, new

    def add(by_name, by_key, path, identity):
        for index, keys in ((by_key, (identity.class_key,)), (by_name, sorted(identity.names))):
            for key in keys:
                other = index.setdefault(key.casefold(), path)
                if other != path and (definitions.DATA_PATH.fullmatch(path) or definitions.DATA_PATH.fullmatch(other)):
                    raise Problem(f"{show(path)} and {show(other)} both define {show(key)}")

    names, keys = {}, {}
    for path in common:
        text = card_source(root, path)
        if text is not None:
            add(names, keys, path, definition_of(path, text))
    for tree in (old, new):
        tree_names, tree_keys = names.copy(), keys.copy()
        for path, identity in tree.items():
            add(tree_names, tree_keys, path, identity)
    return old, new


def migration_cards():
    listing = os.environ.get("MAJIK_MIGRATION_CARDS")
    return set(pathlib.Path(listing).read_text(encoding="utf-8").splitlines()) if listing else set()


def changed_cards(root, mb, paths, notes, faces=None):
    """The cards the card files of a diff change, by their pool names, sorted. A card JSON or definition
    may name one face of a card (CR 712, 709): it is that card. A card JSON whose name is no card at all
    (a token, a fixture) is left out with a note. Unknown packed names are errors. The test filter
    rejects other unknown names."""
    root = pathlib.Path(root)
    found, from_json = migration_cards(), set()
    files = card_files(paths)
    before = texts_at(root, mb, files)
    after = {p: card_source(root, p) for p in files}
    changed = {p for p in files if DEFINED_PATH.fullmatch(p)}
    old_defs, new_defs = definition_identities(root, changed, before, after)
    packed_names = {name: path for tree in (old_defs, new_defs) for path, identity in tree.items()
                    if definitions.DATA_PATH.fullmatch(path) for name in identity.names}
    for path in files:
        old, new = before[path], after[path]
        identities = (old_defs.get(path), new_defs.get(path))
        names = names_of(path, old, new, identities)
        if faces is not None:
            for identity in identities:
                if identity is not None:
                    faces.update(identity.faces)
        if FACTORY_PATH.fullmatch(path) and not names:
            names = borrowed_names(root, (old, new))
        if FACTORY_PATH.fullmatch(path) and not names:
            notes.append(f"{show(path)} states no card name: the cards it builds are not run")
        # A factory or a JSON file may be of a token or a fixture, which is no card of the pool.
        if JSON_PATH.fullmatch(path) or FACTORY_PATH.fullmatch(path):
            from_json.update(names)
        else:
            found.update(names)
    if changed and not (old_defs or new_defs):
        raise Problem(f"{show(min(changed))}: could not read the changed definition")
    pool = pool_names(root)
    by_face = collections.defaultdict(set)
    if pool is not None and (found | from_json) - pool:
        for full in pool:
            if " // " in full:
                for face in full.split(" // "):
                    by_face[face].add(full)
    cards = set()
    for name in found | from_json:
        if pool is None or name in pool:
            cards.add(name)
            continue
        if name in packed_names:
            raise Problem(f"{show(packed_names[name])}: '{show(name)}' is not a card of the pool")
        if name in by_face:
            cards.update(by_face[name])
        elif name in found:
            cards.add(name)
        else:
            notes.append(f"'{show(name)}' is not a card of the pool; left out")
    return sorted(cards)


def prints_card_command(root, mb, paths):
    """Whether the card run has something to do. A card file it cannot read counts: the run says why."""
    if not card_files(paths):
        return False
    try:
        return bool(changed_cards(root, mb, paths, []))
    except Problem:
        if any(DEFINED_PATH.fullmatch(p) for p in paths):
            raise
        return True


def uncovered_note(paths):
    """What a card run does not see: a change that is not one card's may break any card."""
    other = [p for p in paths if p.startswith("Majik.") and not is_card_file(p)]
    if not other:
        return None
    return (f"# NOT COVERED: {len(other)} changed file(s) under Majik.* are not one card's (first: {show(other[0])}); "
            "cards they affect that are not listed above are not run")


# ---- is the build current ------------------------------------------------------------
#
# The card run tests with --no-build. Directory.Build.targets writes <project>.build-inputs
# beside each assembly after every successful build: the assembly, then every file the
# build read. A listed file newer than that list was changed since; a file that is gone,
# or a new one a build would read, is a change too.

BUILD_OUTPUT = "bin/Debug/*/{name}.build-inputs"
# Items of a project file whose globs take in a new file without the project file changing.
GLOB_ITEMS = ("EmbeddedResource", "AdditionalFiles", "None", "Content", "DefinitionPackSource")


def project_file(path):
    """(referenced project files, globs of the files a build reads) of a project file."""
    references, globs = [], []
    for item in xml.etree.ElementTree.parse(path).getroot().iter():
        tag = item.tag.rsplit("}", 1)[-1]
        includes = [i.replace("\\", "/") for i in item.get("Include", "").split(";") if i]
        if tag == "ProjectReference":
            references.extend(path.parent / i for i in includes)
        elif tag in GLOB_ITEMS:
            copied = "CopyToOutputDirectory" in item.attrib or any(c.tag.endswith("CopyToOutputDirectory") for c in item)
            if copied or tag in ("EmbeddedResource", "AdditionalFiles", "DefinitionPackSource"):
                globs.extend(i for i in includes if "*" in i and "$(" not in i)
    return references, globs


def sources(folder):
    """The C# files the SDK compiles: all below the project but bin, obj and hidden folders."""
    for current, folders, files in os.walk(folder):
        top = current == str(folder)
        folders[:] = [f for f in folders if not f.startswith(".") and not (top and f in ("bin", "obj"))]
        for name in files:
            if name.endswith(".cs"):
                yield os.path.join(current, name)


def stale_builds(root, projects):
    """Why --no-build would run something other than the working tree: a list of reasons, empty when
    the builds of these test projects and of all they reference are current."""
    root = pathlib.Path(root).resolve()
    inside = os.path.normcase(str(root)) + os.sep
    reasons = {}  # as an ordered set

    def shown(path):
        return show(os.path.relpath(path, root).replace(os.sep, "/"))

    pending = [root / name / f"{name}.csproj" for name in projects]
    seen = set()
    while pending:
        csproj = pathlib.Path(os.path.normpath(pending.pop(0)))
        if csproj in seen:
            continue
        seen.add(csproj)
        references, globs = project_file(csproj)
        pending.extend(references)
        lists = list(csproj.parent.glob(BUILD_OUTPUT.format(name=csproj.stem)))
        if not lists:
            reasons[f"{csproj.stem} is not built"] = None
            continue
        listing = max(lists, key=lambda f: f.stat().st_mtime_ns)
        built = listing.stat().st_mtime_ns
        listed = set()
        pack = listing.with_name("Majik.DefinitionPack.dll")
        pack_reference = None
        for number, line in enumerate(listing.read_text(encoding="utf-8-sig").splitlines()):
            timestamp = None
            if line.startswith("mtime|"):
                _, timestamp, line = line.split("|", 2)
            path = os.path.normpath(line.strip())
            listed.add(os.path.normcase(path))
            if os.path.basename(path) == pack.name and pathlib.Path(path) != pack:
                pack_reference = path
            if not os.path.normcase(path).startswith(inside):
                continue  # a package or the SDK: restore and build see to those
            try:
                modified = os.stat(path).st_mtime_ns
                changed = modified > built
                if timestamp is not None:
                    # Match MSBuild's ModifiedTime metadata (local time, 100 ns precision).
                    seconds, nanos = divmod(modified, 1_000_000_000)
                    stamp = time.strftime("%Y-%m-%d %H:%M:%S", time.localtime(seconds))
                    changed = timestamp != f"{stamp}.{nanos // 100:07d}"
            except OSError:
                reasons[f"{'missing assembly' if number == 0 else 'deleted'}: {shown(path)}"] = None
                continue
            if changed:
                reasons[f"changed: {shown(path)}"] = None
        if pack_reference and pack.is_file() and os.path.isfile(pack_reference):
            # --no-dependencies can write a fresh manifest over a stale output.
            # Compare the copied bytes even when both paths predate that manifest.
            if not filecmp.cmp(pack, pack_reference, shallow=False):
                reasons[f"outdated pack copy: {shown(pack)}"] = None
        found = list(sources(csproj.parent))
        for pattern in globs:
            found.extend(glob.glob(os.path.join(glob.escape(str(csproj.parent)), pattern), recursive=True))
        for path in found:
            path = os.path.normpath(path)
            if os.path.normcase(path) not in listed and os.path.isfile(path):
                reasons[f"new: {shown(path)}"] = None
    return list(reasons)


def is_wsl(env, platform=sys.platform, release=None):
    """Whether this is Linux under Windows (WSL), where the slot wrapper does not run but the machine
    and its test limit are the same. Other Linux, as in CI, is not."""
    if not platform.startswith("linux"):
        return False
    if release is None:
        release = read_text(pathlib.Path("/proc/sys/kernel/osrelease")) if os.path.exists("/proc/sys/kernel/osrelease") else ""
    return "microsoft" in (release or "").lower() or bool(env.get("WSL_DISTRO_NAME") or env.get("WSL_INTEROP"))


def card_clauses(project, targets, scoped):
    """Class prefixes and exact methods. Mixed family classes use their existing per-card checks."""
    clauses = {}
    for _, target in collapse(targets):
        if not PROJECT_RE.fullmatch(project) or not TARGET_RE.fullmatch(target):
            raise Problem(f"refusing to run '{show(project)}' '{show(target)}'")
        name = f"{project}.{target}"
        methods = scoped.get(target, ())
        if methods:
            clauses.update((f"{name}.{method}", True) for method in methods)
        else:
            clauses[name + "."] = False
            clauses[name + "+"] = False
    return clauses


def class_bodies(source):
    """(class name, start, end) of each top-level class of a source file."""
    declarations = list(CLASS_RE.finditer(source))
    ends = [match.start() for match in declarations[1:]] + [len(source)]
    return [(match[1], match.end(), end) for match, end in zip(declarations, ends)]


def checked_families(root, projects):
    """{project: {("class", target)}}: every family class that declares a per-card check or a family sweep.
    They are read from the sources, so a new one needs no @cards row."""
    where = [f"{project}/" for project in NAMING_PROJECTS if project in projects]
    selection = collections.defaultdict(set)
    for path in grep_files(root, ["-F", "-e", CHECK_TRAIT, "-e", "ProvesFamily("], where):
        project = path.split("/", 1)[0]
        text = read_text(pathlib.Path(root) / path)
        if text is None:
            continue
        namespace, _, _, problem = parse_cs(text)
        if problem or not namespace:
            if CHECK_TRAIT in text:
                raise Problem(f"{show(path)}: it declares a per-card check, but its classes cannot be read")
            continue
        for name, start, end in class_bodies(text):
            target = relative_target(project, namespace, name)
            if (target and target.startswith("Families.") and not target.startswith(READER_LANES)
                    and (CHECK_TRAIT in text[start:end] or FAMILY_SWEEP.search(text, start, end))):
                selection[project].add(("class", target))
    return selection


def card_methods(project, target, index, notes):
    """Read the filtered-check methods declared in this class, including its partial files. [] runs the
    whole class: it declares none, or one that cannot be read."""
    methods, unread = set(), False
    for path in index.classes.get((project, target), ()):
        source = index.texts[path]
        for name, start, end in class_bodies(source):
            if name != target.rsplit(".", 1)[-1]:
                continue
            checks = list(CARD_CHECK.finditer(source, start, end))
            methods.update(check[1] for check in checks)
            unread = unread or any(
                not any(check.start() <= trait.start() < check.end() for check in checks)
                for trait in re.compile(re.escape(CHECK_TRAIT)).finditer(source, start, end))
    if unread:
        notes.append(f"{target}: a per-card check could not be read, so the whole class runs")
        return []
    return sorted(methods)


def card_command(project, clauses, settings, results):
    """The dotnet test arguments of one project's card run. Writes the filter into the run settings
    file `settings`: on a command line Python's arguments reach Git Bash, which cuts one with a space,
    "(", "*" or the like at 8,186 characters, and Windows ends at 32,767."""
    wanted = "|".join(f"FullyQualifiedName{'=' if exact else '~'}{name}" for name, exact in clauses.items())
    run = xml.etree.ElementTree.Element("RunSettings")
    configuration = xml.etree.ElementTree.SubElement(run, "RunConfiguration")
    xml.etree.ElementTree.SubElement(configuration, "TreatNoTestsAsError").text = "true"
    xml.etree.ElementTree.SubElement(configuration, "TestCaseFilter").text = wanted
    xml.etree.ElementTree.ElementTree(run).write(settings, encoding="utf-8", xml_declaration=True)
    return ["dotnet", "test", project, "--no-build", "--settings", str(settings),
            "--logger", "trx", "--results-directory", str(results)]


def built_assembly(root, project):
    """The test assembly of a current build: the first line of the newest list of its inputs."""
    lists = (pathlib.Path(root) / project).glob(BUILD_OUTPUT.format(name=project))
    newest = max(lists, key=lambda f: f.stat().st_mtime_ns)
    return newest.read_text(encoding="utf-8-sig").splitlines()[0].strip()


def test_report(results):
    """TRX result counts per method and summed durations per class. A skip still has a result."""
    cases, seconds = collections.Counter(), collections.Counter()
    for path in pathlib.Path(results).glob("**/*.trx"):
        tree = xml.etree.ElementTree.parse(path)
        methods = {
            unit.get("id"): (method.get("className").split(",")[0], method.get("name"))
            for unit in tree.findall(".//{*}UnitTest") for method in unit.findall("{*}TestMethod")
        }
        for result in tree.findall(".//{*}UnitTestResult"):
            cls, method = methods[result.get("testId")]
            cases[f"{cls}.{method}"] += 1
            hours, minutes, elapsed = map(float, result.get("duration", "0:0:0").split(":"))
            seconds[cls] += hours * 3600 + minutes * 60 + elapsed
    return cases, seconds


def list_tests(root, project, listed_file, env, runner, settings=None):
    options = [f"--Settings:{settings}"] if settings else []
    status = runner(root, ["dotnet", "vstest", built_assembly(root, project), "--ListFullyQualifiedTests",
                           f"--ListTestsTargetPath:{listed_file}", *options], env)
    listed = listed_file.read_text(encoding="utf-8-sig").splitlines() if listed_file.is_file() else []
    if status != 0 or not listed:
        raise Problem(f"{project}: could not list the {'filtered tests' if settings else 'tests of the assembly'} "
                      f"(exit {status})")
    # VSTest can emit the same fully qualified method in several discovery
    # batches. The batches differ with a filter, so only the names are stable.
    return set(listed)


def show_mismatches(expected, actual):
    groups = []
    for label, names in (("missing", expected - actual), ("unexpected", actual - expected)):
        if names:
            groups.append(f"{len(names)} {label}: {', '.join(sorted(names)[:5])}")
    return "; ".join(groups)


def card_preflight(root, project, clauses, folder, env, runner, out, limit):
    settings = folder / f"{project}.runsettings"
    results = folder / f"{project}.results"
    command = card_command(project, clauses, settings, results)
    print(f"# Discovering tests in {project}", file=out, flush=True)
    listed = list_tests(root, project, folder / f"{project}.tests", env, runner)
    prefixes = tuple(name for name, exact in clauses.items() if not exact)
    expected = {name for name in listed if clauses.get(name) or name.startswith(prefixes)}
    counts = collections.Counter()
    for name in expected:
        counts[name.rsplit(".", 1)[0]] += 1
    heaviest = ", ".join(f"{name[len(project) + 1:]} ({count})" for name, count in counts.most_common(5))
    total = sum(counts.values())
    print(f"# {project}: {total} discovered cases (limit {limit}); largest classes: {heaviest}", file=out, flush=True)
    if total > limit:
        raise Problem(f"{project}: selection exceeds the {limit}-case limit; commit and push, and GitHub runs "
                      "every card (or use --max-cases N to override)")
    if not expected:
        raise Problem(f"{project}: the requested filter matches no test")
    scoped_missing = {name for name, exact in clauses.items() if exact and name not in expected}
    if scoped_missing:
        raise Problem(f"{project}: card-check methods absent from the assembly: {', '.join(sorted(scoped_missing))}")
    actual = list_tests(root, project, folder / f"{project}.filtered", env, runner, settings)
    if actual != expected:
        raise Problem(f"{project}: discovery disagrees with the requested filter; it may be cut or ignored: "
                      + show_mismatches(expected, actual))
    return command, results, expected


def card_project_run(root, project, preflight, rows, env, runner, out, limit):
    command, results, expected = preflight
    status = runner(root, command, env)
    failed = [f"{project} (exit {status})"] if status != 0 else []
    try:
        reported, seconds = test_report(results)
    except (OSError, KeyError, ValueError, xml.etree.ElementTree.ParseError) as error:
        return failed + [f"{project}: could not read the TRX report ({type(error).__name__})"]
    ran = set(reported)
    if not ran:
        failed.append(f"{project}: no test ran: vstest rejected the filter (see 'Incorrect format for TestCaseFilter' "
                      "above), it matched nothing, or the run stopped before its first test")
        return failed
    if expected != ran:
        failed.append(f"{project}: TRX disagrees with discovery: {show_mismatches(expected, ran)}")
    total = sum(reported.values())
    print(f"# {project}: {total} results in TRX (includes deferred theory rows)", file=out)
    if total > limit:
        # The limit refuses a selection before it starts; a run that has finished is judged by its tests.
        print(f"# {project}: {total} reported cases exceed the {limit}-case budget after theory expansion", file=out)
    for row in rows:
        observed = seconds.get(f"{project}.{row.target}")
        if observed is not None and (observed > 3 * row.seconds or row.seconds > 3 * observed):
            print(f"# {row.target}: recorded {row.seconds:g} s, TRX {observed:.2f} s", file=out)
    return failed


def remote_lines(root, mb, paths, rows, projects):
    """The covering selection of a diff as tools/test-remote.sh lines, for the changes a card run does not see."""
    notes = []
    selection = selection_of(lambda p: read_text(pathlib.Path(root) / p), paths, rows, projects, notes)
    return render(selection, command=f"{REMOTE} --")


def execute(root, command, env):
    """Run one test command of the card run: through the slot wrapper on Windows. The wrapper is
    Windows only, so elsewhere the command runs as it is."""
    if not sys.platform.startswith(("linux", "darwin")):
        shell = env.get("MAJIK_BASH")
        if not shell:
            raise Problem(f"run this through {CARDS_COMMAND}", 2)
        mode = ["--full", "card-guards.sh selected checks"] if command[1] == "test" else []
        command = [shell, SLOT, *mode, "--", *command]
    return subprocess.run(command, cwd=root, env=env, stdin=subprocess.DEVNULL).returncode


def run_card_guards(root, base, out, err, env=None, runner=execute, wsl=None, limit=MAX_CARD_CASES):
    """Run the @cards rows over the cards of the diff against base. Exit status."""
    env = dict(os.environ if env is None else env)
    try:
        if env.get("GITHUB_ACTIONS", "").lower() == "true":
            raise Problem("CI runs every card: the card run is a local check", 2)
        if is_wsl(env) if wsl is None else wsl:
            raise Problem(f"this is WSL, where there is no test slot wrapper: run {CARDS_COMMAND} from Git Bash", 2)
        rows, projects = load_table(root)
        paths, mb = changed_paths(root, base)
        migration = "MAJIK_MIGRATION_CARDS" in env
        if not card_files(paths) and not migration_cards():
            if migration:
                print("# No cards changed during the migration", file=out)
                return 0
            raise Problem(f"no card file changed since {mb[:12]}: there is no card to run")
        notes = []
        faces = set()
        cards = changed_cards(root, mb, paths, notes, faces)
        for note in notes:
            print(f"card-guards: {note}", file=err)
        if not cards:
            raise Problem(f"card files changed since {mb[:12]}, but no card name was found in the change")
        if len(cards) > max(limit, MAX_CARD_CASES):
            # Before any build or discovery: a change of the whole folder is not a card run for this PC.
            raise Problem(f"{len(cards)} cards changed, which exceeds the {max(limit, MAX_CARD_CASES)}-case limit; "
                          "commit and push, and GitHub runs every card (or use --max-cases N to override)")
        card_rows = [r for r in rows if r.path == CARDS]
        if not card_rows:
            raise Problem(f"the tables have no {CARDS} row")
        selection = collections.defaultdict(set)
        for row in card_rows:
            selection[row.project].add((row.kind, row.target))
        named = naming_tests(root, sorted(set(cards) | faces), paths, projects)
        for found in (named, checked_families(root, projects)):
            for project, targets in found.items():
                selection[project].update(targets)
        index = selected_index(root, selection)
        errors = table_source_errors(card_rows, index)
        if errors:
            raise Problem("\n".join(errors))
        stale = stale_builds(root, sorted(selection))
        if stale and (migration or all(definitions.DATA_PATH.fullmatch(path) for path in paths)):
            # An ordinary incremental build updates the pack and its consumer copy.
            # The pack's reference assembly is unchanged by resource edits.
            for project in sorted(selection):
                print(f"# refreshing {project} for changed card inputs", file=out, flush=True)
                if runner(root, ["dotnet", "build", project, "--nologo", "-v", "quiet"], env):
                    raise Problem(f"{project} did not build")
            stale = stale_builds(root, sorted(selection))
        if stale:
            more = [f"... and {len(stale) - 10} more"] if len(stale) > 10 else []
            raise Problem("the test builds are out of date and the runs use --no-build: build first "
                          + "\n  ".join(["these, one after another:", *(f"{SLOT} -- dotnet build {name}" for name in sorted(selection)),
                                       "why:", *stale[:10], *more]))

        print(f"# {len(cards)} card(s) changed since {mb[:12]}:", file=out)
        for card in cards:
            print(f"#   {card}", file=out)
        with tempfile.TemporaryDirectory(prefix="majik-card-guards-") as folder:
            listing = pathlib.Path(folder) / "cards.txt"
            listing.write_text("".join(f"{card}\n" for card in cards), encoding="utf-8", newline="\n")
            seen = pathlib.Path(f"{listing}.seen")
            env[CARDS_VARIABLE] = str(listing)
            env["MAJIK_RELEASE_COHORT_CHECKS"] = "1"
            # The filter refuses a list without this mark, so a variable set by hand narrows no run.
            pathlib.Path(f"{listing}.card-guards").touch()
            prepared = {}
            for project in sorted(selection):
                unread = []
                scoped = {target: card_methods(project, target, index, unread)
                          for kind, target in sorted(selection[project] - named.get(project, set()))
                          if target.startswith("Families.")}
                for note in unread:
                    print(f"card-guards: {note}", file=err)
                clauses = card_clauses(project, selection[project], scoped)
                prepared[project] = card_preflight(root, project, clauses, pathlib.Path(folder), env, runner, out, limit)
            failed = []
            for project, preflight in prepared.items():
                project_rows = [r for r in card_rows if r.project == project]
                failed.extend(card_project_run(root, project, preflight, project_rows, env, runner, out, limit))
            report = seen.read_text(encoding="utf-8-sig").splitlines() if seen.is_file() else []
            if report[:1] != [f"listed {len(cards)}"]:
                failed.append("the card filter's report is missing: CardFilterCoverageTests did not run with the list")
            for line in report[1:]:
                print(f"# {line}", file=out)
        uncovered = uncovered_note(paths)
        if uncovered:
            print(uncovered, file=out)
            lines = remote_lines(root, mb, paths, rows, projects)
            if lines:
                print("# For those, run the covering selection (commit and push first; it runs on GitHub's runners):",
                      file=out)
                for line in lines:
                    print(line, file=out)
        if failed:
            raise Problem("failed: " + "; ".join(failed))
        print(f"# the card run passed. {LAST_LINE}", file=out)
        return 0
    except Problem as problem:
        print(f"card-guards: {problem}", file=err)
        return problem.code


def main(argv):
    if argv == ["--self-test"]:
        import importlib.util  # noqa: PLC0415 - only the self-test needs it
        path = pathlib.Path(__file__).resolve().with_name("covering-tests-selftest.py")
        spec = importlib.util.spec_from_file_location("covering_tests_selftest", path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module.self_test()
    if argv[:1] == ["--card-guards"]:
        rest, limit = argv[1:], MAX_CARD_CASES
        if "--max-cases" in rest:
            at = rest.index("--max-cases")
            if at + 1 >= len(rest) or not re.fullmatch(r"[1-9][0-9]{0,8}", rest[at + 1]):
                print("card-guards: --max-cases needs a positive case count", file=sys.stderr)
                return 2
            limit = int(rest[at + 1])
            del rest[at:at + 2]
        if len(rest) > 1 or (rest and rest[0].startswith("-")):
            print(__doc__, file=sys.stderr)
            return 2
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(errors="replace")
        return run_card_guards(ROOT, rest[0] if rest else DEFAULT_BASE, sys.stdout, sys.stderr, limit=limit)
    if argv[:1] == ["--move-rows"]:
        rest, name = argv[1:], None
        if "--name" in rest:
            at = rest.index("--name")
            if at + 1 >= len(rest):
                print(__doc__, file=sys.stderr)
                return 2
            name = rest[at + 1]
            del rest[at:at + 2]
        if len(rest) > 1 or (rest and rest[0].startswith("-")):
            print(__doc__, file=sys.stderr)
            return 2
        try:
            return move_rows(ROOT, rest[0] if rest else None, name)
        except Problem as problem:
            print(f"covering-tests: {problem}", file=sys.stderr)
            return problem.code
    if len(argv) > 1 or (argv and argv[0].startswith("--") and argv[0] != "--"):
        print(__doc__, file=sys.stderr)
        return 2
    return run(ROOT, argv[0] if argv else DEFAULT_BASE, sys.stdout, sys.stderr)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
