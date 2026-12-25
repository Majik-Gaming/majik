#!/usr/bin/env python3
"""Which green legs of CI for main run over 70% of their time limit (#6111).

  ci-slow-legs.py report [--repo OWNER/NAME] [--runs N] [--dry-run]
      reads the last N (5) green CI runs of the merge queue (a push of a commit the
      queue passed does not repeat its legs), finds each leg's slowest
      time against its limit (from .github/workflows/ci.yml) and prints a
      Markdown table. It also reads the last 20 completed pull request runs, which
      take longer: a leg over 70% on 3 or more branches is over too, whether it
      passed or was cut at its limit. The report exits 1 when a leg is over 70%.
      --dry-run prints the same report and exits 0 even when a leg is over budget.
  ci-slow-legs.py --self-test
      the limits read from ci.yml, the table and report outcomes on canned data.

A passing leg should stay under 70% of its timeout-minutes; a leg near its limit is
cancelled when runners are busy, with no test failed (#6111, #6058). Pull requests
are never failed by this: it runs from .github/workflows/ci-slow-legs.yml after a
green CI run on main, and on request.
"""
import datetime
import json
import pathlib
import re
import subprocess
import sys
from unittest.mock import patch

ROOT = pathlib.Path(__file__).resolve().parent.parent
THRESHOLD = 0.70
# Pull request runs (#6058): one branch may make a leg slow by its own change, so it takes several.
PR_RUNS = 20
PR_BRANCHES = 3


def leg_limits(ci_text):
    """{job id: limit in minutes, or {leg: limit}} for every job of ci.yml that has a limit."""
    limits = {}
    for job, body in re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", ci_text, re.M):
        found = re.search(r"^    timeout-minutes: (.+)$", body, re.M)
        if not found:
            continue
        value = found.group(1).strip()
        if value.isdigit():
            limits[job] = int(value)
        elif "matrix.limit" in value:
            limits[job] = {leg: int(n) for leg, n in re.findall(r"- leg: ([\w-]+)\n\s+limit: (\d+)", body)}
    return limits


def limit_of(limits, job_name):
    """The time limit of a job as the API names it ("core-tests (engine)"), or None."""
    job, _, rest = job_name.partition(" (")
    value = limits.get(job)
    if isinstance(value, dict):
        return value.get(rest.rstrip(")"))
    return value


def seconds_between(started, completed):
    parse = lambda text: datetime.datetime.fromisoformat(text.replace("Z", "+00:00"))
    return (parse(completed) - parse(started)).total_seconds()


def slowest(runs, limits):
    """{job name: (limit minutes, seconds, run id)} of each leg's slowest green job.
    `runs` is [(run id, jobs)] with the jobs as the API gives them."""
    worst = {}
    for run_id, jobs in runs:
        for job in jobs:
            limit = limit_of(limits, job["name"])
            if job.get("conclusion") != "success" or not limit or not job.get("started_at") or not job.get("completed_at"):
                continue
            took = seconds_between(job["started_at"], job["completed_at"])
            if job["name"] not in worst or took > worst[job["name"]][1]:
                worst[job["name"]] = (limit, took, run_id)
    return worst


def clock(seconds):
    return f"{int(seconds // 60)}m{int(seconds % 60):02d}s"


def slow_on_branches(runs, limits):
    """{job name: (limit, slowest seconds, run id, branches)} of each leg over the threshold on
    PR_BRANCHES or more branches. `runs` is [(run id, branch, jobs)]. A failed or cancelled job
    counts: a leg cut at its limit took at least that long. One that ran no step does not: its
    times are its wait for a runner."""
    found = {}
    for run_id, branch, jobs in runs:
        for job in jobs:
            limit = limit_of(limits, job["name"])
            if job.get("conclusion") == "skipped" or job.get("steps") == [] or not limit or not job.get("started_at") or not job.get("completed_at"):
                continue
            took = seconds_between(job["started_at"], job["completed_at"])
            if took > THRESHOLD * limit * 60:
                _, slow, slow_run, branches = found.get(job["name"], (limit, 0, run_id, set()))
                found[job["name"]] = (limit, max(took, slow), run_id if took > slow else slow_run, branches | {branch})
    return {name: (limit, took, run_id, len(branches))
            for name, (limit, took, run_id, branches) in found.items() if len(branches) >= PR_BRANCHES}


def branch_table(slow, repo, runs_read):
    lines = [f"Legs over 70% on {PR_BRANCHES} or more branches among the last {runs_read} completed pull request runs.", ""]
    if not slow:
        return "\n".join(lines + ["None."])
    lines += ["| Leg | Limit | Slowest | Branches | Run |", "| --- | ---: | ---: | ---: | --- |"]
    for name, (limit, took, run_id, branches) in sorted(slow.items()):
        lines.append(f"| {name} | {limit} min | {clock(took)} | {branches} | [{run_id}](https://github.com/{repo}/actions/runs/{run_id}) |")
    return "\n".join(lines)


def table(worst, repo, runs_read):
    """(Markdown, [the legs over the threshold])."""
    over = sorted(n for n, (limit, took, _) in worst.items() if took > THRESHOLD * limit * 60)
    lines = [f"Slowest green run of each leg among the last {runs_read} green CI runs on main, against its `timeout-minutes`.", "",
             "| Leg | Limit | Slowest | Share | Run |", "| --- | ---: | ---: | ---: | --- |"]
    for name in sorted(worst, key=lambda n: -worst[n][1] / (worst[n][0] * 60)):
        limit, took, run_id = worst[name]
        share = 100 * took / (limit * 60)
        flag = " **over 70%**" if name in over else ""
        lines.append(f"| {name} | {limit} min | {clock(took)} | {share:.0f}%{flag} | [{run_id}](https://github.com/{repo}/actions/runs/{run_id}) |")
    return "\n".join(lines), over


def read_actions(path):
    done = subprocess.run(["gh", "api", "--method", "GET", path], capture_output=True, text=True)
    if done.returncode:
        sys.exit(f"Reading CI runs from GitHub failed: {done.stderr.strip()[:300]}")
    return json.loads(done.stdout)


def report(repo, runs_wanted, dry_run):
    limits = leg_limits((ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8"))
    listing = read_actions(f"repos/{repo}/actions/workflows/ci.yml/runs?event=merge_group&status=success&per_page={runs_wanted}")
    runs = []
    for run in listing["workflow_runs"][:runs_wanted]:
        runs.append((run["id"], read_actions(f"repos/{repo}/actions/runs/{run['id']}/jobs?per_page=100")["jobs"]))
    listing = read_actions(f"repos/{repo}/actions/workflows/ci.yml/runs?event=pull_request&status=completed&per_page={PR_RUNS}")
    pulls = []
    for run in listing["workflow_runs"][:PR_RUNS]:
        pulls.append((run["id"], run["head_branch"],
                      # Every attempt: a rerun must not hide the leg that was cut before it.
                      read_actions(f"repos/{repo}/actions/runs/{run['id']}/jobs?per_page=100&filter=all")["jobs"]))
    if not runs and not pulls:
        print("No CI run to read.")
        return 0
    markdown, over = table(slowest(runs, limits), repo, len(runs))
    slow = slow_on_branches(pulls, limits)
    over = sorted(set(over) | set(slow))
    print(markdown)
    print()
    print(branch_table(slow, repo, len(pulls)))
    print()
    print(f"Legs over 70% of their limit: {', '.join(over) if over else 'none'}.")
    return int(bool(over) and not dry_run)


def self_test():
    errors = []
    ci = (ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")
    limits = leg_limits(ci)
    for name, wanted in (("core-tests (engine)", None), ("api-tests (rest)", None), ("bot-server-gate (tests)", None),
                         ("bot-server-gate (guards-core)", None), ("build-test", None)):
        if not limit_of(limits, name):
            errors.append(f"no time limit read for {name}")
    if limit_of(limits, "bot-server-gate (no-such-leg)") is not None:
        errors.append("a leg that is not in ci.yml has a limit")
    if limit_of(limits, "core-tests (engine)") != limit_of(limits, "core-tests (card-data)"):
        errors.append("legs of one job differ in limit")

    canned = "jobs:\n  a:\n    timeout-minutes: 10\n    steps: []\n  b:\n    timeout-minutes: ${{ matrix.limit }}\n    matrix:\n      include:\n        - leg: x\n          limit: 5\n        - leg: y\n          limit: 20\n"
    small = leg_limits(canned)
    if (limit_of(small, "a (s)"), limit_of(small, "b (x)"), limit_of(small, "b (y)")) != (10, 5, 20):
        errors.append(f"canned limits read as {small}")

    def job(name, minutes, seconds, conclusion="success"):
        start = datetime.datetime(2026, 12, 15, 10, 0, 0, tzinfo=datetime.timezone.utc)
        end = start + datetime.timedelta(minutes=minutes, seconds=seconds)
        return {"name": name, "conclusion": conclusion, "started_at": start.isoformat(), "completed_at": end.isoformat()}

    runs = [(1, [job("a (s)", 6, 0), job("b (x)", 3, 20), job("b (y)", 19, 0, "cancelled")]),
            (2, [job("a (s)", 7, 1), job("b (x)", 3, 29), job("b (y)", 10, 0)])]
    worst = slowest(runs, small)
    if worst["a (s)"][1:] != (421.0, 2) or worst["b (x)"][1:] != (209.0, 2) or worst["b (y)"][1:] != (600.0, 2):
        errors.append(f"slowest read as {worst}")
    markdown, over = table(worst, "o/r", 2)
    if over != ["a (s)"]:  # 421 s of 600 is 70.2%; 209 s of 300 is 69.7%; 10 of 20 min is 50%
        errors.append(f"legs over 70%: {over}, wanted only a (s)")
    if "**over 70%**" not in markdown or markdown.count("over 70%") != 1:
        errors.append("the table does not flag exactly the one leg")
    if not table(slowest([(3, [job("a (s)", 7, 0)])], small), "o/r", 1)[1] == []:
        errors.append("exactly 70% is not over")

    # On 10 minutes: over on x, y (cut at its limit) and z; a second run of x adds no branch; a skipped job none.
    pulls = [(1, "x", [job("a (s)", 8, 0), job("b (x)", 4, 0)]), (2, "y", [job("a (s)", 10, 0, "cancelled")]),
             (3, "x", [job("a (s)", 9, 0)]), (4, "w", [job("a (s)", 7, 0), job("b (x)", 9, 0, "skipped")])]
    if slow_on_branches(pulls, small):
        errors.append("a leg slow on two branches is reported")
    if slow_on_branches(pulls + [(5, "z", [dict(job("a (s)", 9, 0, "cancelled"), steps=[])])], small):
        errors.append("a job that ran no step is counted as slow")
    slow = slow_on_branches(pulls + [(5, "z", [job("a (s)", 7, 1, "failure")])], small)
    if slow != {"a (s)": (10, 600.0, 2, 3)}:
        errors.append(f"legs slow on branches read as {slow}")
    if "| a (s) |" not in branch_table(slow, "o/r", 5) or "None." not in branch_table({}, "o/r", 5):
        errors.append("the branch table does not list exactly the slow legs")

    limit = limit_of(limits, "build-test")
    pulls_listing = f"repos/o/r/actions/workflows/ci.yml/runs?event=pull_request&status=completed&per_page={PR_RUNS}"
    listing = "repos/o/r/actions/workflows/ci.yml/runs?event=merge_group&status=success&per_page=1"
    jobs = "repos/o/r/actions/runs/7/jobs?per_page=100"
    # (queue minutes or None, branches with a slow pull request run, preview, exit)
    for duration, branches, dry_run, expected_exit in ((limit, 0, False, 1), (limit, 0, True, 0), (0, 0, False, 0),
                                                       (None, 0, False, 0), (0, PR_BRANCHES, False, 1),
                                                       (None, PR_BRANCHES, True, 0), (0, PR_BRANCHES - 1, False, 0)):
        responses = [{"workflow_runs": [{"id": 7}]} if duration is not None else {"workflow_runs": []}]
        expected_paths = [listing]
        if duration is not None:
            responses.append({"jobs": [job("build-test", duration, 0)]})
            expected_paths.append(jobs)
        responses.append({"workflow_runs": [{"id": 8 + n, "head_branch": f"b{n}"} for n in range(branches)]})
        expected_paths.append(pulls_listing)
        for n in range(branches):
            responses.append({"jobs": [job("build-test", limit, 0, "failure")]})
            expected_paths.append(f"repos/o/r/actions/runs/{8 + n}/jobs?per_page=100&filter=all")
        results = [subprocess.CompletedProcess([], 0, json.dumps(response), "") for response in responses]
        with patch.object(subprocess, "run", side_effect=results) as mock_run, patch("builtins.print") as mock_print:
            actual_exit = report("o/r", 1, dry_run)
        commands = [call.args[0] for call in mock_run.call_args_list]
        if commands != [["gh", "api", "--method", "GET", path] for path in expected_paths]:
            errors.append(f"unexpected GitHub operations: {commands}")
        if actual_exit != expected_exit:
            errors.append(f"duration {duration}, branches {branches}, preview {dry_run}: exit {actual_exit}, wanted {expected_exit}")
        if duration is not None and "https://github.com/o/r/actions/runs/7" not in mock_print.call_args_list[0].args[0]:
            errors.append("the summary is missing the measured run link")
    print("\n".join(errors) if errors else "ci-slow-legs: limits, table and read-only reports ok")
    return 1 if errors else 0


if __name__ == "__main__":
    args = sys.argv[1:]
    if args == ["--self-test"]:
        sys.exit(self_test())
    if args and args[0] == "report":
        repo, runs_wanted, i = "Majik-Gaming/majik", 5, 1
        while i < len(args) and args[i] in ("--repo", "--runs"):
            if args[i] == "--repo":
                repo = args[i + 1]
            else:
                runs_wanted = int(args[i + 1])
            i += 2
        flags = set(args[i:])
        if not 1 <= runs_wanted <= 100 or flags - {"--dry-run"}:
            print(__doc__)
            sys.exit(2)
        sys.exit(report(repo, runs_wanted, "--dry-run" in flags))
    print(__doc__)
    sys.exit(2)
