#!/usr/bin/env python3
"""CI job summary lines for the step summary (#5261).

  ci-job-summary.py duration <name> <start-epoch> <limit-minutes> [<job-status>]
      one line: the job's elapsed time against its timeout-minutes, with a
      warning above 70% (the share a passing run should stay under). With the
      job's status (job.status), a cancelled job near its limit is flagged
      as a possible timeout (#6058).
      If MAJIK_CI_MEMORY_SAMPLES is set, report the lowest sampled available
      runner memory and warn below 1.5 GiB.
  ci-job-summary.py classes <trx-dir> [top-n]
      the slowest test classes of the TRX files in a directory, and the totals.
  ci-job-summary.py blame <results-dir> [<test filter>]
      unfinished tests from any VSTest blame sequences in the directory, and what
      its TRX files say of a run that stopped early or lost the event channel of
      the blame collector. With the job's filter, the tests that never finished
      are named: those `dotnet test --list-tests` finds that have no result. It is
      also an annotation and a log line, "ci-job-summary: UNFINISHED-RUN ...".
  ci-job-summary.py legs <repository> <run id>
      what each job of a finished run did, for the build-test summary (#6111): a
      job that GitHub ended at its time limit is told apart from one that failed
      (a test, a step) and from one cancelled by a newer push or by hand.
  ci-job-summary.py allow-list <gate-gone-file>
      full-game gate allow-list entries that the games no longer reach.
  ci-job-summary.py --self-test
      the `legs` verdicts, the unfinished runs and the allow-list report on canned inputs.

Commands print Markdown on stdout; the workflow appends it to $GITHUB_STEP_SUMMARY.
"""
import collections
import datetime
import json
import os
import pathlib
import re
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def seconds(text):
    h, m, s = text.split(":")
    return int(h) * 3600 + int(m) * 60 + float(s)


def duration(name, start, limit_min, status=""):
    elapsed = time.time() - float(start)
    pct = 100 * elapsed / (limit_min * 60)
    flag = " **over 70% of the limit: split or speed up (#5261)**" if pct > 70 else ""
    print(f"**{name}**: {int(elapsed // 60)}m{int(elapsed % 60):02d}s of {limit_min} min ({pct:.0f}%){flag}")
    note = outcome(status, pct, limit_min)
    if note:
        print(f"\n{note}")
    if samples := os.environ.get("MAJIK_CI_MEMORY_SAMPLES"):
        report_memory(pathlib.Path(samples))


def report_memory(samples):
    try:
        with samples.open(encoding="utf-8") as stream:
            minimum = min((int(line) for line in stream if line.strip().isdigit()), default=None)
    except OSError:
        minimum = None
    if minimum is None:
        print("\nLowest available runner memory: no samples recorded.")
        return
    print(f"\nLowest available runner memory: {minimum / 1024:,.0f} MiB.")
    if minimum < 1536 * 1024:
        print("::warning title=Low runner memory::Available runner memory fell below 1.5 GiB.",
              file=sys.stderr)


def outcome(status, pct, limit_min):
    """The sentence that tells a cancelled job from a failed one (#6058), or ""."""
    if status == "cancelled":
        if pct >= 95:
            return (f"**CANCELLED near its {limit_min:g} minute time limit. A job timeout is possible.** "
                    "Check the cancellation reason in the job log.")
        return "**CANCELLED before its time limit.** Check the cancellation reason in the job log."
    if status == "failure":
        return "**FAILED:** a step failed. If a TIMED OUT note is above, it ran out of its budget; otherwise the failing tests or the step's error are in the log."
    return ""


# GitHub puts the first on the check run of a job it ended at timeout-minutes (the
# job is "cancelled", no step is marked failed); a guards leg writes the second
# itself when it stops its own run 2 minutes before the limit (#6058; the job
# then fails). A job cancelled by a newer push or by hand has neither.
JOB_LIMIT_NOTE = re.compile(r"^The job has exceeded the maximum execution time\b")
GUARDS_LIMIT_NOTE = re.compile(r"^guards-[\w-]+ exceeded the build and test deadline\b")
TEST_FAILURE = re.compile(r"\bFailed:\s*[1-9]\d*|\bFailed [\w.+]+(?:\([^\n]*\))? \[|\[FAIL\]|Test Run Aborted"
                          r"|Z +(FAIL[: ]|not ok [0-9]|✖ )|Z FAILED \(|Z ci-job-summary: (UNFINISHED-RUN|never finished:)")


def leg_verdicts(jobs, annotations_of, log_of):
    """[(name, kind, detail)] for each job that did not succeed; kind is
    "time-limit", "cancelled" or "failed". `jobs` is the run's job list as the
    API gives it; `annotations_of(job id)` the messages of its check run.
    `log_of(job id)` returns the log text or None if it could not be read.
    build-test, which repeats the others, is left out."""
    verdicts = []
    for job in jobs:
        name, conclusion = job.get("name", "?"), job.get("conclusion")
        if conclusion in (None, "success", "skipped", "neutral") or name == "build-test":
            continue
        note = None
        if conclusion == "cancelled" and all(step["conclusion"] != "failure" for step in job.get("steps", [])):
            note = JOB_LIMIT_NOTE
        elif conclusion == "failure" and name.startswith("bot-server-gate (guards-"):
            note = GUARDS_LIMIT_NOTE
        limit = [m for m in annotations_of(job["id"]) if note.match(m)] if note else []
        if limit:
            log = log_of(job["id"])
            if log is None:
                verdicts.append((name, "failed", "time-limit annotation present, but job log unavailable"))
            elif TEST_FAILURE.search(log):
                verdicts.append((name, "failed", "test failure recorded before the time limit"))
            else:
                verdicts.append((name, "time-limit", "; ".join(limit)))
        elif conclusion == "cancelled":
            verdicts.append((name, "cancelled", "no time limit confirmed"))
        else:
            verdicts.append((name, "failed", conclusion))
    return verdicts


def leg_lines(verdicts):
    """The Markdown for the step summary of build-test."""
    lines = []
    for name, kind, detail in verdicts:
        if kind == "time-limit":
            lines.append(f"- **TIME LIMIT: `{name}`**: {detail}. See `tools/pr-refresh.sh --rerun-flaky` (#6111).")
        elif kind == "cancelled":
            lines.append(f"- **CANCELLED: `{name}`** ({detail}): see its log.")
        else:
            lines.append(f"- **FAILED: `{name}`** ({detail}): see its log.")
    return lines


def gh_api(path):
    return json.loads(subprocess.run(["gh", "api", path], check=True, capture_output=True, text=True).stdout)


def legs(repo, run_id):
    jobs = gh_api(f"repos/{repo}/actions/runs/{run_id}/jobs?per_page=100")["jobs"]
    def annotations_of(job_id):
        try:
            return [a.get("message", "") for a in gh_api(f"repos/{repo}/check-runs/{job_id}/annotations?per_page=100")]
        except subprocess.CalledProcessError as error:
            print(error.stderr.strip(), file=sys.stderr)
            return []

    def log_of(job_id):
        path = f"repos/{repo}/actions/jobs/{job_id}/logs"
        done = subprocess.run(["gh", "api", "--allow-escape-sequences", path], capture_output=True, text=True, encoding="utf-8", errors="replace")
        if done.returncode:
            print(done.stderr.strip(), file=sys.stderr)
            return None
        return re.sub(r"\x1b\[[0-9;]*m", "", done.stdout)

    lines = leg_lines(leg_verdicts(jobs, annotations_of, log_of))
    if lines:
        print("### Jobs that did not succeed\n")
        print("\n".join(lines))


def markdown_code(value):
    # A longer backtick run keeps the whole value inside a Markdown code span.
    ticks = "`" * (1 + max(map(len, re.findall(r"`+", value)), default=0))
    return f"{ticks} {value} {ticks}"


def allow_list_lines(report):
    heading = ["### Full-game gate allow-list report", ""]
    if report is None:
        return heading + ["The full-game gate did not write its allow-list report."]
    entries = [line for line in report.splitlines() if line.strip()]
    if not entries:
        return heading + ["Every listed entry was reached by this run's games."]
    return heading + ["These listed entries were not reached (list | entry | tracking reference).", ""] + [
        f"- {markdown_code(entry)}" for entry in entries
    ]


def allow_list(path):
    try:
        report = pathlib.Path(path).read_text(encoding="utf-8")
    except FileNotFoundError:
        report = None
    print("\n".join(allow_list_lines(report)))


def self_test():
    jobs = [
        {"id": 1, "name": "core-tests (engine)", "conclusion": "cancelled"},
        {"id": 2, "name": "api-tests (rest)", "conclusion": "cancelled"},
        {"id": 3, "name": "api-tests (families)", "conclusion": "failure"},
        {"id": 7, "name": "bot-server-gate (guards-core)", "conclusion": "failure"},
        {"id": 8, "name": "bot-server-gate (guards-other)", "conclusion": "failure"},
        {"id": 10, "name": "core-tests (card-data)", "conclusion": "cancelled"},
        {"id": 4, "name": "core-tests (definitions)", "conclusion": "success"},
        {"id": 5, "name": "build-test", "conclusion": "failure"},
        {"id": 6, "name": "optional-report", "conclusion": "skipped"},
    ]
    guards = "guards-core exceeded the build and test deadline. This is a timeout, not a test failure; tests that failed before it, if any, are named in the log."
    hosted = "The job has exceeded the maximum execution time of 12m0s"
    notes = {1: [hosted], 2: ["The run was canceled by @someone."], 7: [guards],
             8: [guards.replace("guards-core", "guards-other")], 10: [hosted]}
    logs = {8: "Failed!  - Failed:     1, Passed: 10\n", 10: "2026-12-15T09:00:00.000Z   Failed Engine.Tests.Activates [3 s]"}
    if not all(TEST_FAILURE.search("2026-12-15T09:00:00.000Z " + line) for line in
               ("  FAIL  a script suite check", "not ok 2 - a node test", "ci-job-summary: UNFINISHED-RUN stopped")) \
            or TEST_FAILURE.search("2026-12-15T09:00:00.000Z   ok    says FAIL in passing"):
        return ["a failure line of a script suite or an unfinished run is read wrongly"]
    def annotations_of(job_id):
        return notes.get(job_id, [])

    verdicts = leg_verdicts(jobs, annotations_of, lambda job_id: logs.get(job_id, ""))
    expected = [
        ("core-tests (engine)", "time-limit", "The job has exceeded the maximum execution time of 12m0s"),
        ("api-tests (rest)", "cancelled", "no time limit confirmed"),
        ("api-tests (families)", "failed", "failure"),
        ("bot-server-gate (guards-core)", "time-limit", guards),
        ("bot-server-gate (guards-other)", "failed", "test failure recorded before the time limit"),
        ("core-tests (card-data)", "failed", "test failure recorded before the time limit"),
    ]
    errors = []
    if verdicts != expected:
        errors.append(f"verdicts {verdicts} != {expected}")
    text = "\n".join(leg_lines(verdicts))
    for wanted in ("TIME LIMIT: `core-tests (engine)`", "CANCELLED: `api-tests (rest)`", "FAILED: `api-tests (families)`", "TIME LIMIT: `bot-server-gate (guards-core)`"):
        if wanted not in text:
            errors.append(f"summary lacks {wanted}")
    if leg_lines(leg_verdicts([{"id": 9, "name": "x", "conclusion": "success"}], annotations_of, lambda _: None)):
        errors.append("a green run has summary lines")
    for report, expected_end in (
        (None, ["The full-game gate did not write its allow-list report."]),
        ("\n", ["Every listed entry was reached by this run's games."]),
        ("bot | <storm> | #7\nnochange | `draw` | no item\n", [
            "- ` bot | <storm> | #7 `", "- `` nochange | `draw` | no item ``",
        ]),
    ):
        result = allow_list_lines(report)
        if result[0] != "### Full-game gate allow-list report" or result[-len(expected_end):] != expected_end:
            errors.append(f"incorrect allow-list summary for {report!r}: {result}")
    errors += unfinished_run_errors()
    print("\n".join(errors) if errors else "ci-job-summary: leg verdicts, unfinished runs and allow-list report ok")
    return 1 if errors else 0


def classes(trx_dir, top):
    per_class = collections.Counter()
    count = collections.Counter()
    for trx in pathlib.Path(trx_dir).glob("*.trx"):
        root = ET.parse(trx).getroot()
        class_of = {}
        for ut in root.iter("{%s}UnitTest" % NS["t"]):
            tm = ut.find("t:TestMethod", NS)
            if tm is not None:
                class_of[ut.get("id")] = tm.get("className")
        for r in root.iter("{%s}UnitTestResult" % NS["t"]):
            cls = class_of.get(r.get("testId"), "?")
            per_class[cls] += seconds(r.get("duration", "00:00:00"))
            count[cls] += 1
    total = sum(per_class.values())
    print(f"Tests: {sum(count.values())} in {len(per_class)} classes, {total:.0f}s summed test time.\n")
    print("| Slowest classes | Tests | Seconds |\n| --- | ---: | ---: |")
    for cls, sec in per_class.most_common(top):
        print(f"| {cls} | {count[cls]} | {sec:.1f} |")


def blame(results_dir, test_filter=None):
    unfinished = set()
    for sequence in pathlib.Path(results_dir).rglob("Sequence_*.xml"):
        try:
            root = ET.parse(sequence).getroot()
        except (OSError, ET.ParseError, LookupError, ValueError) as error:
            print(f"Warning: could not read {str(sequence)!r}: {str(error)!r}", file=sys.stderr)
            continue

        for test in root.iter("Test"):
            name = test.get("Name", "").strip()
            if test.get("Completed") == "False" and name:
                unfinished.add(name)

    if unfinished:
        print("### Unfinished tests at testhost abort\n")
        for name in sorted(unfinished):
            name = " ".join(name.splitlines())
            print(f"- {markdown_code(name)}")

    for path in sorted(pathlib.Path(results_dir).glob("*.trx")):
        try:
            run = trx_run(path)
        except (OSError, ET.ParseError, LookupError, ValueError, AttributeError, TypeError) as error:
            print(f"Warning: could not read {str(path)!r}: {str(error)!r}", file=sys.stderr)
            continue
        found = None
        if test_filter and run["dll"] and not run["finished"]:
            try:
                found = discovered(run["dll"], test_filter)
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                print(f"Warning: could not list the tests of {run['dll']}: {str(error)!r}", file=sys.stderr)
        title, missing = unfinished_run(run, found)
        if title:
            print(f"\n### {title}\n")
            print("\n".join(f"- {markdown_code(name)}" for name in missing[:MISSING_SHOWN]))
            if len(missing) > MISSING_SHOWN:
                print(f"- and {len(missing) - MISSING_SHOWN} more, in the job log")
            # stderr is the job log; the runner turns the first line into an annotation.
            print(f"::error title=Unfinished test run or lost event channel::{title}", file=sys.stderr)
            print(f"ci-job-summary: UNFINISHED-RUN {title}", file=sys.stderr)
            for name in missing:
                print(f"ci-job-summary: never finished: {name}", file=sys.stderr)


CHANNEL = "Test case event channel failed"
INACTIVITY = "The specified inactivity time of"
MISSING_SHOWN = 50


def method_of(test):
    return test.split("(", 1)[0].strip()


def trx_run(path):
    """The facts of one TRX file. A run is finished when xunit said so."""
    root = ET.parse(path).getroot()
    summary = root.find("t:ResultSummary", NS)
    results = list(root.iter("{%s}UnitTestResult" % NS["t"]))
    ends = [datetime.datetime.fromisoformat(r.get("endTime")) for r in results]
    finish = datetime.datetime.fromisoformat(root.find("t:Times", NS).get("finish"))
    method = next(root.iter("{%s}TestMethod" % NS["t"]), None)
    return {
        "outcome": summary.get("outcome"),
        "messages": "\n".join(i.findtext("t:Text", "", NS) for i in summary.findall("t:RunInfos/t:RunInfo", NS)),
        "finished": re.search(r"\]\s+Finished:\s", summary.findtext("t:Output/t:StdOut", "", NS)) is not None,
        "tests": len(results),
        "failed": sum(r.get("outcome") == "Failed" for r in results),
        "methods": {method_of(r.get("testName")) for r in results},
        "quiet": (finish - max(ends)).total_seconds() if ends else None,
        "dll": method.get("codeBase") if method is not None else None,
    }


def discovered(dll, test_filter):
    """The test methods the filter selects in a test assembly."""
    listed = subprocess.run(["dotnet", "test", dll, "--list-tests", "--filter", test_filter],
                            check=True, capture_output=True, text=True, encoding="utf-8", timeout=90).stdout
    _, _, names = listed.partition("The following Tests are available:")
    return {method_of(line) for line in names.splitlines() if line.startswith("    ")}


def unfinished_run(run, found):
    """(title, tests that never finished) of a run that stopped early, or whose only fault is
    the blame collector's lost event channel; ("", []) for any other. It only describes: whether
    the job passes is the exit code of dotnet test."""
    if run["outcome"] == "Completed":
        return "", []
    if run["finished"]:
        if CHANNEL in run["messages"] and not run["failed"]:
            return f"All {run['tests']} tests finished and none failed, but Blame lost its event channel to the testhost", []
        return "", []
    title = f"The run stopped after {run['tests']} tests"
    if INACTIVITY in run["messages"]:
        # Blame hears of each test over its own socket to the testhost. When that breaks it
        # names no test and kills a run that is still busy; when a test hangs, the kill breaks
        # the socket. Both log the same lines, in either order. The time since the last result
        # tells them apart: as long as the inactivity time for a hang.
        title = f"Blame killed the testhost for inactivity after {run['tests']} tests"
    if run["quiet"] is not None:
        title += f", {run['quiet']:.0f} s after the last one finished"
    # A list that lacks a test that ran is not this run's: another step of the job, another filter.
    if not found or not run["methods"] <= found:
        return title + "; the tests that never finished could not be listed", []
    missing = sorted(found - run["methods"])
    return title + f"; {len(missing)} test methods have no result", missing


def unfinished_run_errors():
    """The self-test: TRX files as test platform 18.7.1 writes them, cut down."""
    channel = f"Data collection : {CHANNEL}: Unable to read beyond the end of the stream."
    inactive = f"Data collector 'Blame' message: {INACTIVITY} 7 minutes has elapsed."
    killed = "The active test run was aborted. Reason: Test host process crashed : text of its stderr"

    def trx(infos, results=("Passed", "Passed"), finished=False, outcome="Failed"):
        rows = "".join(f"<RunInfo><Text>{text}</Text></RunInfo>" for text in infos)
        tests = "".join(f'<UnitTestResult testName="A.T{i}(x: 1)" outcome="{o}" endTime="2026-12-23T10:36:0{i}.1234567+00:00"/>'
                        for i, o in enumerate(results))
        end = "[xUnit.net 00:09:00.00]   Finished:    A" if finished else ""
        return (f'<TestRun xmlns="{NS["t"]}"><Times finish="2026-12-23T10:43:01.1234567+00:00"/><Results>{tests}</Results>'
                '<TestDefinitions><UnitTest><TestMethod codeBase="/bin/A.dll"/></UnitTest></TestDefinitions>'
                f'<ResultSummary outcome="{outcome}"><Output><StdOut>{end}</StdOut></Output><RunInfos>{rows}</RunInfos></ResultSummary></TestRun>')

    found = {"A.T0", "A.T1", "A.T2"}
    kill = "Blame killed the testhost for inactivity after 2 tests, 420 s after the last one finished; "
    cases = [
        ("killed, channel first", trx([killed, channel, inactive]), found, kill + "1 test methods have no result", ["A.T2"]),
        ("killed, inactivity first", trx([killed, inactive, channel]), found, kill + "1 test methods have no result", ["A.T2"]),
        ("a crash", trx([killed, channel]), found,
         "The run stopped after 2 tests, 420 s after the last one finished; 1 test methods have no result", ["A.T2"]),
        ("no test finished", trx([killed, inactive], results=()), None,
         "Blame killed the testhost for inactivity after 0 tests; the tests that never finished could not be listed", []),
        ("the list of another filter", trx([killed, inactive]), {"A.T0", "B.T"}, kill + "the tests that never finished could not be listed", []),
        ("all passed, channel lost", trx([channel], finished=True), None,
         "All 2 tests finished and none failed, but Blame lost its event channel to the testhost", []),
        ("a failed test, channel lost", trx([channel], results=("Passed", "Failed"), finished=True), None, "", []),
        ("a failed test", trx([], results=("Failed",), finished=True), None, "", []),
        ("a green run", trx([], finished=True, outcome="Completed"), None, "", []),
    ]
    errors = []
    with tempfile.TemporaryDirectory() as folder:
        for name, text, listed, title, missing in cases:
            path = pathlib.Path(folder, "a.trx")
            path.write_text(text, encoding="utf-8")
            result = unfinished_run(trx_run(path), listed)
            if result != (title, missing):
                errors.append(f"unfinished run, {name}: {result}, not {(title, missing)}")
    return errors


if __name__ == "__main__":
    a = sys.argv[1:]
    if len(a) in (4, 5) and a[0] == "duration":
        duration(a[1], a[2], float(a[3]), a[4] if len(a) == 5 else "")
    elif len(a) >= 2 and a[0] == "classes":
        classes(a[1], int(a[2]) if len(a) > 2 else 15)
    elif len(a) in (2, 3) and a[0] == "blame":
        blame(*a[1:])
    elif len(a) == 3 and a[0] == "legs":
        legs(a[1], a[2])
    elif len(a) == 2 and a[0] == "allow-list":
        allow_list(a[1])
    elif a == ["--self-test"]:
        sys.exit(self_test())
    else:
        print(__doc__)
        sys.exit(2)
