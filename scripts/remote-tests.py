#!/usr/bin/env python3
"""Test selections on GitHub's runners instead of this machine.

  remote-tests.py payload <out.json> <request id> <commit> <base> [client args]
                  client: turn a `-- dotnet test ...` command (tools/test-remote.sh)
                  into the inputs of .github/workflows/remote-tests.yml
  remote-tests.py check [client args]     client: the same parse, nothing written
  remote-tests.py run                     runner: build and test one selection
  remote-tests.py report <payload.json> <dir> <conclusion>
                                          client: print the downloaded results
  remote-tests.py --self-test

`run` takes everything from the environment (SELECTIONS, INDEX, SLOT, RESULT_DIR,
JOB_START, JOB_LIMIT_MIN), so no input of the workflow is ever part of a shell line.
"""
import base64
import gzip
import hashlib
import json
import os
import pathlib
import re
import shlex
import shutil
import signal
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent

# Concurrent remote test jobs in the whole repository: the numbered concurrency
# groups of remote-tests.yml. The organization runs 60 standard jobs at once (Team
# plan) and one CI run of a pull request takes up to 25 (ci.yml's 23 parallel
# jobs, dco and client-contract), so 8 leaves room for two CI runs.
SLOTS = 8
MAX_SELECTIONS = 20
# workflow_dispatch refuses a larger payload of inputs.
MAX_INPUT = 65535
# Characters of one test's message kept in the summary.
MESSAGE_LINES = 12
MAX_FAILURES = 50

PROJECT_RE = re.compile(r"Majik\.[A-Za-z0-9_.]*Tests[A-Za-z0-9_.]*")
# The projects whose unfiltered run is refused without --full, as test-slot does.
NEEDS_FILTER = ("Majik.Core.Tests", "Majik.Core.Api.Tests")
CONFIGURATIONS = ("Debug", "Release")


class Problem(Exception):
    pass


# ---- the command line -------------------------------------------------------------


def project_name(word):
    """`Majik.Core.Tests`, its folder or its csproj, as test-slot takes them."""
    parts = [p for p in word.replace("\\", "/").split("/") if p not in ("", ".")]
    if parts and parts[-1].endswith(".csproj"):
        name = parts[-1][: -len(".csproj")]
        parts = parts[:-1]
        if parts and parts[-1] != name:
            raise Problem(f"not a test project of this repository: {word}")
    else:
        name = parts[-1] if parts else ""
    if not PROJECT_RE.fullmatch(name):
        raise Problem(f"not a test project of this repository: {word}")
    return name


def dotnet_test(words):
    """One selection from the words after `--`."""
    if words[:2] != ["dotnet", "test"]:
        raise Problem("the command after -- must be `dotnet test <project> ...`")
    project, filters, configuration = None, [], "Release"
    allocation_stress = False
    rest = words[2:]
    while rest:
        word = rest.pop(0)
        option, equals, value = word.partition("=")
        if option in ("--filter", "--configuration", "-c"):
            if not equals:
                if not rest:
                    raise Problem(f"{option} needs a value")
                value = rest.pop(0)
            if option == "--filter":
                filters.append(value)
            else:
                configuration = value
        elif word == "--allocation-stress":
            allocation_stress = True
        elif word in ("--no-build", "--nologo", "--no-restore"):
            pass  # the runner always builds what it checked out
        elif word.startswith("-"):
            raise Problem(f"{word} is not supported remotely: use --filter, --configuration or --allocation-stress")
        elif project is None:
            project = project_name(word)
        else:
            raise Problem(f"one project for each selection: {project} and {word}")
    if project is None:
        raise Problem("name one test project: a remote selection is never solution-wide")
    if len(filters) > 1:
        raise Problem("give one --filter")
    if configuration not in CONFIGURATIONS:
        raise Problem("--configuration is Debug or Release")
    if allocation_stress and (not filters or not filters[0]):
        raise Problem("--allocation-stress requires a narrow --filter")
    result = {"project": project, "filter": filters[0] if filters else "", "configuration": configuration}
    if allocation_stress:
        result["allocation_stress"] = True
    return result


def covering_lines(text, local):
    """The selections of the lines tools/covering-tests.sh prints. A line that runs no dotnet at all
    (tools/card-guards.sh) is added to local: it is named, to be run on this machine."""
    selections = []
    for line in text.splitlines():
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        try:
            words = shlex.split(line)
        except ValueError as error:
            raise Problem(f"cannot read the line `{line[:80]}`: {error}")
        if not any("dotnet" in word for word in words):
            local.append(line.strip())
            continue
        if "--" not in words:
            raise Problem(f"not a `... -- dotnet test` line: {line[:80]}")
        selections.append(dotnet_test(words[words.index("--") + 1:]))
    return selections


def shard_filter(project, shard):
    process = subprocess.run([sys.executable, str(ROOT / "scripts" / "ci-shard.py"), "filter", project, shard],
                             capture_output=True, text=True)
    if process.returncode != 0:
        raise Problem(process.stderr.strip() or f"no shard {shard} of {project}")
    return process.stdout.strip()


def parse(arguments, stdin=sys.stdin, local=None):
    """(selections, client timeout in seconds) of tools/test-remote.sh's arguments. The --lines lines
    that do not run remotely are added to local."""
    local = [] if local is None else local
    selections, shards, full, lines, command = [], [], None, [], None
    timeout = 90 * 60
    rest = list(arguments)
    while rest:
        word = rest.pop(0)
        if word == "--":
            command = rest
            break
        option = word.lower().lstrip("-")
        if option in ("timeout", "full", "lines", "shard"):
            if not rest:
                raise Problem(f"{word} needs a value")
            value = rest.pop(0)
            if option == "timeout":
                match = re.fullmatch(r"(\d+)([smh]?)", value)
                if not match or int(match.group(1)) == 0:
                    raise Problem("-Timeout is <n>[s|m|h]")
                timeout = int(match.group(1)) * {"s": 1, "m": 60, "h": 3600, "": 1}[match.group(2)]
            elif option == "full":
                full = value
            elif option == "shard":
                shards.append(value)
            else:
                text = stdin.read() if value == "-" else pathlib.Path(value).read_text(encoding="utf-8")
                lines += covering_lines(text, local)
        else:
            raise Problem(f"unknown option {word} (is `--` missing before dotnet?)")
    if command is not None:
        selection = dotnet_test(list(command))
        if shards:
            for shard in shards:
                clause = shard_filter(selection["project"], shard)
                if selection["filter"]:
                    clause = f"({selection['filter']})&({clause})"
                selections.append({**selection, "filter": clause})
        else:
            selections.append(selection)
    elif shards:
        raise Problem("--shard needs `-- dotnet test <project>`")
    selections += lines
    if not selections:
        raise Problem("nothing to run: give `-- dotnet test <project> --filter \"...\"` or --lines <file|->")
    if len(selections) > MAX_SELECTIONS:
        raise Problem(f"{len(selections)} selections; at most {MAX_SELECTIONS} in one run")
    for selection in selections:
        if not selection["filter"] and selection["project"] in NEEDS_FILTER and full is None:
            raise Problem(f"{selection['project']} without --filter is the whole project: "
                          "pass --full \"<reason>\" before -- if that is what you want")
    return selections, timeout


# ---- the workflow's inputs ----------------------------------------------------------


def encode(selections):
    data = json.dumps(selections, separators=(",", ":")).encode("utf-8")
    return base64.b64encode(gzip.compress(data, mtime=0)).decode("ascii")


def decode(text):
    return json.loads(gzip.decompress(base64.b64decode(text, validate=True)))


def inputs(selections, request_id, commit, base):
    # Consecutive slots from a start the request chooses: the jobs of one run do
    # not wait for each other, and runs spread over the slots.
    start = int(hashlib.sha256(request_id.encode()).hexdigest(), 16)
    matrix = [{"index": i, "project": s["project"], "slot": (start + i) % SLOTS}
              for i, s in enumerate(selections)]
    result = {"request_id": request_id, "sha": commit, "base": base,
              "selections": encode(selections), "matrix": json.dumps(matrix, separators=(",", ":"))}
    size = len(json.dumps(result))
    if size > MAX_INPUT:
        raise Problem(f"the selections are {size} characters as workflow inputs, over GitHub's {MAX_INPUT}: "
                      "run them in two calls")
    return result


# ---- on the runner ------------------------------------------------------------------


def run_logged(command, log, deadline):
    """Run, copying the output to the job log and to `log`. Returns the status, 124 at the deadline."""
    print("$ " + " ".join(shlex.quote(c) for c in command)[:2000], flush=True)
    with open(log, "a", encoding="utf-8", errors="replace") as sink:
        process = subprocess.Popen(command, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                   start_new_session=True)
        timed_out = []

        def stop():
            timed_out.append(True)
            try:
                os.killpg(process.pid, signal.SIGKILL)
            except (AttributeError, ProcessLookupError):
                process.kill()

        import threading
        timer = threading.Timer(max(1.0, deadline - time.time()), stop)
        timer.start()
        try:
            for raw in process.stdout:
                line = raw.decode("utf-8", "replace")
                sys.stdout.write(line)
                sink.write(line)
            status = process.wait()
        finally:
            timer.cancel()
    return 124 if timed_out else status


def read_trx(folder):
    """(counts, failures) of every trx file in a folder."""
    counts = {"passed": 0, "failed": 0, "skipped": 0}
    failures = []
    for path in sorted(pathlib.Path(folder).rglob("*.trx")):
        for result in ET.parse(path).getroot().iter():
            if not result.tag.endswith("}UnitTestResult"):
                continue
            outcome = result.get("outcome", "")
            if outcome == "Passed":
                counts["passed"] += 1
            elif outcome == "NotExecuted":
                counts["skipped"] += 1
            else:
                counts["failed"] += 1
                message = next((e.text or "" for e in result.iter() if e.tag.endswith("}Message")), "")
                failures.append({"name": result.get("testName", "?"), "message": message.strip()})
    return counts, failures


def verdict(build_status, test_status, counts):
    """(exit code, why) of one selection."""
    total = sum(counts.values())
    if build_status == 124 or test_status == 124:
        return 124, "TIMED OUT: stopped at the job's time limit, which is not a pass"
    if build_status != 0:
        return 1, "BUILD FAILED"
    if counts["failed"]:
        return 1, "failed"
    if test_status != 0:
        return 1, f"the test run failed (dotnet test exit {test_status}) with no failed test: a crash or an abort"
    if total == 0:
        return 1, "NO TEST MATCHED the filter, which is not a pass"
    if not counts["passed"]:
        return 1, "NO TEST RAN: every match was skipped, which is not a pass"
    return 0, "passed"


def run_selection():
    result_dir = pathlib.Path(os.environ["RESULT_DIR"])
    result_dir.mkdir(parents=True, exist_ok=True)
    slot, index = os.environ["SLOT"], os.environ["INDEX"]
    if not slot.isdigit() or int(slot) >= SLOTS or not index.isdigit():
        raise Problem("the matrix is not one tools/test-remote.sh makes (index or slot)")
    index = int(index)
    selection = decode(os.environ["SELECTIONS"])[index]
    project = project_name(selection["project"])
    csproj = f"{project}/{project}.csproj"
    if not (ROOT / csproj).is_file():
        raise Problem(f"no test project {csproj} at this commit")
    configuration = selection["configuration"]
    if configuration not in CONFIGURATIONS:
        raise Problem("--configuration is Debug or Release")
    # Two minutes before the job limit, so the summary and the artifact are still written.
    deadline = float(os.environ["JOB_START"]) + int(os.environ["JOB_LIMIT_MIN"]) * 60 - 120
    log = result_dir / "test.log"
    trx = result_dir / "trx"

    started = time.time()
    build = run_logged(["dotnet", "build", csproj, "--configuration", configuration, "--nologo"], log, deadline)
    built = time.time()
    test = None
    completed = 0
    repeats = 20 if selection.get("allocation_stress") else 1
    fallback_log = result_dir / "allocation-fallbacks.txt"
    timing_log = result_dir / "allocation-timing.tsv"
    if repeats > 1:
        os.environ["MAJIK_ALLOCATION_PRESSURE"] = "1"
        os.environ["MAJIK_ALLOCATION_FALLBACK_OUT"] = str(fallback_log)
        os.environ["MAJIK_ALLOCATION_TIMING_OUT"] = str(timing_log)
    if build == 0:
        command = ["dotnet", "test", csproj, "--no-build", "--nologo", "--configuration", configuration,
                   "--logger", "trx", "--logger", "console;verbosity=normal",
                   "--blame-hang", "--blame-hang-timeout", "420s", "--blame-hang-dump-type", "none"]
        if selection["filter"]:
            command += ["--filter", selection["filter"]]
        for iteration in range(1, repeats + 1):
            if repeats > 1:
                print(f"Allocation pressure run {iteration}/{repeats}", flush=True)
            run_trx = trx / str(iteration)
            test = run_logged(command + ["--results-directory", str(run_trx)], log, deadline)
            run_counts, _ = read_trx(run_trx)
            code, why = verdict(build, test, run_counts)
            if code:
                break
            completed += 1
    counts, failures = read_trx(trx)
    if build != 0:
        code, why = verdict(build, test, counts)
    errors = []
    if code and not failures and (build or test):  # nothing to add to "no test matched"
        text = log.read_text(encoding="utf-8", errors="replace").splitlines()
        errors = list(dict.fromkeys(l.strip() for l in text if re.search(r": error |^error |Test Run Aborted", l)))[:20]
        errors = errors or text[-30:]
    fallbacks = sorted(set(fallback_log.read_text(encoding="utf-8").splitlines())) if fallback_log.exists() else []
    timings = {}
    if timing_log.exists():
        for row in timing_log.read_text(encoding="utf-8").splitlines():
            elapsed, label = row.split("\t", 1)
            timings[label] = max(timings.get(label, 0), float(elapsed))
    longest = sorted(timings.items(), key=lambda item: item[1], reverse=True)[:10]
    result = {"index": index, "project": project, "code": code, "why": why, **counts,
              "failures": failures[:MAX_FAILURES], "errors": errors,
              "repeats": repeats, "completed": completed,
              "allocation_fallbacks": fallbacks,
              "allocation_timings": longest,
              "build_seconds": int(built - started), "test_seconds": int(time.time() - built)}
    (result_dir / "result.json").write_text(json.dumps(result), encoding="utf-8")
    summary = "\n".join(render(result))
    (result_dir / "summary.txt").write_text(summary + "\n", encoding="utf-8")
    if os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as sink:
            sink.write("```\n" + summary.replace("```", "` ` `") + "\n```\n")
    print(summary)
    if code == 0:  # the log and the trx are kept for failures only
        log.unlink(missing_ok=True)
        shutil.rmtree(trx, ignore_errors=True)
    return code


# ---- the results ------------------------------------------------------------------


def clean(text):
    """Test names and messages are printed on a terminal: drop control characters."""
    return re.sub(r"[\x00-\x08\x0b-\x1f\x7f]", "", text)


def render(result):
    lines = []
    for failure in result["failures"]:
        lines.append(f"  Failed {clean(failure['name'])}")
        message = clean(failure["message"]).splitlines()
        lines += [f"    {m}" for m in message[:MESSAGE_LINES]]
        if len(message) > MESSAGE_LINES:
            lines.append(f"    ... {len(message) - MESSAGE_LINES} more lines in the run's trx")
    hidden = result["failed"] - len(result["failures"])
    if hidden > 0:
        lines.append(f"  ... and {hidden} more failed tests in the run's trx")
    lines += [f"  {clean(e)}" for e in result["errors"]]
    head = "Passed!" if result["code"] == 0 else "Failed!"
    total = result["passed"] + result["failed"] + result["skipped"]
    lines.append(f"{head}  - Failed: {result['failed']}, Passed: {result['passed']}, "
                 f"Skipped: {result['skipped']}, Total: {total} - {result['project']} "
                 f"(build {result['build_seconds']}s, test {result['test_seconds']}s)")
    if result.get("repeats", 1) > 1:
        lines.append(f"  Green allocation pressure runs: {result['completed']}/{result['repeats']}")
        lines.extend(f"  Disturbed upper bound: {clean(name)}" for name in result.get("allocation_fallbacks", []))
        lines.extend(f"  Allocation pass: {elapsed:.3f} ms {clean(name)}"
                     for name, elapsed in result.get("allocation_timings", []))
    if result["code"] and result["why"] != "failed":
        lines.append(f"  {result['why']}")
    return lines


def report(payload, folder, conclusion):
    """(exit code, lines). Nothing but a result for every selection and a successful run passes."""
    selections = decode(payload["selections"])
    results = {}
    for path in pathlib.Path(folder).rglob("result.json"):
        result = json.loads(path.read_text(encoding="utf-8"))
        results[result["index"]] = result
    lines, codes = [], []
    for index, selection in enumerate(selections):
        if index not in results:
            lines.append(f"NOT PASSED - no result for selection {index + 1} ({selection['project']}): "
                         "its job was cancelled, timed out or failed before the tests")
            codes.append(124 if conclusion == "timed_out" else 1)
            continue
        lines += render(results[index])
        codes.append(results[index]["code"])
    failed = [c for c in codes if c]
    code = (124 if set(failed) == {124} else 1) if failed else 0
    if not failed and conclusion != "success":
        lines.append(f"NOT PASSED - the run concluded '{conclusion}' although every selection reported a pass")
        code = 1
    return code, lines


# ---- self-test ----------------------------------------------------------------------


def self_test():
    import io
    import tempfile
    failures = []

    def check(what, ok):
        print(("ok   " if ok else "FAIL ") + what)
        if not ok:
            failures.append(what)

    def refused(arguments, text):
        try:
            parse(arguments, io.StringIO(""))
        except Problem as problem:
            return text in str(problem)
        return False

    def refused_lines(lines, text):
        try:
            parse(["--lines", "-"], io.StringIO(lines))
        except Problem as problem:
            return text in str(problem)
        return False

    check("lines with nothing to run remotely are refused", refused_lines("tools/card-guards.sh\n", "nothing to run"))

    special = "(Category=Guard)&FullyQualifiedName!~A.B|DisplayName~\"it's a $(x) `y` %z% ; > <\""
    command = ["--", "dotnet", "test", "Majik.Core.Tests/Majik.Core.Tests.csproj", "--no-build", "--filter", special]
    selections, timeout = parse(command)
    check("the project and filter are read, special characters as they are",
          selections == [{"project": "Majik.Core.Tests", "filter": special, "configuration": "Release"}] and timeout == 5400)
    made = inputs(selections, "id-1", "a" * 40, "b" * 40)
    check("the inputs carry the filter unchanged", decode(made["selections"])[0]["filter"] == special)
    check("-Timeout and --filter= and -c are taken",
          parse(["-Timeout", "2h", "--", "dotnet", "test", "Majik.Bot.Tests", "--filter=X", "-c", "Debug"])
          == ([{"project": "Majik.Bot.Tests", "filter": "X", "configuration": "Debug"}], 7200))
    check("Core without a filter is refused", refused(["--", "dotnet", "test", "Majik.Core.Tests"], "--full"))
    check("allocation stress requires a filter",
          refused(["--", "dotnet", "test", "Majik.Core.Tests", "--allocation-stress"], "narrow --filter"))
    check("allocation stress reaches the runner",
          parse(["--", "dotnet", "test", "Majik.Core.Tests", "--filter", "AllocationMeasurementTests",
                 "--allocation-stress"])[0][0]["allocation_stress"] is True)
    check("--full allows it", parse(["--full", "why", "--", "dotnet", "test", "Majik.Core.Tests"])[0][0]["filter"] == "")
    check("another command is refused", refused(["--", "rm", "-rf", "x"], "dotnet test"))
    check("a path outside is refused", refused(["--", "dotnet", "test", "../x.csproj"], "not a test project"))
    check("an unsupported option is refused",
          refused(["--", "dotnet", "test", "Majik.Bot.Tests", "--logger", "trx"], "not supported"))
    check("a solution is refused", refused(["--", "dotnet", "test", "Majik.sln"], "not a test project"))

    line = "tools/test-slot.sh -- dotnet test Majik.Core.Api.Tests --no-build --filter 'A.B.|A.C.'"
    check("covering-tests lines are read as printed",
          parse(["--lines", "-"], io.StringIO(line + "\n" + line.replace("Core.Api", "Core") + "\n"))[0]
          == [{"project": p, "filter": "A.B.|A.C.", "configuration": "Release"}
              for p in ("Majik.Core.Api.Tests", "Majik.Core.Tests")])
    local = []
    printed = "tools/card-guards.sh\n" + line + "\ntools/card-guards.sh 0123456789ab\n"
    check("a line that runs no dotnet is named, and the rest run",
          [s["project"] for s in parse(["--lines", "-"], io.StringIO(printed), local)[0]] == ["Majik.Core.Api.Tests"]
          and local == ["tools/card-guards.sh", "tools/card-guards.sh 0123456789ab"])
    check("a dotnet line without `--` is still refused",
          refused_lines("tools/test-slot.sh dotnet test Majik.Bot.Tests", "dotnet test"))
    check("shards become selections",
          [s["filter"] for s in parse(["--shard", "costs", "--shard", "engine", "--", "dotnet", "test",
                                       "Majik.Core.Tests"])[0]]
          == [shard_filter("Majik.Core.Tests", "costs"), shard_filter("Majik.Core.Tests", "engine")])

    # The longest lines covering-tests prints (24000 characters) for four projects still fit.
    long = [{"project": "Majik.Core.Tests", "configuration": "Debug",
             "filter": "|".join(f"FullyQualifiedName~Majik.Core.Tests.N{p}.Class{i}Tests." for i in range(450))}
            for p in range(4)]
    check("four 24000 character filters fit in the inputs",
          sum(len(s["filter"]) for s in long) > MAX_INPUT and len(json.dumps(inputs(long, "i", "a", "b"))) <= MAX_INPUT)
    noise = [{"project": "Majik.Core.Tests", "configuration": "Debug",
              "filter": "".join(hashlib.sha256(str(i).encode()).hexdigest() for i in range(2000))}]
    try:
        inputs(noise, "i", "a", "b")
        check("inputs over GitHub's limit are refused", False)
    except Problem:
        check("inputs over GitHub's limit are refused", True)
    matrix = json.loads(inputs(selections * 8, "id-2", "a", "b")["matrix"])
    check("the jobs of one run take different slots", sorted(m["slot"] for m in matrix) == list(range(SLOTS)))
    workflow = (ROOT / ".github" / "workflows" / "remote-tests.yml").read_text(encoding="utf-8")
    check("the workflow's groups are the numbered slots", "group: remote-tests-slot-${{ matrix.slot }}" in workflow
          and f"max-parallel: {SLOTS}\n" in workflow)

    none = {"passed": 0, "failed": 0, "skipped": 0}
    check("zero tests fail", verdict(0, 0, none)[0] == 1)
    check("skips alone fail", verdict(0, 0, {**none, "skipped": 2})[0] == 1)
    check("a build failure fails", verdict(1, None, none)[0] == 1)
    check("a deadline is 124", verdict(0, 124, {**none, "passed": 3})[0] == 124)
    check("a crash with passes fails", verdict(0, 1, {**none, "passed": 3})[0] == 1)
    check("passes pass", verdict(0, 0, {**none, "passed": 3})[0] == 0)

    with tempfile.TemporaryDirectory() as temp:
        folder = pathlib.Path(temp)
        ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"
        (folder / "a.trx").write_text(
            f'<TestRun xmlns="{ns}"><Results><UnitTestResult testName="T.ok" outcome="Passed"/>'
            '<UnitTestResult testName="T.skip" outcome="NotExecuted"/>'
            '<UnitTestResult testName="T.bad(x: \'|\')" outcome="Failed"><Output><ErrorInfo><Message>boom\u00e9'
            '</Message></ErrorInfo></Output></UnitTestResult></Results></TestRun>', encoding="utf-8")
        counts, failed = read_trx(folder)
        check("the trx is counted", counts == {"passed": 1, "failed": 1, "skipped": 1}
              and failed == [{"name": "T.bad(x: '|')", "message": "boom\u00e9"}])
        two = inputs(selections * 2, "id-3", "a", "b")
        passed = {"index": 0, "project": "P", "code": 0, "why": "passed", "passed": 2, "failed": 0, "skipped": 0,
                  "failures": [], "errors": [], "build_seconds": 1, "test_seconds": 1}
        (folder / "result.json").write_text(json.dumps(passed), encoding="utf-8")
        check("a missing result is not a pass", report(two, folder, "success")[0] == 1
              and report(two, folder, "timed_out")[0] == 124)
        one = inputs(selections, "id-4", "a", "b")
        check("a full set of passes passes", report(one, folder, "success")[0] == 0)
        check("a run that did not succeed is not a pass", report(one, folder, "cancelled")[0] == 1)

    return 1 if failures else 0


def main(argv):
    if argv == ["--self-test"]:
        return self_test()
    if argv[:1] == ["check"]:
        local = []
        try:
            parse(argv[1:], sys.stdin, local)
        finally:
            for line in local:
                print(f"test-remote: NOT RUN here, run it on this machine: {line[:200]}", file=sys.stderr)
        return 0
    if argv[:1] == ["payload"] and len(argv) >= 5:
        out, request_id, commit, base = argv[1:5]
        selections, timeout = parse(argv[5:])
        pathlib.Path(out).write_text(json.dumps(inputs(selections, request_id, commit, base)), encoding="utf-8")
        print(timeout)
        return 0
    if argv == ["run"]:
        return run_selection()
    if argv[:1] == ["report"] and len(argv) == 4:
        payload = json.loads(pathlib.Path(argv[1]).read_text(encoding="utf-8"))
        code, lines = report(payload, argv[2], argv[3])
        print("\n".join(lines))
        return code
    print(__doc__)
    return 2


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    sys.stdin.reconfigure(encoding="utf-8")
    try:
        sys.exit(main(sys.argv[1:]))
    except (Problem, OSError) as problem:
        print(f"remote-tests: {problem}", file=sys.stderr)
        sys.exit(2)
