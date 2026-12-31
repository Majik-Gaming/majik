#!/usr/bin/env python3
"""Which green legs of CI for main run over 70% of their time limit (#6111).

  ci-slow-legs.py report [--repo OWNER/NAME] [--runs N] [--dry-run]
      reads the last N (5) green CI runs of the merge queue (a push of a commit the
      queue passed does not repeat its legs), finds each leg's slowest
      time against its limit (from .github/workflows/ci.yml) and prints a
      Markdown table. It also reads the last 20 completed pull request runs, which
      take longer: a leg over 70% on 3 or more branches is over too, whether it
      passed or was cut at its limit. Both samples exclude runs older than three
      days. The report exits 1 when a leg is over 70%, and ends with "not measured" when
      no leg is over and a sample has no run left.
      --dry-run prints the same report and exits 0 even when a leg is over budget.
  ci-slow-legs.py --self-test
      the limits read from ci.yml, the table and report outcomes on canned data.
  ci-slow-legs.py usage --repo OWNER/NAME [--hours N] [--all]
      machine time and wait for runs created in the last N (24) hours, of the workflows that
      take machine time (--all: of every workflow). One REST call for each run.

A passing leg should stay under 70% of its timeout-minutes; a leg near its limit is
cancelled when runners are busy, with no test failed (#6111, #6058). Pull requests
are never failed by this: it runs from .github/workflows/ci-slow-legs.yml after a
green CI run on main, and on request.
"""
import argparse
import datetime
import io
import json
import math
import pathlib
import re
import statistics
import subprocess
import sys
import time
from collections import defaultdict
from urllib.parse import urlencode
from unittest.mock import patch

ROOT = pathlib.Path(__file__).resolve().parent.parent
THRESHOLD = 0.70
REPORT_MAX_AGE = datetime.timedelta(days=3)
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


def parse(text):
    return datetime.datetime.fromisoformat(text.replace("Z", "+00:00"))


def seconds_between(started, completed):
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


# The usage report reads the jobs of each run, one call each. Every workflow of the engine is about
# 2,700 runs a day, of the 5,000 calls an hour that the watcher and all agents share.
COSTLY = ("ci.yml", "client-contract.yml", "packed-definition-suites.yml",  # the engine
          "ui-scenarios.yml", "whole-game-sweeps.yml", "preview-sweep.yml")  # and the client (with ci.yml)


class UsageReader:
    """Pace REST and GraphQL reads together. A failed request ends the report."""

    def __init__(self):
        self.next_call = 0

    def __call__(self, path, *args):
        time.sleep(max(0, self.next_call - time.monotonic()))
        self.next_call = time.monotonic() + 1
        result = subprocess.run(["gh", "api", path, *args], capture_output=True, encoding="utf-8", timeout=30)
        if result.returncode:
            raise ValueError(result.stderr.strip())
        if "-i" in args:
            left = re.search(r"(?im)^x-ratelimit-remaining:[ \t]*(\d+)", result.stdout)
            if not left:
                raise ValueError("GitHub did not say how many calls are left.")
            return {"remaining": int(left.group(1))}
        payload = json.loads(result.stdout)
        if payload.get("errors"):
            raise ValueError(str(payload["errors"]))
        return payload


def recent_runs(repo, since, until, read):
    created = f"{since:%Y-%m-%dT%H:%M:%SZ}..{until:%Y-%m-%dT%H:%M:%SZ}"
    runs = {}
    for page in range(1, 11):
        params = urlencode({"created": created, "per_page": 100, "page": page})
        listing = read(f"repos/{repo}/actions/runs?{params}")
        if listing["total_count"] > 1000:
            # Filtered GitHub listings expose only the first 1,000 results.
            seconds = int((until - since).total_seconds())
            if seconds < 1:
                raise ValueError(f"More than 1,000 runs started at {since}.")
            middle = since + datetime.timedelta(seconds=seconds // 2)
            return (recent_runs(repo, since, middle, read)
                    + recent_runs(repo, middle + datetime.timedelta(seconds=1), until, read))
        batch = listing["workflow_runs"]
        for run in batch:
            if since <= parse(run["created_at"]) <= until:
                runs[run["id"]] = run
        if len(batch) < 100 or page * 100 >= listing["total_count"]:
            break
    return list(runs.values())


def read_pull_history(repo, runs, read):
    # Closed PRs may be missing from a workflow run's pull_requests field. Look up
    # head branches together, then match the repository and lifetime of the PR.
    branches = sorted({r["head_branch"] for r in runs if r["event"] == "pull_request" and r.get("head_branch")})
    owner, project = map(json.dumps, repo.split("/"))
    history = {}
    for offset in range(0, len(branches), 20):
        batch = branches[offset:offset + 20]
        fields = "\n".join(f"""p{i}: pullRequests(first: 20, headRefName: {json.dumps(branch)}) {{
          pageInfo {{ hasNextPage }}
          nodes {{
            number isDraft createdAt closedAt headRepository {{ nameWithOwner }}
            timelineItems(first: 100, itemTypes: [READY_FOR_REVIEW_EVENT, CONVERT_TO_DRAFT_EVENT]) {{
              pageInfo {{ hasNextPage }}
              nodes {{
                __typename
                ... on ReadyForReviewEvent {{ createdAt }}
                ... on ConvertToDraftEvent {{ createdAt }}
              }}
            }}
          }}
        }}""" for i, branch in enumerate(batch))
        data = read("graphql", "-f", f"query={{ repository(owner: {owner}, name: {project}) {{ {fields} }} }}")
        for i, branch in enumerate(batch):
            connection = data["data"]["repository"][f"p{i}"]
            if not connection["pageInfo"]["hasNextPage"]:
                history[branch] = connection["nodes"]
    return history


def run_kind(run, history):
    event = run["event"]
    if event == "pull_request":
        when = parse(run["created_at"])
        repo = (run.get("head_repository") or {}).get("full_name")
        if not repo:
            return "Pull request (unknown)"
        numbers = {pr["number"] for pr in run.get("pull_requests", [])}
        matches = [pr for pr in history.get(run.get("head_branch"), [])
                   if (not numbers or pr["number"] in numbers)
                   and (pr.get("headRepository") or {}).get("nameWithOwner") == repo
                   and parse(pr["createdAt"]) <= when
                   and (not pr["closedAt"] or when <= parse(pr["closedAt"]))]
        if len(matches) != 1 or matches[0]["timelineItems"]["pageInfo"]["hasNextPage"]:
            return "Pull request (unknown)"
        pr = matches[0]
        # Walk back from the current state. Each later event identifies the state it left.
        draft = pr["isDraft"]
        for change in reversed(pr["timelineItems"]["nodes"]):
            if when < parse(change["createdAt"]):
                draft = change["__typename"] == "ReadyForReviewEvent"
        return "Pull request (draft)" if draft else "Pull request (ready)"
    if event == "push" and run.get("head_branch") == "main":
        return "Push to main"
    return {"merge_group": "Merge queue", "schedule": "Schedule", "workflow_dispatch": "Manual"}.get(event, "Other")


def job_usage(job, until):
    """Seconds on a runner and wait. A retained job from a rerun has its start before creation."""
    if job.get("conclusion") == "skipped" or not job.get("started_at") or not job.get("created_at"):
        return None
    if not job.get("runner_id") and not job.get("steps"):
        return None
    started = parse(job["started_at"])
    created = parse(job["created_at"])
    completed = min(until, parse(job["completed_at"])) if job.get("completed_at") else until
    if not created <= started <= completed:
        return None
    return (completed - started).total_seconds(), (started - created).total_seconds()


def workflow_of(run):
    return run["path"].split("@")[0].rsplit("/", 1)[-1]


def jobs_of(repo, run_id, read):
    """Every job of every attempt: a run started again can have more than one page."""
    jobs, page = [], 1
    while True:
        listing = read(f"repos/{repo}/actions/runs/{run_id}/jobs?per_page=100&filter=all&page={page}")
        jobs += listing["jobs"]
        if len(jobs) >= listing["total_count"] or not listing["jobs"]:
            return jobs
        page += 1


def usage_table(repo, hours, until, read, every=False):
    runs = recent_runs(repo, until - datetime.timedelta(hours=hours), until, read)
    if not every:
        runs = [run for run in runs if workflow_of(run) in COSTLY]
    # A run that was skipped as a whole ran no job.
    to_read = [run for run in runs if run.get("conclusion") != "skipped"]
    # From the headers of a read: on 2026-12-28 /rate_limit answered with a count that did not move.
    left = read(f"repos/{repo}", "-i", "--silent")["remaining"]
    print(f"Reading the jobs of {len(to_read)} runs takes about {len(to_read)} REST calls; "
          f"{left} are left of the hourly limit.", file=sys.stderr, flush=True)
    if left < 2 * len(to_read):
        raise ValueError(f"{left} REST calls are left, less than twice the {len(to_read)} this takes. "
                         "Ask for fewer --hours or try after the limit resets.")
    history = read_pull_history(repo, runs, read)
    counts = defaultdict(int)
    samples = defaultdict(list)
    for run in runs:
        kind = run_kind(run, history)
        counts[kind] += 1
        jobs = jobs_of(repo, run["id"], read) if run.get("conclusion") != "skipped" else []
        samples[kind].extend(usage for job in jobs if (usage := job_usage(job, until)) is not None)

    workflows = "every workflow" if every else ", ".join(sorted({workflow_of(run) for run in runs})) or "no runs"
    lines = [f"{repo} over {hours} h ending {until:%Y-%m-%d %H:%M:%S} UTC ({workflows})", "",
             "| Run kind | Runs | Runner jobs | Machine min | Median wait | P90 wait |",
             "| --- | ---: | ---: | ---: | ---: | ---: |"]
    for kind in ("Merge queue", "Pull request (draft)", "Pull request (ready)", "Pull request (unknown)",
                 "Push to main", "Schedule", "Manual", "Other"):
        if kind in ("Pull request (unknown)", "Other") and not counts[kind]:
            continue
        waits = sorted(wait for _, wait in samples[kind])
        minutes = sum(duration for duration, _ in samples[kind]) / 60
        median = clock(statistics.median(waits)) if waits else "-"
        p90 = clock(waits[math.ceil(0.9 * len(waits)) - 1]) if waits else "-"
        lines.append(f"| {kind} | {counts[kind]} | {len(waits)} | {minutes:.1f} | {median} | {p90} |")
    return "\n".join(lines)


def report_sample(repo, event, status, wanted, cutoff):
    path = f"repos/{repo}/actions/workflows/ci.yml/runs?event={event}&status={status}&per_page={wanted}"
    return [run for run in read_actions(path)["workflow_runs"] if parse(run["created_at"]) >= cutoff][:wanted]


def report(repo, runs_wanted, dry_run, now=None):
    cutoff = (now or datetime.datetime.now(datetime.timezone.utc)) - REPORT_MAX_AGE
    limits = leg_limits((ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8"))
    runs = []
    for run in report_sample(repo, "merge_group", "success", runs_wanted, cutoff):
        runs.append((run["id"], read_actions(f"repos/{repo}/actions/runs/{run['id']}/jobs?per_page=100")["jobs"]))
    pulls = []
    for run in report_sample(repo, "pull_request", "completed", PR_RUNS, cutoff):
        pulls.append((run["id"], run["head_branch"],
                      # Every attempt: a rerun must not hide the leg that was cut before it.
                      read_actions(f"repos/{repo}/actions/runs/{run['id']}/jobs?per_page=100&filter=all")["jobs"]))
    for count, wanted, kind in ((len(runs), runs_wanted, "green merge queue"),
                                (len(pulls), PR_RUNS, "completed pull request")):
        if count < wanted:
            print(f"Found {count} of {wanted} requested {kind} runs in the last three days.")
    markdown, over = table(slowest(runs, limits), repo, len(runs))
    slow = slow_on_branches(pulls, limits)
    over = sorted(set(over) | set(slow))
    if not over and not (runs and pulls):
        # A sample with no run cannot say "none". The watcher reads a recovery only from a log with both
        # tables (tools/pr-shepherd-scheduled.py, slow_jobs), so the branch table is left out.
        if runs:
            print(markdown)
            print()
        print("Legs over 70% of their limit: not measured.")
        return 0
    print(markdown)
    print()
    print(branch_table(slow, repo, len(pulls)))
    print()
    print(f"Legs over 70% of their limit: {', '.join(over) if over else 'none'}.")
    return int(bool(over) and not dry_run)


def usage_self_test():
    repo = "o/r"
    until = parse("2026-12-28T12:00:00Z")
    created = "2026-12-28T11:00:00Z"
    started = "2026-12-28T11:01:00Z"
    completed = "2026-12-28T11:03:00Z"
    normal = {"created_at": created, "started_at": started, "completed_at": completed, "runner_id": 1}
    runs = [dict(id=i, event=event, head_branch=branch, created_at=when, head_repository={"full_name": repo},
                 path=".github/workflows/ci.yml")
            for i, (event, branch, when) in enumerate([
                ("pull_request", "feature", created), ("pull_request", "feature", completed),
                ("pull_request", "missing", created), ("merge_group", "gh-readonly-queue/main/pr-1", created),
                ("push", "main", created), ("schedule", "main", created), ("workflow_dispatch", "main", created),
                ("push", "feature", created), ("push", "main", "2026-12-27T11:59:59Z")], start=1)]
    # A cheap workflow is left out, and a run skipped as a whole costs no call.
    runs += [dict(runs[4], id=10, path=".github/workflows/dco.yml"), dict(runs[4], id=11, conclusion="skipped")]
    page_info = {"hasNextPage": False}
    history = {"number": 1, "createdAt": created, "closedAt": None, "isDraft": False,
               "headRepository": {"nameWithOwner": repo}, "timelineItems": {"pageInfo": page_info, "nodes": [
                   {"createdAt": started, "__typename": "ReadyForReviewEvent"}]}}
    listing = {"total_count": 101, "workflow_runs": runs[:4]}
    quota = {"remaining": 5000}
    # A full first page can include repeated run IDs when results shift between pages.
    listing["workflow_runs"] *= 25
    calls = []

    def read(path, *args):
        calls.append(path)
        if "/actions/runs?" in path and path.endswith("&page=1"):
            return listing
        if "/actions/runs?" in path and path.endswith("&page=2"):
            return {"total_count": 101, "workflow_runs": runs[4:]}
        if path == f"repos/{repo}":
            return quota
        if path == "graphql":
            return {"data": {"repository": {"p0": {"pageInfo": page_info, "nodes": [history]},
                                           "p1": {"pageInfo": page_info, "nodes": []}}}}
        jobs = [normal]
        if "/runs/4/" in path:
            jobs += [dict(normal, created_at=completed), dict(normal, conclusion="skipped"),
                     dict(normal, completed_at=None, runner_id=None, steps=[]),
                     dict(normal, completed_at=None, started_at="2026-12-28T11:09:00Z")]
            # Its jobs come in two pages.
            return {"total_count": len(jobs), "jobs": jobs[:2] if path.endswith("&page=1") else jobs[2:]}
        return {"total_count": len(jobs), "jobs": jobs}

    with patch.object(sys, "stderr", io.StringIO()) as said:
        markdown = usage_table(repo, 24, until, read)
    expected_rows = ("| Pull request (draft) | 1 | 1 | 2.0 | 1m00s | 1m00s |",
                     "| Pull request (ready) | 1 | 1 | 2.0 | 1m00s | 1m00s |",
                     "| Pull request (unknown) | 1 | 1 | 2.0 | 1m00s | 1m00s |",
                     "| Merge queue | 1 | 2 | 53.0 | 5m00s | 9m00s |",
                     "| Push to main | 2 | 1 | 2.0 | 1m00s | 1m00s |",
                     "| Schedule | 1 | 1 | 2.0 | 1m00s | 1m00s |",
                     "| Manual | 1 | 1 | 2.0 | 1m00s | 1m00s |",
                     "| Other | 1 | 1 | 2.0 | 1m00s | 1m00s |")
    errors = [f"missing usage row: {row}" for row in expected_rows if row not in markdown]
    pages = [(i, 1) for i in range(1, 9)]
    pages.insert(4, (4, 2))
    if calls[2:] != [f"repos/{repo}", "graphql"] + [f"repos/{repo}/actions/runs/{i}/jobs?per_page=100&filter=all&page={n}" for i, n in pages]:
        errors.append(f"usage made unexpected API calls: {calls}")
    if "about 8 REST calls; 5000 are left" not in said.getvalue():
        errors.append(f"usage did not say what it costs: {said.getvalue()}")
    del calls[:]
    with patch.object(sys, "stderr", io.StringIO()):
        usage_table(repo, 24, until, read, every=True)
        if f"repos/{repo}/actions/runs/10/jobs?per_page=100&filter=all&page=1" not in calls:
            errors.append("usage --all left a workflow out")
        quota["remaining"] = 15
        del calls[:]
        try:
            usage_table(repo, 24, until, read)
            errors.append("usage started with less than twice its calls left")
        except ValueError:
            if calls[-1] != f"repos/{repo}":
                errors.append(f"usage read on after it refused: {calls}")
    pages = iter([dict(total_count=1001), dict(total_count=1, workflow_runs=[runs[0]]),
                  dict(total_count=1, workflow_runs=[runs[1]])])
    if recent_runs(repo, parse(created), parse(completed), lambda _: next(pages)) != runs[:2]:
        errors.append("usage did not split a listing that exceeds GitHub's limit")
    headers = subprocess.CompletedProcess([], 0, "HTTP/2.0 200 OK\nX-Ratelimit-Remaining: 4705\n\n", "")
    with patch.object(subprocess, "run", return_value=headers), patch.object(time, "sleep"):
        if UsageReader()("repos/o/r", "-i", "--silent") != {"remaining": 4705}:
            errors.append("usage misread the calls left")
    failure = subprocess.CompletedProcess([], 1, "", "API rate limit exceeded")
    with patch.object(subprocess, "run", return_value=failure) as mock_run, patch.object(time, "sleep"):
        try:
            usage_table(repo, 24, until, UsageReader())
        except ValueError as error:
            if "rate limit" not in str(error) or mock_run.call_count != 1:
                errors.append("usage did not stop on the rate limit")
        else:
            errors.append("usage accepted a failed GitHub request")
    return errors


def self_test():
    errors = usage_self_test()
    ci = (ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")
    limits = leg_limits(ci)
    for name, wanted in (("core-tests (engine)", None), ("api-tests (rest)", None), ("bot-server-gate (tests)", None),
                         ("bot-server-gate (guards-core-engine)", None), ("build-test", None)):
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
    now = parse("2026-12-31T20:00:00Z")
    boundary = "2026-12-28T20:00:00Z"
    old_queue = {"id": 6, "created_at": "2026-12-28T19:59:59Z"}
    old_pull = {"id": 5, "head_branch": "old", "created_at": old_queue["created_at"]}
    # (queue minutes or None, branches with a slow pull request run, preview, exit)
    for duration, branches, dry_run, expected_exit in ((limit, 0, False, 1), (limit, 0, True, 0), (0, 0, False, 0),
                                                       (None, 0, False, 0), (0, PR_BRANCHES, False, 1),
                                                       (None, PR_BRANCHES, True, 0), (0, PR_BRANCHES - 1, False, 0)):
        queue_runs = [old_queue]
        if duration is not None:
            queue_runs.append({"id": 7, "created_at": boundary})
        responses = [{"workflow_runs": queue_runs}]
        expected_paths = [listing]
        if duration is not None:
            responses.append({"jobs": [job("build-test", duration, 0)]})
            expected_paths.append(jobs)
        responses.append({"workflow_runs": [old_pull] + [
            {"id": 8 + n, "head_branch": f"b{n}", "created_at": boundary} for n in range(branches)]})
        expected_paths.append(pulls_listing)
        for n in range(branches):
            responses.append({"jobs": [job("build-test", limit, 0, "failure")]})
            expected_paths.append(f"repos/o/r/actions/runs/{8 + n}/jobs?per_page=100&filter=all")
        results = [subprocess.CompletedProcess([], 0, json.dumps(response), "") for response in responses]
        with patch.object(subprocess, "run", side_effect=results) as mock_run, patch("builtins.print") as mock_print:
            actual_exit = report("o/r", 1, dry_run, now=now)
        commands = [call.args[0] for call in mock_run.call_args_list]
        if commands != [["gh", "api", "--method", "GET", path] for path in expected_paths]:
            errors.append(f"unexpected GitHub operations: {commands}")
        if actual_exit != expected_exit:
            errors.append(f"duration {duration}, branches {branches}, preview {dry_run}: exit {actual_exit}, wanted {expected_exit}")
        output = "\n".join(call.args[0] for call in mock_print.call_args_list if call.args)
        if duration is not None and "https://github.com/o/r/actions/runs/7" not in output:
            errors.append("the summary is missing the measured run link")
        if f"Found {branches} of {PR_RUNS} requested completed pull request runs" not in output:
            errors.append("the report did not say how many pull request runs were too few")
        if duration is None and "Found 0 of 1 requested green merge queue runs" not in output:
            errors.append("the report did not say the merge queue sample was empty")
        unmeasured = duration != limit and branches < PR_BRANCHES and (duration is None or branches == 0)
        if output.endswith("not measured.") != unmeasured:
            errors.append("the report must say 'not measured' exactly when a sample is empty and no leg is over")
        if ("Legs over 70% on " in output) == unmeasured:
            errors.append("a report that is not measured must leave the watcher no recovery to read")
    print("\n".join(errors) if errors else "ci-slow-legs: limits, table and read-only reports ok")
    return 1 if errors else 0


if __name__ == "__main__":
    args = sys.argv[1:]
    if args == ["--self-test"]:
        sys.exit(self_test())
    if args[:1] == ["usage"]:
        parser = argparse.ArgumentParser(prog="ci-slow-legs.py usage")
        parser.add_argument("--repo", required=True)
        parser.add_argument("--hours", type=int, default=24)
        parser.add_argument("--all", action="store_true", help="every workflow, not only those that take machine time")
        opts = parser.parse_args(args[1:])
        if not re.fullmatch(r"[\w.-]+/[\w.-]+", opts.repo) or opts.hours < 1:
            parser.error("use --repo OWNER/NAME and a positive --hours")
        try:
            now = datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0)
            print(usage_table(opts.repo, opts.hours, now, UsageReader(), opts.all))
        except (KeyError, OSError, ValueError, subprocess.TimeoutExpired) as error:
            sys.exit(f"Reading Actions usage from GitHub failed: {error}")
        sys.exit(0)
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
