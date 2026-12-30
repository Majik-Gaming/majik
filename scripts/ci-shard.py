#!/usr/bin/env python3
"""Test sharding for CI (#5261).

  ci-shard.py filter <project> <shard>[,<shard>...]
                                         print the `dotnet test --filter` expression for a shard, or for
                                         several that one guards leg takes together
  ci-shard.py --self-test                check scripts/ci-shards.json against the test sources
                                         and the guards legs of ci.yml against both (#6058), and
                                         that each Api test class runs in one job: its guard tests
                                         in a guards leg only, the rest in an api-tests leg only,
                                         and that every job of every workflow has a time limit

A test belongs to the first shard (in file order) with a matching prefix, of a
namespace or of one class;
the shard with an empty list takes the rest. So every test runs in exactly one
shard by construction, and a new namespace lands in the catch-all shard.
"""
import collections
import json
import pathlib
import re
import runpy
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
CONFIG = json.loads((ROOT / "scripts" / "ci-shards.json").read_text(encoding="utf-8"))


def shards(project):
    cfg = {k: v for k, v in CONFIG[project].items() if not k.startswith("_")}
    return cfg


def clause(project, prefix):
    return f"FullyQualifiedName~{project}.{prefix}."


def splits(project, cfg_all=None):
    """{shard: {part: prefixes}} for the shards of a project that take several guards legs."""
    return (CONFIG if cfg_all is None else cfg_all).get("_guard_splits", {}).get(project, {})


def guard_shards(project, cfg_all=None):
    """The shard names the guards legs of a project take: a split shard's parts in its place."""
    cfg_all = CONFIG if cfg_all is None else cfg_all
    return [n for shard in shards_of(cfg_all, project)
            for n in splits(project, cfg_all).get(shard, {shard: None})]


def shard_filter(project, shard):
    if "," in shard:
        return "|".join(f"({shard_filter(project, name)})" for name in shard.split(","))
    for parent, parts in splits(project).items():
        if shard in parts:
            if parts[shard]:
                own = "(" + "|".join(clause(project, p) for p in parts[shard]) + ")"
            else:
                own = "&".join(clause(project, p).replace("~", "!~") for other in parts.values() for p in other)
            return f"{shard_filter(project, parent)}&{own}"
    if project not in CONFIG or shard not in shards(project):
        sys.exit(f"ci-shard: {project} has no shard '{shard}' in scripts/ci-shards.json")
    cfg = shards(project)
    names = list(cfg)
    earlier = [p for n in names[: names.index(shard)] for p in cfg[n]]
    mine = cfg[shard]
    parts = []
    if mine:
        parts.append("(" + "|".join(clause(project, p) for p in mine) + ")")
        skip = earlier
    else:
        skip = [p for n in names for p in cfg[n]]
    parts += [clause(project, p).replace("~", "!~") for p in skip]
    return "&".join(parts) if parts else "FullyQualifiedName~."


def shard_of(project, name, cfg=None):
    """The shard of a class, by its full name."""
    cfg = cfg or shards(project)
    rel = name[len(project) + 1:] + "."
    for name, prefixes in cfg.items():
        if any(rel.startswith(p + ".") for p in prefixes):
            return name
    return next(n for n, p in cfg.items() if not p)


def guard_legs(ci_text):
    """The `guards:` field of every leg of ci.yml: [(leg, projects, shard)]."""
    legs = []
    for leg, fields in re.findall(r"^ +- leg: (guards[\w-]*)\n((?: {12}.*\n)+)", ci_text, re.M):
        m = re.search(r"^ +guards: (.+)$", fields, re.M)
        words = m.group(1).split() if m else []
        projects, shard = [], None
        for i, w in enumerate(words):
            if w == "--project":
                projects.append(words[i + 1])
            elif w == "--shard":
                shard = words[i + 1]
        legs.append((leg, projects, shard))
    return legs


def guard_coverage_errors(ci_text, test_projects, cfg_all):
    """Why some guard test would run in no leg, or in two (the #6058 guard).

    A guard class is in a shard by its namespace (every namespace falls in exactly
    one shard of its project, checked above), so the classes of a project are all
    run when its legs together cover every shard of it, or one leg takes it whole.
    """
    errors = []
    legs = guard_legs(ci_text)
    if not legs:
        errors.append("ci.yml: no guards-* legs with a `guards:` field in bot-server-gate")
    runs = collections.defaultdict(list)  # project -> [(leg, shard or None)]
    for leg, projects, shard in legs:
        if shard and len(projects) != 1:
            errors.append(f"ci.yml leg {leg}: --shard needs exactly one --project")
        for project in projects:
            if project not in test_projects:
                errors.append(f"ci.yml leg {leg}: --project {project} is not a test project of the repository")
            runs[project] += [(leg, name) for name in (shard.split(",") if shard else [None])]
    for project in sorted(test_projects):
        where = runs.get(project, [])
        shard_names = guard_shards(project, cfg_all)
        if not where:
            errors.append(f"{project}: in no guards leg, so its guards run nowhere in CI")
        elif shard_names:
            if any(sh is None for _, sh in where) and len(where) > 1:
                errors.append(f"{project}: run whole by one leg and by another: {where}")
            elif all(sh is not None for _, sh in where):
                seen = [sh for _, sh in where]
                for sh in seen:
                    if sh not in shard_names:
                        errors.append(f"{project}: no shard '{sh}' in scripts/ci-shards.json (legs {where})")
                for sh in shard_names:
                    if seen.count(sh) != 1:
                        errors.append(f"{project}: shard '{sh}' is in {seen.count(sh)} guards legs, not 1")
        elif any(sh is not None for _, sh in where) or len(where) > 1:
            errors.append(f"{project}: has no shards but is in guards legs {where}")
    return errors


def shards_of(cfg_all, project):
    return {k: v for k, v in cfg_all.get(project, {}).items() if not k.startswith("_")}


def guard_coverage_self_test(ci_text, test_projects, cfg_all):
    """The coverage check against the real workflow, then against broken copies of it."""
    errors = guard_coverage_errors(ci_text, test_projects, cfg_all)
    if errors:
        return errors
    legs = guard_legs(ci_text)
    outputs = re.findall(r"^      (guards[\w-]+): \$\{\{ steps\.guards\.outputs\.\1 \}\}$", ci_text, re.M)
    if sorted(outputs) != sorted(leg for leg, _, _ in legs):
        errors.append("ci.yml: each guards leg needs its own success output in bot-server-gate")
    # Each mutation takes one leg's `guards:` field away or doubles it; each must be caught.
    for leg, projects, shard in legs:
        field = "guards: " + " ".join(
            [x for p in projects for x in ("--project", p)] + (["--shard", shard] if shard else []))
        if ci_text.count(field) != 1:
            errors.append(f"guards leg {leg}: its `{field}` line is not found once (check the field's spelling)")
            continue
        dropped = guard_coverage_errors(ci_text.replace(field, "guards: "), test_projects, cfg_all)
        if not dropped:
            errors.append(f"coverage check missed leg {leg} being emptied")
        doubled = guard_coverage_errors(ci_text.replace(field, field + " " + field.split(": ", 1)[1]), test_projects, cfg_all)
        if not doubled:
            errors.append(f"coverage check missed leg {leg} running its selection twice")
        if shard and "," in shard and not guard_coverage_errors(
                ci_text.replace(field, field.rpartition(",")[0]), test_projects, cfg_all):
            errors.append(f"coverage check missed leg {leg} losing one of its shards")
    return errors


API = "Majik.Core.Api.Tests"
CORE = "Majik.Core.Tests"
RUNS = {API: "api-tests", CORE: "core-tests"}  # the job that runs what no guards leg does
GUARDS_FILTER = 'filter="Category=Guard&($shard_filter)"'


def matches(expression, name, categories):
    """Whether a `dotnet test --filter` expression selects a test: the operators ci.yml uses."""
    tokens = re.findall(r"[()&|]|[^()&|]+", expression)

    def either():
        value = both()
        while tokens and tokens[0] == "|":
            tokens.pop(0)
            value = both() or value
        return value

    def both():
        value = term()
        while tokens and tokens[0] == "&":
            tokens.pop(0)
            value = term() and value
        return value

    def term():
        token = tokens.pop(0)
        if token == "(":
            value = either()
            tokens.pop(0)
            return value
        field, op, wanted = re.fullmatch(r"(\w+)(!=|!~|=|~)(.*)", token).groups()
        if field == "Category":
            found = wanted in categories
        elif field == "FullyQualifiedName":
            found = wanted in name + ".Test"
        else:
            raise ValueError(f"ci-shard: cannot read the filter term {token}")
        return found != op.startswith("!")

    return either()


def run_errors(project, ci_text, slot_text, classes):
    """Why some Api or Core test would run in no job, in two, or in the wrong configuration.

    A guard test (Category=Guard) runs in one guards leg and nowhere else;
    every other test runs in one shard of the project's job and nowhere else
    (a filter without a shard, Core's scanner step, is not one of these). Checked for
    every class, as a guard and as not one, with and without another category.
    """
    body = dict(re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", ci_text, re.M)).get(RUNS[project], "")
    release = [f for f in re.findall(r'--filter "([^"]+)"', body) if f != "Category=Scanner"]
    legs = [(leg, shard) for leg, projects, shard in guard_legs(ci_text) if project in projects]
    if not release:
        return [f"ci.yml: the {RUNS[project]} job has no test step with a filter"]
    if GUARDS_FILTER not in slot_text:
        return [f"tools/test-slot.sh: the guards of a shard are no longer selected by `{GUARDS_FILTER}`"]
    selections = []  # (job, the shard it takes, its filter)
    for text in release:
        selections += [(f"{RUNS[project]} ({n})", text.replace("$SHARD_FILTER", shard_filter(project, n))) for n in shards(project)]
    for leg, shard in legs:
        selections.append((leg, f"Category=Guard&({shard_filter(project, shard)})" if shard else "Category=Guard"))
    errors = []
    for guard in (True, False):
        for other in ((), ("DeckCoverage",)):
            categories = set(other) | ({"Guard"} if guard else set())
            wrong = []
            for name in sorted(classes):
                ran = [job for job, text in selections if matches(text, name, categories)]
                if len(ran) != 1 or ran[0].startswith("guards-") != guard:
                    wrong.append(f"{name} runs in {ran or 'no job'}")
            if wrong:
                kind = " and ".join(sorted(categories)) or "no category"
                errors.append(f"ci.yml: {len(wrong)} {project} classes with {kind} run in the wrong jobs, e.g. {wrong[0]}")
    return errors


def run_self_test(project, ci_text, slot_text, classes):
    errors = run_errors(project, ci_text, slot_text, classes)
    if errors:
        return errors
    # Each mutation loses a test or runs it twice; each must be caught.
    scanner = "(Category!=Scanner)&" if project == CORE else ""
    release = f'--filter "{scanner}(Category!=Guard)&($SHARD_FILTER)"'
    for why, new in (("running the guards too", f'--filter "{scanner}($SHARD_FILTER)"'),
                     ("leaving out a category no leg runs",
                      f'--filter "{scanner}(Category!=Guard)&(Category!=DeckCoverage)&($SHARD_FILTER)"'),
                     ("running a second test step", release + "\n            " + release)):
        if ci_text.count(release) != 1 or not run_errors(project, ci_text.replace(release, new), slot_text, classes):
            errors.append(f"run check missed the {RUNS[project]} legs {why}")
    return errors


def skipped_guard_errors(sources):
    """Files of Api or Core tests with a guard that also holds an [OptimizedBuildFact].

    That fact is skipped where DEBUG is defined, and CI runs their guard classes
    only in Debug, so a guard test with it would run nowhere. `sources` is
    [(file name, text)].
    """
    return [f"{name}: [OptimizedBuildFact] is skipped in the Debug guards legs, the only CI run of their "
            "guard classes; move the test to a class with no Guard trait"
            for name, text in sources
            if re.search(r'"Category",\s*"Guard"', text) and re.search(r"\[\s*OptimizedBuildFact\b", text)]


ANALYZED_LEGS = "MajikSkipAnalyzers: ${{ matrix.leg != 'guards-other' }}"
TEST_ONLY_JOBS = ("core-tests", "api-tests", "full-game-gate")


# The one analyzed build is Debug, so a branch that only a Release build compiles
# is analyzed by nothing. Such a branch holds a literal and nothing else.
NOT_DEBUG = re.compile(r"!\s*\(*\s*DEBUG\b|\bRELEASE\b|\bDEBUG\s*(?:==\s*false|!=\s*true)")
LITERAL_LINE = re.compile(r'''\s*(?:(?:return\s+)?(?:true|false|\d+|"[^"\\]*")\s*;)?\s*(?://.*)?''')


def release_only_errors(sources):
    errors = []
    for name, text in sources:
        branches = []  # per open #if: [this branch is Release only, an earlier one took Debug]
        for number, line in enumerate(text.splitlines(), 1):
            found = re.match(r"\s*#\s*(if|elif|else|endif)\b([^/]*)", line)
            if not found:
                if any(only for only, _ in branches) and not LITERAL_LINE.fullmatch(line):
                    errors.append(f"{name}:{number}: only a Release build compiles this, and no Release build "
                                  "is analyzed: write it so that Debug compiles it too, or leave a literal")
                continue
            word, condition = found.groups()
            if word == "endif":
                del branches[-1:]
                continue
            if word == "if":
                branches.append([False, False])
            if branches:
                not_debug = bool(NOT_DEBUG.search(condition))
                _, took_debug = branches[-1]
                branches[-1] = [not_debug or took_debug,
                                took_debug or (not not_debug and re.search(r"\bDEBUG\b", condition) is not None)]
    return errors


def release_only_self_test():
    """The literals pass; a call in any form of a Release-only branch does not."""
    for code, bad in (("#if DEBUG\nX();\n#else\n    return true; // why\n#endif", False),
                      ("#if DEBUG\nX();\n#else\n\"Release\";\n#endif\nX();", False),
                      ("#if !DEBUG\nX();\n#else\nY();\n#endif", True),
                      ("#if DEBUG\n#else\nX();\n#endif", True),
                      ("#if DEBUG\n#elif NET\nX();\n#endif", True),
                      ("#if RELEASE\nX();\n#endif", True),
                      ("#if !DEBUG\n#else\nX();\n#endif", False),
                      ("#if DEBUG\n#if NET\n#else\nX();\n#endif\n#endif", False)):
        if bool(release_only_errors([("C.cs", code)])) != bad:
            return [f"the check for code only a Release build compiles misreads {code!r}"]
    projects = [p.parent for p in ROOT.glob("*/*.csproj")]
    return release_only_errors(
        (f.relative_to(ROOT).as_posix(), f.read_text(encoding="utf-8", errors="replace"))
        for project in projects for f in project.rglob("*.cs") if not {"obj", "bin"} & set(f.parts))


def analyzer_errors(ci_text):
    """Why CI might no longer analyze the whole solution (Directory.Build.props).

    The Release leg compiles the solution. The Debug guards-other leg
    compiles it with analyzers and checks its banned-API reports.
    """
    errors = []
    for job, body in re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", ci_text, re.M):
        for line in re.findall(r"^ *(MajikSkipAnalyzers: .*?)(?: #.*)?$", body, re.M):
            if not (job == "bot-server-gate" and line == ANALYZED_LEGS
                    or job in TEST_ONLY_JOBS and line == "MajikSkipAnalyzers: 'true'"):
                errors.append(f"ci.yml: job {job} may not set `{line}`")
    if re.search(r"^  MajikSkipAnalyzers:|MajikSkipAnalyzers=", ci_text, re.M):
        errors.append("ci.yml: MajikSkipAnalyzers is set for a job, never for the workflow or a command")
    if ci_text.count("dotnet build Majik.sln --configuration Release") != 1 or ANALYZED_LEGS not in ci_text:
        errors.append("ci.yml: bot-server-gate must compile the solution in Release and enable analyzers in guards-other")
    # Debug-only code is analyzed by this leg alone.
    if not re.search(r"^ +- leg: guards-other\n(?: {12}.*\n)*? +build: Majik\.sln$", ci_text, re.M):
        errors.append("ci.yml: the bot-server-gate `guards-other` leg must build the solution")
    if not all(required in ci_text for required in (
            'if [[ $leg == guards-other ]]; then report+=(-p:BannedApiReport=true); fi',
            'dotnet build "$project" --configuration Debug -p:Optimize=true "${report[@]}"',
            'banned-api-baseline.py --check --require-all || banned=1',
            'exit $banned')):
        errors.append("ci.yml: guards-other must produce and check the whole solution's banned-API reports")
    return errors


def analyzer_self_test(ci_text):
    errors = analyzer_errors(ci_text)
    if errors:
        return errors
    for why, old, new in (("guards-other skipping analyzers", ANALYZED_LEGS, "MajikSkipAnalyzers: 'true'"),
                          ("no Release solution compile", "dotnet build Majik.sln --configuration Release", ""),
                          ("no banned-API report", "report+=(-p:BannedApiReport=true)", ":"),
                          ("a missing report allowed", "--check --require-all || banned=1", "--check || banned=1"),
                          ("a failed banned-API check forgotten", "exit $banned", "exit 0"),
                          ("guards-other building less than the solution", "build: Majik.sln\n",
                           "build: Majik.Bot.Tests/Majik.Bot.Tests.csproj\n"),
                          ("another job skipping them", "  build-test:\n", "  build-test:\n      MajikSkipAnalyzers: 'true'\n")):
        if not analyzer_errors(ci_text.replace(old, new)):
            errors.append(f"analyzer check missed {why}")
    return errors


def windows_parts(text):
    """The `part: [..]` matrix of the windows-slots job."""
    matrix = re.search(r"^        part: \[([^\]]+)\]$", text, re.M)
    return matrix.group(1).split(", ") if matrix else []


def matrix_results_errors(ci_text):
    """Every matrix leg must report its own success to build-test."""
    jobs = dict(re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", ci_text, re.M))
    errors = []
    for job, project, result in (("script-suites", None, "SCRIPT_RESULTS"),
                                 ("windows-slots", None, "WINDOWS_RESULTS"),
                                 ("core-tests", "Majik.Core.Tests", "CORE_RESULTS"),
                                 ("api-tests", "Majik.Core.Api.Tests", "API_RESULTS"),
                                 ("bot-server-gate", None, "BOT_SERVER_RESULTS")):
        body = jobs.get(job, "")
        if project:
            matrix = re.search(r"^        shard: \[([^\]]+)\]$", body, re.M)
            legs = matrix.group(1).split(", ") if matrix else []
            if sorted(legs) != sorted(shards(project)):
                errors.append(f"ci.yml: {job} matrix does not match the shards of {project}")
        elif job == "windows-slots":
            legs = [f"{job}-{part}" for part in windows_parts(body)]
        else:
            legs = re.findall(r"^          - leg: ([\w-]+)$", body, re.M)
        declared = re.findall(r"^      ([\w-]+): \$\{\{ steps\.(?:passed|guards)\.outputs\.\1 \}\}$", body, re.M)
        if not legs or sorted(legs) != sorted(declared) or len(set(legs)) != len(legs):
            errors.append(f"ci.yml: {job} needs one success output for every matrix leg")
        build_test = jobs.get("build-test", "")
        expected = re.search(rf'all_passed "\${result}" (\d+)\b', build_test)
        if (f"{result}: ${{{{ toJSON(needs.{job}.outputs) }}}}" not in build_test
                or not expected or int(expected.group(1)) != len(legs)):
            errors.append(f"ci.yml: build-test must require success from each of the {len(legs)} {job} legs (#6111)")
    return errors


def suite_part_errors(ci_text, suite_text):
    """Each part of tools/test-slot.tests.ps1 has its own CI leg, so no half is left unrun."""
    declared = re.search(r"^param\(\[ValidateSet\('all', ([^)]+)\)\]\[string\] \$Part", suite_text, re.M)
    parts = re.findall(r"\w+", declared.group(1)) if declared else []
    errors = []
    if not parts or sorted(windows_parts(ci_text)) != sorted(parts):
        errors.append("ci.yml: each part of tools/test-slot.tests.ps1 needs one windows-slots leg (`part:`)")
    if "tools/test-slot.tests.ps1 -Part ${{ matrix.part }}\n" not in ci_text:
        errors.append("ci.yml: the test-slot suite must be given its leg's part")
    return errors


def timeout_errors(name, text):
    """Check this repository's two-space workflow layout. Fail on an unreadable jobs block."""
    jobs = re.split(r"^jobs:[ \t]*(?:#.*)?$", text, maxsplit=1, flags=re.M)
    if len(jobs) < 2:
        return [f"{name}: no jobs block found"]
    body = re.split(r"^[^\s#]", jobs[1], maxsplit=1, flags=re.M)[0]
    parts = re.split(r"^  ([^\s#].*)$", body, flags=re.M)
    if len(parts) < 3:
        return [f"{name}: no jobs found under jobs:"]
    # A reusable workflow call has no runner of its own. A step's timeout or
    # action is nested deeper and cannot supply either job-level key.
    errors = []
    for header, lines in zip(parts[1::2], parts[2::2]):
        job = header.split(":", 1)[0]
        if not re.search(r"^    (?:timeout-minutes|uses):[ \t]+[^\s#]", lines, re.M):
            errors.append(f"{name} job {job}: missing timeout-minutes")
        elif re.search(r"^    timeout-minutes:.*matrix\.limit\b", lines, re.M):
            # An expression on the job is no limit for a leg missing its value.
            # Check every declared leg against the reader the watcher uses.
            reader = runpy.run_path(str(ROOT / "scripts" / "ci-slow-legs.py"))
            limits = reader["leg_limits"](text)
            legs = re.findall(r"^          - leg: ([\w-]+)$", lines, re.M)
            if not legs:
                errors.append(f"{name} job {job}: no legs found for matrix.limit")
            for leg in legs:
                if not reader["limit_of"](limits, f"{job} ({leg})"):
                    errors.append(f"{name} job {job} ({leg}): missing matrix.limit")
    return errors


def timeout_self_test():
    sample = ("on: push\njobs:\n  one:\n    timeout-minutes: 5\n    steps: []\n"
              "  # a comment\n  two:\n    steps:\n      - uses: actions/checkout@v7\n        timeout-minutes: 1\n"
              "  three:\n    uses: ./.github/workflows/x.yml\n")
    found = timeout_errors("x.yml", sample)
    if len(found) != 1 or "job two" not in found[0]:
        return [f"the timeout check must name job two alone, not {found}"]
    matrix = ("on: workflow_call\njobs:\n  test:\n    timeout-minutes: ${{ matrix.limit }}\n"
              "    strategy:\n      matrix:\n        include:\n"
              "          - leg: fast\n            limit: 5\n          - leg: slow\n            limit: 20\n")
    found = timeout_errors("called.yml", matrix.replace("            limit: 5\n", ""))
    if timeout_errors("called.yml", matrix) or len(found) != 1 or "fast" not in found[0]:
        return [f"the timeout check must catch a missing matrix limit on fast alone, got {found}"]
    return []


def self_test():
    errors = timeout_self_test()
    for path in sorted((ROOT / ".github" / "workflows").glob("*.y*ml")):
        errors += timeout_errors(path.name, path.read_text(encoding="utf-8"))
    found = {}  # project -> the full names of its classes
    for project in [k for k in CONFIG if not k.startswith("_")]:
        cfg = shards(project)
        empty = [n for n, p in cfg.items() if not p]
        if len(empty) != 1 or list(cfg)[-1] != empty[0]:
            errors.append(f"{project}: exactly one catch-all shard (empty list), and it must be last")
        classes = set()
        sources = []
        for f in (ROOT / project).rglob("*.cs"):
            if "obj" in f.parts or "bin" in f.parts:
                continue
            text = f.read_text(encoding="utf-8", errors="replace")
            sources.append((f.relative_to(ROOT).as_posix(), text))
            m = re.search(r"^namespace\s+([\w.]+)", text, re.M)
            if m:
                declared = re.findall(r"^[\w ]*\b(?:class|record)\s+(\w+)", text, re.M)
                classes.update(f"{m.group(1)}.{name}" for name in declared)
        found[project] = classes
        if project in RUNS:
            errors += skipped_guard_errors(sources)
        used = {n: 0 for n in cfg}
        for name in classes:
            used[shard_of(project, name, cfg)] += 1
        for parent, parts in splits(project).items():
            catch_all = [n for n, p in parts.items() if not p]
            if parent not in cfg or len(catch_all) != 1 or list(parts)[-1] != catch_all[0]:
                errors.append(f"{project}: the split of '{parent}' needs that shard and one catch-all part, last")
                continue
            own = [x for x in classes if shard_of(project, x, cfg) == parent]
            for n, prefixes in parts.items():
                for p in prefixes:
                    if not any((x + ".").startswith(f"{project}.{p}.") for x in own):
                        errors.append(f"{project}: prefix '{p}' of part '{n}' takes no test class of '{parent}'")
        for n, c in used.items():
            if c == 0:
                errors.append(f"{project}: shard '{n}' matches no test class")
        for n, prefixes in cfg.items():
            for p in prefixes:
                # A prefix an earlier shard already covers would move nothing.
                if not any((x + ".").startswith(f"{project}.{p}.") and shard_of(project, x, cfg) == n for x in classes):
                    errors.append(f"{project}: prefix '{p}' of shard '{n}' takes no test class")
        print(f"{project}: " + ", ".join(f"{n}={c} classes" for n, c in used.items()))
    for name, required in (("ci.yml", ("script-suites", "windows-slots", "full-game-gate", "core-tests", "api-tests", "bot-server-gate")), ("client-contract.yml", ("client-contract",))):
        ci = (ROOT / ".github" / "workflows" / name).read_text(encoding="utf-8")
        for job, body in re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", ci, re.M):
            limit = re.search(r"^    timeout-minutes: (.+)$", body, re.M)
            env = re.search(r"^      JOB_LIMIT_MIN: (.+)$", body, re.M)
            if env and (not limit or limit.group(1) != env.group(1)):
                errors.append(f"{name} job {job}: JOB_LIMIT_MIN {env.group(1)} differs from timeout-minutes")
            if limit and not env and job in required:
                errors.append(f"{name} job {job}: no JOB_LIMIT_MIN")
    ci = (ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")
    # The projects tools/test-slot.sh --guards visits: its glob `*.Tests*/*.csproj` (case-sensitive).
    test_projects = {
        path.parent.name for path in ROOT.glob("*.Tests*/*.csproj")
        if ".Tests" in path.parent.name and path.suffix == ".csproj"
        and not path.parent.name.startswith(".") and not path.name.startswith(".")
    }
    errors += guard_coverage_self_test(ci, test_projects, CONFIG)
    slot = (ROOT / "tools" / "test-slot.sh").read_text(encoding="utf-8")
    for project in RUNS:
        errors += run_self_test(project, ci, slot, found[project])
    errors += matrix_results_errors(ci)
    errors += analyzer_self_test(ci)
    errors += release_only_self_test()
    guarded = '[Trait("Category", "Guard")]\nclass C\n{\n    [OptimizedBuildFact]\n    void T() {}\n}\n'
    if not skipped_guard_errors([("C.cs", guarded)]) or skipped_guard_errors([("C.cs", guarded.replace("Guard", "Other"))]):
        errors.append("the check for a guard test skipped in Debug does not tell a guard from another class")
    suite = (ROOT / "tools" / "test-slot.tests.ps1").read_text(encoding="utf-8")
    errors += suite_part_errors(ci, suite)
    # Each mutation loses a part or its argument; each must be caught.
    for old, new in (("        part: [1, 2]\n", "        part: [1]\n"),
                     (" -Part ${{ matrix.part }}", "")):
        if not suite_part_errors(ci.replace(old, new), suite):
            errors.append(f"suite part check missed `{old.strip()}` being lost")
    print("guards legs: " + ", ".join(f"{leg}={'+'.join(p)}{':' + sh if sh else ''}" for leg, p, sh in guard_legs(ci)))
    if errors:
        print("\n".join(errors))
        return 1
    return 0


if __name__ == "__main__":
    if sys.argv[1:] == ["--self-test"]:
        sys.exit(self_test())
    if len(sys.argv) == 4 and sys.argv[1] == "filter":
        print(shard_filter(sys.argv[2], sys.argv[3]))
        sys.exit(0)
    print(__doc__)
    sys.exit(2)
