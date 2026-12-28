"""Self-test of scripts/covering-tests.py (Majik-Gaming/majik#6171). Offline: no network, no build, no test run.

  python3 scripts/covering-tests.py --self-test

It checks, in order:
  1. the table: syntax, targets against the test sources, the bounds of the @always set
     (under ALWAYS_TOTAL_LIMIT seconds in all, under ALWAYS_CLASS_LIMIT each, no game in it),
     and that every scan or inventory class has a row;
  2. the parser, glob, selector and printer on small cases;
  3. the historical fixtures (scripts/covering-tests-fixtures/): the failing
     test of each red head is in the selection of that head's diff, by the row the fixture names;
  4. the whole tool against disposable git repositories: bases, dirty trees, deletions,
     moves, hostile file names, malformed tables, and that nothing is run;
  5. the row files and the frozen old table;
  6. the card run (--card-guards): the names a diff gives, and every way it must fail,
     with the test runs stubbed.
"""
import gzip
import hashlib
import importlib.util
import io
import json
import math
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree
from unittest.mock import patch

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent


def load_tool():
    spec = importlib.util.spec_from_file_location("covering_tests", HERE / "covering-tests.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


ct = load_tool()
failures = []
checks = 0


def check(ok, what):
    global checks
    checks += 1
    if not ok:
        failures.append(what)
        print(f"FAIL {what}")
    return ok


def digest(paths):
    return hashlib.sha256("\0".join(sorted(paths)).encode("utf-8", "surrogateescape")).hexdigest()


def git_ok(*args, cwd=ROOT):
    return subprocess.run(["git", "-C", str(cwd), *args], capture_output=True, stdin=subprocess.DEVNULL)


def have(sha):
    return git_ok("cat-file", "-e", f"{sha}^{{commit}}").returncode == 0


# ---- 1. the table -------------------------------------------------------------------


def table_checks(rows, projects):
    index = ct.Index.build(ROOT, projects, ct.tracked_test_files(ROOT, projects))
    errors = ct.table_source_errors(rows, index)
    check(not errors, "the table against the sources:\n  " + "\n  ".join(errors[:20]))

    always = [r for r in rows if r.path == ct.ALWAYS]
    total = sum(r.seconds for r in always)
    errors = ct.always_budget_errors(rows)
    check(not errors, "the always-run bounds:\n  " + "\n  ".join(errors))
    for r in always:
        starts = sorted({m for path in index.classes.get((r.project, r.target), []) for m in ct.GAME_START.findall(index.texts[path])})
        check(not starts, f"{r.source}:{r.line}: @always {r.target} builds a game ({', '.join(starts)}); select it by path")
    print(f"table: {len(rows)} rows; @always {len(always)} classes, {total:.1f} s recorded "
          f"(limit {ct.ALWAYS_TOTAL_LIMIT:.0f}); largest {max(r.seconds for r in always):.1f} s")

    # A scan, inventory or ceiling class with no row would never be chosen: decide it when it is added.
    named = {(r.project, r.target) for r in rows if r.kind == "class"}
    spaces = {(r.project, r.target) for r in rows if r.kind == "namespace"}
    missing = []
    for (project, target), paths in sorted(index.classes.items()):
        name = target.rsplit(".", 1)[-1]
        if project in projects and ct.SCAN_NAME.search(name) and (project, target) not in named \
                and not any(project == p and target.startswith(ns + ".") for p, ns in spaces):
            missing.append(f"{project} {target}")
    check(not missing, "scan, inventory or ceiling classes with no row in the table (add an @always row if it is "
                       "a cheap scan with no game, else a path row):\n  " + "\n  ".join(missing))
    return index


# ---- 2. the pieces ------------------------------------------------------------------

PROJECTS = {"Majik.Core.Tests", "Majik.Core.Api.Tests", "Majik.Server.Tests"}
GOOD = "\t".join(["@always", "Majik.Core.Tests", "class", "Zones.ZoneScanTests", "1.5", "source/inventory"])


def parse_cases():
    bad = {
        "five columns": ("a\tb\tc\td\te", "5 tab-separated columns"),
        "seven columns": (GOOD + "\textra", "7 tab-separated columns"),
        "spaces instead of tabs": ("@always Majik.Core.Tests class X 1 e", "1 tab-separated columns"),
        "unknown project": ("@always\tMajik.Nope.Tests\tclass\tX\t1\te", "unknown test project"),
        "project with a path": ("@always\t../Majik.Core.Tests\tclass\tX\t1\te", "unknown test project"),
        "unknown kind": ("@always\tMajik.Core.Tests\tmethod\tX\t1\te", "unknown kind"),
        "empty target": ("@always\tMajik.Core.Tests\tclass\t\t1\te", "not a dotted identifier"),
        "target with a dot at the end": ("@always\tMajik.Core.Tests\tclass\tA.\t1\te", "not a dotted identifier"),
        "target with a space": ("@always\tMajik.Core.Tests\tclass\tA B\t1\te", "not a dotted identifier"),
        "target with a quote": ("@always\tMajik.Core.Tests\tclass\tA'B\t1\te", "not a dotted identifier"),
        "target with a pipe": ("@always\tMajik.Core.Tests\tclass\tA|B\t1\te", "not a dotted identifier"),
        "target with a shell expansion": ("@always\tMajik.Core.Tests\tclass\t$(id)\t1\te", "not a dotted identifier"),
        "target with a newline escape": ("@always\tMajik.Core.Tests\tclass\tA\\nB\t1\te", "not a dotted identifier"),
        "target starting with a digit": ("@always\tMajik.Core.Tests\tclass\t1A\t1\te", "not a dotted identifier"),
        "@always namespace": ("@always\tMajik.Core.Tests\tnamespace\tZones\t1\te", "an @always row is a class"),
        "@always without seconds": ("@always\tMajik.Core.Tests\tclass\tX\t-\te", "an @always row is a class"),
        "seconds not a number": ("@always\tMajik.Core.Tests\tclass\tX\tfast\te", "not a number"),
        "negative seconds": ("@always\tMajik.Core.Tests\tclass\tX\t-1\te", "not a number"),
        "no evidence": ("@always\tMajik.Core.Tests\tclass\tX\t1\t ", "empty evidence"),
        "path starting with @": ("@ci-only\tMajik.Core.Tests\tclass\tX\t1\te", "safe repo-relative glob"),
        "absolute path": ("/etc/**\tMajik.Core.Tests\tclass\tX\t1\te", "safe repo-relative glob"),
        "parent path": ("../x/**\tMajik.Core.Tests\tclass\tX\t1\te", "safe repo-relative glob"),
        "path with a space": ("a b/**\tMajik.Core.Tests\tclass\tX\t1\te", "safe repo-relative glob"),
        "path with a backslash": ("a\\b\tMajik.Core.Tests\tclass\tX\t1\te", "safe repo-relative glob"),
        "path with a dollar": ("$HOME/**\tMajik.Core.Tests\tclass\tX\t1\te", "safe repo-relative glob"),
        "path with a backtick": ("a`id`\tMajik.Core.Tests\tclass\tX\t1\te", "safe repo-relative glob"),
        "double star inside a segment": ("a**b/x\tMajik.Core.Tests\tclass\tX\t-\te", "whole segment"),
        "touched with a target": ("a/**/*.cs\tMajik.Core.Tests\ttouched\tX\t-\te", "a touched row has"),
        "touched @always": ("@always\tMajik.Core.Tests\ttouched\t-\t-\te", "a touched row has"),
        "duplicate": (GOOD + "\n" + GOOD, "duplicate"),
        "a NUL byte": ("a\0b", "NUL"),
        "only comments": ("# nothing\n\n", "no rows"),
    }
    for what, (text, expected) in bad.items():
        rows, errors = ct.parse_table(text, PROJECTS, "t.tsv")
        check(any(expected in e for e in errors), f"parse_table rejects {what} ({errors})")
        check(all(e.startswith("t.tsv:") or e.startswith("t.tsv ") or e.startswith("t.tsv:") for e in errors), f"parse_table diagnostics name file and line for {what}")
    rows, errors = ct.parse_table("# c\n\n" + GOOD + "\r\n", PROJECTS, "t.tsv")
    check(len(rows) == 1 and not errors, f"parse_table takes comments, blank lines and CRLF ({errors})")
    rows, errors = ct.parse_table(
        "a/**\tMajik.Core.Tests\tnamespace\tZones\t-\tgood\nb/*.cs\tMajik.Core.Tests\tclass\tA.B\t2\tgood", PROJECTS, "t.tsv")
    check(len(rows) == 2 and not errors, f"parse_table takes namespace and class rows ({errors})")


def budget_cases():
    def always(n, seconds):
        return rows_of("\n".join(tsv("@always", "Majik.Core.Tests", "class", f"A.Scan{i}Tests", str(seconds), "e") for i in range(n)))
    check(not ct.always_budget_errors(always(11, 9.5)), "budget: eleven classes of 9.5 s are inside the bounds")
    check(ct.always_budget_errors(always(13, 9.5)), "budget: thirteen classes of 9.5 s (123.5 s) break the total")
    check(ct.always_budget_errors(always(1, 10.0)), "budget: a class of 10 s is selected by path, not always")
    check(not ct.always_budget_errors(always(1, 9.99)), "budget: a class of 9.99 s may be always")
    check(any("@always" in e for e in ct.always_budget_errors(always(12, 10.0))), "budget: the diagnostic names the table")


def glob_cases():
    cases = [
        ("a/**", "a/b", True), ("a/**", "a/b/c/d.cs", True), ("a/**", "a", False), ("a/**", "ab/c", False),
        ("a/*/c", "a/b/c", True), ("a/*/c", "a/b/x/c", False), ("a/**/c", "a/c", True), ("a/**/c", "a/b/x/c", True),
        ("a/*.cs", "a/x.cs", True), ("a/*.cs", "a/x/y.cs", False), ("a/?.cs", "a/x.cs", True), ("a/?.cs", "a/xy.cs", False),
        ("a/Convoke*.cs", "a/ConvokeAssignment.cs", True), ("a/Convoke*.cs", "a/convoke.cs", False),
        ("a/x.cs", "a/x.cs", True), ("a/x.cs", "a/xycs", False), ("a/x.cs", "A/x.cs", False),
        ("a/**", "a/b\nc", True), ("a/*.cs", "a/$(x).cs", True), ("a/*.cs", "a/b c.cs", True),
        ("**/*.cs", "x.cs", True), ("**/*.cs", "a/b/x.cs", True),
    ]
    for pattern, path, expected in cases:
        check(bool(ct.glob_regex(pattern).fullmatch(path)) == expected, f"glob {pattern!r} on {path!r} is {expected}")


def rows_of(text, projects=PROJECTS):
    rows, errors = ct.parse_table(text, projects, "t.tsv")
    assert not errors, errors
    return rows


def tsv(*cells):
    return "\t".join(cells)


def select_cases():
    rows = rows_of("\n".join([
        tsv("@always", "Majik.Core.Tests", "class", "Scans.AlwaysScanTests", "1", "e"),
        tsv("src/Zones/**", "Majik.Core.Tests", "class", "Zones.ZoneTests", "2", "e"),
        tsv("src/Zones/**", "Majik.Core.Api.Tests", "namespace", "Families", "-", "e"),
        tsv("src/Zones/Special.cs", "Majik.Core.Tests", "class", "Zones.SpecialTests", "2", "e"),
        tsv("Majik.Core.Tests/**/*.cs", "Majik.Core.Tests", "touched", "-", "-", "e"),
    ]))
    picks, touched, unmatched = ct.select([], rows)
    check(not picks and not touched and not unmatched, "select: an empty diff selects nothing, not even @always")
    picks, touched, unmatched = ct.select(["docs/x.md"], rows)
    check(set(picks) == {"Majik.Core.Tests"} and set(picks["Majik.Core.Tests"]) == {("class", "Scans.AlwaysScanTests")}
          and unmatched == ["docs/x.md"], "select: a docs-only diff gets the @always rows only")
    picks, touched, unmatched = ct.select(["src/Zones/Special.cs", "src/Zones/Other.cs", "src/Zones/Other.cs"], rows)
    check(set(picks["Majik.Core.Tests"]) == {("class", "Scans.AlwaysScanTests"), ("class", "Zones.ZoneTests"), ("class", "Zones.SpecialTests")}
          and ("namespace", "Families") in picks["Majik.Core.Api.Tests"], "select: path rows union, a path counted once")
    picks, touched, unmatched = ct.select(["Majik.Core.Tests/Zones/A.cs"], rows)
    check(touched == [("Majik.Core.Tests", "Majik.Core.Tests/Zones/A.cs")], "select: a changed test file is a touched request")

    check(ct.collapse({("class", "A.B.C"), ("namespace", "A.B"), ("class", "A.X"), ("namespace", "A.B"), ("class", "AB.C")})
          == [("namespace", "A.B"), ("class", "A.X"), ("class", "AB.C")], "collapse: descendants of a namespace go, a prefix collision stays")
    lines = ct.render({"Majik.Core.Tests": {("class", "Zones.B"), ("class", "Zones.A"), ("namespace", "Costs")}})
    check(lines == ['tools/test-slot.sh --full "covering-tests.sh selected covering tests" -- dotnet test Majik.Core.Tests --no-build --filter '
                    "'FullyQualifiedName~Majik.Core.Tests.Costs.|FullyQualifiedName~Majik.Core.Tests.Zones.A.|FullyQualifiedName~Majik.Core.Tests.Zones.B.'"],
          f"render: one sorted line per project with the trailing dots ({lines})")
    check(ct.render({}) == [], "render: nothing selected prints nothing")
    long = {("class", f"Ns{i % 7}.Class{i:05d}Tests") for i in range(3000)}
    lines = ct.render({"Majik.Core.Tests": long})
    check(len(lines) > 1 and all(len(line) <= ct.MAX_LINE + 200 for line in lines), f"render: splits a long selection ({len(lines)} lines)")
    got = sorted(c for line in lines for c in re.findall(r"~Majik\.Core\.Tests\.([\w.]+)\.", line))
    check(got == sorted(t for _, t in long) and len(set(got)) == len(got), "render: the pieces are disjoint and complete")
    for bad in ("A B", "A'B", "A;B", "$(x)", "A\nB", "A.", ""):
        try:
            ct.render({"Majik.Core.Tests": {("class", bad)}})
            check(False, f"render refuses target {bad!r}")
        except ct.Problem:
            check(True, "")
    try:
        ct.render({"Majik.Core.Tests; id": {("class", "A")}})
        check(False, "render refuses a hostile project")
    except ct.Problem:
        check(True, "")
    hostile = ["src/Zones/new\nline.cs", "src/Zones/tab\tname.cs", "src/Zones/*.cs", "src/Zones/$(id) `id`;'x'.cs",
               "Majik.Core/Odd\nDir/\x1b[31m.cs", "src/Zones/\u202e.cs", "src/Zones/\udcff.cs"]
    notes = []
    chosen = ct.selection_of(lambda p: None, hostile, rows, {"Majik.Core.Tests"}, notes)
    printed = ct.render(chosen)
    check(printed and all(SAFE_LINE.match(line) for line in printed), f"hostile names (newline, tab, quotes, escapes) select only by the glob ({printed[:1]})")
    check(notes and "\\x0a" in "".join(notes) and all(c in "\n" or " " <= c < "\x7f" for c in "\n".join(notes)), f"hostile names are escaped in the notes ({notes})")
    check(ct.show("a\nb\x1b[31m‮") == "a\\x0ab\\x1b[31m\\x202e", "show: control and format characters are escaped")

    ns, classes, tests, problem = ct.parse_cs("using X;\nnamespace Majik.Core.Tests.Zones;\n\npublic class A\n{\n    [Fact]\n    public void T() {}\n    private class Nested {}\n}\n\ninternal sealed partial class B {}\n")
    check((ns, classes, tests, problem) == ("Majik.Core.Tests.Zones", ["A", "B"], True, None), f"parse_cs: file-scoped namespace, top-level classes only ({ns}, {classes})")
    check(ct.parse_cs("namespace A.B\n{\n    public class C {}\n}\n")[3] is not None, "parse_cs: a block-scoped namespace is a problem, not a guess")
    check(ct.parse_cs("public class G {}\n")[:2] == ("", ["G"]), "parse_cs: the global namespace is empty")
    check(ct.relative_target("Majik.Core.Tests", "Majik.Core.Tests", "X") == "X"
          and ct.relative_target("Majik.Core.Tests", "Majik.Core.Tests.A.B", "X") == "A.B.X"
          and ct.relative_target("Majik.Core.Tests", "Majik.Core.TestsX", "X") is None
          and ct.relative_target("Majik.Core.Tests", "Other", "X") is None, "relative_target: below the root namespace only")


# ---- 3. the historical fixtures ------------------------------------------------------


def fixture_selection(fx, rows, objects):
    """(picks, selection) of a fixture's diff: its path rows and the classes of its changed test files.
    With the commits in this clone the test files are read from the head and compared with what the
    fixture stored; without them the stored classes are used (and said so by the caller)."""
    picks, touched, _ = ct.select(fx["paths"], rows)
    selection = {p: set(t) for p, t in picks.items()}
    stored = {(t["project"], t["class"]) for t in fx.get("touched", [])}
    found = stored
    if objects:
        def reader(rel):
            shown = git_ok("show", f"{fx['head']}:{rel}")
            return shown.stdout.decode("utf-8-sig", "replace") if shown.returncode == 0 else None

        found = {(p, t) for p, ts in ct.touched_classes(reader, touched, []).items() for _, t in ts}
        check(found == stored, f"fixture {fx['name']}: the test files it changed declare the stored classes")
    for project, target in found:
        selection.setdefault(project, set()).add(("class", target))
    return picks, selection


def replay(fx, rows, objects):
    """Problems with one fixture against a table: [] when every expectation holds."""
    problems = []
    picks, selection = fixture_selection(fx, rows, objects)
    filters = {}
    for command in ct.render(selection):
        prefix, expression, _ = command.split("'")
        project = prefix.split(" -- dotnet test ", 1)[1].split()[0]
        filters.setdefault(project, []).extend(expression.split("|"))
    for want in fx["expect"]:
        key = ("class", want["class"])
        via = "none"
        if key in selection.get(want["project"], set()):
            rows_for = picks.get(want["project"], {}).get(key)
            via = "touched" if not rows_for else "always" if any(r.path == ct.ALWAYS for r in rows_for) else "path"
        if via != want["via"]:
            problems.append(f"{fx['name']}: {want['project']} {want['class']} is selected by '{via}', the fixture says '{want['via']}'")
        for method in want.get("methods") or [""]:
            name = f"{want['project']}.{want['class']}.{method}"
            selected = any(f"FullyQualifiedName~{name}".startswith(clause)
                           for clause in filters.get(want["project"], []))
            if selected != (want["via"] != "none"):
                problems.append(f"{fx['name']}: the printed filter gives the wrong selection for {name}")
    return problems, selection


def read_fixture_file(path):
    def unique_members(pairs):
        members = {}
        for key, value in pairs:
            if key in members:
                raise ValueError(f"duplicate JSON member: {key}")
            members[key] = value
        return members

    def finite_number(token):
        value = float(token)
        if not math.isfinite(value):
            raise ValueError(f"nonfinite JSON number: {token}")
        return value

    try:
        return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique_members,
                          parse_constant=finite_number, parse_float=finite_number)
    except (OSError, ValueError) as error:
        raise ValueError(f"{path.name}: {error}") from error


def load_fixtures(folder):
    history = read_fixture_file(folder / "fixtures.json")
    if not isinstance(history, dict) or not isinstance(history.get("fixtures"), list):
        raise ValueError("fixtures.json must contain a fixtures array")
    fixtures = list(history["fixtures"])
    for path in sorted(folder.iterdir(), key=lambda entry: entry.name):
        if path.name == "fixtures.json" or path.suffix.lower() != ".json":
            continue
        fixture = read_fixture_file(path)
        if not isinstance(fixture, dict) or path.name != f"{fixture.get('name')}.json":
            raise ValueError(f"{path.name}: standalone fixture name must match its filename")
        fixtures.append(fixture)
    names = set()
    for fixture in fixtures:
        name = fixture.get("name") if isinstance(fixture, dict) else None
        if not isinstance(name, str) or not name:
            raise ValueError("fixture must have a name")
        if name.casefold() in names:
            raise ValueError(f"duplicate fixture name: {name}")
        names.add(name.casefold())
    return fixtures


def fixture_file_cases():
    paths = ["src/Mechanisms/First.cs"]
    expected = [{"project": "Majik.Core.Tests", "class": "Mechanisms.FirstTests", "via": "path", "methods": ["WasMissed"]}]
    first = {"name": "first", "synthetic": True, "paths": paths, "digest": digest(paths), "expect": expected}
    rows = rows_of(tsv("src/Mechanisms/**", "Majik.Core.Tests", "class", "Mechanisms.FirstTests", "1", "e"))
    with tempfile.TemporaryDirectory() as directory:
        root = pathlib.Path(directory)
        history = root / "fixtures.json"
        history.write_text(json.dumps({"fixtures": [{"name": "history"}]}), encoding="utf-8")
        (root / "second.json").write_text(json.dumps({**first, "name": "second"}), encoding="utf-8")
        (root / "first.json").write_text(json.dumps(first), encoding="utf-8")
        (root / "Third.json").write_text(json.dumps({**first, "name": "Third"}), encoding="utf-8")
        fixtures = load_fixtures(root)
        check([fx["name"] for fx in fixtures] == ["history", "Third", "first", "second"],
              "fixture files replay in stable order without changing history")
        check(not replay(fixtures[1], rows, False)[0] and replay(fixtures[1], [], False)[0],
              "a standalone fixture detects a missing selection row")
        for name, source, message in (
            ("history.json", '{"name":"history"}', "duplicate fixture name"),
            ("incorrect.json", '{"name":"different"}', "name must match its filename"),
            ("malformed.json", "{", "malformed.json:"),
            ("duplicated.json", '{"name":"duplicated","expect":[1],"expect":[]}', "duplicate JSON member"),
            ("nonfinite.json", '{"name":"nonfinite","budget":Infinity}', "nonfinite JSON number"),
            ("overflow.json", '{"name":"overflow","budget":1e999}', "nonfinite JSON number"),
        ):
            file = root / name
            file.write_text(source, encoding="utf-8")
            try:
                load_fixtures(root)
                check(False, f"fixture loader rejects {name}")
            except ValueError as error:
                check(message in str(error), f"fixture loader rejects {name}: {error}")
            finally:
                file.unlink()


def fixture_time(fixture, selection, rows):
    """Budget an extra mapped class at one second until it has a measurement."""
    expected = {(item["project"], item["class"])
                for item in fixture["expect"] + fixture.get("touched", [])}
    measured = {(r.project, r.kind, r.target) for r in rows if r.seconds is not None and r.path != ct.CARDS}
    selected = {(project, kind, target) for project, targets in selection.items()
                for kind, target in ct.collapse(targets)}
    provisional = {(r.project, r.kind, r.target): 1.0 for r in rows
                   if r.kind == "class" and r.path not in {ct.ALWAYS, ct.CARDS}
                   and (r.project, r.target) not in expected
                   and (r.project, r.kind, r.target) in selected - measured}
    seconds, unknown = ct.estimate(selection, rows, provisional)
    return seconds, unknown, sorted(provisional)


def fixture_time_cases():
    project = "Majik.Core.Tests"
    row = rows_of(tsv("Majik.Core/Costs/**", project, "class", "Costs.NewTests", "-", "new class"))
    selection = {project: [("class", "Costs.NewTests")]}
    fixture = {"expect": [], "touched": []}
    check(fixture_time(fixture, selection, row) == (1, 0, [(project, "class", "Costs.NewTests")]),
          "a newly selected class gets a provisional second in a historical budget")
    fixture["touched"].append({"project": project, "class": "Costs.NewTests"})
    check(fixture_time(fixture, selection, row) == (0, 1, []),
          "a class that belonged to the historical fixture still needs recorded seconds")


def fixture_checks(rows):
    try:
        fixtures = load_fixtures(ROOT / ct.FIXTURES)
    except (OSError, ValueError) as error:
        check(False, str(error))
        return
    summary = {"always": 0, "path": 0, "none": 0}
    methods_total = 0
    missing_objects = 0
    for fx in fixtures:
        check(digest(fx["paths"]) == fx["digest"], f"fixture {fx['name']}: the stored paths match their digest")
        if not fx.get("budget") and not fx.get("synthetic"):
            run = fx.get("run")
            check(isinstance(run, int) and run > 0 and fx["expect"] and all(want.get("methods") for want in fx["expect"]),
                  f"fixture {fx['name']}: record the CI run and its failing methods")
        objects = not fx.get("synthetic") and have(fx["base"]) and have(fx["head"])
        if objects:
            raw = git_ok("diff", "--no-renames", "--name-only", "-z", fx["base"], fx["head"], "--").stdout
            actual = [p.decode("utf-8", "surrogateescape") for p in raw.split(b"\0") if p]
            check(digest(actual) == fx["digest"], f"fixture {fx['name']}: the diff in this clone is the stored one (regenerate: see {ct.FIXTURES}/README.md)")
        elif not fx.get("synthetic"):
            missing_objects += 1
        problems, selection = replay(fx, rows, objects)
        check(not problems, "\n  ".join(problems) or "fixture")
        if fx.get("logged"):
            for want in fx["expect"]:
                count = len(want["methods"])
                methods_total += count
                summary[want["via"]] += count
        if fx.get("budget"):
            seconds, unknown, provisional = fixture_time(fx, selection, rows)
            check(unknown == 0, f"fixture {fx['name']}: {unknown} targets lack recorded or provisional seconds")
            check(seconds < fx["budget"], f"fixture {fx['name']}: the selection costs {seconds:.1f} s; the bound is under {fx['budget']} s")
            names = ", ".join(f"{project}.{target}" for project, _, target in provisional)
            note = f"; includes 1 provisional s each for {names}" if provisional else ""
            print(f"fixture {fx['name']}: {seconds:.1f} s (bound {fx['budget']} s{note})")
        for kind, want_found in (("absent", 1), ("present", 0)):
            for item in fx.get(kind, []):
                if not have(item["at"]):
                    print(f"note: {item['at'][:9]} is not in this clone; {item['class']} {kind} there is taken from the fixture")
                    continue
                found = git_ok("grep", "-q", "-e", f"class {item['class']}\\b", item["at"], "--", item["project"])
                check(found.returncode == want_found, f"fixture {fx['name']}: {item['class']} is {kind} at {item['at'][:9]}")
        # A negative control: with the path rows of one expected class removed, the replay must fail.
        for want in fx["expect"]:
            if want["via"] == "path":
                trimmed = [r for r in rows if not (r.project == want["project"] and r.kind == "class" and r.target == want["class"] and r.path != ct.ALWAYS)]
                again, _ = replay(fx, trimmed, objects)
                check(again, f"negative control: without its path rows, {want['class']} is missed in {fx['name']}")
                break
    if missing_objects:
        print(f"note: {missing_objects} fixture(s) replayed from their stored path lists: their commits are not in this clone")
    print(f"fixtures: {len(fixtures)}; the logged failing methods ({methods_total}): {summary['always']} caught by @always, "
          f"{summary['path']} by a path row, {summary['none']} by no row")


# ---- 4. disposable repositories ------------------------------------------------------

MINI_TABLE = "\n".join([
    "# test table",
    tsv("@always", "Majik.Core.Tests", "class", "Zones.ZoneScanTests", "1", "source/inventory"),
    tsv("Majik.Core/Zones/**", "Majik.Core.Tests", "class", "Zones.ZoneTests", "2", "#1 zones"),
    tsv("Majik.Core/Zones/**", "Majik.Core.Api.Tests", "namespace", "Families", "-", "#1 zones"),
    tsv("Majik.Core/Zones/**", "Majik.Core.Api.Tests", "class", "Families.OneFamilyTests", "-", "#1 zones"),
    tsv("Majik.Core/Costs/Pay.cs", "Majik.Core.Tests", "class", "Costs.PayTests", "3", "#2 pay"),
    tsv("Majik.Core.Tests/**/*.cs", "Majik.Core.Tests", "touched", "-", "-", "a changed test runs"),
    tsv("Majik.Core.Api.Tests/**/*.cs", "Majik.Core.Api.Tests", "touched", "-", "-", "a changed test runs"),
    "",
])
SAFE_LINE = re.compile(r"""^tools/test-slot\.sh --full "covering-tests\.sh selected covering tests" -- dotnet test Majik(?:\.[A-Za-z0-9]+)+ --no-build --filter '[A-Za-z0-9_.~|]+'$""")


def write(root, rel, text="", binary=False):
    path = root / rel
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(text if binary else text.encode("utf-8"))
    return path


def csfile(namespace, *classes, tests=True):
    body = "".join(f"public class {c}\n{{\n{'    [Fact]' + chr(10) if tests else ''}    public void T() {{ }}\n}}\n\n" for c in classes)
    return f"using Xunit;\nnamespace {namespace};\n\n{body}"


class Repo:
    def __init__(self, tmp):
        self.root = pathlib.Path(tmp)
        self.env = {**os.environ, "GIT_AUTHOR_NAME": "t", "GIT_AUTHOR_EMAIL": "t@example.invalid", "GIT_COMMITTER_NAME": "t",
                    "GIT_COMMITTER_EMAIL": "t@example.invalid", "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_SYSTEM": os.devnull}

    def git(self, *args, check=True):
        process = subprocess.run(["git", "-C", str(self.root), *args], capture_output=True, env=self.env, stdin=subprocess.DEVNULL)
        if check and process.returncode:
            raise RuntimeError(f"git {args}: {process.stderr.decode()}")
        return process.stdout.decode()

    def commit(self, message="c"):
        self.git("add", "-A")
        self.git("commit", "-q", "--allow-empty", "-m", message)
        return self.git("rev-parse", "HEAD").strip()

    def run(self, *argv, table=None):
        out, err = io.StringIO(), io.StringIO()
        status = ct.run(self.root, argv[0] if argv else ct.DEFAULT_BASE, out, err)
        return status, out.getvalue(), err.getvalue()


def make_repo(tmp):
    repo = Repo(tmp)
    repo.git("init", "-q", "-b", "main")
    write(repo.root, ".gitignore", "ignored/\n*.log\n")
    write(repo.root, ct.TABLE, MINI_TABLE)
    for project in ("Majik.Core.Tests", "Majik.Core.Api.Tests", "Majik.Server.Tests"):
        write(repo.root, f"{project}/{project}.csproj", "<Project/>")
    write(repo.root, "Majik.Core.Tests/Zones/ZoneScanTests.cs", csfile("Majik.Core.Tests.Zones", "ZoneScanTests"))
    write(repo.root, "Majik.Core.Tests/Zones/ZoneTests.cs", csfile("Majik.Core.Tests.Zones", "ZoneTests"))
    write(repo.root, "Majik.Core.Tests/Costs/PayTests.cs", csfile("Majik.Core.Tests.Costs", "PayTests"))
    write(repo.root, "Majik.Core.Api.Tests/Families/OneFamilyTests.cs", csfile("Majik.Core.Api.Tests.Families", "OneFamilyTests"))
    write(repo.root, "Majik.Core/Zones/Zone.cs", "class Z {}\n")
    write(repo.root, "Majik.Core/Costs/Pay.cs", "class P {}\n")
    write(repo.root, "Majik.Core/Other/Thing.cs", "class T {}\n")
    write(repo.root, "docs/a.md", "x\n")
    repo.commit("base")
    repo.git("update-ref", "refs/remotes/origin/main", "HEAD")
    return repo


def lines_of(text):
    return [line for line in text.splitlines() if line and not line.startswith("#")]


def repo_checks(real_rows):
    with tempfile.TemporaryDirectory(prefix="covering-tests-") as tmp:
        repo = make_repo(tmp)
        root = repo.root

        status, out, err = repo.run()
        check((status, out, err) == (0, "", ""), f"a clean tree prints nothing ({status}, {out!r}, {err!r})")

        repo.git("checkout", "-q", "-b", "work")
        status, out, err = repo.run()
        check((status, out, err) == (0, "", ""), "a branch with no change prints nothing")

        # Tooling only: the always rows, and the closing line.
        write(root, "tools/x.sh", "echo\n")
        write(root, ".github/workflows/b.yml", "name: example\n")
        status, out, err = repo.run()
        check(status == 0 and lines_of(out) == [
            'tools/test-slot.sh --full "covering-tests.sh selected covering tests" -- dotnet test Majik.Core.Tests --no-build --filter '
            "'FullyQualifiedName~Majik.Core.Tests.Zones.ZoneScanTests.'"],
            f"a tooling diff selects the always rows ({out!r})")
        check(out.rstrip("\n").endswith(ct.LAST_LINE), "the output ends with the line saying a green selection certifies nothing")
        check(out.splitlines()[0].startswith("# 2 changed file(s) since "), f"the header counts the changed files ({out.splitlines()[0]!r})")
        repo.commit("tooling")

        # A path row, committed.
        write(root, "Majik.Core/Zones/Zone.cs", "class Z2 {}\n")
        status, out, err = repo.run()
        got = lines_of(out)
        check(status == 0 and len(got) == 2 and "Majik.Core.Api.Tests --no-build --filter 'FullyQualifiedName~Majik.Core.Api.Tests.Families.'" in got[0]
              and "Zones.ZoneScanTests.|FullyQualifiedName~Majik.Core.Tests.Zones.ZoneTests." in got[1], f"a path row adds its classes and namespaces, collapsed ({got})")
        first = out
        status, again, _ = repo.run()
        check(again == first, "the output is deterministic")
        # Dirty states: unstaged, staged, untracked, ignored.
        repo.commit("zone")
        write(root, "Majik.Core/Costs/Pay.cs", "class P2 {}\n")
        status, out, err = repo.run()
        check("Costs.PayTests." in out and "Zones.ZoneTests." in out, f"an unstaged edit and the committed one both count ({out!r})")
        repo.git("add", "Majik.Core/Costs/Pay.cs")
        status, out2, _ = repo.run()
        check(out2 == out, "staged and unstaged are the same")
        write(root, "ignored/new.cs", "x\n")
        write(root, "noise.log", "x\n")
        status, out3, _ = repo.run()
        check(out3 == out2, "ignored files change nothing")
        write(root, "Majik.Core/Costs/New.cs", "class N {}\n")
        status, out4, _ = repo.run()
        check(out4.splitlines()[0] != out3.splitlines()[0], "an untracked file that git does not ignore counts")
        repo.commit("pay")

        # Explicit bases.
        first_sha = repo.git("rev-parse", "origin/main").strip()
        status, out, err = repo.run(first_sha)
        check(status == 0 and "Costs.PayTests." in out, "an explicit base by sha")
        status, out, err = repo.run("origin/main")
        check(status == 0 and "Costs.PayTests." in out, "an explicit base by name")
        status, out, err = repo.run("HEAD")
        check((status, out, err) == (0, "", ""), "base HEAD on a clean tree prints nothing")
        repo.git("tag", "-m", "annotated", "v1", first_sha)
        status, out, err = repo.run("v1")
        check(status == 0 and "Costs.PayTests." in out, "an annotated tag as the base")
        for bad in ("nope", "-x", "--help", "origin/main; touch pwned", "$(touch pwned)", "HEAD\nHEAD", "", "refs/heads/../x"):
            status, out, err = repo.run(bad)
            check(status == 2 and out == "" and "not a commit" in err, f"a bad base {bad!r} is refused on stderr only ({status}, {err!r})")
        check(not (root / "pwned").exists(), "a base is never evaluated")

        # Upstream-only edits are not in the diff.
        repo.git("checkout", "-q", "main")
        write(root, "Majik.Core/Other/Upstream.cs", "class U {}\n")
        write(root, "Majik.Core/Zones/Upstream.cs", "class UZ {}\n")
        repo.commit("upstream")
        repo.git("update-ref", "refs/remotes/origin/main", "HEAD")
        repo.git("checkout", "-q", "work")
        status, out, err = repo.run()
        check(status == 0 and "Zones.ZoneTests." in out and "upstream" not in err.lower(), "upstream-only edits are measured from the merge base, so the diff is the branch's own")
        repo.git("merge", "-q", "--no-edit", "origin/main")
        status, out, err = repo.run()
        check(status == 0 and "Costs.PayTests." in out, "after a merge of main the diff is still the branch's own")

        # No common ancestor.
        repo.git("checkout", "-q", "--orphan", "orphan")
        repo.git("rm", "-rq", "--cached", ".")
        write(root, "o.txt", "o\n")
        orphan = repo.commit("orphan")
        status, out, err = repo.run()
        check(status == 2 and out == "" and "no common ancestor" in err, f"no merge base is an error ({status}, {err!r})")
        repo.git("checkout", "-q", "-f", "work")

        with tempfile.TemporaryDirectory(prefix="covering-tests-shallow-") as shallow:
            clone = Repo(shallow)
            clone.git("clone", "-q", "--depth=1", "--no-single-branch", "--branch", "work", root.as_uri(), ".")
            check(clone.git("rev-parse", "--is-shallow-repository").strip() == "true", "the clone is shallow")
            status, out, err = clone.run()
            check(status == 2 and out == "" and "deepen this shallow clone" in err,
                  f"a missing shallow merge base is diagnosed ({status}, {err!r})")
            write(clone.root, "tools/new.sh", "# change\n")
            status, out, err = clone.run("HEAD")
            check(status == 0 and "ZoneScanTests." in out, "a shallow clone can use an available base")

        # Deletions and moves count on both sides.
        repo.git("rm", "-q", "Majik.Core/Zones/Zone.cs")
        status, out, err = repo.run()
        check(status == 0 and "Zones.ZoneTests." in out, "a deleted file still selects what its path selects")
        repo.git("reset", "-q", "--hard")
        repo.git("mv", "Majik.Core/Costs/Pay.cs", "Majik.Core/Other/Pay.cs")
        status, out, err = repo.run()
        check(status == 0 and "Costs.PayTests." in out, "a move counts its old path too")
        repo.git("reset", "-q", "--hard")

        # Changed and deleted test files.
        write(root, "Majik.Core.Tests/Costs/PayTests.cs", csfile("Majik.Core.Tests.Costs", "PayTests", "OtherPayTests"))
        status, out, err = repo.run()
        check("Costs.OtherPayTests." in out and "Costs.PayTests." in out, f"a changed test file selects every class in it ({out!r})")
        write(root, "Majik.Core.Tests/Costs/Helper.cs", csfile("Majik.Core.Tests.Costs", "HelperThing", tests=False))
        status, out, err = repo.run()
        check("HelperThing" not in out and "a helper" in err, f"a changed helper names no test class and says so on stderr ({err!r})")
        write(root, "Majik.Core.Tests/Costs/Global.cs", "using Xunit;\npublic class GlobalTests { [Fact] public void T() {} }\n")
        status, out, err = repo.run()
        check("GlobalTests" not in out and "global namespace" in err, "a class in the global namespace is named on stderr, not guessed")
        write(root, "Majik.Core.Tests/Costs/Block.cs", "namespace Majik.Core.Tests.Costs\n{\n    public class BlockTests { }\n}\n")
        status, out, err = repo.run()
        check("BlockTests" not in out and "block-scoped" in err, "a block-scoped namespace is named on stderr, not guessed")
        write(root, "Majik.Core.Tests/Costs/Outside.cs", csfile("Elsewhere.Costs", "OutsideTests"))
        status, out, err = repo.run()
        check("OutsideTests" not in out and "outside Majik.Core.Tests" in err, "a namespace outside the project's is named on stderr")
        new_project = "Majik.Example.Tests"
        write(root, f"{new_project}/{new_project}.csproj", "<Project/>")
        write(root, f"{new_project}/ExampleTests.cs", csfile(new_project, "ExampleTests"))
        status, out, err = repo.run()
        check(status == 0 and f"{new_project}: changed test project files without a row" in err,
              f"a new, unmapped test project is reported ({status}, {err!r})")
        repo.git("clean", "-fdq")
        repo.git("reset", "-q", "--hard")
        write(root, "Majik.Core.Tests/Misc/GoneTests.cs", csfile("Majik.Core.Tests.Misc", "GoneTests"))
        repo.commit("a test with no row")
        os.remove(root / "Majik.Core.Tests/Costs/PayTests.cs")
        status, out, err = repo.run()
        check(status == 1 and out == "" and "stale target" in err and "Costs.PayTests" in err,
              f"a row for a deleted test class is stale: the tool says which row to remove ({status}, {err!r})")
        repo.git("checkout", "-q", "--", "Majik.Core.Tests/Costs/PayTests.cs")
        os.remove(root / "Majik.Core.Tests/Misc/GoneTests.cs")
        status, out, err = repo.run()
        check(status == 0 and "GoneTests" not in out, f"a deleted test file with no row is not an error and runs nothing ({status}, {err!r})")
        repo.git("checkout", "-q", "--", ".")

        # Hostile file names: nothing evaluated, nothing unsafe printed.
        repo.git("reset", "-q", "--hard")
        hostile = ["$(touch pwned).cs", "a b.cs", "x';touch pwned;'.cs", "`touch pwned`.cs", "a&b|c>d.cs", "-rf.cs", "--help.cs",
                   "tab\tname.cs", "new\nline.cs", "é.cs", "*.cs", "%s%n.cs"]
        made = []
        for name in hostile:
            try:
                write(root, f"Majik.Core/Zones/{name}", "x\n")
                write(root, f"Majik.Core/Weird dir/{name}", "x\n")
                write(root, f"Majik.Core.Tests/Zones/{name}", csfile("Majik.Core.Tests.Zones", "Hostile" + str(len(made))))
                made.append(name)
            except (OSError, ValueError):
                print(f"note: this file system cannot hold the file name {name!r}; skipped here, CI runs it on Linux")
        status, out, err = repo.run()
        printed = lines_of(out)
        check(status == 0 and printed and all(SAFE_LINE.match(line) for line in printed), f"every printed line is safe to paste ({printed[:3]})")
        check(not (root / "pwned").exists() and not list(root.glob("pwned*")), "no file name was evaluated")
        check(all(c in "\n\r\t" or " " <= c < "\x7f" for c in out + err), "nothing unprintable reaches the terminal")
        check("Majik.Core.Tests.Zones.Hostile0." in out, "a hostile name's own classes are selected by name from its content")
        check("Zones.ZoneTests." in out, "a hostile name under a ** row still selects the row's classes")
        repo.git("clean", "-fdq")

        # Unmatched production paths are reported, once per directory.
        write(root, "Majik.Core/Brand/New/One.cs", "x\n")
        write(root, "Majik.Core/Brand/New/Two.cs", "x\n")
        status, out, err = repo.run()
        check(err.count("Majik.Core/Brand/New/") == 1 and "no row covers 2 changed file(s)" in err, f"unmatched files are grouped ({err!r})")
        repo.git("clean", "-fdq")

        # The tool refuses a bad table, on stderr only.
        good_table = (root / ct.TABLE).read_text(encoding="utf-8")
        write(root, "Majik.Core/Zones/Zone.cs", "class Z3 {}\n")
        for what, text, expected in (
                ("a malformed row", good_table + "a\tb\n", "columns"),
                ("a stale class", good_table + tsv("Majik.Core/Zones/**", "Majik.Core.Tests", "class", "Zones.NoSuchTests", "1", "e") + "\n", "stale target"),
                ("a stale namespace", good_table + tsv("Majik.Core/Zones/**", "Majik.Core.Tests", "namespace", "NoSuchSpace", "-", "e") + "\n", "stale target"),
                ("a missing table", None, "is missing"),
                ("an empty table", "# nothing\n", "no rows")):
            if text is None:
                (root / ct.TABLE).unlink()
            else:
                write(root, ct.TABLE, text)
            status, out, err = repo.run()
            check(status in (1, 2) and out == "" and expected in err, f"{what} is refused on stderr only ({status}, {err!r})")
            write(root, ct.TABLE, good_table)
        # A stale row in a row no path selected is not a runtime error (the self-test finds it).
        write(root, ct.TABLE, good_table + tsv("Majik.Core/Never/**", "Majik.Core.Tests", "class", "Never.NoSuchTests", "1", "e") + "\n")
        status, out, err = repo.run()
        check(status == 0 and "NoSuchTests" not in out, "a stale row nothing selected does not stop a run")
        write(root, ct.TABLE, good_table)
        # A class declared in the global namespace cannot be a row.
        write(root, "Majik.Core.Tests/Globals.cs", "using Xunit;\npublic class GlobalScan { [Fact] public void T() {} }\n")
        write(root, ct.TABLE, good_table + tsv("Majik.Core/Zones/**", "Majik.Core.Tests", "class", "GlobalScan", "1", "e") + "\n")
        status, out, err = repo.run()
        check(status == 1 and "global namespace" in err, f"a row naming a global-namespace class says so ({err!r})")
        repo.git("checkout", "-q", "--", ".")
        repo.git("clean", "-fdq")

        # Chunking through the whole tool: a table with many rows prints several disjoint lines.
        many = "".join(tsv("Majik.Core/Zones/**", "Majik.Core.Tests", "class", f"Big.Class{i:05d}Tests", "-", "e") + "\n" for i in range(2600))
        write(root, ct.TABLE, good_table + many)
        # (the classes must exist for the stale check: write them in a few files)
        for chunk in range(0, 2600, 200):
            write(root, f"Majik.Core.Tests/Big/Big{chunk}.cs", csfile("Majik.Core.Tests.Big", *[f"Class{i:05d}Tests" for i in range(chunk, min(chunk + 200, 2600))]))
        write(root, "Majik.Core/Zones/Zone.cs", "class Z4 {}\n")
        status, out, err = repo.run()
        printed = [line for line in lines_of(out) if "Majik.Core.Tests " in line]
        check(status == 0 and len(printed) >= 2 and all(len(line) <= ct.MAX_LINE + 200 and SAFE_LINE.match(line) for line in printed),
              f"a long selection is split into pasteable lines ({len(printed)} lines, longest {max(map(len, printed), default=0)})")
        repo.git("checkout", "-q", "--", ".")
        repo.git("clean", "-fdq")

        # The launcher, as an agent runs it: nothing is run, from any directory, and it names bad usage.
        launcher_checks(repo)


def launcher_checks(repo):
    root = repo.root
    for script in ("covering-tests.py", "card_definitions.py"):
        shutil.copy(HERE / script, write(root, f"scripts/{script}"))
    shutil.copy(HERE / "covering-tests-selftest.py", write(root, "scripts/covering-tests-selftest.py"))
    shutil.copy(ROOT / "tools" / "covering-tests.sh", write(root, "tools/covering-tests.sh"))
    calls = root.parent / (root.name + "-calls.txt")
    for fake in ("bin/dotnet", "tools/test-slot.sh"):
        write(root, fake, f"#!/bin/sh\nprintf '%s\\n' \"$0\" \"$@\" >> '{calls.as_posix()}'\n")
        os.chmod(root / fake, 0o755)
    bash = shutil.which("bash")
    if not bash:
        print("note: no bash on PATH; the launcher is not exercised here")
        return
    repo.git("add", "-A")
    repo.git("commit", "-q", "-m", "tooling")
    write(root, "Majik.Core/Zones/Zone.cs", "class Z5 {}\n")
    env = {**repo.env, "PATH": str(root / "bin") + os.pathsep + os.environ["PATH"]}

    def launch(*args, cwd=None):
        return subprocess.run([bash, str(root / "tools" / "covering-tests.sh"), *args], capture_output=True, text=True,
                              env=env, cwd=str(cwd or root), stdin=subprocess.DEVNULL, errors="replace")

    done = launch()
    check(done.returncode == 0 and "Zones.ZoneTests." in done.stdout and done.stdout.rstrip().endswith(ct.LAST_LINE), f"the launcher prints the lines ({done.returncode}, {done.stderr!r})")
    elsewhere = launch(cwd=root / "docs")
    check(elsewhere.stdout == done.stdout, "the launcher gives the same answer from another directory")
    check(not calls.exists(), "the launcher ran no dotnet and no test wrapper")
    for args, why in ((("a", "b"), "two arguments"), (("--bogus",), "an option"), (("nope",), "a bad base")):
        got = launch(*args)
        check(got.returncode == 2 and got.stdout == "" and got.stderr, f"the launcher refuses {why} on stderr only ({got.returncode}, {got.stderr[:80]!r})")
    check(not calls.exists(), "nothing was run on the refusals either")
    # The emitted lines would run under the wrapper if pasted: check one through a fake, to see the quoting hold.
    line = next(line for line in lines_of(done.stdout) if "|" in line)
    run = subprocess.run([bash, "-c", line], capture_output=True, text=True, cwd=str(root), env=env, stdin=subprocess.DEVNULL)
    args = calls.read_text().splitlines()[1:] if calls.exists() else []
    check(run.returncode == 0 and args == ["--full", "covering-tests.sh selected covering tests", "--",
                                           "dotnet", "test", "Majik.Core.Tests", "--no-build", "--filter", line.split("'")[1]],
          f"a pasted line reaches the wrapper with one reason and one filter ({run.stderr!r})")


# ---- 5. the row files and the frozen old table ---------------------------------------


def old_table_check():
    """A pull request that still adds rows to the old table is told where they go. It fails in the
    pull request's own run only: a queue entry or main already approved is not thrown out."""
    base = os.environ.get("MAJIK_RATCHET_BASE")
    if not base:
        found = git_ok("merge-base", ct.DEFAULT_BASE, "HEAD")
        base = found.stdout.decode().strip() if found.returncode == 0 else ""
    if not base or not have(base):
        print(f"note: no base commit; rows added to {ct.TABLE} are not checked")
        return
    added = ct.added_rows(ROOT, base)
    if not added:
        return
    if os.environ.get("GITHUB_EVENT_NAME") in ("merge_group", "push"):
        print(f"::warning::{ct.moved_message(len(added))}")
    else:
        check(False, ct.moved_message(len(added)) + "\n  " + "\n  ".join(added[:10]))


def row_line(source, target="Zones.ZoneTests", seconds="2"):
    return tsv(source, "Majik.Core.Tests", "class", target, seconds, "#9 row files")


def row_file_checks():
    with tempfile.TemporaryDirectory() as tmp:
        repo = make_repo(tmp)
        root = repo.root
        folder = ct.ROWS_DIR

        def rows_now():
            return ct.read_rows(root, ct.test_projects(root))

        # Two branches add rows for different sources: a plain merge, no driver, no attributes.
        for branch, source in (("tooling/One", "Majik.Core/Costs/One.cs"), ("tooling/two", "Majik.Core/Costs/Two.cs")):
            repo.git("checkout", "-q", "-b", branch, "main")
            write(root, ct.TABLE, MINI_TABLE + row_line(source) + "\n")
            status = ct.move_rows(root, out=io.StringIO())
            name = ct.row_file_name(branch)
            check(status == 0 and (root / ct.TABLE).read_bytes() == MINI_TABLE.encode(),
                  f"--move-rows puts the old table back as main has it ({branch})")
            check(ct.data_lines((root / folder / name).read_text()) == [row_line(source)],
                  f"--move-rows writes the row to {folder}/{name}")
            repo.commit(branch)
        merged = subprocess.run(["git", "-C", str(root), "merge-tree", "--write-tree", "--messages", "tooling/One", "tooling/two"],
                                capture_output=True, text=True, env=repo.env, stdin=subprocess.DEVNULL)
        check(merged.returncode == 0, f"two branches with rows for different sources merge with no driver ({merged.stdout})")
        repo.git("merge", "-q", "--no-edit", "tooling/One")
        rows, errors, notes, _ = rows_now()
        check(not errors and not notes and {"Majik.Core/Costs/One.cs", "Majik.Core/Costs/Two.cs"} <= {r.path for r in rows},
              f"both rows are read after the merge ({errors})")
        check(ct.move_rows(root, "main", out=io.StringIO()) == 0 and not repo.git("status", "--porcelain").strip(),
              "--move-rows with nothing to move changes nothing")

        # An old branch: rows and a comment appended, one frozen row removed; main has moved on.
        repo.git("checkout", "-q", "-b", "old", "main")
        frozen = tsv("Majik.Core/Costs/Pay.cs", "Majik.Core.Tests", "class", "Costs.PayTests", "3", "#2 pay")
        write(root, ct.TABLE, MINI_TABLE.replace(frozen + "\n", "") + "# why\n" + row_line("Majik.Core/Costs/Old.cs") + "\n")
        repo.commit("old branch")
        repo.git("checkout", "-q", "main")
        write(root, ct.TABLE, MINI_TABLE.replace("# test table\n", "# test table, frozen\n"))
        repo.commit("main moves on")
        repo.git("update-ref", "refs/remotes/origin/main", "HEAD")
        repo.git("checkout", "-q", "old")
        status = 0
        try:
            ct.move_rows(root, "main", out=io.StringIO())
        except ct.Problem as problem:
            status = problem.code
        check(status == 2 and not repo.git("status", "--porcelain").strip(), "--move-rows refuses a commit not yet merged")
        check(len(ct.added_rows(root, repo.git("merge-base", "main", "HEAD").strip())) == 1, "the added row is seen")
        repo.git("merge", "-q", "--no-commit", "--no-ff", "main")
        ct.move_rows(root, name="old", out=io.StringIO())
        check((root / ct.TABLE).read_text() == MINI_TABLE.replace("# test table\n", "# test table, frozen\n").replace(frozen + "\n", ""),
              "during a merge the old table is main's, less the row the branch removed")
        check((root / folder / "old.tsv").read_text() == "# why\n" + row_line("Majik.Core/Costs/Old.cs") + "\n",
              "the moved row keeps its comment")
        repo.git("add", "-A")
        repo.git("commit", "-q", "-m", "merged")

        write(root, ct.TABLE, MINI_TABLE + "<<<<<<< HEAD\n" + row_line("a/b") + "\n=======\n>>>>>>> main\n")
        try:
            status = ct.move_rows(root, "main", name="marked", out=io.StringIO())
        except ct.Problem as problem:
            status = problem.code
        check(status == 2 and not (root / folder / "marked.tsv").exists(), "--move-rows refuses a table with conflict markers")
        repo.git("checkout", "-q", "--", ct.TABLE)

        # Order and duplicates: the same row in two files is one row, with the larger seconds.
        write(root, f"{folder}/a.tsv", row_line("Majik.Core/Costs/Dup.cs", seconds="2") + "\n")
        write(root, f"{folder}/b.tsv", row_line("Majik.Core/Costs/Dup.cs", seconds="5") + "\n")
        rows, errors, notes, _ = rows_now()
        dup = [r for r in rows if r.path == "Majik.Core/Costs/Dup.cs"]
        check(not errors and len(dup) == 1 and dup[0].seconds == 5 and len(notes) == 1,
              f"a row in two files is one row, reported ({errors}, {notes})")
        write(root, f"{folder}/{ct.ROWS_README}", "not rows\n")
        check(not rows_now()[1], "the folder's README is not read")
        for what, name, text, expected in (
                ("a file that is no .tsv", "c.txt", "x\n", "not a row file"),
                ("an upper-case name", "C.tsv", row_line("a/b") + "\n", "not a row file"),
                ("a malformed row", "c.tsv", "a\tb\n", "columns"),
                ("an empty row file", "c.tsv", "# nothing\n", "no rows")):
            path = write(root, f"{folder}/{name}", text)
            write(root, "Majik.Core/Zones/Zone.cs", "class Z9 {}\n")
            status, out, err = repo.run()
            check(status == 1 and out == "" and expected in err and name in err, f"{what} fails loudly ({status}, {err!r})")
            path.unlink()
        (root / folder / "sub.tsv").mkdir()
        check(any("sub.tsv" in e for e in rows_now()[1]), "a folder inside the folder fails loudly")


# ---- 6. the card run -------------------------------------------------------------------

RECORD = "card\tline\tproved by\ttext\n"


def record(name, text="Flying"):
    return f"{RECORD}{name}\t0\t-\t{text}\n"


def card_name_cases():
    def names(path, old, new):
        return ct.names_of(path, old, new)

    tsv_path = "Majik.Core/CardData/Records/a.tsv"
    check(names(tsv_path, record("Ada"), record("Ada", "Reach")) == {"Ada"}, "cards: an edited record row")
    check(names(tsv_path, None, record("Ada")) == {"Ada"}, "cards: an added record file")
    check(names(tsv_path, record("Ada"), None) == {"Ada"}, "cards: a deleted record file is read at the merge base")
    check(names(tsv_path, record("Ada") + "Bea\t0\t-\tx\n", record("Ada")) == {"Bea"}, "cards: a removed row names its card only")
    check(names(tsv_path, "card\tline\tproved by\n", RECORD) == set(), "cards: a header alone names nothing")
    for broken in ("no tab here\n", "\t0\t-\tx\n"):
        try:
            names(tsv_path, None, RECORD + broken)
            check(False, f"cards: a record row {broken!r} is refused")
        except ct.Problem:
            check(True, "cards: a malformed record row is refused")
    cs = "Majik.Core/CardData/Defined/Generated/A.cs"
    old = 'class A { public const string CardName = "Kongming, \\"Sleeping Dragon\\""; }'
    new = '[CardName("Lim-D\u00fbl\'s Vault")] class A { }'
    check(names(cs, old, new) == {'Kongming, "Sleeping Dragon"', "Lim-D\u00fbl's Vault"}, "cards: a renamed definition, both names")
    card = "Majik.Core/CardData/Cards/a.json"
    check(names(card, '{"name": "Ada"}', None) == {"Ada"}, "cards: a deleted card JSON")
    try:
        names(card, None, "{")
        check(False, "cards: a broken card JSON is refused")
    except ct.Problem:
        check(True, "cards: a broken card JSON is refused")
    check(ct.card_files(["Majik.Core/CardData/Records/a.tsv", "Majik.Core/CardData/Defined/A.cs", card,
                         "Majik.Core/CardData/Embedded/x.json", "Majik.Core/Zones/Zone.cs", "docs/a.md"])
          == ["Majik.Core/CardData/Records/a.tsv", "Majik.Core/CardData/Defined/A.cs", card], "cards: which files are card files")
    factory = "Majik.Core/CardData/Factories/AFactory.cs"
    check(ct.card_files([factory]) == [factory], "cards: a factory is a card file")
    shared = ('[CardName(One)]\n[CardName(Two, "Swamp")]\nclass F { const string One = "Ada"; const string Two = "Bea";\n'
              'const string Text = "not a card"; }')
    check(names(factory, None, shared) == {"Ada", "Bea"}, "cards: a factory names its cards by const")
    check(names(factory, 'class F { public const string CardName = X.CardName; }', None) == set(),
          "cards: a factory that states no name")
    note = ct.uncovered_note([factory, "Majik.Core/Zones/Zone.cs", "docs/a.md"])
    check(note and "NOT COVERED: 1 " in note and "Zone.cs" in note, "cards: shared code is reported as not covered")
    check(ct.uncovered_note([factory, "docs/a.md"]) is None, "cards: no note for a diff of card files")


def definition_data_cases():
    folder = "Majik.Core/CardData/Defined/Generated"
    cs = f"{folder}/Split.cs"
    data = f"{folder}/Split.def.json"
    name = 'Front, "Quoted" // Béa'
    document = {"version": 1, "classKey": "Split", "name": name,
                "definition": {"faces": [{"printed": {"name": 'Front, "Quoted"'}},
                                         {"printed": {"name": "Béa"}}]}}
    valid = json.dumps(document)
    check(ct.card_files([data]) == [data], "definition data is a card file")
    rows = rows_of(tsv(cs, "Majik.Core.Tests", "class", "Zones.ZoneTests", "1", "e"))
    check(ct.select([cs], rows) == ct.select([data], rows), "definition data selects the C# coverage rows")
    for defect in (b'\xff', "{", valid.replace('"version": 1', '"version": 2'),
                   valid.replace('"version": 1', '"version": 1, "version": 1'),
                   valid.replace('"classKey": "Split"', '"classKey": "Wrong"'),
                   json.dumps({k: v for k, v in document.items() if k != "name"}),
                   valid.replace('"printed": {', '"printed": {"name": "", ')):
        try:
            ct.names_of(data, None, defect)
            check(False, f"definition data accepts {defect}")
        except ct.Problem as error:
            check(data in str(error), f"invalid definition data names its path: {error}")
    check(ct.names_of(data, None, valid) == {name}, "definition data reads its canonical name")
    check(ct.definition_of(data, valid).faces == ('Front, "Quoted"', "B\u00e9a"),
          "definition data reads the printed names of both faces")
    check(ct.names_of(data, valid, None) == {name}, "definition data reads deleted names")

    with tempfile.TemporaryDirectory(prefix="covering-tests-") as tmp:
        repo = make_repo(tmp)
        root = repo.root
        source = write(root, cs, '[CardName("Front, \\"Quoted\\" // B\u00e9a")] class Split {}')
        repo.commit("compiled")
        base = repo.git("rev-parse", "HEAD").strip()

        def changed():
            paths, mb = ct.changed_paths(root, base)
            return ct.changed_cards(root, mb, paths, [])

        packed = write(root, data, valid)
        try:
            changed()
            check(False, "mixed compiled and packed definitions are refused")
        except ct.Problem as error:
            check(cs in str(error) and data in str(error), f"mixed definitions name both paths: {error}")
        source.unlink()
        check(changed() == [name], "a C# to data conversion names the same card once")
        collision_path = f"{folder}/Other.def.json"
        collision = write(root, collision_path, valid.replace('"Split"', '"Other"'))
        try:
            changed()
            check(False, "two packed registrations for one name are refused")
        except ct.Problem as error:
            check(data in str(error) and collision_path in str(error), f"duplicate names name both files: {error}")
        collision.unlink()
        borrowed = 'class F { public const string CardName = Split.CardName; }'
        check(ct.borrowed_names(root, (None, borrowed)) == {name}, "a factory can borrow its name from data")
        repo.commit("packed")
        base = repo.git("rev-parse", "HEAD").strip()
        packed.write_text(valid.replace('"faces"', '"layout": "Split", "faces"'), encoding="utf-8")
        check(changed() == [name], "an edited definition data file names its card")
        moved = write(root, f"{folder}/Moved.def.json", valid.replace('"Split"', '"Moved"'))
        packed.unlink()
        check(changed() == [name], "a renamed definition data file names its card once")
        moved.unlink()
        check(changed() == [name], "a deleted definition data file reads its git blob")
        packed.write_bytes(b"{}")
        status, out, err = repo.run(base)
        check(status != 0 and not out and data in err, "the normal selector fails closed on malformed data")
        packed.unlink()
        # The pack takes Generated/<Class>.def.json only: a data file anywhere else is in no build.
        for stray in (f"{folder}/Deeper/Split.def.json", "Majik.Core/CardData/Defined/Split.def.json",
                      "Majik.Core/CardData/Split.def.json", f"{folder}/Split.json", f"{folder}/Other.DEF.json"):
            file = write(root, stray, valid)
            status, out, err = repo.run(base)
            check(status != 0 and not out and stray in err, f"a data file the pack does not take is refused: {stray}")
            file.unlink()


def card_filter_of(project, targets):
    """(command, filter) of one project's card run, the filter read back from its run settings."""
    with tempfile.TemporaryDirectory(prefix="covering-tests-") as tmp:
        folder = pathlib.Path(tmp)
        command = ct.card_command(project, ct.card_clauses(project, targets, {}),
                                  folder / "a b (1).runsettings", folder / "results")
        settings = xml.etree.ElementTree.parse(command[command.index("--settings") + 1]).getroot()
        check(settings.findtext("RunConfiguration/TreatNoTestsAsError") == "true",
              "card run: a filter that matches no test fails")
        return command, settings.findtext("RunConfiguration/TestCaseFilter")


def card_selection_cases():
    _, exact = card_filter_of("Majik.Core.Tests", {("class", "Zones.ZoneTests")})
    check(exact == "FullyQualifiedName~Majik.Core.Tests.Zones.ZoneTests.|FullyQualifiedName~Majik.Core.Tests.Zones.ZoneTests+",
          f"card run: the filter includes nested tests ({exact})")
    many = {("class", f"Zones.LongClassName{i:05}Tests") for i in range(1500)}
    for project in ("Majik.Core.Tests", "Majik.Core.Api.Tests"):
        command, long = card_filter_of(project, many)
        check(long.count("FullyQualifiedName~") == 3000, f"card run: one filter of every class, {len(long)} characters")
        # Git Bash, started by Python, cuts an argument with a space, "(", "*" or the like at 8,186 characters.
        check("--filter" not in command and max(len(a) for a in command) < 1000,
              f"card run: no part of the command grows with the classes ({max(len(a) for a in command)})")

    with tempfile.TemporaryDirectory(prefix="covering-tests-") as tmp:
        repo = make_repo(tmp)
        root = repo.root
        tests = "Majik.Core.Tests"
        write(root, f"{tests}/Cards/AdaTests.cs", csfile(f"{tests}.Cards", "AdaTests") + '// plays "Ada"\n')
        write(root, f"{tests}/Cards/BuildsTests.cs", csfile(f"{tests}.Cards", "BuildsTests") + "// AdaFactory.Create\n")
        write(root, f"{tests}/Cards/OtherTests.cs", csfile(f"{tests}.Cards", "OtherTests") + '// "Adam" AdaFactoryX\n')
        write(root, f"{tests}/Cards/HelperOnly.cs", csfile(f"{tests}.Cards", "HelperOnly", tests=False) + '// "Ada"\n')
        write(root, f"{tests}/Cards/PoolGuardTests.cs",
              csfile(f"{tests}.Cards", "PoolGuardTests") + '// [Trait("Category", "Guard")] "Ada"\n')
        factory = "Majik.Core/CardData/Factories/AdaFactory.cs"
        write(root, factory, "class AdaFactory { public const string CardName = AdaCard.CardName; }\n")
        write(root, "Majik.Core/CardData/Defined/AdaCard.cs", 'class AdaCard { public const string CardName = "Ada"; }\n')
        projects_of(root)
        repo.commit("cards")
        named = ct.naming_tests(root, ["Ada"], [factory], PROJECTS)
        check(named == {tests: {("class", "Cards.AdaTests"), ("class", "Cards.BuildsTests")}},
              f"card run: the tests that name the card or its factory, no guard, no helper ({dict(named)})")
        text = (root / factory).read_text(encoding="utf-8")
        check(ct.borrowed_names(root, (None, text)) == {"Ada"}, "cards: a factory takes its name from the definition class")

        api = "Majik.Core.Api.Tests"
        guard = '// [Trait("Category", "Guard")] "Fire"\n'
        for name in ("CardInAGameTests", "PoolGuardTests", "FamilyMutantCountTests"):
            write(root, f"{api}/Families/{name}.cs", csfile(f"{api}.Families", name) + guard)
        named = ct.naming_tests(root, ["Fire // Ice"], [], PROJECTS)
        check(named == {api: {("class", "Families.CardInAGameTests")}},
              f"card run: a family game tagged Guard that names a face runs, no pool guard, no reader ({dict(named)})")

        trait = '    [Trait("ReleaseCohortFiltered", "check")]\n'
        source = csfile(f"{api}.Families", "NewFamilyTests", "HalfReadTests", "NoCheckTests")
        source = source.replace("    [Fact]\n", trait + "    [Fact]\n", 2)
        source = source.replace("public class NoCheckTests", '    [Trait("ReleaseCohortFiltered", "check")] public void U() { }\n'
                                "public class NoCheckTests")
        write(root, f"{api}/Families/NewFamilyTests.cs", source)
        swept = csfile(f"{api}.Families", "NewSweepProofTests", "NewBlockProofTests", "OneCardProvesTests")
        swept = swept.replace("    [Fact]\n    public void T() { }", "    [Fact, ProvesFamily(F)]\n    public Task T() =>\n"
                              "        Proof().Sweep(Variant.Copy);", 1)
        swept = swept.replace("    [Fact]\n    public void T() { }", "    [ProvesFamily(F)]\n    public async Task T()\n    {\n"
                              "        await ScenarioSweep.Run(F, Cards, v, Play, o);\n    }", 1)
        swept = swept.replace("    [Fact]\n    public void T() { }", "    [Fact, ProvesFamily(F)]\n    public void T() { Play(); }", 1)
        write(root, f"{api}/Families/NewSweepProofTests.cs", swept)
        checked = ct.checked_families(root, PROJECTS)
        check(checked == {api: {("class", f"Families.{n}") for n in
                                ("NewFamilyTests", "HalfReadTests", "NewSweepProofTests", "NewBlockProofTests")}},
              f"card run: a family class with a per-card check or a family sweep needs no row ({dict(checked)})")
        index, notes = ct.selected_index(root, checked), []
        check(ct.card_methods(api, "Families.NewFamilyTests", index, notes) == ["T"] and not notes,
              f"card run: the check methods of a class are read ({notes})")
        check(ct.card_methods(api, "Families.HalfReadTests", index, notes) == [] and len(notes) == 1,
              f"card run: a check that cannot be read runs the whole class and says so ({notes})")


def card_row_cases(real_rows):
    for what, row in (("a touched @cards row", tsv("@cards", "Majik.Core.Tests", "touched", "-", "-", "e")),
                      ("an @cards namespace", tsv("@cards", "Majik.Core.Api.Tests", "namespace", "Families", "1", "e")),
                      ("an @cards row without seconds", tsv("@cards", "Majik.Core.Tests", "class", "A", "-", "e"))):
        _, errors = ct.parse_table(row, PROJECTS, "t.tsv")
        check(errors, f"parse_table rejects {what}")
    rows = rows_of(tsv("@cards", "Majik.Core.Tests", "class", "Zones.ZoneTests", "100", "e") + "\n"
                   + tsv("src/**", "Majik.Core.Tests", "class", "Zones.ZoneTests", "7", "e"))
    picks, _, unmatched = ct.select(["docs/x.md"], rows)
    check(not picks and unmatched == ["docs/x.md"], "select: an @cards row is no path row and is not always run")
    check(ct.estimate({"Majik.Core.Tests": {("class", "Zones.ZoneTests")}}, rows) == (7.0, 0),
          "estimate: the filtered seconds of an @cards row are not the class's time")
    check(any(r.path == ct.CARDS for r in real_rows), "the table names card-run classes")


# ---- the builds the card run needs ------------------------------------------------------

CORE_PROJECT = """<Project><ItemGroup>
  <EmbeddedResource Include="CardData/Cards/*.json" />
  <EmbeddedResource Include="CardData/Records/*.tsv" />
  <EmbeddedResource Include="CardData/listed.tsv" />
</ItemGroup></Project>"""
TEST_PROJECT = """<Project><ItemGroup>
  <ProjectReference Include="..\\Majik.Core\\Majik.Core.csproj" />
  <None Include="Data/*.txt" CopyToOutputDirectory="PreserveNewest" />
  <None Include="Notes/*.md" />
</ItemGroup></Project>"""
BUILT = ("Majik.Core", "Majik.Core.Tests", "Majik.Core.Api.Tests")


def projects_of(root):
    write(root, ".gitignore", "bin/\nobj/\n")
    write(root, "Majik.Core/Majik.Core.csproj", CORE_PROJECT)
    for project in ("Majik.Core.Tests", "Majik.Core.Api.Tests"):
        write(root, f"{project}/{project}.csproj", TEST_PROJECT)


def output(root, project, suffix):
    return root / project / "bin" / "Debug" / "net10.0" / f"{project}{suffix}"


def set_time(path, ns):
    os.utime(path, ns=(ns, ns))


def fake_build(root, *projects):
    """What Directory.Build.targets leaves after a build: an assembly and, newer than every input,
    the list of the inputs. The inputs are dated a minute back."""
    now = time.time_ns()
    for project in projects or BUILT:
        folder = root / project
        inputs = [f for f in folder.rglob("*") if f.is_file() and f.suffix in (".cs", ".csproj", ".json", ".tsv", ".txt")
                  and not {"bin", "obj"} & set(f.relative_to(folder).parts)]
        for f in inputs:
            set_time(f, now - 60 * 10**9)
        if project != "Majik.Core":
            inputs.append(output(root, "Majik.Core", ".dll"))
        target = write(root, output(root, project, ".dll").relative_to(root).as_posix(), "dll")
        set_time(target, now - 30 * 10**9)
        listing = write(root, output(root, project, ".build-inputs").relative_to(root).as_posix(),
                        "".join(f"{f}\n" for f in [target, *inputs]))
        set_time(listing, now)


def later(path):
    """Dated after every build so far."""
    set_time(path, time.time_ns() + 60 * 10**9)
    return path


def stale_cases():
    tests = ["Majik.Core.Tests"]
    with tempfile.TemporaryDirectory(prefix="covering-tests-") as tmp:
        root = pathlib.Path(tmp).resolve()
        projects_of(root)
        source = write(root, "Majik.Core/Zones/Zone.cs", "class Z {}\n")
        record_file = write(root, "Majik.Core/CardData/Records/a.tsv", "a\n")
        listed = write(root, "Majik.Core/CardData/listed.tsv", "x\n")
        data = write(root, "Majik.Core.Tests/Data/d.txt", "d\n")
        test = write(root, "Majik.Core.Tests/ZTests.cs", "class Z {}\n")

        def stale():
            return "\n".join(ct.stale_builds(root, tests))

        check("Majik.Core.Tests is not built" in stale() and "Majik.Core is not built" in stale(),
              f"stale: no list of inputs means not built, referenced projects included ({stale()})")
        fake_build(root)
        check(stale() == "", f"stale: nothing after a build ({stale()})")
        for path, what in ((source, "a source of a referenced project"), (record_file, "an embedded file"),
                           (listed, "an explicit embedded file"), (data, "a copied file"), (test, "a test source"),
                           (root / "Majik.Core/Majik.Core.csproj", "a project file")):
            fake_build(root)
            later(path)
            check(f"changed: {path.relative_to(root).as_posix()}" in stale(), f"stale: {what} changed ({stale()})")
        for path, what in ((source, "a source"), (record_file, "an embedded file")):
            fake_build(root)
            text = path.read_bytes()
            path.unlink()
            check(f"deleted: {path.relative_to(root).as_posix()}" in stale(), f"stale: {what} deleted ({stale()})")
            path.write_bytes(text)
        for rel, what in (("Majik.Core/Zones/New.cs", "a new source"), ("Majik.Core/CardData/Records/new.tsv", "a new record file"),
                          ("Majik.Core/CardData/Cards/new.json", "a new card file"), ("Majik.Core.Tests/Data/new.txt", "a new copied file")):
            fake_build(root)
            path = write(root, rel, "n\n")
            set_time(path, 10**18)  # a moved file keeps an old time
            check(f"new: {rel}" in stale(), f"stale: {what}, however old its time ({stale()})")
            path.unlink()
        fake_build(root)
        for rel in ("Majik.Core/bin/x.cs", "Majik.Core/obj/Debug/y.cs", "Majik.Core/.hidden/z.cs",
                    "Majik.Core/README.md", "Majik.Core/CardData/other.tsv", "Majik.Core.Tests/Notes/n.md", "docs/a.md"):
            later(write(root, rel, "n\n"))
        check(stale() == "", f"stale: what no build reads is not looked at ({stale()})")
        fake_build(root)
        later(source)
        fake_build(root)
        check(stale() == "", f"stale: a touched file that was built again is current ({stale()})")
        later(output(root, "Majik.Core", ".dll"))
        check("changed: Majik.Core/bin/" in stale(), f"stale: a referenced project built without the tests ({stale()})")
        fake_build(root)
        output(root, "Majik.Core.Tests", ".dll").unlink()
        check("missing" in stale(), f"stale: a missing assembly ({stale()})")
        fake_build(root)
        outside = write(root, "outside.dll", "x")
        listing = output(root, "Majik.Core.Tests", ".build-inputs")
        with listing.open("a", encoding="utf-8") as stream:
            stream.write(f"{pathlib.Path(tempfile.gettempdir()) / 'no-such-package' / 'p.dll'}\n")
        set_time(listing, time.time_ns())
        outside.unlink()
        check(stale() == "", f"stale: a file outside the checkout is not looked at ({stale()})")
        pack = write(root, "Pack/bin/Debug/net10.0/Majik.DefinitionPack.dll", "new pack")
        copy = write(root, "Majik.Core.Tests/bin/Debug/net10.0/Majik.DefinitionPack.dll", "old pack")
        with listing.open("a", encoding="utf-8") as stream:
            stream.write(f"{pack}\n{copy}\n")
        set_time(listing, time.time_ns())
        check("outdated pack copy:" in stale(), "stale: a fresh manifest cannot hide the old pack copy")
        copy.write_bytes(pack.read_bytes())
        set_time(listing, time.time_ns())
        check(not stale(), "stale: refreshing the pack copy satisfies the manifest")



def build_target_cases():
    """The real Directory.Build.targets, on two small projects: what it lists is what is looked at."""
    if shutil.which("dotnet") is None:
        check(os.environ.get("GITHUB_ACTIONS") != "true", "build target: CI has dotnet, so the targets file is checked")
        print("note: no dotnet here: Directory.Build.targets is not checked")
        return
    with tempfile.TemporaryDirectory(prefix="covering-tests-") as tmp:
        root = pathlib.Path(tmp).resolve()
        shutil.copy(ROOT / "Directory.Build.targets", root)
        head = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup>'
        write(root, "Lib/Lib.csproj", head + '<EmbeddedResource Include="Res/listed.tsv" /><AdditionalFiles Include="Res/extra.txt" />'
              '<ProjectReference Include="../Gen/Gen.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />'
              '</ItemGroup></Project>')
        write(root, "Gen/Gen.csproj", head + "</ItemGroup></Project>")
        write(root, "Tests/Tests.csproj", head + '<ProjectReference Include="../Lib/Lib.csproj" />'
              '<None Include="data.txt" CopyToOutputDirectory="PreserveNewest" />'
              '<Content Include="page.txt" CopyToOutputDirectory="PreserveNewest" /></ItemGroup></Project>')
        files = [write(root, rel, text) for rel, text in (
            ("Lib/A.cs", "public class A {}\n"), ("Lib/Res/listed.tsv", "x\n"), ("Lib/Res/extra.txt", "x\n"),
            ("Gen/G.cs", "public class G {}\n"), ("Tests/B.cs", "public class B {}\n"), ("Tests/data.txt", "x\n"),
            ("Tests/page.txt", "x\n"), ("Directory.Build.props", "<Project/>"), ("Directory.Packages.props", "<Project/>"))]
        files += [root / "Lib/Lib.csproj", root / "Directory.Build.targets"]
        def dotnet_build():
            return subprocess.run(["dotnet", "build", "Tests/Tests.csproj", "-nodeReuse:false"], cwd=root,
                                  capture_output=True, stdin=subprocess.DEVNULL)

        def build():
            done = dotnet_build()
            return check(done.returncode == 0, f"build target: the small projects build ({done.stdout[-2000:]})")
        if not build():
            return
        check(ct.stale_builds(root, ["Tests"]) == [], f"build target: current after a build ({ct.stale_builds(root, ['Tests'])})")
        for path in files:
            before = path.stat().st_mtime_ns
            later(path)
            found = ct.stale_builds(root, ["Tests"])
            check(f"changed: {path.relative_to(root).as_posix()}" in found, f"build target: {path.name} is listed ({found})")
            set_time(path, before)
        # What another build of the referenced project or of the generator alone leaves: a newer
        # assembly and a newer list of its own, so that only the lists of those that use it show it.
        for name in ("Lib", "Gen"):
            dll, listing = (root / name / "bin/Debug/net10.0" / f"{name}{s}" for s in (".dll", ".build-inputs"))
            before = [(p, p.stat().st_mtime_ns) for p in (dll, listing)]
            later(dll)
            set_time(listing, dll.stat().st_mtime_ns + 10**9)
            found = ct.stale_builds(root, ["Tests"])
            check(found == [f"changed: {name}/bin/Debug/net10.0/{name}.dll"], f"build target: {name} built alone ({found})")
            for path, ns in before:
                set_time(path, ns)
        set_time(files[0], time.time_ns())
        build()
        check(ct.stale_builds(root, ["Tests"]) == [],
              f"build target: current after a touched file was built again ({ct.stale_builds(root, ['Tests'])})")
        # A build that fails after the compiler, here at the copy to the output folder, leaves the
        # old list: what it did not copy stays out of date.
        copy = root / "Tests/bin/Debug/net10.0/data.txt"
        copy.unlink()
        copy.mkdir()
        set_time(root / "Tests/data.txt", time.time_ns())  # not later(): a new list must be able to hide it
        failed = dotnet_build()
        found = ct.stale_builds(root, ["Tests"])
        check(failed.returncode != 0 and "changed: Tests/data.txt" in found,
              f"build target: a build that fails half-way leaves the old list ({failed.returncode}, {found})")


def wsl_cases():
    for release, env, expected, what in (
            ("5.15.153.1-microsoft-standard-WSL2", {}, True, "WSL 2"),
            ("4.4.0-19041-Microsoft", {}, True, "WSL 1"),
            ("6.6.0-custom", {"WSL_DISTRO_NAME": "Ubuntu"}, True, "a custom WSL kernel"),
            ("6.8.0-1014-azure", {}, False, "a CI runner"),
            ("", {}, False, "no release file")):
        check(ct.is_wsl(env, "linux", release) is expected, f"wsl: {what}")
    check(not ct.is_wsl({"WSL_DISTRO_NAME": "Ubuntu"}, "win32", ""), "wsl: Git Bash is not WSL")


def card_run_cases():
    with patch.object(ct.sys, "platform", "win32"), patch.object(ct.subprocess, "run") as run:
        command = ["dotnet", "test", "Majik.Core.Api.Tests"]
        ct.execute(ROOT, command, {"MAJIK_BASH": "bash"})
        check(run.call_args[0][0] == ["bash", ct.SLOT, "--full", "card-guards.sh selected checks", "--", *command],
              "card run: the Windows wrapper receives a reason for the named set")

    with tempfile.TemporaryDirectory(prefix="covering-tests-") as tmp:
        repo = make_repo(tmp)
        root = repo.root
        write(root, ct.TABLE, MINI_TABLE
              + tsv("@cards", "Majik.Core.Tests", "class", "Zones.ZoneTests", "1", "e") + "\n"
              + tsv("@cards", "Majik.Core.Api.Tests", "class", "Families.OneFamilyTests", "1", "e") + "\n")
        pool = root / ct.POOL
        pool.parent.mkdir(parents=True)
        pool.write_bytes(gzip.compress(json.dumps([{"name": n} for n in ("Ada", "Bea", "Fire // Ice")]).encode()))
        write(root, "Majik.Core/CardData/Records/bea.tsv", record("Bea"))
        write(root, "Majik.Core.Tests/Cards/BeaTests.cs",
              csfile("Majik.Core.Tests.Cards", "BeaTests") + '// plays "Bea"\n')
        family = "Majik.Core.Api.Tests/Families/OneFamilyTests.cs"
        write(root, family, csfile("Majik.Core.Api.Tests.Families", "OneFamilyTests", "SentinelTests")
              .replace("    public void T()", "    public void One()")
              .replace("    public void One()", '    [Trait("ReleaseCohortFiltered", "check")]\n    public void One()', 1))
        write(root, "Majik.Core.Api.Tests/Families/RowlessTests.cs",
              csfile("Majik.Core.Api.Tests.Families", "RowlessTests")
              .replace("    [Fact]", '    [Trait("ReleaseCohortFiltered", "check")]\n    [Fact]'))
        write(root, "Majik.Core/CardData/Defined/AdaCard.cs", 'class AdaCard { public const string CardName = "Ada"; }\n')
        projects_of(root)
        repo.commit("cards")
        repo.git("update-ref", "refs/remotes/origin/main", "HEAD")
        repo.git("checkout", "-q", "-b", "work")

        def card_run(statuses=(0, 0), report=True, env=None, build=True, wsl=False, unlisted=False,
                     filter_fault=None, cut=(), limit=ct.MAX_CARD_CASES):
            if build:
                fake_build(root)
            calls, out, err = [], io.StringIO(), io.StringIO()
            listed_names = {}

            def apply_filter(names, settings):
                text = xml.etree.ElementTree.parse(settings).findtext("RunConfiguration/TestCaseFilter")
                terms = re.findall(r"FullyQualifiedName([=~])([\w.+]+)", text)
                return [name for name in names if any(name == t if op == "=" else t in name for op, t in terms)]

            def runner(_, command, environment):
                if command[1] == "build":
                    fake_build(root)
                    return 0
                listing = pathlib.Path(environment[ct.CARDS_VARIABLE])
                cards = listing.read_text(encoding="utf-8").splitlines()
                check(pathlib.Path(f"{listing}.card-guards").is_file(), "card run: the list carries the script's mark")
                if command[1] == "vstest":  # the tests of the built assembly
                    project = pathlib.Path(command[2]).stem
                    names = [] if unlisted else [f"{project}.Zones.ZoneTests.One", f"{project}.Cards.BeaTests.One",
                                                 f"{project}.Families.OneFamilyTests.One", f"{project}.Families.OneFamilyTests.Other",
                                                 f"{project}.Families.SentinelTests.One", f"{project}.Families.RowlessTests.T"]
                    if project == "Majik.Core.Api.Tests":
                        names = [n for n in names if ".Families." in n]
                    listed_names[project] = names
                    settings = next((a.split(":", 1)[1] for a in command if a.startswith("--Settings:")), None)
                    if settings and filter_fault != "ignored":
                        names = apply_filter(names, settings)
                        if filter_fault == "cut" and project == "Majik.Core.Tests":
                            names = names[:1]
                        if filter_fault == "missing":
                            names = []
                    elif not settings and names:
                        names = [*names, names[0]]  # VSTest can discover the same method in two batches.
                    target = next(a for a in command if a.startswith("--ListTestsTargetPath:")).split(":", 1)[1]
                    pathlib.Path(target).write_text("".join(f"{n}\n" for n in names), encoding="utf-8")
                    return 0
                settings = xml.etree.ElementTree.parse(command[command.index("--settings") + 1]).getroot()
                text = settings.findtext("RunConfiguration/TestCaseFilter")
                calls.append((command, cards, text))
                if report and command[2] == "Majik.Core.Api.Tests":
                    pathlib.Path(f"{listing}.seen").write_text(f"listed {len(cards)}\nnot playable: Ada\n", encoding="utf-8")
                names = apply_filter(listed_names[command[2]], command[command.index("--settings") + 1])
                methods = [n.rsplit(".", 1) for n in names if n.rsplit(".", 1)[0] not in cut]
                units = "".join(f'<UnitTest id="{i}"><TestMethod className="{c}" name="{m}" /></UnitTest>'
                                for i, (c, m) in enumerate(methods))
                results = "".join(f'<UnitTestResult testId="{i}" duration="00:00:04" />'
                                  for i in range(len(methods)))
                folder = pathlib.Path(command[command.index("--results-directory") + 1])
                folder.mkdir(parents=True, exist_ok=True)
                (folder / "run.trx").write_text(
                    '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                    f"<TestDefinitions>{units}</TestDefinitions><Results>{results}</Results></TestRun>", encoding="utf-8")
                return statuses[len(calls) - 1]

            status = ct.run_card_guards(root, ct.DEFAULT_BASE, out, err, env={} if env is None else env, runner=runner,
                                        wsl=wsl, limit=limit)
            return status, calls, out.getvalue(), err.getvalue()

        packed = write(root, "Majik.Core/CardData/Defined/Generated/Bea.def.json",
                       '{"version":1,"classKey":"Bea","name":"Bea","definition":{"faces":[{"printed":{}}]}}')
        fake_build(root)
        later(packed)
        status, calls, out, err = card_run(build=False)
        check(status == 0 and calls and all(c[1] == ["Bea"] for c in calls)
              and "# refreshing Majik.Core.Tests" in out,
              f"card run: packed data refreshes stale outputs and runs its card ({status}, {err})")
        packed.write_text(packed.read_text(encoding="utf-8").replace('"name":"Bea"', '"name":"Fire"'), encoding="utf-8")
        status, calls, _, err = card_run()
        check(status != 0 and not calls and "Bea.def.json" in err and "not a card of the pool" in err,
              f"card run: a packed header must name a whole card, even if it names a known face ({err})")
        packed.unlink()

        write(root, "Majik.Core/Zones/Zone.cs", "class Z2 {}\n")
        status, calls, _, err = card_run()
        check(status != 0 and not calls and "no card file changed" in err, "card run: an engine-only diff is refused")
        check(ct.CARDS_COMMAND not in repo.run()[1], "covering: no card line for an engine-only diff")

        helper = "Majik.Core/CardData/Factories/Helper.cs"
        write(root, helper, "class Helper {}\n")
        status, calls, _, err = card_run()
        check(status != 0 and not calls and "states no card name" in err, f"card run: a nameless factory is named ({err})")
        check(ct.CARDS_COMMAND not in repo.run()[1], "covering: no card line for a helper that names no card")
        (root / helper).unlink()

        write(root, "Majik.Core/CardData/Records/bea.tsv", record("Bea").replace("text\n", "words\n"))
        status, calls, _, err = card_run()
        check(status != 0 and not calls and "no card name" in err, f"card run: a header-only change is never an empty run ({err})")

        write(root, "Majik.Core/CardData/Records/bea.tsv", record("Bea", "Reach"))
        status, calls, out, err = card_run()
        check(status == 0 and all(c[1] == ["Bea"] for c in calls)
              and "FullyQualifiedName=Majik.Core.Api.Tests.Families.OneFamilyTests.One" in calls[0][2]
              and "FullyQualifiedName=Majik.Core.Api.Tests.Families.RowlessTests.T" in calls[0][2]
              and "SentinelTests" not in calls[0][2] and "TRX 4.00 s" in out,
              f"card run: one card runs its scoped family check and reports timing, excluding the sentinel ({out}, {err})")
        write(root, "Majik.Core/CardData/Cards/fire.json", '{"name": "Fire"}')
        write(root, "Majik.Core/CardData/Cards/token.json", '{"name": "Some Token"}')
        check(ct.CARDS_COMMAND in lines_of(repo.run()[1]), "covering: prints the card run when a card file changed")
        status, calls, out, err = card_run()
        check(status == 0 and [c[0][2] for c in calls] == ["Majik.Core.Api.Tests", "Majik.Core.Tests"],
              f"card run: one run a project, Api first ({status}, {err})")
        check(all(c[1] == ["Bea", "Fire // Ice"] for c in calls), f"card run: a face is its card, a token is left out ({calls})")
        check(all("--no-build" in c[0] for c in calls), "card run: the build is the one that was checked")
        check("NOT COVERED" in out and "Zone.cs" in out, "card run: a shared change is reported as not covered")
        check(f"{ct.REMOTE} -- dotnet test Majik.Core.Tests " in out, f"card run: the covering selection to run remotely ({out})")
        check("not playable: Ada" in out and "Some Token" in err, "card run: the report and the left-out name are printed")
        for statuses in ((1, 0), (0, 1)):
            status, calls, _, _ = card_run(statuses=statuses)
            check(status != 0 and len(calls) == 2, f"card run: exit {statuses} fails, and both projects run")
        status, _, _, err = card_run(report=False)
        check(status != 0 and "did not run with the list" in err, "card run: no report from the test host fails")
        status, _, out, err = card_run(cut=("Majik.Core.Tests.Cards.BeaTests",))
        check(status != 0 and "Cards.BeaTests" in err and "TRX disagrees" in err and "passed" not in out,
              f"card run: a listed method with no result fails a run whose exit codes are 0 ({err})")
        for fault, message in (("missing", "could not list the filtered tests"), ("cut", "missing"), ("ignored", "unexpected")):
            status, calls, _, err = card_run(filter_fault=fault)
            check(status != 0 and not calls and message in err,
                  f"card run: {fault} filter fails before either project runs ({err})")
        status, calls, out, err = card_run(limit=1)
        check(status != 0 and not calls and "2 discovered cases" in out and "--max-cases" in err,
              f"card run: growth gets a count and fails before either project runs ({err})")
        with patch.object(ct, "MAX_CARD_CASES", 1):
            status, calls, out, err = card_run(limit=1, build=False)
        check(status != 0 and not calls and "cases" not in out and "GitHub runs every card" in err,
              f"card run: more cards than the limit stop before any build or discovery ({err})")
        status, _, _, err = card_run(unlisted=True)
        check(status != 0 and "could not list the tests" in err, f"card run: no list of the tests fails ({err})")
        status, calls, _, err = card_run(env={"GITHUB_ACTIONS": "true"})
        check(status != 0 and not calls and "CI runs every card" in err, "card run: refused in CI")
        check(any("FullyQualifiedName~Majik.Core.Tests.Cards.BeaTests." in c[2] for c in card_run()[1]),
              "card run: a test that names a changed card is run")

        borrower = "Majik.Core/CardData/Factories/AdaFactory.cs"
        write(root, borrower, "class AdaFactory { public const string CardName = AdaCard.CardName; }\n")
        _, calls, _, err = card_run()
        check(calls and "Ada" in calls[0][1], f"card run: a factory that borrows its name runs its card ({calls}, {err})")
        (root / borrower).unlink()

        card_run()
        later(root / "Majik.Core/CardData/Records/bea.tsv")
        status, calls, _, err = card_run(build=False)
        check(status != 0 and not calls and "changed: Majik.Core/CardData/Records/bea.tsv" in err and "tools/test-slot.sh -- dotnet build Majik." in err
              and err.count("the test builds are out of date") == 1,
              f"card run: a build older than the change runs nothing ({status}, {err})")
        status, calls, _, err = card_run(wsl=True)
        check(status != 0 and not calls and "Git Bash" in err, f"card run: refused in WSL, which has no test slot ({err})")

        write(root, "Majik.Core.Api.Tests/Families/OneFamilyTests.cs", csfile("Majik.Core.Api.Tests.Families", "Renamed"))
        status, calls, _, err = card_run()
        check(status != 0 and not calls and "stale target" in err, "card run: a renamed @cards class fails")


# ---- the whole -------------------------------------------------------------------------


def self_test():
    projects = ct.test_projects(ROOT)
    rows, errors, notes, found = ct.read_rows(ROOT, projects)
    if not found:
        errors = [f"{ct.TABLE} is missing"]
    if errors:
        print("\n".join(errors))
        return 1
    for note in notes:
        print(f"note: {note}")
    old_table_check()
    table_checks(rows, projects)
    parse_cases()
    budget_cases()
    glob_cases()
    select_cases()
    fixture_file_cases()
    fixture_time_cases()
    fixture_checks(rows)
    repo_checks(rows)
    row_file_checks()
    card_name_cases()
    definition_data_cases()
    card_row_cases(rows)
    card_selection_cases()
    stale_cases()
    build_target_cases()
    wsl_cases()
    card_run_cases()
    if failures:
        print(f"\n{len(failures)} of {checks} checks failed")
        return 1
    print(f"covering-tests self-test: {checks} checks passed")
    return 0


def new_fixture(name, pr, base, head):
    """Print the fixture for a new miss. Save it as <name>.json and fill in `expect`."""
    shas = []
    for ref in (base, head):
        done = git_ok("rev-parse", "--verify", "--quiet", "--end-of-options", f"{ref}^{{commit}}")
        if done.returncode:
            print(f"{ref}: not a commit in this clone (git fetch it first)", file=sys.stderr)
            return 2
        shas.append(done.stdout.decode().strip())
    raw = git_ok("diff", "--no-renames", "--name-only", "-z", *shas, "--").stdout
    paths = sorted(p.decode("utf-8", "surrogateescape") for p in raw.split(b"\0") if p)
    rows, errors, _, _ = ct.read_rows(ROOT, ct.test_projects(ROOT))
    if errors:
        print("\n".join(errors), file=sys.stderr)
        return 1
    _, touched, _ = ct.select(paths, rows)

    def reader(rel):
        shown = git_ok("show", f"{shas[1]}:{rel}")
        return shown.stdout.decode("utf-8-sig", "replace") if shown.returncode == 0 else None

    entry = {"name": name, "pr": int(pr), "base": shas[0], "head": shas[1], "digest": digest(paths), "logged": False,
             "touched": [{"project": p, "class": t} for p, ts in sorted(ct.touched_classes(reader, touched, []).items()) for _, t in sorted(ts)],
             "expect": [], "paths": paths}
    print(json.dumps(entry, indent=1))
    return 0


if __name__ == "__main__":
    if sys.argv[1:2] == ["--new-fixture"] and len(sys.argv) == 6:
        sys.exit(new_fixture(*sys.argv[2:]))
    sys.exit(self_test())
