#!/usr/bin/env python3
"""Pick the tests that cover a diff (Majik-Gaming/majik#6171).

  covering-tests.py [<base>]   print, per test project, the `dotnet test` line for
                               the tests that cover the diff against <base>
                               (default origin/main), ready to paste; runs nothing
  covering-tests.py --move-rows [<commit>] [--name <name>]
                               move the rows a branch added to tools/covering-tests.tsv
                               into tools/covering-tests/<name>.tsv (name: the branch)
  covering-tests.py --self-test

Run it through tools/covering-tests.sh. The routing is data: rows that map changed
paths to test classes and namespaces, in tools/covering-tests.tsv (frozen: nothing is
added there) and tools/covering-tests/*.tsv (one new file for each branch, so two
branches never append at one point). This file only parses those rows,
reads the diff, and prints. A path, a base or a table cell is never put on a command
line unchecked: every name printed was matched against a strict identifier pattern
first, and the line is one `tools/test-slot.sh -- dotnet test` command in single
quotes around characters from [A-Za-z0-9_.~|].

A green selection never certifies a head: CI runs the full suite.
"""
import collections
import os
import pathlib
import re
import subprocess
import sys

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
IDENT = r"[A-Za-z_][A-Za-z0-9_]*"
TARGET_RE = re.compile(rf"^{IDENT}(?:\.{IDENT})*$")
PROJECT_RE = re.compile(r"^Majik\.[A-Za-z0-9]+(?:\.[A-Za-z0-9]+)*$")
PATH_RE = re.compile(r"^[A-Za-z0-9._@+*?/-]+$")
SECONDS_RE = re.compile(r"^[0-9]+(?:\.[0-9]+)?$")
ROWS_NAME_RE = re.compile(r"^[a-z0-9][a-z0-9._-]*\.tsv$")
MAX_LINE = 24000  # one pasted command stays under this many characters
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
        if path != ALWAYS:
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
    compiled = [(row, glob_regex(row.path)) for row in rows if row.path != ALWAYS]
    if paths:
        for row in rows:
            if row.path == ALWAYS:
                picks[row.project][(row.kind, row.target)].append(row)
    for path in sorted(set(paths)):
        hit = False
        for row, regex in compiled:
            if regex.fullmatch(path):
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


def render(selection):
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
        head = f"{SLOT} -- dotnet test {project} --no-build --filter '"
        chunk = []
        for clause in clauses:
            if chunk and len(head) + len("|".join(chunk + [clause])) + 1 > MAX_LINE:
                lines.append(head + "|".join(chunk) + "'")
                chunk = []
            chunk.append(clause)
        if chunk:
            lines.append(head + "|".join(chunk) + "'")
    return lines


def estimate(selection, rows):
    """Seconds recorded in the table for the selected classes and namespaces, and how many
    selected targets have none."""
    recorded = {}
    for row in rows:
        if row.seconds is not None:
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
    merge_base = git(root, "merge-base", base_sha, "HEAD", check=False)
    mb = merge_base.stdout.decode().strip()
    if merge_base.returncode != 0 or not mb:
        shallow = git(root, "rev-parse", "--is-shallow-repository").stdout.strip() == b"true"
        hint = "; deepen this shallow clone or name a base in its available history" if shallow else ""
        raise Problem(f"base '{show(base)}' and HEAD have no common ancestor here{hint}", 2)
    changed = git(root, "diff", "--name-only", "-z", "--no-renames", mb, "--").stdout
    new = git(root, "ls-files", "--others", "--exclude-standard", "-z").stdout
    return sorted({p.decode("utf-8", "surrogateescape") for p in (changed + b"\0" + new).split(b"\0") if p}), mb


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
        print(f"# {LAST_LINE}", file=out)
        return 0
    except Problem as problem:
        print(f"covering-tests: {problem}", file=err)
        return problem.code


def main(argv):
    if argv == ["--self-test"]:
        import importlib.util  # noqa: PLC0415 - only the self-test needs it
        path = pathlib.Path(__file__).resolve().with_name("covering-tests-selftest.py")
        spec = importlib.util.spec_from_file_location("covering_tests_selftest", path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module.self_test()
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
